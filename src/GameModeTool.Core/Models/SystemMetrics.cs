namespace GameModeTool.Core.Models;

public sealed class SystemMetrics
{
    public double CpuUsagePercent { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double RamUsagePercent => RamTotalGb > 0 ? Math.Round((RamUsedGb / RamTotalGb) * 100.0, 1) : 0;
    public double? GpuUsagePercent { get; set; }
    public double? GpuTempCelsius { get; set; }
    public double? GpuVramUsedGb { get; set; }
    public double? GpuVramTotalGb { get; set; }
    public double? CurrentFps { get; set; }
    public double? FrameTimeMs { get; set; }
    public double? MonitorRefreshHz { get; set; }
    public int DetectedAiCount { get; set; }
    public double DetectedAiMemoryMb { get; set; }
    public string? ActiveGameName { get; set; }
}

public sealed class OptimizationResult
{
    public bool Success { get; set; }
    public int StoppedSessionCount { get; set; }
    public double FreedMemoryMb { get; set; }
    public bool GameModeEnabled { get; set; }
    public bool PowerPlanSwitched { get; set; }
    public int TrimmedProcessCount { get; set; }
    public int StoppedServiceCount { get; set; }
    public List<string> Logs { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}

public sealed class RestoreResult
{
    public bool Success { get; set; }
    public int RestoredSessionCount { get; set; }
    public int FailedSessionCount { get; set; }
    public bool PowerPlanRestored { get; set; }
    public int RestartedServiceCount { get; set; }
    public List<string> Logs { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}
