using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Business.IndexNow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class IndexNowContentTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 9, 16, 0, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "IndexNowContentTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ARescanSeesScheduledResultsAndFileCorrectionsWithoutChangingThePublishedRoster()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "athletes", "alpha")).FullName;
        var proof = Path.Combine(folder, "proof_1.webp");
        File.WriteAllText(proof, "proof");
        var page = Path.Combine(_root, "index.html");
        var clock = new SummaryClock();
        using var factory = CreateCatalogFactory(clock);
        var events = factory.Services.GetRequiredService<EventDataService>();
        events.CreateNewRankEvents([("alpha", clock.GetUtcNow().UtcDateTime.AddMinutes(1), 2, null)]);
        var scan = factory.Services.GetRequiredService<IndexNowContentSnapshot>();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var roster = athletes.GetPublicLeaderboard();
        var profile = Url("/athlete/alpha");

        var before = scan.Build(default);
        Assert.Equal(before, scan.Build(default));
        Assert.False(roster.Source[0]!.AsObject().ContainsKey("IndexNowProofHash"));
        clock.Advance(TimeSpan.FromMinutes(1));
        var published = scan.Build(default);
        Assert.NotEqual(before[profile], published[profile]);
        Assert.NotEqual(before[Url("/")], published[Url("/")]);

        var written = File.GetLastWriteTimeUtc(page);
        File.WriteAllText(page, "<p>Later</p>");
        File.SetLastWriteTimeUtc(page, written);
        var edited = scan.Build(default);
        Assert.NotEqual(published[profile], edited[profile]);
        Assert.NotEqual(published[Url("/")], edited[Url("/")]);

        File.WriteAllText(proof, "corrected proof");
        var corrected = scan.Build(default);
        Assert.NotEqual(edited[profile], corrected[profile]);
        Assert.Equal(edited[Url("/")], corrected[Url("/")]);
    }

    [Fact]
    public void FirstScanAfterAnExternalCorrectionUpdatesBothTheArticleAndTheHomepage()
    {
        var clock = new SummaryClock();
        using var factory = CreateCatalogFactory(clock);
        var events = factory.Services.GetRequiredService<EventDataService>();
        var id = events.CreateCustomEvent("Profile news", "First edition");
        var article = Url(HighlightArticle.PathFor(events.PublicFeed.SlugsById[id]));
        var scan = factory.Services.GetRequiredService<IndexNowContentSnapshot>();
        var initial = scan.Build(default);

        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "UPDATE Events SET Text = @text WHERE Id = @id;";
            command.Parameters.AddWithValue("@text", "Profile news\n\nCorrected edition");
            command.Parameters.AddWithValue("@id", id);
            Assert.Equal(1, command.ExecuteNonQuery());
        });
        var corrected = scan.Build(default);

        Assert.NotEqual(initial[Url("/")], corrected[Url("/")]);
        Assert.NotEqual(initial[article], corrected[article]);
        Assert.Equal(corrected, scan.Build(default));
    }

    private TestWebApplicationFactory CreateCatalogFactory(SummaryClock clock)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "athletes", "alpha")).FullName;
        File.WriteAllText(Path.Combine(folder, "athlete.json"), Athletes()[0]!.ToJsonString());
        File.WriteAllText(Path.Combine(_root, "index.html"), "<p>First</p>");
        return new TestWebApplicationFactory(builder =>
        {
            builder.UseWebRoot(_root);
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock));
        });
    }

    [Fact]
    public void PublishedProfileOnlyEventsDoNotNotifySharedAnnouncements()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        foreach (var type in new[] { EventType.TestResultAccepted, EventType.SeasonFinalResult })
        {
            var after = Build(athletes, [new("accepted", type, "slug[alpha] published a result", Now, 5, true)]);
            Assert.NotEqual(before[Url("/athlete/alpha")], after[Url("/athlete/alpha")]);
            Assert.Equal(before[Url("/athlete/beta")], after[Url("/athlete/beta")]);
            Assert.Equal(before[Url("/")], after[Url("/")]);
            Assert.Equal(before[Url("/events")], after[Url("/events")]);
        }
    }

    [Fact]
    public void UnpublishedFutureAndSocialOnlyEventsDoNotAffectPublicContent()
    {
        var athletes = Athletes();
        Assert.Equal(Build(athletes), Build(athletes,
        [
            new("hidden", EventType.CustomEvent, "unpublished", Now, 5, false),
            new("future", EventType.CustomEvent, "scheduled", Now.AddDays(1), 5, true)
        ]));
    }

    [Fact]
    public void RankEventsAffectPreviousAthletesAndKeepStableOrderOnProfiles()
    {
        var athletes = Athletes();
        var overtaken = new EventItem("z", EventType.NewRank, "slug[alpha] rank[42] prev[beta]", Now, 5, true);
        var tied = new EventItem("a", EventType.NewRank, "slug[alpha] rank[41] prevs[beta,alpha]", Now, 5, true);
        var profiles = new[] { Url("/athlete/alpha"), Url("/athlete/beta") };

        var first = Build(athletes, [overtaken]);
        var both = Build(athletes, [overtaken, tied]);
        Assert.Equal(profiles, Changed(Build(athletes), first));
        Assert.Equal(profiles, Changed(first, both));
        Assert.Equal(both, Build(athletes, [tied, overtaken]));
    }

    [Fact]
    public void SharedHighlightUpdatesOnlyItsDestinations()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        var after = Build(athletes, [new("public", EventType.BiologicalAgeImproved, "slug[alpha] improved", Now, 5, true)]);
        Assert.NotEqual(before[Url("/")], after[Url("/")]);
        Assert.NotEqual(before[Url("/events")], after[Url("/events")]);
        Assert.NotEqual(before[Url("/athlete/alpha")], after[Url("/athlete/alpha")]);
        Assert.Equal(before[Url("/leaderboard")], after[Url("/leaderboard")]);
        Assert.Equal(before[Url("/about")], after[Url("/about")]);
    }

    [Theory]
    [InlineData(EventType.BadgeAward, "slug[alpha] badge[Perfect application] place[1] cat[Global]")]
    [InlineData(EventType.NewRank, "slug[alpha] rank[42]")]
    public void EventsExcludedByMainFeedOnlyInvalidateTheProfile(EventType type, string text)
    {
        var athletes = Athletes();
        var before = Build(athletes);
        var after = Build(athletes, [new("profile", type, text, Now, 5, true)]);
        Assert.Equal([Url("/athlete/alpha")], Changed(before, after));
    }

    [Fact]
    public void BiographyChangesDoNotInvalidateOtherAthletesOrRankings()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        athletes[0]!["Why"] = "Updated public biography";
        var after = Build(athletes);
        Assert.Equal([Url("/athlete/alpha")], Changed(before, after));
    }

    [Fact]
    public void MembershipChangesNotifyOldAndNewFlagAndLeaguePages()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        athletes[0]!["Flag"] = "United States";
        athletes[0]!["Division"] = "Women's";
        var after = Build(athletes);
        Assert.Contains(Url("/flag/hungary"), before.Keys);
        Assert.DoesNotContain(Url("/flag/hungary"), after.Keys);
        Assert.Contains(Url("/league/mens"), Changed(before, after));
        Assert.Contains(Url("/league/womens"), Changed(before, after));
        Assert.Contains(Url("/flag/united-states"), Changed(before, after));
        Assert.Equal(before[Url("/about")], after[Url("/about")]);
    }

    [Fact]
    public void PrivateFieldsTimestampChangesAndResultReorderingDoNotCauseNotifications()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        athletes[0]!["PrivateEmail"] = "do-not-publish@example.com";
        athletes[0]!["MediaContact"] = "another-private-address@example.com";
        athletes[0]!["GeneratedAt"] = "2099-01-01";
        athletes[0]!["Proofs"] = new JsonArray("/athletes/alpha/proof_1.webp?v=99999");
        var biomarkers = athletes[0]!["Biomarkers"]!.AsArray();
        athletes[0]!["Biomarkers"] = new JsonArray(biomarkers.Reverse().Select(node => node!.DeepClone()).ToArray());
        Assert.Equal(before, Build(athletes));
    }

    [Fact]
    public void ResultCorrectionsAndProfilePhotosChangeTheProfile()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        athletes[0]!["Biomarkers"]![0]!["AlbGL"] = 45;
        Assert.NotEqual(before[Url("/athlete/alpha")], Build(athletes)[Url("/athlete/alpha")]);
        athletes = Athletes();
        athletes[0]!["ProfileImageId"] = "new-content-hash";
        var after = Build(athletes);
        Assert.NotEqual(before[Url("/athlete/alpha")], after[Url("/athlete/alpha")]);
        Assert.NotEqual(before[Url("/flag/hungary")], after[Url("/flag/hungary")]);
        Assert.Equal(before[Url("/flag/united-states")], after[Url("/flag/united-states")]);
    }

    [Fact]
    public void CrowdCountTiebreakChangesNotifyBothProfilesAndCrowdLeagueWithinSameCountBucket()
    {
        var athletes = Athletes();
        // Match the hydrated runtime snapshot's double-valued median.
        athletes[0]!["CrowdAge"] = 30d;
        athletes[1]!["CrowdAge"] = 30d;
        athletes[0]!["CrowdCount"] = 101;
        athletes[1]!["CrowdCount"] = 102;
        var before = Build(athletes);
        athletes[0]!["CrowdCount"] = 103;
        var after = Build(athletes);
        Assert.NotEqual(before[Url("/league/crowd")], after[Url("/league/crowd")]);
        Assert.NotEqual(before[Url("/athlete/alpha")], after[Url("/athlete/alpha")]);
        Assert.NotEqual(before[Url("/athlete/beta")], after[Url("/athlete/beta")]);
        Assert.Equal(before[Url("/leaderboard")], after[Url("/leaderboard")]);
        Assert.Equal(before[Url("/flag/hungary")], after[Url("/flag/hungary")]);
    }

    [Fact]
    public void RemovedAthleteAndFlagDisappearFromCurrentEligibleCatalog()
    {
        var athletes = Athletes();
        var before = Build(athletes);
        athletes.RemoveAt(0);
        var after = Build(athletes);
        Assert.Contains(Url("/athlete/alpha"), before.Keys);
        Assert.DoesNotContain(Url("/athlete/alpha"), after.Keys);
        Assert.DoesNotContain(Url("/flag/hungary"), after.Keys);
        Assert.All(after.Keys, url => Assert.True(IndexNowContentSnapshot.IsCanonicalUrl(url)));
    }

    [Fact]
    public void DeployedPageAndNestedPartialHashesIgnoreTimestampsAndUnrelatedFiles()
    {
        Directory.CreateDirectory(Path.Combine(_root, "misc-pages"));
        Directory.CreateDirectory(Path.Combine(_root, "partials"));
        File.WriteAllText(Path.Combine(_root, "misc-pages", "about.html"), "<body><!--ABOUT-CONTENT--></body>");
        File.WriteAllText(Path.Combine(_root, "partials", "about-content.html"), "About LWC");
        File.WriteAllText(Path.Combine(_root, "index.html"), "Home");
        var manifest = Path.Combine(_root, "manifest.txt");
        File.WriteAllText(manifest, "html|HtmlInjectionMiddleware.cs|same-code\nchallenge|Challenge.cs|old-code");
        var pages = new IndexNowPageContent(new IndexNowTests.TestEnvironment(_root), manifest);
        var before = pages.Build(["/", "/about"], default);
        File.SetLastWriteTimeUtc(Path.Combine(_root, "index.html"), DateTime.UtcNow.AddDays(1));
        File.WriteAllText(Path.Combine(_root, "unrelated.css"), "not a public document change");
        File.WriteAllText(manifest, "html|HtmlInjectionMiddleware.cs|same-code\nchallenge|Challenge.cs|new-code");
        Assert.Equal(before, pages.Build(["/", "/about"], default));
        File.WriteAllText(Path.Combine(_root, "partials", "about-content.html"), "Updated mission");
        var after = pages.Build(["/", "/about"], default);
        Assert.Equal(before["/"], after["/"]);
        Assert.NotEqual(before["/about"], after["/about"]);
        File.WriteAllText(manifest, "html|HtmlInjectionMiddleware.cs|changed-rendering");
        Assert.NotEqual(after["/"], pages.Build(["/"], default)["/"]);
    }

    [Fact]
    public void SharedPartialAddedBetweenScansChangesEveryDependentPage()
    {
        var partials = Directory.CreateDirectory(Path.Combine(_root, "partials"));
        File.WriteAllText(Path.Combine(_root, "index.html"), "<!--SHARED-->");
        var manifest = Path.Combine(_root, "manifest.txt");
        File.WriteAllText(manifest, "html|renderer|same-code");
        var pages = new IndexNowPageContent(new IndexNowTests.TestEnvironment(_root), manifest);
        string[] paths = ["/athlete/alpha", "/athlete/beta"];
        var before = pages.Build(paths, default);

        File.WriteAllText(Path.Combine(partials.FullName, "shared.html"), "New section");
        var after = pages.Build(paths, default);
        Assert.All(paths, path => Assert.NotEqual(before[path], after[path]));
        Assert.Equal(after[paths[0]], after[paths[1]]);
    }

    [Fact]
    public void ProofHashUsesBytesInsteadOfCacheVersionAndRejectsArbitraryPaths()
    {
        Directory.CreateDirectory(Path.Combine(_root, "athletes", "alpha"));
        var path = Path.Combine(_root, "athletes", "alpha", "proof_1.webp");
        File.WriteAllText(path, "original bytes");
        var pages = new IndexNowPageContent(new IndexNowTests.TestEnvironment(_root));
        var before = pages.HashProofs(new JsonArray("/athletes/alpha/proof_1.webp?v=1"));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(1));
        Assert.Equal(before, pages.HashProofs(new JsonArray("/athletes/alpha/proof_1.webp?v=2")));
        File.WriteAllText(path, "corrected bytes");
        var proof = new JsonArray("/athletes/alpha/proof_1.webp?v=3");
        var corrected = pages.HashProofs(proof);
        Assert.NotEqual(before, corrected);
        var modified = File.GetLastWriteTimeUtc(path);
        File.Delete(path);
        Assert.Equal(pages.HashProofs([]), pages.HashProofs(proof));
        File.WriteAllText(path, "different bytes");
        File.SetLastWriteTimeUtc(path, modified);
        Assert.NotEqual(corrected, pages.HashProofs(proof));
        Assert.Equal(pages.HashProofs([]), pages.HashProofs(new JsonArray("https://evil.example/proof", "/athletes/../config.json")));
    }

    [Fact]
    public void FreshnessTracksEveryPublicCrowdGuessWithoutChangingNotificationThresholds()
    {
        var athletes = Athletes();
        athletes[0]!["CrowdAge"] = 30d;
        athletes[0]!["CrowdCount"] = 101;
        var notifications = Build(athletes);
        var freshness = Build(athletes, trackEveryPublicChange: true);
        athletes[0]!["CrowdCount"] = 102;
        Assert.Equal(notifications, Build(athletes));
        var changed = Build(athletes, trackEveryPublicChange: true);
        foreach (var path in new[] { "/", "/leaderboard", "/league/crowd", "/athlete/alpha" })
            Assert.NotEqual(freshness[Url(path)], changed[Url(path)]);
        Assert.Equal(freshness[Url("/about")], changed[Url("/about")]);
        Assert.Equal(freshness[Url("/athlete/beta")], changed[Url("/athlete/beta")]);
    }

    private static Dictionary<string, string> Build(JsonArray athletes, IReadOnlyList<EventItem>? events = null, bool trackEveryPublicChange = false)
    {
        var ranked = new JsonArray(athletes.OfType<JsonObject>().Select(a => (JsonNode)new JsonObject
        {
            ["AthleteSlug"] = a["AthleteSlug"]!.DeepClone(), ["Name"] = a["Name"]!.DeepClone(),
            ["ChronologicalAge"] = 40, ["LowestPhenoAge"] = 30, ["AgeDifference"] = -10
        }).ToArray());
        var leaderboard = LeaderboardSnapshotBuilder.Build(ranked, athletes);
        var paths = SitemapService.StaticRoutes.Select(r => r.Path).Concat(SitemapService.PublicLeaguePaths)
            .Concat(leaderboard.Rows.Select(r => r.AthletePath))
            .Concat(FlagRouteCatalog.BuildRoutes(leaderboard.Rows.Select(r => r.Flag)).Select(f => f.Path));
        return IndexNowContentSnapshot.Build(athletes, leaderboard, events ?? [], paths.ToDictionary(p => p, _ => "template"), null, Now, trackEveryPublicChange).ToDictionary();
    }

    private static JsonArray Athletes() => JsonNode.Parse("""
        [
          {"AthleteSlug":"alpha","Name":"Alpha","DateOfBirth":{"Year":1986,"Month":1,"Day":1},
           "Division":"Men's","Flag":"Hungary","Why":"Longevity","ProfileImageId":"portrait-a",
           "Proofs":["/athletes/alpha/proof_1.webp?v=1"],"MediaContact":"private@example.com",
           "Biomarkers":[{"Date":"2025-01-01","AlbGL":42},{"Date":"2025-02-01","AlbGL":43}]},
          {"AthleteSlug":"beta","Name":"Beta","DateOfBirth":{"Year":1986,"Month":1,"Day":1},
           "Division":"Women's","Flag":"United States","Why":"Health","ProfileImageId":"portrait-b","Biomarkers":[]}
        ]
        """)!.AsArray();

    private static string Url(string path) => IndexNowContentSnapshot.SiteBaseUrl + path;
    private static string[] Changed(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) =>
        after.Keys.Where(url => !before.TryGetValue(url, out var hash) || after[url] != hash).Order(StringComparer.Ordinal).ToArray();

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
