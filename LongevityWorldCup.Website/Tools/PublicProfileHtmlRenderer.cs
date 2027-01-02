using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

/// <summary>Fills the existing dialog; its client controller enhances these same elements.</summary>
public static class PublicProfileHtmlRenderer
{
    private static readonly (string View, string Label)[] AlternateRankings =
    [
        ("bortz", "Bortz Age"), ("pheno", "Pheno Age"), ("bortz-improvement", "Bortz Improvement"),
        ("improvement", "Pheno Improvement"), ("crowd", "Crowd Age")
    ];

    public static string RenderLoading(string html, string slug)
    {
        var fields = new HtmlTemplateFields(html);
        fields.Replace("id=\"detailsModal\" class=\"modal\"", "id=\"detailsModal\" class=\"modal\" style=\"display: block;\"");
        fields.Replace("<div class=\"modal-content\">", $"<div class=\"modal-content is-loading\" data-server-rendered-loading=\"true\" data-athlete-slug=\"{Encode(slug)}\">");
        fields.Set("athleteName", "Loading...");
        fields.Set("stickyAthleteName", "Loading...");
        return fields.Apply();
    }

    internal static string RenderArchive(string html, PublicLeaderboardSnapshot field, JsonObject profile, DateTime today)
    {
        // Use the normal profile projection, but never insert an archived result into the field.
        if (DateTime.TryParse(profile["Disqualification"]?["AsOf"]?.GetValue<string>(),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var lastTest))
            today = lastTest.Date;
        var archive = new PublicLeaderboardSnapshot(new JsonArray(profile), today);
        return Render(html, field, archive.Athletes.Single(), today);
    }

    public static string Render(string html, PublicLeaderboardSnapshot snapshot, PublicAthlete athlete, DateTime today)
    {
        // Populate the same inert fragments the client activates. Unavailable
        // facts remain templates, rather than contradictory CSS-hidden text.
        html = RestoreInactiveContent(html);
        var row = athlete.Row;
        var stats = athlete.Stats;
        var fields = new HtmlTemplateFields(html);
        fields.Replace("id=\"detailsModal\" class=\"modal\"", "id=\"detailsModal\" class=\"modal\" style=\"display: block;\"");
        fields.Replace("<div class=\"modal-content\">", $"<div class=\"modal-content\" data-server-rendered-profile=\"{Encode(row.RouteSlug)}\" data-athlete-slug=\"{Encode(row.RouteSlug)}\">");
        fields.Set("athleteName", Encode(row.DisplayName));
        fields.Set("stickyAthleteName", Encode(row.DisplayName));
        var why = athlete.Source["Why"]?.GetValue<string>() ?? "";
        fields.Set("athleteBio", Encode(why));
        var trimmedWhy = why.TrimStart();
        if (trimmedWhy.Length == 0)
            fields.Replace("id=\"athleteBio\"", "id=\"athleteBio\" hidden");
        if (trimmedWhy.Length > 0 && "\"'“‘„«‹「『".Contains(trimmedWhy[0]))
            fields.Replace("id=\"athleteBio\"", "id=\"athleteBio\" data-leading-quote");
        fields.Replace("id=\"shareAthleteProfile\" type=\"button\"", "id=\"shareAthleteProfile\" type=\"button\" disabled");
        PopulateLink(fields, "personalLink", athlete.Source["PersonalLink"]?.GetValue<string>());
        PopulateLink(fields, "mediaContact", row.MediaContact);
        var profilePic = row.LeaderboardThumbnailUrl ?? "";
        foreach (Match match in Regex.Matches(html, "(<img id=\"modalProfilePic\"\\s+src=\")[^\"]*(\"\\s+alt=\")[^\"]*"))
            fields.Replace(match, match.Groups[1].Value + Encode(profilePic) + match.Groups[2].Value + Encode(row.DisplayName + " Profile Picture"));
        var ruling = athlete.Source["Disqualification"];
        if (athlete.IsPro && ruling is null)
        {
            fields.Replace("class=\"athlete-profile\" id=\"athlete-profile\"", "class=\"athlete-profile is-pro\" id=\"athlete-profile\"");
            fields.Replace("class=\"modal-sticky-header\"", "class=\"modal-sticky-header is-pro\"");
            foreach (var id in new[] { "profileProBadge", "stickyProBadge" })
            {
                fields.Set(id, "PRO");
                fields.Replace($"id=\"{id}\"", $"id=\"{id}\" aria-label=\"Pro track\" title=\"Professional longevity athlete\"");
            }
        }

        ProfileRanks? ranks = null;
        if (ruling is not null)
        {
            if (ruling["Deceased"]?.GetValue<bool>() == true)
            {
                var name = Encode(row.DisplayName) + " <span class=\"profile-deceased\" role=\"img\" aria-label=\"Deceased\">†</span>";
                fields.Set("athleteName", name);
                fields.Set("stickyAthleteName", name);
            }
            fields.Replace("id=\"athleteRuling\" hidden", "id=\"athleteRuling\"");
            fields.Replace(" data-ruling-link", $" data-ruling-link href=\"{Encode(ruling["Ruling"]!.GetValue<string>())}\"");
            fields.Replace("class=\"ruling-evidence\"", $"class=\"ruling-evidence\" href=\"{Encode(ruling["Evidence"]!.GetValue<string>())}\"");
            fields.Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" hidden");
            fields.Replace("<strong>Chronological age</strong>", "<strong>Age at last test</strong>");
            fields.Set("athleteDivision", Encode(row.Division));
            fields.Show("athleteGenerationContainer");
            fields.Set("athleteGeneration", LeagueLink(row.Generation));
            fields.Set("athleteFlag", FlagRouteCatalog.TryCreate(row.Flag, out var flag)
                ? FlagLink(flag) : Encode(row.Flag));
        }
        else
        {
            ranks = snapshot.ProfileRanksFor(row.Slug);
            PopulateStandings(fields, snapshot, row, ranks);
        }

