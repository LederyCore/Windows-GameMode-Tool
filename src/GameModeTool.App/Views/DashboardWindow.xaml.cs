using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GameModeTool.App.Services;
using GameModeTool.App.ViewModels;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using WpfMessageBox = System.Windows.MessageBox;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace GameModeTool.App.Views;

public partial class DashboardWindow : Window
{
    private sealed record DiscordModeOption(DiscordActionMode Mode, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record LanguageOption(AppLanguage Language, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly HudViewModel _viewModel;
    private readonly AppSettings _settings;
    private readonly ScreenRecorderService _recorder;
    private readonly FfmpegInstallerService _ffmpegInstaller;
    private readonly Dictionary<HotkeyAction, HotkeyInputBox> _hotkeyBoxes = new();
    private AiSessionRule? _selectedRule;
    private bool _isLoadingUi;
    private bool _isInstallingFfmpeg;

    public event EventHandler? OptimizeRequested;
    public event EventHandler? RestoreRequested;
    public event EventHandler? ScreenshotRequested;
    public event EventHandler? RecordToggleRequested;
    public event EventHandler? ToggleHudRequested;
    public event EventHandler? RefreshSessionsRequested;
    public event EventHandler? ResetHudPositionRequested;
    public event EventHandler? RestartAsAdminRequested;
    public event EventHandler? SettingsSaved;
    public event EventHandler? ExitRequested;
    public event EventHandler<double>? HudOpacityLiveChanged;
    public event EventHandler<AppLanguage>? LanguageLiveChanged;

    public DashboardWindow(
        HudViewModel viewModel,
        AppSettings settings,
        ScreenRecorderService recorder,
        FfmpegInstallerService ffmpegInstaller)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _settings = settings;
        _recorder = recorder;
        _ffmpegInstaller = ffmpegInstaller;
        DataContext = _viewModel;

        InitializeDropdowns();
        LoadSettingsIntoUi();
        RefreshLocalizedDynamicUi();

        Loaded += async (_, _) => await RefreshFfmpegStatusAsync();
    }

    private static DiscordModeOption[] BuildDiscordModeOptions() => new[]
    {
        new DiscordModeOption(DiscordActionMode.KeepRunning,
            AppLocalizer.T("Keep Running (No changes)", "유지 (변경 안 함)")),
        new DiscordModeOption(DiscordActionMode.LowPriorityAndTrim,
            AppLocalizer.T("Keep Voice + Low Load (Lower priority & trim RAM)", "음성 유지 + 저부하 모드 (우선순위 낮춤 & RAM 정리)")),
        new DiscordModeOption(DiscordActionMode.CloseAndRestore,
            AppLocalizer.T("Close Completely & Auto-Relaunch on Restore", "완전 종료 후 복구 시 자동 재실행"))
    };

    private static LanguageOption[] BuildLanguageOptions() => new[]
    {
        new LanguageOption(AppLanguage.Auto, AppLocalizer.T("Auto (System Language)", "자동 (시스템 언어)")),
        new LanguageOption(AppLanguage.English, "English"),
        new LanguageOption(AppLanguage.Korean, "한국어 (Korean)")
    };

    private void InitializeDropdowns()
    {
        RuleCategoryCombo.ItemsSource = Enum.GetValues<AiSessionCategory>();
        RuleStrategyCombo.ItemsSource = Enum.GetValues<RestoreStrategy>();

        RefreshDiscordDropdown();
        RefreshLanguageDropdown();
        RefreshMonitorsDropdown();

        RecEncoderCombo.ItemsSource = Enum.GetValues<VideoEncoderPreference>();
        RecBackendCombo.ItemsSource = Enum.GetValues<CaptureBackend>();
        RecQualityCombo.ItemsSource = Enum.GetValues<VideoQualityPreset>();
        RecFpsCombo.ItemsSource = new[] { 30, 60, 120 };

        ShotModeCombo.ItemsSource = Enum.GetValues<ScreenshotCaptureMode>();
        ShotFormatCombo.ItemsSource = new[] { "png", "jpg" };
    }

    private void RefreshDiscordDropdown()
    {
        var currentMode = (DiscordActionCombo.SelectedItem as DiscordModeOption)?.Mode ?? _settings.Discord.ActionDuringGameMode;
        var opts = BuildDiscordModeOptions();
        DiscordActionCombo.ItemsSource = opts;
        DiscordActionCombo.SelectedItem = opts.FirstOrDefault(o => o.Mode == currentMode) ?? opts[1];
    }

    private void RefreshLanguageDropdown()
    {
        var currentLang = (LanguageCombo.SelectedItem as LanguageOption)?.Language ?? _settings.Language;
        var opts = BuildLanguageOptions();
        LanguageCombo.ItemsSource = opts;
        LanguageCombo.SelectedItem = opts.FirstOrDefault(o => o.Language == currentLang) ?? opts[0];
    }

    private void RefreshMonitorsDropdown()
    {
        var monitors = ScreenRecorderService.ListAvailableMonitors();
        RecMonitorCombo.ItemsSource = monitors;
        RecMonitorCombo.SelectedItem = monitors.FirstOrDefault(m => m.Index == _settings.Capture.MonitorIndex)
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault();
    }

    public void RefreshLocalizedDynamicUi()
    {
        _isLoadingUi = true;
        try
        {
            ColStop.Header = AppLocalizer.T("Stop", "종료");
            ColAiSession.Header = AppLocalizer.T("AI Session", "AI 세션");
            ColCategory.Header = AppLocalizer.T("Category", "분류");
            ColRam.Header = AppLocalizer.T("RAM (MB)", "RAM(MB)");
            ColLocation.Header = AppLocalizer.T("Working Folder / Path", "작업 폴더 / 위치");

            RefreshDiscordDropdown();
            RefreshLanguageDropdown();
            RefreshMonitorsDropdown();
            BuildHotkeyRows();
            FooterStatusText.Text = AppLocalizer.T(
                @"Settings are saved to %LocalAppData%\GameModeTool\settings.json when you click Save.",
                @"설정은 자동 또는 저장 버튼 클릭 시 %LocalAppData%\GameModeTool\settings.json에 저장됩니다.");
            _ = RefreshFfmpegStatusAsync();
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    public void LoadSettingsIntoUi()
    {
        _isLoadingUi = true;
        try
        {
            // AI Rules
            RulesListBox.ItemsSource = null;
            RulesListBox.ItemsSource = _settings.AiRules;
            if (_settings.AiRules.Count > 0 && _selectedRule is null)
                RulesListBox.SelectedIndex = 0;

            // Optimization
            OptGameModeCheck.IsChecked = _settings.Optimization.EnableWindowsGameMode;
            OptPowerPlanCheck.IsChecked = _settings.Optimization.SwitchToHighPerformancePowerPlan;
            OptUltimatePowerCheck.IsChecked = _settings.Optimization.PreferUltimatePerformancePlan;
            OptTrimRamCheck.IsChecked = _settings.Optimization.TrimBackgroundMemory;
            OptBoostGameCheck.IsChecked = _settings.Optimization.BoostForegroundGamePriority;
            OptUseWtCheck.IsChecked = _settings.Optimization.OpenCliInWindowsTerminal;
            OptGroupTabsCheck.IsChecked = _settings.Optimization.GroupRestoredCliTabs;
            OptServicesBox.Text = string.Join(", ", _settings.Optimization.ServicesToPause);

            // Discord
            var discordOpts = DiscordActionCombo.ItemsSource as DiscordModeOption[] ?? BuildDiscordModeOptions();
            DiscordActionCombo.SelectedItem = discordOpts.FirstOrDefault(o => o.Mode == _settings.Discord.ActionDuringGameMode)
                ?? discordOpts[1];
            DiscordWebhookCheck.IsChecked = _settings.Discord.AutoShareScreenshotsToWebhook;
            DiscordWebhookUrlBox.Text = _settings.Discord.ScreenshotWebhookUrl ?? string.Empty;

            OptAutoOptimizeCheck.IsChecked = _settings.Optimization.AutoOptimizeOnGameLaunch;
            OptAutoRestoreCheck.IsChecked = _settings.Optimization.AutoRestoreOnGameExit;
            OptWatchedGamesBox.Text = string.Join(Environment.NewLine, _settings.Optimization.WatchedGameProcesses);

            // Capture & Recording
            RecFfmpegPathBox.Text = _settings.Capture.FfmpegPath;
            RefreshMonitorsDropdown();
            RecEncoderCombo.SelectedItem = _settings.Capture.EncoderPreference;
            RecBackendCombo.SelectedItem = _settings.Capture.CaptureBackend;
            RecFpsCombo.SelectedItem = _settings.Capture.FrameRate;
            RecQualityCombo.SelectedItem = _settings.Capture.QualityPreset;
            RecCursorCheck.IsChecked = _settings.Capture.DrawMouseCursor;
            RecAudioCheck.IsChecked = _settings.Capture.CaptureSystemAudio;
            RecAudioDeviceCombo.Text = _settings.Capture.AudioDeviceName ?? string.Empty;
            RecDirBox.Text = _settings.Capture.RecordingsDirectory;

            ShotModeCombo.SelectedItem = _settings.Capture.ScreenshotMode;
            ShotFormatCombo.SelectedItem = _settings.Capture.ScreenshotFormat;
            ShotClipboardCheck.IsChecked = _settings.Capture.CopyScreenshotToClipboard;
            ShotHideHudCheck.IsChecked = _settings.Capture.HideHudDuringScreenshot;
            ShotDirBox.Text = _settings.Capture.ScreenshotsDirectory;

            // HUD, Language & Startup
            var langOpts = LanguageCombo.ItemsSource as LanguageOption[] ?? BuildLanguageOptions();
            LanguageCombo.SelectedItem = langOpts.FirstOrDefault(o => o.Language == _settings.Language) ?? langOpts[0];

            HudOpacitySlider.Value = _settings.Hud.Opacity;
            HudOpacityLabel.Text = $"{Math.Round(_settings.Hud.Opacity * 100)}%";
            HudTopMostCheck.IsChecked = _settings.Hud.AlwaysOnTop;
            HudEdgeSnapCheck.IsChecked = _settings.Hud.SnapToScreenEdges;
            HudCompactCheck.IsChecked = _settings.Hud.IsCompactMode;
            HudMetricsCheck.IsChecked = _settings.Hud.ShowSystemMetrics;
            HudFpsCheck.IsChecked = _settings.Hud.ShowFpsCounter;
            HudFrameTimeCheck.IsChecked = _settings.Hud.ShowFrameTimeMs;
            HudClickThroughCheck.IsChecked = _settings.Hud.ClickThroughLocked;
            StartupCheck.IsChecked = _settings.StartWithWindows;
            MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTrayOnClose;

            BuildHotkeyRows();
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void BuildHotkeyRows()
    {
        HotkeysContainer.Children.Clear();
        _hotkeyBoxes.Clear();

        foreach (var binding in _settings.Hotkeys)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock
            {
                Text = HotkeyBinding.GetActionLabel(binding.Action),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(label, 0);

            var box = new HotkeyInputBox { BindingData = binding };
            Grid.SetColumn(box, 1);

            row.Children.Add(label);
            row.Children.Add(box);
            HotkeysContainer.Children.Add(row);
            _hotkeyBoxes[binding.Action] = box;
        }
    }

    private void SaveUiToSettings()
    {
        // Optimization
        _settings.Optimization.EnableWindowsGameMode = OptGameModeCheck.IsChecked == true;
        _settings.Optimization.SwitchToHighPerformancePowerPlan = OptPowerPlanCheck.IsChecked == true;
        _settings.Optimization.PreferUltimatePerformancePlan = OptUltimatePowerCheck.IsChecked == true;
        _settings.Optimization.TrimBackgroundMemory = OptTrimRamCheck.IsChecked == true;
        _settings.Optimization.BoostForegroundGamePriority = OptBoostGameCheck.IsChecked == true;
        _settings.Optimization.OpenCliInWindowsTerminal = OptUseWtCheck.IsChecked == true;
        _settings.Optimization.GroupRestoredCliTabs = OptGroupTabsCheck.IsChecked == true;

        _settings.Optimization.ServicesToPause = OptServicesBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        // Discord
        if (DiscordActionCombo.SelectedItem is DiscordModeOption discordOpt)
            _settings.Discord.ActionDuringGameMode = discordOpt.Mode;
        _settings.Discord.AutoShareScreenshotsToWebhook = DiscordWebhookCheck.IsChecked == true;
        _settings.Discord.ScreenshotWebhookUrl = string.IsNullOrWhiteSpace(DiscordWebhookUrlBox.Text)
            ? null
            : DiscordWebhookUrlBox.Text.Trim();

        _settings.Optimization.AutoOptimizeOnGameLaunch = OptAutoOptimizeCheck.IsChecked == true;
        _settings.Optimization.AutoRestoreOnGameExit = OptAutoRestoreCheck.IsChecked == true;
        _settings.Optimization.WatchedGameProcesses = OptWatchedGamesBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        // Capture & Recording
        _settings.Capture.FfmpegPath = string.IsNullOrWhiteSpace(RecFfmpegPathBox.Text) ? "ffmpeg" : RecFfmpegPathBox.Text.Trim();
        if (RecMonitorCombo.SelectedItem is MonitorOption monOpt) _settings.Capture.MonitorIndex = monOpt.Index;
        if (RecEncoderCombo.SelectedItem is VideoEncoderPreference enc) _settings.Capture.EncoderPreference = enc;
        if (RecBackendCombo.SelectedItem is CaptureBackend backend) _settings.Capture.CaptureBackend = backend;
        if (RecFpsCombo.SelectedItem is int fps) _settings.Capture.FrameRate = fps;
        if (RecQualityCombo.SelectedItem is VideoQualityPreset quality) _settings.Capture.QualityPreset = quality;
        _settings.Capture.DrawMouseCursor = RecCursorCheck.IsChecked == true;
        _settings.Capture.CaptureSystemAudio = RecAudioCheck.IsChecked == true;
        _settings.Capture.AudioDeviceName = string.IsNullOrWhiteSpace(RecAudioDeviceCombo.Text) ? null : RecAudioDeviceCombo.Text.Trim();
        _settings.Capture.RecordingsDirectory = RecDirBox.Text.Trim();

        if (ShotModeCombo.SelectedItem is ScreenshotCaptureMode shotMode) _settings.Capture.ScreenshotMode = shotMode;
        if (ShotFormatCombo.SelectedItem is string shotFmt) _settings.Capture.ScreenshotFormat = shotFmt;
        _settings.Capture.CopyScreenshotToClipboard = ShotClipboardCheck.IsChecked == true;
        _settings.Capture.HideHudDuringScreenshot = ShotHideHudCheck.IsChecked == true;
        _settings.Capture.ScreenshotsDirectory = ShotDirBox.Text.Trim();

        // HUD, Language & Startup
        if (LanguageCombo.SelectedItem is LanguageOption langOpt)
            _settings.Language = langOpt.Language;
        _settings.Hud.Opacity = Math.Round(HudOpacitySlider.Value, 2);
        _settings.Hud.AlwaysOnTop = HudTopMostCheck.IsChecked == true;
        _settings.Hud.SnapToScreenEdges = HudEdgeSnapCheck.IsChecked == true;
        _settings.Hud.IsCompactMode = HudCompactCheck.IsChecked == true;
        _settings.Hud.ShowSystemMetrics = HudMetricsCheck.IsChecked == true;
        _settings.Hud.ShowFpsCounter = HudFpsCheck.IsChecked == true;
        _settings.Hud.ShowFrameTimeMs = HudFrameTimeCheck.IsChecked == true;
        _settings.Hud.ClickThroughLocked = HudClickThroughCheck.IsChecked == true;
        _settings.StartWithWindows = StartupCheck.IsChecked == true;
        _settings.MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true;
    }

    private async Task RefreshFfmpegStatusAsync()
    {
        FfmpegStatusText.Text = AppLocalizer.T("FFmpeg Status: Checking...", "FFmpeg 상태: 확인 중...");
        var path = string.IsNullOrWhiteSpace(RecFfmpegPathBox.Text) ? _settings.Capture.FfmpegPath : RecFfmpegPathBox.Text;
        var (_, summary, _) = await _recorder.ProbeFfmpegAsync(path);
        FfmpegStatusText.Text = AppLocalizer.T($"FFmpeg Status: {summary}", $"FFmpeg 상태: {summary}");
    }

    private void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedRule = RulesListBox.SelectedItem as AiSessionRule;
        if (_selectedRule is null) return;

        RuleNameBox.Text = _selectedRule.DisplayName;
        RuleCategoryCombo.SelectedItem = _selectedRule.Category;
        RuleProcessesBox.Text = string.Join(", ", _selectedRule.ProcessNames);
        RuleKeywordsBox.Text = string.Join(", ", _selectedRule.CommandLineKeywords);
        RuleStrategyCombo.SelectedItem = _selectedRule.RestoreStrategy;
        RuleRestoreCmdBox.Text = _selectedRule.RestoreCommand ?? string.Empty;
        RuleServiceBox.Text = _selectedRule.ServiceName ?? string.Empty;
        RuleGracefulCheck.IsChecked = _selectedRule.GracefulCloseFirst;
    }

    private void OnApplyRuleEditClick(object sender, RoutedEventArgs e)
    {
        if (_selectedRule is null) return;
        _selectedRule.DisplayName = RuleNameBox.Text.Trim();
        if (RuleCategoryCombo.SelectedItem is AiSessionCategory cat) _selectedRule.Category = cat;
        _selectedRule.ProcessNames = RuleProcessesBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        _selectedRule.CommandLineKeywords = RuleKeywordsBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (RuleStrategyCombo.SelectedItem is RestoreStrategy strat) _selectedRule.RestoreStrategy = strat;
        _selectedRule.RestoreCommand = string.IsNullOrWhiteSpace(RuleRestoreCmdBox.Text) ? null : RuleRestoreCmdBox.Text.Trim();
        _selectedRule.ServiceName = string.IsNullOrWhiteSpace(RuleServiceBox.Text) ? null : RuleServiceBox.Text.Trim();
        _selectedRule.GracefulCloseFirst = RuleGracefulCheck.IsChecked == true;

        RulesListBox.Items.Refresh();
        FooterStatusText.Text = AppLocalizer.T(
            $"Updated rule '{_selectedRule.DisplayName}' — click 'Save & Apply Settings' below to persist.",
            $"규칙 '{_selectedRule.DisplayName}' 수정됨 — 하단 '설정 저장 및 적용'을 눌러 저장하세요.");
    }

    private void OnAddRuleClick(object sender, RoutedEventArgs e)
    {
        var newRule = new AiSessionRule
        {
            DisplayName = AppLocalizer.T("New AI Session Rule", "새 AI 세션 규칙"),
            Category = AiSessionCategory.Custom,
            ProcessNames = new() { "my-ai-tool" },
            RestoreStrategy = RestoreStrategy.Executable
        };
        _settings.AiRules.Add(newRule);
        RulesListBox.Items.Refresh();
        RulesListBox.SelectedItem = newRule;
    }

    private void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (_selectedRule is null) return;
        _settings.AiRules.Remove(_selectedRule);
        _selectedRule = null;
        RulesListBox.Items.Refresh();
        if (_settings.AiRules.Count > 0)
            RulesListBox.SelectedIndex = 0;
    }

    private void OnResetRulesClick(object sender, RoutedEventArgs e)
    {
        _settings.AiRules = DefaultRulesProvider.CreateDefaultRules();
        RulesListBox.ItemsSource = null;
        RulesListBox.ItemsSource = _settings.AiRules;
        if (_settings.AiRules.Count > 0)
            RulesListBox.SelectedIndex = 0;
        FooterStatusText.Text = AppLocalizer.T(
            "AI session rules have been reset to default presets.",
            "AI 세션 규칙이 기본 프리셋으로 복원되었습니다.");
    }

    private void OnResetHotkeysClick(object sender, RoutedEventArgs e)
    {
        _settings.Hotkeys = DefaultRulesProvider.CreateDefaultHotkeys();
        BuildHotkeyRows();
        FooterStatusText.Text = AppLocalizer.T(
            "Global hotkeys have been reset to defaults.",
            "전역 단축키가 기본값으로 복원되었습니다.");
    }

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        if (LanguageCombo.SelectedItem is LanguageOption opt)
        {
            _settings.Language = opt.Language;
            LanguageLiveChanged?.Invoke(this, opt.Language);
        }
    }

    private void OnHudOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoadingUi) return;
        HudOpacityLabel.Text = $"{Math.Round(e.NewValue * 100)}%";
        HudOpacityLiveChanged?.Invoke(this, e.NewValue);
    }

