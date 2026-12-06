namespace Pluck.Core.Transfers;

public enum TransferProblem
{
    None,
    AlreadyThere,
    InsideItself,
}

/// <summary>Decides, before anything is touched, whether items can go to a destination folder.</summary>
public static class TransferPlan
{
    public static TransferProblem Check(IReadOnlyList<string> items, string destination, bool copy)
    {
        var target = Normalize(destination);
        if (items.Any(item => IsSameOrBelow(target, Normalize(item)))) return TransferProblem.InsideItself;
        // Copying into the folder an item already sits in makes a duplicate, which is a fair thing to ask for.
        return !copy && Remaining(items, destination, copy).Count == 0 ? TransferProblem.AlreadyThere : TransferProblem.None;
    }

    /// <summary>The items that still need to go. A move leaves out those already in the folder.</summary>
    public static IReadOnlyList<string> Remaining(IReadOnlyList<string> items, string destination, bool copy)
    {
        if (copy) return items;
        var target = Normalize(destination);
        return [.. items.Where(item => !string.Equals(Normalize(Path.GetDirectoryName(item) ?? ""), target, StringComparison.OrdinalIgnoreCase))];
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsSameOrBelow(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
