using System.Globalization;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// A post and its artwork must resolve names, measurements and sample sizes
// from the same roster, even when the standings change mid-render.
internal sealed class SocialAthleteDirectory
{
    internal static readonly SocialAthleteDirectory Empty = new([]);
    private readonly Dictionary<string, AthleteForX> _bySlug;
    private readonly XPostSampleSize _pheno;
    private readonly XPostSampleSize _bortz;
    private readonly XPostSampleSize _combined;

    public IReadOnlyList<AthleteForX> Athletes { get; }

    public SocialAthleteDirectory(IReadOnlyList<AthleteForX> items)
    {
        Athletes = Array.AsReadOnly(items.ToArray());
        _bySlug = new(Athletes.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var athlete in Athletes)
            if (!string.IsNullOrWhiteSpace(athlete.Slug))
                _bySlug[athlete.Slug] = athlete;

        var pheno = 0;
        var bortz = 0;
        var combined = 0;
        foreach (var athlete in _bySlug.Values)
        {
            if (athlete.LowestPhenoAge.HasValue) pheno++;
            if (athlete.LowestBortzAge.HasValue) bortz++;
            if (athlete.LowestPhenoAge.HasValue || athlete.LowestBortzAge.HasValue) combined++;
        }
        _pheno = new(XPostSampleBasis.PhenoAge, pheno, pheno, bortz, combined);
        _bortz = new(XPostSampleBasis.Bortz, bortz, pheno, bortz, combined);
        _combined = new(XPostSampleBasis.Combined, combined, pheno, bortz, combined);
    }

    public XPostSampleSize SampleSize(XPostSampleBasis basis) => basis switch
    {
        XPostSampleBasis.PhenoAge => _pheno,
        XPostSampleBasis.Bortz => _bortz,
        _ => _combined
    };

    public string NameForX(string slug) => Name(slug, SocialPlatform.X);
    public string NameForThreads(string slug) => Name(slug, SocialPlatform.Threads);
    public bool CanMentionOnInstagram(string slug) => _bySlug.GetValueOrDefault(slug)?.MentionFor(SocialPlatform.Instagram) is not null;
    public string NameForInstagram(string slug) => Name(slug, SocialPlatform.Instagram);
    public string NameForWebPush(string slug) => _bySlug.TryGetValue(slug, out var athlete) ? athlete.Name : slug.Replace('_', ' ');
    public string DisplayName(string slug) => Name(slug, null);

    private string Name(string slug, SocialPlatform? platform)
    {
        if (_bySlug.TryGetValue(slug, out var athlete))
        {
            if (platform.HasValue && athlete.MentionFor(platform.Value) is { } mention) return mention;
            if (!string.IsNullOrWhiteSpace(athlete.Name)) return athlete.Name;
        }
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slug.Replace('_', ' ').Replace('-', ' '));
    }

    public string? Podcast(string slug) => _bySlug.GetValueOrDefault(slug)?.EpisodeUrl;
    public double? LowestPhenoAge(string slug) => _bySlug.GetValueOrDefault(slug)?.LowestPhenoAge;
    public double? LowestBortzAge(string slug) => _bySlug.GetValueOrDefault(slug)?.LowestBortzAge;
    public double? ChronoAge(string slug) => _bySlug.GetValueOrDefault(slug)?.ChronoAge;
    public double? PhenoDiff(string slug) => _bySlug.GetValueOrDefault(slug)?.PhenoAgeDiffFromBaseline;
    public double? BortzDiff(string slug) => _bySlug.GetValueOrDefault(slug)?.BortzAgeDiffFromBaseline;
}
