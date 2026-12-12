using System.Diagnostics;
using System.ServiceProcess;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;
using Microsoft.Win32;

namespace GameModeTool.App.Services;

public sealed class GameOptimizerService
{
    private const string GameBarRegistryPath = @"Software\Microsoft\GameBar";
    private const string AutoGameModeValueName = "AutoGameModeEnabled";

    private readonly AiSessionController _aiController;
    private readonly PowerPlanManager _powerPlanManager;
    private readonly SnapshotStore _snapshotStore;
    private readonly DiscordOptimizerService _discordOptimizer;

    public GameOptimizerService(
        AiSessionController aiController,
        PowerPlanManager powerPlanManager,
        SnapshotStore snapshotStore,
        DiscordOptimizerService discordOptimizer)
    {
        _aiController = aiController;
        _powerPlanManager = powerPlanManager;
        _snapshotStore = snapshotStore;
        _discordOptimizer = discordOptimizer;
    }

    public OptimizationSnapshot? CurrentSnapshot => _snapshotStore.Load();

    public bool IsGameModeActive => _snapshotStore.Load()?.IsGameModeActive == true;

    public async Task<OptimizationResult> OptimizeAsync(
        AppSettings settings,
        IReadOnlyList<DetectedAiSession>? preselectedSessions = null)
    {
        var result = new OptimizationResult();
        var existingSnapshot = _snapshotStore.Load();
        var snapshot = existingSnapshot?.IsGameModeActive == true
            ? existingSnapshot
            : new OptimizationSnapshot { IsGameModeActive = true, CapturedAtUtc = DateTimeOffset.UtcNow };

        // 1. Detect & stop selected AI sessions.
        var sessionsToStop = preselectedSessions ?? _aiController.DetectRunningSessions(settings.AiRules);
        var (savedEntries, killedCount, aiLogs) = await _aiController.StopSessionsAsync(
            sessionsToStop, settings.Optimization.GracefulCloseTimeoutMs);

        result.Logs.AddRange(aiLogs);
        result.StoppedSessionCount = savedEntries.Count;

        // Merge newly stopped sessions into snapshot without duplicating already saved entries.
        foreach (var entry in savedEntries)
        {
            bool exists = snapshot.StoppedSessions.Any(s =>
                string.Equals(s.RuleId, entry.RuleId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.WorkingDirectory, entry.WorkingDirectory, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.ExecutablePath, entry.ExecutablePath, StringComparison.OrdinalIgnoreCase));

            if (!exists)
                snapshot.StoppedSessions.Add(entry);
        }

        result.FreedMemoryMb = Math.Round(savedEntries.Sum(e => e.FreedMemoryBytes) / (1024.0 * 1024.0), 1);

        // 2. Pause optional Windows services (e.g. Ollama Windows Service).
        foreach (var serviceName in settings.Optimization.ServicesToPause.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            if (TryStopWindowsService(serviceName, out var log))
            {
                if (!snapshot.StoppedServices.Contains(serviceName, StringComparer.OrdinalIgnoreCase))
                    snapshot.StoppedServices.Add(serviceName);
                result.StoppedServiceCount++;
            }
            if (!string.IsNullOrWhiteSpace(log))
                result.Logs.Add(log);
        }

        // 3. Enable Windows native Game Mode.
        if (settings.Optimization.EnableWindowsGameMode)
        {
            snapshot.PreviousAutoGameModeEnabled ??= ReadWindowsGameModeEnabled();
            if (SetWindowsGameModeEnabled(true))
            {
                result.GameModeEnabled = true;
                result.Logs.Add(AppLocalizer.T("Windows Game Mode enabled", "Windows 게임 모드 활성화 완료"));
            }
        }

        // 4. Switch to High / Ultimate Performance power plan.
        if (settings.Optimization.SwitchToHighPerformancePowerPlan)
        {
            if (string.IsNullOrWhiteSpace(snapshot.PreviousPowerPlanGuid))
            {
                var currentGuid = _powerPlanManager.GetActivePowerPlan();
                snapshot.PreviousPowerPlanGuid = currentGuid?.ToString("D");
            }

            if (_powerPlanManager.SwitchToPerformancePlan(settings.Optimization.PreferUltimatePerformancePlan))
            {
                result.PowerPlanSwitched = true;
                result.Logs.Add(settings.Optimization.PreferUltimatePerformancePlan
                    ? AppLocalizer.T("Power plan switched to Ultimate Performance", "전원 관리: 최고 성능(Ultimate Performance) 전환 완료")
                    : AppLocalizer.T("Power plan switched to High Performance", "전원 관리: 고성능(High Performance) 전환 완료"));
            }
        }

        // 5. Trim working set memory of background processes (excluding games & anti-cheat services).
        if (settings.Optimization.TrimBackgroundMemory)
        {
            result.TrimmedProcessCount = TrimBackgroundProcessMemory(settings.Optimization.WatchedGameProcesses);
            result.Logs.Add(AppLocalizer.T(
                $"Trimmed memory for {result.TrimmedProcessCount} background process(es)",
                $"백그라운드 프로세스 {result.TrimmedProcessCount}개 메모리 정리 완료"));
        }

        // 6. Apply Discord optimization mode (keep / low-priority + RAM trim / close & restore).
        var discordOptLog = await _discordOptimizer.ApplyGameModeAsync(settings.Discord, snapshot);
        if (!string.IsNullOrWhiteSpace(discordOptLog))
        {
            result.Logs.Add(discordOptLog);
        }

        // 7. Optionally boost active foreground game priority.
        if (settings.Optimization.BoostForegroundGamePriority)
        {
            if (TryBoostForegroundGame(settings.Optimization.WatchedGameProcesses, out var boostedName))
            {
                result.Logs.Add(AppLocalizer.T(
                    $"Boosted game process priority: {boostedName}",
                    $"게임 프로세스 우선순위 상승: {boostedName}"));
            }
        }

        snapshot.IsGameModeActive = true;
        _snapshotStore.Save(snapshot);

        result.Success = true;
        result.Summary = savedEntries.Count > 0
            ? AppLocalizer.T(
                $"Optimized: stopped {savedEntries.Count} AI session(s) ({result.FreedMemoryMb:F0} MB freed)",
                $"최적화 완료: AI 세션 {savedEntries.Count}개 종료 ({result.FreedMemoryMb:F0} MB 회수)")
            : AppLocalizer.T(
                $"Optimized: Game Mode ON & trimmed {result.TrimmedProcessCount} background process(es)",
                $"최적화 완료: 게임 모드 활성화 & 백그라운드 {result.TrimmedProcessCount}개 정리");

        return result;
    }

