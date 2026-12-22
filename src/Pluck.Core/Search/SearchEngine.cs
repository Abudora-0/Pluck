using System.Collections.Concurrent;
using Pluck.Core.History;
using Pluck.Core.Indexing;

namespace Pluck.Core.Search;

public sealed record SearchRequest(string Query, string App)
{
    public bool Folders { get; init; }
    public PickAction Action { get; init; } = PickAction.Open;
    public FileFilter Filter { get; init; } = FileFilter.All;

    /// <summary>Only what changed or arrived at or after this moment.</summary>
    public DateTime? SinceUtc { get; init; }

    /// <summary>Limits results to the direct children of this folder (browsing in Save mode).</summary>
    public string? Parent { get; init; }
}

public sealed record SearchHit(IndexEntry Entry, UsageStats Usage, IReadOnlyList<int> NameMatches, bool Pinned);

public sealed record SearchGroup(string Label, IReadOnlyList<SearchHit> Hits);

public sealed record SearchResponse(IReadOnlyList<SearchGroup> Groups, int Total)
{
    public int Shown => Groups.Sum(g => g.Hits.Count);
}

public sealed class SearchEngine(FileIndex index, UsageBook usage, TimeProvider? clock = null)
{
    private const int BestCount = 3;
    private const int OftenCount = 3;
    private const int Limit = 40;
    private const int RecentCount = 8;
    private const int BrowseLimit = 200;
    private const int DiskBrowseLimit = 5000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private readonly record struct Candidate(IndexEntry Entry, double Rank, UsageStats Usage);

    public SearchResponse Search(SearchRequest request, CancellationToken cancel = default)
    {
        var tokens = Tokenize(request.Query);
        if (request.Parent is not null) return Browse(request, tokens, cancel);
        if (tokens.Length == 0)
        {
            if (request.Action == PickAction.Save) return SaveSuggestions(request);
            return request.SinceUtc is null ? Recent(request) : Newest(request);
        }

        var (ranked, total) = Match(request, tokens, index.Snapshot(), Limit, cancel);
        return request.Action == PickAction.Save
            ? GroupSave(request, tokens, ranked, total)
            : GroupOpen(request, tokens, ranked, total);
    }

