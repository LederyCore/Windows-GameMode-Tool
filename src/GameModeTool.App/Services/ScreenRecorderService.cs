using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using WinForms = System.Windows.Forms;

namespace GameModeTool.App.Services;

public sealed record MonitorOption(int Index, string DisplayName, int X, int Y, int Width, int Height, bool IsPrimary)
{
    public override string ToString() => DisplayName;
}

public sealed partial class ScreenRecorderService : IDisposable
{
    private Process? _ffmpegProcess;
    private DateTimeOffset? _recordingStartUtc;
    private string? _currentOutputPath;
    private HashSet<string>? _cachedEncoders;
    private string _cachedEncoderSummary = AppLocalizer.T("Not checked", "확인 안 됨");

    public bool IsRecording => _ffmpegProcess is not null && !_ffmpegProcess.HasExited;
    public TimeSpan Elapsed => IsRecording && _recordingStartUtc.HasValue
        ? DateTimeOffset.UtcNow - _recordingStartUtc.Value
        : TimeSpan.Zero;
    public string? CurrentOutputPath => _currentOutputPath;
    public string LastSelectedEncoder { get; private set; } = "auto";
    public string CachedEncoderSummary => _cachedEncoderSummary;

    public event EventHandler<bool>? RecordingStateChanged;

    public static List<MonitorOption> ListAvailableMonitors()
    {
        var list = new List<MonitorOption>();
        var screens = WinForms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var b = s.Bounds;
            var primaryTag = s.Primary ? AppLocalizer.T(" [Primary]", " [주 모니터]") : string.Empty;
            var label = AppLocalizer.T(
                $"Monitor {i + 1}{primaryTag} — {b.Width}×{b.Height}",
                $"모니터 {i + 1}{primaryTag} — {b.Width}×{b.Height}");
            list.Add(new MonitorOption(i, label, b.X, b.Y, b.Width, b.Height, s.Primary));
        }

        if (screens.Length > 1)
        {
            var vs = WinForms.SystemInformation.VirtualScreen;
            list.Add(new MonitorOption(
                -1,
                AppLocalizer.T(
                    $"All Monitors Combined — {vs.Width}×{vs.Height}",
                    $"전체 모니터 통합 — {vs.Width}×{vs.Height}"),
                vs.X, vs.Y, vs.Width, vs.Height, false));
        }

        if (list.Count == 0)
        {
            list.Add(new MonitorOption(0, AppLocalizer.T("Default Monitor", "기본 모니터"), 0, 0, 1920, 1080, true));
        }

