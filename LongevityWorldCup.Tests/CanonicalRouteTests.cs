using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(HttpTestCollections.ReadOnly)]
public sealed class CanonicalRouteTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/play", "/play")]
    [InlineData("/join", "/join")]
    [InlineData("/select-athlete", "/select-athlete")]
    [InlineData("/dashboard", "/dashboard")]
    public async Task PlayFlowRoutes_ServeSharedShellWithoutRedirect(string path, string canonicalPath)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Contains("id=\"playStartPanel\"", html);
        Assert.Contains("id=\"joinTrackPanel\"", html);
        Assert.Contains("id=\"athleteSelectionPanel\"", html);
        Assert.Contains("id=\"athleteDashboardPanel\"", html);
        Assert.Contains($"<link rel=\"canonical\" href=\"https://longevityworldcup.com{canonicalPath}\" />", html);
        Assert.DoesNotContain("character-selection-main", html);
        Assert.DoesNotContain("character-dashboard-main", html);
    }
}
