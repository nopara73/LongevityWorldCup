// A reader's lab units for results (Frontend/result-units.ts).
type ResultUnitSystem = "stored" | "us";

interface ResultUnitTick {
    // Where the tick sits, in the stored unit.
    readonly value: number;
    readonly label: string;
}

interface LwcResultUnitsApi {
    readonly system: () => ResultUnitSystem;
    // Switch every convertible result, remember it and announce
    // `lwc:result-units` on the document.
    readonly toggle: () => void;
    readonly convertible: (field: string | undefined) => boolean;
    readonly unit: (field: string | undefined, stored: string, choice?: ResultUnitSystem) => string;
    readonly reading: (field: string | undefined, value: number, text: string, choice?: ResultUnitSystem) => string;
    // Positions are always in the stored unit.
    readonly ticks: (field: string | undefined, min: number, max: number, every: number, choice?: ResultUnitSystem) => ResultUnitTick[] | null;
}

interface Window {
    LwcResultUnits?: LwcResultUnitsApi;
}
