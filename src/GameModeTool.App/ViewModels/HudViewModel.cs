using System.Collections.ObjectModel;
using System.Windows.Media;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace GameModeTool.App.ViewModels;

public sealed class HudViewModel : ObservableObject
{
    private static readonly WpfBrush BrushEmerald = CreateFrozenBrush(16, 185, 129);
    private static readonly WpfBrush BrushAmber = CreateFrozenBrush(245, 158, 11);
    private static readonly WpfBrush BrushCrimson = CreateFrozenBrush(239, 68, 68);
    private static readonly WpfBrush BrushSlate = CreateFrozenBrush(148, 163, 184);
    private static readonly WpfBrush BrushCyan = CreateFrozenBrush(56, 189, 248);

    private bool _isGameModeActive;
    private bool _isRecording;
    private bool _isBusy;
    private bool _isCompactMode;
    private bool _isClickThroughLocked;
    private bool _showMetrics = true;
    private bool _showFpsCounter = true;
    private bool _showFrameTimeMs = true;
    private double _hudOpacity = 0.90;
    private string _recordingTimeText = "00:00";
    private string _metricsSummary = HudMetricsFormatter.FormatMetricsSummary(0, 0, null, null);
    private string _cpuDisplayText = HudMetricsFormatter.FormatCpu(0);
    private string _ramDisplayText = HudMetricsFormatter.FormatRam(0);
    private string _gpuDisplayText = HudMetricsFormatter.FormatGpu(null, null);
    private bool _hasGpuTelemetry;
    private double _currentFps;
    private double _frameTimeMs;
    private string _fpsEngineStatusText = AppLocalizer.T("Initializing...", "초기화 중...");
    private string _fpsEngineTooltip = AppLocalizer.T("Live FPS Counter (Anti-Cheat Safe Zero-Injection)", "실시간 FPS 카운터 (안티치트 안전 무인젝션 방식)");
    private bool _canRestartAsAdmin = true;
    private int _detectedAiCount;
    private double _detectedAiMemoryMb;
    private int _savedSessionCount;
    private string _toastMessage = string.Empty;
    private bool _isToastVisible;

