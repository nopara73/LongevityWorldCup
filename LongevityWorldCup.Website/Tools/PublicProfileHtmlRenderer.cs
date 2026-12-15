using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

/// <summary>Fills the existing dialog; its client controller enhances these same elements.</summary>
public static partial class PublicProfileHtmlRenderer
{
    private static readonly (string View, string Label)[] AlternateRankings =
    [
        ("bortz", "Bortz Age"), ("pheno", "Pheno Age"), ("bortz-improvement", "Bortz Improvement"),
        ("improvement", "Pheno Improvement"), ("crowd", "Crowd Age")
    ];

    public static string RenderLoading(string html, string slug)
    {
        html = html.Replace("id=\"detailsModal\" class=\"modal\"", "id=\"detailsModal\" class=\"modal\" style=\"display: block;\"", StringComparison.Ordinal);
        html = html.Replace("<div class=\"modal-content\">", $"<div class=\"modal-content is-loading\" data-server-rendered-loading=\"true\" data-athlete-slug=\"{Encode(slug)}\">", StringComparison.Ordinal);
        html = SetContent(html, "athleteName", "Loading...");
        return SetContent(html, "stickyAthleteName", "Loading...");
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
        html = html.Replace("id=\"detailsModal\" class=\"modal\"", "id=\"detailsModal\" class=\"modal\" style=\"display: block;\"", StringComparison.Ordinal);
        html = html.Replace("<div class=\"modal-content\">", $"<div class=\"modal-content\" data-server-rendered-profile=\"{Encode(row.RouteSlug)}\" data-athlete-slug=\"{Encode(row.RouteSlug)}\">", StringComparison.Ordinal);
        html = SetContent(html, "athleteName", Encode(row.DisplayName));
        html = SetContent(html, "stickyAthleteName", Encode(row.DisplayName));
        var why = athlete.Source["Why"]?.GetValue<string>() ?? "";
        html = SetContent(html, "athleteBio", Encode(why));
        var trimmedWhy = why.TrimStart();
        if (trimmedWhy.Length == 0)
            html = html.Replace("id=\"athleteBio\"", "id=\"athleteBio\" hidden", StringComparison.Ordinal);
        if (trimmedWhy.Length > 0 && "\"'“‘„«‹「『".Contains(trimmedWhy[0]))
            html = html.Replace("id=\"athleteBio\"", "id=\"athleteBio\" data-leading-quote", StringComparison.Ordinal);
        html = html.Replace("id=\"shareAthleteProfile\" type=\"button\"", "id=\"shareAthleteProfile\" type=\"button\" disabled", StringComparison.Ordinal);
        html = PopulateLink(html, "personalLink", athlete.Source["PersonalLink"]?.GetValue<string>());
        html = PopulateLink(html, "mediaContact", row.MediaContact);
        var profilePic = row.LeaderboardThumbnailUrl ?? "";
        html = Regex.Replace(html, "(<img id=\"modalProfilePic\"\\s+src=\")[^\"]*(\"\\s+alt=\")[^\"]*", match =>
            match.Groups[1].Value + Encode(profilePic) + match.Groups[2].Value + Encode(row.DisplayName + " Profile Picture"));
        var ruling = athlete.Source["Disqualification"];
        if (athlete.IsPro && ruling is null)
        {
            html = html.Replace("class=\"athlete-profile\" id=\"athlete-profile\"", "class=\"athlete-profile is-pro\" id=\"athlete-profile\"", StringComparison.Ordinal);
            html = html.Replace("class=\"modal-sticky-header\"", "class=\"modal-sticky-header is-pro\"", StringComparison.Ordinal);
            foreach (var id in new[] { "profileProBadge", "stickyProBadge" })
            {
                html = SetContent(html, id, "PRO");
                html = html.Replace($"id=\"{id}\"", $"id=\"{id}\" aria-label=\"Pro track\" title=\"Professional longevity athlete\"", StringComparison.Ordinal);
            }
        }

        if (ruling is not null)
        {
            if (ruling["Deceased"]?.GetValue<bool>() == true)
            {
                var name = Encode(row.DisplayName) + " <span class=\"profile-deceased\" role=\"img\" aria-label=\"Deceased\">†</span>";
                html = SetContent(html, "athleteName", name);
                html = SetContent(html, "stickyAthleteName", name);
            }
            html = html.Replace("id=\"athleteRuling\" hidden", "id=\"athleteRuling\"", StringComparison.Ordinal)
                .Replace(" data-ruling-link", $" data-ruling-link href=\"{Encode(ruling["Ruling"]!.GetValue<string>())}\"", StringComparison.Ordinal)
                .Replace("class=\"ruling-evidence\"", $"class=\"ruling-evidence\" href=\"{Encode(ruling["Evidence"]!.GetValue<string>())}\"", StringComparison.Ordinal)
                .Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" hidden", StringComparison.Ordinal)
                .Replace("<strong>Chronological age</strong>", "<strong>Age at last test</strong>", StringComparison.Ordinal);
            html = SetContent(html, "athleteDivision", Encode(row.Division));
            html = ShowRow(html, "athleteGenerationContainer");
            html = SetContent(html, "athleteGeneration", LeagueLink(row.Generation));
            html = SetContent(html, "athleteFlag", FlagRouteCatalog.TryCreate(row.Flag, out var flag)
                ? FlagLink(flag) : Encode(row.Flag));
        }
        else
        {
            html = PopulateStandings(html, snapshot, row);
        }

