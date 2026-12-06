using System.Windows.Automation;
using Pluck.Interop;

namespace Pluck.Dialogs;

internal enum FillResult
{
    Confirmed,
    Typed,
    Failed,
}

/// <summary>Puts a path in the dialog's filename box and presses its Open or Save button.</summary>
internal static class DialogFiller
{
    public static FillResult Fill(nint dialog, string text)
    {
        if (!Native.IsWindow(dialog)) return FillResult.Failed;
        var controls = DialogInspector.FindControls(dialog);
        if (controls is null) return FillResult.Failed;
        Native.Focus(dialog);

        try
        {
            if (SetAndInvoke(controls, text))
            {
                // A folder only moves the dialog. Leave the cursor in the name box for what comes next.
                if (text.EndsWith('\\')) ReturnToName(controls);
                return FillResult.Confirmed;
            }
        }
        catch (Exception e) when (IsAutomationFailure(e))
        {
            Log.Write($"UI Automation fill failed: {e.Message}");
        }

        try
        {
            if (TypeInto(dialog, controls, text)) return FillResult.Typed;
        }
        catch (Exception e) when (IsAutomationFailure(e))
        {
            Log.Write($"Typing fill failed: {e.Message}");
        }
        return FillResult.Failed;
    }

    private static bool SetAndInvoke(DialogControls controls, string text)
    {
        var edit = AutomationElement.FromHandle(controls.NameEdit);
        ((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);
        // The Save dialog shows a value set this way but still saves under the old name until it sees an edit.
        Native.ReplaceText(controls.NameEdit, text);
        if (Native.Text(controls.NameEdit) != text) return false;

        var button = AutomationElement.FromHandle(controls.ConfirmButton);
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        return true;
    }

    private static void ReturnToName(DialogControls controls)
    {
        // The dialog moves focus to its Save button while it navigates.
        Thread.Sleep(300);
        try
        {
            AutomationElement.FromHandle(controls.NameEdit).SetFocus();
        }
        catch (Exception e) when (IsAutomationFailure(e))
        {
        }
    }

    private static bool TypeInto(nint dialog, DialogControls controls, string text)
    {
        if (!Native.Focus(dialog)) return false;
        AutomationElement.FromHandle(controls.NameEdit).SetFocus();

        // Never type blind: keystrokes must only ever reach the dialog.
        if (Native.GetForegroundWindow() != dialog) return false;
        if (!Keyboard.SelectAll() || !Keyboard.Type(text)) return false;

        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (Native.Text(controls.NameEdit) == text)
                return Native.GetForegroundWindow() == dialog && Keyboard.Enter();
            Thread.Sleep(25);
        }
        return false;
    }

    private static bool IsAutomationFailure(Exception e) =>
        e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException
            or System.Runtime.InteropServices.COMException;
}
