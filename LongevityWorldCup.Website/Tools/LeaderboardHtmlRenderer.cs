using System.Globalization;
using System.Net;
using System.Text;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

public static class LeaderboardHtmlRenderer
{
    public const string ServerRenderedTbodyAttributes = "data-server-rendered=\"true\" aria-busy=\"false\"";

    public static string RenderLeagueTitle(string title)
    {
        var hidden = title.Length == 0 ? " hidden" : "";
        return $"""<h2 class="leaderboard-league-title" id="leaderboardLeagueTitle"{hidden}>{EncodeText(title)}</h2>""";
    }

    // Use the same keys as updateLeaderboardSelectionSummary so loading the
    // interactive board can enable the existing controls without moving rows.
    public static string ApplySelectionChips(string html, PublicLeaderboardSelection selection, string search)
    {
        var chips = new StringBuilder();
        void AddChip(string key, string label)
        {
            chips.Append($"<button type=\"button\" class=\"leaderboard-selection-chip\" data-chip-key=\"{EncodeAttribute(key)}\" disabled")
                .Append($" aria-label=\"Remove {EncodeAttribute(label)} filter\"><span>{EncodeText(label)}</span><span aria-hidden=\"true\">×</span></button>");
        }

        if (selection.ByFlag) AddChip("by-flag", "By Flag");
        var viewLabel = selection.View switch
        {
            "bortz" => "Bortz age", "pheno" => "Pheno age", "crowd" => "Crowd age",
            "improvement" => "Pheno improvement", "bortz-improvement" => "Bortz improvement", _ => ""
        };
        if (viewLabel.Length > 0) AddChip("view:" + selection.View, viewLabel);
        foreach (var (group, value) in selection.ActiveFilters)
            AddChip($"{group}:{value}", group == "leagueTrack" && value == "Professional" ? "Pro" : value);
        var filterCount = selection.ActiveFilters.Count + (selection.ByFlag ? 1 : 0) + (viewLabel.Length > 0 ? 1 : 0);
        if (filterCount > 0)
            html = html.Replace("class=\"sidebar-toggle\"",
                $"class=\"sidebar-toggle has-active-state\" data-filter-count=\"{filterCount}\" aria-description=\"{filterCount} active filter{(filterCount == 1 ? "" : "s")}\"", StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(search)) AddChip("search", $"Search: {search.Trim()}");
        if (chips.Length == 0) return html;

        return PublicProfileHtmlRenderer.SetContent(html, "leaderboardSelectionChips", chips.ToString())
            .Replace("id=\"leaderboardSelectionSummary\" hidden", "id=\"leaderboardSelectionSummary\"", StringComparison.Ordinal)
            .Replace("class=\"leaderboard-clear-all\" hidden", "class=\"leaderboard-clear-all\" disabled", StringComparison.Ordinal);
    }

    public static string RenderPodium(LeaderboardSnapshot snapshot, IReadOnlySet<string> visibleSlugs, IReadOnlyList<PublicAthlete> athletes)
    {
        var sb = new StringBuilder();
        foreach (var row in snapshot.Rows.Take(3))
        {
            var rankClass = new[] { "first", "second", "third" }[row.Rank - 1];
            var athlete = athletes.First(a => a.Row.Slug == row.Slug);
            var place = new[] { "1st Place", "2nd Place", "3rd Place" }[row.Rank - 1];
            var medal = row.Rank == 1 ? "" : row.Rank.ToString(CultureInfo.InvariantCulture);
            var blurred = visibleSlugs.Contains(row.Slug) ? "" : " blurred";
            sb.Append($"<div class=\"podium-item {rankClass}{blurred}\" data-athlete-name=\"{EncodeAttribute(row.AthleteName ?? row.DisplayName)}\">")
                .Append($"<div class=\"podium-rank\" role=\"img\" aria-label=\"{place}\" title=\"{place}\">{medal}</div>")
                .Append($"<a class=\"athlete-profile-link\" href=\"{EncodeAttribute(row.AthletePath)}\" aria-label=\"View stats of {EncodeAttribute(row.DisplayName)}\"><img src=\"{EncodeAttribute(row.LeaderboardThumbnailUrl)}\" alt=\"{EncodeAttribute(row.DisplayName)} portrait\" class=\"podium-portrait\" {PodiumPortraitLoading(row.Rank)}></a>")
                .Append($"<div class=\"name-row\"><a class=\"athlete-name\" href=\"{EncodeAttribute(row.AthletePath)}\" title=\"View stats of {EncodeAttribute(row.DisplayName)}\">{EncodeText(row.DisplayName)}</a></div>")
                .Append($"<div class=\"podium-score\"><span class=\"age-reduction\">{PublicHtmlFormat.Fixed(Math.Abs(row.EffectiveAgeReductionYears ?? 0), row.MetricDecimals)} years</span> reduced</div>")
                .Append(RenderPodiumLinks(athlete))
                .Append("<a class=\"podium-item-lower\" href=\"#contribute\" aria-label=\"Donate to the prize pool\" aria-busy=\"true\"><div class=\"btc-amount\">&nbsp;</div><div class=\"prize-money\">&mdash;</div></a></div>");
        }
        return sb.ToString();
    }

