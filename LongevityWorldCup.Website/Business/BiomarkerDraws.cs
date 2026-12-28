using System.Text.Json;
using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.Business;

internal static class BiomarkerDraws
{
    internal static bool HasExcessDifferentials(BiomarkerData draw) =>
        BloodDrawRules.HasExcessDifferentials(draw.LymPc, draw.NeutrophilPc, draw.MonocytePc);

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
        IReadOnlyList<BiomarkerData> submitted, IEnumerable<BiomarkerData>? approved = null) =>
        BloodDrawRules.ForSubmission(submitted, approved, entry => entry.Date, Overlay);

    internal static string? DateKey(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var date) ? BloodDrawRules.DateKey(date) : null;

    // Most athletes have no repeated dates. Only materialize new panels for
    // matches, leaving source files and independently complete reports intact.
    internal static JsonArray ForScoring(JsonArray records)
    {
        if (records.Count < 2) return records;
        var byDate = new Dictionary<string, int>(StringComparer.Ordinal);
        var replacements = new Dictionary<int, BiomarkerData?>();
        for (var i = 0; i < records.Count; i++)
        {
            if (records[i] is not JsonObject entry || DateKey(entry["Date"]) is not { } date) continue;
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
