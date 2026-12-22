using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Input;
using Avalonia.Threading;
using RosterControl.UI.Services;

namespace RosterControl.Desktop.Services;

/// <summary>
/// A system-wide keyboard shortcut on a Mac (Carbon <c>RegisterEventHotKey</c>, which needs no Accessibility
/// permission), so quick look opens while another app or the game has focus. Only one shortcut at a time; it must be
/// registered on the main thread (Avalonia's UI thread on a Mac). Parsing and display: <see cref="HotkeyText"/>.
/// </summary>
public sealed class MacGlobalHotkey : IGlobalHotkey
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint KindHotKeyPressed = 5;
    private const uint ClassKeyboard = 0x6B657962; // 'keyb'
    private const uint Signature = 0x52435148; // 'RCQH'
    private const uint CmdKey = 1 << 8, ShiftKey = 1 << 9, OptionKey = 1 << 11, ControlKey = 1 << 12;

    // The handler is static (Carbon calls a plain function); it finds the shortcut's owner through this.
    private static MacGlobalHotkey? _current;

    private readonly Action _pressed;
    private IntPtr _hotKey;
    private IntPtr _handler;

    public MacGlobalHotkey(Action pressed) => _pressed = pressed;

    public bool IsRegistered => _hotKey != IntPtr.Zero;

    /// <summary>Registers <paramref name="gesture"/> (replacing any previous one). False when unsupported or taken by another app.</summary>
    public unsafe bool Register(KeyGesture gesture)
    {
        Unregister();
        if (!OperatingSystem.IsMacOS() || !HotkeyText.IsValid(gesture) || KeyCode(gesture.Key) is not { } code) return false;
        try
        {
            if (_handler == IntPtr.Zero)
            {
                var spec = new EventTypeSpec { EventClass = ClassKeyboard, EventKind = KindHotKeyPressed };
                IntPtr handler;
                if (InstallEventHandler(GetApplicationEventTarget(), (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)&OnHotKey, 1, &spec, IntPtr.Zero, &handler) != 0)
                    return false;
                _handler = handler;
            }
            IntPtr hotKey;
            var status = RegisterEventHotKey(code, Modifiers(gesture.KeyModifiers), new EventHotKeyId { Signature = Signature, Id = 1 }, GetApplicationEventTarget(), 0, &hotKey);
            if (status != 0)
            {
                Serilog.Log.Information("RegisterEventHotKey returned {Status} for {Shortcut}", status, HotkeyText.Format(gesture));
                return false;
            }
            _hotKey = hotKey;
            _current = this;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Serilog.Log.Warning(ex, "Carbon hot keys unavailable");
            return false;
        }
    }

    public void Unregister()
    {
        if (_hotKey == IntPtr.Zero) return;
        UnregisterEventHotKey(_hotKey);
        _hotKey = IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        if (_handler != IntPtr.Zero) RemoveEventHandler(_handler);
        _handler = IntPtr.Zero;
        if (ReferenceEquals(_current, this)) _current = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnHotKey(IntPtr callRef, IntPtr eventRef, IntPtr userData)
    {
        if (_current is { IsRegistered: true } owner) Dispatcher.UIThread.Post(owner._pressed);
        return 0; // noErr
    }

    internal static uint Modifiers(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Meta) ? CmdKey : 0) |
        (modifiers.HasFlag(KeyModifiers.Shift) ? ShiftKey : 0) |
        (modifiers.HasFlag(KeyModifiers.Alt) ? OptionKey : 0) |
        (modifiers.HasFlag(KeyModifiers.Control) ? ControlKey : 0);

    /// <summary>The Mac's virtual key code (US layout positions, as <c>kVK_*</c>) for the keys <see cref="HotkeyText"/> allows.</summary>
    internal static uint? KeyCode(Key key) => key switch
    {
        >= Key.A and <= Key.Z => Letters[key - Key.A],
        >= Key.D0 and <= Key.D9 => Digits[key - Key.D0],
        >= Key.NumPad0 and <= Key.NumPad9 => NumPad[key - Key.NumPad0],
        >= Key.F1 and <= Key.F20 => FKeys[key - Key.F1],
        Key.Space => 0x31,
        Key.OemTilde => 0x32,
        Key.Insert => 0x72, // Help, where a Mac keyboard has Insert
        Key.Home => 0x73,
        Key.End => 0x77,
        Key.PageUp => 0x74,
        Key.PageDown => 0x79,
        _ => null,
    };

    private static readonly uint[] Letters =
    [
        0x00, 0x0B, 0x08, 0x02, 0x0E, 0x03, 0x05, 0x04, 0x22, 0x26, 0x28, 0x25, 0x2E, // A–M
        0x2D, 0x1F, 0x23, 0x0C, 0x0F, 0x01, 0x11, 0x20, 0x09, 0x0D, 0x07, 0x10, 0x06, // N–Z
    ];

    private static readonly uint[] Digits = [0x1D, 0x12, 0x13, 0x14, 0x15, 0x17, 0x16, 0x1A, 0x1C, 0x19];
    private static readonly uint[] NumPad = [0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5B, 0x5C];

    private static readonly uint[] FKeys =
    [
        0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, // F1–F10
        0x67, 0x6F, 0x69, 0x6B, 0x71, 0x6A, 0x40, 0x4F, 0x50, 0x5A, // F11–F20
    ];

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTypeSpec
    {
        public uint EventClass;
        public uint EventKind;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHotKeyId
    {
        public uint Signature;
        public uint Id;
    }

    [DllImport(Carbon)]
    private static extern IntPtr GetApplicationEventTarget();

    [DllImport(Carbon)]
    private static extern unsafe int InstallEventHandler(IntPtr target, IntPtr handler, uint numTypes, EventTypeSpec* list, IntPtr userData, IntPtr* outRef);

    [DllImport(Carbon)]
    private static extern int RemoveEventHandler(IntPtr handler);

    [DllImport(Carbon)]
    private static extern unsafe int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyId id, IntPtr target, uint options, IntPtr* outRef);

    [DllImport(Carbon)]
    private static extern int UnregisterEventHotKey(IntPtr hotKey);
}
