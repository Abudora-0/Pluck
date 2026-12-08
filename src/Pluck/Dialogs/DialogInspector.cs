using System.Diagnostics;
using System.Windows.Automation;
using Pluck.Core.Dialogs;
using Pluck.Interop;

namespace Pluck.Dialogs;

internal sealed record DialogControls(nint NameEdit, string NameBoxId, nint ConfirmButton, nint FileType);

internal sealed record DialogInfo(
    nint Handle,
    string ProcessName,
    uint ProcessId,
    DialogMode Mode,
    string FileName,
    string FileType,
    ScreenRect Bounds)
{
    /// <summary>An Open dialog that takes several files at once.</summary>
    public bool Multiple { get; init; }
}

/// <summary>Decides whether a window is a standard Open or Save dialog and reads what Pluck needs from it.</summary>
internal static class DialogInspector
{
    private const int OpenFileTypeCombo = 1136;
    private const long ListSingleSelection = 0x4;

    public static void WarmUp()
    {
        try
        {
            _ = AutomationElement.RootElement;
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
        }
    }

    public static DialogInfo? Inspect(nint hwnd)
    {
        if (!Native.IsWindowVisible(hwnd) || Native.ClassName(hwnd) != DialogRules.WindowClass) return null;
        Native.GetWindowThreadProcessId(hwnd, out var processId);
        if (processId == Environment.ProcessId) return null;
        if (Native.IsElevated(processId) && !Environment.IsPrivilegedProcess) return null;

        var controls = FindControls(hwnd);
        if (controls is null || !ConfirmedByAutomation(controls)) return null;

        var mode = DialogRules.Classify(controls.NameBoxId, Native.Text(controls.ConfirmButton));
        if (mode is null) return null;

        return new DialogInfo(
            hwnd,
            ProcessName(processId),
            processId,
            mode.Value,
            mode == DialogMode.Save ? Path.GetFileName(Native.Text(controls.NameEdit)) : "",
            controls.FileType == 0 ? "" : Native.Text(controls.FileType),
            Native.Bounds(hwnd))
        {
            Multiple = mode == DialogMode.Open && AllowsMany(hwnd),
        };
    }

    /// <summary>The dialog's own file list says whether it lets several files be chosen.</summary>
    private static bool AllowsMany(nint hwnd)
    {
        foreach (var child in Native.Descendants(hwnd))
        {
            var name = Native.ClassName(child);
            if (name == "SysListView32") return (Native.Style(child) & ListSingleSelection) == 0;
            if (name != "DirectUIHWND" || Native.ClassName(Native.GetParent(child)) != "SHELLDLL_DefView") continue;
            try
            {
                // The window is usually the list itself. Its items come after it, so the search stops early.
                var list = AutomationElement.FromHandle(child).FindFirst(TreeScope.Subtree,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List));
                return list?.TryGetCurrentPattern(SelectionPattern.Pattern, out var pattern) == true
                    && ((SelectionPattern)pattern).Current.CanSelectMultiple;
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                return false;
            }
        }
        return false;
    }

    /// <summary>
    /// A file dialog in an app running as administrator. Windows keeps a normal app out of those,
    /// but the window and its controls can still be seen, which is enough to say why Pluck stays away.
    /// </summary>
    public static string? BlockedApp(nint hwnd)
    {
        if (Environment.IsPrivilegedProcess || !Native.IsWindowVisible(hwnd) || Native.ClassName(hwnd) != DialogRules.WindowClass) return null;
        Native.GetWindowThreadProcessId(hwnd, out var processId);
        if (!Native.IsElevated(processId) || FindControls(hwnd) is null) return null;
        return ProcessName(processId);
    }

    /// <summary>The name in a Save dialog's filename box, as it stands now.</summary>
    public static string? FileName(nint hwnd) =>
        FindControls(hwnd) is { } controls ? Path.GetFileName(Native.Text(controls.NameEdit)) : null;

    /// <summary>
    /// Locates the controls by window handle and control id. Walking the whole automation tree instead
    /// would crawl every item in the dialog's file list.
    /// </summary>
    public static DialogControls? FindControls(nint hwnd)
    {
        var all = Native.Descendants(hwnd);
        nint button = 0, openCombo = 0, saveEdit = 0, legacyEdit = 0, openType = 0, saveType = 0;

        foreach (var child in all)
        {
            var id = Native.GetDlgCtrlID(child).ToString();
            var name = Native.ClassName(child);
            if (id == DialogRules.ConfirmButton && name == "Button" && Native.GetParent(child) == hwnd) button = child;
            else if (id == DialogRules.OpenNameCombo && name.StartsWith("ComboBox", StringComparison.Ordinal) && openCombo == 0) openCombo = child;
            else if (id == DialogRules.LegacyNameEdit && name == "Edit") legacyEdit = child;
            else if (id == DialogRules.SaveNameEdit && name == "Edit" && InFloatingSink(child)) saveEdit = child;

            if (name == "ComboBox" && id == OpenFileTypeCombo.ToString()) openType = child;
            else if (name == "ComboBox" && saveType == 0 && Native.ClassName(Native.GetParent(child)) == "FloatNotifySink"
                && !Native.Descendants(child).Any(c => Native.ClassName(c) == "Edit")) saveType = child;
        }

        if (button == 0) return null;
        if (saveEdit != 0) return new DialogControls(saveEdit, DialogRules.SaveNameHost, button, saveType);
        if (openCombo != 0)
        {
            var edit = Native.Descendants(openCombo).FirstOrDefault(c => Native.ClassName(c) == "Edit");
            if (edit != 0) return new DialogControls(edit, DialogRules.OpenNameCombo, button, openType);
        }
        return legacyEdit != 0 ? new DialogControls(legacyEdit, DialogRules.LegacyNameEdit, button, openType) : null;
    }

    private static bool InFloatingSink(nint edit)
    {
        var combo = Native.GetParent(edit);
        return Native.ClassName(combo) == "ComboBox" && Native.ClassName(Native.GetParent(combo)) == "FloatNotifySink";
    }

    private static bool ConfirmedByAutomation(DialogControls controls)
    {
        try
        {
            var edit = AutomationElement.FromHandle(controls.NameEdit);
            var button = AutomationElement.FromHandle(controls.ConfirmButton);
            return edit.TryGetCurrentPattern(ValuePattern.Pattern, out _)
                && button.TryGetCurrentPattern(InvokePattern.Pattern, out _);
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private static string ProcessName(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName + ".exe";
        }
        catch (ArgumentException)
        {
            return "unknown";
        }
    }
}
