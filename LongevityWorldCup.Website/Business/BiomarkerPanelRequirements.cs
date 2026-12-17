namespace LongevityWorldCup.Website.Business;

internal static class BiomarkerPanelRequirements
{
    // Each marker has one public key. The application checks its value and the
    // competition guide can check its presence without receiving a measurement.
    internal readonly record struct Marker(string Id, Func<BiomarkerData, double?> Read);

    internal static readonly IReadOnlyList<Marker> Pheno =
    [
        new("albumin", b => b.AlbGL),
        new("creatinine", b => b.CreatUmolL),
        new("glucose", b => b.GluMmolL),
        new("crp", b => b.CrpMgL),
        new("wbc", b => b.Wbc1000cellsuL),
        new("lymphocyte", b => b.LymPc),
        new("mcv", b => b.McvFL),
        new("rdw", b => b.RdwPc),
        new("alp", b => b.AlpUL)
    ];

    internal static readonly IReadOnlyList<Marker> Bortz =
    [
        .. Pheno,
        new("urea", b => b.UreaMmolL),
        new("cholesterol", b => b.CholesterolMmolL),
        new("cystatin_c", b => b.CystatinCMgL),
        new("hba1c", b => b.Hba1cMmolMol),
        new("ggt", b => b.GgtUL),
        new("rbc", b => b.Rbc10e12L),
        new("monocyte_percentage", b => b.MonocytePc),
        new("neutrophil_percentage", b => b.NeutrophilPc),
        new("alt", b => b.AltUL),
        new("shbg", b => b.ShbgNmolL),
        new("vitamin_d", b => b.VitaminDNmolL),
        new("mch", b => b.MchPg),
        new("apoa1", b => b.ApoA1GL)
    ];

    public static bool HasCompletePhenoPanel(BiomarkerData? biomarker) => Complete(biomarker, Pheno);

    public static bool HasCompleteBortzPanel(BiomarkerData? biomarker) => Complete(biomarker, Bortz);

    private static bool Complete(BiomarkerData? biomarker, IReadOnlyList<Marker> markers)
    {
        if (biomarker is null) return false;
        for (var i = 0; i < markers.Count; i++)
            if (markers[i].Read(biomarker) is not double value || !double.IsFinite(value)) return false;
        return true;
    }
}
