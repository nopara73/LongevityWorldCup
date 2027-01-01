using System.Globalization;
using System.Net;
using System.Text;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

public static class FlagLeaderboardHtmlRenderer
{
    internal const string DefaultPortrait = "{{ASSET_HD_LOGO_THUMB_SM}}";

    private static double Extent(FlagLeaderboardTeam team) =>
        Math.Max(team.Athletes.Sum(a => Math.Max(0, -a.EffectiveAgeReductionYears!.Value)),
            team.Athletes.Sum(a => Math.Max(0, a.EffectiveAgeReductionYears!.Value)));

    private static string Unit(double scale) => (100 / (scale > 0 ? scale : 1)).ToString("R", CultureInfo.InvariantCulture);

    // Render the actual return link with the first athlete row. Its rank comes
    // from the same competition without the country filter, even on mixed URLs.
    internal static string RenderStanding(PublicLeaderboardSelection selection, IQueryCollection query, string fallbackPortrait)
    {
        var teams = FlagLeaderboard.Build(selection.FlagField, selection.View);
        var team = teams.FirstOrDefault(candidate => candidate.Flag.Slug == selection.Flag!.Slug);
        if (team is null) return "";

        var path = selection.View == "ultimate" ? "/leaderboard" : "/league/" + selection.View;
        var parameters = query.Where(pair => pair.Key is "sort" or "dir" or "then" or "thenDir")
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        parameters["group"] = "flags";
        var filters = selection.ActiveFilters.Where(filter => filter.Group != "flag").Select(filter => filter.Value);
        var cohort = LeaderboardShareView.JoinFilters(filters);
        if (cohort.Length > 0) parameters["filters"] = cohort;

        var rank = team.Rank?.ToString(CultureInfo.InvariantCulture);
        var score = team.Rank.HasValue ? PublicHtmlFormat.Signed(team.Score, 2) : team.Athletes.Count + "/3";
        var label = team.Rank.HasValue ? "years total" : "to qualify";
        var url = path + QueryString.Create(parameters) + "#flag-team-" + team.Flag.Slug;
        var unit = Unit(teams.Where(other => other.View == team.View).Max(Extent));
        var portraits = string.Concat(team.Athletes.Select(a => $"<img src=\"{Portrait(a, fallbackPortrait)}\" alt=\"\" loading=\"lazy\">"));
        var pieces = new StringBuilder();
        var gains = 0d;
        var debt = Extent(team);
        foreach (var athlete in team.Athletes)
        {
            var value = athlete.EffectiveAgeReductionYears!.Value;
            if (value > 0) debt -= value;
            var start = value > 0 ? Math.Max(0, debt) : gains;
            pieces.Append(CultureInfo.InvariantCulture, $"<i style=\"--lwc-start:{start:R};--lwc-span:{Math.Abs(value):R}\"{(value > 0 ? " data-debt" : "")}></i>");
            if (value < 0) gains -= value;
        }
        return $"""
            <a class="flag-standing" id="flagStanding" href="{Encode(url)}" data-clock="{team.View}" style="--lwc-unit:{unit}%"
               aria-label="{rank ?? "Unranked"}. {Encode(team.Flag.Name)} · {score} {label}">
                <span class="flag-standing-rank" data-rank="{rank}">{rank ?? "—"}</span>
                <span class="flag-standing-icon" aria-hidden="true">{Icon(team.Flag.Name)}</span>
                <span class="flag-standing-strip" aria-hidden="true">{pieces}</span>
                <span class="flag-standing-faces" aria-hidden="true">{portraits}</span>
                <span class="flag-standing-score">{score} <small>{label}</small></span>
                <i class="fa-solid fa-arrow-right" aria-hidden="true"></i>
            </a>
            """;
    }

