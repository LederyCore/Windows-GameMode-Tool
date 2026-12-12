using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

public sealed class AiSessionController
{
    private readonly ProcessInspector _inspector;

    public AiSessionController(ProcessInspector inspector)
    {
        _inspector = inspector;
    }

    public List<DetectedAiSession> DetectRunningSessions(IEnumerable<AiSessionRule> rules)
    {
        var processes = _inspector.SnapshotRunningProcesses(includeWorkingDirectory: false);
        var matched = AiSessionMatcher.MatchProcesses(processes, rules, Environment.ProcessId);

        // Read executable path / PEB working directory only for matched AI sessions (never games/anti-cheat).
        foreach (var session in matched)
        {
            if (string.IsNullOrWhiteSpace(session.ExecutablePath))
            {
                session.ExecutablePath = _inspector.TryPopulateExecutablePath(session.Pid);
            }

            if (session.RestoreStrategy == RestoreStrategy.TerminalCommand ||
                session.Category == AiSessionCategory.CliAgent)
            {
                session.WorkingDirectory = _inspector.TryPopulateWorkingDirectory(session.Pid);
            }
        }

        return matched;
    }

    public async Task<(List<SavedAiSessionEntry> SavedEntries, int KilledProcessCount, List<string> Logs)> StopSessionsAsync(
        IReadOnlyList<DetectedAiSession> sessions,
        int gracefulTimeoutMs = 3000)
    {
        var logs = new List<string>();
        var selected = sessions.Where(s => s.SelectedForShutdown).ToList();
        if (selected.Count == 0)
        {
            return (new List<SavedAiSessionEntry>(), 0, logs);
        }

        // Build deduplicated logical restore entries BEFORE killing processes.
        var restoreEntries = AiSessionMatcher.BuildRestoreEntries(selected);
        int killedCount = 0;

        // Phase 1: Request graceful close for desktop apps with windows.
        var gracefulPids = new List<int>();
        foreach (var session in selected.Where(s => s.GracefulCloseFirst))
        {
            try
            {
                using var proc = Process.GetProcessById(session.Pid);
                if (proc.MainWindowHandle != IntPtr.Zero && proc.CloseMainWindow())
                {
                    gracefulPids.Add(session.Pid);
                }
            }
            catch
            {
                // Already exited or inaccessible
            }
        }

        if (gracefulPids.Count > 0 && gracefulTimeoutMs > 0)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Clamp(gracefulTimeoutMs, 500, 10000));
            while (DateTime.UtcNow < deadline)
            {
                bool anyAlive = gracefulPids.Any(IsProcessAlive);
                if (!anyAlive)
                    break;
                await Task.Delay(150);
            }
        }

        // Phase 2: Force terminate any remaining selected processes.
        foreach (var session in selected)
        {
            try
            {
                using var proc = Process.GetProcessById(session.Pid);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                }
                killedCount++;
            }
            catch (ArgumentException)
            {
                // Process already exited during graceful close phase — count it as stopped!
                killedCount++;
            }
            catch (Exception ex)
            {
                logs.Add(AppLocalizer.T(
                    $"[Warn] Failed to stop {session.DisplayName} (PID {session.Pid}): {ex.Message}",
                    $"[경고] {session.DisplayName} (PID {session.Pid}) 종료 실패: {ex.Message}"));
            }
        }

        foreach (var entry in restoreEntries)
        {
            logs.Add(AppLocalizer.T(
                $"Stopped: {entry.DisplayName} ({entry.FreedMemoryMb:F1} MB freed)",
                $"종료됨: {entry.DisplayName} ({entry.FreedMemoryMb:F1} MB 회수)"));
        }

        return (restoreEntries, killedCount, logs);
    }

    public async Task<(int Restored, int Failed, List<string> Logs)> RestoreSessionsAsync(
        IReadOnlyList<SavedAiSessionEntry> entries,
        OptimizationSettings settings)
    {
        var logs = new List<string>();
        int restored = 0;
        int failed = 0;

        if (entries.Count == 0)
            return (0, 0, logs);

        // Split CLI terminal sessions vs Desktop apps / Daemons.
        var cliEntries = entries
            .Where(e => e.RestoreStrategy == RestoreStrategy.TerminalCommand)
            .ToList();
        var otherEntries = entries
            .Where(e => e.RestoreStrategy != RestoreStrategy.TerminalCommand)
            .ToList();

        // 1. Restore CLI sessions (optionally grouped in Windows Terminal tabs!)
        if (cliEntries.Count > 0)
        {
            bool wtAvailable = settings.OpenCliInWindowsTerminal && IsCommandAvailable("wt.exe");

            if (wtAvailable && settings.GroupRestoredCliTabs)
            {
                try
                {
                    var wtArgs = AiSessionMatcher.BuildWindowsTerminalMultiTabArguments(cliEntries);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "wt.exe",
                        Arguments = wtArgs,
                        UseShellExecute = true
                    });
                    restored += cliEntries.Count;
                    logs.Add(AppLocalizer.T(
                        $"Restored {cliEntries.Count} CLI AI session(s) in Windows Terminal tabs",
                        $"Windows Terminal 멀티 탭으로 CLI AI 세션 {cliEntries.Count}개 복구 완료"));
                }
                catch (Exception ex)
                {
                    logs.Add(AppLocalizer.T(
                        $"[Warn] Windows Terminal multi-tab launch failed ({ex.Message}); falling back to individual launch...",
                        $"[경고] Windows Terminal 통합 실행 실패 ({ex.Message}), 개별 복구 시도..."));
                    foreach (var cli in cliEntries)
                    {
                        if (TryLaunchCliSession(cli, useWindowsTerminal: false, out var err))
                        {
                            restored++;
                            logs.Add(AppLocalizer.T($"Restored (CLI): {cli.DisplayName}", $"복구됨 (CLI): {cli.DisplayName}"));
                        }
                        else
                        {
                            failed++;
                            logs.Add(AppLocalizer.T($"[Failed] {cli.DisplayName}: {err}", $"[실패] {cli.DisplayName}: {err}"));
                        }
                    }
                }
            }
            else
            {
                foreach (var cli in cliEntries)
                {
                    if (TryLaunchCliSession(cli, wtAvailable, out var err))
                    {
                        restored++;
                        var folder = cli.WorkingDirectory ?? AppLocalizer.T("default folder", "기본 폴더");
                        logs.Add(AppLocalizer.T(
                            $"Restored (CLI): {cli.DisplayName} ({folder})",
                            $"복구됨 (CLI): {cli.DisplayName} ({folder})"));
                    }
                    else
                    {
                        failed++;
                        logs.Add(AppLocalizer.T($"[Failed] {cli.DisplayName}: {err}", $"[실패] {cli.DisplayName}: {err}"));
                    }
                    await Task.Delay(200);
                }
            }
        }

        // 2. Restore Desktop apps & Local LLM daemons/services.
        foreach (var entry in otherEntries)
        {
            try
            {
                if (entry.RestoreStrategy == RestoreStrategy.ServiceOrDaemon)
                {
                    if (TryRestoreServiceOrDaemon(entry, out var detail))
                    {
                        restored++;
                        logs.Add(AppLocalizer.T($"Restored: {entry.DisplayName} ({detail})", $"복구됨: {entry.DisplayName} ({detail})"));
                    }
                    else
                    {
                        failed++;
                        logs.Add(AppLocalizer.T($"[Failed] {entry.DisplayName}: {detail}", $"[실패] {entry.DisplayName}: {detail}"));
                    }
                }
                else if (entry.RestoreStrategy == RestoreStrategy.CustomCommand)
                {
                    var cmd = AiSessionMatcher.ResolveRestoreCommand(entry);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c start \"\" {cmd}",
                        WorkingDirectory = SafeWorkingDirectory(entry.WorkingDirectory),
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    });
                    restored++;
                    logs.Add(AppLocalizer.T($"Restored (Custom): {entry.DisplayName}", $"복구됨 (커스텀): {entry.DisplayName}"));
                }
                else
                {
                    // DesktopApp / Executable
                    if (!string.IsNullOrWhiteSpace(entry.ExecutablePath) && File.Exists(entry.ExecutablePath))
                    {
                        var safeArgs = SanitizeDesktopArguments(entry.Arguments);
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = entry.ExecutablePath,
                            Arguments = safeArgs ?? string.Empty,
                            WorkingDirectory = SafeWorkingDirectory(entry.WorkingDirectory ?? Path.GetDirectoryName(entry.ExecutablePath)),
                            UseShellExecute = true
                        });
                        restored++;
                        logs.Add(AppLocalizer.T($"Restored (App): {entry.DisplayName}", $"복구됨 (앱): {entry.DisplayName}"));
                    }
                    else
                    {
                        failed++;
                        logs.Add(AppLocalizer.T(
                            $"[Failed] {entry.DisplayName}: executable path not found",
                            $"[실패] {entry.DisplayName}: 실행 파일 경로를 찾을 수 없음"));
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                logs.Add(AppLocalizer.T($"[Failed] {entry.DisplayName}: {ex.Message}", $"[실패] {entry.DisplayName}: {ex.Message}"));
            }

            await Task.Delay(150);
        }

        return (restored, failed, logs);
    }

    private static bool TryRestoreServiceOrDaemon(SavedAiSessionEntry entry, out string detail)
    {
        if (!string.IsNullOrWhiteSpace(entry.ServiceName))
        {
            try
            {
                using var sc = new ServiceController(entry.ServiceName);
                if (sc.Status != ServiceControllerStatus.Running && sc.Status != ServiceControllerStatus.StartPending)
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
                }
                detail = AppLocalizer.T(
                    $"Started Windows service '{entry.ServiceName}'",
                    $"Windows 서비스 '{entry.ServiceName}' 시작됨");
                return true;
            }
            catch
            {
                // Fall through to executable/daemon launch
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.ExecutablePath) && File.Exists(entry.ExecutablePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = entry.ExecutablePath,
                WorkingDirectory = SafeWorkingDirectory(Path.GetDirectoryName(entry.ExecutablePath)),
                UseShellExecute = true
            });
            detail = AppLocalizer.T("Executable relaunched", "실행 파일 재시작됨");
            return true;
        }

        if (!string.IsNullOrWhiteSpace(entry.RestoreCommand))
        {
            var cmd = AiSessionMatcher.ResolveRestoreCommand(entry);
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-WindowStyle Hidden -Command \"{cmd.Replace("\"", "\\\"")}\"",
                WorkingDirectory = SafeWorkingDirectory(entry.WorkingDirectory),
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            detail = AppLocalizer.T($"Daemon command launched ({cmd})", $"데몬 명령 실행 ({cmd})");
            return true;
        }

        detail = AppLocalizer.T("No service or executable path available to restore.", "복구할 서비스 또는 실행 경로가 없습니다.");
        return false;
    }

    private static bool TryLaunchCliSession(SavedAiSessionEntry entry, bool useWindowsTerminal, out string? error)
    {
        try
        {
            var cmd = AiSessionMatcher.ResolveRestoreCommand(entry);
            var cwd = SafeWorkingDirectory(entry.WorkingDirectory);

            if (useWindowsTerminal)
            {
                var wtArgs = AiSessionMatcher.BuildWindowsTerminalMultiTabArguments(new[] { entry });
                Process.Start(new ProcessStartInfo
                {
                    FileName = "wt.exe",
                    Arguments = wtArgs,
                    WorkingDirectory = cwd,
                    UseShellExecute = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoExit -Command \"{cmd.Replace("\"", "\\\"")}\"",
                    WorkingDirectory = cwd,
                    UseShellExecute = true
                });
            }

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Strips Chromium/Electron internal subprocess arguments (e.g., --type=renderer)
    /// so relaunching a desktop app starts its normal UI window cleanly.
    /// </summary>
    private static string? SanitizeDesktopArguments(string? args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return null;

        if (args.Contains("--type=", StringComparison.OrdinalIgnoreCase) ||
            args.Contains("--gpu-preferences", StringComparison.OrdinalIgnoreCase) ||
            args.Contains("--utility-sub-type", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return args;
    }

    private static string SafeWorkingDirectory(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
            return candidate;
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCommandAvailable(string exeName)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "where.exe",
                Arguments = exeName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            if (proc is null) return false;
            proc.WaitForExit(1500);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
