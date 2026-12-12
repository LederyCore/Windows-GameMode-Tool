namespace GameModeTool.Core.Models;

/// <summary>Raw information inspected from a running OS process.</summary>
public sealed class InspectedProcess
{
    public int Pid { get; set; }
    public int ParentPid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public string? CommandLine { get; set; }
    public string? WorkingDirectory { get; set; }
    public long WorkingSetBytes { get; set; }
    public bool HasMainWindow { get; set; }
    public string? MainWindowTitle { get; set; }
}

/// <summary>A live detected AI session matched against an AiSessionRule.</summary>
public sealed class DetectedAiSession
{
    public string RuleId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AiSessionCategory Category { get; set; }
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public string? CommandLine { get; set; }
    public string? WorkingDirectory { get; set; }
    public long WorkingSetBytes { get; set; }
    public RestoreStrategy RestoreStrategy { get; set; }
    public string? RestoreCommand { get; set; }
    public string? ServiceName { get; set; }
    public bool GracefulCloseFirst { get; set; } = true;
    public bool SelectedForShutdown { get; set; } = true;

    public double MemoryMb => Math.Round(WorkingSetBytes / (1024.0 * 1024.0), 1);

    public string LocationSummary =>
        !string.IsNullOrWhiteSpace(WorkingDirectory) ? WorkingDirectory :
        !string.IsNullOrWhiteSpace(ExecutablePath) ? Path.GetDirectoryName(ExecutablePath) ?? ExecutablePath :
        ProcessName;
}

/// <summary>Persisted record of an AI session that was stopped so it can be restored later.</summary>
public sealed class SavedAiSessionEntry
{
    public string RuleId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AiSessionCategory Category { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public string? Arguments { get; set; }
    public string? CommandLine { get; set; }
    public string? WorkingDirectory { get; set; }
    public RestoreStrategy RestoreStrategy { get; set; }
    public string? RestoreCommand { get; set; }
    public string? ServiceName { get; set; }
    public long FreedMemoryBytes { get; set; }
    public DateTimeOffset StoppedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public double FreedMemoryMb => Math.Round(FreedMemoryBytes / (1024.0 * 1024.0), 1);
}

/// <summary>Full optimization state snapshot saved on disk to enable safe one-click restoration.</summary>
public sealed class OptimizationSnapshot
{
    public bool IsGameModeActive { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? PreviousPowerPlanGuid { get; set; }
    public bool? PreviousAutoGameModeEnabled { get; set; }
    public List<string> StoppedServices { get; set; } = new();
    public List<SavedAiSessionEntry> StoppedSessions { get; set; } = new();
    public bool DiscordPriorityLowered { get; set; }
    public string? StoppedDiscordExecutablePath { get; set; }

    public double TotalFreedMemoryMb =>
        Math.Round(StoppedSessions.Sum(s => s.FreedMemoryBytes) / (1024.0 * 1024.0), 1);
}