    public static string Render(IReadOnlyList<FlagLeaderboardTeam> teams, bool separateClocks = false, int? limit = null,
        string fallbackPortrait = DefaultPortrait, string resetHref = "/leaderboard")
    {
        var html = new StringBuilder();
        var previousSection = "";
        var scales = teams.GroupBy(team => team.View).ToDictionary(group => group.Key, group => group.Max(Extent));
        foreach (var team in teams.Take(limit ?? teams.Count))
        {
            var section = team.Rank.HasValue ? separateClocks ? team.View : "" : "incomplete";
            var isAmateur = section == "pheno";
            if (isAmateur && previousSection == "bortz")
                html.Append("<h3 class=\"flag-section-heading tier-separator tier-separator-cell\" aria-label=\"Start of Amateur track (Pheno Age) section\"><span class=\"tier-separator-label\">Amateur track |<a href=\"https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/pheno-age.pdf\" target=\"_blank\" rel=\"noopener\" class=\"tier-separator-link\">Pheno Age</a></span></h3>");
            else if (section == "incomplete" && section != previousSection)
                html.Append("<h3 class=\"flag-section-heading\">Incomplete teams</h3>");
            previousSection = section;
            var rank = team.Rank?.ToString() ?? "—";
            var unit = Unit(scales[team.View]);
            html.Append($"<details class=\"flag-team{(isAmateur ? " tier-amateur" : "")}\" id=\"flag-team-{team.Flag.Slug}\" data-clock=\"{team.View}\" data-flag=\"{Encode(team.Flag.Name)}\" style=\"--lwc-unit:{unit}%\">")
                .Append($"<summary title=\"{FlagLeaderboard.Label(team.View)}\"><span class=\"flag-team-rank\" data-rank=\"{team.Rank?.ToString() ?? ""}\" aria-label=\"{(team.Rank.HasValue ? "Rank " + rank : "Unranked")}\">{rank}</span>")
                .Append($"<span class=\"flag-team-name\"><span class=\"flag-team-icon\" aria-hidden=\"true\">{Icon(team.Flag.Name)}</span><span>{Encode(team.Flag.Name)}</span></span>")
                .Append("<span class=\"flag-team-portraits\" aria-hidden=\"true\">");
            foreach (var athlete in team.Athletes)
                html.Append($"<img src=\"{Portrait(athlete, fallbackPortrait)}\" data-athlete-name=\"{Encode(athlete.DisplayName)}\" alt=\"\" loading=\"lazy\">");
            html.Append($"</span><span class=\"flag-team-score\">{(team.Rank.HasValue ? PublicHtmlFormat.Signed(team.Score, 2) : team.Athletes.Count + "/3")} <small>{(team.Rank.HasValue ? "years total" : "to qualify")}</small></span><span class=\"flag-team-chevron\" aria-hidden=\"true\">⌄</span></summary><ol class=\"flag-team-athletes\" aria-label=\"Top {FlagLeaderboard.Label(team.View)} athletes for {Encode(team.Flag.Name)}\">");
            var place = 0;
            foreach (var athlete in team.Athletes)
            {
                place++;
                html.Append($"<li data-delta=\"{athlete.EffectiveAgeReductionYears!.Value.ToString("R", CultureInfo.InvariantCulture)}\"><a class=\"flag-athlete-link\" href=\"{Encode(athlete.AthletePath)}\"><span class=\"flag-athlete-rank\" title=\"Rank within this team\">{place}</span>")
                    .Append($"<img src=\"{Portrait(athlete, fallbackPortrait)}\" alt=\"\" loading=\"lazy\"><span class=\"flag-athlete-name\">{Encode(athlete.DisplayName)}<small>{athlete.Track}</small></span>")
                    .Append($"<span class=\"flag-athlete-metric\">{PublicHtmlFormat.Signed(athlete.EffectiveAgeReductionYears, 1)} <small>years</small></span></a></li>");
            }
            html.Append("</ol></details>");
        }
        return html.Length > 0 ? html.ToString()
            : $"<p class=\"flag-empty\"><span>No flags match this leaderboard.</span><a href=\"{Encode(resetHref)}\" class=\"show-all-athletes-btn\">Clear all</a></p>";
    }

    private static string Icon(string name) => FlagIconCatalog.GetCode(name) is { } code
        ? $"<span class=\"fi fi-{code}\"></span>" : "<i class=\"fas fa-flag\"></i>";

    private static string Portrait(LeaderboardSnapshotRow athlete, string fallback) => string.IsNullOrWhiteSpace(athlete.LeaderboardThumbnailUrl)
        ? fallback : Encode(athlete.LeaderboardThumbnailUrl);

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");
}
