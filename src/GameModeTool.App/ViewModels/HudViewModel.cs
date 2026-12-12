using System.Collections.ObjectModel;
using System.Windows.Media;
using GameModeTool.Core.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace GameModeTool.App.ViewModels;

public sealed class HudViewModel : ObservableObject
{
    private bool _isGameModeActive;
    private bool _isRecording;
    private bool _isBusy;
    private bool _isCompactMode;
    private bool _isClickThroughLocked;
    private bool _showMetrics = true;
    private double _hudOpacity = 0.90;
    private string _recordingTimeText = "00:00";
    private string _metricsSummary = "CPU 0%  ·  RAM 0%";
    private int _detectedAiCount;
    private double _detectedAiMemoryMb;
    private int _savedSessionCount;
    private string _toastMessage = string.Empty;
    private bool _isToastVisible;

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

    public string OptimizeButtonLabel => IsGameModeActive ? "⚡ 게임모드 ON" : "⚡ 최적화";
    public string RestoreButtonLabel => SavedSessionCount > 0 ? $"↺ AI 복구 ({SavedSessionCount})" : "↺ 복구";
    public string RecordButtonLabel => IsRecording ? $"⏹ {RecordingTimeText}" : "⏺ 녹화";
    public string ExpandCollapseGlyph => IsCompactMode ? "⤢" : "▬";
    public string LockGlyph => IsClickThroughLocked ? "🔓" : "🔒";
    public string StatusLabel => IsRecording ? "REC" : IsGameModeActive ? "GAME" : "IDLE";

    public string AiBadgeText => DetectedAiCount > 0
        ? $"AI {DetectedAiCount} ({DetectedAiMemoryMb:F0}MB)"
        : "AI 0";

    public WpfBrush StatusAccentBrush => IsRecording
        ? new SolidColorBrush(WpfColor.FromRgb(239, 68, 68))
        : IsGameModeActive
            ? new SolidColorBrush(WpfColor.FromRgb(16, 185, 129))
            : new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));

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
