using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LongevityWorldCup.Website.Business;

/// <summary>One decision removes all affected results together. The source profiles stay intact.</summary>
public sealed record CompetitionRuling(
    Guid Id, string Permalink, string Evidence, string Title, string Incident, string Finding, params CompetitionRuling.Athlete[] Disqualified)
{
    public sealed record Athlete(string Slug, bool Deceased = false);
    public sealed record RestoredBadge(
        [property: JsonPropertyName("BadgeLabel")] string BadgeLabel,
        [property: JsonPropertyName("LeagueCategory")] string LeagueCategory,
        [property: JsonPropertyName("LeagueValue")] string? LeagueValue,
        [property: JsonPropertyName("Place")] int? Place);

    public sealed record Restoration(
        [property: JsonPropertyName("AthleteSlug")] string AthleteSlug,
        [property: JsonPropertyName("Rank")] int? Rank,
        [property: JsonPropertyName("PhenoRank")] int? PhenoRank,
        [property: JsonPropertyName("Badges")] RestoredBadge[] Badges);

    internal const string Amendment = "/ruleset#the-macleod-amendment";
    private string SearchAliases { get; init; } = "";

    internal static readonly CompetitionRuling MacLeod = new(
        new Guid("c48e8a25-8ee9-4b98-9a01-e548d0c47cba"),
        "/history#2026-december---the-macleod-ruling",
        "https://www.youtube.com/watch?v=DegHehO_nfc",
        "Connor and Duncan MacLeod disqualified",
        "We regret to report that [mention](connor_macleod) (#1) was killed in a sword fight with [mention](duncan_macleod) (#2).",
        "we find that Connor struck first. Duncan’s initial reluctance to fight is clear. " +
        "So is the moment he could have walked away. He chose to stay and killed the only competitor ranked ahead of him.\n\n" +
        "Both athletes forfeit their results. Benjamin Garden returns to first place.",
        new Athlete("connor_macleod", Deceased: true), new Athlete("duncan_macleod"))
    {
        SearchAliases = "Highlanders MacLeods McLeods MacLoads"
    };

    internal bool Archive(JsonObject profile)
    {
        var slug = profile["AthleteSlug"]!.GetValue<string>();
        var outcome = Disqualified.FirstOrDefault(person => person.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));
        if (outcome is null) return false;
        profile["Disqualification"] = new JsonObject
        {
            ["Ruling"] = Permalink,
            ["SearchAliases"] = SearchAliases,
            ["Evidence"] = Evidence,
            ["Deceased"] = outcome.Deceased,
            ["AsOf"] = profile["Biomarkers"]?.AsArray().OfType<JsonObject>()
                .Select(panel => BiomarkerDraws.DateKey(panel["Date"])).Max(StringComparer.Ordinal)
        };
        return true;
    }

    internal void RecordOnWebsite(EventDataService events)
    {
        // Form submissions expire after two days. A ruling has a permanent event ID.
        events.CreateCustomEvent(Title,
            $"{Incident}\n\nUpon reviewing the [security footage]({Evidence}), {Finding} [Official ruling]({SitemapService.SiteBaseUrl}{Permalink})",
            deliveryTargets: new CustomEventDeliveryTargets(SendToWebpage: true, SendToSlack: false, SendToX: false,
                SendToThreads: false, SendToFacebook: false), permanentEventId: Id);
    }
}
