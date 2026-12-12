using System.Globalization;

namespace GameModeTool.Core.Services;

/// <summary>
/// Formats HUD telemetry metrics with consistent monospace padding so numeric digit
/// changes (e.g. 6% -> 100%, 7 FPS -> 144 FPS, AI 0 -> AI 33 (4406MB)) never cause
/// jitter or shift action buttons in the floating HUD.
/// </summary>
public static class HudMetricsFormatter
{
    public static string FormatFpsValue(double fps)
    {
        if (fps < 1)
            return " -- FPS";

        double rounded = Math.Clamp(Math.Round(fps, 0), 1, 9999);
        return rounded <= 999
            ? string.Create(CultureInfo.InvariantCulture, $"{rounded,3:F0} FPS")
            : string.Create(CultureInfo.InvariantCulture, $"{rounded:F0} FPS");
    }

    public static string FormatFrameTime(double fps, double frameTimeMs)
    {
        if (fps < 1 || frameTimeMs <= 0)
            return " --.-ms";

        double clamped = Math.Clamp(frameTimeMs, 0.1, 9999.9);
        return clamped < 1000.0
            ? string.Create(CultureInfo.InvariantCulture, $"{clamped,5:F1}ms")
            : string.Create(CultureInfo.InvariantCulture, $"{clamped:F1}ms");
    }

    public static string FormatFpsDisplay(double fps, double frameTimeMs, bool showFrameTimeMs)
    {
        string fpsPart = FormatFpsValue(fps);
        return showFrameTimeMs
            ? $"{fpsPart} · {FormatFrameTime(fps, frameTimeMs)}"
            : fpsPart;
    }

    public static string FormatFpsCompact(double fps)
    {
        if (fps < 1)
            return " --";

        double rounded = Math.Clamp(Math.Round(fps, 0), 1, 9999);
        return rounded <= 999
            ? string.Create(CultureInfo.InvariantCulture, $"{rounded,3:F0}")
            : string.Create(CultureInfo.InvariantCulture, $"{rounded:F0}");
    }

    public static string FormatCpu(double cpuPercent)
    {
        double clamped = Math.Clamp(Math.Round(cpuPercent, 0), 0, 100);
        return string.Create(CultureInfo.InvariantCulture, $"CPU {clamped,3:F0}%");
    }

    public static string FormatRam(double ramPercent)
    {
        double clamped = Math.Clamp(Math.Round(ramPercent, 0), 0, 100);
        return string.Create(CultureInfo.InvariantCulture, $"RAM {clamped,3:F0}%");
    }

    public static string FormatGpu(double? gpuPercent, double? gpuTempCelsius)
    {
        if (!gpuPercent.HasValue)
            return "GPU  --% (--°C)";

        double util = Math.Clamp(Math.Round(gpuPercent.Value, 0), 0, 100);
        if (gpuTempCelsius.HasValue)
        {
            double temp = Math.Clamp(Math.Round(gpuTempCelsius.Value, 0), 0, 999);
            return string.Create(CultureInfo.InvariantCulture, $"GPU {util,3:F0}% ({temp:F0}°C)");
        }

        return string.Create(CultureInfo.InvariantCulture, $"GPU {util,3:F0}%");
    }

    public static string FormatAiBadge(int detectedAiCount, double detectedAiMemoryMb)
    {
        if (detectedAiCount <= 0)
            return "AI 0";

        if (detectedAiMemoryMb >= 100000)
        {
            double gb = Math.Round(detectedAiMemoryMb / 1024.0, 1);
            return string.Create(CultureInfo.InvariantCulture, $"AI {detectedAiCount} ({gb:F1}GB)");
        }

        double mb = Math.Max(0, Math.Round(detectedAiMemoryMb, 0));
        return string.Create(CultureInfo.InvariantCulture, $"AI {detectedAiCount} ({mb:F0}MB)");
    }

    public static string FormatMetricsSummary(
        double cpuPercent,
        double ramPercent,
        double? gpuPercent,
        double? gpuTempCelsius)
    {
        string cpuRam = $"{FormatCpu(cpuPercent)}  ·  {FormatRam(ramPercent)}";
        if (!gpuPercent.HasValue)
            return cpuRam;

        return $"{cpuRam}  ·  {FormatGpu(gpuPercent, gpuTempCelsius)}";
    }
}
