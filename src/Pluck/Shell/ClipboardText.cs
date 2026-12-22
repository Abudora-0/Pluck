using System.Runtime.InteropServices;

namespace Pluck.Shell;

internal static class ClipboardText
{
    /// <summary>Puts text on the clipboard. False if another app would not let it.</summary>
    public static bool Set(string text)
    {
        var before = GetClipboardSequenceNumber();
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            // A clipboard watcher can block the last step, after the text has already gone on. Then the
            // clipboard has changed and is Pluck's.
            GetWindowThreadProcessId(GetClipboardOwner(), out var owner);
            return owner == Environment.ProcessId && GetClipboardSequenceNumber() != before;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern nint GetClipboardOwner();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
