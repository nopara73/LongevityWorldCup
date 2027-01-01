// Canonical display order: matches bortz-age.html UI (card order in DOM). Pheno-age-only users see the same order for their 9 biomarkers.
export const PROOF_CHECKLIST_ORDER = [
    'Wbc1000cellsuL', 'LymPc', 'NeutrophilPc', 'MonocytePc', 'Rbc10e12L', 'McvFL', 'MchPg', 'RdwPc',
    'AlbGL', 'AltUL', 'AlpUL', 'GgtUL', 'UreaMmolL', 'CreatUmolL', 'CystatinCMgL', 'GluMmolL',
    'Hba1cMmolMol', 'CholesterolMmolL', 'ApoA1GL', 'CrpMgL', 'ShbgNmolL', 'VitaminDNmolL'
] as const;

export function isProofObject(value: unknown): value is object {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
}

// A later partial draw does not change an athlete's existing Pro status.
window.isAthletePro = function (athlete: unknown): boolean {
    if (!isProofObject(athlete)) return false;
    const biomarkers = Reflect.get(athlete, 'Biomarkers');
    const panels = Array.isArray(biomarkers) ? biomarkers.filter((entry: unknown) =>
        isProofObject(entry) && PROOF_CHECKLIST_ORDER.every(key => hasFiniteBiomarkerValue(Reflect.get(entry, key)))) : [];
    if (panels.length) return panels.some(panel => window.isBortzSeasonDay(window.biomarkerTestDay(panel.Date)));
    return ['LowestBortzAge', 'BortzAgeDifference', 'BortzAgeDiffFromBaseline']
        .some(key => hasFiniteBiomarkerValue(Reflect.get(athlete, key)));
};

export function hasFiniteBiomarkerValue(value: unknown): boolean {
    if (value === null || value === undefined || typeof value === 'boolean') return false;
    if (typeof value === 'number') return Number.isFinite(value);
    if (typeof value === 'string') {
        var trimmed = value.trim();
        return trimmed !== '' && Number.isFinite(Number(trimmed));
    }
    return false;
}
