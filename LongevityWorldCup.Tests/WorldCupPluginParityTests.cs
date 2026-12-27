using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LongevityWorldCup.Tests.WorldCupPluginTests;

namespace LongevityWorldCup.Tests;

public sealed class WorldCupPluginParityTests
{
    private static Task<JsonArray?> Public(HttpClient client, string path) => client.GetFromJsonAsync<JsonArray>(path);
    private static async Task<JsonNode> Read(HttpClient client, string tool, object args) => Data(await Call(client, tool, args));
    private static IEnumerable<JsonNode> Rows(JsonNode data) => data["rows"]!.AsArray().OfType<JsonNode>();
    private static string Slug(JsonNode row) => row["slug"]!.ToString().Replace('-', '_');

    [Fact]
    public async Task PublicOperationsHaveAnExplicitPluginPathAndNoPersonalInputs()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var paths = (await client.GetFromJsonAsync<JsonObject>("/swagger/v1/swagger.json"))!["paths"]!.AsObject();
        // A new public operation needs a coverage decision. The two lab POSTs run
        // locally through the packaged script or the zero-argument calculator.
        var map = new Dictionary<string, string>
        {
            ["get /api/data/flags"] = "list_flags",
            ["get /api/data/divisions"] = "list_divisions",
            ["get /api/data/athletes"] = "list_athletes",
            ["get /api/events"] = "list_events",
            ["post /api/data/pheno-age"] = "open_calculator",
            ["post /api/data/bortz-age"] = "open_calculator",
            ["post /api/data/hypothetical-rank"] = "preview_rank"
        };
        var actual = paths.SelectMany(path => path.Value!.AsObject()
            .Where(p => p.Key is "get" or "post" or "put" or "patch" or "delete")
            .Select(p => p.Key + " " + path.Key));
        Assert.Equal(map.Keys.Order(), actual.Order());
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray()
            .ToDictionary(t => t!["name"]!.ToString(), t => t!["inputSchema"]!["properties"]!.AsObject());
        foreach (var tool in map.Values) Assert.Contains(tool, tools.Keys);
        Assert.Empty(tools["open_calculator"]);
        Assert.DoesNotContain("censor_proof", tools.Keys);
        Assert.Empty(tools["get_proof_redaction_guide"]);
        var privacy = await Read(client, "get_proof_redaction_guide", new { });
        Assert.True(JsonNode.DeepEquals(privacy, await Read(client, "censor_proof", new { })));
        Assert.Equal("https://longevityworldcup.com/plugin/censor", privacy["source"]!.ToString());
        Assert.Contains("December 31", privacy["rules"]!["identity"]!.ToString());
        Assert.Contains("QR codes", privacy["rules"]!["hide"]!.ToString());
        foreach (var name in new[] { "get_proof_redaction_guide", "censor_proof" })
        {
            var rejected = await Call(client, name, new { file = "synthetic-private-input" });
            Assert.True(rejected["isError"]!.GetValue<bool>());
            Assert.DoesNotContain("synthetic-private-input", rejected.ToString());
        }
        Assert.Equal(["clock", "difference"], tools["preview_rank"].Select(p => p.Key).Order());
        Assert.All(PluginDirectory.Sorts, key => Assert.Null(LeaderboardOrdering.Find(key)!.SourceKey));
        foreach (var input in new[] { "glucose", "age", "birthDate", "MediaContact", "Proofs", "albumin", "email" })
            Assert.DoesNotContain(input, tools.Values.SelectMany(t => t.Select(p => p.Key)));
        foreach (var name in tools.Keys)
            Assert.True((await Call(client, name, new { birthDate = "1972-03-04", albumin = 53.123 }))["isError"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("pheno", 37.25)]
    [InlineData("bortz", 39.875)]
    public async Task UniqueRankMatchesApiIncludingProjectedNeighborsWithoutRequestingABirthday(string clock, double age)
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        using var response = await client.PostAsJsonAsync("/api/data/hypothetical-rank", new
        {
            calculator = clock, chronologicalAge = 45, biologicalAge = age,
            birthYear = 1980, birthMonth = 1, birthDay = 1
        });
        response.EnsureSuccessStatusCode();
        var api = await response.Content.ReadFromJsonAsync<HypotheticalRankResult>();
        var result = await Read(client, "preview_rank", new { clock, difference = age - 45 });
        var preview = result["projection"]!.Deserialize<HypotheticalRankResult>(JsonSerializerOptions.Web)!;
        Assert.Equal(api!.Rank, preview.Rank);
        Assert.Equal(api.Category, preview.Category);
        Assert.Equal(api.FieldSize, preview.FieldSize);
        Assert.Equal(api.CurrentFieldSize, preview.CurrentFieldSize);
        Assert.Equal(api.AgeDifference, preview.AgeDifference);
        Assert.Equal(api.Nearby.Select(r => (r.Rank, r.Category, r.AgeDifference, r.IsHypothetical)),
            preview.Nearby.Select(r => (r.Rank, r.Category, r.AgeDifference, r.IsHypothetical)));
    }

