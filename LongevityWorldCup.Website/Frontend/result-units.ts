// A reader's lab units for every result the athlete dialog shows.
//
// Results are stored, scored and ranked in one unit per marker. A reader
// whose lab prints US units can read them that way instead: pressing a
// printed unit switches every convertible result at once, and the choice is
// remembered for the next marker, athlete and visit. A reader who never
// chooses sees the stored units, exactly as before.
//
// The US units and factors are the calculators' own (`unitPreferences.US` in
// onboarding/bortz-age.html and pheno-age.html, HbA1c as in bioage-flow.ts),
// using the inverse of the lab entry conversion at the stored precision.
// Nothing here changes a stored value, a score, a rank or a share.

(() => {
    type Conversion = {
        readonly unit: string;
        readonly to: (stored: number) => number;
        readonly from: (shown: number) => number;
        // Shown units per stored unit, for the precision a reading supports.
        readonly slope: number;
        readonly factor?: number;
        // Places a lab always prints, as HbA1c's 5.0 %.
        readonly places?: number;
    };

    const linear = (unit: string, factor: number): Conversion =>
        ({ unit, factor, slope: factor, to: value => value * factor, from: value => value / factor });

    const conversions: Readonly<Record<string, Conversion>> = {
        AlbGL: linear("g/dL", 0.1),
        CreatUmolL: linear("mg/dL", 0.0113),
        UreaMmolL: linear("BUN\u00a0mg/dL", 2.801),
        CystatinCMgL: linear("mg/dL", 0.1),
        GluMmolL: linear("mg/dL", 18.016),
        Hba1cMmolMol: { unit: "%", places: 1, slope: 1 / 10.929, to: value => value / 10.929 + 2.15, from: value => 10.929 * (value - 2.15) },
        CholesterolMmolL: linear("mg/dL", 38.67),
        ApoA1GL: linear("mg/dL", 100),
        // Leave SHBG in nmol/L. Its mass conversion varies by assay convention.
        VitaminDNmolL: linear("ng/mL", 0.4)
    };

    const storageKey = "lwcResultUnits";
    const read = (): ResultUnitSystem => {
        try { return localStorage.getItem(storageKey) === "us" ? "us" : "stored"; } catch { return "stored"; }
    };
    let system = read();

    const announce = (): void => { document.dispatchEvent(new CustomEvent("lwc:result-units")); };
    // Another tab's choice applies here too.
    window.addEventListener("storage", event => {
        if (event.key !== storageKey && event.key !== null) return;
        const next = read();
        if (next !== system) { system = next; announce(); }
    });

    const active = (field: string | undefined, choice = system): Conversion | null =>
        choice === "us" && field ? conversions[field] ?? null : null;

    function reading(field: string | undefined, value: number, text: string, choice = system): string {
        const conversion = active(field, choice);
        if (!conversion || !Number.isFinite(value)) return text;

        // The radar abbreviates its stored text. Derive precision from the
        // same source number everywhere, never from that abbreviated label.
        const [mantissa, exponent] = String(value).split("e");
        const decimals = Math.max(0, (mantissa?.split(".")[1]?.length ?? 0) - Number(exponent ?? 0));
        const shown = conversion.to(value);
        const least = conversion.places ?? 0;
        // Prefer an exact inverse of the calculator within the resolution
        // of the source number. Older records may instead store a rounded
        // conversion. In that case use the shortest figure that rounds back.
        const most = Math.max(least, Math.ceil(decimals - Math.log10(conversion.slope)));
        if (most > 100 || decimals > 100) return String(shown);
        let rounded: string | undefined;
        for (let precision = least; precision <= most; precision++) {
            const label = shown.toFixed(precision);
            const input = Number(label);
            if (input === 0 && value !== 0) continue;
            const back = conversion.from(input);
            if (back === value || (conversion.factor && input * (1 / conversion.factor) === value))
                return label;
            if (!rounded && Number(back.toFixed(decimals)) === value) rounded = label;
        }
        return rounded ?? shown.toFixed(most);
    }

    function ticks(field: string | undefined, min: number, max: number, every: number, choice = system): ResultUnitTick[] | null {
        const conversion = active(field, choice);
        if (!conversion || !(max > min) || !(every > 0)) return null;
        const low = conversion.to(min);
        const high = conversion.to(max);
        // About as many lines as the stored unit's own even steps.
        const raw = every * conversion.slope;
        const power = Math.pow(10, Math.floor(Math.log10(raw)));
        const step = [1, 2, 2.5, 5, 10].map(multiple => multiple * power).find(candidate => candidate >= raw * .999) ?? raw;
        const places = Math.max(0, -Math.floor(Math.log10(step) + 1e-9) + (step === 2.5 * power ? 1 : 0));
        const format = new Intl.NumberFormat("en-US", { minimumFractionDigits: places, maximumFractionDigits: places });
        const result: ResultUnitTick[] = [];
        for (let shown = Math.ceil(low / step - 1e-9) * step; shown <= high + step * 1e-9; shown += step) {
            const value = Math.min(max, Math.max(min, conversion.from(Number(shown.toFixed(10)))));
            // Math.ceil(-1e-9) starts a zero-based axis at negative zero.
            result.push({ value, label: format.format(shown || 0) });
        }
        return result;
    }

    window.LwcResultUnits = {
        system: () => system,
        toggle: () => {
            system = system === "us" ? "stored" : "us";
            try {
                if (system === "us") localStorage.setItem(storageKey, "us");
                else localStorage.removeItem(storageKey);
            } catch { /* The choice still holds for this page. */ }
            announce();
        },
        convertible: field => !!field && Object.hasOwn(conversions, field),
        unit: (field, stored, choice) => active(field, choice)?.unit ?? stored,
        reading,
        ticks
    };
})();
