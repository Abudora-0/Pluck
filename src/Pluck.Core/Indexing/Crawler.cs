namespace Pluck.Core.Indexing;

public static class Crawler
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    /// <summary>Walks a folder, yielding everything below it (not the folder itself).</summary>
    public static IEnumerable<IndexEntry> Walk(string folder, string root, CancellationToken cancel = default)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(folder));

        while (pending.TryPop(out var current))
        {
            cancel.ThrowIfCancellationRequested();

            List<FileSystemInfo> children;
            try
            {
                children = [.. current.EnumerateFileSystemInfos("*", Options)];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (CrawlRules.Skip(child)) continue;
                var entry = ToEntry(child, root);
                if (entry is null) continue;
                if (child is DirectoryInfo sub && !CrawlRules.IsLink(sub)) pending.Push(sub);
                yield return entry;
            }
        }
    }

    public static IndexEntry? ToEntry(FileSystemInfo info, string root)
    {
        try
        {
            var size = info is FileInfo file ? file.Length : 0;
            return new IndexEntry(info.FullName, root, info is DirectoryInfo, size, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
