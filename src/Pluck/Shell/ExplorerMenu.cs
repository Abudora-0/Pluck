using Microsoft.Win32;

namespace Pluck.Shell;

/// <summary>The "Move or copy with Pluck" entry in File Explorer's right-click menu. Per user, so no admin rights.</summary>
internal static class ExplorerMenu
{
    private const string Key = @"Software\Classes\AllFilesystemObjects\shell\Pluck";

    public static void Set(bool on)
    {
        if (!on)
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
            return;
        }

        var exe = Environment.ProcessPath!;
        using var verb = Registry.CurrentUser.CreateSubKey(Key);
        verb.SetValue("", "Move or copy with Pluck");
        verb.SetValue("Icon", $"\"{exe}\"");
        using var command = verb.CreateSubKey("command");
        command.SetValue("", $"\"{exe}\" --transfer");
    }
}
