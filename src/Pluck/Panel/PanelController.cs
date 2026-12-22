using System.Text.Json;
using Pluck.Core.Dialogs;
using Pluck.Core.History;
using Pluck.Core.Indexing;
using Pluck.Core.Search;
using Pluck.Core.Transfers;
using Pluck.Dialogs;
using Pluck.Interop;
using Pluck.Shell;

namespace Pluck.Panel;

/// <summary>Drives the overlay panel: what it shows, where it sits, and the searches it asks for.</summary>
internal sealed class PanelController(
    WebWindow window, SearchEngine search, UsageBook usage, Indexer indexer, SynchronizationContext ui)
{
    private const int Width = 460;
    private const int OpenHeight = 660;
    private const int SaveHeight = 700;
    private const int FirstRunHeight = 480;
    private const int Gap = 12;

    /// <summary>How long the panel stays loaded while unused. Opening it after that takes a moment longer.</summary>
    private static readonly TimeSpan IdleAfter =
        int.TryParse(Environment.GetEnvironmentVariable("PLUCK_IDLE_SECONDS"), out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromMinutes(2);

    private readonly System.Windows.Forms.Timer _idle = new() { Interval = (int)IdleAfter.TotalMilliseconds };
    private CancellationTokenSource? _running;
    // Bumped by every hide, so a show that waited for the page to load knows if it is still wanted.
    private int _shown;
    private JsonElement? _lastQuery;
    private bool _everywhere;

    public DialogSession? Session { get; private set; }
    public bool IsFirstRun { get; set; }
    public bool Visible => window.Visible;
    /// <summary>A result is being dragged out, so other windows coming to the front mean nothing yet.</summary>
    public bool Dragging { get; private set; }
    public bool Owns(nint hwnd) => window.Owns(hwnd);

    public event Action<DialogSession, string, bool>? Picked;
    public event Action<DialogSession, IReadOnlyList<string>>? PickedMany;
    public event Action<DialogSession, string, bool>? Launched;
    public event Action<DialogSession, string, bool>? Transferred;
    public event Action<DialogSession, IReadOnlyList<string>, bool>? DragEnded;
    public event Action? Dismissed;
    public event Action? AddFolderRequested;

    public void Attach()
    {
        window.Message += OnMessage;
        window.CloseRequested += () => Dismissed?.Invoke();
        _idle.Tick += (_, _) => Rest();
        _idle.Start();
    }

    /// <summary>Unused for a while, so the browser behind the panel goes until it is next needed.</summary>
    private void Rest()
    {
        _idle.Stop();
        if (Visible || window.IsAsleep) return;
        _running?.Cancel();
        window.Sleep();
        Session = null;
        _lastQuery = null;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Log.Write("Panel unloaded after being idle");
    }

    /// <summary>Loads the panel again if it was unloaded. False if it was hidden again while loading.</summary>
    private async Task<bool> Awake()
    {
        if (!window.IsAsleep) return true;
        var shown = _shown;
        var started = Environment.TickCount64;
        await window.Wake();
        Log.Write($"Panel loaded again in {Environment.TickCount64 - started} ms");
        PostIndex();
        return shown == _shown;
    }

    public async void Show(DialogSession session, bool activate)
    {
        _idle.Stop();
        try
        {
            // The empty panel shows at once, so the moment it takes to load again is visible rather than dead air.
            // It takes the keyboard now too, or keys pressed while it loads would go to the window behind.
            if (window.IsAsleep) window.Reveal(Position(session), Native.ScaleOfMonitor(session.Handle), activate);
            if (!await Awake() || !Native.IsWindow(session.Handle)) return;
        }
        catch (Exception e)
        {
            Log.Write($"Loading the panel again failed: {e}");
            return;
        }
        if (!ReferenceEquals(Session, session)) Bind(session);
        else if (session.Mode == DialogMode.Save) PostFileName(session);
        window.Reveal(Position(session), Native.ScaleOfMonitor(session.Handle), activate);
        // Files may have changed while the panel was away.
        window.Post(new { type = "refresh" });
    }

    public void Reposition()
    {
        if (Session is { } session && Visible) window.Reveal(Position(session), Native.ScaleOfMonitor(session.Handle), activate: false);
    }

    public void ShowFirstRun()
    {
        Session = null;
        PostIndex();
        window.Post(new
        {
            type = "session", mode = "firstRun", app = "", fileName = "", filter = "all",
        });
        var screen = Screen.PrimaryScreen!;
        var scale = window.DeviceDpi / 96f;
        var width = (int)(Width * scale);
        var height = (int)(FirstRunHeight * scale);
        var area = screen.WorkingArea;
        var bounds = new ScreenRect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
        window.Reveal(bounds, scale, activate: true);
    }

    public void Hide()
    {
        _running?.Cancel();
        window.Conceal();
        _shown++;
        _idle.Stop();
        _idle.Start();
    }

    public void TakeFocus() => window.TakeFocus();

    public void Forget(DialogSession session)
    {
        if (!ReferenceEquals(Session, session)) return;
        Hide();
        Session = null;
        _lastQuery = null;
    }

    /// <summary>Shows what is inside a folder the dialog has just moved to.</summary>
    public async void BrowseAfterOpen(DialogSession session, string folder)
    {
        if (!await Awake()) return;
        Bind(session, folder);
        Show(session, activate: true);
    }

    public void PostIndex()
    {
        window.Post(new
        {
            type = "index",
            folders = indexer.Status.Select(s => new { path = s.Path, state = s.State.ToString().ToLowerInvariant() }),
        });
    }

    public void Refresh() => window.Post(new { type = "refresh" });

    private void Bind(DialogSession session, string? parent = null)
    {
        Session = session;
        _lastQuery = null;
        var info = session.Info;
        var filter = session.Mode == DialogMode.Open ? DialogRules.FilterFor(info.FileType) : FileFilter.All;
        PostIndex();
        window.Post(new
        {
            type = "session",
            mode = session.Mode.ToString().ToLowerInvariant(),
            app = info.ProcessName,
            fileName = session.RenamedTo ?? info.FileName,
            typeExtension = DialogRules.TypeExtension(info.FileType),
            filter = filter.ToString().ToLowerInvariant(),
            parent,
            transfer = session.Transfer is { } transfer ? Describe(transfer) : null,
            multiple = info.Multiple,
            launch = session.Launch,
        });
    }

    private static object Describe(TransferSource transfer) => new
    {
        count = transfer.Items.Count,
        names = transfer.Items.Take(2).Select(Path.GetFileName),
        source = Path.GetFileName(transfer.Folder.TrimEnd('\\')) is { Length: > 0 } name ? name : transfer.Folder,
        copy = transfer.CopyByDefault,
    };

    /// <summary>The name may have been typed in the dialog while the panel was away.</summary>
    private void PostFileName(DialogSession session)
    {
        if ((session.RenamedTo ?? DialogInspector.FileName(session.Handle)) is { } name)
            window.Post(new { type = "fileName", name });
    }

    private static ScreenRect Position(DialogSession session)
    {
        if (session.Launch) return Centered();
        var dialog = Native.Bounds(session.Handle);
        var scale = Native.ScaleOfMonitor(session.Handle);
        var area = Screen.FromHandle(session.Handle).WorkingArea;
        var height = session.Mode == DialogMode.Save ? SaveHeight : OpenHeight;
        return PanelPlacement.Dock(dialog, (int)(Width * scale), (int)(height * scale),
            new ScreenRect(area.Left, area.Top, area.Width, area.Height), (int)(Gap * scale));
    }

    /// <summary>With no dialog to sit beside, the panel takes the middle of the screen the mouse is on.</summary>
    private static ScreenRect Centered()
    {
        var screen = Screen.FromPoint(Cursor.Position);
        var area = screen.WorkingArea;
        var scale = Native.ScaleOfMonitor(Cursor.Position);
        var width = (int)(Width * scale);
        var height = Math.Min((int)(OpenHeight * scale), area.Height);
        return new ScreenRect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
    }

    private void OnMessage(JsonElement message)
    {
        switch (message.GetProperty("type").GetString())
        {
            case "query":
                _lastQuery = message;
                Run(message);
                break;
            case "pick" when Session is { Transfer: { } transfer } session:
                PickDestination(session, transfer, message.GetProperty("path").GetString()!,
                    message.TryGetProperty("copy", out var copy) && copy.GetBoolean());
                break;
            case "pick" when Session is { Launch: true } session:
                var found = message.GetProperty("path").GetString()!;
                if (File.Exists(found) || Directory.Exists(found))
                    Launched?.Invoke(session, found, message.TryGetProperty("reveal", out var reveal) && reveal.GetBoolean());
                else window.Post(new { type = "refresh" });
                break;
            case "pick" when Session is { } session:
                Pick(session, message.GetProperty("path").GetString()!);
                break;
            case "pickMany" when Session is { Info.Multiple: true } session:
                PickMany(session, Paths(message));
                break;
            case "copyPath":
                CopyPaths(Paths(message));
                break;
            case "drag" when Session is { } session:
                var dragged = Paths(message);
                // A drag runs its own message loop, which must not sit inside the page's message handler.
                window.BeginInvoke(() => Drag(session, dragged));
                break;
            case "dismiss":
                Dismissed?.Invoke();
                break;
            case "addFolder":
                // The folder picker runs its own message loop, like a drag.
                window.BeginInvoke(() => AddFolderRequested?.Invoke());
                break;
            case "pin":
                usage.TogglePin(message.GetProperty("path").GetString()!);
                window.Post(new { type = "refresh" });
                break;
            case "fileName" when Session is { } session:
                session.RenamedTo = message.GetProperty("name").GetString();
                break;
        }
    }

    private static List<string> Paths(JsonElement message) =>
        [.. message.GetProperty("paths").EnumerateArray().Select(p => p.GetString()!)];

    private void CopyPaths(List<string> paths)
    {
        var copied = ClipboardText.Set(string.Join(Environment.NewLine, paths));
        window.Post(new
        {
            type = "notice",
            text = !copied ? "Another app is holding the clipboard. Try again."
                : paths.Count == 1 ? "Path copied." : $"{paths.Count} paths copied.",
        });
    }

    private void Drag(DialogSession session, List<string> paths)
    {
        var files = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
        // The button may be up again by now, and a drag started without it would drop at once.
        if (files.Length == 0 || (Control.MouseButtons & MouseButtons.Left) == 0) return;

        var dropped = false;
        Dragging = true;
        try
        {
            // Never a move: whatever takes the drop, the file stays where it is.
            var data = new DataObject(DataFormats.FileDrop, files);
            dropped = window.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Link) != DragDropEffects.None;
        }
        finally
        {
            Dragging = false;
        }
        DragEnded?.Invoke(session, files, dropped);
    }

    private void Pick(DialogSession session, string path)
    {
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path))
        {
            // Deleted since it was indexed.
            window.Post(new { type = "refresh" });
            return;
        }
        Picked?.Invoke(session, path, isFolder);
    }

    private void PickMany(DialogSession session, List<string> paths)
    {
        if (paths.Count == 0 || !paths.All(File.Exists))
        {
            window.Post(new { type = "refresh" });
            return;
        }
        PickedMany?.Invoke(session, paths);
    }

    private void PickDestination(DialogSession session, TransferSource transfer, string folder, bool copy)
    {
        if (!Directory.Exists(folder))
        {
            window.Post(new { type = "refresh" });
            return;
        }
        var notice = TransferPlan.Check(transfer.Items, folder, copy) switch
        {
            TransferProblem.AlreadyThere => "Already in that folder. Pick another.",
            TransferProblem.InsideItself => "A folder can't go inside itself. Pick another.",
            _ => null,
        };
        if (notice is null) Transferred?.Invoke(session, folder, copy);
        else window.Post(new { type = "notice", text = notice });
    }

    private async void Run(JsonElement message)
    {
        if (Session is not { } session) return;
        _running?.Cancel();
        var cancel = (_running = new CancellationTokenSource()).Token;

        try
        {
            var seq = message.GetProperty("seq").GetInt32();
            var text = message.GetProperty("text").GetString() ?? "";
            _everywhere = message.GetProperty("everywhere").GetBoolean() && SearchEngine.Tokenize(text).Length > 0;
            var request = new SearchRequest(text, session.Info.ProcessName)
            {
                Folders = message.GetProperty("folders").GetBoolean(),
                Action = PickActionFor(session.Mode),
                Filter = Enum.Parse<FileFilter>(message.GetProperty("filter").GetString()!, ignoreCase: true),
                Parent = message.GetProperty("parent").GetString(),
                SinceUtc = Since(message.GetProperty("date").GetString()),
            };

            if (_everywhere)
            {
                PostResults(seq, request, new SearchResponse([], 0), searching: true);
                await Task.Run(() => DiskSearch.Run(DiskSearch.LocalDrives(), request, (hits, final) =>
                {
                    SearchGroup[] groups = hits.Count > 0 ? [new SearchGroup("Everywhere on this PC", hits)] : [];
                    var response = new SearchResponse(groups, hits.Count);
                    ui.Post(_ =>
                    {
                        if (!cancel.IsCancellationRequested) PostResults(seq, request, response, searching: !final);
                    }, null);
                }, cancel), cancel);
            }
            else
            {
                var response = await Task.Run(() => search.Search(request, cancel), cancel);
                if (!cancel.IsCancellationRequested) PostResults(seq, request, response, searching: false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.Write($"Search failed: {e}");
        }
    }

    /// <summary>Where the Today and This week filters start, by the clock on this PC.</summary>
    private static DateTime? Since(string? date) => date switch
    {
        "today" => DateTime.Today.ToUniversalTime(),
        "week" => DateTime.Today.AddDays(-6).ToUniversalTime(),
        _ => null,
    };

    /// <summary>Folder pickers choose a destination, so they share the Save history of folders.</summary>
    public static PickAction PickActionFor(DialogMode mode) => mode == DialogMode.Open ? PickAction.Open : PickAction.Save;

    private void PostResults(int seq, SearchRequest request, SearchResponse response, bool searching)
    {
        var typed = SearchEngine.Tokenize(request.Query).Length > 0;
        var browsing = request.Parent is not null;
        var save = request.Action == PickAction.Save;

        string state;
        if (!typed && !browsing && !save && IsFirstRun && indexer.IsScanning) state = "indexing";
        else if (!typed && !browsing) state = "empty";
        else if (response.Shown == 0) state = "none";
        else state = "results";

        var noun = response.Shown == 1 ? "folder" : "folders";
        var count = state switch
        {
            "none" => searching ? "searching" : "0 results",
            "results" when searching => $"{response.Shown} so far",
            "results" when request.Folders => $"{response.Shown} {noun}",
            "results" => $"{response.Shown} of {response.Total}",
            _ => "",
        };

        window.Post(new
        {
            type = "results",
            seq,
            state,
            count,
            searching,
            everywhere = _everywhere,
            query = request.Query.Trim(),
            folderCount = indexer.Status.Count,
            groups = ResultModels.Groups(response.Groups, request.Action),
        });
    }

    /// <summary>The folder was indexed or removed, so the current query may have a different answer.</summary>
    public void IndexChanged()
    {
        PostIndex();
        if (Visible && _lastQuery is not null && !_everywhere) Run(_lastQuery.Value);
    }
}
