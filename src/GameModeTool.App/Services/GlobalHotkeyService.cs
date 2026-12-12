using System.Windows.Interop;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;
using GameModeTool.Core.Services;

namespace GameModeTool.App.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int BaseHotkeyId = 9000;
    private readonly Dictionary<int, HotkeyAction> _registeredIds = new();
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public void Attach(IntPtr windowHandle)
    {
        Detach();
        _hwnd = windowHandle;
        _hwndSource = HwndSource.FromHwnd(windowHandle);
        _hwndSource?.AddHook(WndProc);
    }

    public List<string> RegisterAll(IEnumerable<HotkeyBinding> bindings)
    {
        UnregisterAll();
        var errors = new List<string>();
        if (_hwnd == IntPtr.Zero)
            return errors;

        int id = BaseHotkeyId;
        foreach (var binding in bindings)
        {
            if (!binding.Enabled || binding.VirtualKey <= 0)
                continue;

            uint modifiers = (uint)binding.Modifiers | Win32Interop.MOD_NOREPEAT;
            bool ok = Win32Interop.RegisterHotKey(_hwnd, id, modifiers, (uint)binding.VirtualKey);
            if (ok)
            {
                _registeredIds[id] = binding.Action;
            }
            else
            {
                errors.Add(AppLocalizer.T(
                    $"Failed to register {HotkeyBinding.GetActionLabel(binding.Action)} ({binding.DisplayGesture}) — conflict with another app",
                    $"{HotkeyBinding.GetActionLabel(binding.Action)} ({binding.DisplayGesture}) 등록 실패 (다른 앱과 충돌)"));
            }

            id++;
        }

        return errors;
    }

    public void UnregisterAll()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (var id in _registeredIds.Keys)
            {
                Win32Interop.UnregisterHotKey(_hwnd, id);
            }
        }
        _registeredIds.Clear();
    }

    public void Detach()
    {
        UnregisterAll();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        _hwnd = IntPtr.Zero;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_registeredIds.TryGetValue(id, out var action))
            {
                handled = true;
                HotkeyPressed?.Invoke(this, action);
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose() => Detach();
}