        var completedAge = stats.DobUtc is DateTime dob ? today.Year - dob.Year - (today.Date < dob.AddYears(today.Year - dob.Year) ? 1 : 0) : 0;
        PopulateStats(fields, ranks, athlete, completedAge);
        PopulateAgeLanes(html, fields, stats);
        return DeferHiddenContent(fields.Apply());
    }

    private static void PopulateStandings(HtmlTemplateFields fields, PublicLeaderboardSnapshot snapshot,
        LeaderboardSnapshotRow row, ProfileRanks ranks)
    {
        if (BetterStanding(snapshot, row) is not { } best)
            fields.Set("athleteName", Encode(row.DisplayName) + $"<span class=\"modal-rank-text\"> (#{row.Rank})</span>");
        else
        {
            fields.Set("athleteRankings",
                RankingLink("ultimate", "Ultimate League", row.Rank, "/leaderboard") +
                RankingLink(best.View == "improvement" ? "pheno-improvement" : best.View, best.Label, best.Rank, $"/league/{best.View}"));
            fields.Replace("id=\"athleteRankings\" aria-label=\"Competition rankings\" hidden", "id=\"athleteRankings\" aria-label=\"Competition rankings\"");
        }

        // The best-rank badge and personalized/chart sections are populated by
        // the existing client. Do not publish a provisional or guessed best rank.
        fields.Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" data-profile-pending hidden");
        fields.Set("athleteDivision", LeagueStanding(row.Division, ranks.Division));
        if (!string.IsNullOrWhiteSpace(row.Generation))
        {
            fields.Show("athleteGenerationContainer");
            fields.Set("athleteGeneration", LeagueStanding(row.Generation, ranks.Generation));
        }
        fields.Set("athleteFlag", ranks.Flag is { } flag ? Standing(flag.Rank, FlagLink(flag.Route, flag.Rank)) : "");
    }

    private static void PopulateStats(HtmlTemplateFields fields, ProfileRanks? ranks, PublicAthlete athlete, int completedAge)
    {
        var stats = athlete.Stats;
        fields.Set("chronologicalAge", completedAge.ToString(System.Globalization.CultureInfo.InvariantCulture));
        fields.Set("lowestPhenoAge", PublicHtmlFormat.Fixed(stats.LowestPhenoAge));
        fields.Set("ageReduction", SignedProfile(stats.AgeReduction));
        fields.Set("ageReductionPercent", PublicHtmlFormat.Fixed(stats.PhenoRankResult?.AgeReductionPercent));
        if (stats.PhenoPaceOfAging is not double phenoPace || !double.IsFinite(phenoPace))
            fields.Replace("id=\"ageReductionShare\"", "id=\"ageReductionShare\" hidden");
        fields.Set("ageReductionAccelerationLabel", stats.AgeReduction < 0 ? "Pheno Age reduction" : "Pheno Age acceleration");
        if (stats.LowestPhenoAge is double phenoAge && double.IsFinite(phenoAge))
            fields.Show("lowestPhenoAgeContainer");
        if (stats.AgeReduction is double phenoReduction && double.IsFinite(phenoReduction))
            fields.Show("ageReductionContainer");
        PopulatePace(fields, "paceOfAging", stats.PhenoPaceOfAging, ranks?.PhenoPace, athlete.Row, "/leaderboard?sort=phenoPace", "Pheno pace of aging");
        var effectiveReduction = athlete.Metric("ultimate");
        foreach (var prefix in new[] { "ageRadarCenter", "ageRadarFallback" })
        {
            fields.Set(prefix + "Value", PublicHtmlFormat.Signed(effectiveReduction) + " years");
            fields.Set(prefix + "Label", effectiveReduction < 0 ? "age reduction" : "age acceleration");
            fields.Set(prefix + "Bio", "biological age: " + PublicHtmlFormat.Fixed((stats.BortzRankResult ?? stats.PhenoRankResult)?.BiologicalAge));
        }
        if (athlete.IsPro)
        {
            fields.Show("lowestBortzAgeContainer");
            fields.Show("bortzAgeReductionContainer");
            fields.Set("lowestBortzAge", PublicHtmlFormat.Fixed(stats.LowestBortzAge));
            fields.Set("bortzAgeReduction", SignedProfile(stats.BortzAgeReduction));
            fields.Set("bortzAgeReductionPercent", PublicHtmlFormat.Fixed(stats.BortzRankResult?.AgeReductionPercent));
            if (stats.BortzPaceOfAging is not double bortzPace || !double.IsFinite(bortzPace))
                fields.Replace("id=\"bortzAgeReductionShare\"", "id=\"bortzAgeReductionShare\" hidden");
            fields.Set("bortzAgeReductionAccelerationLabel", stats.BortzAgeReduction < 0 ? "Bortz Age reduction" : "Bortz Age acceleration");
        }
        PopulatePace(fields, "bortzPaceOfAging", stats.BortzPaceOfAging, ranks?.BortzPace, athlete.Row, "/leaderboard?sort=pace", "Bortz pace of aging");
        if (stats.CrowdCount > 0 && stats.CrowdAge is double crowdAge && double.IsFinite(crowdAge))
        {
            fields.Show("crowdAgeContainer");
            fields.Show("notEmptyCrowdAgeContainer");
            fields.Set("crowdAge", PublicHtmlFormat.Fixed(crowdAge, 0));
            fields.Set("crowdCount", stats.CrowdCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    // The same scale the client draws: every lane runs from birth to the oldest age shown.
    private static void PopulateAgeLanes(string html, HtmlTemplateFields fields, PhenoStatsCalculator.Result stats)
    {
        var ages = new List<double> { 1 };
        var board = "";
        if (stats.ChronoAge is double chronological && double.IsFinite(chronological))
        {
            ages.Add(chronological);
            board = $";--age-now:{PublicHtmlFormat.Fixed(chronological, 3)}";
        }
        if (stats.CrowdCount > 0 && stats.CrowdAge is double crowd && double.IsFinite(crowd))
        {
            ages.Add(crowd);
            board += $";--age-crowd:{PublicHtmlFormat.Fixed(crowd, 3)}";
        }
        foreach (var (row, lowest, ranked) in new[]
        {
            ("lowestBortzAgeContainer", stats.LowestBortzAge, stats.BortzRankResult),
            ("lowestPhenoAgeContainer", stats.LowestPhenoAge, stats.PhenoRankResult)
        })
        {
            if (lowest is not double low || !double.IsFinite(low)) continue;
            var from = ranked?.BiologicalAge ?? low;
            var to = ranked?.ChronologicalAge ?? stats.ChronoAge ?? low;
            ages.AddRange([low, from, to]);
            var lane = $"<td class=\"age-lane\" aria-hidden=\"true\"{(from > to ? " data-older" : "")} style=\"--age-low:{PublicHtmlFormat.Fixed(low, 3)};--age-from:{PublicHtmlFormat.Fixed(from, 3)};--age-to:{PublicHtmlFormat.Fixed(to, 3)}\">" +
                string.Concat(new[] { "reduction", "chronological", "crowd", "guess", "biological" }.Select(mark => $"<span class=\"age-lane-{mark}\"></span>"));
            foreach (Match match in Regex.Matches(html, $"id=\"{row}\"[^>]*>.*?(?<lane><td class=\"age-lane\"[^>]*>)", RegexOptions.Singleline))
                fields.Replace(match.Groups["lane"], lane);
        }
        fields.Replace("<tbody class=\"athlete-age-board\"",
            $"<tbody class=\"athlete-age-board\" style=\"--age-max:{PublicHtmlFormat.Fixed(ages.Max(), 3)}{board}\"");
    }

    private static string RestoreInactiveContent(string html) => Regex.Replace(html,
        "<template data-profile-inactive>(.*?)</template>", "$1", RegexOptions.Singleline);

    private static string DeferHiddenContent(string html) => Regex.Replace(html,
        "(?<opening><(?<tag>tr|div)\\b[^>]*\\bid=\"(?:athleteLoadError|chronologicalAgeContainer|crowdAgeContainer|yourGuessContainer|lowestBortzAgeContainer|lowestPhenoAgeContainer|bortzPaceOfAgingContainer|paceOfAgingContainer|bortzAgeReductionContainer|ageReductionContainer|athleteRankContainer|athleteGenerationContainer)\"[^>]*\\bhidden(?=[\\s>])[^>]*>)(?<content>.*?)(?<closing></\\k<tag>>)",
        match => match.Groups["opening"].Value + "<template data-profile-inactive>" +
            match.Groups["content"].Value + "</template>" + match.Groups["closing"].Value,
        RegexOptions.Singleline);

    private static (string View, string Label, int Rank)? BetterStanding(PublicLeaderboardSnapshot snapshot, LeaderboardSnapshotRow row)
    {
        (string View, string Label, int Rank)? best = null;
        var rankToBeat = row.Rank;
        foreach (var (view, label) in AlternateRankings)
        {
            if (rankToBeat <= 1) break;
            var rank = FindRank(snapshot.Order(view), row.Slug, rankToBeat);
            if (rank == 0) continue;
            best = (view, label, rank);
            rankToBeat = rank;
        }
        return best;
    }

    private static int FindRank(IEnumerable<PublicAthlete> order, string slug, int beforeRank)
    {
        var rank = 0;
        foreach (var athlete in order)
        {
            if (++rank >= beforeRank) break;
            if (athlete.Row.Slug == slug) return rank;
        }
        return 0;
    }

    private static void PopulatePace(HtmlTemplateFields fields, string id, double? pace, int? rank, LeaderboardSnapshotRow row,
        string board, string name)
    {
        if (pace is not double value || !double.IsFinite(value)) return;
        fields.Show(id + "Container");
        fields.Set(id, PublicHtmlFormat.Fixed(value, 2));
        fields.Set(id + "Rank", rank is int place and > 0
            ? $"<a class=\"league-link\" href=\"{Encode(BoardPlace(board, place, row.AthletePath))}\" aria-label=\"{name} rank {place}\">#{place}</a>" : "");
    }

    private static string FlagLink(FlagRouteInfo flag, int rank = 0) =>
        $"<a class=\"league-link\" href=\"{Encode(BoardPlace(flag.Path, rank))}\">{Encode(flag.Name)}</a>";

    private static string LeagueStanding(string label, int rank) =>
        string.IsNullOrWhiteSpace(label) ? "" : Standing(rank, LeagueLink(label, rank));

    private static string LeagueLink(string label, int rank = 0)
    {
        var slug = PublicLeaderboardSnapshot.LeagueFilters.FirstOrDefault(pair => pair.Value.Equals(label, StringComparison.OrdinalIgnoreCase)).Key;
        return slug is null ? Encode(label) : $"<a class=\"league-link\" href=\"{BoardPlace($"/league/{slug}", rank)}\">{Encode(label)}</a>";
    }

    // Where a standing leads: the athlete's own row on that board, as the
    // client's lwcBoardPlaceHref builds it. A board numbers its rows by its own
    // standing; an order (?sort=) keeps the Ultimate numbers, so it names the athlete.
    private static string BoardPlace(string board, int rank, string? athletePath = null)
    {
        if (rank < 1) return board;
        if (!board.Contains("sort=", StringComparison.Ordinal)) return $"{board}#rank-{rank}";
        return athletePath is { } path && path.StartsWith("/athlete/", StringComparison.Ordinal)
            ? $"{board}#athlete-{path["/athlete/".Length..]}" : board;
    }

    private static string Standing(int rank, string label)
    {
        var podium = rank <= 3 ? $" data-standing-place=\"{rank}\"" : "";
        return $"<span class=\"standing-rank\"{podium}>#{rank}</span> {label}";
    }

    private static void PopulateLink(HtmlTemplateFields fields, string id, string? value)
    {
        var candidate = value?.Trim() ?? "";
        if (!candidate.Contains("://", StringComparison.Ordinal)) candidate = "https://" + candidate;
        var valid = !string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith('@') &&
            Uri.TryCreate(candidate, UriKind.Absolute, out var url) && (url.Scheme == "https" || url.Scheme == "http");
        fields.Replace($"id=\"{id}\" href=\"#\"", valid
            ? $"id=\"{id}\" href=\"{Encode(candidate)}\""
            : $"id=\"{id}\" href=\"#\" style=\"display:none;\"");
    }

    private static string RankingLink(string view, string name, int rank, string path) =>
        $"<a class=\"league-link\" data-competition=\"{view}\" href=\"{BoardPlace(path, rank)}\" aria-label=\"{Encode(name)}{(view == "ultimate" ? "" : " League")} rank {rank}\"><span>{Encode(name)}</span><strong>#{rank}</strong></a>";

    private static string SignedProfile(double? value) => (value >= 0 ? "+" : "") + PublicHtmlFormat.Fixed(value);
    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