    private static WpfBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public bool IsGameModeActive
    {
        get => _isGameModeActive;
        set
        {
            if (SetProperty(ref _isGameModeActive, value))
            {
                OnPropertyChanged(nameof(OptimizeButtonLabel));
                OnPropertyChanged(nameof(StatusAccentBrush));
                OnPropertyChanged(nameof(StatusLabel));
            }
        }
    }

    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (SetProperty(ref _isRecording, value))
            {
                OnPropertyChanged(nameof(RecordButtonLabel));
                OnPropertyChanged(nameof(StatusAccentBrush));
                OnPropertyChanged(nameof(StatusLabel));
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public bool IsCompactMode
    {
        get => _isCompactMode;
        set
        {
            if (SetProperty(ref _isCompactMode, value))
                OnPropertyChanged(nameof(ExpandCollapseGlyph));
        }
    }

    public bool IsClickThroughLocked
    {
        get => _isClickThroughLocked;
        set
        {
            if (SetProperty(ref _isClickThroughLocked, value))
                OnPropertyChanged(nameof(LockGlyph));
        }
    }

    public bool ShowMetrics
    {
        get => _showMetrics;
        set => SetProperty(ref _showMetrics, value);
    }

    public bool ShowFpsCounter
    {
        get => _showFpsCounter;
        set => SetProperty(ref _showFpsCounter, value);
    }

    public bool ShowFrameTimeMs
    {
        get => _showFrameTimeMs;
        set
        {
            if (SetProperty(ref _showFrameTimeMs, value))
                OnPropertyChanged(nameof(FpsDisplayText));
        }
    }

    public double CurrentFps
    {
        get => _currentFps;
        set
        {
            if (SetProperty(ref _currentFps, value))
            {
                OnPropertyChanged(nameof(FpsDisplayText));
                OnPropertyChanged(nameof(FpsCompactText));
                OnPropertyChanged(nameof(FpsAccentBrush));
            }
        }
    }

    public double FrameTimeMs
    {
        get => _frameTimeMs;
        set
        {
            if (SetProperty(ref _frameTimeMs, value))
                OnPropertyChanged(nameof(FpsDisplayText));
        }
    }

    public string FpsDisplayText => HudMetricsFormatter.FormatFpsDisplay(CurrentFps, FrameTimeMs, ShowFrameTimeMs);

    public string FpsCompactText => HudMetricsFormatter.FormatFpsCompact(CurrentFps);

    public string FpsEngineStatusText
    {
        get => _fpsEngineStatusText;
        set => SetProperty(ref _fpsEngineStatusText, value);
    }

    public string FpsEngineTooltip
    {
        get => _fpsEngineTooltip;
        set => SetProperty(ref _fpsEngineTooltip, value);
    }

    public bool CanRestartAsAdmin
    {
        get => _canRestartAsAdmin;
        set => SetProperty(ref _canRestartAsAdmin, value);
    }

    public WpfBrush FpsAccentBrush => CurrentFps switch
    {
        >= 60 => BrushEmerald,
        >= 30 => BrushAmber,
        >= 1 => BrushCrimson,
        _ => BrushSlate
    };

    public double HudOpacity
    {
        get => _hudOpacity;
        set => SetProperty(ref _hudOpacity, Math.Clamp(value, 0.30, 1.0));
    }

    public string RecordingTimeText
    {
        get => _recordingTimeText;
        set
        {
            if (SetProperty(ref _recordingTimeText, value))
                OnPropertyChanged(nameof(RecordButtonLabel));
        }
    }

    public string MetricsSummary
    {
        get => _metricsSummary;
        set => SetProperty(ref _metricsSummary, value);
    }

    public string CpuDisplayText
    {
        get => _cpuDisplayText;
        private set => SetProperty(ref _cpuDisplayText, value);
    }

    public string RamDisplayText
    {
        get => _ramDisplayText;
        private set => SetProperty(ref _ramDisplayText, value);
    }

    public string GpuDisplayText
    {
        get => _gpuDisplayText;
        private set => SetProperty(ref _gpuDisplayText, value);
    }

    public bool HasGpuTelemetry
    {
        get => _hasGpuTelemetry;
        private set => SetProperty(ref _hasGpuTelemetry, value);
    }

    public void UpdateSystemMetrics(SystemMetrics metrics)
    {
        CpuDisplayText = HudMetricsFormatter.FormatCpu(metrics.CpuUsagePercent);
        RamDisplayText = HudMetricsFormatter.FormatRam(metrics.RamUsagePercent);

        if (metrics.GpuUsagePercent.HasValue)
        {
            HasGpuTelemetry = true;
            GpuDisplayText = HudMetricsFormatter.FormatGpu(metrics.GpuUsagePercent, metrics.GpuTempCelsius);
        }
        else if (HasGpuTelemetry)
        {
            // Keep the GPU column visible if GPU telemetry was previously detected so
            // transient nvidia-smi hiccups never collapse the HUD strip and shift buttons.
            GpuDisplayText = HudMetricsFormatter.FormatGpu(null, null);
        }

        MetricsSummary = HudMetricsFormatter.FormatMetricsSummary(
            metrics.CpuUsagePercent,
            metrics.RamUsagePercent,
            metrics.GpuUsagePercent,
            metrics.GpuTempCelsius);
    }

    public int DetectedAiCount
    {
        get => _detectedAiCount;
        set
        {
            if (SetProperty(ref _detectedAiCount, value))
                OnPropertyChanged(nameof(AiBadgeText));
        }
    }

    public double DetectedAiMemoryMb
    {
        get => _detectedAiMemoryMb;
        set
        {
            if (SetProperty(ref _detectedAiMemoryMb, value))
                OnPropertyChanged(nameof(AiBadgeText));
        }
    }

    public int SavedSessionCount
    {
        get => _savedSessionCount;
        set
        {
            if (SetProperty(ref _savedSessionCount, value))
            {
                OnPropertyChanged(nameof(RestoreButtonLabel));
                OnPropertyChanged(nameof(HasSavedSessions));
            }
        }
    }

    public bool HasSavedSessions => SavedSessionCount > 0 || IsGameModeActive;

    public string ToastMessage
    {
        get => _toastMessage;
        set => SetProperty(ref _toastMessage, value);
    }

    public bool IsToastVisible
    {
        get => _isToastVisible;
        set => SetProperty(ref _isToastVisible, value);
    }

    public string OptimizeButtonLabel => IsGameModeActive
        ? AppLocalizer.T("⚡ GameMode ON", "⚡ 게임모드 ON")
        : AppLocalizer.T("⚡ Optimize", "⚡ 최적화");

    public string RestoreButtonLabel => SavedSessionCount > 0
        ? AppLocalizer.T($"↺ Restore ({SavedSessionCount})", $"↺ AI 복구 ({SavedSessionCount})")
        : AppLocalizer.T("↺ Restore", "↺ 복구");

    public string RecordButtonLabel => IsRecording
        ? $"⏹ {RecordingTimeText}"
        : AppLocalizer.T("⏺ Rec", "⏺ 녹화");

    public string ExpandCollapseGlyph => IsCompactMode ? "⤢" : "▬";
    public string LockGlyph => IsClickThroughLocked ? "🔓" : "🔒";
    public string StatusLabel => IsRecording ? "REC" : IsGameModeActive ? "GAME" : "IDLE";

    public string AiBadgeText => HudMetricsFormatter.FormatAiBadge(DetectedAiCount, DetectedAiMemoryMb);

    public WpfBrush StatusAccentBrush => IsRecording
        ? BrushCrimson
        : IsGameModeActive
            ? BrushEmerald
            : BrushCyan;

    public void NotifyLocalizedPropertiesChanged()
    {
        OnPropertyChanged(nameof(OptimizeButtonLabel));
        OnPropertyChanged(nameof(RestoreButtonLabel));
        OnPropertyChanged(nameof(RecordButtonLabel));
    }

    public ObservableCollection<DetectedAiSession> RunningSessions { get; } = new();
    public ObservableCollection<SavedAiSessionEntry> SavedSessions { get; } = new();
    public ObservableCollection<string> ActivityLogs { get; } = new();

    public void AddLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        ActivityLogs.Insert(0, line);
        while (ActivityLogs.Count > 100)
            ActivityLogs.RemoveAt(ActivityLogs.Count - 1);
    }
}