        var completedAge = stats.DobUtc is DateTime dob ? today.Year - dob.Year - (today.Date < dob.AddYears(today.Year - dob.Year) ? 1 : 0) : 0;
        return PopulateStats(html, snapshot, athlete, completedAge);
    }

    private static string PopulateStandings(string html, PublicLeaderboardSnapshot snapshot, LeaderboardSnapshotRow row)
    {
        if (BetterStanding(snapshot, row) is not { } best)
            html = SetContent(html, "athleteName", Encode(row.DisplayName) + $"<span class=\"modal-rank-text\"> (#{row.Rank})</span>");
        else
        {
            html = SetContent(html, "athleteRankings",
                RankingLink("ultimate", "Ultimate League", row.Rank, "/leaderboard") +
                RankingLink(best.View == "improvement" ? "pheno-improvement" : best.View, best.Label, best.Rank, $"/league/{best.View}"));
            html = html.Replace("id=\"athleteRankings\" aria-label=\"Competition rankings\" hidden", "id=\"athleteRankings\" aria-label=\"Competition rankings\"", StringComparison.Ordinal);
        }

        // The best-rank badge and personalized/chart sections are populated by
        // the existing client. Do not publish a provisional or guessed best rank.
        html = html.Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" data-profile-pending hidden", StringComparison.Ordinal);
        // Cohort places use the same ordered snapshot and tie breakers as the league pages.
        var ahead = snapshot.Athletes.Take(row.Rank - 1);
        html = SetContent(html, "athleteDivision", LeagueStanding(row.Division, ahead.Count(a => a.Row.Division == row.Division) + 1));
        if (!string.IsNullOrWhiteSpace(row.Generation))
        {
            html = ShowRow(html, "athleteGenerationContainer");
            html = SetContent(html, "athleteGeneration", LeagueStanding(row.Generation, ahead.Count(a => a.Row.Generation == row.Generation) + 1));
        }
        html = SetContent(html, "athleteFlag", FlagRouteCatalog.TryCreate(row.Flag, out var flag)
            ? Standing(ahead.Count(a => FlagRouteCatalog.TryCreate(a.Row.Flag, out var other) && other.Slug == flag.Slug) + 1,
                FlagLink(flag)) : "");
        return html;
    }

    private static string PopulateStats(string html, PublicLeaderboardSnapshot snapshot, PublicAthlete athlete, int completedAge)
    {
        var row = athlete.Row;
        var stats = athlete.Stats;
        html = SetContent(html, "chronologicalAge", completedAge.ToString(System.Globalization.CultureInfo.InvariantCulture));
        html = SetContent(html, "lowestPhenoAge", PublicHtmlFormat.Fixed(stats.LowestPhenoAge));
        html = SetContent(html, "ageReduction", SignedProfile(stats.AgeReduction));
        html = SetContent(html, "ageReductionPercent", PublicHtmlFormat.Fixed(stats.PhenoRankResult?.AgeReductionPercent));
        if (stats.PhenoPaceOfAging is not double phenoPace || !double.IsFinite(phenoPace))
            html = html.Replace("id=\"ageReductionShare\"", "id=\"ageReductionShare\" hidden", StringComparison.Ordinal);
        html = SetContent(html, "ageReductionAccelerationLabel", stats.AgeReduction < 0 ? "Pheno Age reduction" : "Pheno Age acceleration");
        if (stats.LowestPhenoAge is double phenoAge && double.IsFinite(phenoAge))
            html = ShowRow(html, "lowestPhenoAgeContainer");
        if (stats.AgeReduction is double phenoReduction && double.IsFinite(phenoReduction))
            html = ShowRow(html, "ageReductionContainer");
        html = PopulatePace(html, "paceOfAging", stats.PhenoPaceOfAging, snapshot.Athletes
            .OrderByDescending(a => a.Stats.PhenoPaceOfAging is double pace && double.IsFinite(pace)
                ? (1 - pace) * 100 : double.NegativeInfinity), row.Slug);
        var effectiveReduction = athlete.Metric("ultimate");
        foreach (var prefix in new[] { "ageRadarCenter", "ageRadarFallback" })
        {
            html = SetContent(html, prefix + "Value", PublicHtmlFormat.Signed(effectiveReduction) + " years");
            html = SetContent(html, prefix + "Label", effectiveReduction < 0 ? "age reduction" : "age acceleration");
            html = SetContent(html, prefix + "Bio", "biological age: " + PublicHtmlFormat.Fixed((stats.BortzRankResult ?? stats.PhenoRankResult)?.BiologicalAge));
        }
        if (athlete.IsPro)
        {
            html = ShowRow(html, "lowestBortzAgeContainer");
            html = ShowRow(html, "bortzAgeReductionContainer");
            html = SetContent(html, "lowestBortzAge", PublicHtmlFormat.Fixed(stats.LowestBortzAge));
            html = SetContent(html, "bortzAgeReduction", SignedProfile(stats.BortzAgeReduction));
            html = SetContent(html, "bortzAgeReductionPercent", PublicHtmlFormat.Fixed(stats.BortzRankResult?.AgeReductionPercent));
            if (stats.BortzPaceOfAging is not double bortzPace || !double.IsFinite(bortzPace))
                html = html.Replace("id=\"bortzAgeReductionShare\"", "id=\"bortzAgeReductionShare\" hidden", StringComparison.Ordinal);
            html = SetContent(html, "bortzAgeReductionAccelerationLabel", stats.BortzAgeReduction < 0 ? "Bortz Age reduction" : "Bortz Age acceleration");
        }
        html = PopulatePace(html, "bortzPaceOfAging", stats.BortzPaceOfAging, snapshot.Athletes
            .Where(a => a.Stats.BortzPaceOfAging is double pace && double.IsFinite(pace))
            .OrderBy(a => a.Stats.BortzPaceOfAging), row.Slug);
        if (stats.CrowdCount > 0 && stats.CrowdAge is double crowdAge && double.IsFinite(crowdAge))
        {
            html = ShowRow(html, "crowdAgeContainer");
            html = ShowRow(html, "notEmptyCrowdAgeContainer");
            html = SetContent(html, "crowdAge", PublicHtmlFormat.Fixed(crowdAge, 0));
            html = SetContent(html, "crowdCount", stats.CrowdCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return DeferHiddenContent(PopulateAgeLanes(html, stats));
    }

    // The same scale the client draws: every lane runs from birth to the oldest age shown.
    private static string PopulateAgeLanes(string html, PhenoStatsCalculator.Result stats)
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
            html = Regex.Replace(html, $"(id=\"{row}\"[^>]*>.*?)<td class=\"age-lane\"[^>]*>", match => match.Groups[1].Value + lane, RegexOptions.Singleline);
        }
        return html.Replace("<tbody class=\"athlete-age-board\"",
            $"<tbody class=\"athlete-age-board\" style=\"--age-max:{PublicHtmlFormat.Fixed(ages.Max(), 3)}{board}\"", StringComparison.Ordinal);
    }

    private static string RestoreInactiveContent(string html) => Regex.Replace(html,
        "<template data-profile-inactive>(.*?)</template>", "$1", RegexOptions.Singleline);

    private static string DeferHiddenContent(string html) => Regex.Replace(html,
        "(?<opening><(?<tag>tr|div)\\b[^>]*\\bid=\"(?:athleteLoadError|chronologicalAgeContainer|crowdAgeContainer|yourGuessContainer|lowestBortzAgeContainer|lowestPhenoAgeContainer|bortzPaceOfAgingContainer|paceOfAgingContainer|bortzAgeReductionContainer|ageReductionContainer|athleteRankContainer|athleteGenerationContainer)\"[^>]*\\bhidden(?=[\\s>])[^>]*>)(?<content>.*?)(?<closing></\\k<tag>>)",
        match => match.Groups["opening"].Value + "<template data-profile-inactive>" +
            match.Groups["content"].Value + "</template>" + match.Groups["closing"].Value,
        RegexOptions.Singleline);

    public static string SetContent(string html, string id, string content)
    {
        var attribute = $"id=\"{id}\"";
        var index = html.IndexOf(attribute, StringComparison.Ordinal);
        if (index < 0) return html;

        // Template IDs are unique. Start at the containing tag instead of matching every tag on the page.
        if (index > 0 && char.IsWhiteSpace(html[index - 1]) &&
            html.IndexOf(attribute, index + attribute.Length, StringComparison.Ordinal) < 0)
        {
            var afterPreviousTag = html.LastIndexOf('>', index) + 1;
            var opening = html.IndexOf('<', afterPreviousTag, index - afterPreviousTag);
            if (opening >= 0)
            {
                var match = TemplateElement().Match(html, opening);
                var body = match.Groups["body"];
                if (match.Success && index + attribute.Length <= body.Index)
                    return string.Concat(html.AsSpan(0, body.Index), content, html.AsSpan(body.Index + body.Length));
            }
        }

        return Regex.Replace(html,
            $"(?<opening><(?<tag>[a-z][a-z0-9]*)\\b[^>]*\\bid=\"{Regex.Escape(id)}\"[^>]*>).*?(?<closing></\\k<tag>>)",
            match => match.Groups["opening"].Value + content + match.Groups["closing"].Value, RegexOptions.Singleline);
    }

    [GeneratedRegex(@"\G<(?<tag>[a-z][a-z0-9]*)\b[^>]*>(?<body>.*?)</\k<tag>>", RegexOptions.Singleline)]
    private static partial Regex TemplateElement();

    private static string ShowRow(string html, string id) => Regex.Replace(html,
        $"(<[^>]*\\bid=\"{Regex.Escape(id)}\"[^>]*?) hidden(?=[\\s>])", "$1");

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

    private static int FindRank(IEnumerable<PublicAthlete> order, string slug, int beforeRank = int.MaxValue)
    {
        var rank = 0;
        foreach (var athlete in order)
        {
            if (++rank >= beforeRank) break;
            if (athlete.Row.Slug == slug) return rank;
        }
        return 0;
    }

    private static string PopulatePace(string html, string id, double? pace, IEnumerable<PublicAthlete> order, string slug)
    {
        if (pace is not double value || !double.IsFinite(value)) return html;
        html = ShowRow(html, id + "Container");
        html = SetContent(html, id, PublicHtmlFormat.Fixed(value, 2));
        var rank = FindRank(order, slug);
        return SetContent(html, id + "Rank", rank > 0 ? $"#{rank}" : "");
    }

    private static string FlagLink(FlagRouteInfo flag) => $"<a class=\"league-link\" href=\"{Encode(flag.Path)}\">{Encode(flag.Name)}</a>";

    private static string LeagueStanding(string label, int rank) =>
        string.IsNullOrWhiteSpace(label) ? "" : Standing(rank, LeagueLink(label));

    private static string LeagueLink(string label)
    {
        var slug = PublicLeaderboardSnapshot.LeagueFilters.FirstOrDefault(pair => pair.Value.Equals(label, StringComparison.OrdinalIgnoreCase)).Key;
        return slug is null ? Encode(label) : $"<a class=\"league-link\" href=\"/league/{slug}\">{Encode(label)}</a>";
    }

    private static string Standing(int rank, string label)
    {
        var podium = rank <= 3 ? $" data-standing-place=\"{rank}\"" : "";
        return $"<span class=\"standing-rank\"{podium}>#{rank}</span> {label}";
    }

    private static string PopulateLink(string html, string id, string? value)
    {
        var candidate = value?.Trim() ?? "";
        if (!candidate.Contains("://", StringComparison.Ordinal)) candidate = "https://" + candidate;
        var valid = !string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith('@') &&
            Uri.TryCreate(candidate, UriKind.Absolute, out var url) && (url.Scheme == "https" || url.Scheme == "http");
        return html.Replace($"id=\"{id}\" href=\"#\"", valid
            ? $"id=\"{id}\" href=\"{Encode(candidate)}\""
            : $"id=\"{id}\" href=\"#\" style=\"display:none;\"", StringComparison.Ordinal);
    }

    private static string RankingLink(string view, string name, int rank, string path) =>
        $"<a class=\"league-link\" data-competition=\"{view}\" href=\"{path}#rank-{rank}\" aria-label=\"{Encode(name)}{(view == "ultimate" ? "" : " League")} rank {rank}\"><span>{Encode(name)}</span><strong>#{rank}</strong></a>";

    private static string SignedProfile(double? value) => (value >= 0 ? "+" : "") + PublicHtmlFormat.Fixed(value);
    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
