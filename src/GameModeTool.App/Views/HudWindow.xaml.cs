using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameModeTool.App.Native;
using GameModeTool.App.ViewModels;
using GameModeTool.Core.Models;
using WinForms = System.Windows.Forms;

namespace GameModeTool.App.Views;

public partial class HudWindow : Window
{
    private const double EdgeSnapThreshold = 18.0;
    private readonly HudViewModel _viewModel;
    private readonly DispatcherTimer _topMostTimer;
    private readonly DispatcherTimer _foregroundFollowUpTimer;
    private readonly DispatcherTimer _toastTimer;
    private HudSettings _hudSettings;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private Win32Interop.WinEventDelegate? _winEventCallback;
    private IntPtr _foregroundHook;
    private IntPtr _switchEndHook;
    private IntPtr _minimizeEndHook;
    private bool _isEnforcingTopMost;

    public event EventHandler? OptimizeRequested;
    public event EventHandler? RestoreRequested;
    public event EventHandler? ScreenshotRequested;
    public event EventHandler? RecordToggleRequested;
    public event EventHandler? OpenDashboardRequested;
    public event EventHandler? ClickThroughToggleRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler<(double Left, double Top)>? PositionChanged;
    public event EventHandler<bool>? CompactModeChanged;

    public HudWindow(HudViewModel viewModel, HudSettings hudSettings)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _hudSettings = hudSettings;
        DataContext = _viewModel;

        Left = hudSettings.Left;
        Top = hudSettings.Top;
        _viewModel.IsCompactMode = hudSettings.IsCompactMode;
        _viewModel.HudOpacity = hudSettings.Opacity;
        _viewModel.IsClickThroughLocked = hudSettings.ClickThroughLocked;
        _viewModel.ShowMetrics = hudSettings.ShowSystemMetrics;
        _viewModel.ShowFpsCounter = hudSettings.ShowFpsCounter;
        _viewModel.ShowFrameTimeMs = hudSettings.ShowFrameTimeMs;

