using System.Globalization;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;
using BadgeAward = (string AthleteSlug, System.DateTime OccurredAtUtc, string BadgeLabel,
    string LeagueCategory, string? LeagueValue, int? Place, bool BecameSoloOwner,
    string? ReplacedSlug, System.Collections.Generic.IReadOnlyList<string>? ReplacedSlugs);

namespace LongevityWorldCup.Website.Business;

public sealed partial class EventDataService
{
    public void CreateBadgeAwardEvents(IEnumerable<BadgeAward> items, bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceBadgeAward)
    {
        ArgumentNullException.ThrowIfNull(items);
        WriteBadgeAwards(items.ToArray(), null, skipIfExists, defaultRelevance);
    }

    internal void WriteBadgeAwards(IReadOnlyList<BadgeAward> items, Action<SqliteConnection, SqliteTransaction>? storeAwards,
        bool skipIfExists = true, double defaultRelevance = DefaultRelevanceBadgeAward)
    {
        var podcastEvents = new List<(string Id, string Text)>();
        WriteCompetitionEvents((sqlite, tx) =>
        {
            // DatabaseManager can replay a busy transaction. Only send Events
            // created by the attempt that actually committed.
            podcastEvents.Clear();
            storeAwards?.Invoke(sqlite, tx);
            if (items.Count == 0) return;

            using var insert = PrepareProgressInsert(sqlite, tx, EventType.BadgeAward, skipIfExists, defaultRelevance);
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.AthleteSlug) || string.IsNullOrWhiteSpace(item.BadgeLabel) ||
                    string.IsNullOrWhiteSpace(item.LeagueCategory)) continue;

                var text = BadgeAwardText(item);
                var id = InsertProgressEvent(insert, item.OccurredAtUtc, text);
                if (id is not null && EventHelpers.NormalizeBadgeLabel(item.BadgeLabel).Equals("Podcast", StringComparison.OrdinalIgnoreCase))
                    podcastEvents.Add((id, text));
            }
        });

        if (_enableEventDispatch && podcastEvents.Count > 0)
        {
            var sentXIds = new List<string>();
            var sentThreadsIds = new List<string>();
            foreach (var (id, text) in podcastEvents)
            {
                var sentX = _xEvents.TrySendEventAsync(EventType.BadgeAward, text).GetAwaiter().GetResult();
                if (sentX)
                    sentXIds.Add(id);

                var sentThreads = _threadsEvents.TrySendEventAsync(EventType.BadgeAward, text).GetAwaiter().GetResult();
                if (sentThreads)
                    sentThreadsIds.Add(id);
            }

            MarkEventsXProcessed(sentXIds);
            MarkEventsThreadsProcessed(sentThreadsIds);
        }
    }

    private static string BadgeAwardText(BadgeAward item)
    {
        var place = item.Place?.ToString(CultureInfo.InvariantCulture) ?? "";
        var text = $"slug[{item.AthleteSlug}] badge[{item.BadgeLabel}] cat[{item.LeagueCategory}] val[{item.LeagueValue}] place[{place}]";
        if (item.BecameSoloOwner) text += " solo[1]";
        if (!string.IsNullOrWhiteSpace(item.ReplacedSlug)) return $"{text} prev[{item.ReplacedSlug}]";
        return item.ReplacedSlugs is { Count: > 0 } ? $"{text} prevs[{string.Join(",", item.ReplacedSlugs)}]" : text;
    }
}
