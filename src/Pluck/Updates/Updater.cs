using System.Diagnostics;
using System.Net.Http;
using Pluck.Core.Updates;
using Pluck.Setup;

namespace Pluck.Updates;

/// <summary>Asks GitHub about newer releases and fetches them. This is the only time Pluck goes online.</summary>
internal sealed class Updater : IDisposable
{
    /// <summary>The public half of the key that scripts/release.ps1 signs installers with.</summary>
    private const string PublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEzAGgs2tKlnM5qR/5QUHFNrgbY+ef
        /icLOtwm6wog0guZWE6B7ODfNBdZIeDTljktb3qWvF3DLAfzlKgP8D4DWw==
        -----END PUBLIC KEY-----
        """;

    private static readonly TimeSpan DownloadLimit = TimeSpan.FromMinutes(20);

    // PLUCK_UPDATE_FEED points a test at its own server. Whatever answers, the signature is still checked.
    private static readonly string Feed = Environment.GetEnvironmentVariable("PLUCK_UPDATE_FEED") is { Length: > 0 } custom
        ? custom
        : "https://api.github.com/repos/Abudora-0/Pluck/releases/latest";

    private static string Folder => Path.Combine(AppPaths.Data, "updates");

    private readonly HttpClient _http = new();

    public Updater()
    {
        // GitHub turns away requests that do not say what is asking.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"Pluck/{Installer.Version}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>The newer release, or null when this is the newest.</summary>
    public async Task<Release?> Newer() =>
        ReleaseFeed.Newer(await _http.GetStringAsync(Feed), Version.Parse(Installer.Version));

    /// <summary>Downloads the installer, and keeps it only if its signature and version check out.</summary>
    public async Task<string> Download(Release release)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"Pluck-Setup-{release.Version}-win-x64.exe");
        var partial = path + ".part";
        var signature = await _http.GetByteArrayAsync(release.Signature);

        using var limit = new CancellationTokenSource(DownloadLimit);
        using (var response = await _http.GetAsync(release.Installer, HttpCompletionOption.ResponseHeadersRead, limit.Token))
        {
            response.EnsureSuccessStatusCode();
            using var file = File.Create(partial);
            await response.Content.CopyToAsync(file, limit.Token);
        }

        bool signed;
        using (var file = File.OpenRead(partial)) signed = ReleaseFeed.IsSigned(file, signature, PublicKey);
        // The signature covers the file but not the tag, so an old installer must not pass for a newer one.
        if (!signed || FileVersionInfo.GetVersionInfo(partial).ProductVersion?.Split('+')[0] != release.Version.ToString())
        {
            File.Delete(partial);
            throw new InvalidDataException($"The download of {release.Version} is not signed by Pluck's author, so it was thrown away.");
        }

        File.Move(partial, path, overwrite: true);
        return path;
    }

    /// <summary>Starts the downloaded Setup, which replaces this copy and starts Pluck again.</summary>
    public static void Install(string installer) =>
        Process.Start(new ProcessStartInfo(installer, "--install --silent --restart") { UseShellExecute = false })?.Dispose();

    /// <summary>Old installers are of no use once Pluck is running again.</summary>
    public static void CleanUp()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The Setup that just finished may still hold its own file. The next start gets it.
        }
    }

    public void Dispose() => _http.Dispose();
}