        return list;
    }

    private static MonitorCaptureRegion? ResolveMonitorRegion(int monitorIndex)
    {
        if (monitorIndex < 0)
            return null; // Full virtual desktop

        var screens = WinForms.Screen.AllScreens;
        if (screens.Length == 0)
            return null;

        int safeIndex = monitorIndex < screens.Length ? monitorIndex : 0;
        var b = screens[safeIndex].Bounds;
        return new MonitorCaptureRegion(safeIndex, b.X, b.Y, b.Width, b.Height);
    }

    public async Task<(bool Available, string Summary, HashSet<string> Encoders)> ProbeFfmpegAsync(string ffmpegPath)
    {
        var exe = ResolveFfmpegExecutable(ffmpegPath);
        try
        {
            var output = await RunCaptureOutputAsync(exe, "-hide_banner -encoders", timeoutMs: 5000);
            if (output is null)
            {
                _cachedEncoders = new HashSet<string>();
                _cachedEncoderSummary = AppLocalizer.T("FFmpeg not installed", "FFmpeg 미설치");
                return (false, _cachedEncoderSummary, _cachedEncoders);
            }

            var encoders = FfmpegCommandBuilder.ParseAvailableEncoders(output);
            _cachedEncoders = encoders;
            var best = FfmpegCommandBuilder.SelectVideoEncoder(VideoEncoderPreference.Auto, encoders);
            _cachedEncoderSummary = AppLocalizer.T(
                $"Ready (Best encoder: {best})",
                $"사용 가능 (최적 인코더: {best})");
            return (true, _cachedEncoderSummary, encoders);
        }
        catch
        {
            _cachedEncoders = new HashSet<string>();
            _cachedEncoderSummary = AppLocalizer.T("FFmpeg not installed", "FFmpeg 미설치");
            return (false, _cachedEncoderSummary, _cachedEncoders);
        }
    }

    public async Task<List<string>> ListAudioDevicesAsync(string ffmpegPath)
    {
        var devices = new List<string>();
        var exe = ResolveFfmpegExecutable(ffmpegPath);
        try
        {
            var output = await RunCaptureOutputAsync(exe, "-hide_banner -list_devices true -f dshow -i dummy", timeoutMs: 4000);
            if (string.IsNullOrWhiteSpace(output))
                return devices;

            foreach (Match match in DshowAudioRegex().Matches(output))
            {
                var name = match.Groups["name"].Value.Trim();
                if (!string.IsNullOrWhiteSpace(name) && !devices.Contains(name))
                    devices.Add(name);
            }
        }
        catch
        {
            // Ignore when FFmpeg isn't installed
        }

        return devices;
    }

    public async Task<(bool Started, string Message)> StartRecordingAsync(RecordingOptions options)
    {
        if (IsRecording)
            return (false, AppLocalizer.T("Recording is already in progress.", "이미 녹화가 진행 중입니다."));

        var exe = ResolveFfmpegExecutable(options.FfmpegPath);
        if (_cachedEncoders is null || _cachedEncoders.Count == 0)
        {
            var (available, _, _) = await ProbeFfmpegAsync(exe);
            if (!available)
            {
                return (false, AppLocalizer.T(
                    "FFmpeg not found. Open Capture & Record to auto-install FFmpeg or set its path.",
                    "FFmpeg를 찾을 수 없습니다. 설정 > 캡처 & 녹화에서 FFmpeg를 설치하거나 경로를 지정해 주세요."));
            }
        }

        var outputDir = string.IsNullOrWhiteSpace(options.RecordingsDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "GameModeHUD", "Recordings")
            : options.RecordingsDirectory;

        Directory.CreateDirectory(outputDir);
        var fileName = $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
        var outputPath = Path.Combine(outputDir, fileName);

        var encoder = FfmpegCommandBuilder.SelectVideoEncoder(
            options.EncoderPreference, _cachedEncoders ?? new HashSet<string>());
        LastSelectedEncoder = encoder;

        var monitorRegion = ResolveMonitorRegion(options.MonitorIndex);
        var arguments = FfmpegCommandBuilder.BuildRecordingArguments(options, outputPath, encoder, monitorRegion);

        try
        {
            var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                },
                EnableRaisingEvents = true
            };

            proc.Exited += (_, _) =>
            {
                _recordingStartUtc = null;
                RecordingStateChanged?.Invoke(this, false);
            };

            if (!proc.Start())
                return (false, AppLocalizer.T("Failed to start FFmpeg process.", "FFmpeg 프로세스를 시작하지 못했습니다."));

            // Drain stderr asynchronously so buffer never blocks FFmpeg.
            proc.BeginErrorReadLine();
            proc.BeginOutputReadLine();

            await Task.Delay(350);
            if (proc.HasExited)
            {
                return (false, AppLocalizer.T(
                    $"Recording failed to start (FFmpeg exit code: {proc.ExitCode}). Check encoder or capture backend.",
                    $"녹화 시작 실패 (FFmpeg 종료 코드: {proc.ExitCode}). 인코더 또는 캡처 백엔드를 확인해 주세요."));
            }

            _ffmpegProcess = proc;
            _currentOutputPath = outputPath;
            _recordingStartUtc = DateTimeOffset.UtcNow;
            RecordingStateChanged?.Invoke(this, true);

            return (true, AppLocalizer.T(
                $"Recording started ({encoder}, {options.FrameRate}fps)",
                $"녹화 시작 ({encoder}, {options.FrameRate}fps)"));
        }
        catch (Exception ex)
        {
            return (false, AppLocalizer.T($"Recording start error: {ex.Message}", $"녹화 시작 오류: {ex.Message}"));
        }
    }

    public async Task<(bool Stopped, string? OutputPath, string Message)> StopRecordingAsync()
    {
        var proc = _ffmpegProcess;
        var path = _currentOutputPath;
        if (proc is null || proc.HasExited)
        {
            _ffmpegProcess = null;
            _recordingStartUtc = null;
            RecordingStateChanged?.Invoke(this, false);
            return (false, path, AppLocalizer.T("No active recording to stop.", "진행 중인 녹화가 없습니다."));
        }

        try
        {
            // Send 'q' to FFmpeg stdin so MP4 trailer/moov atom is finalized cleanly.
            await proc.StandardInput.WriteAsync("q\n");
            await proc.StandardInput.FlushAsync();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { /* ignore */ }
        }
        finally
        {
            proc.Dispose();
            _ffmpegProcess = null;
            _recordingStartUtc = null;
            RecordingStateChanged?.Invoke(this, false);
        }

        return (true, path, AppLocalizer.T(
            $"Recording saved: {Path.GetFileName(path)}",
            $"녹화 저장 완료: {Path.GetFileName(path)}"));
    }

    private static string ResolveFfmpegExecutable(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        if (File.Exists(FfmpegInstallerService.ManagedFfmpegPath))
            return FfmpegInstallerService.ManagedFfmpegPath;

        // Also check alongside the application binary (portable bundle scenario)
        var localFfmpeg = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(localFfmpeg))
            return localFfmpeg;

        return string.IsNullOrWhiteSpace(configured) ? "ffmpeg" : configured;
    }

    private static async Task<string?> RunCaptureOutputAsync(string fileName, string arguments, int timeoutMs)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        if (!proc.Start())
            return null;

        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(); } catch { }
            return null;
        }

        var combined = (await stdoutTask) + "\n" + (await stderrTask);
        return combined;
    }

    public void Dispose()
    {
        if (IsRecording)
        {
            StopRecordingAsync().GetAwaiter().GetResult();
        }
    }

    [GeneratedRegex("\"(?<name>[^\"]+)\"\\s*\\(audio\\)", RegexOptions.IgnoreCase)]
    private static partial Regex DshowAudioRegex();
}
