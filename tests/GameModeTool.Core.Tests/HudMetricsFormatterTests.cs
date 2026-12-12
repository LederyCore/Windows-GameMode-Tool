using GameModeTool.Core.Services;
using Xunit;

namespace GameModeTool.Core.Tests;

public class HudMetricsFormatterTests
{
    [Fact]
    public void FormatFpsDisplay_KeepsConstantWidthAcrossDigitCounts()
    {
        var idle = HudMetricsFormatter.FormatFpsDisplay(0, 0, showFrameTimeMs: true);
        var low = HudMetricsFormatter.FormatFpsDisplay(7, 142.9, showFrameTimeMs: true);
        var mid = HudMetricsFormatter.FormatFpsDisplay(60, 16.7, showFrameTimeMs: true);
        var high = HudMetricsFormatter.FormatFpsDisplay(144, 6.9, showFrameTimeMs: true);

        Assert.Equal(" -- FPS ·  --.-ms", idle);
        Assert.Equal("  7 FPS · 142.9ms", low);
        Assert.Equal(" 60 FPS ·  16.7ms", mid);
        Assert.Equal("144 FPS ·   6.9ms", high);

        Assert.Equal(idle.Length, low.Length);
        Assert.Equal(low.Length, mid.Length);
        Assert.Equal(mid.Length, high.Length);
    }

    [Fact]
    public void FormatFpsDisplay_WithoutFrameTime_KeepsConstantWidth()
    {
        var idle = HudMetricsFormatter.FormatFpsDisplay(0, 0, showFrameTimeMs: false);
        var low = HudMetricsFormatter.FormatFpsDisplay(7, 142.9, showFrameTimeMs: false);
        var high = HudMetricsFormatter.FormatFpsDisplay(240, 4.2, showFrameTimeMs: false);

        Assert.Equal(" -- FPS", idle);
        Assert.Equal("  7 FPS", low);
        Assert.Equal("240 FPS", high);
        Assert.Equal(idle.Length, low.Length);
        Assert.Equal(low.Length, high.Length);
    }

    [Fact]
    public void FormatCpuAndRam_KeepsConstantWidthFromZeroToHundred()
    {
        var cpu0 = HudMetricsFormatter.FormatCpu(0);
        var cpu6 = HudMetricsFormatter.FormatCpu(6);
        var cpu74 = HudMetricsFormatter.FormatCpu(74);
        var cpu100 = HudMetricsFormatter.FormatCpu(100);

        Assert.Equal("CPU   0%", cpu0);
        Assert.Equal("CPU   6%", cpu6);
        Assert.Equal("CPU  74%", cpu74);
        Assert.Equal("CPU 100%", cpu100);
        Assert.All(new[] { cpu0, cpu6, cpu74, cpu100 }, s => Assert.Equal(8, s.Length));

        var ram5 = HudMetricsFormatter.FormatRam(5);
        var ram100 = HudMetricsFormatter.FormatRam(100);
        Assert.Equal("RAM   5%", ram5);
        Assert.Equal("RAM 100%", ram100);
        Assert.Equal(ram5.Length, ram100.Length);
    }

    [Fact]
    public void FormatGpuAndAiBadge_FormatsEdgeCasesCleanly()
    {
        Assert.Equal("GPU   2% (44°C)", HudMetricsFormatter.FormatGpu(2, 44));
        Assert.Equal("GPU 100% (100°C)", HudMetricsFormatter.FormatGpu(100, 100));
        Assert.Equal("GPU  --% (--°C)", HudMetricsFormatter.FormatGpu(null, null));

        Assert.Equal("AI 0", HudMetricsFormatter.FormatAiBadge(0, 0));
        Assert.Equal("AI 33 (4406MB)", HudMetricsFormatter.FormatAiBadge(33, 4406.4));
        Assert.Equal("AI 120 (128.0GB)", HudMetricsFormatter.FormatAiBadge(120, 131072));
    }
}
