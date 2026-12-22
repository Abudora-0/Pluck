using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Pluck.Core.Dialogs;
using Pluck.Core.History;
using Pluck.Core.Indexing;
using Pluck.Core.Search;
using Pluck.Core.Settings;
using Pluck.Core.Transfers;
using Pluck.Dialogs;
using Pluck.Interop;
using Pluck.Panel;
using Pluck.Settings;
using Pluck.Shell;
using Pluck.Updates;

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
    private readonly HotkeyWindow _transferKey = new();
    private readonly HotkeyWindow _launchKey = new();
    private readonly Dictionary<nint, DialogSession> _sessions = [];
    private readonly HashSet<string> _toldAboutAdmin = new(StringComparer.OrdinalIgnoreCase);
    private readonly SettingsController _settingsWindow;
    private readonly Tray _tray;
    private readonly bool _firstRun;

    private CoreWebView2Environment? _environment;
    private WebWindow? _panelWindow;
    private PanelController? _panel;
    private DialogSession? _active;
    private DialogSession? _detached;
    private AutoUpdater? _updates;
    private nint _lastExplorer;
    private long _lastExplorerAt;
    private bool _askingForFolder;
    private bool _scanning = true;

    public AppController(SynchronizationContext ui)
    {
        _ui = ui;
        _firstRun = !_settingsStore.Exists;
        _settings = _settingsStore.Load(() => new AppSettings { Folders = [.. AppPaths.DefaultFolders()] });
        Theme.Set(_settings.Theme);
        if (_firstRun)
        {
            // The installer may already have set these up.
            _settings.StartWithWindows = StartWithWindows.IsOn;
            _settings.ExplorerMenu = ExplorerMenu.IsOn;
            _settingsStore.Save(_settings);
        }

        _store = new IndexStore(AppPaths.Database);
        _usage = new UsageBook(_store);
        _indexer = new Indexer(_index, _store, e => Log.Write($"Indexing: {e.Message}"));
        _watcher = new DialogWatcher();

        _settingsWindow = new SettingsController(_settings, () => _environment!);
        _settingsWindow.AddFolderRequested += () => AddFolder(_settingsWindow.Window);
        _settingsWindow.FoldersChanged += () => _indexer.SetRoots(_settings.Folders);
        _settingsWindow.HotkeyChanged += CheckHotkey;
        _settingsWindow.TransferHotkeyChanged += () => RegisterTransferHotkey();
        _settingsWindow.LaunchHotkeyChanged += () => RegisterLaunchHotkey();
        _settingsWindow.Changed += () => _settingsStore.Save(_settings);

        _tray = new Tray(OpenSettings, () => _indexer.SetRoots(_settings.Folders), OpenLog,
            () => _ = _updates?.CheckNow(), ExitThread);
        Start();
    }

    // The windows only show local files, so the browser behind them gets no way out: its background
    // services are off, and any request that is still made fails to resolve.
    internal const string OfflineBrowser =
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
            _panel.PickedMany += PickMany;
            _panel.Launched += OpenFound;
            _panel.DragEnded += OnDragEnded;
            _panel.Dismissed += Dismiss;
            _panel.Transferred += Transfer;
            _panel.AddFolderRequested += () => AddFolder(owner: null);
            await _panelWindow.Ready.WaitAsync(TimeSpan.FromSeconds(20));

            await Task.Run(_indexer.Load);
            _indexer.StatusChanged += () => _ui.Post(_ => OnIndexStatus(), null);
            _indexer.Changed += () => _ui.Post(_ => _panel.IndexChanged(), null);
            _indexer.SetRoots(_settings.Folders);

            _watcher.Opened += OnDialogOpened;
            _watcher.Closed += OnDialogClosed;
            _watcher.Moved += OnDialogMoved;
            _watcher.ForegroundChanged += OnForeground;
            _watcher.Blocked += OnBlockedDialog;
            _hotkey.Pressed += OnHotkey;
            _transferKey.Pressed += () => StartTransfer(fromMenu: false);
            if (!RegisterTransferHotkey()) _tray.Toast($"{TransferSpec().Text} is taken by another app. Pick another in Settings to move files with Pluck.");
            _launchKey.Pressed += StartLaunch;
            if (!RegisterLaunchHotkey()) Log.Write("The open anything hotkey is taken, settings will say so");
            if (_settings.ExplorerMenu) ExplorerMenu.Set(true);
            _watcher.Start();
            _updates = new AutoUpdater(_settings, () => _settingsStore.Save(_settings), NothingOnScreen, _tray.Toast, ExitThread);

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

    /// <summary>An update restarts Pluck, so it waits until nobody is using it.</summary>
    private bool NothingOnScreen() =>
        _sessions.Count == 0 && _detached is null && _panel is { Visible: false } && !_askingForFolder && !_settingsWindow.IsOpen;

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

    /// <summary>Once per app, so its dialogs are not met with silence.</summary>
    private void OnBlockedDialog(string app)
    {
        if (_settings.IsExcluded(app) || !_toldAboutAdmin.Add(app)) return;
        _tray.Toast($"{app} runs as administrator, so Windows keeps Pluck out of its dialogs. Start Pluck as administrator to use it there.");
    }

    private void OnForeground(nint announced)
    {
        // Events arrive late, so act on what is in front now rather than what was when this was raised.
        var hwnd = Native.GetForegroundWindow();
        if (hwnd != 0 && Native.ClassName(hwnd) == TransferSources.ExplorerClass)
        {
            _lastExplorer = hwnd;
            _lastExplorerAt = Environment.TickCount64;
        }
        if (_panel is null || _panel.Dragging || hwnd == 0 || _panel.Owns(announced) || _panel.Owns(hwnd)) return;
        if (_detached is not null)
        {
            // Clicking anywhere else walks away from a move or copy.
            EndDetached();
            return;
        }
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
        EndDetached();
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
        if (session is { Transfer: not null } or { Launch: true })
        {
            EndDetached();
            if (Native.IsWindow(session.Handle)) Native.Focus(session.Handle);
            return;
        }
        _panel.Hide();
        if (session is null) return;
        session.Dismissed = true;
        Native.Focus(session.Handle);
    }

    /// <summary>Files are picked up in File Explorer, so the panel asks where they go instead of filling a dialog.</summary>
    public async void StartTransfer(bool fromMenu)
    {
        try
        {
            if (_panel is null || _askingForFolder) return;
            if (_detached is not null)
            {
                Dismiss();
                return;
            }

            var window = Native.GetForegroundWindow();
            if (_panel.Owns(window) || _sessions.ContainsKey(window)) return;
            // The right-click menu starts another copy of Pluck, so Explorer may not be in front by now.
            var explorer = Native.ClassName(window) == TransferSources.ExplorerClass ? window
                : fromMenu && Environment.TickCount64 - _lastExplorerAt < 10_000 ? _lastExplorer : 0;

            var source = await TransferSources.Find(explorer);
            Log.Write($"Transfer asked in window {window:X} (Explorer {explorer:X}): {source?.Items.Count ?? 0} items");
            if (source is null)
            {
                _tray.Toast("Select files in File Explorer, or cut or copy some, then try again.");
                return;
            }

            var anchor = explorer != 0 ? explorer : window;
            Native.GetWindowThreadProcessId(anchor, out var process);
            var info = new DialogInfo(anchor, "explorer.exe", process, DialogMode.Save, "", "", Native.Bounds(anchor));
            _detached = new DialogSession(info) { Transfer = source };
            _active = null;
            _hotkey.Unregister();
            _panel.Show(_detached, activate: true);
        }
        catch (Exception e)
        {
            Log.Write($"Starting a transfer failed: {e}");
        }
    }

    /// <summary>Pluck on its own hotkey: find any file or folder and open it, with no dialog involved.</summary>
    private void StartLaunch()
    {
        if (_panel is null || _askingForFolder) return;
        if (_detached is not null)
        {
            Dismiss();
            return;
        }

        var window = Native.GetForegroundWindow();
        if (_panel.Owns(window)) return;
        // Over a dialog, the dialog's own panel is what helps.
        if (_sessions.TryGetValue(window, out var dialog))
        {
            dialog.Dismissed = false;
            Activate(dialog, takeFocus: true);
            return;
        }

        Native.GetWindowThreadProcessId(window, out var process);
        var info = new DialogInfo(window, "Pluck", process, DialogMode.Open, "", "", Native.Bounds(window));
        _detached = new DialogSession(info) { Launch = true };
        _active = null;
        _hotkey.Unregister();
        _panel.Show(_detached, activate: true);
    }

    private void OpenFound(DialogSession session, string path, bool reveal)
    {
        EndDetached();
        try
        {
            var start = reveal
                ? new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                // As from File Explorer, a script or program starts in its own folder, not in Pluck's.
                : new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? path };
            Process.Start(start)?.Dispose();
            Log.Write($"{(reveal ? "Showed" : "Opened")} {path}");
            _usage.Record(path, session.Info.ProcessName, PickAction.Open, DateTime.UtcNow);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write($"Opening {path} failed: {e.Message}");
            _tray.Toast($"Windows couldn't open {Path.GetFileName(path)}. It may have no app to open it with.");
        }
    }

    private void OnDragEnded(DialogSession session, IReadOnlyList<string> paths, bool dropped)
    {
        if (dropped)
        {
            Log.Write($"Dragged {paths.Count} out of the panel");
            foreach (var path in paths) _usage.Record(path, session.Info.ProcessName, PickAction.Open, DateTime.UtcNow);
            // Opened on its own, the panel has done its job.
            if (session.Launch) EndDetached();
        }
        // Whatever came to the front during the drag was ignored then.
        OnForeground(0);
    }

    private void EndDetached()
    {
        if (_detached is not { } session) return;
        _detached = null;
        _panel!.Forget(session);
    }

    private async void Transfer(DialogSession session, string destination, bool copy)
    {
        try
        {
            var items = TransferPlan.Remaining(session.Transfer!.Items, destination, copy);
            EndDetached();
            if (Native.IsWindow(session.Handle)) Native.Focus(session.Handle);

            var outcome = await FileTransfer.Run(items, destination, copy);
            Log.Write($"{(copy ? "Copy" : "Move")} of {items.Count} to {destination}: {outcome}");
            if (outcome == TransferOutcome.Failed)
            {
                _tray.Toast("Pluck couldn't finish that. Some files may not have moved.");
            }
            else if (outcome == TransferOutcome.Done)
            {
                _usage.Record(destination, "explorer.exe", PickAction.Save, DateTime.UtcNow);
                var what = items.Count == 1 ? Path.GetFileName(items[0]) : $"{items.Count} items";
                var where = Path.GetFileName(destination.TrimEnd('\\')) is { Length: > 0 } name ? name : destination;
                _tray.Toast($"{(copy ? "Copied" : "Moved")} {what} to {where}");
            }
        }
        catch (Exception e)
        {
            Log.Write($"Transfer failed: {e}");
            _tray.Toast("Something went wrong moving the files. Details are in the log.");
        }
    }

    private async void Pick(DialogSession session, string path, bool isFolder)
    {
        try
        {
            var action = PanelController.PickActionFor(session.Mode);
            var text = session.Mode switch
            {
                DialogMode.Save => SaveTarget(session, path),
                // Without a trailing backslash the picker returns the folder instead of moving into it.
                DialogMode.Folder => Path.TrimEndingDirectorySeparator(path),
                _ => path,
            };

            // Hidden and marked first, so an overwrite prompt does not end up under the panel.
            session.Dismissed = true;
            _panel!.Hide();
            var result = await Task.Run(() => DialogFiller.Fill(session.Handle, text));
            Log.Write($"Fill in {session.Info.ProcessName}: {result}");

            if (result == FillResult.Failed)
            {
                _tray.Toast(ClipboardText.Set(text) ? "Couldn't fill the dialog. The path is on your clipboard."
                    : "Couldn't fill the dialog.");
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

    /// <summary>An Open dialog that takes several files accepts them as quoted paths in its name box.</summary>
    private async void PickMany(DialogSession session, IReadOnlyList<string> paths)
    {
        try
        {
            var text = string.Join(" ", paths.Select(p => $"\"{p}\""));
            session.Dismissed = true;
            _panel!.Hide();
            var result = await Task.Run(() => DialogFiller.Fill(session.Handle, text));
            Log.Write($"Fill of {paths.Count} files in {session.Info.ProcessName}: {result}");
            if (result == FillResult.Failed)
            {
                _tray.Toast(ClipboardText.Set(text) ? "Couldn't fill the dialog. The paths are on your clipboard."
                    : "Couldn't fill the dialog.");
                return;
            }
            foreach (var path in paths) _usage.Record(path, session.Info.ProcessName, PickAction.Open, DateTime.UtcNow);
        }
        catch (Exception e)
        {
            Log.Write($"Pick of several files failed: {e}");
            _tray.Toast("Something went wrong filling the dialog. Details are in the log.");
        }
    }

    private static string SaveTarget(DialogSession session, string folder)
    {
        // Read the name again: it may have been edited in the dialog since the panel opened.
        var name = session.RenamedTo ?? DialogInspector.FileName(session.Handle);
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

    private HotkeySpec TransferSpec() =>
        HotkeySpec.TryParse(_settings.TransferHotkey) ?? HotkeySpec.TryParse(new AppSettings().TransferHotkey)!;

    private bool RegisterTransferHotkey()
    {
        var spec = TransferSpec();
        var ok = _transferKey.Register(spec);
        if (!ok) Log.Write($"Hotkey {spec.Text} is taken by another app");
        _settingsWindow.TransferHotkeyProblem = ok ? null : $"Another app is already using {spec.Text}.";
        return ok;
    }

    private bool RegisterLaunchHotkey()
    {
        var spec = HotkeySpec.TryParse(_settings.LaunchHotkey) ?? HotkeySpec.TryParse(new AppSettings().LaunchHotkey)!;
        var ok = _launchKey.Register(spec);
        if (!ok) Log.Write($"Hotkey {spec.Text} is taken by another app");
        _settingsWindow.LaunchHotkeyProblem = ok ? null : $"Another app is already using {spec.Text}.";
        return ok;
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
        _updates?.Dispose();
        _watcher.Dispose();
        _hotkey.Dispose();
        _transferKey.Dispose();
        _launchKey.Dispose();
        _tray.Dispose();
        _panelWindow?.Dispose();
        _indexer.Dispose();
        _store.Dispose();
        base.ExitThreadCore();
    }
}
