using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameModeTool.App.Services;

/// <summary>
/// Anti-cheat safe, zero-injection Windows FPS monitor based on DWM composition timing
/// (dwmapi.dll DwmGetCompositionTimingInfo). Works without Administrator privileges
/// on Windows 10/11 for windowed and borderless fullscreen games.
/// </summary>
public sealed class FpsMonitorService
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct UNSIGNED_RATIO
    {
        public uint uiNumerator;
        public uint uiDenominator;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct DWM_TIMING_INFO
    {
        public uint cbSize;
        public UNSIGNED_RATIO rateRefresh;
        public ulong qpcRefreshPeriod;
        public UNSIGNED_RATIO rateCompose;
        public ulong qpcVBlank;
        public ulong cRefresh;
        public uint cDXRefresh;
        public ulong qpcCompose;
        public ulong cFrame;
        public uint cDXPresent;
        public ulong cRefreshFrame;
        public ulong cFrameSubmitted;
        public uint cDXPresentSubmitted;
        public ulong cFrameConfirmed;
        public uint cDXPresentConfirmed;
        public ulong cRefreshConfirmed;
        public uint cDXRefreshConfirmed;
        public ulong cFramesLate;
        public uint cFramesOutstanding;
        public ulong cFrameDisplayed;
        public ulong qpcFrameDisplayed;
        public ulong cRefreshFrameDisplayed;
        public ulong cFrameComplete;
        public ulong qpcFrameComplete;
        public ulong cFramePending;
        public ulong qpcFramePending;
        public ulong cFramesDisplayed;
        public ulong cFramesComplete;
        public ulong cFramesPending;
        public ulong cFramesAvailable;
        public ulong cFramesDropped;
        public ulong cFramesMissed;
        public ulong cRefreshNextDisplayed;
        public ulong cRefreshNextPresented;
        public ulong cRefreshesDisplayed;
        public ulong cRefreshesPresented;
        public ulong cRefreshStarted;
        public ulong cPixelsReceived;
        public ulong cPixelsDrawn;
        public ulong cBuffersEmpty;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DWM_TIMING_INFO pTimingInfo);

    private ulong _lastFrames;
    private long _lastTimestamp;
    private bool _hasBaseline;
    private double _smoothedFps;
    private double _monitorHz = 60.0;

    public (double Fps, double FrameTimeMs, double MonitorHz) Sample()
    {
        try
        {
            var info = new DWM_TIMING_INFO
            {
                cbSize = (uint)Marshal.SizeOf<DWM_TIMING_INFO>()
            };

            int hr = DwmGetCompositionTimingInfo(IntPtr.Zero, ref info);
            if (hr != 0)
                return (_smoothedFps, _smoothedFps > 0.1 ? 1000.0 / _smoothedFps : 0, _monitorHz);

            if (info.rateRefresh.uiDenominator > 0)
            {
                _monitorHz = Math.Round((double)info.rateRefresh.uiNumerator / info.rateRefresh.uiDenominator, 0);
            }

            // On Windows 11, cFramesDisplayed can remain 0 when hwnd is IntPtr.Zero;
            // cFrame / cRefresh are reliably populated by DWM for desktop & borderless games.
            ulong currentFrames =
                info.cFrame > 0 ? info.cFrame :
                info.cFramesComplete > 0 ? info.cFramesComplete :
                info.cFramesDisplayed > 0 ? info.cFramesDisplayed :
                info.cRefresh;

            long now = Stopwatch.GetTimestamp();

            if (!_hasBaseline)
            {
                _lastFrames = currentFrames;
                _lastTimestamp = now;
                _hasBaseline = true;
                return (_monitorHz > 0 ? _monitorHz : 0, _monitorHz > 0 ? Math.Round(1000.0 / _monitorHz, 1) : 0, _monitorHz);
            }

            double elapsedSec = (double)(now - _lastTimestamp) / Stopwatch.Frequency;
            if (elapsedSec < 0.25)
            {
                double cachedFt = _smoothedFps > 0.5 ? Math.Round(1000.0 / _smoothedFps, 1) : 0;
                return (Math.Round(_smoothedFps, 0), cachedFt, _monitorHz);
            }

            ulong deltaFrames = currentFrames >= _lastFrames ? currentFrames - _lastFrames : 0;
            _lastFrames = currentFrames;
            _lastTimestamp = now;

            double rawFps = deltaFrames / elapsedSec;
            if (rawFps < 1 && info.cRefresh > 0 && _monitorHz > 0)
            {
                // Desktop completely static with zero redraws; keep display readable instead of "--"
                rawFps = 0;
            }
            else if (_monitorHz > 0)
            {
                rawFps = Math.Min(rawFps, _monitorHz + 2);
            }

            _smoothedFps = _smoothedFps <= 0.1
                ? rawFps
                : (_smoothedFps * 0.35) + (rawFps * 0.65);

            double roundedFps = Math.Round(_smoothedFps, 0);
            double frameTimeMs = roundedFps >= 1 ? Math.Round(1000.0 / roundedFps, 1) : 0;

            return (roundedFps, frameTimeMs, _monitorHz);
        }
        catch
        {
            return (0, 0, _monitorHz);
        }
    }
}
