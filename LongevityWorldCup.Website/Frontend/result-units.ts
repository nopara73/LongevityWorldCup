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
// so a value typed off a US lab sheet reads back exactly as it was typed.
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
        ShbgNmolL: linear("µg/dL", 0.0347),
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

    const active = (field: string | undefined): Conversion | null =>
        system === "us" && field ? conversions[field] ?? null : null;

    const significant = (text: string): number =>
        (text.toLowerCase().split("e")[0] ?? "").replace(/[^0-9]/g, "").replace(/^0+/, "").length;

    // A value typed in this unit is stored as its conversion, often with a
    // long tail. A shorter reading that reproduces it exactly is what was typed.
    function typed(conversion: Conversion, value: number): string | null {
        const shown = conversion.to(value);
        const digits = significant(String(value));
        for (let precision = conversion.places ?? 0; precision <= 4; precision++) {
            const input = Number(shown.toFixed(precision));
            if (input === 0 || significant(input.toFixed(precision)) >= digits) continue;
            if (conversion.from(input) === value || (conversion.factor && input * (1 / conversion.factor) === value))
                return input.toFixed(precision);
        }
        return null;
    }

    function reading(field: string | undefined, value: number, decimals: number, text: string): string {
        const conversion = active(field);
        if (!conversion || !Number.isFinite(value)) return text;
        const exact = typed(conversion, value);
        if (exact != null) return exact;
        // A step no finer than the stored reading resolves (within a factor
        // of 1.5, so 89 µmol/L still reads 1.01 mg/dL, not 1.0). Tails past
        // four places are conversion leftovers, not measurement.
        const places = Math.min(decimals, 4);
        const least = conversion.places ?? 0;
        const most = Math.max(least, Math.min(5, Math.floor(-Math.log10(Math.pow(10, -places) * conversion.slope / 1.5) + 1e-9)));
        // Older records rounded a typed reading's conversion. The shortest
        // reading that rounds back to the stored one is the lab's own.
        const shown = conversion.to(value);
        const stored = Number(Number(text).toFixed(places));
        for (let precision = least; precision < most; precision++) {
            const input = Number(shown.toFixed(precision));
            if (input !== 0 && Number(conversion.from(input).toFixed(places)) === stored) return input.toFixed(precision);
        }
        return shown.toFixed(most);
    }

    function ticks(field: string | undefined, min: number, max: number, every: number): ResultUnitTick[] | null {
        const conversion = active(field);
        if (!conversion || !(max > min) || !(every > 0)) return null;
        const low = conversion.to(min);
        const high = conversion.to(max);
        // About as many lines as the stored unit's own even steps.
        const raw = every * conversion.slope;
        const power = Math.pow(10, Math.floor(Math.log10(raw)));
        const step = [1, 2, 2.5, 5, 10].map(multiple => multiple * power).find(candidate => candidate >= raw * .999) ?? raw;
        const places = Math.max(0, -Math.floor(Math.log10(step) + 1e-9) + (Math.round(step / power) === 25 ? 1 : 0));
        const format = new Intl.NumberFormat("en-US", { minimumFractionDigits: places, maximumFractionDigits: places });
        const result: ResultUnitTick[] = [];
        for (let shown = Math.ceil(low / step - 1e-9) * step; shown <= high + step * 1e-9; shown += step) {
            const value = Math.min(max, Math.max(min, conversion.from(Number(shown.toFixed(10)))));
            result.push({ value, label: format.format(shown) });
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
        // Read in the other units without switching, to reserve their room.
        as: (next, read) => {
            const previous = system;
            system = next;
            try { return read(); } finally { system = previous; }
        },
        convertible: field => !!field && field in conversions,
        unit: (field, stored) => active(field)?.unit ?? stored,
        other: (field, stored) => field && conversions[field] ? (system === "us" ? stored : conversions[field]!.unit) : stored,
        reading,
        value: (field, value) => active(field)?.to(value) ?? value,
        ticks
    };
})();
