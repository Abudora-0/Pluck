using Microsoft.Win32;

namespace Pluck.Shell;

/// <summary>The "Move or copy with Pluck" entry in File Explorer's right-click menu. Per user, so no admin rights.</summary>
internal static class ExplorerMenu
{
    private const string Key = @"Software\Classes\AllFilesystemObjects\shell\Pluck";

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key is not null;
        }
    }

    public static void Set(bool on, string? exe = null)
    {
        if (!on)
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
            return;
        }

        exe ??= Environment.ProcessPath!;
        using var verb = Registry.CurrentUser.CreateSubKey(Key);
        verb.SetValue("", "Move or copy with Pluck");
        verb.SetValue("Icon", $"\"{exe}\"");
        using var command = verb.CreateSubKey("command");
        command.SetValue("", $"\"{exe}\" --transfer");
    }
}
