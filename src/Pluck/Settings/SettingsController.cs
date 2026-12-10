using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pluck.Core.Dialogs;
using Pluck.Core.Settings;
using Pluck.Shell;
using Pluck.Updates;

namespace Pluck.Settings;

/// <summary>The settings window. Every change is applied and saved at once.</summary>
internal sealed class SettingsController(AppSettings settings, Func<CoreWebView2Environment> environment)
{
    private const int Width = 480;
    private const int Height = 960;

    private WebWindow? _window;

    public string? HotkeyProblem { get; set; }
    public string? TransferHotkeyProblem { get; set; }
    public string? LaunchHotkeyProblem { get; set; }

    public event Action? AddFolderRequested;
    public event Action? FoldersChanged;
    public event Action? HotkeyChanged;
    public event Action? TransferHotkeyChanged;
    public event Action? LaunchHotkeyChanged;
    public event Action? Changed;

    public IWin32Window? Window => _window;
    public bool IsOpen => _window is not null;

    public async void Open()
    {
        try
        {
            if (_window is not null)
            {
                _window.TakeFocus();
                return;
            }

            var window = _window = new WebWindow(floating: false) { Icon = Logo.Icon(32, lightBackground: false) };
            window.Message += OnMessage;
            window.FormClosed += (_, _) =>
            {
                _window = null;
                window.Dispose();
            };

            var scale = window.DeviceDpi / 96f;
            var area = Screen.PrimaryScreen!.WorkingArea;
            var width = (int)(Width * scale);
            var height = Math.Min((int)(Height * scale), area.Height);
            await window.LoadPage(environment(), "settings.html");
            window.Reveal(new ScreenRect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height),
                scale, activate: true);
        }
        catch (Exception e)
        {
            Log.Write($"Opening settings failed: {e}");
        }
    }

    public void Send()
    {
        _window?.Post(new
        {
            type = "settings",
            folders = settings.Folders,
            hotkey = settings.Hotkey,
            hotkeyProblem = HotkeyProblem,
            transferHotkey = settings.TransferHotkey,
            transferHotkeyProblem = TransferHotkeyProblem,
            launchHotkey = settings.LaunchHotkey,
            launchHotkeyProblem = LaunchHotkeyProblem,
            explorerMenu = settings.ExplorerMenu,
            theme = Theme.Current.Id,
            excluded = settings.ExcludedApps,
            startWithWindows = settings.StartWithWindows,
            autoUpdate = settings.AutoUpdate,
            installed = AutoUpdater.IsInstalledCopy,
        });
    }

    private void OnMessage(JsonElement message)
    {
        string Text(string name) => message.GetProperty(name).GetString() ?? "";

        switch (message.GetProperty("type").GetString())
        {
            case "ready":
                Send();
                break;
            case "close":
                // Closing from inside the page's own message handler would dispose the browser under it.
                _window?.BeginInvoke(() => _window?.Close());
                break;
            case "addFolder":
                _window?.BeginInvoke(() => AddFolderRequested?.Invoke());
                break;
            case "removeFolder":
                settings.Folders.RemoveAll(f => f.Equals(Text("path"), StringComparison.OrdinalIgnoreCase));
                Apply(FoldersChanged);
                break;
            case "hotkey":
                if (HotkeySpec.TryParse(Text("text")) is { } spec)
                {
                    settings.Hotkey = spec.Text;
                    Apply(HotkeyChanged);
                }
                else
                {
                    HotkeyProblem = "Use Ctrl, Alt or Win together with another key, or a function key.";
                    Send();
                }
                break;
            case "transferHotkey":
                if (Choose(Text("text"), settings.LaunchHotkey, "open anything", p => TransferHotkeyProblem = p) is { } transfer)
                {
                    settings.TransferHotkey = transfer;
                    Apply(TransferHotkeyChanged);
                }
                break;
            case "launchHotkey":
                if (Choose(Text("text"), settings.TransferHotkey, "move and copy", p => LaunchHotkeyProblem = p) is { } launch)
                {
                    settings.LaunchHotkey = launch;
                    Apply(LaunchHotkeyChanged);
                }
                break;
            case "explorerMenu":
                settings.ExplorerMenu = message.GetProperty("on").GetBoolean();
                ExplorerMenu.Set(settings.ExplorerMenu);
                Apply(null);
                break;
            case "theme" when Theme.IsKnown(Text("id")):
                settings.Theme = Text("id");
                Theme.Set(settings.Theme);
                Apply(null);
                break;
            case "listApps":
                _window?.Post(new { type = "apps", apps = RunningApps() });
                break;
            case "excludeApp":
                Exclude(Text("name"));
                break;
            case "includeApp":
                settings.ExcludedApps.RemoveAll(a => a.Equals(Text("name"), StringComparison.OrdinalIgnoreCase));
                Apply(null);
                break;
            case "browseApp":
                _window?.BeginInvoke(Browse);
                break;
            case "autoUpdate":
                settings.AutoUpdate = message.GetProperty("on").GetBoolean();
                Apply(null);
                break;
            case "startWithWindows":
                settings.StartWithWindows = message.GetProperty("on").GetBoolean();
                StartWithWindows.Set(settings.StartWithWindows);
                Apply(null);
                break;
        }
    }

    /// <summary>A global hotkey may not be the summon hotkey or the other global one. Null when it cannot be used.</summary>
    private string? Choose(string text, string other, string otherName, Action<string?> problem)
    {
        var chosen = HotkeySpec.TryParse(text);
        problem(chosen is null ? "Use Ctrl, Alt or Win together with another key, or a function key."
            : chosen.Text == settings.Hotkey ? "That is already the summon hotkey."
            : chosen.Text == other ? $"That is already the {otherName} hotkey."
            : null);
        if (chosen is null || chosen.Text == settings.Hotkey || chosen.Text == other)
        {
            Send();
            return null;
        }
        return chosen.Text;
    }

    private void Apply(Action? change)
    {
        change?.Invoke();
        Changed?.Invoke();
        Send();
    }

    private void Exclude(string name)
    {
        if (!settings.IsExcluded(name)) settings.ExcludedApps.Add(name);
        Apply(null);
    }

    private void Browse()
    {
        using var picker = new OpenFileDialog { Title = "Choose a program to exclude", Filter = "Programs (*.exe)|*.exe" };
        if (picker.ShowDialog(_window) == DialogResult.OK) Exclude(System.IO.Path.GetFileName(picker.FileName));
    }

    private List<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId || process.MainWindowHandle == 0) continue;
                var name = process.ProcessName + ".exe";
                if (!settings.IsExcluded(name)) names.Add(name);
            }
        }
        return [.. names];
    }
}
