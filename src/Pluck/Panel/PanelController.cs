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

    private CancellationTokenSource? _running;
    private JsonElement? _lastQuery;
    private bool _everywhere;

    public DialogSession? Session { get; private set; }
    public bool IsFirstRun { get; set; }
    public bool Visible => window.Visible;
    public bool Owns(nint hwnd) => window.Owns(hwnd);

    public event Action<DialogSession, string, bool>? Picked;
    public event Action<DialogSession, string, bool>? Transferred;
    public event Action? Dismissed;
    public event Action? AddFolderRequested;

    public void Attach()
    {
        window.Message += OnMessage;
        window.CloseRequested += () => Dismissed?.Invoke();
    }

    public void Show(DialogSession session, bool activate)
    {
        if (!ReferenceEquals(Session, session)) Bind(session);
        else if (session.Mode == DialogMode.Save) PostFileName(session);
        window.Reveal(Position(session), Scale(session.Handle), activate);
        // Files may have changed while the panel was away.
        window.Post(new { type = "refresh" });
    }

    public void Reposition()
    {
        if (Session is { } session && Visible) window.Reveal(Position(session), Scale(session.Handle), activate: false);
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
    public void BrowseAfterOpen(DialogSession session, string folder)
    {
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
            mode = session.Mode == DialogMode.Save ? "save" : "open",
            app = info.ProcessName,
            fileName = session.RenamedTo ?? info.FileName,
            typeExtension = DialogRules.TypeExtension(info.FileType),
            filter = filter.ToString().ToLowerInvariant(),
            parent,
            transfer = session.Transfer is { } transfer ? Describe(transfer) : null,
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

    private static float Scale(nint dialog)
    {
        var dpi = Native.GetDpiForWindow(dialog);
        return dpi == 0 ? 1 : dpi / 96f;
    }

    private static ScreenRect Position(DialogSession session)
    {
        var dialog = Native.Bounds(session.Handle);
        var scale = Scale(session.Handle);
        var area = Screen.FromHandle(session.Handle).WorkingArea;
        var height = session.Mode == DialogMode.Save ? SaveHeight : OpenHeight;
        return PanelPlacement.Dock(dialog, (int)(Width * scale), (int)(height * scale),
            new ScreenRect(area.Left, area.Top, area.Width, area.Height), (int)(Gap * scale));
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
            case "pick" when Session is { } session:
                Pick(session, message.GetProperty("path").GetString()!);
                break;
            case "dismiss":
                Dismissed?.Invoke();
                break;
            case "addFolder":
                AddFolderRequested?.Invoke();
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
                Action = session.Mode == DialogMode.Save ? PickAction.Save : PickAction.Open,
                Filter = Enum.Parse<FileFilter>(message.GetProperty("filter").GetString()!, ignoreCase: true),
                Parent = message.GetProperty("parent").GetString(),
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
