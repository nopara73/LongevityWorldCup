using System.Text.Json;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.ChatGpt;

internal static class PluginEntry
{
    internal const string Amateur = PluginHost.Site + "/pheno-age" + PluginHost.Campaign;
    internal const string Pro = PluginHost.Site + "/bortz-age" + PluginHost.Campaign;
    internal const string Import = "#import-results";
    internal const string Next = "To apply, review one draw in the matching calculator, select Join the leaderboard, then add your profile and proof on LWC. No application has been submitted.";
    private static readonly IReadOnlyDictionary<string, string> Labels = ReadLabels();
    private static string Rules => $"Use one draw per clock. Amateur is all-time. Pro requires a {SeasonFinalizerService.SeasonYear} draw while the season is open.";

    private static Dictionary<string, string> ReadLabels()
    {
        using var stream = typeof(PluginEntry).Assembly.GetManifestResourceStream("clock-units.json")!;
        using var values = JsonDocument.Parse(stream);
        return values.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value[0].GetString()!);
    }

    internal static string MarkerGuide()
    {
        static string Panel(string track, IReadOnlyList<BiomarkerPanelRequirements.Marker> markers, string calculator) =>
            $"{track} · {markers.Count} markers\n" +
            string.Join("\n", markers.Select(m => $"- {Labels[m.Id]} ({m.Id})")) +
            $"\n[Import results]({calculator}{Import})";

        return string.Join("\n\n", Rules,
            Panel("Amateur entry · pheno age", BiomarkerPanelRequirements.Pheno, Amateur),
            Panel("Pro entry · bortz age", BiomarkerPanelRequirements.Bortz, Pro) +
            "\nThe Pro list includes WBC to derive monocyte and neutrophil counts for the 21-marker bortz model.");
    }

    internal static EntryResult Check(JsonElement args, DateTime utcNow)
    {
        var present = args.TryGetProperty("markers", out var list)
            ? list.EnumerateArray().Select(i => i.GetString()!).ToHashSet(StringComparer.Ordinal) : [];
        int? year = args.TryGetProperty("drawYear", out var draw) ? draw.GetInt32() : null;
        if (year is < 1900 || year > utcNow.Year) throw new PluginInputException("Check the year of the draw. Omit dates and birth years.");
        var season = SeasonFinalizerService.SeasonYear;
        var open = utcNow.Year >= season && utcNow < SeasonFinalizerService.ClosesAtUtc;

        EntryTrack Track(string track, string clock, IReadOnlyList<BiomarkerPanelRequirements.Marker> requirements, string calculator)
        {
            var missing = requirements.Where(m => !present.Contains(m.Id)).Select(m => Labels[m.Id]).ToArray();
            var seasonal = clock == "bortz";
            var status = seasonal && !open ? "seasonClosed"
                : seasonal && year.HasValue && year != season ? "outsideSeason"
                : missing.Length > 0 ? "missingMarkers"
                : seasonal && !year.HasValue ? "checkDrawYear"
                : "panelReady";
            return new(track, clock, requirements.Count, requirements.Count - missing.Length, missing, status,
                calculator, calculator + Import);
        }
        return new("entry", PluginHost.Site + "/ruleset" + PluginHost.Campaign, season, open, SeasonFinalizerService.ClosesAtUtc, year,
            Track("Amateur", "pheno", BiomarkerPanelRequirements.Pheno, Amateur),
            Track("Pro", "bortz", BiomarkerPanelRequirements.Bortz, Pro),
            Rules, Next);
    }
}
