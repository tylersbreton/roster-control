using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using RosterControl.UI.Services;

namespace RosterControl.Desktop.Services;

/// <summary>
/// A system-wide keyboard shortcut (Windows <c>RegisterHotKey</c>) delivered to a window's message loop, so it works
/// while another app (or the game, in borderless mode) has focus. Only one shortcut at a time. Parsing and display:
/// <see cref="HotkeyText"/>.
/// </summary>
public sealed class GlobalHotkey : IGlobalHotkey
{
    private const int HotkeyId = 0x5243; // "RC"
    private const uint WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    private readonly TopLevel _window;
    private readonly Action _pressed;
    private IntPtr _hwnd;
    private bool _hooked;

    public GlobalHotkey(TopLevel window, Action pressed)
    {
        _window = window;
        _pressed = pressed;
    }

    public bool IsRegistered { get; private set; }

    /// <summary>Registers <paramref name="gesture"/> (replacing any previous one). False when unsupported or taken by another app.</summary>
    public bool Register(KeyGesture gesture)
    {
        Unregister();
        if (!OperatingSystem.IsWindows() || !HotkeyText.IsValid(gesture)) return false;
        if (_window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return false;
        _hwnd = handle.Handle;
        if (!_hooked)
        {
            Win32Properties.AddWndProcHookCallback(_window, Hook);
            _hooked = true;
        }
        IsRegistered = RegisterHotKey(_hwnd, HotkeyId, Modifiers(gesture.KeyModifiers) | ModNoRepeat, HotkeyText.VirtualKey(gesture.Key));
        return IsRegistered;
    }

    public void Unregister()
    {
        if (IsRegistered && _hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, HotkeyId);
        IsRegistered = false;
    }

    public void Dispose()
    {
        Unregister();
        if (_hooked) Win32Properties.RemoveWndProcHookCallback(_window, Hook);
        _hooked = false;
    }

    private IntPtr Hook(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt64() == HotkeyId)
        {
            handled = true;
            Dispatcher.UIThread.Post(_pressed);
        }
        return IntPtr.Zero;
    }

    internal static uint Modifiers(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Alt) ? ModAlt : 0) |
        (modifiers.HasFlag(KeyModifiers.Control) ? ModControl : 0) |
        (modifiers.HasFlag(KeyModifiers.Shift) ? ModShift : 0) |
        (modifiers.HasFlag(KeyModifiers.Meta) ? ModWin : 0);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>The quick look shortcut, registered with the system: <see cref="GlobalHotkey"/> (Windows) or <see cref="MacGlobalHotkey"/>.</summary>
public interface IGlobalHotkey : IDisposable
{
    bool IsRegistered { get; }

    /// <summary>Registers <paramref name="gesture"/> (replacing any previous one). False when unsupported or taken by another app.</summary>
    bool Register(KeyGesture gesture);

    void Unregister();
}
