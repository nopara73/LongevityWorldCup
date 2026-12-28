using System.Net;
using System.Text;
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
        var fields = new ProfileFields();
        var row = athlete.Row;
        var stats = athlete.Stats;
        html = html.Replace("id=\"detailsModal\" class=\"modal\"", "id=\"detailsModal\" class=\"modal\" style=\"display: block;\"", StringComparison.Ordinal);
        html = html.Replace("<div class=\"modal-content\">", $"<div class=\"modal-content\" data-server-rendered-profile=\"{Encode(row.RouteSlug)}\" data-athlete-slug=\"{Encode(row.RouteSlug)}\">", StringComparison.Ordinal);
        fields.Set("athleteName", Encode(row.DisplayName));
        fields.Set("stickyAthleteName", Encode(row.DisplayName));
        var why = athlete.Source["Why"]?.GetValue<string>() ?? "";
        fields.Set("athleteBio", Encode(why));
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
                fields.Set(id, "PRO");
                html = html.Replace($"id=\"{id}\"", $"id=\"{id}\" aria-label=\"Pro track\" title=\"Professional longevity athlete\"", StringComparison.Ordinal);
            }
        }

        if (ruling is not null)
        {
            if (ruling["Deceased"]?.GetValue<bool>() == true)
            {
                var name = Encode(row.DisplayName) + " <span class=\"profile-deceased\" role=\"img\" aria-label=\"Deceased\">†</span>";
                fields.Set("athleteName", name);
                fields.Set("stickyAthleteName", name);
            }
            html = html.Replace("id=\"athleteRuling\" hidden", "id=\"athleteRuling\"", StringComparison.Ordinal)
                .Replace(" data-ruling-link", $" data-ruling-link href=\"{Encode(ruling["Ruling"]!.GetValue<string>())}\"", StringComparison.Ordinal)
                .Replace("class=\"ruling-evidence\"", $"class=\"ruling-evidence\" href=\"{Encode(ruling["Evidence"]!.GetValue<string>())}\"", StringComparison.Ordinal)
                .Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" hidden", StringComparison.Ordinal)
                .Replace("<strong>Chronological age</strong>", "<strong>Age at last test</strong>", StringComparison.Ordinal);
            fields.Set("athleteDivision", Encode(row.Division));
            fields.Show("athleteGenerationContainer");
            fields.Set("athleteGeneration", LeagueLink(row.Generation));
            fields.Set("athleteFlag", FlagRouteCatalog.TryCreate(row.Flag, out var flag)
                ? FlagLink(flag) : Encode(row.Flag));
        }
        else
        {
            html = PopulateStandings(html, fields, snapshot, row);
        }

        var completedAge = stats.DobUtc is DateTime dob ? today.Year - dob.Year - (today.Date < dob.AddYears(today.Year - dob.Year) ? 1 : 0) : 0;
        return PopulateStats(html, fields, snapshot, athlete, completedAge);
    }

    private static string PopulateStandings(string html, ProfileFields fields, PublicLeaderboardSnapshot snapshot, LeaderboardSnapshotRow row)
    {
        if (BetterStanding(snapshot, row) is not { } best)
            fields.Set("athleteName", Encode(row.DisplayName) + $"<span class=\"modal-rank-text\"> (#{row.Rank})</span>");
        else
        {
            fields.Set("athleteRankings",
                RankingLink("ultimate", "Ultimate League", row.Rank, "/leaderboard") +
                RankingLink(best.View == "improvement" ? "pheno-improvement" : best.View, best.Label, best.Rank, $"/league/{best.View}"));
            html = html.Replace("id=\"athleteRankings\" aria-label=\"Competition rankings\" hidden", "id=\"athleteRankings\" aria-label=\"Competition rankings\"", StringComparison.Ordinal);
        }

        // The best-rank badge and personalized/chart sections are populated by
        // the existing client. Do not publish a provisional or guessed best rank.
        html = html.Replace("id=\"athleteRankContainer\"", "id=\"athleteRankContainer\" data-profile-pending hidden", StringComparison.Ordinal);
        // Cohort places use the same ordered snapshot and tie breakers as the league pages.
        var ahead = snapshot.Athletes.Take(row.Rank - 1);
        fields.Set("athleteDivision", LeagueStanding(row.Division, ahead.Count(a => a.Row.Division == row.Division) + 1));
        if (!string.IsNullOrWhiteSpace(row.Generation))
        {
            fields.Show("athleteGenerationContainer");
            fields.Set("athleteGeneration", LeagueStanding(row.Generation, ahead.Count(a => a.Row.Generation == row.Generation) + 1));
        }
        var flagRank = FlagRouteCatalog.TryCreate(row.Flag, out var flag)
            ? ahead.Count(a => FlagRouteCatalog.TryCreate(a.Row.Flag, out var other) && other.Slug == flag.Slug) + 1 : 0;
        fields.Set("athleteFlag", flagRank > 0 ? Standing(flagRank, FlagLink(flag!, flagRank)) : "");
        return html;
    }

    private static string PopulateStats(string html, ProfileFields fields, PublicLeaderboardSnapshot snapshot, PublicAthlete athlete, int completedAge)
    {
        var row = athlete.Row;
        var stats = athlete.Stats;
        fields.Set("chronologicalAge", completedAge.ToString(System.Globalization.CultureInfo.InvariantCulture));
        fields.Set("lowestPhenoAge", PublicHtmlFormat.Fixed(stats.LowestPhenoAge));
        fields.Set("ageReduction", SignedProfile(stats.AgeReduction));
        fields.Set("ageReductionPercent", PublicHtmlFormat.Fixed(stats.PhenoRankResult?.AgeReductionPercent));
        if (stats.PhenoPaceOfAging is not double phenoPace || !double.IsFinite(phenoPace))
            html = html.Replace("id=\"ageReductionShare\"", "id=\"ageReductionShare\" hidden", StringComparison.Ordinal);
        fields.Set("ageReductionAccelerationLabel", stats.AgeReduction < 0 ? "Pheno Age reduction" : "Pheno Age acceleration");
        if (stats.LowestPhenoAge is double phenoAge && double.IsFinite(phenoAge))
            fields.Show("lowestPhenoAgeContainer");
        if (stats.AgeReduction is double phenoReduction && double.IsFinite(phenoReduction))
            fields.Show("ageReductionContainer");
        PopulatePace(fields, "paceOfAging", stats.PhenoPaceOfAging, snapshot.Athletes
            .OrderByDescending(a => a.Stats.PhenoPaceOfAging is double pace && double.IsFinite(pace)
                ? (1 - pace) * 100 : double.NegativeInfinity), row, "/leaderboard?sort=phenoPace", "Pheno pace of aging");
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
                html = html.Replace("id=\"bortzAgeReductionShare\"", "id=\"bortzAgeReductionShare\" hidden", StringComparison.Ordinal);
            fields.Set("bortzAgeReductionAccelerationLabel", stats.BortzAgeReduction < 0 ? "Bortz Age reduction" : "Bortz Age acceleration");
        }
        PopulatePace(fields, "bortzPaceOfAging", stats.BortzPaceOfAging, snapshot.Athletes
            .Where(a => a.Stats.BortzPaceOfAging is double pace && double.IsFinite(pace))
            .OrderBy(a => a.Stats.BortzPaceOfAging), row, "/leaderboard?sort=pace", "Bortz pace of aging");
        if (stats.CrowdCount > 0 && stats.CrowdAge is double crowdAge && double.IsFinite(crowdAge))
        {
            fields.Show("crowdAgeContainer");
            fields.Show("notEmptyCrowdAgeContainer");
            fields.Set("crowdAge", PublicHtmlFormat.Fixed(crowdAge, 0));
            fields.Set("crowdCount", stats.CrowdCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return DeferHiddenContent(fields.Apply(PopulateAgeLanes(html, stats)));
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

    // Fill the profile in document order. Each edit refers to the original
    // template, so athlete text can never become a later replacement target.
    private sealed class ProfileFields
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        private readonly HashSet<string> _shown = new(StringComparer.Ordinal);

        public void Set(string id, string content) => _values[id] = content;
        public void Show(string id) => _shown.Add(id);

        public string Apply(string html)
        {
            var result = new StringBuilder(html.Length);
            var offset = 0;
            foreach (Match attribute in TemplateId().Matches(html))
            {
                if (attribute.Index < offset) continue;
                var id = attribute.Groups["id"].Value;
                if (_shown.Contains(id) && attribute.Groups["hidden"] is { Success: true } hidden)
                {
                    result.Append(html, offset, hidden.Index - offset);
                    offset = hidden.Index + hidden.Length;
                }

                if (!_values.TryGetValue(id, out var content)) continue;
                var opening = html.LastIndexOf('<', attribute.Index);
                if (opening < 0) continue;
                var body = TemplateElement().Match(html, opening).Groups["body"];
                if (!body.Success || body.Index < offset) continue;
                result.Append(html, offset, body.Index - offset).Append(content);
                offset = body.Index + body.Length;
            }
            return result.Append(html, offset, html.Length - offset).ToString();
        }
    }

    [GeneratedRegex("""\sid="(?<id>[\w-]+)"(?:[^>]*?(?<hidden> hidden)(?=[\s>]))?""")]
    private static partial Regex TemplateId();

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

    private static void PopulatePace(ProfileFields fields, string id, double? pace, IEnumerable<PublicAthlete> order, LeaderboardSnapshotRow row,
        string board, string name)
    {
        if (pace is not double value || !double.IsFinite(value)) return;
        fields.Show(id + "Container");
        fields.Set(id, PublicHtmlFormat.Fixed(value, 2));
        var rank = FindRank(order, row.Slug);
        fields.Set(id + "Rank", rank > 0
            ? $"<a class=\"league-link\" href=\"{Encode(BoardPlace(board, rank, row.AthletePath))}\" aria-label=\"{name} rank {rank}\">#{rank}</a>" : "");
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
        $"<a class=\"league-link\" data-competition=\"{view}\" href=\"{BoardPlace(path, rank)}\" aria-label=\"{Encode(name)}{(view == "ultimate" ? "" : " League")} rank {rank}\"><span>{Encode(name)}</span><strong>#{rank}</strong></a>";

    private static string SignedProfile(double? value) => (value >= 0 ? "+" : "") + PublicHtmlFormat.Fixed(value);
    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
