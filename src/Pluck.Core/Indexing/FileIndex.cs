namespace Pluck.Core.Indexing;

/// <summary>In-memory copy of the index. Searching it directly is what keeps fuzzy matching fast.</summary>
public sealed class FileIndex
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, IndexEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private IndexEntry[]? _snapshot;

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public IndexEntry[] Snapshot()
    {
        lock (_gate) return _snapshot ??= [.. _entries.Values];
    }

    public IndexEntry? Find(string path)
    {
        lock (_gate) return _entries.GetValueOrDefault(path);
    }

    public void Upsert(IEnumerable<IndexEntry> entries)
    {
        lock (_gate)
        {
            foreach (var entry in entries) _entries[entry.Path] = entry;
            _snapshot = null;
        }
    }

    public void ReplaceRoot(string root, IEnumerable<IndexEntry> entries)
    {
        lock (_gate)
        {
            RemoveWhere(e => e.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
            foreach (var entry in entries) _entries[entry.Path] = entry;
            _snapshot = null;
        }
    }

    public void RemoveTrees(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0) return;
        lock (_gate)
        {
            var folders = new List<string>();
            foreach (var path in paths)
            {
                if (_entries.Remove(path, out var removed) && !removed.IsDirectory) continue;
                folders.Add(path + "\\");
            }
            if (folders.Count > 0)
                RemoveWhere(e => folders.Any(f => e.Path.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
            _snapshot = null;
        }
    }

    private void RemoveWhere(Func<IndexEntry, bool> predicate)
    {
        var doomed = _entries.Values.Where(predicate).Select(e => e.Path).ToList();
        foreach (var path in doomed) _entries.Remove(path);
        _snapshot = null;
    }
}
