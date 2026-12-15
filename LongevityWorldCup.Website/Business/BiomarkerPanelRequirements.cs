namespace LongevityWorldCup.Website.Business;

internal static class BiomarkerPanelRequirements
{
    public static bool HasCompletePhenoPanel(BiomarkerData? biomarker)
    {
        return biomarker is not null
            && HasFiniteValue(biomarker.AlbGL)
            && HasFiniteValue(biomarker.CreatUmolL)
            && HasFiniteValue(biomarker.GluMmolL)
            && HasFiniteValue(biomarker.CrpMgL)
            && HasFiniteValue(biomarker.Wbc1000cellsuL)
            && HasFiniteValue(biomarker.LymPc)
            && HasFiniteValue(biomarker.McvFL)
            && HasFiniteValue(biomarker.RdwPc)
            && HasFiniteValue(biomarker.AlpUL);
    }

    public static bool HasCompleteBortzPanel(BiomarkerData? biomarker)
    {
        if (!HasCompletePhenoPanel(biomarker))
            return false;

        var row = biomarker!;
        return HasFiniteValue(row.UreaMmolL)
            && HasFiniteValue(row.CholesterolMmolL)
            && HasFiniteValue(row.CystatinCMgL)
            && HasFiniteValue(row.Hba1cMmolMol)
            && HasFiniteValue(row.GgtUL)
            && HasFiniteValue(row.Rbc10e12L)
            && HasFiniteValue(row.MonocytePc)
            && HasFiniteValue(row.NeutrophilPc)
            && HasFiniteValue(row.AltUL)
            && HasFiniteValue(row.ShbgNmolL)
            && HasFiniteValue(row.VitaminDNmolL)
            && HasFiniteValue(row.MchPg)
            && HasFiniteValue(row.ApoA1GL);
    }

    private static bool HasFiniteValue(double? value)
        => value.HasValue && double.IsFinite(value.Value);
}
