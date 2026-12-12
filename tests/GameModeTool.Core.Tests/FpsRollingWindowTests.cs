using GameModeTool.Core.Services;
using Xunit;

namespace GameModeTool.Core.Tests;

public class FpsRollingWindowTests
{
    private const long Freq = 10_000_000; // 10 MHz QPC (matches Windows 10/11 standard QPC)

    [Fact]
    public void Sample_ComputesExactSteady60And144Fps()
    {
        var window60 = new FpsRollingWindow(Freq);
        long step60 = Freq / 60;
        long t = Freq;
        for (int i = 0; i <= 60; i++)
        {
            window60.RecordFrames(t, 1);
            t += step60;
        }

        var (fps60, ft60) = window60.Sample(t - step60);
        Assert.InRange(fps60, 59, 61);
        Assert.InRange(ft60, 16.0, 17.0);

        var window144 = new FpsRollingWindow(Freq);
        double step144 = (double)Freq / 144.0;
        for (int i = 0; i <= 144; i++)
        {
            window144.RecordFrames(Freq + (long)Math.Round(i * step144), 1);
        }

        var (fps144, ft144) = window144.Sample(Freq + (long)Math.Round(144 * step144));
        Assert.InRange(fps144, 143, 145);
        Assert.InRange(ft144, 6.8, 7.1);
    }

    [Fact]
    public void Sample_HandlesBatchedDxgiAccumulatedFramesAccurately()
    {
        var window = new FpsRollingWindow(Freq);
        double step = (double)Freq / 60.0; // 60 callbacks/sec with 2 frames each = 120 FPS
        for (int i = 0; i <= 60; i++)
        {
            window.RecordFrames(Freq + (long)Math.Round(i * step), frameCount: 2);
        }

        var (fps, ft) = window.Sample(Freq + (long)Math.Round(60 * step));
        Assert.InRange(fps, 118, 122);
        Assert.InRange(ft, 8.1, 8.5);
    }

    [Fact]
    public void Sample_DecaysToZeroWhenRenderingStops()
    {
        var window = new FpsRollingWindow(Freq);
        window.RecordFrames(Freq, 1);
        window.RecordFrames(Freq + Freq / 60, 1);

        Assert.True(window.HasRecentActivity(Freq + Freq / 2));
        Assert.False(window.HasRecentActivity(Freq + Freq * 2));

        var (fps, ft) = window.Sample(Freq + Freq * 2);
        Assert.Equal(0, fps);
        Assert.Equal(0, ft);
    }
}
