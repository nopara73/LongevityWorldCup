using System.Text.Json;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed record TimelineEntry(string? Id, string Type, DateTime Date, string? Name, string Url,
    string? TestDate, int? Season, double Relevance);
internal sealed record EventList(string Kind, string Title, string Source, int Offset, int Total, IEnumerable<TimelineEntry> Rows);

internal sealed partial class PluginQueries
{
    // Public Event history uses the API's publication gate. TestResultAccepted is
    // deliberately available only in the matching athlete's own timeline.
    private EventList Timeline(JsonElement args, int offset)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var year = args.Number("year", 0);
        if (args.TryGetProperty("year", out _) && (year < 1900 || year > now.Year))
            throw new PluginInputException("Choose an Event year through the current year.");
        var filter = args.Optional("type");
        var athlete = AthleteSlug.Normalize(args.Optional("athlete"));
        if (athlete.Length == 0 && filter == nameof(EventType.TestResultAccepted))
            throw new PluginInputException("Choose an athlete for accepted results. They appear only on individual profiles.");
        if (athlete.Length > 0 && athletes.GetAthleteSnapshot(athlete) == null && athletes.GetArchivedProfile(athlete) == null)
            throw new PluginInputException("Unknown athlete. Use find_athletes for the public slug.");
        var feed = events.PublicFeed;
        var names = athletes.GetEventFeedAthleteNames();
        var source = Site + (athlete.Length == 0 ? "/events" : "/athlete/" + athlete.Replace('_', '-'));
        var matches = feed.Items.Where(e => e.OccurredAtUtc <= now && (year == 0 || e.OccurredAtUtc.Year == year)
                && (filter == null || e.Type.ToString() == filter) && Matches(e)).ToList();
        var rows = matches.Skip(offset).Take(Size).Select(Describe);
        var title = athlete.Length == 0 ? "Competition Events" : PluginPrivacy.ForDisplay(names(athlete)) + " · Events";
        if (year > 0) title += " · " + year;
        return new("events", title, source, offset, matches.Count, rows);

        bool Matches(EventItem e)
        {
            if (athlete.Length == 0) return e.Type != EventType.TestResultAccepted;
            if (e.Type == EventType.TestResultAccepted)
                return EventHelpers.TryExtractSlug(e.Text, out var subject) && AthleteSlug.Normalize(subject) == athlete;
            if (e.Type is EventType.General or EventType.CustomEvent)
            {
                var mentioned = false;
                CustomEventMarkup.ToPlainText(e.Text, mentionResolver: slug =>
                {
                    mentioned |= AthleteSlug.Normalize(slug) == athlete;
                    return slug;
                });
                return mentioned;
            }
            return EventDataService.ExtractReferencedAthleteSlugs(e.Text).Contains(athlete, StringComparer.OrdinalIgnoreCase);
        }

        TimelineEntry Describe(EventItem e)
        {
            EventHelpers.TryExtractSlug(e.Text, out var subject);
            var name = string.IsNullOrWhiteSpace(subject) ? null : names(subject);
            string? date = null;
            int? season = null;
            var text = EventFeedText.Describe(e, names);
            if (e.Type == EventType.TestResultAccepted && EventHelpers.TryExtractResultDate(e.Text, out var tested))
            {
                date = tested.ToString("yyyy-MM-dd");
                text = $"Result accepted for the {date} test.";
            }
            else if (e.Type == EventType.SeasonFinalResult && EventHelpers.TryExtractSeason(e.Text, out var finished)
                && EventHelpers.TryExtractPlace(e.Text, out var place))
            {
                season = finished;
                text = $"{name} finished #{place} in {season}.";
            }
            else if (e.Type == EventType.NewRank && text == null && EventHelpers.TryExtractRank(e.Text, out var rank) && rank > 0)
                text = $"{name} reached #{rank} in Ultimate League.";
            var safe = PluginPrivacy.ForDisplay(text);
            var url = safe == text && feed.SlugsById.TryGetValue(e.Id, out var slug)
                ? Site + HighlightArticle.PathFor(slug) : source;
            if (safe is { Length: > 500 })
            {
                var cut = safe.LastIndexOf(' ', 499, 100);
                if (cut < 0) cut = char.IsHighSurrogate(safe[499]) ? 499 : 500;
                safe = safe[..cut] + "…";
            }
            return new(PluginPrivacy.ForDisplay(e.Id), e.Type.ToString(), e.OccurredAtUtc,
                safe ?? e.Type.ToString(), url, date, season, e.Relevance);
        }
    }
}
