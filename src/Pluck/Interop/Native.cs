using System.Runtime.InteropServices;
using System.Text;
using Pluck.Core.Dialogs;

namespace Pluck.Interop;

internal static class Native
{
    public const uint EventSystemForeground = 0x0003;
    public const uint EventObjectDestroy = 0x8001;
    public const uint EventObjectShow = 0x8002;
    public const uint EventObjectHide = 0x8003;
    public const uint EventObjectLocationChange = 0x800B;
    public const uint WinEventOutOfContext = 0;

    public const int WmGetText = 0x000D;
    public const int WmGetTextLength = 0x000E;
    private const int EmSetSel = 0x00B1;
    private const int EmReplaceSel = 0x00C2;
    public const int WmHotkey = 0x0312;
    public const int WmDpiChanged = 0x02E0;
    public const int ModNoRepeat = 0x4000;

    public const int WsExTopMost = 0x8;
    public const int WsExTransparent = 0x20;
    public const int WsExToolWindow = 0x80;
    public const int WsExLayered = 0x80000;
    public const int WsExNoActivate = 0x08000000;

    public const uint SwpNoSize = 0x1;
    public const uint SwpNoMove = 0x2;
    public const uint SwpNoZOrder = 0x4;
    public const uint SwpNoActivate = 0x10;

    private const int DwmwaExtendedFrameBounds = 9;
    private const uint SmtoAbortIfHung = 0x2;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x8;
    private const int TokenElevationClass = 20;

    public delegate void WinEventProc(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time);

    private delegate bool EnumWindowsProc(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    public static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, StringBuilder name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    public static long Style(nint hwnd) => GetWindowLongPtr(hwnd, -16);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, int fallback);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, int fallback);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    /// <summary>
    /// The scale of the monitor a window is on, not the window's own: an app that is not DPI aware
    /// reports 100% whatever the screen is set to.
    /// </summary>
    public static float ScaleOfMonitor(nint hwnd) => Scale(MonitorFromWindow(hwnd, 1));

    public static float ScaleOfMonitor(Point point) => Scale(MonitorFromPoint(point, 1));

    private static float Scale(nint monitor) =>
        GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96f : 1;

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint to, bool state);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    public static extern int GetDlgCtrlID(nint hwnd);

    [DllImport("user32.dll")]
    public static extern nint GetParent(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, EnumWindowsProc proc, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, int message, nint wParam, StringBuilder lParam,
        uint flags, uint timeout, out nint result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, int message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, int message, nint wParam, string lParam,
        uint flags, uint timeout, out nint result);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(nint hwnd, int id, int modifiers, int key);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(nint hwnd, int id);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint icon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(nint process, uint access, out nint token);

    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(nint token, int kind, out int value, int length, out int needed);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    public static string Title(nint hwnd)
    {
        var text = new StringBuilder(512);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static string ClassName(nint hwnd)
    {
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public static List<nint> Descendants(nint parent)
    {
        var found = new List<nint>();
        EnumChildWindows(parent, (child, _) =>
        {
            found.Add(child);
            return true;
        }, 0);
        return found;
    }

    /// <summary>Reads a control's text in another process, without hanging if that app is busy.</summary>
    public static string Text(nint hwnd)
    {
        if (SendMessageTimeout(hwnd, WmGetTextLength, 0, 0, SmtoAbortIfHung, 500, out var length) == 0) return "";
        var text = new StringBuilder((int)length + 1);
        SendMessageTimeout(hwnd, WmGetText, text.Capacity, text, SmtoAbortIfHung, 500, out _);
        return text.ToString();
    }

    /// <summary>Replaces an edit box's whole text the way a paste would, so its owner hears about the change.</summary>
    public static void ReplaceText(nint edit, string text)
    {
        SendMessageTimeout(edit, EmSetSel, 0, (nint)(-1), SmtoAbortIfHung, 500, out _);
        SendMessageTimeout(edit, EmReplaceSel, 1, text, SmtoAbortIfHung, 500, out _);
    }

    /// <summary>The visible frame of a window, without the invisible resize borders.</summary>
    public static ScreenRect Bounds(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var rect, Marshal.SizeOf<Rect>()) != 0)
            GetWindowRect(hwnd, out rect);
        return new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    /// <summary>
    /// Windows only lets the foreground app hand over focus, so briefly share its input queue.
    /// </summary>
    public static bool Focus(nint hwnd)
    {
        var foreground = GetForegroundWindow();
        if (foreground == hwnd) return true;
        var current = GetCurrentThreadId();
        var other = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
        var attached = other != 0 && other != current && AttachThreadInput(current, other, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(current, other, false);
        }
        return GetForegroundWindow() == hwnd;
    }

    public static bool IsElevated(uint processId)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == 0) return true;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return true;
            try
            {
                return GetTokenInformation(token, TokenElevationClass, out var elevated, sizeof(int), out _) && elevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
