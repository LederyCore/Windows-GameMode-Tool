using System.Diagnostics;
using System.Runtime.InteropServices;
using GameModeTool.App.Native;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

/// <summary>
/// Anti-cheat safe, zero-injection, standard-user (no Admin required) FPS monitor
/// built on the official DXGI Desktop Duplication API (IDXGIOutput1::DuplicateOutput).
/// Reads only DXGI_OUTDUPL_FRAME_INFO (LastPresentTime & AccumulatedFrames) without
/// copying or mapping GPU textures, accurately capturing real game frame rates on
/// DirectX 11/12, Vulkan, and OpenGL borderless/windowed games.
/// </summary>
public sealed unsafe class DxgiDuplicationFpsProvider : IDisposable
{
    private static readonly Guid IidDxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidDxgiOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");

    private const int D3D_DRIVER_TYPE_UNKNOWN = 0;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
    private const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTPUT_DESC
    {
        public fixed char DeviceName[32];
        public Win32Interop.RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_POINTER_POSITION
    {
        public int X;
        public int Y;
        public int Visible;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_FRAME_INFO
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced;
        public int ProtectedContentMaskedOut;
        public DXGI_OUTDUPL_POINTER_POSITION PointerPosition;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr ppFactory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        int driverType,
        IntPtr software,
        uint flags,
        int[]? pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out int pFeatureLevel,
        out IntPtr ppImmediateContext);

    private readonly FpsRollingWindow _window = new(Stopwatch.Frequency);
    private readonly CancellationTokenSource _cts = new();
    private Thread? _workerThread;
    private long _targetMonitorHandle;
    private volatile bool _isActive;
    private volatile bool _isRunning;
    private bool _disposed;

    public bool IsActive => _isActive;

    public void Start()
    {
        if (_disposed || _isRunning)
            return;

        _isRunning = true;
        _workerThread = new Thread(WorkerLoop)
        {
            Name = "GameModeHUD.DxgiFpsWorker",
            IsBackground = true
        };
        _workerThread.Start();
    }

    public void UpdateTargetMonitor(IntPtr hMonitor)
    {
        if (hMonitor != IntPtr.Zero)
            Volatile.Write(ref _targetMonitorHandle, hMonitor.ToInt64());
    }

    public (double Fps, double FrameTimeMs, bool HasData) Sample()
    {
        if (!_isActive)
            return (0, 0, false);

        long now = Stopwatch.GetTimestamp();
        var (fps, ft) = _window.Sample(now);
        return (fps, ft, fps >= 1);
    }

    private void WorkerLoop()
    {
        var token = _cts.Token;
        long lastPresentTime = 0;

        while (!token.IsCancellationRequested)
        {
            IntPtr device = IntPtr.Zero;
            IntPtr context = IntPtr.Zero;
            IntPtr duplication = IntPtr.Zero;

            try
            {
                IntPtr desiredMonitor = new(Volatile.Read(ref _targetMonitorHandle));
                if (!TryCreateDuplication(desiredMonitor, out device, out context, out duplication, out IntPtr activeMonitor))
                {
                    _isActive = false;
                    token.WaitHandle.WaitOne(1000);
                    continue;
                }

                _isActive = true;
                lastPresentTime = 0;

                while (!token.IsCancellationRequested)
                {
                    // If the foreground game moved to another monitor, switch duplication to that monitor.
                    IntPtr latestDesired = new(Volatile.Read(ref _targetMonitorHandle));
                    if (latestDesired != IntPtr.Zero && activeMonitor != IntPtr.Zero && latestDesired != activeMonitor)
                    {
                        _window.Reset();
                        break;
                    }

                    int hr = AcquireNextFrame(duplication, 100, out var frameInfo, out IntPtr desktopResource);
                    if (hr == DXGI_ERROR_WAIT_TIMEOUT)
                        continue;

                    if (hr < 0)
                    {
                        // DXGI_ERROR_ACCESS_LOST (e.g. fullscreen/HDR/resolution switch) — recreate cleanly.
                        break;
                    }

                    // Release immediately without copying or mapping the desktop texture (near-zero GPU overhead).
                    if (desktopResource != IntPtr.Zero)
                        ReleaseCom(desktopResource);
                    _ = ReleaseFrame(duplication);

                    if (frameInfo.LastPresentTime > 0 &&
                        frameInfo.AccumulatedFrames > 0 &&
                        frameInfo.LastPresentTime != lastPresentTime)
                    {
                        lastPresentTime = frameInfo.LastPresentTime;
                        long now = Stopwatch.GetTimestamp();
                        long ts = Math.Abs(now - frameInfo.LastPresentTime) < Stopwatch.Frequency * 2
                            ? frameInfo.LastPresentTime
                            : now;
                        int count = (int)Math.Clamp(frameInfo.AccumulatedFrames, 1u, 16u);
                        _window.RecordFrames(ts, count);
                    }
                }
            }
            catch
            {
                _isActive = false;
            }
            finally
            {
                ReleaseCom(duplication);
                ReleaseCom(context);
                ReleaseCom(device);
            }

            if (!token.IsCancellationRequested)
                token.WaitHandle.WaitOne(250);
        }

        _isActive = false;
        _isRunning = false;
    }

    private static bool TryCreateDuplication(
        IntPtr targetMonitor,
        out IntPtr device,
        out IntPtr context,
        out IntPtr duplication,
        out IntPtr matchedMonitor)
    {
        device = IntPtr.Zero;
        context = IntPtr.Zero;
        duplication = IntPtr.Zero;
        matchedMonitor = IntPtr.Zero;

        IntPtr factory = IntPtr.Zero;
        IntPtr fallbackAdapter = IntPtr.Zero;
        IntPtr fallbackOutput = IntPtr.Zero;
        IntPtr fallbackMonitor = IntPtr.Zero;

        try
        {
            if (CreateDXGIFactory1(IidDxgiFactory1, out factory) < 0 || factory == IntPtr.Zero)
                return false;

            IntPtr chosenAdapter = IntPtr.Zero;
            IntPtr chosenOutput = IntPtr.Zero;

            for (uint aIdx = 0; ; aIdx++)
            {
                int hrA = EnumAdapters1(factory, aIdx, out IntPtr adapter);
                if (hrA == DXGI_ERROR_NOT_FOUND || hrA < 0 || adapter == IntPtr.Zero)
                    break;

                bool keepAdapter = false;
                for (uint oIdx = 0; ; oIdx++)
                {
                    int hrO = EnumOutputs(adapter, oIdx, out IntPtr output);
                    if (hrO == DXGI_ERROR_NOT_FOUND || hrO < 0 || output == IntPtr.Zero)
                        break;

                    if (GetOutputDesc(output, out var desc) >= 0 && desc.AttachedToDesktop != 0)
                    {
                        if (targetMonitor != IntPtr.Zero && desc.Monitor == targetMonitor)
                        {
                            chosenAdapter = adapter;
                            chosenOutput = output;
                            matchedMonitor = desc.Monitor;
                            keepAdapter = true;
                            break;
                        }

                        if (fallbackOutput == IntPtr.Zero)
                        {
                            fallbackAdapter = adapter;
                            fallbackOutput = output;
                            fallbackMonitor = desc.Monitor;
                            keepAdapter = true;
                            continue;
                        }
                    }

                    ReleaseCom(output);
                }

                if (chosenOutput != IntPtr.Zero)
                    break;

                if (!keepAdapter)
                    ReleaseCom(adapter);
            }

            if (chosenOutput == IntPtr.Zero)
            {
                chosenAdapter = fallbackAdapter;
                chosenOutput = fallbackOutput;
                matchedMonitor = fallbackMonitor;
                fallbackAdapter = IntPtr.Zero;
                fallbackOutput = IntPtr.Zero;
            }
            else
            {
                ReleaseCom(fallbackOutput);
                if (fallbackAdapter != chosenAdapter)
                    ReleaseCom(fallbackAdapter);
            }

            if (chosenAdapter == IntPtr.Zero || chosenOutput == IntPtr.Zero)
                return false;

            try
            {
                int[] featureLevels = { 0xb100, 0xb000, 0xa100, 0xa000 }; // 11_1, 11_0, 10_1, 10_0
                int hrDev = D3D11CreateDevice(
                    chosenAdapter,
                    D3D_DRIVER_TYPE_UNKNOWN,
                    IntPtr.Zero,
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    featureLevels,
                    (uint)featureLevels.Length,
                    D3D11_SDK_VERSION,
                    out device,
                    out _,
                    out context);

                if (hrDev < 0 || device == IntPtr.Zero)
                    return false;

                Guid iidOut1 = IidDxgiOutput1;
                int hrQi = QueryInterface(chosenOutput, &iidOut1, out IntPtr output1);
                if (hrQi < 0 || output1 == IntPtr.Zero)
                {
                    ReleaseCom(context);
                    ReleaseCom(device);
                    context = IntPtr.Zero;
                    device = IntPtr.Zero;
                    return false;
                }

                try
                {
                    int hrDup = DuplicateOutput(output1, device, out duplication);
                    if (hrDup < 0 || duplication == IntPtr.Zero)
                    {
                        ReleaseCom(context);
                        ReleaseCom(device);
                        context = IntPtr.Zero;
                        device = IntPtr.Zero;
                        return false;
                    }

                    return true;
                }
                finally
                {
                    ReleaseCom(output1);
                }
            }
            finally
            {
                ReleaseCom(chosenOutput);
                ReleaseCom(chosenAdapter);
            }
        }
        finally
        {
            ReleaseCom(factory);
        }
    }

    private static IntPtr GetVTableEntry(IntPtr comPtr, int slot)
    {
        IntPtr vtable = *(IntPtr*)comPtr;
        return *((IntPtr*)vtable + slot);
    }

    private static int QueryInterface(IntPtr comPtr, Guid* riid, out IntPtr ppvObject)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, out IntPtr, int>)GetVTableEntry(comPtr, 0);
        return fn(comPtr, riid, out ppvObject);
    }

    private static void ReleaseCom(IntPtr comPtr)
    {
        if (comPtr == IntPtr.Zero)
            return;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)GetVTableEntry(comPtr, 2);
        _ = fn(comPtr);
    }

    // IDXGIFactory1::EnumAdapters1 is vtable slot 12
    private static int EnumAdapters1(IntPtr factory1, uint index, out IntPtr adapter1)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)GetVTableEntry(factory1, 12);
        return fn(factory1, index, out adapter1);
    }

    // IDXGIAdapter::EnumOutputs is vtable slot 7
    private static int EnumOutputs(IntPtr adapter, uint index, out IntPtr output)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)GetVTableEntry(adapter, 7);
        return fn(adapter, index, out output);
    }

    // IDXGIOutput::GetDesc is vtable slot 7
    private static int GetOutputDesc(IntPtr output, out DXGI_OUTPUT_DESC desc)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, out DXGI_OUTPUT_DESC, int>)GetVTableEntry(output, 7);
        return fn(output, out desc);
    }

    // IDXGIOutput1::DuplicateOutput is vtable slot 22
    private static int DuplicateOutput(IntPtr output1, IntPtr device, out IntPtr duplication)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, out IntPtr, int>)GetVTableEntry(output1, 22);
        return fn(output1, device, out duplication);
    }

    // IDXGIOutputDuplication::AcquireNextFrame is vtable slot 8
    private static int AcquireNextFrame(IntPtr duplication, uint timeoutMs, out DXGI_OUTDUPL_FRAME_INFO frameInfo, out IntPtr desktopResource)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, out DXGI_OUTDUPL_FRAME_INFO, out IntPtr, int>)GetVTableEntry(duplication, 8);
        return fn(duplication, timeoutMs, out frameInfo, out desktopResource);
    }

    // IDXGIOutputDuplication::ReleaseFrame is vtable slot 14
    private static int ReleaseFrame(IntPtr duplication)
    {
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, int>)GetVTableEntry(duplication, 14);
        return fn(duplication);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();
        try
        {
            _workerThread?.Join(500);
        }
        catch
        {
            // Ignore
        }
        _cts.Dispose();
    }
}
