namespace Pluck.Shell;

internal sealed record Palette(string Id, Color Panel, Color Border, Color Text, Color Hover);

/// <summary>
/// The colour scheme in use. The pages follow it through a data-theme attribute on the page,
/// and the windows draw their frames, backdrop and the tray menu from the same palette.
/// </summary>
internal static class Theme
{
    public const string IndigoId = "indigo";
    public const string MonoId = "mono";
    public const string LightId = "light";

    private static readonly Palette Indigo = new(IndigoId, Hex("#12144B"), Hex("#24276B"), Hex("#ECEBFF"), Hex("#383C94"));
    private static readonly Palette Mono = new(MonoId, Hex("#0A0A0A"), Hex("#2E2E2E"), Hex("#EDEDED"), Hex("#2E2E2E"));
    private static readonly Palette Light = new(LightId, Hex("#FAFAF9"), Hex("#CFCFCB"), Hex("#1A1A1A"), Hex("#E6E6E3"));

    public static Palette Current { get; private set; } = Mono;

    public static event Action? Changed;

    public static bool IsKnown(string? id) => id is IndigoId or MonoId or LightId;

    public static void Set(string? id)
    {
        // Anything else, such as a theme from an older version, gets the default.
        var next = id switch { IndigoId => Indigo, LightId => Light, _ => Mono };
        if (next == Current) return;
        Current = next;
        Changed?.Invoke();
    }

    private static Color Hex(string html) => ColorTranslator.FromHtml(html);
}
