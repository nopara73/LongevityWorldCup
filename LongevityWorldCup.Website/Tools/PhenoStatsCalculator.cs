using System.Globalization;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

public static class PhenoStatsCalculator
{
    public sealed record RankedResult(DateTime DateUtc, double BiologicalAge, double ChronologicalAge)
    {
        public double AgeReduction => BiologicalAge - ChronologicalAge;
        public double? AgeReductionPercent => ChronologicalAge > 0 ? -100 * AgeReduction / ChronologicalAge : null;
    }

    private static RankedResult BestForRanking(RankedResult? current, RankedResult candidate) =>
        current is null || candidate.AgeReduction < current.AgeReduction ||
        (candidate.AgeReduction == current.AgeReduction && candidate.DateUtc < current.DateUtc)
            ? candidate : current;

    public sealed class Result
    {
        public required string Slug { get; init; }
        public required string Name { get; init; }
        public DateTime? DobUtc { get; init; }
        public double? ChronoAge { get; init; }
        public double? LowestPhenoAge { get; init; }
        public double? LowestBortzAge { get; init; }
        public DateTime? LowestPhenoAgeDateUtc { get; init; }
        public DateTime? LowestBortzAgeDateUtc { get; init; }
        public RankedResult? PhenoRankResult { get; init; }
        public RankedResult? BortzRankResult { get; init; }
        public double? AgeReduction { get; init; }
        public double? BortzAgeReduction { get; init; }
        public double? PhenoPaceOfAging { get; init; }
        public double? BortzPaceOfAging { get; init; }
        public int SubmissionCount { get; init; }
        public int BortzSubmissionCount { get; init; }
        public string? Division { get; init; }
        public string? Generation { get; init; }
        public string? Exclusive { get; init; }
        public double[]? BestMarkerValues { get; init; }
        public double? PhenoAgeDiffFromBaseline { get; init; }
        public double? PhenoAgeImprovementFromWorst { get; init; }
        public double? BortzAgeDiffFromBaseline { get; init; }
        public double? BortzAgeImprovementFromWorst { get; init; }
        internal double? LatestPhenoAge { get; init; }
        internal double? LatestBortzAge { get; init; }
        public double? CrowdAge { get; init; }
        public int CrowdCount { get; init; }
        public double[]? BestBortzValues { get; init; }
        // Preserve these inputs for the browser's exact percentile tie comparisons.
        internal double? BestCrpMgL { get; init; }
        internal (double Wbc, double MonocytePc, double NeutrophilPc) LowestBortzCells { get; init; }
    }

    public static Dictionary<string, Result> BuildAll(JsonArray athletes, DateTime asOf)
    {
        var dict = new Dictionary<string, Result>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in athletes.OfType<JsonObject>())
        {
            var slug = node["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;
            dict[slug] = Compute(node, asOf, SeasonFinalizerService.SeasonYear);
        }
        return dict;
    }

    public static Result Compute(JsonObject o, DateTime asOf)
        => Compute(o, asOf, bortzSeasonYear: null);

