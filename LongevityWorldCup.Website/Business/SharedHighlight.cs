using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>A public highlight, using the same wording as its feed entry.</summary>
internal sealed partial record SharedHighlight(string Id, EventType Type, DateTime OccurredAtUtc, string Sentence)
{
    internal sealed record Athlete(string Slug, string Name, bool HasProfile, string? Portrait, string? Thumbnail);
    internal BadgeBurst? Group { get; init; }
    internal string Path => Group?.Path ?? "/events?event=" + Uri.EscapeDataString(Id);
    internal string Date => OccurredAtUtc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    internal string Headline => Format(Sentence, athlete => athlete.Name);
    internal string Description => string.Join(" · ", new[] { Date + " UTC" }.Concat(Details));
    internal IReadOnlyList<string> Details { get; init; } = [];
    internal string? Link { get; init; }
    internal Athlete? Actor { get; init; }
    internal int? Place { get; init; }
    internal string[]? PlacementLines => Place is int place && Actor is { } actor
        ? EventFeedText.RankLines(actor.Name, place, Mentions.ElementAtOrDefault(1)?.Name) : null;
    private IReadOnlyList<Athlete> Mentions { get; init; } = [];

    // Only the actor and previous holder can be mentioned. Keep their names out of
    // the template until after the feed's lines, links and mentions have been parsed.
    [GeneratedRegex("\uE000([01])\uE001")]
    private static partial Regex Mention();

    internal string Format(string template, Func<Athlete, string> render) => Mention().Replace(template, match =>
    {
        var index = match.Groups[1].Value[0] - '0';
        return index < Mentions.Count ? render(Mentions[index]) : match.Value;
    });

    private static Athlete Resolve(string key, JsonObject? profile)
    {
        var name = profile?["DisplayName"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(name)) name = profile?["Name"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(name)) name = EventFeedText.AthleteNames([])(key);
        var portrait = profile?["ProfilePic"]?.GetValue<string>();
        var thumbnail = profile?["ProfilePicLeaderboardThumb"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(thumbnail)) thumbnail = profile?["ProfilePicThumb"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(thumbnail)) thumbnail = portrait;
        return new(key, name.Trim(), profile is not null, portrait, thumbnail);
    }

    internal static SharedHighlight Create(BadgeBurst group, JsonObject profile)
    {
        var actor = Resolve(group.AthleteSlug, profile);
        return new(group.Id, EventType.BadgeAward, group.OccurredAtUtc, group.Headline("\uE0000\uE001"))
        {
            Group = group,
            Actor = actor,
            Mentions = [actor],
            Details = group.Awards.Select(award => award.Description).ToArray()
        };
    }

    internal static SharedHighlight? Create(EventItem item, Func<string, JsonObject?> profileFor)
    {
        if (!item.VisibleOnWebsite || item.Type is EventType.General or EventType.CustomEvent) return null;
        var mentions = new List<Athlete>(2);
        var text = EventFeedText.Describe(item, mention =>
        {
            var key = AthleteSlug.Normalize(mention);
            var profile = profileFor(key);
            mentions.Add(Resolve(key, profile));
            return $"\uE000{mentions.Count - 1}\uE001";
        });
        var lines = (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return null;

        var hasLink = item.Type is EventType.DonationReceived or EventType.AthleteCountMilestone
            && lines[^1].StartsWith(SitemapService.SiteBaseUrl + "/", StringComparison.OrdinalIgnoreCase);
        return new SharedHighlight(item.Id, item.Type, item.OccurredAtUtc, lines[0].TrimEnd('.'))
        {
            Details = lines[1..(hasLink ? ^1 : ^0)],
            Link = hasLink ? lines[^1][SitemapService.SiteBaseUrl.Length..] : null,
            Actor = EventHelpers.TryExtractSlug(item.Text, out _) ? mentions.FirstOrDefault() : null,
            Place = item.Type == EventType.NewRank && EventHelpers.TryExtractRank(item.Text, out var rank) ? rank : null,
            Mentions = mentions
        };
    }
}