    public async Task<RestoreResult> RestoreAllAsync(AppSettings settings)
    {
        var result = new RestoreResult();
        var snapshot = _snapshotStore.Load();

        if (snapshot is null)
        {
            result.Success = false;
            result.Summary = AppLocalizer.T(
                "No saved AI session snapshot found to restore.",
                "복구할 저장된 AI 세션 스냅샷이 없습니다.");
            return result;
        }

        // 1. Restart paused Windows services.
        foreach (var serviceName in snapshot.StoppedServices)
        {
            if (TryStartWindowsService(serviceName, out var log))
                result.RestartedServiceCount++;
            if (!string.IsNullOrWhiteSpace(log))
                result.Logs.Add(log);
        }

        // 2. Restore stopped AI sessions.
        var (restored, failed, aiLogs) = await _aiController.RestoreSessionsAsync(
            snapshot.StoppedSessions, settings.Optimization);
        result.RestoredSessionCount = restored;
        result.FailedSessionCount = failed;
        result.Logs.AddRange(aiLogs);

        // 3. Restore Discord priority or relaunch Discord if it was closed.
        var discordRestoreLog = _discordOptimizer.Restore(snapshot);
        if (!string.IsNullOrWhiteSpace(discordRestoreLog))
            result.Logs.Add(discordRestoreLog);

        // 4. Restore previous power plan.
        if (!string.IsNullOrWhiteSpace(snapshot.PreviousPowerPlanGuid) &&
            Guid.TryParse(snapshot.PreviousPowerPlanGuid, out var prevGuid))
        {
            if (_powerPlanManager.SetActivePowerPlan(prevGuid))
            {
                result.PowerPlanRestored = true;
                result.Logs.Add(AppLocalizer.T(
                    "Restored previous Windows power plan",
                    "이전 Windows 전원 관리 옵션으로 복원 완료"));
            }
        }

        // 4. Restore previous Windows Game Mode setting if it was originally disabled.
        if (snapshot.PreviousAutoGameModeEnabled.HasValue && !snapshot.PreviousAutoGameModeEnabled.Value)
        {
            SetWindowsGameModeEnabled(false);
        }

        _snapshotStore.Clear();

        result.Success = true;
        result.Summary = restored > 0
            ? AppLocalizer.T(
                $"Restored {restored} AI session(s)" + (failed > 0 ? $" ({failed} failed)" : ""),
                $"복구 완료: AI 세션 {restored}개 재실행" + (failed > 0 ? $" (실패 {failed}개)" : ""))
            : AppLocalizer.T(
                "Game Mode ended & previous system settings restored",
                "게임 모드 해제 및 이전 시스템 설정 복원 완료");

        return result;
    }

    private static bool? ReadWindowsGameModeEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(GameBarRegistryPath, writable: false);
            var val = key?.GetValue(AutoGameModeValueName);
            return val is int i ? i != 0 : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool SetWindowsGameModeEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(GameBarRegistryPath);
            key.SetValue(AutoGameModeValueName, enabled ? 1 : 0, RegistryValueKind.DWord);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly HashSet<string> AntiCheatProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "vgc", "vgtray", "RiotClientServices", "RiotClientUx", "RiotClientCrashHandler",
        "EasyAntiCheat", "EasyAntiCheat_EOS", "EasyAntiCheat_Setup",
        "BEService", "BEDaisy", "BattlEye",
        "FACEITService", "faceitclient",
        "GameMon", "GameMon64", "GameMon.des", "npggNT", "npggNT64",
        "xhunter1", "xspirit", "xxd-0.xem", "Wellbia",
        "PnkBstrA", "PnkBstrB",
        "SGuard64", "SGuardSvc64", "ACE-Tray", "ACE-Guard",
        "mhyprot2", "HoYoKProtect",
        "dwm", "csrss", "lsass", "smss", "wininit", "winlogon", "services", "System"
    };

    private static int TrimBackgroundProcessMemory(IReadOnlyList<string> watchedGames)
    {
        int trimmed = 0;
        int selfPid = Environment.ProcessId;
        IntPtr fgHwnd = Win32Interop.GetForegroundWindow();
        Win32Interop.GetWindowThreadProcessId(fgHwnd, out uint fgPid);

        var excludedNames = new HashSet<string>(AntiCheatProtectedProcesses, StringComparer.OrdinalIgnoreCase);
        foreach (var game in watchedGames)
        {
            if (!string.IsNullOrWhiteSpace(game))
                excludedNames.Add(AiSessionMatcher.NormalizeProcessName(game));
        }

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == selfPid || proc.Id == (int)fgPid || proc.Id <= 4)
                    continue;

                if (excludedNames.Contains(proc.ProcessName))
                    continue;

                IntPtr handle = Win32Interop.OpenProcess(
                    Win32Interop.PROCESS_SET_QUOTA | Win32Interop.PROCESS_QUERY_LIMITED_INFORMATION,
                    false,
                    proc.Id);

                if (handle != IntPtr.Zero)
                {
                    try
                    {
                        if (Win32Interop.EmptyWorkingSet(handle))
                            trimmed++;
                    }
                    finally
                    {
                        Win32Interop.CloseHandle(handle);
                    }
                }
            }
            catch
            {
                // Ignore system/protected processes
            }
            finally
            {
                proc.Dispose();
            }
        }

        return trimmed;
    }

    private static bool TryBoostForegroundGame(IReadOnlyList<string> watchedGames, out string? boostedName)
    {
        boostedName = null;
        try
        {
            IntPtr fgHwnd = Win32Interop.GetForegroundWindow();
            if (fgHwnd == IntPtr.Zero) return false;

            Win32Interop.GetWindowThreadProcessId(fgHwnd, out uint fgPid);
            if (fgPid == 0 || fgPid == (uint)Environment.ProcessId) return false;

            using var proc = Process.GetProcessById((int)fgPid);
            bool isWatched = watchedGames.Any(g =>
                string.Equals(AiSessionMatcher.NormalizeProcessName(g), proc.ProcessName, StringComparison.OrdinalIgnoreCase));

            if (!isWatched)
                return false;

            proc.PriorityClass = ProcessPriorityClass.High;
            boostedName = proc.ProcessName;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryStopWindowsService(string serviceName, out string? log)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            if (sc.Status == ServiceControllerStatus.Running)
            {
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                log = AppLocalizer.T($"Stopped Windows service: {serviceName}", $"Windows 서비스 중지: {serviceName}");
                return true;
            }
            log = null;
            return false;
        }
        catch
        {
            // Service not installed or requires admin privileges — ignore gracefully.
            log = null;
            return false;
        }
    }

    private static bool TryStartWindowsService(string serviceName, out string? log)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            if (sc.Status != ServiceControllerStatus.Running)
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
                log = AppLocalizer.T($"Restarted Windows service: {serviceName}", $"Windows 서비스 재시작: {serviceName}");
                return true;
            }
            log = null;
            return false;
        }
        catch
        {
            log = null;
            return false;
        }
    }
}
