using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;

namespace GameModeTool.App.Services;

public sealed class SystemMonitorService
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;

    private bool? _hasNvidiaSmi;
    private DateTimeOffset _lastGpuSampleUtc = DateTimeOffset.MinValue;
    private (double? Usage, double? Temp, double? VramUsedGb, double? VramTotalGb) _cachedGpu;

    public async Task<SystemMetrics> SampleAsync(int detectedAiCount, double detectedAiMemoryMb, string? activeGameName = null)
    {
        var metrics = new SystemMetrics
        {
            CpuUsagePercent = SampleCpuPercent(),
            DetectedAiCount = detectedAiCount,
            DetectedAiMemoryMb = detectedAiMemoryMb,
            ActiveGameName = activeGameName
        };

        var mem = new Win32Interop.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>() };
        if (Win32Interop.GlobalMemoryStatusEx(ref mem))
        {
            double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            double availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
            metrics.RamTotalGb = Math.Round(totalGb, 1);
            metrics.RamUsedGb = Math.Round(Math.Max(0, totalGb - availGb), 1);
        }

        // Poll NVIDIA GPU telemetry at most once every 3 seconds to stay ultra-lightweight.
        if ((DateTimeOffset.UtcNow - _lastGpuSampleUtc).TotalSeconds >= 3)
        {
            _lastGpuSampleUtc = DateTimeOffset.UtcNow;
            _cachedGpu = await TrySampleNvidiaGpuAsync();
        }

        metrics.GpuUsagePercent = _cachedGpu.Usage;
        metrics.GpuTempCelsius = _cachedGpu.Temp;
        metrics.GpuVramUsedGb = _cachedGpu.VramUsedGb;
        metrics.GpuVramTotalGb = _cachedGpu.VramTotalGb;

        return metrics;
    }

    private double SampleCpuPercent()
    {
        if (!Win32Interop.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasCpuBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuBaseline = true;
            return 0;
        }

        ulong idleDiff = idle >= _prevIdle ? idle - _prevIdle : 0;
        ulong kernelDiff = kernel >= _prevKernel ? kernel - _prevKernel : 0;
        ulong userDiff = user >= _prevUser ? user - _prevUser : 0;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = kernelDiff + userDiff;
        if (total == 0)
            return 0;

        double usage = (1.0 - ((double)idleDiff / total)) * 100.0;
        return Math.Round(Math.Clamp(usage, 0, 100), 1);
    }

    private async Task<(double? Usage, double? Temp, double? VramUsedGb, double? VramTotalGb)> TrySampleNvidiaGpuAsync()
    {
        if (_hasNvidiaSmi == false)
            return default;

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            if (!proc.Start())
            {
                _hasNvidiaSmi = false;
                return default;
            }

            var line = await proc.StandardOutput.ReadLineAsync();
            using var cts = new CancellationTokenSource(1500);
            await proc.WaitForExitAsync(cts.Token);

            _hasNvidiaSmi = proc.ExitCode == 0;
            if (!_hasNvidiaSmi.Value || string.IsNullOrWhiteSpace(line))
                return default;

            var parts = line.Split(',');
            if (parts.Length < 4)
                return default;

            double? util = TryParseDouble(parts[0]);
            double? temp = TryParseDouble(parts[1]);
            double? vramUsedMb = TryParseDouble(parts[2]);
            double? vramTotalMb = TryParseDouble(parts[3]);

            return (
                util,
                temp,
                vramUsedMb.HasValue ? Math.Round(vramUsedMb.Value / 1024.0, 1) : null,
                vramTotalMb.HasValue ? Math.Round(vramTotalMb.Value / 1024.0, 1) : null
            );
        }
        catch
        {
            _hasNvidiaSmi = false;
            return default;
        }
    }

    private static double? TryParseDouble(string raw) =>
        double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val) ? val : null;
}