    internal static Result Compute(JsonObject o, DateTime asOf, int? bortzSeasonYear)
    {
        var slug = o["AthleteSlug"]?.GetValue<string>() ?? "";
        var name = o["Name"]?.GetValue<string>() ?? slug;

        var dob = AthleteBirthDate.ReadUtc(o);

        double? chrono = dob.HasValue ? AthleteBirthDate.AgeAt(dob.Value, asOf) : null;

        int submissionCount = 0;
        double lowestPheno = double.PositiveInfinity;
        DateTime? lowestPhenoDateUtc = null;
        double chronoAtLowest = double.NaN;
        double lowestBortz = double.PositiveInfinity;
        DateTime? lowestBortzDateUtc = null;
        double chronoAtLowestBortz = double.NaN;
        var phenoHistory = new SubmissionHistory();
        var bortzHistory = new SubmissionHistory();
        // Rank each whole panel by its age reduction. Absolute-age records and
        // their existing pace/badge metrics are tracked independently.
        RankedResult? phenoRankResult = null;
        RankedResult? bortzRankResult = null;

        double? bestAlb = null, bestCreat = null, bestGlu = null, bestCrp = null, bestWbc = null, bestLym = null, bestMcv = null, bestRdw = null, bestAlp = null;
        double[]? bestBortzValues = null;
        (double Wbc, double MonocytePc, double NeutrophilPc) lowestBortzCells = default;

        if (dob is { } birthDate && o["Biomarkers"] is JsonArray biomArr)
        {
            foreach (var entry in BiomarkerDraws.ForScoring(biomArr).OfType<JsonObject>())
            {
                // A missing or invalid test date cannot establish the age at
                // the draw. Never turn it into a new result on each refresh.
                if (ReadTestDateUtc(entry) is not { } entryDate || entryDate < birthDate)
                    continue;

                var ageAtEntry = AthleteBirthDate.AgeAt(birthDate, entryDate);

                if (TryBuildBortzInput(entry, ageAtEntry, out var bortzInput, out var cells))
                {
                    var bortzAge = BortzAgeHelper.CalculateBortzAgeFromRaw(ageAtEntry, bortzInput);
                    if (!double.IsNaN(bortzAge) && !double.IsInfinity(bortzAge))
                    {
                        bortzHistory.Add(entryDate, bortzAge);
                        // A draw outside the competition still belongs in the athlete's history.
                        if (!bortzSeasonYear.HasValue || entryDate.Year == bortzSeasonYear)
                            bortzRankResult = BestForRanking(bortzRankResult, new(entryDate, bortzAge, ageAtEntry));
                        if (bortzAge < lowestBortz)
                        {
                            lowestBortz = bortzAge;
                            lowestBortzDateUtc = entryDate;
                            chronoAtLowestBortz = ageAtEntry;
                            bestBortzValues = bortzInput;
                            lowestBortzCells = cells;
                        }
                    }
                }

                if (TryGetDouble(entry, "AlbGL", out var alb) &&
                    TryGetDouble(entry, "CreatUmolL", out var creat) &&
                    TryGetDouble(entry, "GluMmolL", out var glu) &&
                    TryGetDouble(entry, "CrpMgL", out var crpMgL) &&
                    TryGetDouble(entry, "Wbc1000cellsuL", out var wbc) &&
                    TryGetDouble(entry, "LymPc", out var lym) &&
                    TryGetDouble(entry, "McvFL", out var mcv) &&
                    TryGetDouble(entry, "RdwPc", out var rdw) &&
                    TryGetDouble(entry, "AlpUL", out var alp) &&
                    crpMgL > 0)
                {
                    submissionCount++;

                    var ph = PhenoAgeHelper.CalculatePhenoAgeFromRaw(
                        ageAtEntry, alb, creat, glu, crpMgL, wbc, lym, mcv, rdw, alp);

                    if (!double.IsNaN(ph) && !double.IsInfinity(ph))
                    {
                        phenoHistory.Add(entryDate, ph);
                        phenoRankResult = BestForRanking(phenoRankResult, new(entryDate, ph, ageAtEntry));
                        if (ph < lowestPheno)
                        {
                            lowestPheno = ph;
                            lowestPhenoDateUtc = entryDate;
                            chronoAtLowest = ageAtEntry;
                        }

                        if (!bestAlb.HasValue || alb > bestAlb.Value) bestAlb = alb;
                        if (!bestLym.HasValue || lym > bestLym.Value) bestLym = lym;

                        if (!bestCreat.HasValue || creat < bestCreat.Value) bestCreat = creat;
                        if (!bestGlu.HasValue || glu < bestGlu.Value) bestGlu = glu;
                        if (!bestCrp.HasValue || crpMgL < bestCrp.Value) bestCrp = crpMgL;
                        if (!bestWbc.HasValue || wbc < bestWbc.Value) bestWbc = wbc;
                        if (!bestMcv.HasValue || mcv < bestMcv.Value) bestMcv = mcv;
                        if (!bestRdw.HasValue || rdw < bestRdw.Value) bestRdw = rdw;
                        if (!bestAlp.HasValue || alp < bestAlp.Value) bestAlp = alp;
                    }
                }
            }
        }

        if (double.IsNaN(lowestPheno) || double.IsInfinity(lowestPheno))
            lowestPheno = chrono ?? double.PositiveInfinity;

        if (double.IsNaN(chronoAtLowest))
            chronoAtLowest = chrono ?? double.NaN;

        if (double.IsNaN(lowestBortz) || double.IsInfinity(lowestBortz))
            lowestBortz = double.PositiveInfinity;

        if (double.IsNaN(chronoAtLowestBortz))
            chronoAtLowestBortz = chrono ?? double.NaN;

        double? ageReduction = null;
        if (!double.IsInfinity(lowestPheno) && !double.IsNaN(chronoAtLowest))
            ageReduction = phenoRankResult?.AgeReduction ?? lowestPheno - chronoAtLowest;
        double? bortzAgeReduction = null;
        if (!double.IsInfinity(lowestBortz) && !double.IsNaN(chronoAtLowestBortz))
            bortzAgeReduction = bortzRankResult?.AgeReduction;
        double? phenoPaceOfAging = null;
        if (!double.IsInfinity(lowestPheno) && !double.IsNaN(chronoAtLowest) && chronoAtLowest > 0)
            phenoPaceOfAging = lowestPheno / chronoAtLowest;
        double? bortzPaceOfAging = null;
        if (!double.IsInfinity(lowestBortz) && !double.IsNaN(chronoAtLowestBortz) && chronoAtLowestBortz > 0)
            bortzPaceOfAging = lowestBortz / chronoAtLowestBortz;

        double[]? bestMarkerValues = null;
        if (bestAlb.HasValue && bestCreat.HasValue && bestGlu.HasValue && bestCrp.HasValue &&
            bestWbc.HasValue && bestLym.HasValue && bestMcv.HasValue && bestRdw.HasValue && bestAlp.HasValue &&
            bestCrp.Value > 0 && chrono.HasValue)
        {
            var lnCrpOver10 = Math.Log(bestCrp.Value / 10.0);
            bestMarkerValues = new[]
            {
                chrono.Value,
                bestAlb.Value,
                bestCreat.Value,
                bestGlu.Value,
                lnCrpOver10,
                bestWbc.Value,
                bestLym.Value,
                bestMcv.Value,
                bestRdw.Value,
                bestAlp.Value
            };
        }

        double? crowdAge = null;
        int crowdCount = 0;
        try
        {
            if (o["CrowdAge"] is JsonValue jvAge && jvAge.TryGetValue<double>(out var ca)) crowdAge = ca;
            if (o["CrowdCount"] is JsonValue jvCnt && jvCnt.TryGetValue<int>(out var cc)) crowdCount = cc;
        }
        catch { }

        var division = TryGetString(o, "Division");
        var generation = TryGetString(o, "Generation");
        var exclusive = TryGetString(o, "ExclusiveLeague");
        generation = GenerationResolver.Resolve(generation, dob?.Year);

        return new Result
        {
            Slug = slug,
            Name = name,
            DobUtc = dob,
            ChronoAge = chrono,
            LowestPhenoAge = double.IsInfinity(lowestPheno) ? null : lowestPheno,
            LowestBortzAge = double.IsInfinity(lowestBortz) ? null : lowestBortz,
            LowestPhenoAgeDateUtc = lowestPhenoDateUtc,
            LowestBortzAgeDateUtc = lowestBortzDateUtc,
            PhenoRankResult = phenoRankResult,
            BortzRankResult = bortzRankResult,
            AgeReduction = ageReduction,
            BortzAgeReduction = bortzAgeReduction,
            PhenoPaceOfAging = phenoPaceOfAging,
            BortzPaceOfAging = bortzPaceOfAging,
            SubmissionCount = submissionCount,
            BortzSubmissionCount = bortzHistory.Count,
            Division = division,
            Generation = generation,
            Exclusive = exclusive,
            BestMarkerValues = bestMarkerValues,
            PhenoAgeDiffFromBaseline = phenoHistory.FromBaseline,
            PhenoAgeImprovementFromWorst = phenoHistory.FromWorst,
            BortzAgeDiffFromBaseline = bortzHistory.FromBaseline,
            BortzAgeImprovementFromWorst = bortzHistory.FromWorst,
            LatestPhenoAge = phenoHistory.LatestAge,
            LatestBortzAge = bortzHistory.LatestAge,
            CrowdAge = crowdAge,
            CrowdCount = crowdCount,
            BestBortzValues = bestBortzValues,
            BestCrpMgL = bestCrp,
            LowestBortzCells = lowestBortzCells
        };
    }