    public static string[] Tokenize(string query) =>
        query.Split([' ', '\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Match score of every token against the entry, 0 when any token misses. Quality is 0 to 1.</summary>
    public static double Quality(IndexEntry entry, string[] tokens, List<int>? nameMatches = null)
    {
        if (tokens.Length == 0) return 0;
        double sum = 0;
        foreach (var token in tokens)
        {
            double score = FuzzyMatcher.Score(entry.NameSpan, token, nameMatches);
            if (score <= 0) score = FuzzyMatcher.Score(entry.MatchPathSpan, token) * 0.4;
            if (score <= 0) return 0;
            sum += score;
        }
        return Math.Clamp(sum / (tokens.Length * FuzzyMatcher.MaxTokenScore), 0.001, 1);
    }

    /// <summary>
    /// Ranks every entry in parallel. Each thread keeps only its best few, so a one letter query that
    /// matches everything does not allocate or sort the whole index.
    /// </summary>
    private (List<Candidate> Best, int Total) Match(
        SearchRequest request, string[] tokens, IndexEntry[] entries, int limit, CancellationToken cancel)
    {
        if (entries.Length == 0) return ([], 0);
        ulong required = 0;
        foreach (var token in tokens) required |= FuzzyMatcher.CharMask(token);

        var now = _clock.GetUtcNow().UtcDateTime;
        var found = new ConcurrentBag<Shortlist>();
        Parallel.ForEach(
            Partitioner.Create(0, entries.Length),
            new ParallelOptions { CancellationToken = cancel },
            () => new Shortlist(limit),
            (range, _, local) =>
            {
                for (var i = range.Item1; i < range.Item2; i++)
                {
                    var entry = entries[i];
                    if ((entry.Mask & required) != required || !Wanted(request, entry)) continue;
                    var quality = Quality(entry, tokens);
                    if (quality <= 0) continue;
                    var stats = usage.Stats(entry.Path, request.App, request.Action);
                    local.Offer(new Candidate(entry, RankScore(entry, stats, quality, now), stats));
                }
                return local;
            },
            found.Add);

        var best = Rank(found.SelectMany(s => s.Items)).Take(limit).ToList();
        return (best, found.Sum(s => s.Seen));
    }

    private sealed class Shortlist(int limit)
    {
        // Min-heap on rank, so the weakest candidate is the one pushed out.
        private readonly PriorityQueue<Candidate, (double, int)> _heap = new();

        public int Seen { get; private set; }
        public IEnumerable<Candidate> Items => _heap.UnorderedItems.Select(i => i.Element);

        public void Offer(Candidate candidate)
        {
            Seen++;
            var priority = (candidate.Rank, -candidate.Entry.Path.Length);
            if (_heap.Count < limit) _heap.Enqueue(candidate, priority);
            else _heap.EnqueueDequeue(candidate, priority);
        }
    }

    private static bool Wanted(SearchRequest request, IndexEntry entry)
    {
        if (entry.IsDirectory != request.Folders) return false;
        if (request.SinceUtc is { } since && entry.ModifiedUtc < since) return false;
        // Reading the extension allocates, so only do it when a filter needs it.
        return entry.IsDirectory || request.Filter == FileFilter.All || FileCategory.Passes(request.Filter, entry.Extension);
    }

    /// <summary>Recent use weighs most, then history in the calling app, then match quality.</summary>
    private static double RankScore(IndexEntry entry, UsageStats stats, double quality, DateTime nowUtc)
    {
        var recency = stats.LastUsedUtc is { } used ? Decay(nowUtc - used, 7) : 0;
        var affinity = Math.Min(1, Math.Log2(1 + stats.AppCount) / 4);
        var fresh = Decay(nowUtc - entry.ModifiedUtc, 30);
        return 100 * recency + 40 * affinity + 60 * quality + 8 * fresh;
    }

    private static double Decay(TimeSpan age, double halfLifeDays) => 1 / (1 + Math.Max(0, age.TotalDays) / halfLifeDays);

    private static IEnumerable<Candidate> Rank(IEnumerable<Candidate> candidates) =>
        candidates.OrderByDescending(c => c.Rank)
            .ThenBy(c => c.Entry.Path.Length)
            .ThenBy(c => c.Entry.Path, StringComparer.OrdinalIgnoreCase);

    private SearchResponse GroupOpen(SearchRequest request, string[] tokens, List<Candidate> ranked, int total)
    {
        var best = ranked.Take(BestCount).ToList();
        var often = ranked.Skip(BestCount).Where(c => c.Usage.AppCount > 0)
            .OrderByDescending(c => c.Usage.AppCount).Take(OftenCount).ToList();

        var groups = new List<SearchGroup>();
        if (often.Count == 0)
        {
            Add(groups, "Best matches", ranked, tokens);
        }
        else
        {
            var taken = often.Select(c => c.Entry).ToHashSet();
            Add(groups, "Best matches", best, tokens);
            Add(groups, $"Often picked in {request.App}", often, tokens);
            Add(groups, "More matches", ranked.Skip(BestCount).Where(c => !taken.Contains(c.Entry)), tokens);
        }
        return new SearchResponse(groups, total);
    }

    private SearchResponse GroupSave(SearchRequest request, string[] tokens, List<Candidate> ranked, int total)
    {
        var groups = new List<SearchGroup>();
        Add(groups, "Best matches", ranked, tokens);
        var shown = ranked.Select(c => c.Entry.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Add(groups, "Pinned & often used", Favourites(request).Where(c => !shown.Contains(c.Entry.Path)).Take(OftenCount), tokens);
        return new SearchResponse(groups, total);
    }

    private SearchResponse SaveSuggestions(SearchRequest request)
    {
        var favourites = Favourites(request).Take(RecentCount).ToList();
        var groups = new List<SearchGroup>();
        if (favourites.Count > 0)
        {
            Add(groups, "Pinned & often used", favourites, []);
        }
        else
        {
            var folders = index.Snapshot().Where(e => e.IsDirectory)
                .OrderByDescending(e => e.ModifiedUtc).Take(RecentCount)
                .Select(e => ToCandidate(e, request));
            Add(groups, "Recently changed", folders, []);
        }
        return new SearchResponse(groups, groups.Sum(g => g.Hits.Count));
    }

    private IEnumerable<Candidate> Favourites(SearchRequest request)
    {
        var pinned = usage.Pins();
        return pinned.Concat(usage.Paths(PickAction.Save))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Resolve)
            .OfType<IndexEntry>()
            .Where(e => e.IsDirectory)
            .Select(e => ToCandidate(e, request))
            .OrderByDescending(c => usage.IsPinned(c.Entry.Path))
            .ThenByDescending(c => c.Usage.AppCount)
            .ThenByDescending(c => c.Usage.Count);
    }

    private SearchResponse Recent(SearchRequest request)
    {
        var used = usage.Paths(PickAction.Open)
            .Select(index.Find)
            .OfType<IndexEntry>()
            .Where(e => Wanted(request, e))
            .Select(e => ToCandidate(e, request))
            .ToList();

        var groups = new List<SearchGroup>();
        var inApp = used.Where(c => c.Usage.AppCount > 0).OrderByDescending(c => c.Usage.LastUsedUtc).Take(RecentCount);
        Add(groups, $"Last used in {request.App}", inApp, []);

        if (groups.Count == 0)
            Add(groups, "Last used", used.OrderByDescending(c => c.Usage.LastUsedUtc).Take(RecentCount), []);

        if (groups.Count == 0)
        {
            var changed = index.Snapshot().Where(e => Wanted(request, e))
                .OrderByDescending(e => e.ModifiedUtc).Take(RecentCount)
                .Select(e => ToCandidate(e, request));
            Add(groups, request.Folders ? "Recent folders" : "Recent files", changed, []);
        }
        return new SearchResponse(groups, groups.Sum(g => g.Hits.Count));
    }

    /// <summary>With a date picked and nothing typed, what is new matters more than what was used before.</summary>
    private SearchResponse Newest(SearchRequest request)
    {
        var matching = index.Snapshot().Where(e => Wanted(request, e)).ToList();
        var groups = new List<SearchGroup>();
        Add(groups, "Newest first",
            matching.OrderByDescending(e => e.ModifiedUtc).Take(Limit).Select(e => ToCandidate(e, request)), []);
        return new SearchResponse(groups, matching.Count);
    }

    private SearchResponse Browse(SearchRequest request, string[] tokens, CancellationToken cancel)
    {
        var parent = request.Parent!.TrimEnd('\\');
        // "D:" alone means whatever folder is current on that drive, not the top of it.
        var folder = parent.EndsWith(':') ? parent + "\\" : parent;
        var children = index.Snapshot().Where(e =>
            e.NameStart == parent.Length + 1 && e.Path.StartsWith(parent, StringComparison.OrdinalIgnoreCase)).ToList();
        // A folder found by searching the whole PC is not in the index, so read it from disk.
        if (children.Count == 0) children = ReadFolder(folder);

        List<Candidate> matches;
        int total;
        if (tokens.Length == 0)
        {
            matches = [.. children.Where(e => Wanted(request, e))
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(e => ToCandidate(e, request))];
            total = matches.Count;
        }
        else
        {
            (matches, total) = Match(request, tokens, [.. children], BrowseLimit, cancel);
        }

        // The folder being browsed stays first so Enter can always pick it.
        if (tokens.Length == 0 && request.Folders && Resolve(folder) is { } self)
        {
            matches.Insert(0, ToCandidate(self, request));
            total++;
        }

        var groups = new List<SearchGroup>();
        var name = Path.GetFileName(parent);
        Add(groups, $"Inside {(name.Length > 0 ? name : folder)}", matches.Take(BrowseLimit), tokens);
        return new SearchResponse(groups, total);
    }

    private static List<IndexEntry> ReadFolder(string folder)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options).Take(DiskBrowseLimit)
                .Select(info => Crawler.ToEntry(info, folder)).OfType<IndexEntry>()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Pinned and saved-to folders may live outside the index, for example an indexed root itself.</summary>
    private IndexEntry? Resolve(string path)
    {
        if (index.Find(path) is { } entry) return entry;
        var folder = new DirectoryInfo(path);
        return folder.Exists ? new IndexEntry(folder.FullName, folder.FullName, true, 0, folder.LastWriteTimeUtc) : null;
    }

    private Candidate ToCandidate(IndexEntry entry, SearchRequest request) =>
        new(entry, 0, usage.Stats(entry.Path, request.App, request.Action));

    private void Add(List<SearchGroup> groups, string label, IEnumerable<Candidate> candidates, string[] tokens)
    {
        var hits = candidates.Select(c =>
        {
            var positions = new List<int>();
            Quality(c.Entry, tokens, positions);
            return new SearchHit(c.Entry, c.Usage, [.. positions.Distinct().Order()], usage.IsPinned(c.Entry.Path));
        }).ToList();
        if (hits.Count > 0) groups.Add(new SearchGroup(label, hits));
    }
}
