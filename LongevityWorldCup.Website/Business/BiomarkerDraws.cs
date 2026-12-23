using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.Business;

internal static class BiomarkerDraws
{
    private static bool HasDate(string? date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    // Counts are stored as percentages. Allow the rounding error from converting
    // three counts, including 2.1 + 2.2 + 0.7 out of 5, just as on the form.
    internal static bool HasExcessDifferentials(BiomarkerData draw) =>
        Math.Max(0, draw.LymPc ?? 0) + Math.Max(0, draw.NeutrophilPc ?? 0) + Math.Max(0, draw.MonocytePc ?? 0)
            > 100 + 2 * (double.BitIncrement(1d) - 1d) * 100;

    // An update replaces only the measurements it supplies. Preserve the
    // individual submissions for review and proof, and score a separate copy.
    private static BiomarkerData Overlay(BiomarkerData previous, BiomarkerData next) => new()
    {
        Date = next.Date,
        AlbGL = next.AlbGL ?? previous.AlbGL,
        CreatUmolL = next.CreatUmolL ?? previous.CreatUmolL,
        GluMmolL = next.GluMmolL ?? previous.GluMmolL,
        CrpMgL = next.CrpMgL ?? previous.CrpMgL,
        Wbc1000cellsuL = next.Wbc1000cellsuL ?? previous.Wbc1000cellsuL,
        LymPc = next.LymPc ?? previous.LymPc,
        McvFL = next.McvFL ?? previous.McvFL,
        RdwPc = next.RdwPc ?? previous.RdwPc,
        AlpUL = next.AlpUL ?? previous.AlpUL,
        NeutrophilPc = next.NeutrophilPc ?? previous.NeutrophilPc,
        MonocytePc = next.MonocytePc ?? previous.MonocytePc,
        Rbc10e12L = next.Rbc10e12L ?? previous.Rbc10e12L,
        MchPg = next.MchPg ?? previous.MchPg,
        AltUL = next.AltUL ?? previous.AltUL,
        GgtUL = next.GgtUL ?? previous.GgtUL,
        UreaMmolL = next.UreaMmolL ?? previous.UreaMmolL,
        CystatinCMgL = next.CystatinCMgL ?? previous.CystatinCMgL,
        Hba1cMmolMol = next.Hba1cMmolMol ?? previous.Hba1cMmolMol,
        CholesterolMmolL = next.CholesterolMmolL ?? previous.CholesterolMmolL,
        ApoA1GL = next.ApoA1GL ?? previous.ApoA1GL,
        ShbgNmolL = next.ShbgNmolL ?? previous.ShbgNmolL,
        VitaminDNmolL = next.VitaminDNmolL ?? previous.VitaminDNmolL
    };

    internal static IReadOnlyList<BiomarkerData> ForSubmission(
        IReadOnlyList<BiomarkerData> submitted, IEnumerable<BiomarkerData>? approved = null)
    {
        if (submitted.Count == 0 || (submitted.Count == 1 && approved is null)) return submitted;
        var draws = new Dictionary<string, BiomarkerData>(StringComparer.Ordinal);
        foreach (var entry in (approved ?? []).Concat(submitted))
        {
            if (entry?.Date is not { } date || !HasDate(date)) continue;
            draws[date] = draws.TryGetValue(date, out var prior) ? Overlay(prior, entry) : entry;
        }

        // Only report dates touched by this request. The last submitted date
        // still determines the age difference shown on the review.
        return submitted.Select(entry => entry.Date is { } date && draws.TryGetValue(date, out var draw)
            ? draw : entry).ToArray();
    }

    // Most athletes have no repeated dates. Only materialize new panels for
    // matches, leaving source files and independently complete reports intact.
    internal static JsonArray ForScoring(JsonArray records)
    {
        if (records.Count < 2) return records;
        var byDate = new Dictionary<string, int>(StringComparer.Ordinal);
        var replacements = new Dictionary<int, BiomarkerData?>();
        for (var i = 0; i < records.Count; i++)
        {
            if (records[i] is not JsonObject entry || entry["Date"] is not JsonValue dateNode ||
                !dateNode.TryGetValue<string>(out var date) || !HasDate(date)) continue;
            if (byDate.TryGetValue(date, out var index))
            {
                var prior = replacements.GetValueOrDefault(index) ?? records[index]!.Deserialize<BiomarkerData>()!;
                var next = entry.Deserialize<BiomarkerData>()!;
                if (!BiomarkerPanelRequirements.HasCompleteBortzPanel(prior) ||
                    !BiomarkerPanelRequirements.HasCompleteBortzPanel(next))
                {
                    replacements[index] = null;
                    replacements[i] = Overlay(prior, next);
                }
            }
            byDate[date] = i;
        }
        if (replacements.Count == 0) return records;
        var combined = new JsonArray();
        for (var i = 0; i < records.Count; i++)
        {
            if (!replacements.TryGetValue(i, out var draw))
                combined.Add(records[i]?.DeepClone());
            else if (draw is not null && !HasExcessDifferentials(draw))
                combined.Add(JsonSerializer.SerializeToNode(draw));
        }
        return combined;
    }
}
