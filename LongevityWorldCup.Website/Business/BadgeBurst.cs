using System.Text.Json;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// Badges one athlete received together, which Highlights shows as a single row
/// ("bagged 13 new badges"). Its link names the row's first award, as the row does.
/// </summary>
internal sealed record BadgeBurst(string Id, string AthleteSlug, DateTime OccurredAtUtc, IReadOnlyList<BadgeBurst.Award> Awards)
{
    internal sealed record Award(string Label, string Category, string Value, int? Place)
    {
        internal string Description
        {
            get
            {
                var league = SocialPostLinks.LeagueDisplay(Category, Value);
                var context = league.Length == 0 ? "" : $" in {league}";
                if (Place is int place) context += $" ({EventFeedText.Ordinal(place)} place)";
                return BadgeMedal.Display(Label) + context;
            }
        }
    }

    internal string Path => "/events?badges=" + Uri.EscapeDataString(Id);

    internal string Headline(string name) => $"{name} bagged {Awards.Count} new badges";

    // The public feed is newest first. A batch shares the award timestamp, before
    // the browser adds its millisecond tie-breakers for display. Keep feed order.
    internal static BadgeBurst? Find(IReadOnlyList<EventItem> feed, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var anchor = feed.FirstOrDefault(item => item.Id == id);
        if (anchor is null || !TryRead(anchor, out var slug, out _)) return null;

        var awards = new List<Award>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in feed)
        {
            if (item.OccurredAtUtc != anchor.OccurredAtUtc || !TryRead(item, out var other, out var award) || other != slug) continue;
            if (awards.Count == 0 && item.Id != id) return null;
            if (string.IsNullOrWhiteSpace(item.Id) || item.Id != item.Id.Trim() || !ids.Add(item.Id)) return null;
            awards.Add(award);
        }
        return awards.Count > 1 ? new BadgeBurst(id, slug, anchor.OccurredAtUtc, awards) : null;
    }

    private static bool TryRead(EventItem item, out string slug, out Award award)
    {
        slug = "";
        award = null!;
        if (item.Type != EventType.BadgeAward || !item.VisibleOnWebsite) return false;
        if (!EventHelpers.TryExtractSlug(item.Text, out slug) || string.IsNullOrWhiteSpace(slug)) return false;
        slug = Business.AthleteSlug.Normalize(slug);
        if (!EventHelpers.TryExtractBadgeLabel(item.Text, out var label) || string.IsNullOrWhiteSpace(label)) return false;
        // Podcast features and sole holdings are told on rows of their own.
        if (label.Trim().Equals("Podcast", StringComparison.OrdinalIgnoreCase)) return false;
        if (EventHelpers.TryExtractSolo(item.Text, out var solo) && solo) return false;
        EventHelpers.TryExtractCategory(item.Text, out var category);
        EventHelpers.TryExtractValue(item.Text, out var value);
        award = new Award(label.Trim(), category ?? "", value ?? "",
            EventHelpers.TryExtractPlace(item.Text, out var place) && place > 0 ? place : null);
        return true;
    }
}

internal enum MedalShape { Disc, Hexagon, PaceTile, Tile }

internal enum MedalRarity { None, Rare, Legendary }