    private static string RenderPodiumLinks(PublicAthlete athlete)
    {
        var row = athlete.Row;
        var name = row.DisplayName;
        var links = new StringBuilder("<div class=\"podium-link-row\">");
        void AddLink(string? href, string kind, string label, string title)
        {
            if (href is null) return;
            links.Append($"<a href=\"{EncodeAttribute(href)}\" target=\"_blank\" rel=\"noopener\" class=\"personal-link-icon podium-{kind}-link\" aria-label=\"{EncodeAttribute(label)}\" title=\"{EncodeAttribute(title)}\"")
                .Append(kind == "media" ? " data-contact-glyph" : "").Append("></a>");
        }

        if (FlagRouteCatalog.TryCreate(row.Flag, out var flag))
        {
            var title = EncodeAttribute($"{flag.Name} leaderboard");
            links.Append($"<a href=\"{EncodeAttribute(flag.Path)}\" class=\"podium-flag-link\" title=\"{title}\" aria-label=\"{title}\">");
            if (FlagIconCatalog.GetCode(flag.Name) is { } code)
                links.Append($"<span class=\"fi fi-{code} lwc-flag-icon lwc-flag-tile\" aria-hidden=\"true\"></span>");
            else
            {
                var initial = flag.Name.EnumerateRunes().FirstOrDefault(Rune.IsLetterOrDigit, new Rune(flag.Slug[0]));
                links.Append($"<span class=\"lwc-flag-tile lwc-flag-tile--mono\" aria-hidden=\"true\">{Rune.ToUpperInvariant(initial)}</span>");
            }
            links.Append($"<span>{EncodeText(flag.Name)}</span></a>");
        }

        AddLink(PublicWebUrl(athlete.Source["PersonalLink"]?.ToString()), "personal", "Visit athlete's personal page", $"Visit personal page of {name}");
        var contact = row.MediaContact;
        if (contact.StartsWith('@'))
            links.Append($"<span class=\"media-contact-handle\" title=\"{EncodeAttribute($"Contact {name}")}\">{EncodeText(contact)}</span>");
        else if (PublicWebUrl(contact) is { } href)
            AddLink(href, "media", $"Contact {name}", $"Contact {name}");
        else if (!string.IsNullOrWhiteSpace(athlete.Source["MediaContact"]?.ToString()))
            // The public HTML omits email addresses. Keep the eventual touch target's footprint.
            links.Append("<span class=\"podium-contact-slot\" aria-hidden=\"true\"></span>");
        return links.Append("</div>").ToString();
    }

