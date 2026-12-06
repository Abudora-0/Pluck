using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pluck.Core.Dialogs;
using Pluck.Interop;
using Pluck.Shell;

namespace Pluck.Setup;

internal enum SetupMode
{
    Install,
    Uninstall,
}

/// <summary>The window that installs and removes Pluck. It is the app's own window and pages, so it looks like the app.</summary>
internal sealed class SetupController : ApplicationContext
{
    private const int Width = 520;
    private const int Height = 640;

    private readonly SetupMode _mode;
    private readonly string _work = Path.Combine(Path.GetTempPath(), $"PluckSetup-{Environment.ProcessId}");
    private readonly InstalledCopy? _existing = Installer.Find();
    private readonly WebWindow _window = new(floating: false) { Icon = Logo.Icon(32, lightBackground: false) };

    private string _directory;
    private string _pages = "";
    private string? _afterExit;
    private string? _launch;

    public SetupController(SetupMode mode, string? directory)
    {
        _mode = mode;
        _directory = directory is { Length: > 0 } ? Path.GetFullPath(directory) : _existing?.Directory ?? Installer.DefaultDirectory;
        _window.Message += OnMessage;
        _window.FormClosed += (_, _) => Finish();
        Start();
    }

    /// <summary>Installing over a copy that Setup put there earlier is an update, which keeps its folder and options.</summary>
    private bool IsUpdate => _mode == SetupMode.Install && _existing is not null;

    private async void Start()
    {
        try
        {
            if (_mode == SetupMode.Install)
            {
                if (!Installer.HasPayload) throw new InvalidOperationException("This is not a Setup build of Pluck.");
                _pages = Installer.UnpackPages(_work);
            }

            var options = new CoreWebView2EnvironmentOptions(AppController.OfflineBrowser) { IsCustomCrashReportingEnabled = true };
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_work, "WebView2"), options);
            await _window.LoadPage(environment, "setup.html", _mode == SetupMode.Install ? _pages : null);

            var scale = _window.DeviceDpi / 96f;
            var area = Screen.PrimaryScreen!.WorkingArea;
            var width = (int)(Width * scale);
            var height = Math.Min((int)(Height * scale), area.Height);
            _window.Reveal(new ScreenRect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height),
                scale, activate: true);
        }
        catch (Exception e)
        {
            Log.Write($"Setup could not start: {e}");
            MessageBox.Show($"Pluck Setup could not start.\n\n{e.Message}", "Pluck Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitThread();
        }
    }

    private void OnMessage(JsonElement message)
    {
        switch (message.GetProperty("type").GetString())
        {
            case "ready":
                SendState();
                break;
            case "chooseDirectory":
                _window.BeginInvoke(ChooseDirectory);
                break;
            case "install":
                RunInstall(new InstallOptions(_directory, Flag(message, "startup"), Flag(message, "desktop"), Flag(message, "menu")));
                break;
            case "uninstall":
                RunUninstall(Flag(message, "removeData"));
                break;
            case "finish":
                if (Flag(message, "launch")) _launch = Path.Combine(_directory, Installer.ExeName);
                _window.BeginInvoke(_window.Close);
                break;
            case "close":
                // Closing from inside the page's own message handler would dispose the browser under it.
                _window.BeginInvoke(_window.Close);
                break;
        }
    }

    private static bool Flag(JsonElement message, string name) => message.TryGetProperty(name, out var value) && value.GetBoolean();

    private void SendState()
    {
        var uninstalling = _mode == SetupMode.Uninstall;
        _window.Post(new
        {
            type = "setup",
            mode = uninstalling ? "uninstall" : IsUpdate ? "update" : "install",
            version = Installer.Version,
            installed = _existing?.Version,
            directory = _directory,
            running = Installer.IsRunning(),
            dataDirectory = AppPaths.Data,
            options = new
            {
                startup = _existing is null || StartWithWindows.IsOn,
                desktop = _existing is not null && File.Exists(DesktopLink),
                menu = ExplorerMenu.IsOn,
            },
        });
    }

    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Pluck.lnk");

    private void ChooseDirectory()
    {
        using var picker = new FolderBrowserDialog { Description = "Choose where to put Pluck", InitialDirectory = Path.GetDirectoryName(_directory) ?? "" };
        if (picker.ShowDialog(_window) != DialogResult.OK) return;
        // Pluck gets a folder of its own, so uninstalling never touches anything else in the one chosen.
        var chosen = picker.SelectedPath;
        _directory = Path.GetFileName(chosen).Equals("Pluck", StringComparison.OrdinalIgnoreCase) ? chosen : Path.Combine(chosen, "Pluck");
        _window.Post(new { type = "directory", directory = _directory });
    }

    private void RunInstall(InstallOptions options) => Work(report => Installer.Install(options, _pages, report));

    private void RunUninstall(bool removeData) => Work(report => _afterExit = Installer.Uninstall(removeData, report));

    /// <summary>Runs the work off the window's thread, keeping the page told how far it has got.</summary>
    private void Work(Action<Action<int, string>> job)
    {
        void Report(int percent, string text) => _window.BeginInvoke(() => _window.Post(new { type = "progress", percent, text }));

        Task.Run(() =>
        {
            try
            {
                job(Report);
                _window.BeginInvoke(() => _window.Post(new { type = "done" }));
            }
            catch (Exception e)
            {
                Log.Write($"Setup failed: {e}");
                _window.BeginInvoke(() => _window.Post(new { type = "failed", text = e.Message }));
            }
        });
    }

    private void Finish()
    {
        _window.Dispose();
        // Setup's own files are in use until this process ends, so they go afterwards.
        var cleanup = $"rmdir /s /q \"{_work}\"";
        Installer.RunAfterExit(_afterExit is { Length: > 0 } files ? $"{files} & {cleanup}" : cleanup);
        if (_launch is not null) Process.Start(new ProcessStartInfo(_launch) { UseShellExecute = false })?.Dispose();
        ExitThread();
    }
}
