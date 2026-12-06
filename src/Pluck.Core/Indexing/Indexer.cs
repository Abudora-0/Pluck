using System.Threading.Channels;

namespace Pluck.Core.Indexing;

public enum FolderState
{
    Waiting,
    Indexing,
    Done,
    Missing,
}

public sealed record FolderStatus(string Path, FolderState State);

/// <summary>
/// Keeps the index current. All writes run in order on one background worker:
/// full scans of each folder, then small batches from the file system watchers.
/// </summary>
public sealed class Indexer : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(400);

    private readonly FileIndex _index;
    private readonly IndexStore _store;
    private readonly Action<Exception> _onError;
    private readonly Channel<Action> _jobs = Channel.CreateUnbounded<Action>();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _worker;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FolderStatus> _status = [];

    // Value: the path appeared (created or renamed), so a folder there needs walking.
    private readonly Dictionary<string, (string Root, bool Appeared)> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _flushTimer;

    public Indexer(FileIndex index, IndexStore store, Action<Exception>? onError = null)
    {
        _index = index;
        _store = store;
        _onError = onError ?? (_ => { });
        _flushTimer = new Timer(_ => _jobs.Writer.TryWrite(Flush));
        _worker = Task.Run(Work);
    }

    public event Action? StatusChanged;

    /// <summary>Files were added, changed or removed in a watched folder.</summary>
    public event Action? Changed;

    public IReadOnlyList<FolderStatus> Status
    {
        get { lock (_gate) return [.. _status]; }
    }

    public bool IsScanning
    {
        get { lock (_gate) return _status.Any(s => s.State is FolderState.Waiting or FolderState.Indexing); }
    }

    /// <summary>Loads what the last run saved, so search works before the first rescan finishes.</summary>
    public void Load() => _index.Upsert(_store.LoadEntries());

    public void SetRoots(IEnumerable<string> folders)
    {
        var roots = Normalize(folders);
        List<string> dropped;
        lock (_gate)
        {
            dropped = [.. _index.Snapshot().Select(e => e.Root).Distinct(StringComparer.OrdinalIgnoreCase)
                .Concat(_status.Select(s => s.Path))
                .Except(roots, StringComparer.OrdinalIgnoreCase)];
            foreach (var watcher in _watchers.Values) watcher.Dispose();
            _watchers.Clear();
            _pending.Clear();
            _status.Clear();
            _status.AddRange(roots.Select(r => new FolderStatus(r, FolderState.Waiting)));
        }

        _jobs.Writer.TryWrite(() =>
        {
            foreach (var root in dropped)
            {
                _index.ReplaceRoot(root, []);
                _store.RemoveRoot(root);
            }
        });
        foreach (var root in roots)
        {
            // Watch first, so changes made during the scan are not lost.
            Watch(root);
            _jobs.Writer.TryWrite(() => Scan(root));
        }
        StatusChanged?.Invoke();
    }

    /// <summary>Completes once every job queued so far has run.</summary>
    public Task WhenIdle()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Writer.TryWrite(done.SetResult);
        return done.Task;
    }

    public static List<string> Normalize(IEnumerable<string> folders)
    {
        var full = folders.Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // A folder inside another indexed folder is already covered.
        return [.. full.Where(f => !full.Any(other => IsInside(f, other)))];
    }

    private static bool IsInside(string path, string folder) =>
        path.Length > folder.Length
        && path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + (folder.EndsWith('\\') ? "" : "\\"),
            StringComparison.OrdinalIgnoreCase);

    private async Task Work()
    {
        try
        {
            await foreach (var job in _jobs.Reader.ReadAllAsync(_shutdown.Token))
            {
                try
                {
                    job();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _onError(e);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool IsActive(string root)
    {
        lock (_gate) return _status.Any(s => s.Path.Equals(root, StringComparison.OrdinalIgnoreCase));
    }

    private void SetState(string root, FolderState state)
    {
        lock (_gate)
        {
            var i = _status.FindIndex(s => s.Path.Equals(root, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            _status[i] = new FolderStatus(root, state);
        }
        StatusChanged?.Invoke();
    }

    private void Scan(string root)
    {
        if (!IsActive(root)) return;
        SetState(root, FolderState.Indexing);

        var folder = new DirectoryInfo(root);
        List<IndexEntry> entries = [];
        if (folder.Exists)
        {
            if (Crawler.ToEntry(folder, root) is { } self) entries.Add(self);
            entries.AddRange(Crawler.Walk(root, root, _shutdown.Token));
        }

        _index.ReplaceRoot(root, entries);
        _store.ReplaceRoot(root, entries);
        SetState(root, folder.Exists ? FolderState.Done : FolderState.Missing);
    }

    private void Watch(string root)
    {
        if (!Directory.Exists(root)) return;
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Created += (_, e) => Queue(root, e.FullPath, true);
        watcher.Changed += (_, e) => Queue(root, e.FullPath, false);
        watcher.Deleted += (_, e) => Queue(root, e.FullPath, false);
        watcher.Renamed += (_, e) =>
        {
            Queue(root, e.OldFullPath, false);
            Queue(root, e.FullPath, true);
        };
        watcher.Error += (_, e) =>
        {
            // The buffer overflowed, so some events are gone for good.
            _onError(e.GetException());
            _jobs.Writer.TryWrite(() => Scan(root));
        };
        watcher.EnableRaisingEvents = true;
        lock (_gate) _watchers[root] = watcher;
    }

    private void Queue(string root, string path, bool appeared)
    {
        if (!IsRelevant(root, path)) return;
        lock (_gate)
        {
            // The timer runs from the first change of a batch. Restarting it on every event would mean
            // a file that keeps changing holds back everything else.
            if (_pending.Count == 0) _flushTimer.Change(Debounce, Timeout.InfiniteTimeSpan);
            appeared |= _pending.TryGetValue(path, out var earlier) && earlier.Appeared;
            _pending[path] = (root, appeared);
        }
    }

    private static bool IsRelevant(string root, string path)
    {
        if (path.Length <= root.Length) return false;
        var parts = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0
            && !parts.SkipLast(1).Any(CrawlRules.SkipFolderName)
            && !CrawlRules.SkipFileName(parts[^1]);
    }

    private void Flush()
    {
        KeyValuePair<string, (string Root, bool Appeared)>[] batch;
        lock (_gate)
        {
            batch = [.. _pending.OrderBy(p => p.Key.Length)];
            _pending.Clear();
        }

        var removed = new List<string>();
        var upserts = new Dictionary<string, IndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, (root, appeared)) in batch)
        {
            if (!IsActive(root)) continue;
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists || CrawlRules.Skip(info))
            {
                removed.Add(path);
                continue;
            }
            // A parent that is not indexed was skipped (hidden, for instance), so its children are too.
            var parent = Path.GetDirectoryName(path)!;
            if (!upserts.ContainsKey(parent) && _index.Find(parent) is null) continue;
            if (Crawler.ToEntry(info, root) is not { } entry) continue;
            upserts[entry.Path] = entry;
            if (appeared && info is DirectoryInfo folder && !CrawlRules.IsLink(folder))
            {
                foreach (var child in Crawler.Walk(path, root, _shutdown.Token)) upserts[child.Path] = child;
            }
        }

        if (removed.Count == 0 && upserts.Count == 0) return;
        _index.RemoveTrees(removed);
        _index.Upsert(upserts.Values);
        _store.Apply(removed, upserts.Values);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var watcher in _watchers.Values) watcher.Dispose();
            _watchers.Clear();
        }
        _flushTimer.Dispose();
        _jobs.Writer.TryComplete();
        _shutdown.Cancel();
        _worker.Wait(TimeSpan.FromSeconds(3));
        _shutdown.Dispose();
    }
}
