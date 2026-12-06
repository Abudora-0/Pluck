namespace Pluck.Shell;

internal sealed record Palette(string Id, Color Panel, Color Border, Color Text, Color Hover);

/// <summary>
/// The colour scheme in use. The pages follow it through a data-theme attribute on the page,
/// and the windows draw their frames, backdrop and the tray menu from the same palette.
/// </summary>
internal static class Theme
{
    public const string IndigoId = "indigo";
    public const string GoldId = "gold";

    private static readonly Palette Indigo = new(IndigoId, Hex("#12144B"), Hex("#24276B"), Hex("#ECEBFF"), Hex("#383C94"));
    private static readonly Palette Gold = new(GoldId, Hex("#0B0A07"), Hex("#3D3216"), Hex("#E6C670"), Hex("#3D3216"));

    public static Palette Current { get; private set; } = Indigo;

    public static event Action? Changed;

    public static bool IsKnown(string? id) => id is IndigoId or GoldId;

    public static void Set(string? id)
    {
        var next = id == GoldId ? Gold : Indigo;
        if (next == Current) return;
        Current = next;
        Changed?.Invoke();
    }

    private static Color Hex(string html) => ColorTranslator.FromHtml(html);
}
