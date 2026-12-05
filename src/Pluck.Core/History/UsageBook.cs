using System.Collections.Concurrent;
using Pluck.Core.Indexing;

namespace Pluck.Core.History;

public enum PickAction
{
    Open = 0,
    Save = 1,
}

public sealed record PickRecord(string Path, string App, PickAction Action, int Count, DateTime LastUsedUtc);

public readonly record struct UsageStats(int Count, int AppCount, DateTime? LastUsedUtc);

/// <summary>What the user has picked before, overall and per calling app.</summary>
public sealed class UsageBook
{
    private readonly Lock _gate = new();
    private readonly IndexStore _store;
    // Search threads read this without locking. Each array is replaced, never changed.
    private readonly ConcurrentDictionary<string, PickRecord[]> _picks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pins = new(StringComparer.OrdinalIgnoreCase);

    public UsageBook(IndexStore store)
    {
        _store = store;
        foreach (var group in store.LoadPicks().GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase))
            _picks[group.Key] = [.. group];
        _pins.UnionWith(store.LoadPins());
    }

    public void Record(string path, string app, PickAction action, DateTime nowUtc)
    {
        lock (_gate)
        {
            PickRecord[] records = _picks.GetValueOrDefault(path) ?? [];
            var earlier = records.FirstOrDefault(r => r.Action == action && r.App.Equals(app, StringComparison.OrdinalIgnoreCase));
            var updated = new PickRecord(path, app, action, (earlier?.Count ?? 0) + 1, nowUtc);
            _picks[path] = [.. records.Where(r => r != earlier), updated];
            _store.SavePick(updated);
        }
    }

    public UsageStats Stats(string path, string app, PickAction action)
    {
        if (!_picks.TryGetValue(path, out var records)) return default;
        int count = 0, appCount = 0;
        DateTime? last = null;
        foreach (var record in records)
        {
            if (record.Action != action) continue;
            count += record.Count;
            if (record.App.Equals(app, StringComparison.OrdinalIgnoreCase)) appCount += record.Count;
            if (last is null || record.LastUsedUtc > last) last = record.LastUsedUtc;
        }
        return new UsageStats(count, appCount, last);
    }

    public List<string> Paths(PickAction action) =>
        [.. _picks.Where(p => p.Value.Any(r => r.Action == action)).Select(p => p.Key)];

    public bool IsPinned(string path)
    {
        lock (_gate) return _pins.Contains(path);
    }

    public List<string> Pins()
    {
        lock (_gate) return [.. _pins.Order(StringComparer.OrdinalIgnoreCase)];
    }

    public void TogglePin(string path)
    {
        lock (_gate)
        {
            var pinned = !_pins.Remove(path);
            if (pinned) _pins.Add(path);
            _store.SetPin(path, pinned);
        }
    }
}
