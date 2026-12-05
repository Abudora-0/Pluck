using Pluck.Core.Dialogs;
using Pluck.Dialogs;

namespace Pluck.Panel;

/// <summary>One file dialog Pluck is following.</summary>
internal sealed class DialogSession(DialogInfo info)
{
    public DialogInfo Info { get; set; } = info;

    /// <summary>Esc keeps the panel away from this dialog until the hotkey brings it back.</summary>
    public bool Dismissed { get; set; }

    /// <summary>A name typed into the panel's Saving header, overriding the dialog's.</summary>
    public string? RenamedTo { get; set; }

    public nint Handle => Info.Handle;
    public DialogMode Mode => Info.Mode;
}
