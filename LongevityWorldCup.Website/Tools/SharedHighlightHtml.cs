using System.Globalization;
using System.Net;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal static class SharedHighlightHtml
{
    internal static string Render(SharedHighlight highlight)
    {
        var headline = Linked(highlight.Sentence, highlight, rivals: true);
        if (highlight.Link is { } link) headline = $"""<a href="{Local(link)}">{headline}</a>""";
        var details = string.Concat(highlight.Details.Select(line => $"<p>{Linked(line, highlight)}</p>"));
        var date = highlight.OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

        return $"""
            <section class="shared-highlight" aria-labelledby="shared-highlight-title">
                {Portrait(highlight)}
                <div class="shared-highlight-byline">
                    <a class="shared-highlight-date"><time datetime="{highlight.OccurredAtUtc:O}">{date}</time> <i class="fa fa-arrow-down" aria-hidden="true"></i></a>
                    <button type="button" class="lwc-share-trigger" data-lwc-share data-share-url="{WebUtility.HtmlEncode(highlight.Path)}" data-share-title="{WebUtility.HtmlEncode(highlight.Headline)}" aria-label="Share" title="Share" aria-haspopup="dialog" aria-expanded="false"><i class="fa fa-share-nodes lwc-share-trigger__share" aria-hidden="true"></i></button>
                </div>
                <h2 id="shared-highlight-title">{headline}</h2>
                {details}
            </section>
            """;
    }

    // The mark an event wears on its portrait in the timeline.
    private static string Portrait(SharedHighlight highlight)
    {
        var (kind, icon) = highlight.Type switch
        {
            EventType.Joined => ("joined", "fa-user-plus"),
            EventType.NewRank or EventType.PhenoAgeTop10Change => ("rank", "fa-arrow-trend-up"),
            EventType.BadgeAward => ("badge", "fa-award"),
            EventType.BecamePro => ("pro", "fa-star"),
            EventType.BiologicalAgeImproved => ("younger", "fa-heart-pulse"),
            EventType.CrowdAgeTop10Change => ("crowd", "fa-users"),
            EventType.AgeImprovementTop10Change => ("improvement", "fa-chart-line"),
            EventType.DonationReceived => ("donation", "fa-gift"),
            EventType.AthleteCountMilestone => ("milestone", "fa-people-group"),
            _ => ("challenge", "fa-list-check")
        };
        if (highlight.AthleteSlug is not { } slug || !highlight.Profiles.TryGetValue(slug, out var profile) || Picture(profile) is not { } picture)
            return $"""<span class="shared-highlight-portrait shared-highlight-emblem" data-kind="{kind}"><i class="fa-solid {icon}" aria-hidden="true"></i></span>""";

        var place = highlight.Place is >= 1 and <= 3 ? $" data-place=\"{highlight.Place}\"" : "";
        var name = WebUtility.HtmlEncode(Name(highlight, slug));
        return $"""<a class="shared-highlight-portrait event-athlete-link avatar-link" href="{ProfilePath(slug)}" data-athlete-slug="{RouteSlug(slug)}" aria-label="{name}" title="{name}"><img class="avatar" data-lwc-image-role="athlete" src="{WebUtility.HtmlEncode(picture)}" alt="" width="104" height="104" fetchpriority="high"><span class="event-kind" data-kind="{kind}"{place} aria-hidden="true"><i class="fa-solid {icon}"></i></span></a>""";
    }

    private static string Linked(string text, SharedHighlight highlight, bool rivals = false) =>
        SharedHighlight.Names().Replace(WebUtility.HtmlEncode(text), match =>
        {
            var slug = match.Groups["slug"].Value;
            var name = match.Groups["name"].Value;
            if (highlight.Link is not null || !highlight.Profiles.TryGetValue(WebUtility.HtmlDecode(slug), out var profile)) return name;
            if (rivals && slug != highlight.AthleteSlug && Picture(profile) is { } picture)
            {
                // A line never breaks between a face and the name it belongs to.
                var words = name.Split(' ', 2);
                name = $"""<span class="shared-highlight-face"><img src="{WebUtility.HtmlEncode(picture)}" alt="" width="32" height="32">{words[0]}</span>{(words.Length > 1 ? " " + words[1] : "")}""";
            }
            return $"""<a class="event-athlete-link" href="{ProfilePath(slug)}" data-athlete-slug="{RouteSlug(slug)}">{name}</a>""";
        });

    private static string Name(SharedHighlight highlight, string slug) =>
        SharedHighlight.Names().Matches(highlight.Sentence).FirstOrDefault(match => match.Groups["slug"].Value == slug)?.Groups["name"].Value ?? "";

    private static string? Picture(System.Text.Json.Nodes.JsonObject profile) =>
        new[] { "ProfilePicLeaderboardThumb", "ProfilePicThumb", "ProfilePic" }
            .Select(key => profile[key]?.GetValue<string>()).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    // The page's script knows athletes by the slug in their address.
    private static string RouteSlug(string slug) => Uri.EscapeDataString(slug.Replace('_', '-'));

    private static string ProfilePath(string slug) => "/athlete/" + RouteSlug(slug);

    private static string Local(string url) =>
        WebUtility.HtmlEncode(url.StartsWith(SitemapService.SiteBaseUrl + "/", StringComparison.OrdinalIgnoreCase)
            ? url[SitemapService.SiteBaseUrl.Length..] : url);
}
