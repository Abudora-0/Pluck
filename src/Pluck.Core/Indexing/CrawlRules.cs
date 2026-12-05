namespace Pluck.Core.Indexing;

public static class CrawlRules
{
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "__pycache__", "AppData", "$RECYCLE.BIN", "System Volume Information",
    };

    private static readonly HashSet<string> SkippedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "thumbs.db",
    };

    private static readonly string[] TemporaryExtensions = [".tmp", ".crdownload", ".part"];

    public static bool SkipFolderName(string name) => name.StartsWith('.') || SkippedFolders.Contains(name);

    public static bool SkipFileName(string name) =>
        name.StartsWith("~$", StringComparison.Ordinal)
        || SkippedFiles.Contains(name)
        || TemporaryExtensions.Any(x => name.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    public static bool Skip(FileSystemInfo info)
    {
        if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
        return info is DirectoryInfo ? SkipFolderName(info.Name) : SkipFileName(info.Name);
    }

    /// <summary>Junctions and symlinks can loop. Cloud placeholder folders have no link target and are kept.</summary>
    public static bool IsLink(DirectoryInfo folder) =>
        (folder.Attributes & FileAttributes.ReparsePoint) != 0 && folder.LinkTarget is not null;
}
