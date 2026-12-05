using System.Runtime.InteropServices;

namespace Pluck;

internal static class AppPaths
{
    /// <summary>PLUCK_DATA overrides the data folder, which keeps test runs away from real history.</summary>
    public static string Data { get; } = Environment.GetEnvironmentVariable("PLUCK_DATA") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pluck");

    public static string Database => Path.Combine(Data, "index.db");
    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Log => Path.Combine(Data, "pluck.log");
    public static string WebViewData => Path.Combine(Data, "WebView2");
    public static string Web => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static IEnumerable<string> DefaultFolders()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        string[] candidates =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            SHGetKnownFolderPath(downloads, 0, 0, out var path) == 0 ? path : Path.Combine(Home, "Downloads"),
        ];
        return candidates.Where(Directory.Exists);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags,
        nint token, out string path);
}