    private static string? PublicWebUrl(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value) || value.StartsWith('@') || value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;
        var candidate = value.StartsWith("//", StringComparison.Ordinal) ? "https:" + value
            : value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri.AbsoluteUri : null;
    }

    // The podium is the first thing a visitor looks at: its portraits load with the
    // document instead of waiting for lazy-load layout, the champion first.
    private static string PodiumPortraitLoading(int rank)
        => rank == 1
            ? "loading=\"eager\" fetchpriority=\"high\" decoding=\"async\""
            : "loading=\"eager\" decoding=\"async\"";

    internal static string RenderArchives(IReadOnlyList<ArchivedProfile> profiles, PublicLeaderboardSelection selection)
    {
        if (profiles.Count == 0) return "";
        var columns = 5 + selection.DisplayOrdering.Columns.Count();
        var html = new StringBuilder("<tfoot class=\"leaderboard-archives\" aria-label=\"Disqualified athletes\">");
        foreach (var profile in profiles)
        {
            var hidden = selection.Archives.Contains(profile) ? "" : " hidden";
            var track = profile.IsPro ? "Professional" : "Amateur";
            var name = EncodeText(profile.DisplayName);
            var portrait = IsGeneratedAssetUrl(profile.Thumbnail)
                ? $"<img loading=\"lazy\" src=\"{EncodeAttribute(profile.Thumbnail)}\" alt=\"\">" : "";
            var deceased = profile.Deceased ? " <span role=\"img\" aria-label=\"Deceased\">†</span>" : "";
            var details = string.Join(" · ", new[] { profile.Flag, profile.BirthYear is int year ? $"Born {year}" : "", profile.Generation }
                .Where(value => value.Length > 0));
            html.Append($"""
                <tr data-archive-slug="{EncodeAttribute(profile.Slug)}" data-generation="{EncodeAttribute(profile.Generation)}"
                    data-flag="{EncodeAttribute(profile.Flag)}" data-division="{EncodeAttribute(profile.Division)}"
                    data-exclusive-league="{EncodeAttribute(profile.ExclusiveLeague)}" data-track="{track}" data-aliases="{EncodeAttribute(profile.SearchAliases)}"{hidden}>
                    <td colspan="{columns}"><div class="archive-entry">
                        <a class="archive-profile" href="/athlete/{EncodeAttribute(profile.Slug.Replace('_', '-'))}">
                            {portrait}<span><span class="archive-name">{name}</span>{deceased}<small>{EncodeText(details)}</small></span>
                        </a>
                        <a class="archive-ruling" href="{EncodeAttribute(profile.Ruling)}" title="Read the official ruling" aria-label="{name} disqualified. Read the official ruling"><span>Disqualified</span></a>
                    </div></td>
                </tr>
                """);
        }
        return html.Append("</tfoot>").ToString();
    }

    public static string RenderRows(LeaderboardSnapshot snapshot, string metricLabel = "Age reduction", bool separateTracks = true,
        LeaderboardOrderState? ordering = null, LeaderboardSnapshot? scoreField = null)
    {
        ordering ??= new();
        if (snapshot.Rows.Count == 0)
        {
            return $"<tr class=\"no-results\"><td colspan=\"{5 + ordering.Columns.Count()}\"><div class=\"no-results-empty-state\"><p>No athletes match this leaderboard.</p><a href=\"/leaderboard\" class=\"show-all-athletes-btn\">Show all athletes</a></div></td></tr>";
        }

        var sb = new StringBuilder();
        var previousTier = "";
        // The homepage omits the podium and stops at ten. Keep the same scale as the complete standings.
        double? leading = scoreField is null ? null : scoreField.Rows.Min(row => row.EffectiveAgeReductionYears) ?? 0;
        // An order has its own podium: the first three values of the figure it
        // is ordered by, with equal values sharing a place.
        var lead = ordering.IsCustom ? ordering.Columns.FirstOrDefault(field => field.Key == ordering.Sort) : null;
        var position = 0;
        var place = 0;
        string? previousValue = null;
        foreach (var row in snapshot.Rows)
        {
            int? leadPlace = null;
            if (lead is not null)
            {
                var value = LeaderboardOrdering.Value(row, lead.Key);
                leadPlace = 0;
                if (!value.IsMissing)
                {
                    position++;
                    var text = LeaderboardOrdering.Format(value, lead);
                    if (text != previousValue) (place, previousValue) = (position, text);
                    leadPlace = place;
                }
            }
            if (separateTracks && !ordering.IsCustom && previousTier == "pro" && row.Tier == "amateur")
                sb.Append("<tr class=\"tier-separator\" aria-label=\"Start of Amateur track (Pheno Age) section\"><td colspan=\"5\" class=\"tier-separator-cell\"><span class=\"tier-separator-label\">Amateur track |<a href=\"https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/pheno-age.pdf\" target=\"_blank\" rel=\"noopener\" class=\"tier-separator-link\">Pheno Age</a></span></td></tr>");
            AppendRow(sb, row, metricLabel, ordering, leading, leadPlace);
            previousTier = row.Tier;
        }

        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, LeaderboardSnapshotRow row, string metricLabel, LeaderboardOrderState ordering, double? leading,
        int? leadPlace)
    {
        var tier = string.Equals(row.Tier, "pro", StringComparison.OrdinalIgnoreCase) ? "pro" : "amateur";
        var rank = row.Rank.ToString(CultureInfo.InvariantCulture);
        var athletePath = EncodeAttribute(row.AthletePath);
        var displayName = EncodeText(row.DisplayName);
        var ageReduction = EncodeText(PublicHtmlFormat.Signed(row.EffectiveAgeReductionYears, row.MetricDecimals) + " years");
        var thumbnail = IsGeneratedAssetUrl(row.LeaderboardThumbnailUrl)
            ? row.LeaderboardThumbnailUrl
            : null;

        sb.Append("<tr id=\"rank-")
            .Append(rank)
            .Append("\" class=\"tier-")
            .Append(tier)
            .Append("\" data-athlete-name=\"")
            .Append(EncodeAttribute(row.AthleteName ?? row.DisplayName))
            .Append('"');
        if (leading.HasValue)
        {
            var reach = leading < 0 && row.EffectiveAgeReductionYears is < 0 ? row.EffectiveAgeReductionYears.Value / leading.Value : 0;
            sb.Append(" style=\"--lb-reach:").Append(reach.ToString("0.###", CultureInfo.InvariantCulture)).Append('"');
        }
        sb.Append('>');
        sb.Append("<td class=\"rank-td\"><span class=\"rank\"");
        if (row.Rank is >= 1 and <= 3)
        {
            sb.Append(" data-place=\"").Append(rank).Append('"');
        }
        sb.Append('>')
            .Append(rank)
            .Append("</span></td>");
        sb.Append("<td class=\"athlete-td\">");
        if (!string.IsNullOrWhiteSpace(thumbnail))
        {
            sb.Append("<a class=\"portrait-wrapper athlete-profile-link\" href=\"")
                .Append(athletePath)
                .Append("\" aria-label=\"")
                .Append(EncodeAttribute($"View stats of {row.DisplayName}"))
                .Append("\"><img src=\"")
                .Append(EncodeAttribute(thumbnail))
                .Append("\" alt=\"")
                .Append(EncodeAttribute($"{row.DisplayName} portrait"))
                .Append("\" class=\"portrait\" loading=\"lazy\"></a>");
        }
        sb.Append("<div class=\"athlete-identity\"><a class=\"athlete-name\" href=\"")
            .Append(athletePath)
            .Append("\"><span class=\"athlete-name-content\">")
            .Append(displayName)
            .Append("</span></a><span class=\"athlete-name-links\"></span></div>");
        sb.Append("<div class=\"badge-section\"></div>");
        sb.Append("</td>");
        sb.Append("<td class=\"sponsor-td\"></td>");
        sb.Append("<td data-label=\"").Append(EncodeAttribute(metricLabel)).Append("\" class=\"age-reduction-td\"><span class=\"age-reduction\">")
            .Append(ageReduction)
            .Append("</span></td>");
        foreach (var field in ordering.Columns)
            sb.Append(LeaderboardOrderingHtmlRenderer.Cell(row, field, field.Key == ordering.Sort ? leadPlace : null));
        sb.Append("<td class=\"media-contact-td\">")
            .Append(RenderMediaContact(row))
            .Append("</td>");
        sb.Append("</tr>");
    }

    private static string RenderMediaContact(LeaderboardSnapshotRow row)
    {
        if (string.IsNullOrWhiteSpace(row.MediaContact))
        {
            return "";
        }

        var label = EncodeAttribute($"Contact {row.DisplayName}");
        if (row.MediaContact.StartsWith('@'))
            return $"<span class=\"media-contact-handle\" title=\"{label}\">{EncodeText(row.MediaContact)}</span>";

        var href = row.MediaContact.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   row.MediaContact.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? row.MediaContact
            : $"https://{row.MediaContact}";

        return $"<a href=\"{EncodeAttribute(href)}\" target=\"_blank\" rel=\"noopener\" class=\"media-contact\" data-contact-glyph aria-label=\"{label}\" title=\"{label}\"><i class=\"fas fa-link\" aria-hidden=\"true\"></i></a>";
    }

    private static bool IsGeneratedAssetUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url) &&
               url.StartsWith("/generated/", StringComparison.OrdinalIgnoreCase);
    }

    private static string EncodeText(string value)
    {
        return WebUtility.HtmlEncode(value ?? "");
    }

    private static string EncodeAttribute(string? value)
    {
        return WebUtility.HtmlEncode(value ?? "");
    }
}
