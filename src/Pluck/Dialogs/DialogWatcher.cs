using Pluck.Core.Dialogs;
using Pluck.Interop;

namespace Pluck.Dialogs;

/// <summary>
/// Watches window events for file dialogs. Must be created on the UI thread; events are raised there too.
/// </summary>
internal sealed class DialogWatcher : IDisposable
{
    private const int InspectAttempts = 30;
    private static readonly TimeSpan InspectPause = TimeSpan.FromMilliseconds(50);

    private readonly SynchronizationContext _ui = SynchronizationContext.Current
        ?? throw new InvalidOperationException("DialogWatcher needs a UI thread.");
    private readonly Native.WinEventProc _callback;
    private readonly List<nint> _hooks = [];
    private readonly Dictionary<nint, nint> _moveHooks = [];
    private readonly HashSet<nint> _known = [];
    private readonly HashSet<nint> _inspecting = [];
    private readonly HashSet<nint> _blocked = [];

    public DialogWatcher() => _callback = OnEvent;

    public event Action<DialogInfo>? Opened;
    public event Action<nint>? Closed;
    public event Action<nint>? Moved;
    public event Action<nint>? ForegroundChanged;
    /// <summary>A file dialog Pluck cannot reach, with the name of its app.</summary>
    public event Action<string>? Blocked;

    public void Start()
    {
        Hook(Native.EventSystemForeground, Native.EventSystemForeground);
        Hook(Native.EventObjectDestroy, Native.EventObjectHide);
        Consider(Native.GetForegroundWindow());
        // The first UI Automation call is slow, so take that cost now rather than when the first dialog opens.
        Task.Run(() => DialogInspector.WarmUp());
    }

    private void Hook(uint min, uint max) =>
        _hooks.Add(Native.SetWinEventHook(min, max, 0, _callback, 0, 0, Native.WinEventOutOfContext));

    private void OnEvent(nint hook, uint type, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == 0) return;
        switch (type)
        {
            case Native.EventSystemForeground:
                ForegroundChanged?.Invoke(hwnd);
                Consider(hwnd);
                break;
            case Native.EventObjectShow:
                Consider(hwnd);
                break;
            case Native.EventObjectDestroy or Native.EventObjectHide:
                Forget(hwnd);
                break;
            case Native.EventObjectLocationChange:
                if (_known.Contains(hwnd)) Moved?.Invoke(hwnd);
                break;
        }
    }

    private async void Consider(nint hwnd)
    {
        if (hwnd == 0 || _known.Contains(hwnd) || _blocked.Contains(hwnd) || Native.ClassName(hwnd) != DialogRules.WindowClass) return;
        if (!_inspecting.Add(hwnd)) return;
        try
        {
            // The window is often announced before its controls exist, so look a few times.
            var (info, blockedApp) = await Task.Run(async () =>
            {
                for (var attempt = 0; attempt < InspectAttempts && Native.IsWindow(hwnd); attempt++)
                {
                    if (DialogInspector.Inspect(hwnd) is { } found) return (found, (string?)null);
                    if (DialogInspector.BlockedApp(hwnd) is { } app) return ((DialogInfo?)null, app);
                    await Task.Delay(InspectPause);
                }
                return (null, (string?)null);
            });
            _ui.Post(_ =>
            {
                if (blockedApp is not null) Refuse(hwnd, blockedApp);
                else Accept(hwnd, info);
            }, null);
        }
        catch (Exception e)
        {
            Log.Write($"Inspecting window {hwnd:X} failed: {e}");
            _inspecting.Remove(hwnd);
        }
    }

    private void Accept(nint hwnd, DialogInfo? info)
    {
        // Removed already means the window closed while it was being inspected.
        if (!_inspecting.Remove(hwnd) || info is null || !Native.IsWindowVisible(hwnd)) return;
        _known.Add(hwnd);

        var thread = Native.GetWindowThreadProcessId(hwnd, out var process);
        _moveHooks[hwnd] = Native.SetWinEventHook(Native.EventObjectLocationChange, Native.EventObjectLocationChange,
            0, _callback, process, thread, Native.WinEventOutOfContext);

        var b = info.Bounds;
        Log.Write($"Dialog {hwnd:X} class={DialogRules.WindowClass} process={info.ProcessName} ({info.ProcessId}) "
            + $"mode={info.Mode} bounds={b.Left},{b.Top} {b.Width}x{b.Height} type=\"{info.FileType}\"");
        Opened?.Invoke(info);
    }

    private void Refuse(nint hwnd, string app)
    {
        if (!_inspecting.Remove(hwnd) || !_blocked.Add(hwnd)) return;
        Log.Write($"Dialog {hwnd:X} in {app} runs as administrator, so Pluck cannot reach it");
        Blocked?.Invoke(app);
    }

    private void Forget(nint hwnd)
    {
        _inspecting.Remove(hwnd);
        _blocked.Remove(hwnd);
        if (!_known.Remove(hwnd)) return;
        if (_moveHooks.Remove(hwnd, out var hook)) Native.UnhookWinEvent(hook);
        Log.Write($"Dialog {hwnd:X} closed");
        Closed?.Invoke(hwnd);
    }

    public void Dispose()
    {
        foreach (var hook in _hooks.Concat(_moveHooks.Values)) Native.UnhookWinEvent(hook);
        _hooks.Clear();
        _moveHooks.Clear();
    }
}