    private async void OnProbeFfmpegClick(object sender, RoutedEventArgs e) => await RefreshFfmpegStatusAsync();

    private async void OnInstallFfmpegClick(object sender, RoutedEventArgs e)
    {
        if (_isInstallingFfmpeg) return;
        _isInstallingFfmpeg = true;
        InstallFfmpegBtn.IsEnabled = false;
        FfmpegInstallProgress.Visibility = Visibility.Visible;
        FfmpegInstallProgress.Value = 0;

        try
        {
            var progress = new Progress<(int Percent, string Status)>(p =>
            {
                FfmpegInstallProgress.Value = p.Percent;
                FfmpegStatusText.Text = p.Status;
                FooterStatusText.Text = p.Status;
            });

            var (success, installedPath, message) = await _ffmpegInstaller.DownloadAndInstallAsync(progress);
            FooterStatusText.Text = message;

            if (success && !string.IsNullOrWhiteSpace(installedPath))
            {
                RecFfmpegPathBox.Text = installedPath;
                _settings.Capture.FfmpegPath = installedPath;
                SettingsSaved?.Invoke(this, EventArgs.Empty);
                await RefreshFfmpegStatusAsync();
            }
            else
            {
                WpfMessageBox.Show(
                    message,
                    AppLocalizer.T("FFmpeg Install Failed", "FFmpeg 설치 실패"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        finally
        {
            _isInstallingFfmpeg = false;
            InstallFfmpegBtn.IsEnabled = true;
            FfmpegInstallProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnBrowseFfmpegClick(object sender, RoutedEventArgs e)
    {
        var dialog = new WpfOpenFileDialog
        {
            Filter = AppLocalizer.T(
                "FFmpeg Executable (ffmpeg.exe)|ffmpeg.exe|Executable (*.exe)|*.exe",
                "FFmpeg 실행 파일 (ffmpeg.exe)|ffmpeg.exe|실행 파일 (*.exe)|*.exe"),
            Title = AppLocalizer.T("Select ffmpeg.exe", "ffmpeg.exe 선택")
        };
        if (dialog.ShowDialog() == true)
        {
            RecFfmpegPathBox.Text = dialog.FileName;
        }
    }

    private void OnRefreshMonitorsClick(object sender, RoutedEventArgs e)
    {
        RefreshMonitorsDropdown();
        FooterStatusText.Text = AppLocalizer.T(
            $"Refreshed connected monitors ({RecMonitorCombo.Items.Count} found).",
            $"연결된 모니터 목록을 갱신했습니다 ({RecMonitorCombo.Items.Count}개 항목).");
    }

    private async void OnScanAudioClick(object sender, RoutedEventArgs e)
    {
        var devices = await _recorder.ListAudioDevicesAsync(RecFfmpegPathBox.Text);
        RecAudioDeviceCombo.ItemsSource = devices;
        if (devices.Count > 0)
        {
            RecAudioDeviceCombo.SelectedIndex = 0;
            FooterStatusText.Text = AppLocalizer.T(
                $"Detected {devices.Count} audio device(s).",
                $"오디오 장치 {devices.Count}개 감지됨");
        }
        else
        {
            FooterStatusText.Text = AppLocalizer.T(
                "No DirectShow audio devices found or FFmpeg is not installed.",
                "감지된 DirectShow 오디오 장치가 없거나 FFmpeg가 미설치 상태입니다.");
        }
    }

    private void OnOpenRecordingsDirClick(object sender, RoutedEventArgs e) => OpenDirectory(RecDirBox.Text);
    private void OnOpenScreenshotsDirClick(object sender, RoutedEventArgs e) => OpenDirectory(ShotDirBox.Text);

    private static void OpenDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }

    private void OnSaveSettingsClick(object sender, RoutedEventArgs e)
    {
        SaveUiToSettings();
        SettingsSaved?.Invoke(this, EventArgs.Empty);
        FooterStatusText.Text = AppLocalizer.T(
            $"[{DateTime.Now:HH:mm:ss}] Settings saved and applied to HUD & hotkeys.",
            $"[{DateTime.Now:HH:mm:ss}] 설정이 저장되고 HUD/단축키에 즉시 적용되었습니다.");
    }

    private void OnOptimizeClick(object sender, RoutedEventArgs e) => OptimizeRequested?.Invoke(this, EventArgs.Empty);
    private void OnRestoreClick(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke(this, EventArgs.Empty);
    private void OnScreenshotClick(object sender, RoutedEventArgs e) => ScreenshotRequested?.Invoke(this, EventArgs.Empty);
    private void OnRecordClick(object sender, RoutedEventArgs e) => RecordToggleRequested?.Invoke(this, EventArgs.Empty);
    private void OnToggleHudClick(object sender, RoutedEventArgs e) => ToggleHudRequested?.Invoke(this, EventArgs.Empty);
    private void OnRefreshSessionsClick(object sender, RoutedEventArgs e) => RefreshSessionsRequested?.Invoke(this, EventArgs.Empty);
    private void OnResetHudPositionClick(object sender, RoutedEventArgs e) => ResetHudPositionRequested?.Invoke(this, EventArgs.Empty);
    private void OnRestartAsAdminClick(object sender, RoutedEventArgs e) => RestartAsAdminRequested?.Invoke(this, EventArgs.Empty);
    private void OnExitAppClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);
}