        _topMostTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(hudSettings.TopMostEnforceIntervalMs, 250, 10000))
        };
        _topMostTimer.Tick += (_, _) => EnforceAlwaysOnTop(onlyIfOccluded: true);

        // Many games call SetWindowPos / resize 50-150ms after taking foreground focus;
        // a single-shot follow-up catches that transition without constant polling.
        _foregroundFollowUpTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _foregroundFollowUpTimer.Tick += (_, _) =>
        {
            _foregroundFollowUpTimer.Stop();
            EnforceAlwaysOnTop(onlyIfOccluded: true);
        };

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _viewModel.IsToastVisible = false;
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            EnsureOnScreen();
            if (_hudSettings.AlwaysOnTop)
            {
                InstallTopMostHooks();
                EnforceAlwaysOnTop(onlyIfOccluded: false);
                _topMostTimer.Start();
            }
        };
        Closed += (_, _) =>
        {
            _topMostTimer.Stop();
            _foregroundFollowUpTimer.Stop();
            _toastTimer.Stop();
            UninstallTopMostHooks();
            if (_hwndSource is not null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        };
    }

    public IntPtr WindowHandle => _hwnd;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        Win32Interop.ConfigureHudDwmAttributes(_hwnd);
        ApplyWindowStyles();
    }

    public void ApplySettings(HudSettings settings)
    {
        _hudSettings = settings;
        _viewModel.HudOpacity = settings.Opacity;
        _viewModel.IsCompactMode = settings.IsCompactMode;
        _viewModel.IsClickThroughLocked = settings.ClickThroughLocked;
        _viewModel.ShowMetrics = settings.ShowSystemMetrics;
        _viewModel.ShowFpsCounter = settings.ShowFpsCounter;
        _viewModel.ShowFrameTimeMs = settings.ShowFrameTimeMs;

        Topmost = settings.AlwaysOnTop;
        _topMostTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.TopMostEnforceIntervalMs, 250, 10000));

        if (settings.AlwaysOnTop)
        {
            InstallTopMostHooks();
            _topMostTimer.Start();
        }
        else
        {
            _topMostTimer.Stop();
            _foregroundFollowUpTimer.Stop();
            UninstallTopMostHooks();
        }

        ApplyWindowStyles();
    }

    public void ApplyWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32Interop.SetHudWindowStyles(_hwnd, _hudSettings.ClickThroughLocked, noActivate: true);
        EnforceAlwaysOnTop(onlyIfOccluded: false);
    }

    public void ResetPosition()
    {
        Left = 32;
        Top = 32;
        PositionChanged?.Invoke(this, (Left, Top));
    }

    public void ShowToast(string message)
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.ToastMessage = message;
            _viewModel.IsToastVisible = true;
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    private void EnforceAlwaysOnTop(bool onlyIfOccluded = true)
    {
        if (_hwnd == IntPtr.Zero || !IsVisible || _isEnforcingTopMost)
            return;

        _isEnforcingTopMost = true;
        try
        {
            Win32Interop.EnforceTopMost(_hwnd, _hudSettings.AlwaysOnTop, onlyIfOccluded);
        }
        finally
        {
            _isEnforcingTopMost = false;
        }
    }

    private void InstallTopMostHooks()
    {
        if (_foregroundHook != IntPtr.Zero)
            return;

        // Pure out-of-process WinEvent hooks (WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS):
        // zero DLL injection, zero game process access — 100% anti-cheat safe.
        _winEventCallback ??= OnSystemWinEvent;
        const uint flags = Win32Interop.WINEVENT_OUTOFCONTEXT | Win32Interop.WINEVENT_SKIPOWNPROCESS;

        _foregroundHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_FOREGROUND,
            Win32Interop.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventCallback,
            0, 0, flags);

        _switchEndHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_SWITCHEND,
            Win32Interop.EVENT_SYSTEM_SWITCHEND,
            IntPtr.Zero,
            _winEventCallback,
            0, 0, flags);

        _minimizeEndHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_MINIMIZEEND,
            Win32Interop.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero,
            _winEventCallback,
            0, 0, flags);
    }

    private void UninstallTopMostHooks()
    {
        if (_foregroundHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
        if (_switchEndHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_switchEndHook);
            _switchEndHook = IntPtr.Zero;
        }
        if (_minimizeEndHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_minimizeEndHook);
            _minimizeEndHook = IntPtr.Zero;
        }
    }

    private void OnSystemWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (!_hudSettings.AlwaysOnTop || !IsVisible || hwnd == _hwnd)
            return;

        EnforceAlwaysOnTop(onlyIfOccluded: true);
        _foregroundFollowUpTimer.Stop();
        _foregroundFollowUpTimer.Start();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_MOUSEACTIVATE)
        {
            // Keep game window focused & never minimize borderless games when clicking HUD buttons.
            handled = true;
            return new IntPtr(Win32Interop.MA_NOACTIVATE);
        }

        if (msg == Win32Interop.WM_WINDOWPOSCHANGING &&
            _hudSettings.AlwaysOnTop &&
            IsVisible &&
            !_isEnforcingTopMost &&
            lParam != IntPtr.Zero)
        {
            var wp = Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
            if ((wp.flags & Win32Interop.SWP_NOZORDER) == 0 && wp.hwndInsertAfter != Win32Interop.HWND_TOPMOST)
            {
                wp.hwndInsertAfter = Win32Interop.HWND_TOPMOST;
                Marshal.StructureToPtr(wp, lParam, fDeleteOld: false);
            }
        }
        else if (msg == Win32Interop.WM_DISPLAYCHANGE && IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                EnsureOnScreen();
                if (_hudSettings.AlwaysOnTop)
                    EnforceAlwaysOnTop(onlyIfOccluded: false);
            });
        }

        return IntPtr.Zero;
    }

    private void OnHudMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_hudSettings.ClickThroughLocked)
            return;

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                if (_hudSettings.SnapToScreenEdges)
                    SnapToNearestScreenEdge();
                PositionChanged?.Invoke(this, (Left, Top));
            }
            catch
            {
                // Ignore transient DragMove exception if mouse was released quickly
            }
        }
    }

    private void SnapToNearestScreenEdge()
    {
        var centerX = (int)(Left + ActualWidth / 2);
        var centerY = (int)(Top + ActualHeight / 2);
        var screen = WinForms.Screen.FromPoint(new System.Drawing.Point(centerX, centerY));
        var area = screen.WorkingArea;

        var dpiScale = VisualTreeHelper.GetDpi(this);
        double areaLeft = area.Left / dpiScale.DpiScaleX;
        double areaTop = area.Top / dpiScale.DpiScaleY;
        double areaRight = area.Right / dpiScale.DpiScaleX;
        double areaBottom = area.Bottom / dpiScale.DpiScaleY;

        if (Math.Abs(Left - areaLeft) <= EdgeSnapThreshold) Left = areaLeft + 8;
        if (Math.Abs(Top - areaTop) <= EdgeSnapThreshold) Top = areaTop + 8;
        if (Math.Abs((Left + ActualWidth) - areaRight) <= EdgeSnapThreshold) Left = areaRight - ActualWidth - 8;
        if (Math.Abs((Top + ActualHeight) - areaBottom) <= EdgeSnapThreshold) Top = areaBottom - ActualHeight - 8;
    }

    private void EnsureOnScreen()
    {
        var virtualWidth = SystemParameters.VirtualScreenWidth;
        var virtualHeight = SystemParameters.VirtualScreenHeight;
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;

        if (Left < virtualLeft - 50 || Left > virtualLeft + virtualWidth - 50 ||
            Top < virtualTop - 50 || Top > virtualTop + virtualHeight - 50)
        {
            Left = 32;
            Top = 32;
        }
    }

    private void OnOptimizeClick(object sender, RoutedEventArgs e) => OptimizeRequested?.Invoke(this, EventArgs.Empty);
    private void OnRestoreClick(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke(this, EventArgs.Empty);
    private void OnScreenshotClick(object sender, RoutedEventArgs e) => ScreenshotRequested?.Invoke(this, EventArgs.Empty);
    private void OnRecordClick(object sender, RoutedEventArgs e) => RecordToggleRequested?.Invoke(this, EventArgs.Empty);
    private void OnOpenDashboardClick(object sender, RoutedEventArgs e) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty);
    private void OnToggleClickThroughClick(object sender, RoutedEventArgs e) => ClickThroughToggleRequested?.Invoke(this, EventArgs.Empty);
    private void OnExitAppClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);

    private void OnToggleCompactClick(object sender, RoutedEventArgs e)
    {
        _viewModel.IsCompactMode = !_viewModel.IsCompactMode;
        CompactModeChanged?.Invoke(this, _viewModel.IsCompactMode);
    }
}
