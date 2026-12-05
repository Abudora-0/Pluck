using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Pluck.Core.Dialogs;
using Pluck.Core.History;
using Pluck.Core.Indexing;
using Pluck.Core.Search;
using Pluck.Core.Settings;
using Pluck.Dialogs;
using Pluck.Interop;
using Pluck.Panel;
using Pluck.Settings;
using Pluck.Shell;

namespace Pluck;

/// <summary>Wires everything together and decides when the panel is on screen. Runs on the UI thread.</summary>
internal sealed class AppController : ApplicationContext
{
    private static readonly TimeSpan NavigationPause = TimeSpan.FromMilliseconds(350);

    private readonly SynchronizationContext _ui;
    private readonly SettingsStore _settingsStore = new(AppPaths.Settings);
    private readonly AppSettings _settings;
    private readonly IndexStore _store;
    private readonly FileIndex _index = new();
    private readonly UsageBook _usage;
    private readonly Indexer _indexer;
    private readonly DialogWatcher _watcher;
    private readonly HotkeyWindow _hotkey = new();
    private readonly Dictionary<nint, DialogSession> _sessions = [];
    private readonly SettingsController _settingsWindow;
    private readonly Tray _tray;
    private readonly bool _firstRun;

    private CoreWebView2Environment? _environment;
    private WebWindow? _panelWindow;
    private PanelController? _panel;
    private DialogSession? _active;
    private bool _askingForFolder;
    private bool _scanning = true;

    public AppController(SynchronizationContext ui)
    {
        _ui = ui;
        _firstRun = !_settingsStore.Exists;
        _settings = _settingsStore.Load(() => new AppSettings { Folders = [.. AppPaths.DefaultFolders()] });
        if (_firstRun) _settingsStore.Save(_settings);

        _store = new IndexStore(AppPaths.Database);
        _usage = new UsageBook(_store);
        _indexer = new Indexer(_index, _store, e => Log.Write($"Indexing: {e.Message}"));
        _watcher = new DialogWatcher();

        _settingsWindow = new SettingsController(_settings, () => _environment!);
        _settingsWindow.AddFolderRequested += () => AddFolder(_settingsWindow.Window);
        _settingsWindow.FoldersChanged += () => _indexer.SetRoots(_settings.Folders);
        _settingsWindow.HotkeyChanged += CheckHotkey;
        _settingsWindow.Changed += () => _settingsStore.Save(_settings);

        _tray = new Tray(OpenSettings, () => _indexer.SetRoots(_settings.Folders), OpenLog, ExitThread);
        Start();
    }

    // The windows only show local files, so the browser behind them gets no way out: its background
    // services are off, and any request that is still made fails to resolve.
    private const string OfflineBrowser =
        "--disable-features=msSmartScreenProtection --disable-background-networking --disable-component-update " +
        "--disable-domain-reliability --disable-sync --no-pings --no-proxy-server " +
        "--host-resolver-rules=\"MAP * ~NOTFOUND\"";

