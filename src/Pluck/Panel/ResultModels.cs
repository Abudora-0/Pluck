using Pluck.Core.Display;
using Pluck.Core.History;
using Pluck.Core.Search;
using Pluck.Shell;

namespace Pluck.Panel;

internal sealed record RowModel(
    string Path,
    string Name,
    bool IsFolder,
    IReadOnlyList<int[]> Matches,
    string When,
    string Head,
    string Tail,
    string Trail,
    string Ext,
    string Size,
    int Saves,
    bool Pinned,
    string Thumb);

internal sealed record GroupModel(string Label, IReadOnlyList<RowModel> Rows);

internal static class ResultModels
{
    private const int LongestTag = 5;

    public static IReadOnlyList<GroupModel> Groups(IReadOnlyList<SearchGroup> groups, PickAction action) =>
        [.. groups.Select(g => new GroupModel(g.Label, [.. g.Hits.Select(h => Row(h, action))]))];

    private static RowModel Row(SearchHit hit, PickAction action)
    {
        var entry = hit.Entry;
        var home = AppPaths.Home;
        var crumb = Format.Parent(entry.Path, home);
        var used = hit.Usage.LastUsedUtc ?? entry.ModifiedUtc;
        var extension = entry.Extension.ToUpperInvariant();

        return new RowModel(
            entry.Path,
            entry.Name.Length > 0 ? entry.Name : entry.Path,
            entry.IsDirectory,
            Format.Ranges(hit.NameMatches),
            Format.When(used.ToLocalTime(), DateTime.Now),
            crumb.Head,
            crumb.Tail,
            Format.Trail(entry.Path, home),
            extension.Length > LongestTag ? extension[..LongestTag] : extension,
            entry.IsDirectory ? "" : Format.Size(entry.Size),
            action == PickAction.Save ? hit.Usage.Count : 0,
            hit.Pinned,
            Thumbnails.Url(entry));
    }
}
