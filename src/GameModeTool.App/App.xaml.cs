using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using GameModeTool.App.Native;
using GameModeTool.App.Services;
using GameModeTool.App.ViewModels;
using GameModeTool.App.Views;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using WinForms = System.Windows.Forms;
using WpfApp = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace GameModeTool.App;

public partial class App : WpfApp
{
    private Mutex? _singleInstanceMutex;
    private WinForms.NotifyIcon? _trayIcon;
    private SettingsStore _settingsStore = null!;
    private SnapshotStore _snapshotStore = null!;
    private AppSettings _settings = null!;

    private ProcessInspector _processInspector = null!;
    private PowerPlanManager _powerPlanManager = null!;
    private AiSessionController _aiController = null!;
    private DiscordOptimizerService _discordOptimizer = null!;
    private GameOptimizerService _optimizer = null!;
    private ScreenshotService _screenshotService = null!;
    private ScreenRecorderService _recorderService = null!;
    private FfmpegInstallerService _ffmpegInstaller = null!;
    private GlobalHotkeyService _hotkeyService = null!;
    private SystemMonitorService _monitorService = null!;
    private FpsMonitorService _fpsMonitorService = null!;
    private GameAutoDetectorService _gameAutoDetector = null!;

    private HudViewModel _hudViewModel = null!;
    private HudWindow _hudWindow = null!;
    private DashboardWindow? _dashboardWindow;