    private async void Start()
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions(OfflineBrowser)
            {
                // Keeps crash dumps on this PC instead of sending them to Microsoft.
                IsCustomCrashReportingEnabled = true,
            };
            _environment = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewData, options);

            // The panel is loaded up front so it appears the moment a dialog does.
            _panelWindow = new WebWindow(floating: true);
            await _panelWindow.LoadPage(_environment, "panel.html");
            var search = new SearchEngine(_index, _usage);
            _panel = new PanelController(_panelWindow, search, _usage, _indexer, _ui) { IsFirstRun = _firstRun };
            _panel.Attach();
            _panel.Picked += Pick;
            _panel.Dismissed += Dismiss;
            _panel.AddFolderRequested += () => AddFolder(owner: null);
            await _panelWindow.Ready.WaitAsync(TimeSpan.FromSeconds(20));

            await Task.Run(_indexer.Load);
            _indexer.StatusChanged += () => _ui.Post(_ => OnIndexStatus(), null);
            _indexer.SetRoots(_settings.Folders);

            _watcher.Opened += OnDialogOpened;
            _watcher.Closed += OnDialogClosed;
            _watcher.Moved += OnDialogMoved;
            _watcher.ForegroundChanged += OnForeground;
            _hotkey.Pressed += OnHotkey;
            _watcher.Start();

            if (_firstRun && _active is null) _panel.ShowFirstRun();
            Log.Write($"Pluck started, indexing {_settings.Folders.Count} folders");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Pluck needs the Microsoft Edge WebView2 Runtime. Install it and start Pluck again.", "Pluck");
            ExitThread();
        }
        catch (Exception e)
        {
            Log.Write($"Startup failed: {e}");
            MessageBox.Show($"Pluck could not start. Details are in {AppPaths.Log}", "Pluck");
            ExitThread();
        }
    }

    private void OnIndexStatus()
    {
        if (_panel is null) return;
        _panel.IndexChanged();
        var scanning = _indexer.IsScanning;
        if (!scanning && _scanning)
        {
            _panel.IsFirstRun = false;
            Log.Write($"Index ready: {_index.Count} files and folders");
        }
        _scanning = scanning;
    }

    private void OnDialogOpened(DialogInfo info)
    {
        if (_settings.IsExcluded(info.ProcessName))
        {
            Log.Write($"Staying out of {info.ProcessName}, it is excluded");
            return;
        }
        var session = _sessions[info.Handle] = new DialogSession(info);
        if (Native.GetForegroundWindow() == info.Handle) Activate(session, takeFocus: true);
    }

    private void OnForeground(nint announced)
    {
        // Events arrive late, so act on what is in front now rather than what was when this was raised.
        var hwnd = Native.GetForegroundWindow();
        if (_panel is null || hwnd == 0 || _panel.Owns(announced) || _panel.Owns(hwnd)) return;
        if (_sessions.TryGetValue(hwnd, out var session))
        {
            if (session == _active && (session.Dismissed || _panel.Visible)) return;
            // Coming back to a dialog shows the panel again without pulling the keyboard away from it.
            Activate(session, takeFocus: false);
            return;
        }
        // The first run window has no dialog and stays until it is dismissed.
        if (_active is null) return;
        _active = null;
        _hotkey.Unregister();
        _panel.Hide();
    }

    private void Activate(DialogSession session, bool takeFocus)
    {
        _active = session;
        RegisterHotkey();
        if (session.Dismissed) _panel!.Hide();
        else _panel!.Show(session, takeFocus);
    }

    private void OnDialogClosed(nint hwnd)
    {
        if (!_sessions.Remove(hwnd, out var session)) return;
        _panel!.Forget(session);
        if (_active != session) return;
        _active = null;
        _hotkey.Unregister();
    }

    private void OnDialogMoved(nint hwnd)
    {
        if (!_sessions.TryGetValue(hwnd, out var session)) return;
        if (Native.IsIconic(hwnd)) _panel!.Hide();
        else if (_panel!.Session == session) _panel.Reposition();
    }

    private void OnHotkey()
    {
        if (_active is not { } session) return;
        if (_panel!.Visible && _panel.Session == session)
        {
            // From the dialog the hotkey moves into the panel; from the panel it hides it.
            if (_panel.Owns(Native.GetForegroundWindow())) Dismiss();
            else _panel.TakeFocus();
            return;
        }
        session.Dismissed = false;
        _panel.Show(session, activate: true);
    }

    private void Dismiss()
    {
        var session = _panel!.Session;
        _panel.Hide();
        if (session is null) return;
        session.Dismissed = true;
        Native.Focus(session.Handle);
    }

    private async void Pick(DialogSession session, string path, bool isFolder)
    {
        try
        {
            var action = session.Mode == DialogMode.Save ? PickAction.Save : PickAction.Open;
            var text = action == PickAction.Save ? SaveTarget(session, path) : path;

            // Hidden and marked first, so an overwrite prompt does not end up under the panel.
            session.Dismissed = true;
            _panel!.Hide();
            var result = await Task.Run(() => DialogFiller.Fill(session.Handle, text));
            Log.Write($"Fill in {session.Info.ProcessName}: {result}");

            if (result == FillResult.Failed)
            {
                Clipboard.SetText(text);
                _tray.Toast("Couldn't fill the dialog. The path is on your clipboard.");
                return;
            }

            _usage.Record(path, session.Info.ProcessName, action, DateTime.UtcNow);
            if (action == PickAction.Open && isFolder) await FollowIntoFolder(session, path);
        }
        catch (Exception e)
        {
            Log.Write($"Pick failed: {e}");
            _tray.Toast("Something went wrong filling the dialog. Details are in the log.");
        }
    }

    private static string SaveTarget(DialogSession session, string folder)
    {
        // Read the name again: it may have been edited in the dialog since the panel opened.
        var name = session.RenamedTo;
        if (name is null && DialogInspector.FindControls(session.Handle) is { } controls)
            name = Path.GetFileName(Native.Text(controls.NameEdit));
        return string.IsNullOrEmpty(name) ? folder.TrimEnd('\\') + "\\" : Path.Combine(folder, name);
    }

    /// <summary>In Open mode a folder only moves the dialog there, so offer what is inside it next.</summary>
    private async Task FollowIntoFolder(DialogSession session, string folder)
    {
        await Task.Delay(NavigationPause);
        if (!_sessions.ContainsKey(session.Handle) || Native.GetForegroundWindow() != session.Handle) return;
        session.Dismissed = false;
        _active = session;
        RegisterHotkey();
        _panel!.BrowseAfterOpen(session, folder);
    }

    private void AddFolder(IWin32Window? owner)
    {
        if (_askingForFolder) return;
        _askingForFolder = true;
        var returnTo = _panel?.Session;
        try
        {
            _panel?.Hide();
            // Without an owner the picker can open behind everything.
            using var anchor = new Form { TopMost = true, ShowInTaskbar = false };
            if (owner is null) Native.Focus(anchor.Handle);
            using var picker = new FolderBrowserDialog
            {
                Description = "Add a folder to Pluck",
                UseDescriptionForTitle = true,
            };
            if (picker.ShowDialog(owner ?? anchor) == DialogResult.OK)
            {
                _settings.Folders = [.. Indexer.Normalize(_settings.Folders.Append(picker.SelectedPath))];
                _settingsStore.Save(_settings);
                _indexer.SetRoots(_settings.Folders);
                _settingsWindow.Send();
            }
        }
        finally
        {
            _askingForFolder = false;
        }

        if (owner is null && returnTo is not null && _sessions.ContainsKey(returnTo.Handle))
        {
            _active = returnTo;
            RegisterHotkey();
            _panel!.Show(returnTo, activate: true);
        }
    }

    private void RegisterHotkey()
    {
        var spec = HotkeySpec.TryParse(_settings.Hotkey) ?? HotkeySpec.Default;
        if (!_hotkey.Register(spec)) Log.Write($"Hotkey {spec.Text} is taken by another app");
    }

    /// <summary>Tries a newly chosen hotkey so settings can say if something else owns it.</summary>
    private void CheckHotkey()
    {
        var spec = HotkeySpec.TryParse(_settings.Hotkey) ?? HotkeySpec.Default;
        _settingsWindow.HotkeyProblem = _hotkey.Register(spec) ? null : $"Another app is already using {spec.Text}.";
        _hotkey.Unregister();
    }

    public void OpenSettings()
    {
        if (_environment is not null) _settingsWindow.Open();
    }

    private static void OpenLog()
    {
        if (File.Exists(AppPaths.Log)) Process.Start(new ProcessStartInfo(AppPaths.Log) { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        _watcher.Dispose();
        _hotkey.Dispose();
        _tray.Dispose();
        _panelWindow?.Dispose();
        _indexer.Dispose();
        _store.Dispose();
        base.ExitThreadCore();
    }
}
