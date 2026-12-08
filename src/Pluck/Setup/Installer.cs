using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;
using Pluck.Core.Settings;
using Pluck.Shell;

namespace Pluck.Setup;

internal sealed record InstallOptions(string Directory, bool StartWithWindows, bool DesktopShortcut, bool ExplorerMenu);

internal sealed record InstalledCopy(string Directory, string Version);

/// <summary>Puts Pluck on this PC for the current user and takes it off again. Nothing here needs administrator rights.</summary>
internal static class Installer
{
    public const string ExeName = "Pluck.exe";
    public const string Site = "https://pluck-ochre.vercel.app";

    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pluck";
    private const string Payload = "payload.zip";
    private const string Pages = "wwwroot";

    public static string Version { get; } =
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "")
        .Split('+')[0];

    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Pluck");

    /// <summary>Setup carries the app's pages inside itself. A normal build has none.</summary>
    public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceInfo(Payload) is not null;

    public static InstalledCopy? Find()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (key?.GetValue("InstallLocation") is string directory && File.Exists(Path.Combine(directory, ExeName)))
            return new InstalledCopy(directory, key.GetValue("DisplayVersion") as string ?? "");
        return null;
    }

    public static bool IsRunning()
    {
        var running = false;
        foreach (var process in Process.GetProcessesByName("Pluck"))
        {
            running |= process.Id != Environment.ProcessId;
            process.Dispose();
        }
        return running;
    }

    /// <summary>Unpacks the app's pages so setup can show its own window before anything is installed.</summary>
    public static string UnpackPages(string folder)
    {
        var target = Path.Combine(folder, Pages);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Payload)
            ?? throw new InvalidOperationException("This copy of Pluck has no setup files inside it.");
        using var zip = new ZipArchive(stream);
        zip.ExtractToDirectory(target, overwriteFiles: true);
        return target;
    }

    /// <summary>A first install starts with Windows. An update keeps what was chosen before.</summary>
    public static InstallOptions DefaultOptions(string directory, InstalledCopy? existing) =>
        new(directory, existing is null || StartWithWindows.IsOn, existing is not null && File.Exists(DesktopLink), ExplorerMenu.IsOn);

    public static void Install(InstallOptions options, string pages, Action<int, string> report)
    {
        var exe = Path.Combine(options.Directory, ExeName);

        report(5, "Closing Pluck");
        StopRunning();

        report(20, "Copying Pluck");
        Directory.CreateDirectory(options.Directory);
        Retry(() => File.Copy(Environment.ProcessPath!, exe, overwrite: true));

        report(55, "Copying its pages");
        var installedPages = Path.Combine(options.Directory, Pages);
        if (Directory.Exists(installedPages)) Retry(() => Directory.Delete(installedPages, recursive: true));
        CopyFolder(pages, installedPages);

        report(75, "Adding shortcuts");
        Shortcut(StartMenuLink, exe);
        if (options.DesktopShortcut) Shortcut(DesktopLink, exe);
        else File.Delete(DesktopLink);

        report(90, "Registering with Windows");
        StartWithWindows.Set(options.StartWithWindows, exe);
        ExplorerMenu.Set(options.ExplorerMenu, exe);
        WriteUninstallEntry(options.Directory, exe);
        KeepSettingsInStep(options);

        report(100, "Done");
    }

    /// <summary>Removes everything Setup put on this PC. Returns a command that finishes once this process has exited.</summary>
    public static string Uninstall(bool removeData, Action<int, string> report)
    {
        var installed = Find()
            ?? throw new InvalidOperationException("This copy of Pluck was not installed by Setup, so there is nothing to remove.");
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installed.Directory));
        if (!directory.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run the uninstaller from the folder Pluck was installed in.");

        report(10, "Closing Pluck");
        StopRunning();

        report(35, "Removing shortcuts and settings entries");
        File.Delete(StartMenuLink);
        File.Delete(DesktopLink);
        StartWithWindows.Set(false);
        ExplorerMenu.Set(false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);

        if (removeData)
        {
            report(60, "Removing your index and history");
            TryDelete(AppPaths.Data);
        }

        report(85, "Removing Pluck");
        // The running exe cannot delete itself, so a short command does it once this process has exited.
        var exe = Path.Combine(directory, ExeName);
        report(100, "Done");
        return $"del /f /q \"{exe}\" & rmdir /s /q \"{Path.Combine(directory, Pages)}\" & rmdir \"{directory}\"";
    }

    /// <summary>Runs commands after this process has exited, for files that are still in use until then.</summary>
    public static void RunAfterExit(string commands)
    {
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"ping -n 4 127.0.0.1 > nul & {commands}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })?.Dispose();
    }

    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Pluck.lnk");
    public static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Pluck.lnk");

    private static void StopRunning()
    {
        foreach (var process in Process.GetProcessesByName("Pluck"))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // Already gone, or running as administrator. The copy below says so if it matters.
                }
            }
        }
    }

    /// <summary>A just-stopped program can hold its file for a moment.</summary>
    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void Shortcut(string link, string exe)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut = shell.CreateShortcut(link);
        shortcut.TargetPath = exe;
        shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
        shortcut.Description = "Search beside every Open and Save dialog";
        shortcut.IconLocation = exe + ",0";
        shortcut.Save();
    }

    private static void WriteUninstallEntry(string directory, string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Pluck");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Abudora");
        key.SetValue("InstallLocation", directory);
        key.SetValue("DisplayIcon", exe);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --silent");
        key.SetValue("URLInfoAbout", Site);
        key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>A first run reads the registry itself. Existing settings are updated so the two agree.</summary>
    private static void KeepSettingsInStep(InstallOptions options)
    {
        var store = new SettingsStore(AppPaths.Settings);
        if (!store.Exists) return;
        var settings = store.Load(() => new AppSettings());
        settings.StartWithWindows = options.StartWithWindows;
        settings.ExplorerMenu = options.ExplorerMenu;
        store.Save(settings);
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not remove {folder}: {e.Message}");
        }
    }
}
