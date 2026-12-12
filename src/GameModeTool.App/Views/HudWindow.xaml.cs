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
    private readonly DispatcherTimer _toastTimer;
    private HudSettings _hudSettings;
    private IntPtr _hwnd;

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
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(hudSettings.TopMostEnforceIntervalMs, 500, 10000))
        };
        _topMostTimer.Tick += (_, _) => EnforceAlwaysOnTop();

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
                _topMostTimer.Start();
        };
        Closed += (_, _) =>
        {
            _topMostTimer.Stop();
            _toastTimer.Stop();
        };
    }

    public IntPtr WindowHandle => _hwnd;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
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
        _topMostTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.TopMostEnforceIntervalMs, 500, 10000));

        if (settings.AlwaysOnTop)
            _topMostTimer.Start();
        else
            _topMostTimer.Stop();

        ApplyWindowStyles();
    }

    public void ApplyWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32Interop.SetHudWindowStyles(_hwnd, _hudSettings.ClickThroughLocked, noActivate: true);
        Win32Interop.EnforceTopMost(_hwnd, _hudSettings.AlwaysOnTop);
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

    private void EnforceAlwaysOnTop()
    {
        if (_hwnd != IntPtr.Zero && IsVisible && _hudSettings.AlwaysOnTop)
        {
            Win32Interop.EnforceTopMost(_hwnd, true);
        }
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
