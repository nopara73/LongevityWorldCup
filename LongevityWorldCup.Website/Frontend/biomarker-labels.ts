// Same canonical units as readMeasuredPanel and the public dated panels.
export const phenoMarkers = {
    AlbGL: ['Albumin', 'g/L'],
    CreatUmolL: ['Creatinine', 'µmol/L'],
    GluMmolL: ['Glucose', 'mmol/L'],
    CrpMgL: ['CRP', 'mg/L'],
    Wbc1000cellsuL: ['White blood cells', '10⁹/L'],
    LymPc: ['Lymphocytes', '%'],
    McvFL: ['MCV', 'fL'],
    RdwPc: ['RDW', '%'],
    AlpUL: ['ALP', 'U/L']
} as const;
export const extraMarkers = {
    UreaMmolL: ['Urea', 'mmol/L'],
    CholesterolMmolL: ['Total cholesterol', 'mmol/L'],
    CystatinCMgL: ['Cystatin C', 'mg/L'],
    Hba1cMmolMol: ['HbA1c', 'mmol/mol'],
    GgtUL: ['GGT', 'U/L'],
    Rbc10e12L: ['Red blood cells', '10¹²/L'],
    MonocytePc: ['Monocytes', '%'],
    NeutrophilPc: ['Neutrophils', '%'],
    AltUL: ['ALT', 'U/L'],
    ShbgNmolL: ['SHBG', 'nmol/L'],
    VitaminDNmolL: ['Vitamin D', 'nmol/L'],
    MchPg: ['MCH', 'pg'],
    ApoA1GL: ['ApoA1', 'g/L']
} as const;
export const bortzMarkers = { ...phenoMarkers, ...extraMarkers };