    [Fact]
    public async Task ExplicitLeaguesCannotBeWidenedByFiltersAndCategoryAliasesMatchTheWebsite()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        foreach (var (view, filters) in new[] { ("amateur", "Pro"), ("womens", "Men's"), ("gen-x", "millennials") })
        {
            var error = await Call(client, "get_standings", new { view, filters });
            Assert.True(error["isError"]!.GetValue<bool>());
            Assert.Contains("conflict", error["content"]![0]!["text"]!.ToString());
        }
        var canonical = await Read(client, "get_standings", new { filters = "Women's,United States" });
        Assert.NotEmpty(Rows(canonical));
        foreach (var filters in new[] { "women,usa", "Women’s,United-States", "womens,United States" })
        {
            var board = await Read(client, "get_standings", new { filters });
            Assert.True(JsonNode.DeepEquals(canonical, board));
            var summary = await Read(client, "get_field_summary", new { filters });
            var roster = await Read(client, "list_athletes", new { filters });
            Assert.Equal(canonical["total"]!.GetValue<int>(), summary["total"]!.GetValue<int>());
            Assert.Equal(canonical["total"]!.GetValue<int>(), roster["total"]!.GetValue<int>());
        }
        var genX = await Read(client, "get_standings", new { view = "gen-x" });
        var alias = await Read(client, "get_standings", new { filters = "gen-x" });
        Assert.True(JsonNode.DeepEquals(genX["rows"], alias["rows"]));
        var mixed = await Read(client, "get_standings", new { filters = "women,men" });
        var men = await Read(client, "get_standings", new { view = "mens" });
        var women = await Read(client, "get_standings", new { view = "womens", filters = "women" });
        Assert.Equal(women["total"]!.GetValue<int>() + men["total"]!.GetValue<int>(), mixed["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task TargetsUseTheSelectedLeagueAndFullPrecisionEvenOutsideTheFirstPage()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var board = await Read(client, "get_standings", new { view = "pheno", filters = "USA", offset = 10 });
        var cutoff = board["rows"]![0]!;
        var current = board["rows"]![5]!;
        var target = await Read(client, "get_rank_target", new { view = "pheno", filters = "USA", place = 11, athlete = current["slug"]!.ToString() });
        Assert.True(JsonNode.DeepEquals(cutoff, target["cutoff"]));
        Assert.True(JsonNode.DeepEquals(current, target["current"]));
        Assert.Equal(board["source"]!.ToString(), target["source"]!.ToString());
        Assert.Equal(5, target["placesToGain"]!.GetValue<int>());
        Assert.Equal(current["score"]!.GetValue<double>() - cutoff["score"]!.GetValue<double>(), target["yearsToTie"]!.GetValue<double>());
        var leader = await Read(client, "get_rank_target", new { place = 1 });
        var inside = await Read(client, "get_rank_target", new { place = 10, athlete = leader["cutoff"]!["name"]!.ToString() });
        Assert.Equal("alreadyInside", inside["status"]!.ToString());
        Assert.Equal(0, inside["placesToGain"]!.GetValue<int>());
        Assert.Null(inside["yearsToTie"]);
        var amateur = (await Read(client, "get_standings", new { view = "amateur" }))["rows"]![0]!;
        var blocked = await Read(client, "get_rank_target", new { place = 1, athlete = amateur["slug"]!.ToString() });
        Assert.Equal("trackChangeRequired", blocked["status"]!.ToString());
        Assert.Null(blocked["yearsToTie"]);
        var improvement = await Read(client, "get_standings", new { view = "improvement", year = 2025 });
        var podium = await Read(client, "get_rank_target", new { place = 3, view = "improvement", year = 2025 });
        Assert.Equal(improvement["total"]!.GetValue<int>(), podium["total"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(improvement["rows"]!.AsArray().ElementAtOrDefault(2), podium["cutoff"]));
        var empty = await Read(client, "get_rank_target", new { place = 1, view = "16th-century" });
        Assert.Equal("unfilled", empty["status"]!.ToString());
        Assert.Null(empty["cutoff"]);
        foreach (var args in new object[] { new { place = 0 }, new { place = 1, byFlag = true },
            new { place = 1, athlete = "duncan-macleod" }, new { place = 1, view = "amateur", filters = "Pro" },
            new { place = 1, year = 2025 }, new { place = 1, difference = -8 } })
            Assert.True((await Call(client, "get_rank_target", args))["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task DirectoryAndTeamScoresMatchSelectableValuesAndWebsiteFields()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var active = (await Public(client, "/api/data/athletes"))!;
        var archive = (await Public(client, "/api/data/archived-athletes"))!;
        var field = new PublicLeaderboardSnapshot(active, DateTime.UtcNow.Date, archive);
        var directory = new PluginDirectory(field);
        var flags = (await Public(client, "/api/data/flags"))!.Select(n => n!.ToString()).ToArray();
        var all = Enumerable.Range(0, (flags.Length + 9) / 10).SelectMany(i =>
            directory.ListFlags(JsonSerializer.SerializeToElement(new { }), 10 * i).Rows).ToArray();
        Assert.Equal(flags, all.Select(f => f.Name));
        Assert.Contains(all, f => f.Athletes == 0 && f.Url == null);
        var represented = JsonSerializer.SerializeToElement(new { representedOnly = true });
        for (int offset = 0; ; offset += PluginQueries.Size)
        {
            var page = directory.ListFlags(represented, offset);
            foreach (var flag in page.Rows)
            {
                var summary = directory.Summary(JsonSerializer.SerializeToElement(new { filters = flag.Name }));
                Assert.Equal(flag.Athletes, summary.Total);
                var uri = new Uri(summary.Source);
                var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
                var linked = field.Select(uri.AbsolutePath, new Microsoft.AspNetCore.Http.QueryCollection(query));
                Assert.Equal(flag.Name, linked.Flag?.Name);
                Assert.Equal(flag.Athletes, linked.Snapshot.Rows.Count);
                if (!flag.Name.Contains(',')) continue;
                var combined = new { filters = $"Pro,{flag.Name.Replace(", ", ",")}" };
                Assert.Equal(summary.Pro, directory.Summary(JsonSerializer.SerializeToElement(combined)).Total);
            }
            if (offset + PluginQueries.Size >= page.Total) break;
        }
        var usa = await Read(client, "list_flags", new { search = "USA", representedOnly = true });
        Assert.Contains(Rows(usa), f => f["name"]!.ToString() == "United States" && f["athletes"]!.GetValue<int>() > 0);
        var divisions = await Read(client, "list_divisions", new { });
        var names = (await Public(client, "/api/data/divisions"))!.Select(n => n!.ToString());
        var options = divisions["divisions"]!.AsArray();
        Assert.Equal(names, options.Select(n => n!["name"]!.ToString()));
        Assert.Equal(field.Athletes.Count, options.Sum(n => n!["athletes"]!.GetValue<int>()));
        var list = await Read(client, "list_leagues", new { });
        var leagues = list["leagues"]!.AsArray();
        Assert.Equal(LeaderboardViewCatalog.Views.Select(v => v.Slug), leagues.Select(l => l!["slug"]!.ToString()));
        foreach (var league in leagues.OfType<JsonObject>())
        {
            var view = LeaderboardViewCatalog.Find(league["slug"]!.ToString())!;
            var expected = field.Select(view.HtmlPath, Microsoft.AspNetCore.Http.QueryCollection.Empty).Snapshot.Rows;
            Assert.Equal(expected.Count, league["athletes"]!.GetValue<int>());
            Assert.Equal(expected.FirstOrDefault()?.RouteSlug, league["leader"]?["slug"]?.ToString());
        }

        var teams = await Read(client, "get_flag_team", new { flag = "USA" });
        foreach (var comp in teams["competitions"]!.AsArray().OfType<JsonObject>())
        {
            var view = LeaderboardViewCatalog.Find(comp["view"]!.ToString())!;
            var flagsQuery = new Microsoft.AspNetCore.Http.QueryCollection(
                new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["group"] = "flags" });
            var expected = field.Select(view.HtmlPath, flagsQuery).FlagTeams.FirstOrDefault(t => t.Flag.Name == "United States");
            Assert.Equal(expected?.Rank, comp["rank"]?.GetValue<int>());
            Assert.Equal(expected?.Score, comp["score"]?.GetValue<double>());
            Assert.Equal(expected?.EligibleAthletes ?? 0, comp["eligible"]!.GetValue<int>());
            Assert.Equal(3 - (expected?.Athletes.Count ?? 0), comp["scorersNeeded"]!.GetValue<int>());
            Assert.Equal(expected?.Athletes.Select(a => a.RouteSlug) ?? [], comp["members"]!.AsArray().Select(a => a!["slug"]!.ToString()));
        }
        var single = all.First(f => f.Athletes == 1);
        var incomplete = await Read(client, "get_flag_team", new { flag = single.Name });
        Assert.All(incomplete["competitions"]!.AsArray(), row => Assert.Null(row!["rank"]));
    }

    [Fact]
    public async Task FlagQualificationFiltersKeepOfficialRanksAndCountBeforePaging()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var field = new PublicLeaderboardSnapshot((await Public(client, "/api/data/athletes"))!, DateTime.UtcNow.Date);
        var teams = FlagLeaderboard.Build(field.Athletes, "ultimate");
        var ranked = teams.Where(t => t.Rank.HasValue).ToArray();
        var oneShort = teams.Where(t => t.Athletes.Count == 2).ToArray();
        var twoShort = teams.Where(t => t.Athletes.Count == 1).ToArray();
        Assert.NotEmpty(oneShort);
        Assert.NotEmpty(twoShort);
        foreach (var (teamStatus, expected) in new[] { ("ranked", ranked), ("oneShort", oneShort), ("twoShort", twoShort),
            ("incomplete", teams.Where(t => !t.Rank.HasValue).ToArray()) })
        {
            var result = await Read(client, "get_standings", new { byFlag = true, teamStatus, offset = 1 });
            Assert.Equal(expected.Length, result["total"]!.GetValue<int>());
            var counts = result["qualification"]!;
            Assert.Equal(ranked.Length, counts["ranked"]!.GetValue<int>());
            Assert.Equal(oneShort.Length, counts["oneShort"]!.GetValue<int>());
            Assert.Equal(twoShort.Length, counts["twoShort"]!.GetValue<int>());
            Assert.Equal(expected.Skip(1).Take(10).Select(t => (t.Flag.Name, t.Rank, t.EligibleAthletes, t.ScorersNeeded)),
                Rows(result).Select(r => (r["name"]!.ToString(), r["rank"]?.GetValue<int>(), r["eligible"]!.GetValue<int>(), r["scorersNeeded"]!.GetValue<int>())));
        }
        Assert.True((await Call(client, "get_standings", new { teamStatus = "ranked" }))["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task FlagComparisonsMatchTeamsAndNeverTreatPartialScoresAsRanked()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var us = await Read(client, "get_flag_team", new { flag = "United States" });
        var hu = await Read(client, "get_flag_team", new { flag = "Hungary" });
        var pair = await Read(client, "compare_flags", new { flag = "USA", opponent = "Magyarország" });
        var matches = pair["competitions"]!.AsArray();
        Assert.Equal(PublicLeaderboardSnapshot.Views, matches.Select(row => row!["view"]!.ToString()));
        for (int i = 0; i < matches.Count; i++)
        {
            var match = matches[i]!;
            var left = us["competitions"]![i]!;
            var right = hu["competitions"]![i]!;
            foreach (var (side, single) in new[] { (match["teams"]![0]!, left), (match["teams"]![1]!, right) })
            {
                foreach (var key in new[] { "rank", "clock", "eligible", "scorersNeeded" })
                    Assert.True(JsonNode.DeepEquals(single[key], side[key]));
                Assert.True(JsonNode.DeepEquals(single["rank"] == null ? null : single["score"], side["score"]));
            }
            if (left["rank"] == null || right["rank"] == null)
            {
                Assert.Equal("incomplete", match["status"]!.ToString());
                Assert.Null(match["ahead"]);
                Assert.Null(match["placesApart"]);
                Assert.Null(match["yearsToTie"]);
            }
            else if (left["clock"]!.ToString() == right["clock"]!.ToString())
            {
                Assert.Equal(Math.Abs(left["score"]!.GetValue<double>() - right["score"]!.GetValue<double>()), match["yearsToTie"]!.GetValue<double>());
                Assert.Equal(Math.Abs(left["rank"]!.GetValue<int>() - right["rank"]!.GetValue<int>()), match["placesApart"]!.GetValue<int>());
            }
        }
        var filtered = await Read(client, "compare_flags", new { flag = "USA", opponent = "Hungary", view = "improvement", year = 2025, filters = "Women" });
        var comp = Assert.Single(filtered["competitions"]!.AsArray())!;
        var standings = await Read(client, "get_standings", new { byFlag = true, view = "improvement", year = 2025, filters = "Women's" });
        Assert.Equal(standings["source"]!.ToString(), comp["url"]!.ToString());
        Assert.Equal(standings["qualification"]!["ranked"]!.GetValue<int>(), comp["rankedTeams"]!.GetValue<int>());
        foreach (var args in new object[] { new { flag = "USA", opponent = "U.S." }, new { flag = "USA", opponent = "unknown example" },
            new { flag = "USA", opponent = "Hungary", filters = "Australia" }, new { flag = "USA", opponent = "Hungary", year = 2025 } })
            Assert.True((await Call(client, "compare_flags", args))["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task BrowseAndSortWithoutRenumberingOrDisclosingTheAthleteDocuments()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        // The lightweight test host skips the site's startup badge hydration.
        factory.Services.GetRequiredService<BadgeDataService>();
        var active = (await Public(client, "/api/data/athletes"))!;
        var field = new PublicLeaderboardSnapshot(active, DateTime.UtcNow.Date);
        var directory = new PluginDirectory(field);
        var roster = await Read(client, "list_athletes", new { });
        Assert.Equal(active.Count, roster["total"]!.GetValue<int>());
        Assert.Equal(active.Select(a => a!["AthleteSlug"]!.ToString()).Order(),
            Enumerable.Range(0, (active.Count + 9) / 10).SelectMany(i =>
                directory.ListAthletes(JsonSerializer.SerializeToElement(new { }), 10 * i).Rows).Select(r => r.Slug.Replace('-', '_')).Order());
        foreach (var key in new[] { "MediaContact", "DateOfBirth", "Biomarkers", "AlbGL", "Proofs", "PersonalLink", "OrderValues" })
            Assert.DoesNotContain(key, roster.ToString(), StringComparison.OrdinalIgnoreCase);
        var newAthletes = await Read(client, "list_athletes", new { status = "new" });
        Assert.Equal(active.Count(n => n!["IsNew"]?.GetValue<bool>() == true), newAthletes["total"]!.GetValue<int>());
        var archived = await Read(client, "list_athletes", new { status = "archived" });
        Assert.NotEmpty(Rows(archived));
        Assert.All(Rows(archived), r => { Assert.True(r["archived"]!.GetValue<bool>()); Assert.Null(r["rank"]); });
        var sorted = await Read(client, "list_athletes", new { sort = "badges", direction = "desc", offset = 10 });
        var expected = LeaderboardOrdering.Apply(field.Athletes.Select(a => a.Row), new("badges", "desc")).Skip(10).Take(10);
        Assert.Equal(expected.Select(r => (r.Slug, r.Rank, r.OrderValues["badges"].Number)),
            Rows(sorted).Select(r => (Slug(r), r["rank"]!.GetValue<int>(), r["number"]?.GetValue<double>())));
        var summary = await Read(client, "get_field_summary", new { filters = "Women's", region = "Europe" });
        var board = await Read(client, "get_standings", new { filters = "Women's", region = "Europe" });
        Assert.Equal(board["total"]!.GetValue<int>(), summary["total"]!.GetValue<int>());
        Assert.Equal(summary["total"]!.GetValue<int>(), summary["pro"]!.GetValue<int>() + summary["amateur"]!.GetValue<int>());
        var pros = await Read(client, "get_field_summary", new { filters = "Women's,Pro", region = "Europe" });
        Assert.Equal(summary["pro"]!.GetValue<int>(), pros["total"]!.GetValue<int>());
        Assert.Empty(Rows(await Read(client, "list_badges", new { search = "Podcast" })));
        var badges = await Read(client, "list_badges", new { search = "First applicants" });
        var badge = Rows(badges).Single(r => r["label"]!.ToString() == "First applicants");
        var holders = await Read(client, "get_badge_holders", new { label = "first applicants", league = "Global" });
        var firstApplicants = active.Where(a => a!["Badges"]?.AsArray().Any(b => b!["Label"]?.ToString() == "First applicants") == true)
            .Select(a => a!["AthleteSlug"]!.ToString()).ToHashSet();
        Assert.Equal(firstApplicants.Count, badge["holders"]!.GetValue<int>());
        Assert.Equal(firstApplicants.Count, holders["total"]!.GetValue<int>());
        Assert.All(Rows(holders), a => Assert.Contains(Slug(a), firstApplicants));
        foreach (var invalid in new object[] { new { sort = "albumin" }, new { status = "archived", sort = "pace" }, new { offset = -1 } })
            Assert.True((await Call(client, "list_athletes", invalid))["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ChangesUseTheSameSavedPlacementsAndNeverTreatAnUnknownRankAsZero()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var source = (await Public(client, "/api/data/athletes"))!;
        var field = new PublicLeaderboardSnapshot(source, DateTime.UtcNow.Date);
        var actual = await Read(client, "get_rank_changes", new { period = "month" });
        var board = (await Public(client, "/api/data/standings"))!;
        foreach (var top in board.OfType<JsonObject>())
        {
            var athlete = field.Athletes.Single(a => a.Row.AthletePath == top["path"]!.ToString());
            var row = Assert.Single(new PluginDirectory(field).Changes(JsonSerializer.SerializeToElement(new { athlete = athlete.Row.RouteSlug }), 0).Rows);
            Assert.Equal(top["lastMonthRank"]?.GetValue<int>(), row.PreviousRank);
        }
        Assert.Equal(field.Athletes.Count, actual["total"]!.GetValue<int>() + actual["withoutPreviousRank"]!.GetValue<int>());
        foreach (var a in field.Athletes) a.Source["Placements"] = null;
        field.Athletes[0].Source["Placements"] = new JsonArray(10, 8, 7, 5);
        field.Athletes[1].Source["Placements"] = "[1,1,1,1]";
        field.Athletes[2].Source["Placements"] = new JsonArray(null, 0);
        var directory = new PluginDirectory(field);
        foreach (var (period, gain) in new[] { ("day", 9), ("week", 7), ("month", 6), ("year", 4) })
        {
            var result = directory.Changes(JsonSerializer.SerializeToElement(new { period }), 0);
            Assert.Equal([gain, -1], result.Rows.Select(r => r.PlacesGained!.Value));
            Assert.Equal(field.Athletes.Count - 2, result.WithoutPreviousRank);
        }
        var missing = directory.Changes(JsonSerializer.SerializeToElement(new { athlete = field.Athletes[2].Row.RouteSlug }), 0);
        Assert.Null(Assert.Single(missing.Rows).PlacesGained);
        var down = directory.Changes(JsonSerializer.SerializeToElement(new { direction = "down" }), 0);
        Assert.Equal(2, Assert.Single(down.Rows).Rank);
    }

    [Fact]
    public async Task PublicHistoryUsesApiVisibilityAndKeepsProfileEventsOnTheirOwnTimeline()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        factory.Services.GetRequiredService<AthleteDataService>().Dispose();
        var db = factory.Services.GetRequiredService<DatabaseManager>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        using var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.DbPath, Pooling = false }.ToString());
        await writer.OpenAsync();
        using var command = writer.CreateCommand();
        command.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt, VisibleOnWebsite) VALUES
            ('old-rank', 2, 'slug[michael_lustgarten] rank[26]', '2012-01-21T00:00:00.0000000Z', 1),
            ('old-accepted', 13, 'slug[michael_lustgarten] date[2011-12-14]', '2012-01-20T00:00:00.0000000Z', 1),
            ('old-season', 7, 'slug[michael_lustgarten] season[2011] place[1]', '2012-01-19T00:00:00.0000000Z', 1),
            ('old-article', 6, 'News about [mention](michael_lustgarten)', '2012-01-18T00:00:00.0000000Z', 1),
            ('old-private', 0, 'canary@example.invalid glucose 47.12345', '2012-01-17T00:00:00.0000000Z', 1),
            ('old-hidden', 1, 'slug[michael_lustgarten]', '2012-01-16T00:00:00.0000000Z', 0),
            ('later', 6, 'Scheduled announcement', '2099-01-21T00:00:00.0000000Z', 1);
            """;
        await command.ExecuteNonQueryAsync();
        events.ReloadIntoCache();
        var query = await Read(client, "list_events", new { year = 2012 });
        var published = (await Public(client, "/api/events"))!.OfType<JsonObject>()
            .Where(e => e["OccurredAt"]!.ToString().StartsWith("2012-") && e["Type"]!.GetValue<int>() != (int)EventType.TestResultAccepted);
        Assert.Equal(published.Select(e => e["Id"]!.ToString()), Rows(query).Select(e => e["id"]!.ToString()));
        foreach (var key in new[] { "old-hidden", "old-accepted", "canary@", "47.12345", "slug[" })
            Assert.DoesNotContain(key, query.ToString());
        var timeline = await Read(client, "list_events", new { year = 2012, athlete = "michael-lustgarten" });
        Assert.Contains("old-article", timeline.ToString());
        Assert.Contains("#26", timeline.ToString());
        Assert.Contains("old-accepted", timeline.ToString());
        Assert.Equal(2011, Rows(timeline).Single(r => r["type"]!.ToString() == "SeasonFinalResult")["season"]!.GetValue<int>());
        var tests = await Read(client, "list_events", new { year = 2012, athlete = "michael-lustgarten", type = "TestResultAccepted" });
        var test = Assert.Single(Rows(tests));
        Assert.Equal("2011-12-14", test["testDate"]!.ToString());
        Assert.StartsWith("2012-01-20", test["date"]!.ToString());
        Assert.True((await Call(client, "list_events", new { type = "TestResultAccepted" }))["isError"]!.GetValue<bool>());
        Assert.Empty(Rows(await Read(client, "list_events", new { year = 2012, athlete = "siim-land" })));
        Assert.DoesNotContain("Scheduled announcement", (await Read(client, "list_events", new { })).ToString());
    }
}
