using System.Globalization;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

public static class InstagramPost
{
    public const int MaxCaptionLength = 2200;
    public const int MaxAltTextLength = 1000;

    internal static string HighlightText(EventItem item, Func<string, string> resolveAthlete)
    {
        if (item.Type == EventType.DonationReceived)
            return DonationReceivedPost.TryGetAmountSatoshis(item.Text, out var sats)
                ? FormattableString.Invariant($"{sats:N0} {(sats == 1 ? "sat" : "sats")} donated to the Longevity World Cup.\n\n90% goes to the prize pool. The other 10% covers costs.")
                : "";
        if (item.Type == EventType.AthleteCountMilestone)
            return ThreadsMessageBuilder.ForEventText(item.Type, item.Text, resolveAthlete).Split("https://")[0].TrimEnd();
        if (item.Type != EventType.NewRank || !EventHelpers.TryExtractTop10Rank(item.Text, out var rank) ||
            !EventHelpers.TryExtractSlug(item.Text, out var slug)) return "";
        var movement = EventHelpers.TryExtractPreviousPlace(item.Text, out var previous) && previous > rank
            ? FormattableString.Invariant($"went from #{previous} to #{rank} overall")
            : rank == 1 ? "took the overall lead" : FormattableString.Invariant($"is now #{rank} overall");
        return $"{resolveAthlete(slug)} {movement}.";
    }

    // Several top-three changes can arrive together. One card already
    // shows all three places, so don't repeat it at the next daily slot.
    internal static string? PodiumKey(EventItem item, PublicLeaderboardSnapshot field) =>
        item.Type == EventType.NewRank && EventHelpers.TryExtractTop10Rank(item.Text, out var rank) && rank <= 3
            ? "instagram-standings:" + string.Join('|', field.UltimateRows.Take(3).Select(row => row.Slug))
            : null;

    internal static string Podium(EventItem item, InstagramAthleteCard card, Func<string, string> name,
        PublicLeaderboardSnapshot board, IEnumerable<EventItem> titles)
    {
        var headline = HighlightText(item, name);
        if (!EventHelpers.TryExtractSlug(item.Text, out var slug)) return headline;
        var rank = card.Featured.Rank;
        if (rank == 1 && card.Podium.Count >= 2 && card.Podium[0].Clock == card.Podium[1].Clock &&
            card.Podium[0].Result is { } winner && card.Podium[1].Result is { } second &&
            second.AgeReduction - winner.AgeReduction is > 0 and var gap)
        {
            var margin = XRacePosts.Margin(gap);
            headline = $"{name(slug)} leads {card.Podium[1].Name} by {margin} in the Ultimate League.";
        }

        foreach (var e in titles)
        {
            if (e.Type != EventType.BadgeAward || !e.VisibleOnWebsite ||
                !InstagramSpotlight.SameUpdate(item, e) ||
                !EventHelpers.TryExtractSlug(e.Text, out var holder) || holder != slug ||
                SocialHeadline.For(e.Type, e.Text).Tier != SocialHeadlineTier.LeagueTitle ||
                !EventHelpers.TryExtractCategory(e.Text, out var category) ||
                !EventHelpers.TryExtractValue(e.Text, out var value) ||
                SocialPostLinks.LeagueContextSlug(category, value) is not { } league ||
                board.Standing(slug, league)?.Rank != 1) continue;
            var title = category switch
            {
                "Generation" when value == "Silent Generation" => "in the Silent Generation",
                "Generation" when value == "16th Century" => null,
                "Generation" => $"among {value}",
                _ => $"in the {SocialPostLinks.LeagueDisplay(category, value)}"
            };
            if (title is null) continue;
            return rank == 1 ? $"{headline}\n\n#1 {title}." : $"{headline.TrimEnd('.')} and #1 {title}.";
        }
        return headline;
    }

    // A UTF-16 budget is conservative for Instagram's character limit and never
    // splits an emoji, combining sequence, or surrogate pair at the boundary.
    public static string Truncate(string text, int limit)
    {
        if (text.Length <= limit) return text;
        if (limit <= 0) return "";
        var end = 0;
        foreach (var start in StringInfo.ParseCombiningCharacters(text))
        {
            if (start > limit - 1) break;
            end = start;
        }
        return text[..end].TrimEnd() + "…";
    }

    public static CustomEventSocialPlan BuildPlan(string eventId, string rawText, Func<string, string>? resolveName, bool visibleOnWebsite)
    {
        rawText = CustomEventArtwork.ApplyCreditMention(rawText, SocialPlatform.Instagram);
        var plan = CustomEventSocialComposer.BuildPlan(eventId, rawText, MaxCaptionLength, resolveName,
            includeEventUrl: visibleOnWebsite, truncate: Truncate);
        // A single hyperlink can itself exceed the whole caption budget. Keep
        // readable copy on the image post instead of emitting a broken URL.
        var caption = plan.PostText.Length <= MaxCaptionLength ? plan.PostText
            : Truncate(string.IsNullOrWhiteSpace(plan.TitleText) ? plan.BodyText : plan.TitleText, MaxCaptionLength);
        return plan with { Mode = CustomEventPostMode.Image, PostText = caption };
    }
}