/// <summary>The badge as the site draws it: its family's shape, its legacy gradient and its icon.</summary>
internal sealed partial record BadgeMedal(MedalShape Shape, Color From, Color To, string Icon, MedalRarity Rarity)
{
    private static readonly Dictionary<string, string> DisplayNames = new[]
    {
        "Age reduction", "Chronological age – oldest", "Chronological age – youngest", "Pheno Age – lowest",
        "Bortz Age – lowest", "Pheno pace of aging", "Bortz pace of aging", "Most submissions", "≥2 submissions",
        "Crowd – most guessed", "Crowd – age gap (chrono−crowd)", "Crowd Age – lowest", "Pheno Age best improvement",
        "Bortz Age best improvement", "Best domain – liver", "Best domain – kidney", "Best domain – metabolic",
        "Best domain – inflammation", "Best domain – immune", "Best domain – vitamin D", "First applicants",
        "Pregnancy", "Host", "Perfect application"
    }.ToDictionary(Key, name => name, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> Icons = new(StringComparer.Ordinal)
    {
        ["age reduction"] = "bolt", ["chronological age - oldest"] = "infinity", ["chronological age - youngest"] = "baby",
        ["pheno age - lowest"] = "feather", ["bortz age - lowest"] = "feather-pointed",
        ["pheno pace of aging"] = "gauge-simple-high", ["bortz pace of aging"] = "gauge-high",
        ["most submissions"] = "skull-crossbones", ["≥2 submissions"] = "calendar-check",
        ["crowd - most guessed"] = "users", ["crowd - age gap (chrono−crowd)"] = "user-ninja", ["crowd age - lowest"] = "baby",
        ["pheno age best improvement"] = "clock", ["bortz age best improvement"] = "clock",
        ["best domain - liver"] = "droplet", ["best domain - kidney"] = "toilet", ["best domain - metabolic"] = "fire",
        ["best domain - inflammation"] = "temperature-three-quarters", ["best domain - immune"] = "virus",
        ["best domain - vitamin d"] = "sun", ["first applicants"] = "dove", ["pregnancy"] = "baby-carriage",
        ["host"] = "house", ["perfect application"] = "ruler"
    };

    // badges.ts LEGACY_BG: the 135° gradient each family has always worn.
    private static readonly (string From, string To) Default = ("2a2a2a", "1e1e1e");
    private static readonly (string From, string To)[] Medals = [("ffd700", "8b8000"), ("c0c0c0", "696969"), ("cd7f32", "5c4033")];
    private static readonly Dictionary<string, (string From, string To)> Backgrounds = new(StringComparer.Ordinal)
    {
        ["pheno age - lowest"] = ("3b82f6", "1d4ed8"), ["bortz age - lowest"] = ("22c55e", "15803d"),
        ["best domain - liver"] = ("aa336a", "6e0f3c"), ["best domain - kidney"] = ("128fa1", "0e4d64"),
        ["best domain - metabolic"] = ("ff9800", "9c5700"), ["best domain - inflammation"] = ("b71c1c", "7f0000"),
        ["best domain - immune"] = ("43a047", "1b5e20"), ["best domain - vitamin d"] = ("f9a825", "f57f17"),
        ["pheno pace of aging"] = ("3b82f6", "1d4ed8"), ["bortz pace of aging"] = ("22c55e", "15803d"),
        ["pheno age best improvement"] = ("3b82f6", "1d4ed8"), ["bortz age best improvement"] = ("22c55e", "15803d")
    };

    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Leagues = new(() =>
    {
        using var stream = typeof(BadgeMedal).Assembly.GetManifestResourceStream("league-icon-codes.json")
            ?? throw new InvalidOperationException("Missing league icon catalog.");
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
    });

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^S(\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex Season();

    internal static string Key(string label)
    {
        var key = Spaces().Replace(label.Replace('–', '-').Replace('—', '-').Trim(), " ").ToLowerInvariant()
            .Replace("phenoage", "pheno age", StringComparison.Ordinal);
        return key == "crowd - lowest crowd age" ? "crowd age - lowest" : key;
    }

    internal static string Display(string label) => DisplayNames.GetValueOrDefault(Key(label), label.Trim());

    internal static BadgeMedal For(BadgeBurst.Award award)
    {
        var key = Key(award.Label);
        var place = award.Place;
        var season = Season().IsMatch(award.Label.Trim());
        var crowd = key is "crowd - most guessed" or "crowd - age gap (chrono−crowd)" or "crowd age - lowest";

        var shape = key.StartsWith("best domain", StringComparison.Ordinal) ? MedalShape.Hexagon
            : key is "pheno pace of aging" or "bortz pace of aging" or "pheno age best improvement" or "bortz age best improvement"
                ? MedalShape.PaceTile
            : key is "age reduction" or "chronological age - oldest" or "chronological age - youngest"
                or "pheno age - lowest" or "bortz age - lowest" || crowd || (season && place is not null)
                ? MedalShape.Disc
            : MedalShape.Tile;

        var (from, to) = (key is "age reduction" || crowd) && place is >= 1 and <= 3
            ? Medals[place.Value - 1]
            : Backgrounds.GetValueOrDefault(key, Default);
        // Podium places wear a foil rim, as getBadgeRarity decides on the site.
        var ranked = key is "age reduction" or "first applicants" or "chronological age - oldest" or "chronological age - youngest"
            or "pheno age - lowest" or "bortz age - lowest" or "pheno pace of aging" or "bortz pace of aging" || crowd || season;
        var rarity = !ranked || place is not (>= 1 and <= 3) ? MedalRarity.None : place == 1 ? MedalRarity.Legendary : MedalRarity.Rare;
        return new BadgeMedal(shape, Color.ParseHex(from), Color.ParseHex(to), IconFor(key, award, season), rarity);
    }

    internal string CacheKey => $"{Shape}:{Icon}:{From.ToHex()}:{To.ToHex()}:{Rarity}";

    private static string IconFor(string key, BadgeBurst.Award award, bool season)
    {
        var category = string.IsNullOrWhiteSpace(award.Category) ? "global" : award.Category.Trim().ToLowerInvariant();
        var place = award.Place;
        string? Placed(string first, string second, string third) => place switch { 1 => first, 2 => second, 3 => third, _ => null };

        if (key == "age reduction")
        {
            if (category is "global" or "amateur" && Placed("crown", "medal", "award") is { } medal) return medal;
            if (category is "division" or "generation" && award.Value.Length > 0
                && Leagues.Value.GetValueOrDefault(category)?.GetValueOrDefault(award.Value.Trim().ToLowerInvariant()) is { } league)
                return league.StartsWith("fa-", StringComparison.Ordinal) ? league[3..] : league;
            if (category == "exclusive") return "umbrella-beach";
        }
        var placed = key switch
        {
            "chronological age - oldest" => Placed("infinity", "scroll", "leaf"),
            "chronological age - youngest" => Placed("baby", "child", "running"),
            "pheno age - lowest" => Placed("feather", "portrait", "hourglass-start"),
            "bortz age - lowest" => Placed("feather-pointed", "portrait", "hourglass-start"),
            "pheno pace of aging" or "bortz pace of aging" => Placed("gauge-simple-high", "stopwatch", "wave-square"),
            "first applicants" => Placed("circle-notch", "star", "bolt") ?? "dove",
            _ when season => Placed("trophy", "medal", "award") ?? "ranking-star",
            _ => null
        };
        return placed ?? Icons.GetValueOrDefault(key, "award");
    }
}
