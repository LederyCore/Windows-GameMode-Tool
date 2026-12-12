using System.Diagnostics;
using System.Management;
using GameModeTool.Core.Models;

namespace GameModeTool.App.Native;

public sealed class ProcessInspector
{
    public List<InspectedProcess> SnapshotRunningProcesses(bool includeWorkingDirectory = false)
    {
        var wmiMap = QueryWmiProcessMetadata();
        var results = new List<InspectedProcess>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                int pid = proc.Id;
                wmiMap.TryGetValue(pid, out var meta);

                string? exePath = meta.ExecutablePath;
                // Intentionally avoid proc.MainModule here: calling MainModule opens every process
                // with PROCESS_VM_READ, which kernel anti-cheats (Vanguard, EAC, BattlEye, etc.)
                // inspect and flag. WMI metadata provides ExecutablePath passively without touching
                // game or anti-cheat process handles.

                string? cwd = null;
                if (includeWorkingDirectory)
                {
                    cwd = Win32Interop.TryReadProcessWorkingDirectory(pid);
                }

                results.Add(new InspectedProcess
                {
                    Pid = pid,
                    ParentPid = meta.ParentPid,
                    ProcessName = proc.ProcessName,
                    ExecutablePath = exePath,
                    CommandLine = meta.CommandLine,
                    WorkingDirectory = cwd,
                    WorkingSetBytes = SafeGetWorkingSet(proc),
                    HasMainWindow = proc.MainWindowHandle != IntPtr.Zero,
                    MainWindowTitle = SafeGetWindowTitle(proc)
                });
            }
            catch
            {
                // Process exited mid-enumeration
            }
            finally
            {
                proc.Dispose();
            }
        }

        return results;
    }

    public string? TryPopulateWorkingDirectory(int pid) => Win32Interop.TryReadProcessWorkingDirectory(pid);

    public string? TryPopulateExecutablePath(int pid) => Win32Interop.TryGetProcessImagePathLimited(pid);

    private static Dictionary<int, (int ParentPid, string? ExecutablePath, string? CommandLine)> QueryWmiProcessMetadata()
    {
        var map = new Dictionary<int, (int, string?, string?)>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, ParentProcessId, ExecutablePath, CommandLine FROM Win32_Process");
            using var results = searcher.Get();

            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    if (obj["ProcessId"] is null)
                        continue;

                    int pid = Convert.ToInt32(obj["ProcessId"]);
                    int ppid = obj["ParentProcessId"] is not null ? Convert.ToInt32(obj["ParentProcessId"]) : 0;
                    string? exe = obj["ExecutablePath"] as string;
                    string? cmd = obj["CommandLine"] as string;
                    map[pid] = (ppid, exe, cmd);
                }
            }
        }
        catch
        {
            // Fallback gracefully if WMI is temporarily unavailable
        }

        return map;
    }

    private static long SafeGetWorkingSet(Process proc)
    {
        try { return proc.WorkingSet64; }
        catch { return 0; }
    }

    private static string? SafeGetWindowTitle(Process proc)
    {
        try { return string.IsNullOrWhiteSpace(proc.MainWindowTitle) ? null : proc.MainWindowTitle; }
        catch { return null; }
    }
}
