using System.Diagnostics;

namespace Pluck.Setup;

/// <summary>Setup with no window, for scripts and package managers. It takes the default options and answers with an exit code.</summary>
internal static class SilentSetup
{
    public static int Run(SetupMode mode, string? directory)
    {
        var work = Path.Combine(Path.GetTempPath(), $"PluckSetup-{Environment.ProcessId}");
        var afterExit = "";
        try
        {
            if (mode == SetupMode.Uninstall)
            {
                afterExit = Installer.Uninstall(removeData: false, Report);
                return 0;
            }

            if (!Installer.HasPayload) throw new InvalidOperationException("This is not a Setup build of Pluck.");
            var existing = Installer.Find();
            var target = directory is { Length: > 0 } ? Path.GetFullPath(directory) : existing?.Directory ?? Installer.DefaultDirectory;
            // An update closes Pluck, so it is started again. A first install waits for the next sign-in.
            var wasRunning = Installer.IsRunning();
            Installer.Install(Installer.DefaultOptions(target, existing), Installer.UnpackPages(work), Report);
            if (wasRunning)
                Process.Start(new ProcessStartInfo(Path.Combine(target, Installer.ExeName)) { UseShellExecute = false })?.Dispose();
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Setup failed: {e}");
            return 1;
        }
        finally
        {
            var cleanup = $"rmdir /s /q \"{work}\"";
            Installer.RunAfterExit(afterExit.Length > 0 ? $"{afterExit} & {cleanup}" : cleanup);
        }
    }

    private static void Report(int percent, string text) => Log.Write($"Setup: {text}");
}
