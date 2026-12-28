using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class NestedScriptVersionsTests(TestWebApplicationFactory factory)
{
    [Theory]
    [InlineData("/events", "web-push-worker.js", "/js/web-push-sync.js")]
    [InlineData("/plugin/censor", "proof-censor.js", "./proof-helpers.js")]
    [InlineData("/apply", "proof-helpers.js", "./athlete-status.js")]
    [InlineData("/apply", "proof-helpers.js", "./pdf.min.js")]
    [InlineData("/proofs", "proof-helpers.js", "./pdf.worker.min.js")]
    public async Task ScriptAndImportEachUseTheirOwnContentHash(string page, string script, string dependency)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(page);
        var path = "/js/" + script;
        var bytes = await client.GetByteArrayAsync(path);
        var hash = SHA256.HashData(bytes);
        var version = page == "/plugin/censor" ? WebEncoders.Base64UrlEncode(hash) : Convert.ToHexStringLower(hash)[..16];
        var url = $"{path}?v={version}";
        Assert.Contains(page switch
        {
            "/events" => $"data-worker-url=\"{url}\"",
            "/plugin/censor" => $"src=\"{url}\"",
            _ => $"import(`{url}`)"
        }, html);

        var source = System.Text.Encoding.UTF8.GetString(bytes);
        var imported = await client.GetByteArrayAsync("/js/" + Path.GetFileName(dependency));
        var expected = Convert.ToHexStringLower(SHA256.HashData(imported))[..16];
        Assert.Contains($"'{dependency}?v={expected}'", source);
        Assert.DoesNotContain($"'{dependency}'", source);
    }

    [Theory]
    [InlineData("/plugin/censor", "/css/aesthetic-system.css")]
    public async Task PluginStylesUseTheirContentHash(string page, string path)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(page);
        var css = await client.GetByteArrayAsync(path);
        var hash = WebEncoders.Base64UrlEncode(SHA256.HashData(css));
        Assert.Contains($"href=\"{path}?v={hash}\"", html);
        Assert.DoesNotContain($"href=\"{path}\"", html);
    }

    // Support and terms are static site pages; their asset tokens carry the site's content version.
    [Theory]
    [InlineData("/plugin/support", "/css/landing-page.css")]
    [InlineData("/plugin/terms", "/css/landing-page.css")]
    public async Task StaticPluginStylesUseTheirContentHash(string page, string path)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(page);
        var css = await client.GetByteArrayAsync(path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(css))[..16];
        Assert.Contains($"href=\"{path}?v={hash}\"", html);
        Assert.DoesNotContain($"href=\"{path}\"", html);
    }
}
