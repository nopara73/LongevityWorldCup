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
    // Run `read` as if `system` were chosen, without switching or announcing.
    readonly as: <T>(system: ResultUnitSystem, read: () => T) => T;
    readonly convertible: (field: string | undefined) => boolean;
    // The unit a field reads in now, and the one a press switches to.
    readonly unit: (field: string | undefined, stored: string) => string;
    readonly other: (field: string | undefined, stored: string) => string;
    // A stored value as the reader reads it. `text` is its stored-unit
    // reading, shown with `decimals` places.
    readonly reading: (field: string | undefined, value: number, decimals: number, text: string) => string;
    // The unrounded number in the current unit, for differences.
    readonly value: (field: string | undefined, value: number) => number;
    // Even steps of the current unit across a stored-unit range, about as
    // dense as the stored unit's step `every`; null in stored units.
    readonly ticks: (field: string | undefined, min: number, max: number, every: number) => ResultUnitTick[] | null;
}

interface Window {
    LwcResultUnits?: LwcResultUnitsApi;
}