    private struct SubmissionHistory
    {
        private (DateTime DateUtc, double Age) _first;
        private (DateTime DateUtc, double Age) _latest;
        private double _worstAge;

        public int Count { get; private set; }
        public readonly double? LatestAge => Count > 0 ? _latest.Age : null;
        public readonly double? FromBaseline => Count > 0 ? _latest.Age - _first.Age : null;
        public readonly double? FromWorst => Count >= 2 ? _latest.Age - _worstAge : null;

        public void Add(DateTime dateUtc, double age)
        {
            // For tied dates, the first submission supplies the baseline and the last supplies the latest age.
            if (Count == 0 || dateUtc < _first.DateUtc) _first = (dateUtc, age);
            if (Count == 0 || dateUtc >= _latest.DateUtc) _latest = (dateUtc, age);
            if (Count == 0 || age > _worstAge) _worstAge = age;
            Count++;
        }
    }

    internal static DateTime? ReadTestDateUtc(JsonObject panel) =>
        panel["Date"] is JsonValue value && value.TryGetValue<string>(out var date)
            ? BloodDrawRules.ReportDay(date)?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
            : null;

    private static bool TryBuildBortzInput(JsonObject entry, double ageAtEntry, out double[] values,
        out (double Wbc, double MonocytePc, double NeutrophilPc) cells)
    {
        cells = default;
        values = Array.Empty<double>();
        if (!double.IsFinite(ageAtEntry))
            return false;

        if (!TryGetDouble(entry, "AlbGL", out var alb) ||
            !TryGetDouble(entry, "AlpUL", out var alp) ||
            !TryGetDouble(entry, "UreaMmolL", out var urea) ||
            !TryGetDouble(entry, "CholesterolMmolL", out var cholesterol) ||
            !TryGetDouble(entry, "CreatUmolL", out var creat) ||
            !TryGetDouble(entry, "CystatinCMgL", out var cystatin) ||
            !TryGetDouble(entry, "Hba1cMmolMol", out var hba1c) ||
            !TryGetDouble(entry, "CrpMgL", out var crp) ||
            !TryGetDouble(entry, "GgtUL", out var ggt) ||
            !TryGetDouble(entry, "Rbc10e12L", out var rbc) ||
            !TryGetDouble(entry, "McvFL", out var mcv) ||
            !TryGetDouble(entry, "RdwPc", out var rdw) ||
            !TryGetDouble(entry, "Wbc1000cellsuL", out var wbc) ||
            !TryGetDouble(entry, "MonocytePc", out var monocytePc) ||
            !TryGetDouble(entry, "NeutrophilPc", out var neutrophilPc) ||
            !TryGetDouble(entry, "LymPc", out var lymPc) ||
            !TryGetDouble(entry, "AltUL", out var alt) ||
            !TryGetDouble(entry, "ShbgNmolL", out var shbg) ||
            !TryGetDouble(entry, "VitaminDNmolL", out var vitaminD) ||
            !TryGetDouble(entry, "GluMmolL", out var glucose) ||
            !TryGetDouble(entry, "MchPg", out var mch) ||
            !TryGetDouble(entry, "ApoA1GL", out var apoa1))
        {
            return false;
        }

        cells = (wbc, monocytePc, neutrophilPc);
        values = new[]
        {
            ageAtEntry,
            alb,
            alp,
            urea,
            cholesterol,
            creat,
            cystatin,
            hba1c,
            crp,
            ggt,
            rbc,
            mcv,
            rdw,
            BortzAgeHelper.DeriveMonocyteCountFromPc(wbc, monocytePc),
            BortzAgeHelper.DeriveNeutrophilCountFromPc(wbc, neutrophilPc),
            lymPc,
            alt,
            shbg,
            vitaminD,
            glucose,
            mch,
            apoa1
        };

        return values.All(v => double.IsFinite(v));
    }

    private static bool TryGetDouble(JsonObject o, string key, out double v)
    {
        v = 0;
        try
        {
            var n = o[key];
            if (n is null) return false;
            v = n.GetValue<double>();
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
        catch
        {
            return false;
        }
    }

    private static string? TryGetString(JsonObject o, string key)
    {
        try
        {
            var n = o[key];
            if (n is null) return null;
            var s = n.GetValue<string?>();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        catch
        {
            return null;
        }
    }

}
