using System.Diagnostics;
using Pluck.Core.History;
using Pluck.Core.Indexing;

namespace Pluck.Core.Search;

/// <summary>"Search every folder on this PC": a live walk of the local drives, for one query at a time.</summary>
public static class DiskSearch
{
    private const int MaxHits = 60;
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
        var clock = Stopwatch.StartNew();
        var changed = false;

        foreach (var root in roots)
        {
            var pending = new Queue<string>();
            pending.Enqueue(root);

            // Breadth first: shallow folders are where people's own files usually are.
            while (pending.TryDequeue(out var folder))
            {
                cancel.ThrowIfCancellationRequested();
                foreach (var info in Children(folder))
                {
                    if (CrawlRules.Skip(info)) continue;
                    var isFolder = info is DirectoryInfo;
                    if (info is DirectoryInfo sub && !CrawlRules.IsLink(sub) && !SystemFolders.Contains(sub.Name))
                        pending.Enqueue(sub.FullName);
                    if (isFolder != request.Folders) continue;
                    if (Crawler.ToEntry(info, root) is not { } entry) continue;
                    if (!isFolder && !FileCategory.Passes(request.Filter, entry.Extension)) continue;

                    var positions = new List<int>();
                    var quality = SearchEngine.Quality(entry, tokens, positions);
                    // Names only: whole drive paths would match far too much.
                    if (quality <= 0 || positions.Count == 0) continue;
                    var hit = new SearchHit(entry, default(UsageStats), [.. positions.Distinct().Order()], false);
                    found.Add((hit, quality));
                    changed = true;
                }

                if (found.Count > MaxHits * 4) Trim(found);
                if (!changed || clock.Elapsed < ReportEvery) continue;
                Trim(found);
                report([.. found.Select(f => f.Hit)], false);
                changed = false;
                clock.Restart();
            }
        }

        Trim(found);
        report([.. found.Select(f => f.Hit)], true);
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
        found.Sort((a, b) => b.Quality.CompareTo(a.Quality));
        if (found.Count > MaxHits) found.RemoveRange(MaxHits, found.Count - MaxHits);
    }
}
