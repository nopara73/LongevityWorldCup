using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed partial class BadgeDataService
{
    // A slot can have several owners. A scoring definition applies to every
    // place in the same league, even when there are ties.
    internal readonly record struct AwardSlot(string Label, string Category, string? Value, int? Place)
    {
        public string? Value { get; init; } = string.IsNullOrEmpty(Value) ? null : Value;
        internal AwardSlot Rule => this with { Place = null };
    }

    internal sealed record AwardRow
    {
        public required string BadgeLabel { get; init => field = EventHelpers.NormalizeBadgeLabel(value); }
        public required string LeagueCategory { get; init; }
        public string? LeagueValue { get; init; }
        public int? Place { get; init; }
        public required string AthleteSlug { get; init; }
        public string? DefinitionHash { get; init; }
        public DateTime? OccurredAtUtc { get; init; }
        internal AwardSlot Slot => new(BadgeLabel, LeagueCategory, LeagueValue, Place);
    }

    internal sealed record BadgeEventItem(
        string AthleteSlug, DateTime OccurredAtUtc, string BadgeLabel, string LeagueCategory, string? LeagueValue,
        int? Place, bool BecameSoloOwner, string? ReplacedSlug, IReadOnlyList<string>? ReplacedSlugs)
    {
        internal AwardSlot Slot => new(BadgeLabel, LeagueCategory, LeagueValue, Place);
    }

    // Look up an athlete's rank and result date across historical casing differences.
    private readonly record struct AthleteAward(string Slug, AwardSlot Slot)
    {
        public bool Equals(AthleteAward other) =>
            StringComparer.OrdinalIgnoreCase.Equals(Slug, other.Slug) &&
            StringComparer.OrdinalIgnoreCase.Equals(Slot.Label, other.Slot.Label) &&
            StringComparer.OrdinalIgnoreCase.Equals(Slot.Category, other.Slot.Category) &&
            StringComparer.OrdinalIgnoreCase.Equals(Slot.Value, other.Slot.Value) &&
            Slot.Place == other.Slot.Place;

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Slug, StringComparer.OrdinalIgnoreCase);
            hash.Add(Slot.Label, StringComparer.OrdinalIgnoreCase);
            hash.Add(Slot.Category, StringComparer.OrdinalIgnoreCase);
            hash.Add(Slot.Value, StringComparer.OrdinalIgnoreCase);
            hash.Add(Slot.Place);
            return hash.ToHashCode();
        }
    }

    internal sealed class AwardSnapshot
    {
        private readonly Dictionary<AwardSlot, HashSet<string>> _holders = [];
        private readonly Dictionary<AwardSlot, HashSet<string?>> _definitions = [];
        private readonly Dictionary<AthleteAward, int> _bestPlaces = [];
        private readonly Dictionary<AthleteAward, DateTime> _resultDates = [];

        internal AwardSnapshot(IReadOnlyList<AwardRow> rows)
        {
            foreach (var row in rows)
            {
                var slot = row.Slot;
                if (!_holders.TryGetValue(slot, out var owners))
                    _holders[slot] = owners = new(StringComparer.OrdinalIgnoreCase);
                owners.Add(row.AthleteSlug);

                var rule = slot.Rule;
                if (!_definitions.TryGetValue(rule, out var definitions))
                    _definitions[rule] = definitions = [];
                definitions.Add(row.DefinitionHash);

                if (row.Place is int place)
                {
                    var key = new AthleteAward(row.AthleteSlug, rule);
                    _bestPlaces[key] = Math.Min(place, _bestPlaces.GetValueOrDefault(key, int.MaxValue));
                }
                if (row.OccurredAtUtc is DateTime date)
                    _resultDates[new AthleteAward(row.AthleteSlug, slot)] = date;
            }
        }

        internal IEnumerable<AwardSlot> ChangesFrom(AwardSnapshot previous) =>
            previous._holders.Keys.Union(_holders.Keys).Where(slot =>
                !previous._holders.TryGetValue(slot, out var oldHolders) ||
                !_holders.TryGetValue(slot, out var newHolders) ||
                !oldHolders.SetEquals(newHolders));

        internal static (List<BadgeEventItem> Events, HashSet<AwardSlot> ChangedRules) Compare(
            AwardSnapshot before, AwardSnapshot after, DateTime occurredAtUtc, IReadOnlySet<string> currentProSlugs)
        {
            // A scoring correction establishes a new baseline for every affected place.
            if (before._holders.Count == 0) return ([], []);
            var changedRules = after._definitions.Where(pair =>
                    before._definitions.TryGetValue(pair.Key, out var previous) && !previous.SetEquals(pair.Value))
                .Select(pair => pair.Key).ToHashSet();

            var items = new List<BadgeEventItem>();
            foreach (var slot in after.ChangesFrom(before))
            {
                if (changedRules.Contains(slot.Rule) || !after._holders.TryGetValue(slot, out var owners)) continue;
                var previous = before._holders.GetValueOrDefault(slot) ?? [];
                var added = owners.Except(previous, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
                var removed = previous.Except(owners, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();

                void Announce(string slug, int? place, bool solo, string? replaced, IReadOnlyList<string>? group)
                {
                    var key = new AthleteAward(slug, slot with { Place = place });
                    var date = after._resultDates.GetValueOrDefault(key, occurredAtUtc);
                    items.Add(new(slug, date, slot.Label, slot.Category, slot.Value, place, solo, replaced, group));
                }

                if (added.Length == 0)
                {
                    if (owners.Count == 1 && previous.Count > 1)
                    {
                        var departed = removed.Where(WasDisplaced).ToArray();
                        Announce(owners.Single(), slot.Place, true, null, departed.Length > 0 ? departed : null);
                    }
                    continue;
                }

                if (slot.Place is null)
                {
                    var singleSwap = previous.Count == 1 && owners.Count == 1;
                    foreach (var slug in added)
                        Announce(slug, null, false, singleSwap ? removed[0] : null,
                            owners.Count == 1 && removed.Length > 1 ? removed : null);
                    continue;
                }

                var displaced = removed.Where(WasDisplaced).ToArray();
                foreach (var slug in added)
                {
                    var key = new AthleteAward(slug, slot.Rule);
                    var place = after._bestPlaces[key];
                    if (before._bestPlaces.TryGetValue(key, out var oldPlace) && place >= oldPlace) continue;
                    Announce(slug, place, false, displaced.Length == 1 ? displaced[0] : null,
                        displaced.Length > 1 ? displaced : null);
                }

                bool WasDisplaced(string slug)
                {
                    // Moving to Pro or improving to a higher place is not a loss.
                    if (currentProSlugs.Contains(slug) &&
                        slot.Label.Equals("Age reduction", StringComparison.OrdinalIgnoreCase) &&
                        slot.Category.Equals("Amateur", StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrWhiteSpace(slot.Value) || slot.Value.Equals("Amateur", StringComparison.OrdinalIgnoreCase)))
                        return false;

                    var key = new AthleteAward(slug, slot.Rule);
                    return !before._bestPlaces.TryGetValue(key, out var prior) ||
                        !after._bestPlaces.TryGetValue(key, out var current) || current > prior;
                }
            }
            return (items, changedRules);
        }
    }
}
