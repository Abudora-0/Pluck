using System.Diagnostics;

namespace Pluck.Setup;

/// <summary>Setup with no window, for scripts and package managers. It takes the default options and answers with an exit code.</summary>
internal static class SilentSetup
{
    public static int Run(SetupMode mode, string? directory, bool restart)
    {
        var work = Path.Combine(Path.GetTempPath(), $"PluckSetup-{Environment.ProcessId}");
        var afterExit = "";
        string? startAgain = null;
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
            if (restart || Installer.IsRunning()) startAgain = Path.Combine(target, Installer.ExeName);
            Installer.Install(Installer.DefaultOptions(target, existing), Installer.UnpackPages(work), Report);
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Setup failed: {e}");
            return 1;
        }
        finally
        {
            // Whether or not it worked, so a failed update never leaves Pluck closed.
            if (startAgain is not null && File.Exists(startAgain))
                Process.Start(new ProcessStartInfo(startAgain) { UseShellExecute = false })?.Dispose();

            var cleanup = $"rmdir /s /q \"{work}\"";
            Installer.RunAfterExit(afterExit.Length > 0 ? $"{afterExit} & {cleanup}" : cleanup);
        }
    }

    private static void Report(int percent, string text) => Log.Write($"Setup: {text}");
}
