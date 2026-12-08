using System.Text.RegularExpressions;
using Pluck.Core.Search;

namespace Pluck.Core.Dialogs;

public enum DialogMode
{
    Open,
    Save,
    /// <summary>A Select Folder picker: the answer is a folder, never a file.</summary>
    Folder,
}

public static partial class DialogRules
{
    public const string WindowClass = "#32770";

    // Control ids of the filename box. These do not change with the Windows display language.
    public const string SaveNameHost = "FileNameControlHost";
    public const string SaveNameEdit = "1001";
    public const string OpenNameCombo = "1148";
    public const string LegacyNameEdit = "1152";

    // IDOK: the Open or Save button.
    public const string ConfirmButton = "1";

    /// <summary>Decides whether the controls found make this a file dialog, and which kind.</summary>
    public static DialogMode? Classify(string? nameBoxId, string? buttonText)
    {
        if (nameBoxId is null || buttonText is null) return null;
        var text = buttonText.Replace("&", "").Trim();

        // Folder pickers share the 1152 edit but their button chooses a folder.
        if (text.Contains("folder", StringComparison.OrdinalIgnoreCase)) return DialogMode.Folder;
        if (nameBoxId == SaveNameHost) return DialogMode.Save;
        return text.StartsWith("Save", StringComparison.OrdinalIgnoreCase) ? DialogMode.Save : DialogMode.Open;
    }

    /// <summary>Maps the dialog's file type entry, such as "Image files (*.png;*.jpg)", to a filter chip.</summary>
    public static FileFilter FilterFor(string? fileType)
    {
        if (string.IsNullOrWhiteSpace(fileType)) return FileFilter.All;

        var extensions = ExtensionPattern().Matches(fileType).Select(m => m.Groups[1].Value).ToList();
        if (extensions.Count > 0)
        {
            if (extensions.All(FileCategory.IsImage)) return FileFilter.Images;
            if (extensions.All(FileCategory.IsDocument)) return FileFilter.Documents;
            return FileFilter.All;
        }
        if (fileType.Contains('*')) return FileFilter.All;

        // Explorer hides the pattern for some entries, leaving only the description.
        if (fileType.Contains("image", StringComparison.OrdinalIgnoreCase)
            || fileType.Contains("picture", StringComparison.OrdinalIgnoreCase))
            return FileFilter.Images;
        return fileType.Contains("document", StringComparison.OrdinalIgnoreCase) ? FileFilter.Documents : FileFilter.All;
    }

    /// <summary>The extension the file type adds, for names shown without one. Empty when it is not clear.</summary>
    public static string TypeExtension(string? fileType)
    {
        var match = ExtensionPattern().Match(fileType ?? "");
        return match.Success && !match.Groups[1].Value.Contains('*') ? match.Groups[1].Value : "";
    }

    [GeneratedRegex(@"\*\.([A-Za-z0-9_*]+)")]
    private static partial Regex ExtensionPattern();
}
