namespace GameModeTool.Core.Services;

/// <summary>
/// Thread-safe sliding-window FPS and frame-time calculator backed by QPC/Stopwatch ticks.
/// Accurately handles both single-present events (ETW) and batched frame counts (DXGI output duplication).
/// </summary>
public sealed class FpsRollingWindow
{
    private readonly object _sync = new();
    private readonly Queue<(long TimestampTicks, int FrameCount)> _samples = new();
    private readonly long _windowTicks;
    private readonly long _frequency;
    private readonly long _staleThresholdTicks;
    private int _totalFrames;
    private long _lastEventTicks;

    public FpsRollingWindow(long frequency, double windowSeconds = 1.0, double staleThresholdSeconds = 0.45)
    {
        if (frequency <= 0)
            throw new ArgumentOutOfRangeException(nameof(frequency));

        _frequency = frequency;
        _windowTicks = (long)Math.Max(1, Math.Round(frequency * Math.Clamp(windowSeconds, 0.25, 5.0)));
        _staleThresholdTicks = (long)Math.Max(1, Math.Round(frequency * Math.Clamp(staleThresholdSeconds, 0.15, 2.0)));
    }

    public long LastEventTicks
    {
        get
        {
            lock (_sync)
                return _lastEventTicks;
        }
    }

    public void RecordFrames(long timestampTicks, int frameCount = 1)
    {
        if (frameCount <= 0)
            return;

        lock (_sync)
        {
            if (timestampTicks < _lastEventTicks)
                timestampTicks = _lastEventTicks;

            _samples.Enqueue((timestampTicks, frameCount));
            _totalFrames += frameCount;
            _lastEventTicks = timestampTicks;
            EvictOlderThanLocked(timestampTicks - _windowTicks);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _samples.Clear();
            _totalFrames = 0;
            _lastEventTicks = 0;
        }
    }

    public bool HasRecentActivity(long nowTicks, double maxAgeSeconds = 1.2)
    {
        long maxAgeTicks = (long)(_frequency * maxAgeSeconds);
        lock (_sync)
        {
            return _lastEventTicks > 0 && (nowTicks - _lastEventTicks) <= maxAgeTicks;
        }
    }

    public (double Fps, double FrameTimeMs) Sample(long nowTicks)
    {
        lock (_sync)
        {
            EvictOlderThanLocked(nowTicks - _windowTicks);

            if (_samples.Count == 0 || _totalFrames <= 0)
                return (0, 0);

            var oldest = _samples.Peek();
            long ageSinceLast = Math.Max(0, nowTicks - _lastEventTicks);

            double fps;
            if (ageSinceLast <= _staleThresholdTicks && _samples.Count >= 2)
            {
                long spanTicks = _lastEventTicks - oldest.TimestampTicks;
                double spanSec = (double)spanTicks / _frequency;

                // Use inter-frame span when we have enough samples for accurate instantaneous rate.
                if (spanSec >= 0.12)
                {
                    int intervalFrames = _totalFrames - oldest.FrameCount;
                    fps = intervalFrames > 0 ? intervalFrames / spanSec : _totalFrames / spanSec;
                }
                else
                {
                    double windowSec = (double)_windowTicks / _frequency;
                    fps = _totalFrames / windowSec;
                }
            }
            else
            {
                double windowSec = (double)_windowTicks / _frequency;
                fps = _totalFrames / windowSec;
            }

            if (fps < 0.5)
                return (0, 0);

            double roundedFps = Math.Round(fps, 0);
            double frameTimeMs = roundedFps >= 1 ? Math.Round(1000.0 / fps, 1) : 0;
            return (roundedFps, frameTimeMs);
        }
    }

    private void EvictOlderThanLocked(long cutoffTicks)
    {
        while (_samples.Count > 0 && _samples.Peek().TimestampTicks < cutoffTicks)
        {
            var removed = _samples.Dequeue();
            _totalFrames -= removed.FrameCount;
        }

        if (_totalFrames < 0)
            _totalFrames = 0;
    }
}
