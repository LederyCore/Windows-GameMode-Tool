namespace GameModeTool.Core.Models;

public enum DiscordActionMode
{
    KeepRunning,
    LowPriorityAndTrim,
    CloseAndRestore
}

public sealed class DiscordSettings
{
    public DiscordActionMode ActionDuringGameMode { get; set; } = DiscordActionMode.LowPriorityAndTrim;
    public bool AutoShareScreenshotsToWebhook { get; set; } = false;
    public string? ScreenshotWebhookUrl { get; set; }
}

public sealed class HudSettings
{
    public double Left { get; set; } = 32;
    public double Top { get; set; } = 32;
    public double Opacity { get; set; } = 0.90;
    public bool IsCompactMode { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = true;
    public int TopMostEnforceIntervalMs { get; set; } = 1000;
    public bool SnapToScreenEdges { get; set; } = true;
    public bool ClickThroughLocked { get; set; } = false;
    public bool ShowSystemMetrics { get; set; } = true;
    public bool ShowFpsCounter { get; set; } = true;
    public bool ShowFrameTimeMs { get; set; } = true;
    public bool VisibleOnStartup { get; set; } = true;
}

public sealed class OptimizationSettings
{
    public bool EnableWindowsGameMode { get; set; } = true;
    public bool SwitchToHighPerformancePowerPlan { get; set; } = true;
    public bool PreferUltimatePerformancePlan { get; set; } = false;
    public bool TrimBackgroundMemory { get; set; } = true;
    public bool BoostForegroundGamePriority { get; set; } = true;
    public bool OpenCliInWindowsTerminal { get; set; } = true;
    public bool GroupRestoredCliTabs { get; set; } = true;
    public int GracefulCloseTimeoutMs { get; set; } = 3000;

    /// <summary>Optional Windows services to pause during Game Mode (requires elevation).</summary>
    public List<string> ServicesToPause { get; set; } = new() { "Ollama" };

    /// <summary>Optional auto-detection: automatically optimize when any of these game processes launch.</summary>
    public bool AutoOptimizeOnGameLaunch { get; set; } = false;
    public bool AutoRestoreOnGameExit { get; set; } = false;
    public List<string> WatchedGameProcesses { get; set; } = new()
    {
        "League of Legends",
        "VALORANT-Win64-Shipping",
        "cs2",
        "Cyberpunk2077",
        "eldenring",
        "TslGame",
        "Overwatch",
        "r5apex",
        "MonsterHunterWilds",
        "LostArk"
    };
}

public enum AppLanguage
{
    Auto,
    English,
    Korean
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 2;
    public AppLanguage Language { get; set; } = AppLanguage.Auto;
    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public HudSettings Hud { get; set; } = new();
    public OptimizationSettings Optimization { get; set; } = new();
    public DiscordSettings Discord { get; set; } = new();
    public RecordingOptions Capture { get; set; } = new();
    public List<HotkeyBinding> Hotkeys { get; set; } = new();
    public List<AiSessionRule> AiRules { get; set; } = new();
}
