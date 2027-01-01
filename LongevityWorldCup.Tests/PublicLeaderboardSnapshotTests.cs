using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class PublicLeaderboardSnapshotTests
{
    private static readonly DateTime Today = new(2026, 9, 16, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CrowdView_UsesEligibilityTieBreakersAndPrecision()
    {
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(
            Athlete("older", 1970, -10, 120),
            Athlete("younger", 1980, -10.049, 100),
            Athlete("not_eligible", 1960, -30, 99),
            Athlete("more_guesses", 1990, -10, 140)), Today);
        var selection = snapshot.Select("/league/crowd", QueryCollection.Empty);
        Assert.Equal(["younger", "more_guesses", "older"], selection.Snapshot.Rows.Select(r => r.Slug));
        Assert.Equal([1, 2, 3], selection.Snapshot.Rows.Select(r => r.Rank));
        Assert.All(selection.Snapshot.Rows, row => Assert.Equal(2, row.MetricDecimals));
    }

    [Fact]
    public void FilteredFlag_RecognizesAliases_AndQueryOverridesTheRoute()
    {
        var first = Athlete("first", 1970);
        first["Flag"] = "USA";
        var second = Athlete("second", 1980);
        second["Flag"] = "United States";
        var third = Athlete("third", 1990);
        third["Flag"] = "Hungary";
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(first, second, third, Athlete("unflagged", 1995)), Today);
        var team = snapshot.Select("/flag/united-states", QueryCollection.Empty).Snapshot.Rows;
        Assert.Equal(2, team.Count);
        foreach (var row in team)
            Assert.Equal(row.Rank, snapshot.ProfileRanksFor(row.Slug).Flag?.Rank);
        Assert.Null(snapshot.ProfileRanksFor("unflagged").Flag);
        var selected = snapshot.Select("/flag/united-states", QueryString.Create("filters", "hungary").ToQuery());
        Assert.Equal("third", Assert.Single(selected.Snapshot.Rows).Slug);
        Assert.Equal(1, selected.Snapshot.Rows[0].Rank);

        var combined = snapshot.Select("/leaderboard", QueryString.Create("filters", "USA,United States,Magyarország,---").ToQuery());
        Assert.Equal(["Hungary", "United States"], combined.Filters);
        Assert.Equal("2 Flags", combined.RailTitle);
        Assert.Equal(["first", "second", "third"], combined.Snapshot.Rows.Select(row => row.Slug).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(35.25, 1, "35.3")]
    [InlineData(-35.25, 1, "-35.3")]
    [InlineData(1.15, 1, "1.1")]
    [InlineData(1.005, 2, "1.00")]
    [InlineData(-0.01, 1, "-0.0")]
    [InlineData(0, 2, "0.00")]
    public void Metrics_MatchJavascriptToFixed(double value, int decimals, string expected) =>
        Assert.Equal(expected, PublicHtmlFormat.Fixed(value, decimals));

    [Theory]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.NaN)]
    public void UnavailableMetricsHaveNoSign(double value) =>
        Assert.Equal("", PublicHtmlFormat.Signed(value));

    [Fact]
    public void Profile_EncodesAthleteText_WithoutPublishingSourceData()
    {
        var source = Athlete("example", 1980);
        source["DisplayName"] = "<script>alert('name')</script>";
        source["Why"] = "<img src=x onerror=alert('bio')>";
        source["MediaContact"] = "private@example.com";
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(source), Today);
        const string template = "<div id=\"detailsModal\" class=\"modal\"><div class=\"modal-content\"><h2 id=\"athleteName\"></h2><p id=\"athleteBio\"></p></div></div>";
        var html = PublicProfileHtmlRenderer.Render(template, snapshot, snapshot.Athletes[0], Today);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("&lt;img", html);
        Assert.Contains("</h2>", html);
        Assert.Contains("</p>", html);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("private@example.com", html);
        Assert.DoesNotContain("DateOfBirth", html);
    }

    [Fact]
    public void ArchivedProfile_OnlyAddsRulingLinksToTheTemplate()
    {
        var profile = Athlete("example", 1980);
        profile["DisplayName"] = "Example data-ruling-link";
        profile["Disqualification"] = new JsonObject { ["Ruling"] = "/ruling", ["Evidence"] = "/evidence" };
        const string template = """
            <img id="modalProfilePic" src="" alt="">
            <a data-ruling-link></a><a data-ruling-link></a>
            """;

        var html = PublicProfileHtmlRenderer.RenderArchive(template, new PublicLeaderboardSnapshot([], Today), profile, Today);

        Assert.Contains("alt=\"Example data-ruling-link Profile Picture\"", html);
        Assert.Contains("""<a data-ruling-link href="/ruling"></a><a data-ruling-link href="/ruling"></a>""", html);
    }

    [Theory]
    [InlineData("\"Already quoted\"", true)]
    [InlineData("  “Already quoted”", true)]
    [InlineData("\n'Already quoted'", true)]
    [InlineData("«Already quoted»", true)]
    [InlineData("「Already quoted」", true)]
    [InlineData("A longer healthy life", false)]
    [InlineData("I'm here for my family", false)]
    [InlineData("", false)]
    public void Profile_IdentifiesLeadingQuotesWithoutChangingTheAthletesText(string why, bool quoted)
    {
        var source = Athlete("example", 1980);
        source["Why"] = why;
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(source), Today);
        const string template = "<p id=\"athleteBio\"></p>";
        var html = PublicProfileHtmlRenderer.Render(template, snapshot, snapshot.Athletes[0], Today);
        Assert.Equal(quoted, html.Contains("data-leading-quote", StringComparison.Ordinal));
        Assert.Contains(System.Net.WebUtility.HtmlEncode(why), html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n\u00a0\u0085\u2003")]
    [InlineData("  Santé & 家族 — let's live!\nSecond line <script>alert('x')</script>  ")]
    public void Profile_HidesOnlyAbsentWhyAndPreservesEncodedSource(string? why)
    {
        var source = Athlete("example", 1980);
        if (why is not null) source["Why"] = why;
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(source), Today);
        var html = PublicProfileHtmlRenderer.Render("<p id=\"athleteBio\"></p>", snapshot, snapshot.Athletes[0], Today);
        var attributes = string.IsNullOrWhiteSpace(why) ? " hidden" : "";
        Assert.Equal($"<p id=\"athleteBio\"{attributes}>{System.Net.WebUtility.HtmlEncode(why ?? "")}</p>", html);
    }

    [Theory]
    [InlineData(1499, null)]
    [InlineData(1518, "/league/16th-century")]
    [InlineData(1592, "/league/16th-century")]
    [InlineData(1980, "/league/gen-x")]
    public void Profile_ShowsGenerationStandingOnlyForAResolvedCohort(int birthYear, string? leaguePath)
    {
        var snapshot = new PublicLeaderboardSnapshot(new JsonArray(Athlete("example", birthYear)), Today);
        const string template = """
            <tr role="row" id="athleteGenerationContainer" hidden><template data-profile-inactive>
                <th>Generation:</th><td><span id="athleteGeneration"></span></td>
            </template></tr>
            """;
        var html = PublicProfileHtmlRenderer.Render(template, snapshot, snapshot.Athletes[0], Today);

        if (leaguePath is null)
        {
            Assert.Contains("id=\"athleteGenerationContainer\" hidden><template data-profile-inactive>", html);
            Assert.DoesNotContain("class=\"league-link\"", html);
        }
        else
        {
            Assert.DoesNotContain(" hidden", html);
            // The standing opens its board at the athlete's own row; a lone athlete is first.
            Assert.Contains($"href=\"{leaguePath}#rank-1\"", html);
        }
    }

    private static JsonObject Athlete(string slug, int year, double crowdReduction = -10, int count = 100) => new()
    {
        ["AthleteSlug"] = slug,
        ["Name"] = slug,
        ["DateOfBirth"] = new JsonObject { ["Year"] = year, ["Month"] = 1, ["Day"] = 1 },
        ["Division"] = "Open",
        ["CrowdAge"] = (Today - new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays / 365.2425 + crowdReduction,
        ["CrowdCount"] = count
    };
}

internal static class TestQueryStringExtensions
{
    internal static IQueryCollection ToQuery(this QueryString query) => new QueryCollection(
        Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query.Value));
}
