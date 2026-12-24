using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class NestedImageVersionsTests(TestWebApplicationFactory app) : IClassFixture<TestWebApplicationFactory>
{
    [Theory]
    [InlineData("ICONS_CSS", "/assets/flags/liberland.webp")]
    [InlineData("FLAG_ICONS_CSS", "/vendor/flag-icons/flags/4x3/hu.svg")]
    [InlineData("SITE_WEBMANIFEST", "/assets/favicon-192x192.png")]
    [InlineData("SITE_DARK_WEBMANIFEST", "/assets/favicon-dark-192x192.png")]
    public async Task ContainerAndImagesUseTheirOwnContentHashes(string token, string sample)
    {
        using var client = app.CreateClient();
        var versions = app.Services.GetRequiredService<AssetVersionProvider>();
        var url = HtmlAssetPlaceholders.Replace("{{ASSET_" + token + "}}", versions.AppendVersion);
        var bytes = await client.GetByteArrayAsync(url);
        Assert.EndsWith("?v=" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..16], url);
        var content = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Contains(versions.AppendVersion(sample), content);

        var root = app.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var references = Regex.Matches(content, """(?:url\(["']?|"src"\s*:\s*")(?<path>[^"'?)]+)(?<version>\?[^"')\s]+)?""");
        Assert.NotEmpty(references);
        foreach (Match match in references)
        {
            var path = match.Groups["path"].Value;
            Assert.StartsWith("/", path);
            var hash = SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(root, path.TrimStart('/'))));
            Assert.Equal("?v=" + Convert.ToHexStringLower(hash)[..16], match.Groups["version"].Value);
        }
    }

    [Fact]
    public async Task EditProfileUsesVersionedImagesForBothBackgroundFormats()
    {
        using var client = app.CreateClient();
        var html = await client.GetStringAsync("/edit-profile");
        foreach (var extension in new[] { "jpg", "webp" })
        {
            var path = "/assets/content-images/apply-reveal." + extension;
            var hash = SHA256.HashData(await client.GetByteArrayAsync(path));
            Assert.Contains(path + "?v=" + Convert.ToHexStringLower(hash)[..16], html);
            Assert.DoesNotContain(path + "\"", html);
        }
    }
}
