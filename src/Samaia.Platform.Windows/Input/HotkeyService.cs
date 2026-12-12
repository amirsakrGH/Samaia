using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Samaia.Core.Input;
using static Samaia.Platform.Windows.Interop.NativeMethods;

namespace Samaia.Platform.Windows.Input;

public enum HotkeyRegistration { Registered, InvalidKey, InUse, Failed }

/// <summary>
/// System-wide hotkeys via RegisterHotKey on a message-only window (spec 9.6). A failed registration is reported,
/// never retried silently, and the key keeps working normally for other applications. Must live on a dispatcher thread.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    const uint MOD_NOREPEAT = 0x4000;
    const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    readonly HwndSource _window;
    readonly HashSet<int> _registered = [];

    public event EventHandler<int>? Pressed;

    public HotkeyService()
    {
        _window = new HwndSource(new HwndSourceParameters("Samaia.Hotkeys") { ParentWindow = new nint(-3) /* HWND_MESSAGE */, WindowStyle = 0 });
        _window.AddHook(WndProc);
    }

    public static bool TryGetVirtualKey(string keyName, out uint vk)
    {
        vk = 0;
        if (!Enum.TryParse<Key>(keyName, ignoreCase: true, out var key) || key == Key.None) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    public HotkeyRegistration Register(int id, HotkeyGesture gesture)
    {
        Unregister(id);
        if (!TryGetVirtualKey(gesture.Key, out uint vk)) return HotkeyRegistration.InvalidKey;
        if (RegisterHotKey(_window.Handle, id, (uint)gesture.Modifiers | MOD_NOREPEAT, vk))
        {
            _registered.Add(id);
            return HotkeyRegistration.Registered;
        }
        return Marshal.GetLastPInvokeError() == ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegistration.InUse : HotkeyRegistration.Failed;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id)) UnregisterHotKey(_window.Handle, id);
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered) UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _registered.Contains((int)wParam))
        {
            handled = true;
            Pressed?.Invoke(this, (int)wParam);
        }
        return 0;
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
