using System.Globalization;

namespace Pluck.Core.Display;

public readonly record struct Breadcrumb(string Head, string Tail);

public static class Format
{
    private const string Separator = " › ";
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;

    /// <summary>The short date in the left rail of a result row. Both arguments are local time.</summary>
    public static string When(DateTime time, DateTime now)
    {
        var days = (now.Date - time.Date).Days;
        if (days <= 0) return "Today";
        if (days < 7) return time.ToString("ddd", English);
        return time.Year == now.Year ? time.ToString("MMM d", English) : time.ToString("yyyy", English);
    }

    public static string Size(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024} KB";
        if (bytes < 1024L * 1024 * 1024) return string.Create(English, $"{bytes / (1024.0 * 1024):0.#} MB");
        return string.Create(English, $"{bytes / (1024.0 * 1024 * 1024):0.#} GB");
    }

    /// <summary>Path segments for display, relative to the user's profile when inside it.</summary>
    public static string[] Segments(string folder, string home)
    {
        var path = folder.TrimEnd('\\');
        home = home.TrimEnd('\\');
        if (path.Equals(home, StringComparison.OrdinalIgnoreCase)) return [];
        if (home.Length > 0 && path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase))
            path = path[(home.Length + 1)..];
        return path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Breadcrumb of the folder holding <paramref name="path"/>, split so the last folder can stand out.</summary>
    public static Breadcrumb Parent(string path, string home)
    {
        var cut = path.TrimEnd('\\').LastIndexOf('\\');
        var segments = cut < 0 ? [] : Segments(path[..cut], home);
        return segments.Length switch
        {
            0 => new Breadcrumb("", "This PC"),
            1 => new Breadcrumb("", segments[0]),
            _ => new Breadcrumb(string.Join(Separator, segments[..^1]) + " ›", segments[^1]),
        };
    }

    public static string Trail(string folder, string home)
    {
        var segments = Segments(folder, home);
        return segments.Length == 0 ? "This PC" : string.Join(Separator, segments);
    }

    /// <summary>Turns matched character indexes into [start, length] runs.</summary>
    public static List<int[]> Ranges(IReadOnlyList<int> positions)
    {
        var ranges = new List<int[]>();
        foreach (var position in positions)
        {
            if (ranges.Count > 0 && ranges[^1][0] + ranges[^1][1] == position) ranges[^1][1]++;
            else ranges.Add([position, 1]);
        }
        return ranges;
    }
}
