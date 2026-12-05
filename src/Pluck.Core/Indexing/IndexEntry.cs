namespace Pluck.Core.Indexing;

public sealed class IndexEntry
{
    public IndexEntry(string path, string root, bool isDirectory, long size, DateTime modifiedUtc)
    {
        Path = path;
        Root = root;
        IsDirectory = isDirectory;
        Size = size;
        ModifiedUtc = modifiedUtc;
        NameStart = path.LastIndexOf('\\') + 1;

        // Path matching starts at the indexed folder's own name, so "users" does not match everything.
        var trimmed = root.TrimEnd('\\');
        MatchStart = Math.Min(trimmed.LastIndexOf('\\') + 1, NameStart);
        Mask = Search.FuzzyMatcher.CharMask(path.AsSpan(MatchStart));
    }

    public string Path { get; }
    public string Root { get; }
    public bool IsDirectory { get; }
    public long Size { get; }
    public DateTime ModifiedUtc { get; }
    public int NameStart { get; }
    public int MatchStart { get; }
    public ulong Mask { get; }

    public ReadOnlySpan<char> NameSpan => Path.AsSpan(NameStart);
    public ReadOnlySpan<char> MatchPathSpan => Path.AsSpan(MatchStart);
    public string Name => Path[NameStart..];
    public string Extension => IsDirectory ? "" : System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant();
}
