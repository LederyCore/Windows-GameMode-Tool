using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

/// <summary>
/// Anti-cheat safe, zero-injection, PresentMon-style real-time FPS monitor built on
/// Windows ETW (Microsoft-Windows-DXGI, Microsoft-Windows-D3D9, Microsoft-Windows-DxgKrnl).
/// Requires Administrator privileges or membership in the "Performance Log Users" group.
/// Gracefully reports IsActive = false when running without ETW trace privileges.
/// </summary>
public sealed unsafe class EtwFpsProvider : IDisposable
{
    private const string SessionName = "GameModeHUD_RealtimeFpsTrace";
    private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
    private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
    private const uint EVENT_TRACE_CONTROL_STOP = 1;
    private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
    private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
    private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
    private const byte TRACE_LEVEL_INFORMATION = 4;
    private const ulong INVALID_PROCESSTRACE_HANDLE = ulong.MaxValue;

    // Official Microsoft ETW Provider GUIDs (same telemetry used by Intel PresentMon & NVIDIA FrameView)
    private static readonly Guid DxgiProviderGuid = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3d9ProviderGuid = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnlProviderGuid = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    // Microsoft-Windows-DxgKrnl "Present" keyword only (keeps ETW overhead negligible)
    private const ulong DxgKrnlPresentKeyword = 0x0000000000000040;

    // Event IDs for Present start/submission
    private const ushort DxgiEventPresentStart = 42;
    private const ushort DxgiEventPresentMpoStart = 55;
    private const ushort D3d9EventPresentStart = 1;
    private const ushort DxgKrnlEventPresentInfo = 184;

