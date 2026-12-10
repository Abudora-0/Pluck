using System.Security.Cryptography;
using System.Text.Json;

namespace Pluck.Core.Updates;

public sealed record Release(Version Version, Uri Installer, Uri Signature);

/// <summary>Reads what GitHub says about the latest release, and decides whether a download can be trusted.</summary>
public static class ReleaseFeed
{
    /// <summary>The release, when it is newer than <paramref name="current"/> and has a signed installer. Otherwise null.</summary>
    public static Release? Newer(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var version) || version <= current) return null;

        var name = $"Pluck-Setup-{version}-win-x64.exe";
        var assets = root.GetProperty("assets").EnumerateArray().ToDictionary(
            a => a.GetProperty("name").GetString() ?? "",
            a => a.GetProperty("browser_download_url").GetString() ?? "",
            StringComparer.OrdinalIgnoreCase);
        if (!assets.TryGetValue(name, out var installer) || !assets.TryGetValue(name + ".sig", out var signature))
            return null;
        return new Release(version, new Uri(installer), new Uri(signature));
    }

    public static bool IsSigned(Stream file, byte[] signature, string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        return key.VerifyData(file, signature, HashAlgorithmName.SHA256);
    }
}
