using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameModeTool.App.Native;

public sealed class PowerPlanManager
{
    public static readonly Guid BalancedScheme = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformanceScheme = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid UltimatePerformanceScheme = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    public Guid? GetActivePowerPlan()
    {
        IntPtr guidPtr = IntPtr.Zero;
        try
        {
            uint result = Win32Interop.PowerGetActiveScheme(IntPtr.Zero, out guidPtr);
            if (result != 0 || guidPtr == IntPtr.Zero)
                return null;

            return Marshal.PtrToStructure<Guid>(guidPtr);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (guidPtr != IntPtr.Zero)
                Win32Interop.LocalFree(guidPtr);
        }
    }

    public bool SetActivePowerPlan(Guid schemeGuid)
    {
        try
        {
            var copy = schemeGuid;
            if (Win32Interop.PowerSetActiveScheme(IntPtr.Zero, ref copy) == 0)
                return true;

            // Fallback via powercfg CLI (works across Modern Standby/custom OEM plans when registered)
            return RunPowerCfg($"/setactive {schemeGuid:D}");
        }
        catch
        {
            return false;
        }
    }

    public bool SwitchToPerformancePlan(bool preferUltimate)
    {
        if (preferUltimate)
        {
            if (SetActivePowerPlan(UltimatePerformanceScheme))
                return true;
        }

        if (SetActivePowerPlan(HighPerformanceScheme))
            return true;

        return false;
    }

    private static bool RunPowerCfg(string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return false;
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