    private delegate void EventRecordCallback(EVENT_RECORD* eventRecord);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNODE_HEADER
    {
        public uint BufferSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_PROPERTIES
    {
        public WNODE_HEADER Wnode;
        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_HEADER
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public uint Version;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public uint KernelTime;
        public uint UserTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE
    {
        public EVENT_TRACE_HEADER Header;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public IntPtr MofData;
        public uint MofLength;
        public uint ClientContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TIME_ZONE_INFORMATION
    {
        public int Bias;
        public fixed char StandardName[32];
        public SYSTEMTIME StandardDate;
        public int StandardBias;
        public fixed char DaylightName[32];
        public SYSTEMTIME DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public Guid LogInstanceGuid;
        public IntPtr LoggerName;
        public IntPtr LogFileName;
        public TIME_ZONE_INFORMATION TimeZone;
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_LOGFILEW
    {
        public IntPtr LogFileName;
        public IntPtr LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public IntPtr BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public IntPtr EventRecordCallback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_DESCRIPTOR
    {
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_HEADER
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort EventProperty;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public EVENT_DESCRIPTOR EventDescriptor;
        public uint KernelTime;
        public uint UserTime;
        public Guid ActivityId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ETW_BUFFER_CONTEXT
    {
        public byte ProcessorNumber;
        public byte Alignment;
        public ushort LoggerId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_RECORD
    {
        public EVENT_HEADER EventHeader;
        public ETW_BUFFER_CONTEXT BufferContext;
        public ushort ExtendedDataCount;
        public ushort UserDataLength;
        public IntPtr ExtendedData;
        public IntPtr UserData;
        public IntPtr UserContext;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong sessionHandle, string sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(
        ulong traceHandle,
        in Guid providerId,
        uint controlCode,
        byte level,
        ulong matchAnyKeyword,
        ulong matchAllKeyword,
        uint timeout,
        IntPtr enableParameters);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logFile);

    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);

    private readonly ConcurrentDictionary<uint, FpsRollingWindow> _primaryWindows = new();
    private readonly ConcurrentDictionary<uint, FpsRollingWindow> _dxgKrnlWindows = new();
    private readonly int _selfPid = Environment.ProcessId;

    private ulong _sessionHandle;
    private ulong _traceHandle = INVALID_PROCESSTRACE_HANDLE;
    private Thread? _consumerThread;
    private EventRecordCallback? _pinnedCallback;
    private uint _lastTrackedGamePid;
    private long _lastPruneTicks;
    private volatile bool _isActive;
    private bool _disposed;

    public bool IsActive => _isActive;

    public bool TryStart()
    {
        if (_disposed || _isActive)
            return _isActive;

        IntPtr propsPtr = IntPtr.Zero;
        IntPtr loggerNamePtr = IntPtr.Zero;

        try
        {
            // Clean up any orphaned session left by an abnormal process termination.
            StopExistingSession();

            int structSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>();
            int totalSize = structSize + 1024;
            propsPtr = Marshal.AllocHGlobal(totalSize);
            new Span<byte>((void*)propsPtr, totalSize).Clear();

            var props = new EVENT_TRACE_PROPERTIES
            {
                Wnode = new WNODE_HEADER
                {
                    BufferSize = (uint)totalSize,
                    ClientContext = 1, // QPC clock resolution (matches Stopwatch.GetTimestamp)
                    Flags = WNODE_FLAG_TRACED_GUID
                },
                BufferSize = 64, // 64 KB buffers
                MinimumBuffers = 4,
                MaximumBuffers = 16,
                LogFileMode = EVENT_TRACE_REAL_TIME_MODE,
                FlushTimer = 1,
                LoggerNameOffset = (uint)structSize
            };
            Marshal.StructureToPtr(props, propsPtr, fDeleteOld: false);

            uint status = StartTraceW(out _sessionHandle, SessionName, propsPtr);
            if (status != 0)
            {
                _sessionHandle = 0;
                return false;
            }

            // Enable DXGI (DX10/11/12), D3D9, and DxgKrnl Present (Vulkan/OpenGL/UWP) providers.
            const byte traceLevelVerbose = 5;
            _ = EnableTraceEx2(_sessionHandle, DxgiProviderGuid, EVENT_CONTROL_CODE_ENABLE_PROVIDER, traceLevelVerbose, ulong.MaxValue, 0, 0, IntPtr.Zero);
            _ = EnableTraceEx2(_sessionHandle, D3d9ProviderGuid, EVENT_CONTROL_CODE_ENABLE_PROVIDER, traceLevelVerbose, ulong.MaxValue, 0, 0, IntPtr.Zero);
            _ = EnableTraceEx2(_sessionHandle, DxgKrnlProviderGuid, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_INFORMATION, DxgKrnlPresentKeyword, 0, 0, IntPtr.Zero);

            _pinnedCallback = OnEventRecord;
            loggerNamePtr = Marshal.StringToHGlobalUni(SessionName);

            var logFile = new EVENT_TRACE_LOGFILEW
            {
                LoggerName = loggerNamePtr,
                ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD,
                EventRecordCallback = Marshal.GetFunctionPointerForDelegate(_pinnedCallback)
            };

            _traceHandle = OpenTraceW(ref logFile);
            if (_traceHandle == INVALID_PROCESSTRACE_HANDLE || _traceHandle == 0)
            {
                _traceHandle = INVALID_PROCESSTRACE_HANDLE;
                StopExistingSession();
                return false;
            }

            _isActive = true;
            _consumerThread = new Thread(RunConsumerLoop)
            {
                Name = "GameModeHUD.EtwFpsConsumer",
                IsBackground = true
            };
            _consumerThread.Start();
            return true;
        }
        catch
        {
            StopExistingSession();
            return false;
        }
        finally
        {
            if (loggerNamePtr != IntPtr.Zero)
                Marshal.FreeHGlobal(loggerNamePtr);
            if (propsPtr != IntPtr.Zero)
                Marshal.FreeHGlobal(propsPtr);
        }
    }

    public (double Fps, double FrameTimeMs, bool HasData) Sample(uint foregroundPid)
    {
        if (!_isActive)
            return (0, 0, false);

        long now = Stopwatch.GetTimestamp();
        MaybePruneIdleProcesses(now);

        // 1. Prefer the foreground window's PID (the active game).
        if (foregroundPid != 0 && foregroundPid != (uint)_selfPid)
        {
            if (TrySamplePid(foregroundPid, now, out double fps, out double ft))
            {
                _lastTrackedGamePid = foregroundPid;
                return (fps, ft, true);
            }
        }

        // 2. If user clicked our HUD or briefly alt-tabbed, keep showing the last active game PID.
        if (_lastTrackedGamePid != 0 && TrySamplePid(_lastTrackedGamePid, now, out double lastFps, out double lastFt))
        {
            return (lastFps, lastFt, true);
        }

        // 3. Fallback: pick the most actively presenting non-self process (handles launcher/child window PID mismatches).
        if (TrySampleMostActivePid(now, out uint bestPid, out double bestFps, out double bestFt))
        {
            _lastTrackedGamePid = bestPid;
            return (bestFps, bestFt, true);
        }

        return (0, 0, false);
    }

    private bool TrySamplePid(uint pid, long now, out double fps, out double frameTimeMs)
    {
        // Prefer DXGI/D3D9 window when active for this PID to avoid double-counting with DxgKrnl.
        if (_primaryWindows.TryGetValue(pid, out var primary) && primary.HasRecentActivity(now))
        {
            (fps, frameTimeMs) = primary.Sample(now);
            if (fps >= 1)
                return true;
        }

        if (_dxgKrnlWindows.TryGetValue(pid, out var krnl) && krnl.HasRecentActivity(now))
        {
            (fps, frameTimeMs) = krnl.Sample(now);
            if (fps >= 1)
                return true;
        }

        fps = 0;
        frameTimeMs = 0;
        return false;
    }

    private bool TrySampleMostActivePid(long now, out uint bestPid, out double bestFps, out double bestFt)
    {
        bestPid = 0;
        bestFps = 0;
        bestFt = 0;

        foreach (var kv in _primaryWindows)
        {
            if (kv.Key == (uint)_selfPid || !kv.Value.HasRecentActivity(now))
                continue;

            var (fps, ft) = kv.Value.Sample(now);
            if (fps > bestFps)
            {
                bestPid = kv.Key;
                bestFps = fps;
                bestFt = ft;
            }
        }

        if (bestFps >= 1)
            return true;

        foreach (var kv in _dxgKrnlWindows)
        {
            if (kv.Key == (uint)_selfPid || !kv.Value.HasRecentActivity(now))
                continue;

            var (fps, ft) = kv.Value.Sample(now);
            if (fps > bestFps)
            {
                bestPid = kv.Key;
                bestFps = fps;
                bestFt = ft;
            }
        }

        return bestFps >= 1;
    }

    private void RunConsumerLoop()
    {
        try
        {
            var handles = new[] { _traceHandle };
            _ = ProcessTrace(handles, 1, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Exit cleanly on shutdown
        }
        finally
        {
            _isActive = false;
        }
    }

    private void OnEventRecord(EVENT_RECORD* pRecord)
    {
        if (pRecord == null)
            return;

        uint pid = pRecord->EventHeader.ProcessId;
        if (pid == 0 || pid == (uint)_selfPid)
            return;

        Guid provider = pRecord->EventHeader.ProviderId;
        ushort eventId = pRecord->EventHeader.EventDescriptor.Id;

        bool isPrimary =
            (provider == DxgiProviderGuid && (eventId == DxgiEventPresentStart || eventId == DxgiEventPresentMpoStart)) ||
            (provider == D3d9ProviderGuid && eventId == D3d9EventPresentStart);

        bool isDxgKrnl = !isPrimary && provider == DxgKrnlProviderGuid && eventId == DxgKrnlEventPresentInfo;

        if (!isPrimary && !isDxgKrnl)
            return;

        long ts = pRecord->EventHeader.TimeStamp;
        if (ts <= 0)
            ts = Stopwatch.GetTimestamp();

        var dict = isPrimary ? _primaryWindows : _dxgKrnlWindows;
        var window = dict.GetOrAdd(pid, static _ => new FpsRollingWindow(Stopwatch.Frequency));
        window.RecordFrames(ts, 1);
    }

    private void MaybePruneIdleProcesses(long now)
    {
        if (now - _lastPruneTicks < Stopwatch.Frequency * 10)
            return;
        _lastPruneTicks = now;

        foreach (var kv in _primaryWindows)
        {
            if (!kv.Value.HasRecentActivity(now, maxAgeSeconds: 15))
                _primaryWindows.TryRemove(kv.Key, out _);
        }

        foreach (var kv in _dxgKrnlWindows)
        {
            if (!kv.Value.HasRecentActivity(now, maxAgeSeconds: 15))
                _dxgKrnlWindows.TryRemove(kv.Key, out _);
        }
    }

    private static void StopExistingSession()
    {
        int structSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>();
        int totalSize = structSize + 1024;
        IntPtr ptr = Marshal.AllocHGlobal(totalSize);
        try
        {
            new Span<byte>((void*)ptr, totalSize).Clear();
            var props = new EVENT_TRACE_PROPERTIES
            {
                Wnode = new WNODE_HEADER { BufferSize = (uint)totalSize },
                LoggerNameOffset = (uint)structSize
            };
            Marshal.StructureToPtr(props, ptr, fDeleteOld: false);
            _ = ControlTraceW(0, SessionName, ptr, EVENT_TRACE_CONTROL_STOP);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _isActive = false;

        try
        {
            StopExistingSession();
            if (_traceHandle != INVALID_PROCESSTRACE_HANDLE && _traceHandle != 0)
            {
                _ = CloseTrace(_traceHandle);
                _traceHandle = INVALID_PROCESSTRACE_HANDLE;
            }
        }
        catch
        {
            // Ignore shutdown errors
        }

        _sessionHandle = 0;
        _primaryWindows.Clear();
        _dxgKrnlWindows.Clear();
    }
}
