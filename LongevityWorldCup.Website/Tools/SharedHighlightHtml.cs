using System.Net;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

internal static class SharedHighlightHtml
{
    internal static string Render(SharedHighlight highlight)
    {
        var headline = highlight.Format(WebUtility.HtmlEncode(highlight.Sentence), athlete => Linked(athlete, highlight.Actor));
        if (highlight.Link is { } link) headline = $"""<a href="{WebUtility.HtmlEncode(link)}">{headline}</a>""";
        var details = highlight.Group is { } group
            ? $"""<ol class="shared-highlight-awards">{string.Concat(group.Awards.Select(Award))}</ol>"""
            : string.Concat(highlight.Details.Select(line => $"<p>{WebUtility.HtmlEncode(line)}</p>"));

        return $"""
            <section class="shared-highlight" aria-labelledby="shared-highlight-title">
                {Portrait(highlight)}
                <div class="shared-highlight-byline">
                    <a class="shared-highlight-date"><time datetime="{highlight.OccurredAtUtc:O}">{highlight.Date}</time> <i class="fa fa-arrow-down" aria-hidden="true"></i></a>
                    <button type="button" class="lwc-share-trigger" data-lwc-share data-share-url="{WebUtility.HtmlEncode(highlight.Path)}" data-share-title="{WebUtility.HtmlEncode(highlight.Headline)}" aria-label="Share" title="Share" aria-haspopup="dialog" aria-expanded="false"><i class="fa fa-share-nodes lwc-share-trigger__share" aria-hidden="true"></i></button>
                </div>
                <h2 id="shared-highlight-title">{headline}</h2>
                {details}
            </section>
            """;
    }

    private static string Award(BadgeBurst.Award award)
    {
        var medal = BadgeMedal.For(award);
        var family = medal.Shape switch
        {
            MedalShape.Disc => "rank",
            MedalShape.PaceTile => "pace",
            MedalShape.Hexagon => "domain",
            _ => "utility"
        };
        var rarity = medal.Rarity == MedalRarity.None ? "" : $" data-badge-rarity=\"{medal.Rarity.ToString().ToLowerInvariant()}\"";
        var gradient = $"linear-gradient(135deg, #{medal.From.ToHex()}, #{medal.To.ToHex()})".ToLowerInvariant();
        var description = WebUtility.HtmlEncode(award.Description);
        return $"""
            <li>
                <button type="button" class="badge-class badge-family-{family}" style="--badge-bg:{gradient};background:var(--badge-bg)"{rarity} aria-haspopup="dialog" aria-label="{description}" title="{description}"><i class="fa fa-{medal.Icon}" aria-hidden="true"></i></button>
                <noscript>{description}</noscript>
            </li>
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
        if (highlight.Actor is not { Thumbnail: { Length: > 0 } picture } actor)
            return $"""<span class="shared-highlight-portrait shared-highlight-emblem" data-kind="{kind}"><i class="fa-solid {icon}" aria-hidden="true"></i></span>""";

        var place = highlight.Place is >= 1 and <= 3 ? $" data-place=\"{highlight.Place}\"" : "";
        var slug = actor.Slug;
        var name = WebUtility.HtmlEncode(actor.Name);
        return $"""<a class="shared-highlight-portrait event-athlete-link avatar-link" href="{ProfilePath(slug)}" data-athlete-slug="{RouteSlug(slug)}" aria-label="{name}" title="{name}"><img class="avatar" data-lwc-image-role="athlete" src="{WebUtility.HtmlEncode(picture)}" alt="" width="104" height="104" fetchpriority="high"><span class="event-kind" data-kind="{kind}"{place} aria-hidden="true"><i class="fa-solid {icon}"></i></span></a>""";
    }

    private static string Linked(SharedHighlight.Athlete athlete, SharedHighlight.Athlete? actor)
    {
        var name = WebUtility.HtmlEncode(athlete.Name);
        if (!athlete.HasProfile) return name;
        if (athlete.Slug != actor?.Slug && athlete.Thumbnail is { Length: > 0 } picture)
        {
            var words = name.Split(' ', 2);
            name = $"""<span class="shared-highlight-face"><img src="{WebUtility.HtmlEncode(picture)}" alt="" width="32" height="32">{words[0]}</span>{(words.Length > 1 ? " " + words[1] : "")}""";
        }
        return $"""<a class="event-athlete-link" href="{ProfilePath(athlete.Slug)}" data-athlete-slug="{RouteSlug(athlete.Slug)}">{name}</a>""";
    }

    // The page's script knows athletes by the slug in their address.
    private static string RouteSlug(string slug) => Uri.EscapeDataString(slug.Replace('_', '-'));

    private static string ProfilePath(string slug) => "/athlete/" + RouteSlug(slug);
}
