using Pluck.Core.Settings;
using Pluck.Interop;

namespace Pluck.Shell;

/// <summary>
/// Owns the summon hotkey. It is only registered while a file dialog is in front, so Ctrl+Space keeps
/// working in editors and everywhere else.
/// </summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int Id = 1;
    private bool _registered;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public event Action? Pressed;

    public bool Register(HotkeySpec spec)
    {
        Unregister();
        _registered = Native.RegisterHotKey(Handle, Id, (int)spec.Modifiers | Native.ModNoRepeat, spec.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered) Native.UnregisterHotKey(Handle, Id);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WmHotkey) Pressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}
