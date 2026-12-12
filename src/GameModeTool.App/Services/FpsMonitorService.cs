using System.Diagnostics;
using System.Runtime.InteropServices;
using GameModeTool.App.Native;

using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

public enum FpsEngineMode
{
    Initializing,
    EtwPresentMon,
    DxgiOutputDuplication,
    DwmTimingFallback
}

/// <summary>
/// Anti-cheat safe, zero-injection real-time game FPS monitor with 3-tier automatic selection:
/// 1. Windows ETW PresentMon-style trace (DXGI / D3D9 / DxgKrnl) when Admin or Performance Log Users
/// 2. DXGI Desktop Duplication frame counter (no Admin required, zero texture copy, per-monitor)
/// 3. DWM composition timing fallback (for RDP / unsupported headless sessions)
/// </summary>
public sealed class FpsMonitorService : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct UNSIGNED_RATIO
    {
        public uint uiNumerator;
        public uint uiDenominator;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct DWM_TIMING_INFO
    {
        public uint cbSize;
        public UNSIGNED_RATIO rateRefresh;
        public ulong qpcRefreshPeriod;
        public UNSIGNED_RATIO rateCompose;
        public ulong qpcVBlank;
        public ulong cRefresh;
        public uint cDXRefresh;
        public ulong qpcCompose;
        public ulong cFrame;
        public uint cDXPresent;
        public ulong cRefreshFrame;
        public ulong cFrameSubmitted;
        public uint cDXPresentSubmitted;
        public ulong cFrameConfirmed;
        public uint cDXPresentConfirmed;
        public ulong cRefreshConfirmed;
        public uint cDXRefreshConfirmed;
        public ulong cFramesLate;
        public uint cFramesOutstanding;
        public ulong cFrameDisplayed;
        public ulong qpcFrameDisplayed;
        public ulong cRefreshFrameDisplayed;
        public ulong cFrameComplete;
        public ulong qpcFrameComplete;
        public ulong cFramePending;
        public ulong qpcFramePending;
        public ulong cFramesDisplayed;
        public ulong cFramesComplete;
        public ulong cFramesPending;
        public ulong cFramesAvailable;
        public ulong cFramesDropped;
        public ulong cFramesMissed;
        public ulong cRefreshNextDisplayed;
        public ulong cRefreshNextPresented;
        public ulong cRefreshesDisplayed;
        public ulong cRefreshesPresented;
        public ulong cRefreshStarted;
        public ulong cPixelsReceived;
        public ulong cPixelsDrawn;
        public ulong cBuffersEmpty;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DWM_TIMING_INFO pTimingInfo);

    private readonly EtwFpsProvider _etwProvider = new();
    private readonly DxgiDuplicationFpsProvider _dxgiProvider = new();
    private readonly int _selfPid = Environment.ProcessId;

    private bool _started;
    private bool _disposed;
    private ulong _lastDwmFrames;
    private long _lastDwmTimestamp;
    private bool _hasDwmBaseline;
    private double _smoothedDwmFps;
    private double _monitorHz = 60.0;

    public FpsEngineMode ActiveEngine
    {
        get
        {
            if (_etwProvider.IsActive)
                return FpsEngineMode.EtwPresentMon;
            if (_dxgiProvider.IsActive)
                return FpsEngineMode.DxgiOutputDuplication;
            return _started ? FpsEngineMode.DwmTimingFallback : FpsEngineMode.Initializing;
        }
    }

    public string EngineStatusLabel => ActiveEngine switch
    {
        FpsEngineMode.EtwPresentMon => AppLocalizer.T(
            "ETW PresentMon (Per-Process · Zero-Injection)",
            "ETW PresentMon (프로세스 실측 · 무인젝션)"),
        FpsEngineMode.DxgiOutputDuplication => AppLocalizer.T(
            "DXGI Output Frame Counter (Standard User · Zero-Injection)",
            "DXGI 출력 프레임 감지 (무권한 · 무인젝션)"),
        FpsEngineMode.DwmTimingFallback => AppLocalizer.T(
            "DWM Timing Fallback",
            "DWM 타이밍 폴백"),
        _ => AppLocalizer.T("Initializing...", "초기화 중...")
    };

    public string EngineTooltip => ActiveEngine switch
    {
        FpsEngineMode.EtwPresentMon => AppLocalizer.T(
            "Live Game FPS · ETW PresentMon Engine (DX9-12/Vulkan/Fullscreen, Anti-Cheat Safe)",
            "실시간 게임 FPS · ETW PresentMon 엔진 (DX9~12/Vulkan/전체화면 실측, 안티치트 안전)"),
        FpsEngineMode.DxgiOutputDuplication => AppLocalizer.T(
            "Live Game FPS · DXGI Output Frame Counter (No Admin Required · Zero-Injection; run as Admin for ETW PresentMon)",
            "실시간 게임 FPS · DXGI 출력 프레임 감지 (무권한·무인젝션, 정밀 ETW 모드는 관리자 실행 시 자동 활성화)"),
        _ => AppLocalizer.T(
            "Live FPS Counter (Anti-Cheat Safe Zero-Injection)",
            "실시간 FPS 카운터 (안티치트 안전 무인젝션 방식)")
    };

    public void Start()
    {
        if (_started || _disposed)
            return;

        _started = true;
        RefreshMonitorHz();

        // Tier 1: Try ETW PresentMon trace first (zero display pipeline impact, uncapped per-process FPS).
        if (_etwProvider.TryStart())
            return;

        // Tier 2: Standard-user DXGI Desktop Duplication output frame counter (no Admin required).
        IntPtr initialMonitor = GetTargetMonitorForForeground();
        if (initialMonitor != IntPtr.Zero)
            _dxgiProvider.UpdateTargetMonitor(initialMonitor);

        _dxgiProvider.Start();
    }

    public (double Fps, double FrameTimeMs, double MonitorHz) Sample()
    {
        if (_disposed)
            return (0, 0, _monitorHz);

        if (!_started)
            Start();

        IntPtr fgHwnd = Win32Interop.GetForegroundWindow();
        uint fgPid = 0;
        if (fgHwnd != IntPtr.Zero)
            _ = Win32Interop.GetWindowThreadProcessId(fgHwnd, out fgPid);

        // Tier 1: ETW PresentMon-style per-process Present count
        if (_etwProvider.IsActive)
        {
            var (fps, ft, _) = _etwProvider.Sample(fgPid);
            return (fps, ft, _monitorHz);
        }

        // Keep DXGI duplication locked onto whichever monitor the foreground game is currently on.
        if (fgHwnd != IntPtr.Zero && fgPid != (uint)_selfPid)
        {
            IntPtr hMon = Win32Interop.MonitorFromWindow(fgHwnd, Win32Interop.MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero)
                _dxgiProvider.UpdateTargetMonitor(hMon);
        }

        // Tier 2: DXGI Desktop Duplication GPU output present rate
        if (_dxgiProvider.IsActive)
        {
            var (fps, ft, _) = _dxgiProvider.Sample();
            return (fps, ft, _monitorHz);
        }

        // Tier 3: DWM timing fallback (RDP / unsupported environments)
        return SampleDwmFallback();
    }

    private IntPtr GetTargetMonitorForForeground()
    {
        IntPtr fg = Win32Interop.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            IntPtr mon = Win32Interop.MonitorFromWindow(fg, Win32Interop.MONITOR_DEFAULTTONEAREST);
            if (mon != IntPtr.Zero)
                return mon;
        }

        return Win32Interop.MonitorFromPoint(new Win32Interop.POINT { X = 0, Y = 0 }, Win32Interop.MONITOR_DEFAULTTOPRIMARY);
    }

    private void RefreshMonitorHz()
    {
        try
        {
            var info = new DWM_TIMING_INFO { cbSize = (uint)Marshal.SizeOf<DWM_TIMING_INFO>() };
            if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) == 0 && info.rateRefresh.uiDenominator > 0)
            {
                _monitorHz = Math.Round((double)info.rateRefresh.uiNumerator / info.rateRefresh.uiDenominator, 0);
            }
        }
        catch
        {
            // Keep default 60 Hz
        }
    }

    private (double Fps, double FrameTimeMs, double MonitorHz) SampleDwmFallback()
    {
        try
        {
            var info = new DWM_TIMING_INFO
            {
                cbSize = (uint)Marshal.SizeOf<DWM_TIMING_INFO>()
            };

            int hr = DwmGetCompositionTimingInfo(IntPtr.Zero, ref info);
            if (hr != 0)
                return (_smoothedDwmFps, _smoothedDwmFps > 0.1 ? Math.Round(1000.0 / _smoothedDwmFps, 1) : 0, _monitorHz);

            if (info.rateRefresh.uiDenominator > 0)
                _monitorHz = Math.Round((double)info.rateRefresh.uiNumerator / info.rateRefresh.uiDenominator, 0);

            ulong currentFrames =
                info.cFrame > 0 ? info.cFrame :
                info.cFramesComplete > 0 ? info.cFramesComplete :
                info.cFramesDisplayed > 0 ? info.cFramesDisplayed :
                info.cRefresh;

            long now = Stopwatch.GetTimestamp();

            if (!_hasDwmBaseline)
            {
                _lastDwmFrames = currentFrames;
                _lastDwmTimestamp = now;
                _hasDwmBaseline = true;
                return (0, 0, _monitorHz);
            }

            double elapsedSec = (double)(now - _lastDwmTimestamp) / Stopwatch.Frequency;
            if (elapsedSec < 0.25)
            {
                double cachedFt = _smoothedDwmFps > 0.5 ? Math.Round(1000.0 / _smoothedDwmFps, 1) : 0;
                return (Math.Round(_smoothedDwmFps, 0), cachedFt, _monitorHz);
            }

            ulong deltaFrames = currentFrames >= _lastDwmFrames ? currentFrames - _lastDwmFrames : 0;
            _lastDwmFrames = currentFrames;
            _lastDwmTimestamp = now;

            double rawFps = deltaFrames / elapsedSec;
            if (_monitorHz > 0)
                rawFps = Math.Min(rawFps, _monitorHz + 2);

            _smoothedDwmFps = _smoothedDwmFps <= 0.1
                ? rawFps
                : (_smoothedDwmFps * 0.35) + (rawFps * 0.65);

            double roundedFps = Math.Round(_smoothedDwmFps, 0);
            double frameTimeMs = roundedFps >= 1 ? Math.Round(1000.0 / roundedFps, 1) : 0;
            return (roundedFps, frameTimeMs, _monitorHz);
        }
        catch
        {
            return (0, 0, _monitorHz);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _etwProvider.Dispose();
        _dxgiProvider.Dispose();
    }
}
