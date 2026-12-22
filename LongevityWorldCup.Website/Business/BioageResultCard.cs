using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// A calculator result as its share link carries it: the clock, the age, and the years
/// between it and the age at the draw (for Bortz Age also the Pheno Age it came with).
/// Only the outcome travels; birth date, draw date and biomarkers never leave the page.
/// </summary>
public sealed record BioageResultCard(string Clock, decimal Age, decimal Gap, decimal? Pheno, decimal? PhenoGap)
{
    private const decimal MaxAge = 150m;
    private const decimal MaxGap = 100m;

    public string Slug => Clock + "-age";
    public string Name => Clock == "pheno" ? "Pheno Age" : "Bortz Age";

    public string Query => $"age={Format(Age)}&gap={Format(Gap)}"
        + (Pheno is { } pheno && PhenoGap is { } phenoGap ? $"&pheno={Format(pheno)}&phenoGap={Format(phenoGap)}" : "");

    public string Path => "/" + Slug + "?" + Query;

    /// <summary>The result's own line under the number, exactly as the calculator writes it.</summary>
    public string Years => Gap < 0 ? $"- {Format(-Gap)} years 🚀" : Gap > 0 ? $"+ {Format(Gap)} years" : "years";

    public string? PhenoLine => Pheno is { } pheno && PhenoGap is { } gap
        ? $"pheno age: {Format(pheno)} years" + (gap < 0 ? $" (↓ {Format(-gap)}y)" : gap > 0 ? $" (↑ {Format(gap)}y)" : "")
        : null;

    public string Title => $"{Name} {Format(Age)} · {Years}";

    public decimal Chronological => Age - Gap;

    public string Tone => Gap < -2 ? "excellent" : Gap < 0 ? "good" : "average";

    public static bool TryRead(string canonicalPath, IQueryCollection query, out BioageResultCard card)
    {
        card = null!;
        var clock = canonicalPath switch
        {
            "/pheno-age" => "pheno",
            "/bortz-age" => "bortz",
            _ => null
        };
        if (clock is null || !TryNumber(query, "age", out var age) || !TryNumber(query, "gap", out var gap))
            return false;
        if (age <= 0 || age > MaxAge || Math.Abs(gap) > MaxGap || age - gap <= 0 || age - gap > MaxAge)
            return false;

        decimal? pheno = null, phenoGap = null;
        if (clock == "bortz" && query.ContainsKey("pheno"))
        {
            if (!TryNumber(query, "pheno", out var p) || !TryNumber(query, "phenoGap", out var pg)
                || p <= 0 || p > MaxAge || Math.Abs(pg) > MaxGap)
                return false;
            (pheno, phenoGap) = (p, pg);
        }

        card = new BioageResultCard(clock, age, gap, pheno, phenoGap);
        return true;
    }

    private static bool TryNumber(IQueryCollection query, string key, out decimal value)
    {
        value = 0;
        var values = query[key];
        if (values.Count != 1 || values[0] is not { Length: > 0 and <= 8 } text)
            return false;
        if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            return false;
        value = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        return true;
    }

    internal static string Format(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}
