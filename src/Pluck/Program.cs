using Pluck.Setup;

namespace Pluck;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (DetectSetup(args) is { } setup)
        {
            // Setup runs next to a Pluck that is already running, so it takes no part in the single-instance rules below.
            ApplicationConfiguration.Initialize();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            var directory = args.SkipWhile(a => a != "--dir").Skip(1).FirstOrDefault();
            Application.Run(new SetupController(setup, directory));
            return;
        }

        using var single = new Mutex(initiallyOwned: true, @"Local\Pluck", out var isFirst);
        using var secondLaunch = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pluck.Settings");
        using var transferLaunch = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pluck.Transfer");
        if (!isFirst)
        {
            // The right-click menu passes --transfer. Starting Pluck any other way is how people look
            // for its window, so show settings.
            (args.Contains("--transfer") ? transferLaunch : secondLaunch).Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"Unhandled: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Fatal: {e.ExceptionObject}");

        var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        var app = new AppController(ui);
        var wait = ThreadPool.RegisterWaitForSingleObject(
            secondLaunch, (_, _) => ui.Post(_ => app.OpenSettings(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        var transferWait = ThreadPool.RegisterWaitForSingleObject(
            transferLaunch, (_, _) => ui.Post(_ => app.StartTransfer(fromMenu: true), null), null, Timeout.Infinite, executeOnlyOnce: false);
        Application.Run(app);
        wait.Unregister(null);
        transferWait.Unregister(null);
    }

    /// <summary>The download is named Pluck-Setup-... and installs itself. The installed copy removes itself with --uninstall.</summary>
    private static SetupMode? DetectSetup(string[] args)
    {
        if (args.Contains("--uninstall")) return SetupMode.Uninstall;
        return Path.GetFileName(Environment.ProcessPath)?.StartsWith("Pluck-Setup", StringComparison.OrdinalIgnoreCase) == true
            ? SetupMode.Install
            : null;
    }
}
