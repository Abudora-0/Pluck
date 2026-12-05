namespace Pluck;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(initiallyOwned: true, @"Local\Pluck", out var isFirst);
        using var secondLaunch = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pluck.Settings");
        if (!isFirst)
        {
            // Starting Pluck again is how people look for its window, so show settings.
            secondLaunch.Set();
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
        Application.Run(app);
        wait.Unregister(null);
    }
}
