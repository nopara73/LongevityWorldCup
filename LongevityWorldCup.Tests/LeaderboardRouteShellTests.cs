using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(HttpTestCollections.ReadOnly)]
public sealed class LeaderboardRouteShellTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/flag/hungary", "fi fi-hu lwc-flag-icon")]
    [InlineData("/league/amateur", "fas fa-user-graduate filter-icon")]
    [InlineData("/league/bortz", null)]
    public async Task CanonicalLeaderboardRoute_RendersFullLeaderboardShell(string path, string? emblem)
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var main = emblem is null ? "<main data-leaderboard-page=\"full\">" : "<main data-leaderboard-page=\"full\" data-league>";
        var mark = emblem is null ? "<span class=\"league-emblem\" aria-hidden=\"true\" hidden></span>" : $"class=\"{emblem} league-emblem-mark\"";
        Assert.Contains(main, html, StringComparison.Ordinal);
        Assert.Contains(mark, html, StringComparison.Ordinal);
        Assert.Contains("<h1 id=\"leaderboardTitle\" class=\"lwc-share-host\">", html, StringComparison.Ordinal);
        Assert.Contains("LoadLeaderboard(false, Infinity);", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"viewAllAthletesBtn\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AthleteRoute_KeepsHomepageShellForSharedProfileDialog()
    {
        using var client = sharedFactory.CreateClient();

        var html = await client.GetStringAsync("/athlete/ron-lugbill");

        Assert.Contains("id=\"viewAllAthletesBtn\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<main data-leaderboard-page=\"full\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/athlete/michael-lustgarten?guessmyage=1")]
    [InlineData("/athlete/michael-lustgarten?guessmyage=1&guessmyage=0")]
    public async Task GuessLinks_DoNotPrepopulateProfileAnswers(string path)
    {
        using var client = sharedFactory.CreateClient();
        var html = await client.GetStringAsync(path);
        Assert.Contains("data-server-rendered-loading=\"true\"", html);
        Assert.Contains("<h2 id=\"athleteName\">Loading...</h2>", html);
        foreach (var id in new[] { "chronologicalAge", "lowestPhenoAge", "lowestBortzAge", "paceOfAging", "bortzPaceOfAging" })
            Assert.Matches($"<span\\b[^>]*\\bid=\"{id}\"[^>]*>\\s*</span>", html);
        Assert.DoesNotContain("data-server-rendered-profile=", html);
    }
}
