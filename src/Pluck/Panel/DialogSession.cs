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

    /// <summary>Set when this session moves or copies files from File Explorer instead of filling a dialog.</summary>
    public TransferSource? Transfer { get; init; }

    /// <summary>Set when Pluck was opened on its own hotkey to open a file or folder, with no dialog behind it.</summary>
    public bool Launch { get; init; }

    public nint Handle => Info.Handle;
    public DialogMode Mode => Info.Mode;
}
