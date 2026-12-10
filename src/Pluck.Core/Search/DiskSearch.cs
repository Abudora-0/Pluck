using System.Collections.Concurrent;
using System.Diagnostics;
using Pluck.Core.History;
using Pluck.Core.Indexing;

namespace Pluck.Core.Search;

/// <summary>"Search every folder on this PC": a live walk of the local drives, for one query at a time.</summary>
public static class DiskSearch
{
    private const int MaxHits = 60;
    private const int Walkers = 6;
    private static readonly TimeSpan ReportEvery = TimeSpan.FromMilliseconds(250);

    private static readonly HashSet<string> SystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData",
    };

    public static IEnumerable<string> LocalDrives() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => d.RootDirectory.FullName);

    /// <summary>Calls <paramref name="report"/> with the best hits so far while walking, and once more at the end.</summary>
    public static void Run(IEnumerable<string> roots, SearchRequest request,
        Action<IReadOnlyList<SearchHit>, bool> report, CancellationToken cancel)
    {
        var tokens = SearchEngine.Tokenize(request.Query);
        var found = new List<(SearchHit Hit, double Quality)>();
        var gate = new Lock();
        var clock = Stopwatch.StartNew();
        var changed = false;
        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Walkers };

        // One level of every drive at a time: shallow folders are where people's own files usually are,
        // and no drive has to wait for another to finish.
        List<(string Folder, string Root)> level = [.. roots.Select(r => (r, r))];
        while (level.Count > 0)
        {
            var deeper = new ConcurrentQueue<(string Folder, string Root)>();
            Parallel.ForEach(level, options, current =>
            {
                var matches = new List<(SearchHit Hit, double Quality)>();
                foreach (var info in Children(current.Folder))
                {
                    if (CrawlRules.Skip(info)) continue;
                    if (info is DirectoryInfo sub && !CrawlRules.IsLink(sub) && !SystemFolders.Contains(sub.Name))
                        deeper.Enqueue((sub.FullName, current.Root));
                    if (Match(info, current.Root, request, tokens) is { } match) matches.Add(match);
                }

                lock (gate)
                {
                    if (matches.Count > 0)
                    {
                        found.AddRange(matches);
                        changed = true;
                        if (found.Count > MaxHits * 4) Trim(found);
                    }
                    if (!changed || clock.Elapsed < ReportEvery) return;
                    Trim(found);
                    report([.. found.Select(f => f.Hit)], false);
                    changed = false;
                    clock.Restart();
                }
            });
            level = [.. deeper];
        }

        Trim(found);
        report([.. found.Select(f => f.Hit)], true);
    }

    private static (SearchHit Hit, double Quality)? Match(
        FileSystemInfo info, string root, SearchRequest request, string[] tokens)
    {
        if (info is DirectoryInfo != request.Folders) return null;
        if (Crawler.ToEntry(info, root) is not { } entry) return null;
        if (!entry.IsDirectory && !FileCategory.Passes(request.Filter, entry.Extension)) return null;
        if (request.SinceUtc is { } since && entry.ModifiedUtc < since) return null;

        var positions = new List<int>();
        var quality = SearchEngine.Quality(entry, tokens, positions);
        // Names only: whole drive paths would match far too much.
        if (quality <= 0 || positions.Count == 0) return null;
        return (new SearchHit(entry, default(UsageStats), [.. positions.Distinct().Order()], false), quality);
    }

    private static List<FileSystemInfo> Children(string folder)
    {
        try
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
            return [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void Trim(List<(SearchHit Hit, double Quality)> found)
    {
        // Ties go to the shorter path, so the order does not depend on which walker got there first.
        found.Sort((a, b) => a.Quality != b.Quality
            ? b.Quality.CompareTo(a.Quality)
            : a.Hit.Entry.Path.Length.CompareTo(b.Hit.Entry.Path.Length));
        if (found.Count > MaxHits) found.RemoveRange(MaxHits, found.Count - MaxHits);
    }
}