    private DispatcherTimer _monitorTimer = null!;
    private DispatcherTimer _fpsTimer = null!;
    private DispatcherTimer _recordingTickTimer = null!;
    private bool _isMonitorPolling;
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Global\LederyCore_WindowsGameModeHUD", out bool createdNew);
        if (!createdNew)
        {
            WpfMessageBox.Show(
                "Windows GameMode HUD가 이미 실행 중입니다.\n시스템 트레이 아이콘 또는 단축키(Ctrl+Alt+H)를 확인해 주세요.",
                "GameMode HUD",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Core stores & settings
        _settingsStore = new SettingsStore();
        _snapshotStore = new SnapshotStore();
        _settings = _settingsStore.Load();

        // Native & Windows services
        _processInspector = new ProcessInspector();
        _powerPlanManager = new PowerPlanManager();
        _aiController = new AiSessionController(_processInspector);
        _discordOptimizer = new DiscordOptimizerService();
        _optimizer = new GameOptimizerService(_aiController, _powerPlanManager, _snapshotStore, _discordOptimizer);
        _screenshotService = new ScreenshotService();
        _recorderService = new ScreenRecorderService();
        _ffmpegInstaller = new FfmpegInstallerService();
        _hotkeyService = new GlobalHotkeyService();
        _monitorService = new SystemMonitorService();
        _fpsMonitorService = new FpsMonitorService();
        _gameAutoDetector = new GameAutoDetectorService();

        // ViewModel & initial snapshot state
        _hudViewModel = new HudViewModel();
        SyncSnapshotState();

        // HUD Window
        _hudWindow = new HudWindow(_hudViewModel, _settings.Hud);
        WireHudEvents();

        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        if (_settings.Hud.VisibleOnStartup)
        {
            _hudWindow.Show();
        }
        else
        {
            // Ensure HWND exists for GlobalHotkeys even when HUD starts hidden.
            _hudWindow.Show();
            _hudWindow.Hide();
        }

        // Register Global Hotkeys on HUD window handle
        _hotkeyService.Attach(_hudWindow.WindowHandle);
        _hotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
        RegisterHotkeysWithLog();

        // Tray Icon
        InitializeTrayIcon();

        // Recorder state events
        _recorderService.RecordingStateChanged += (_, isRec) =>
        {
            Dispatcher.Invoke(() =>
            {
                _hudViewModel.IsRecording = isRec;
                if (!isRec)
                    _hudViewModel.RecordingTimeText = "00:00";
            });
        };

        // Game auto-detector events
        _gameAutoDetector.WatchedGameStarted += async (_, gameName) =>
        {
            if (!_optimizer.IsGameModeActive)
            {
                _hudViewModel.AddLog($"게임 감지됨 ({gameName}) — 자동 최적화 실행");
                await RunOptimizeAsync();
            }
        };
        _gameAutoDetector.WatchedGameExited += async (_, gameName) =>
        {
            if (_optimizer.IsGameModeActive)
            {
                _hudViewModel.AddLog($"게임 종료됨 ({gameName}) — AI 세션 자동 복구 실행");
                await RunRestoreAsync();
            }
        };

        // Timers
        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _monitorTimer.Tick += async (_, _) => await PollSystemAndSessionsAsync();
        _monitorTimer.Start();

        _hudViewModel.CanRestartAsAdmin = !IsRunningAsAdministrator();
        if (_settings.Hud.ShowFpsCounter)
        {
            _fpsMonitorService.Start();
            _hudViewModel.FpsEngineStatusText = _fpsMonitorService.EngineStatusLabel;
            _hudViewModel.FpsEngineTooltip = _fpsMonitorService.EngineTooltip;
        }

        _fpsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _fpsTimer.Tick += (_, _) =>
        {
            if (_isShuttingDown || !_settings.Hud.ShowFpsCounter) return;
            var (fps, frameTimeMs, _) = _fpsMonitorService.Sample();
            _hudViewModel.CurrentFps = fps;
            _hudViewModel.FrameTimeMs = frameTimeMs;
            _hudViewModel.FpsEngineStatusText = _fpsMonitorService.EngineStatusLabel;
            _hudViewModel.FpsEngineTooltip = _fpsMonitorService.EngineTooltip;
        };
        _fpsTimer.Start();

        _recordingTickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _recordingTickTimer.Tick += (_, _) =>
        {
            if (_recorderService.IsRecording)
            {
                var elapsed = _recorderService.Elapsed;
                _hudViewModel.RecordingTimeText = elapsed.TotalHours >= 1
                    ? elapsed.ToString(@"hh\:mm\:ss")
                    : elapsed.ToString(@"mm\:ss");
            }
        };
        _recordingTickTimer.Start();

        // Initial async poll + FFmpeg probe
        _ = PollSystemAndSessionsAsync();
        _ = _recorderService.ProbeFfmpegAsync(_settings.Capture.FfmpegPath);

        if (!startMinimized)
        {
            ShowDashboardWindow();
        }

        _hudViewModel.AddLog("Windows GameMode HUD 시작 완료");
    }

    private void WireHudEvents()
    {
        _hudWindow.OptimizeRequested += async (_, _) => await ToggleOrRunOptimizeAsync();
        _hudWindow.RestoreRequested += async (_, _) => await RunRestoreAsync();
        _hudWindow.ScreenshotRequested += async (_, _) => await RunScreenshotAsync();
        _hudWindow.RecordToggleRequested += async (_, _) => await ToggleRecordingAsync();
        _hudWindow.OpenDashboardRequested += (_, _) => ShowDashboardWindow();
        _hudWindow.ClickThroughToggleRequested += (_, _) => ToggleClickThroughLock();
        _hudWindow.ExitRequested += (_, _) => ExitApplication();

        _hudWindow.PositionChanged += (_, pos) =>
        {
            _settings.Hud.Left = Math.Round(pos.Left, 1);
            _settings.Hud.Top = Math.Round(pos.Top, 1);
            _settingsStore.Save(_settings);
        };

        _hudWindow.CompactModeChanged += (_, isCompact) =>
        {
            _settings.Hud.IsCompactMode = isCompact;
            _settingsStore.Save(_settings);
        };
    }

    private void InitializeTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("⚙ 제어 센터 (대시보드) 열기", null, (_, _) => Dispatcher.Invoke(ShowDashboardWindow));
        menu.Items.Add("👁 HUD 표시 / 숨기기", null, (_, _) => Dispatcher.Invoke(ToggleHudVisibility));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("⚡ 게임 최적화 실행", null, (_, _) => Dispatcher.Invoke(async () => await RunOptimizeAsync()));
        menu.Items.Add("↺ AI 세션 일괄 복구", null, (_, _) => Dispatcher.Invoke(async () => await RunRestoreAsync()));
        menu.Items.Add("📷 즉시 스크린샷", null, (_, _) => Dispatcher.Invoke(async () => await RunScreenshotAsync()));
        menu.Items.Add("⏺ 영상 녹화 시작 / 중지", null, (_, _) => Dispatcher.Invoke(async () => await ToggleRecordingAsync()));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("⏻ 완전 종료", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "Windows GameMode HUD",
            Icon = LoadAppIcon(),
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowDashboardWindow);
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var streamInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fall through to programmatic fallback
        }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(13, 17, 23));
            using var pen = new Pen(Color.FromArgb(56, 189, 248), 2.5f);
            g.DrawEllipse(pen, 3, 3, 25, 25);
        }

        return Icon.FromHandle(bmp.GetHicon());
    }

    private void ShowDashboardWindow()
    {
        if (_dashboardWindow is null)
        {
            _dashboardWindow = new DashboardWindow(_hudViewModel, _settings, _recorderService, _ffmpegInstaller);
            _dashboardWindow.OptimizeRequested += async (_, _) => await RunOptimizeAsync();
            _dashboardWindow.RestoreRequested += async (_, _) => await RunRestoreAsync();
            _dashboardWindow.ScreenshotRequested += async (_, _) => await RunScreenshotAsync();
            _dashboardWindow.RecordToggleRequested += async (_, _) => await ToggleRecordingAsync();
            _dashboardWindow.ToggleHudRequested += (_, _) => ToggleHudVisibility();
            _dashboardWindow.RefreshSessionsRequested += async (_, _) => await PollSystemAndSessionsAsync();
            _dashboardWindow.ResetHudPositionRequested += (_, _) => _hudWindow.ResetPosition();
            _dashboardWindow.RestartAsAdminRequested += (_, _) => RestartAsAdministrator();
            _dashboardWindow.HudOpacityLiveChanged += (_, val) => _hudViewModel.HudOpacity = val;
            _dashboardWindow.SettingsSaved += (_, _) => ApplyAndPersistSettings();
            _dashboardWindow.ExitRequested += (_, _) => ExitApplication();

            _dashboardWindow.Closing += (_, args) =>
            {
                if (!_isShuttingDown && _settings.MinimizeToTrayOnClose)
                {
                    args.Cancel = true;
                    _dashboardWindow.Hide();
                }
            };
        }
        else
        {
            _dashboardWindow.LoadSettingsIntoUi();
        }

        _dashboardWindow.Show();
        if (_dashboardWindow.WindowState == WindowState.Minimized)
            _dashboardWindow.WindowState = WindowState.Normal;
        _dashboardWindow.Activate();
    }

    private void ApplyAndPersistSettings()
    {
        _settingsStore.Save(_settings);
        _hudWindow.ApplySettings(_settings.Hud);
        StartupManager.SetEnabled(_settings.StartWithWindows);
        RegisterHotkeysWithLog();
        _hudWindow.ShowToast("설정 저장 및 적용 완료");
        _hudViewModel.AddLog("설정 저장 및 적용됨");
    }

    private void RegisterHotkeysWithLog()
    {
        var errors = _hotkeyService.RegisterAll(_settings.Hotkeys);
        foreach (var err in errors)
        {
            _hudViewModel.AddLog($"[단축키 경고] {err}");
        }
    }

    private async void OnGlobalHotkeyPressed(object? sender, HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleOptimize:
                await ToggleOrRunOptimizeAsync();
                break;
            case HotkeyAction.RestoreAiSessions:
                await RunRestoreAsync();
                break;
            case HotkeyAction.ToggleHudVisibility:
                ToggleHudVisibility();
                break;
            case HotkeyAction.TakeScreenshot:
                await RunScreenshotAsync();
                break;
            case HotkeyAction.ToggleRecording:
                await ToggleRecordingAsync();
                break;
            case HotkeyAction.ToggleClickThrough:
                ToggleClickThroughLock();
                break;
        }
    }

    private async Task ToggleOrRunOptimizeAsync()
    {
        if (_optimizer.IsGameModeActive && _hudViewModel.DetectedAiCount == 0)
        {
            await RunRestoreAsync();
        }
        else
        {
            await RunOptimizeAsync();
        }
    }

    private async Task RunOptimizeAsync()
    {
        if (_hudViewModel.IsBusy) return;
        _hudViewModel.IsBusy = true;
        try
        {
            _hudWindow.ShowToast("AI 세션 정리 및 게임 최적화 진행 중...");
            var preselected = _hudViewModel.RunningSessions.Count > 0
                ? _hudViewModel.RunningSessions.ToList()
                : null;

            var result = await Task.Run(() => _optimizer.OptimizeAsync(_settings, preselected));
            foreach (var log in result.Logs)
                _hudViewModel.AddLog(log);

            SyncSnapshotState();
            await PollSystemAndSessionsAsync();
            _hudWindow.ShowToast(result.Summary);
        }
        catch (Exception ex)
        {
            _hudViewModel.AddLog($"[오류] 최적화 실패: {ex.Message}");
            _hudWindow.ShowToast($"최적화 오류: {ex.Message}");
        }
        finally
        {
            _hudViewModel.IsBusy = false;
        }
    }

    private async Task RunRestoreAsync()
    {
        if (_hudViewModel.IsBusy) return;
        _hudViewModel.IsBusy = true;
        try
        {
            _hudWindow.ShowToast("종료했던 AI 세션 일괄 복구 중...");
            var result = await Task.Run(() => _optimizer.RestoreAllAsync(_settings));
            foreach (var log in result.Logs)
                _hudViewModel.AddLog(log);

            SyncSnapshotState();
            await PollSystemAndSessionsAsync();
            _hudWindow.ShowToast(result.Summary);
        }
        catch (Exception ex)
        {
            _hudViewModel.AddLog($"[오류] 복구 실패: {ex.Message}");
            _hudWindow.ShowToast($"복구 오류: {ex.Message}");
        }
        finally
        {
            _hudViewModel.IsBusy = false;
        }
    }

    private async Task RunScreenshotAsync()
    {
        try
        {
            bool wasHudVisible = _hudWindow.IsVisible;
            if (_settings.Capture.HideHudDuringScreenshot && wasHudVisible)
            {
                _hudWindow.Hide();
                await Task.Delay(120);
            }

            string savedPath = await Task.Run(() => _screenshotService.Capture(_settings.Capture));

            if (_settings.Capture.HideHudDuringScreenshot && wasHudVisible)
            {
                _hudWindow.Show();
                _hudWindow.ApplyWindowStyles();
            }

            var msg = _settings.Capture.CopyScreenshotToClipboard
                ? $"스샷 저장 + 클립보드 복사: {Path.GetFileName(savedPath)}"
                : $"스샷 저장 완료: {Path.GetFileName(savedPath)}";

            _hudViewModel.AddLog(msg);
            _hudWindow.ShowToast(msg);

            if (_settings.Discord.AutoShareScreenshotsToWebhook &&
                !string.IsNullOrWhiteSpace(_settings.Discord.ScreenshotWebhookUrl))
            {
                _ = Task.Run(async () =>
                {
                    var (_, hookMsg) = await _discordOptimizer.SendScreenshotToWebhookAsync(
                        _settings.Discord.ScreenshotWebhookUrl!, savedPath);
                    Dispatcher.Invoke(() =>
                    {
                        _hudViewModel.AddLog(hookMsg);
                        _hudWindow.ShowToast(hookMsg);
                    });
                });
            }
        }
        catch (Exception ex)
        {
            _hudViewModel.AddLog($"[오류] 스크린샷 실패: {ex.Message}");
            _hudWindow.ShowToast($"스샷 오류: {ex.Message}");
        }
    }

    private async Task ToggleRecordingAsync()
    {
        if (_recorderService.IsRecording)
        {
            var (_, _, msg) = await _recorderService.StopRecordingAsync();
            _hudViewModel.AddLog(msg);
            _hudWindow.ShowToast(msg);
        }
        else
        {
            var (started, msg) = await _recorderService.StartRecordingAsync(_settings.Capture);
            _hudViewModel.AddLog(msg);
            _hudWindow.ShowToast(msg);
            if (!started)
            {
                ShowDashboardWindow();
            }
        }
    }

    private void ToggleHudVisibility()
    {
        if (_hudWindow.IsVisible)
        {
            _hudWindow.Hide();
            _settings.Hud.VisibleOnStartup = false;
        }
        else
        {
            _hudWindow.Show();
            _hudWindow.ApplyWindowStyles();
            _settings.Hud.VisibleOnStartup = true;
        }
        _settingsStore.Save(_settings);
    }

    private void ToggleClickThroughLock()
    {
        _settings.Hud.ClickThroughLocked = !_settings.Hud.ClickThroughLocked;
        _hudWindow.ApplySettings(_settings.Hud);
        _settingsStore.Save(_settings);

        var lockHotkey = _settings.Hotkeys.FirstOrDefault(h => h.Action == HotkeyAction.ToggleClickThrough)?.DisplayGesture ?? "Ctrl+Alt+L";
        var msg = _settings.Hud.ClickThroughLocked
            ? $"HUD 클릭 투과 잠금 ON (해제: {lockHotkey})"
            : "HUD 클릭 투과 잠금 OFF";

        _hudWindow.ShowToast(msg);
        _hudViewModel.AddLog(msg);
    }

    private async Task PollSystemAndSessionsAsync()
    {
        if (_isMonitorPolling || _isShuttingDown) return;
        _isMonitorPolling = true;
        try
        {
            var detected = await Task.Run(() => _aiController.DetectRunningSessions(_settings.AiRules));
            await Task.Run(() => _gameAutoDetector.Poll(_settings.Optimization));

            var totalAiMb = Math.Round(detected.Sum(s => s.WorkingSetBytes) / (1024.0 * 1024.0), 1);
            var metrics = await _monitorService.SampleAsync(detected.Count, totalAiMb, _gameAutoDetector.ActiveWatchedGame);

            // Preserve user's unchecked selection state for already-seen PIDs
            var uncheckedPids = new HashSet<int>(
                _hudViewModel.RunningSessions.Where(s => !s.SelectedForShutdown).Select(s => s.Pid));

            foreach (var item in detected)
            {
                if (uncheckedPids.Contains(item.Pid))
                    item.SelectedForShutdown = false;
            }

            _hudViewModel.RunningSessions.Clear();
            foreach (var item in detected)
                _hudViewModel.RunningSessions.Add(item);

            _hudViewModel.DetectedAiCount = detected.Count;
            _hudViewModel.DetectedAiMemoryMb = totalAiMb;
            _hudViewModel.UpdateSystemMetrics(metrics);
        }
        catch
        {
            // Keep monitoring resilient
        }
        finally
        {
            _isMonitorPolling = false;
        }
    }

    private void SyncSnapshotState()
    {
        var snap = _snapshotStore.Load();
        _hudViewModel.IsGameModeActive = snap?.IsGameModeActive == true;
        _hudViewModel.SavedSessions.Clear();
        if (snap is not null)
        {
            foreach (var s in snap.StoppedSessions)
                _hudViewModel.SavedSessions.Add(s);
        }
        _hudViewModel.SavedSessionCount = _hudViewModel.SavedSessions.Count;
    }

    private async void ExitApplication()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _monitorTimer.Stop();
        _fpsTimer.Stop();
        _recordingTickTimer.Stop();

        if (_recorderService.IsRecording)
        {
            await _recorderService.StopRecordingAsync();
        }

        _hotkeyService.Dispose();
        _fpsMonitorService.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _dashboardWindow?.Close();
        _hudWindow.Close();

        try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        Shutdown(0);
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private void RestartAsAdministrator()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            // Release the single-instance mutex before launching the elevated process so it starts cleanly.
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });

            ExitApplication();
        }
        catch
        {
            // User canceled UAC prompt — re-acquire mutex and keep running normally.
            _singleInstanceMutex = new Mutex(true, @"Global\LederyCore_WindowsGameModeHUD", out _);
            _hudWindow.ShowToast("관리자 권한 전환이 취소되었습니다 (DXGI FPS 모드로 계속 실행)");
        }
    }
}
