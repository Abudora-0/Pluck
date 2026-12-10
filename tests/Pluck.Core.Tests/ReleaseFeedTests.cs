using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pluck.Core.Updates;

namespace Pluck.Core.Tests;

public sealed class ReleaseFeedTests
{
    private static readonly Version Current = new(0, 5, 0);

    private static string Feed(string tag, params string[] assets) => JsonSerializer.Serialize(new
    {
        tag_name = tag,
        assets = assets.Select(name => new { name, browser_download_url = $"https://example.test/{name}" }),
    });

    [Fact]
    public void A_newer_release_with_a_signed_installer_is_offered()
    {
        var json = Feed("v0.6.0", "Pluck-0.6.0-win-x64.zip", "Pluck-Setup-0.6.0-win-x64.exe", "Pluck-Setup-0.6.0-win-x64.exe.sig");

        var release = ReleaseFeed.Newer(json, Current);

        Assert.Equal(new Version(0, 6, 0), release!.Version);
        Assert.EndsWith("Pluck-Setup-0.6.0-win-x64.exe", release.Installer.AbsoluteUri);
        Assert.EndsWith(".exe.sig", release.Signature.AbsoluteUri);
    }

    [Theory]
    [InlineData("v0.5.0")]
    [InlineData("v0.4.0")]
    [InlineData("nightly")]
    public void The_same_an_older_or_an_unreadable_tag_is_not_offered(string tag)
    {
        var version = tag.TrimStart('v');
        var json = Feed(tag, $"Pluck-Setup-{version}-win-x64.exe", $"Pluck-Setup-{version}-win-x64.exe.sig");

        Assert.Null(ReleaseFeed.Newer(json, Current));
    }

    [Fact]
    public void A_release_without_a_signature_is_not_offered() =>
        Assert.Null(ReleaseFeed.Newer(Feed("v0.6.0", "Pluck-Setup-0.6.0-win-x64.exe"), Current));

    [Fact]
    public void Only_the_untouched_file_signed_with_the_matching_key_passes()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var file = Encoding.UTF8.GetBytes("the installer");
        var signature = key.SignData(file, HashAlgorithmName.SHA256);
        var publicKey = key.ExportSubjectPublicKeyInfoPem();

        Assert.True(ReleaseFeed.IsSigned(new MemoryStream(file), signature, publicKey));
        Assert.False(ReleaseFeed.IsSigned(new MemoryStream(Encoding.UTF8.GetBytes("the installer!")), signature, publicKey));
        Assert.False(ReleaseFeed.IsSigned(new MemoryStream(file), signature, other.ExportSubjectPublicKeyInfoPem()));
        Assert.False(ReleaseFeed.IsSigned(new MemoryStream(file), [1, 2, 3], publicKey));
    }
}
