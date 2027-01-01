// A lab report pasted on the biomarker step fills every marker it names, with
// the report's own unit, in one edit that one undo takes back.
//
// It never guesses: a marker it cannot read for certain stays empty for the
// visitor to type. A name must be one of the spellings below, the reading must
// be the only one the report gives for it (or the one its header calls the
// result), the unit must be one of the field's own, and the value must fit that
// unit by the site's own unit hint. A text without a readable marker pastes as
// any text does.
//
// The pasted text stays inside this paste: it is never stored, logged or sent.
// Only the recognised values reach the fields, through their usual events.

interface LwcBioageUnitsApi {
    hint(input: HTMLInputElement, select: HTMLSelectElement): HTMLOptionElement | 'far' | null;
    explicit: WeakSet<HTMLSelectElement>;
    focus(input: HTMLInputElement): void;
}

interface Window {
    LwcBioageUnits?: LwcBioageUnitsApi;
}

(() => {
    type Kind = 'percent' | 'count' | null;
    interface Marker {
        readonly fields: readonly string[];
        readonly names: readonly string[];
        // The unit family inside the field's own unit names, as in "BUN (mg/dL)".
        readonly label?: string;
        // hs-CRP is the same marker as CRP, measured more closely.
        readonly rank?: number;
    }

    // The site's names and abbreviations, then the usual lab spellings. Add a
    // spelling to its marker; a name is compared without case, punctuation, a
    // sample or method qualifier, or the % / # that says how a cell type is
    // counted. Anything else around a name ("urine", "HDL", "SD") makes it a
    // different test.
    const MARKERS: readonly Marker[] = [
        { fields: ['wbc'], names: ['WBC', 'White blood cells', 'White blood cell count', 'White cell count', 'Leukocytes', 'Leucocytes', 'Leukocyte count', 'Total leukocyte count', 'TLC', 'Leukozyten'] },
        { fields: ['lymphocyte', 'lymphocyte_percentage'], names: ['Lymphocytes', 'Lymphocyte', 'Lymphs', 'Lymph', 'LYM', 'LY', 'Lymphozyten'] },
        { fields: ['neutrophil_percentage'], names: ['Neutrophils', 'Neutrophil', 'Neutrophil granulocytes', 'Neut', 'NEU', 'NE', 'Neutrophile'] },
        { fields: ['monocyte_percentage'], names: ['Monocytes', 'Monocyte', 'Mono', 'MON', 'MO', 'Monozyten'] },
        { fields: ['rbc'], names: ['RBC', 'Red blood cells', 'Red blood cell count', 'Red cell count', 'Erythrocytes', 'Erythrocyte count', 'Erythrozyten'] },
        { fields: ['mcv'], names: ['MCV', 'Mean corpuscular volume', 'Mean cell volume'] },
        { fields: ['mch'], names: ['MCH', 'Mean corpuscular hemoglobin', 'Mean corpuscular haemoglobin', 'Mean cell hemoglobin', 'Mean cell haemoglobin'] },
        { fields: ['rcdw', 'rdw'], names: ['RDW', 'RDW-CV', 'Red cell distribution width', 'Red blood cell distribution width', 'Red cell distribution width CV', 'Erythrocyte distribution width', 'EVB'] },
        { fields: ['albumin'], names: ['Albumin', 'Albumine', 'ALB'] },
        { fields: ['alt'], names: ['ALT', 'ALAT', 'GPT', 'SGPT', 'ALT (GPT)', 'ALT (SGPT)', 'ALT/GPT', 'GPT/ALT', 'Alanine aminotransferase', 'Alanine transaminase'] },
        { fields: ['ap', 'alp'], names: ['ALP', 'AP', 'ALKP', 'Alk phos', 'Alkaline phosphatase', 'Alk. phosphatase', 'Alkalische Phosphatase'] },
        { fields: ['ggt'], names: ['GGT', 'GGTP', 'Gamma-GT', 'Gamma GT', 'γ-GT', 'Gamma-glutamyl transferase', 'Gamma-glutamyltransferase', 'Gamma glutamyl transpeptidase'] },
        { fields: ['urea'], names: ['Urea', 'Harnstoff'], label: 'urea' },
        { fields: ['urea'], names: ['BUN', 'Urea nitrogen', 'Blood urea nitrogen'], label: 'bun' },
        { fields: ['creatinine'], names: ['Creatinine', 'Creat', 'Crea', 'Kreatinin'] },
        { fields: ['cystatin_c'], names: ['Cystatin C', 'Cys C'] },
        { fields: ['glucose'], names: ['Glucose', 'Glukose', 'Fasting glucose', 'FPG'] },
        { fields: ['hba1c'], names: ['HbA1c', 'A1c', 'Hemoglobin A1c', 'Haemoglobin A1c', 'Glycated hemoglobin', 'Glycated haemoglobin', 'Glycosylated hemoglobin', 'Glycohemoglobin'] },
        { fields: ['cholesterol'], names: ['Cholesterol', 'Total cholesterol', 'Cholesterol total', 'Chol', 'Gesamtcholesterin'] },
        { fields: ['apoa1'], names: ['ApoA1', 'ApoA-I', 'Apolipoprotein A1', 'Apolipoprotein A-I', 'Apolipoprotein A'] },
        { fields: ['crp'], names: ['CRP', 'C-reactive protein'] },
        { fields: ['crp'], names: ['hs-CRP', 'High-sensitivity CRP', 'CRP high sensitivity', 'High sensitivity C-reactive protein', 'C-reactive protein high sensitivity', 'Ultrasensitive CRP', 'us-CRP', 'C-reactive protein, cardiac', 'CRP, cardiac', 'Cardiac CRP'], rank: 1 },
        { fields: ['shbg'], names: ['SHBG', 'Sex hormone binding globulin'] },
        { fields: ['vitamin_d'], names: ['Vitamin D', 'Vitamin D total', 'Vitamin D3', '25-OH vitamin D', '25-OH vitamin D3', '25(OH)D', '25-OH-D', '25-hydroxyvitamin D', '25-hydroxy vitamin D', 'Vitamin D 25-OH', 'Vitamin D 25-hydroxy', 'Calcidiol'] }
    ];

    const SUPERSCRIPTS = '⁰¹²³⁴⁵⁶⁷⁸⁹';
    // Words that say where or how a sample was measured, not what was measured.
    const QUALIFIERS = /\b(?:serum|plasma|blood|venous|capillary|whole|fasting|fasted|enzymatic|jaffe|jaffé|idms|ifcc|ngsp|dcct|total|s|p|b|se|pl|fs|fp)\b/g;

    // A name without case, punctuation, qualifiers, or the "%" / "#" that says
    // how a white cell type is counted.
    function readName(text: string): { key: string; kind: Kind } | null {
        let name = text.normalize('NFKC').toLowerCase().replace(/γ/g, 'gamma ').replace(/[‐‑‒–—−]/g, '-').trim();
        const percent = /%|\bpercent(?:age)?\b|\bpct\b|\brel(?:ative)?\b/.test(name);
        const count = /#|\babs(?:olute)?\b/.test(name);
        if (percent && count) return null;
        name = name.replace(/%|#|\bpercent(?:age)?\b|\bpct\b|\brel(?:ative)?\b|\babs(?:olute)?\b|\bcount\b|\blevel\b/g, ' ');
        const plain = name.replace(/[^a-z0-9]+/g, '');
        if (!plain) return null;
        const key = name.replace(QUALIFIERS, ' ').replace(/[^a-z0-9]+/g, '');
        // "Total" alone, or a bare qualifier, names nothing.
        return { key: key || plain, kind: percent ? 'percent' : count ? 'count' : null };
    }

    const markersByName = new Map<string, Marker>();
    for (const marker of MARKERS) {
        for (const name of marker.names) {
            const read = readName(name);
            if (read) markersByName.set(read.key, marker);
        }
    }

    // Units, as a report or a field writes them, in one spelling.
    const UNIT_SYNONYMS: Readonly<Record<string, string>> = {
        '/nl': '10^9/l', 'k/ul': '10^3/ul', 'thou/ul': '10^3/ul', '10^3/mm3': '10^3/ul', '/mm3': '', 'cells/ul': '',
        '/pl': '10^12/l', 'm/ul': '10^6/ul', 'mill/ul': '10^6/ul', '10^6/mm3': '10^6/ul',
        'iu/l': 'u/l', 'ui/l': 'u/l', 'mcmol/l': 'umol/l', 'um3': 'fl', 'mg/100ml': 'mg/dl', 'mcg/l': 'ug/l', 'mcg/dl': 'ug/dl'
    };
    const KNOWN_UNITS = new Set(['10^9/l', '10^3/ul', '10^12/l', '10^6/ul', '%', 'fl', 'pg', 'g/l', 'g/dl', 'u/l', 'ukat/l',
        'umol/l', 'mg/dl', 'mg/l', 'mmol/l', 'mmol/mol', 'nmol/l', 'ng/ml', 'ug/l', 'ug/dl']);

    function unitSpellings(text: string): string[] {
        const raw = text.trim().replace(/[()[\]]/g, '');
        // Giga and tera counts per litre are written with a capital; grams are not.
        if (raw === 'G/L' || raw === 'G/l') return ['10^9/l', 'g/l'];
        if (raw === 'T/L' || raw === 'T/l') return ['10^12/l'];
        let unit = raw.replace(/[⁰¹²³⁴⁵⁶⁷⁸⁹]+/g, power => '^' + Array.from(power, digit => SUPERSCRIPTS.indexOf(digit)).join(''))
            .toLowerCase().replace(/[µμ]/g, 'u').replace(/\s+/g, '').replace(/^[x×*]/, '')
            // "10⁹/L" copied out of a PDF often loses its superscript: "109/L".
            .replace(/^10(?:\^|\*\*?|e)?(3|6|9|12)\//, '10^$1/').replace(/mm\^3$/, 'mm3');
        unit = UNIT_SYNONYMS[unit] ?? unit;
        return KNOWN_UNITS.has(unit) ? [unit] : [];
    }

    // "mmol/mol (IFCC)" answers to "mmol/mol". "Urea (mg/dL)" and "BUN (mg/dL)"
    // answer only to a urea or a BUN in mg/dL, and "eAG (mg/dL)" to no report.
    function optionKey(option: HTMLOptionElement): string {
        const text = option.text.trim();
        const parts = /^(.*?)\s*\((.+)\)$/.exec(text);
        if (parts && /[/%]/.test(parts[1]!)) return unitSpellings(parts[1]!)[0] ?? '';
        if (parts) return parts[1]!.toLowerCase() + ':' + (unitSpellings(parts[2]!)[0] ?? '');
        return unitSpellings(text)[0] ?? '';
    }

    const COUNT_UNITS = new Set(['10^9/l', '10^3/ul']);

    // --- Reading the text ------------------------------------------------------

    type Token =
        | { type: 'value'; text: string; limit: string; cell: number }
        | { type: 'unit'; units: string[]; cell: number }
        | { type: 'range' | 'flag' | 'other'; cell: number };
    type Named = { marker: Marker; kind: Kind };

    const NUMBER = String.raw`(?:\d+(?:[.,]\d+)?|[.,]\d+)`;
    const RANGE = new RegExp(String.raw`^[\[(]?\s*${NUMBER}\s*(?:-|–|—|to|bis)\s*${NUMBER}\s*[\])]?(?=\s|$|[;,])`, 'i');
    const COUNT_UNIT = /^(?:[x×*]\s?)?10\s?(?:\^|\*\*?|e)?\s?[0-9⁰¹²³⁴⁵⁶⁷⁸⁹]{1,2}\s?\/\s?(?:l|µl|μl|ul|mm3|mm³)(?=\s|$|[;,)])/i;
    const VALUE = new RegExp(String.raw`^([<>≤≥]=?)?\s*(${NUMBER})(?![\d.,]*\d)`);
    const FLAG = /^(?:\(?(?:HH|LL|H|L|A|N)\)?|\*+|↑+|↓+|high|low|hi|lo|normal)(?=\s|$|[;,])/i;
    const DATE = /^(?:\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\d{4}-\d{2}-\d{2}|\d{1,2}:\d{2})(?=\s|$|[;,])/;
    // The start of a reading after a name in the same cell: "Albumin: 46 g/L".
    const READING_START = /^[:=]?\s*(?:(?:\(?[HL]\)?|\*+|↑|↓)\s+)?[<>≤≥]?=?\s*(?:\d|[.,]\d)/;
    const HEADER_WORDS = new Set(['test', 'tests', 'analyte', 'analysis', 'parameter', 'investigation', 'examination', 'component',
        'description', 'determination', 'item', 'name', 'marker', 'biomarker', 'result', 'results', 'value', 'yourresult', 'yourvalue',
        'current', 'currentresult', 'latest', 'units', 'unit', 'reference', 'referencerange', 'refrange', 'range', 'normalrange',
        'referenceinterval', 'referencevalues', 'interval', 'flag', 'status', 'previous', 'previousresult', 'prior', 'priorresult',
        'last', 'lastresult', 'history', 'comment', 'comments', 'date']);
    const RESULT_HEADERS = new Set(['result', 'results', 'value', 'yourresult', 'yourvalue', 'current', 'currentresult', 'latest']);
    const EARLIER_HEADERS = new Set(['previous', 'previousresult', 'prior', 'priorresult', 'last', 'lastresult', 'history']);

    const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];
    const MONTH_ALIASES: Readonly<Record<string, number>> = { mrz: 3, 'mär': 3, mai: 5, okt: 10, dez: 12 };

    // The days a cell can mean, as ISO dates: one for "10 Nov 2026" or
    // "2026-11-10", two for "10/11/2026", which is 10 November or October 11.
    function readDate(cell: string): string[] | null {
        const text = cell.trim().toLowerCase().replace(/\s+\d{1,2}:\d{2}(?::\d{2})?$/, '');
        const iso = (year: number, month: number, day: number) => {
            const date = new Date(Date.UTC(year, month - 1, day));
            return date.getUTCMonth() === month - 1 && date.getUTCDate() === day ? date.toISOString().slice(0, 10) : null;
        };
        const month = (name: string) => MONTH_ALIASES[name.slice(0, 3)] ?? MONTHS.indexOf(name.slice(0, 3)) + 1;
        let match: RegExpExecArray | null;
        if ((match = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(text))) {
            const day = iso(+match[1]!, +match[2]!, +match[3]!);
            return day ? [day] : null;
        }
        if ((match = /^(\d{1,2})[./-](\d{1,2})[./-](\d{4}|\d{2})$/.exec(text))) {
            const year = match[3]!.length === 2 ? 2000 + +match[3]! : +match[3]!;
            const days = [iso(year, +match[2]!, +match[1]!), iso(year, +match[1]!, +match[2]!)].filter((day): day is string => !!day);
            return days.length ? [...new Set(days)] : null;
        }
        match = /^(\d{1,2})\.?[\s-]*([a-zä]{3,9})\.?[\s,-]*(\d{4})$/.exec(text);
        const named = match ? { day: +match[1]!, name: match[2]!, year: +match[3]! }
            : (match = /^([a-zä]{3,9})\.?\s+(\d{1,2}),?\s+(\d{4})$/.exec(text)) ? { day: +match[2]!, name: match[1]!, year: +match[3]! } : null;
        const day = named && month(named.name) > 0 ? iso(named.year, month(named.name), named.day) : null;
        return day ? [day] : null;
    }

    // The readings in one cell: "46 g/L", "35 - 52", "<0.3", "H", "5.2 x10^9/L".
    function scan(text: string, cell: number, tokens: Token[]): void {
        let rest = text.replace(/\s*\/\s*/g, '/').replace(/\s*\^\s*/g, '^').trim();
        while (rest) {
            let match: RegExpExecArray | null;
            if ((match = DATE.exec(rest))) tokens.push({ type: 'other', cell });
            else if ((match = RANGE.exec(rest))) tokens.push({ type: 'range', cell });
            else if ((match = COUNT_UNIT.exec(rest))) tokens.push({ type: 'unit', units: unitSpellings(match[0]), cell });
            else if ((match = VALUE.exec(rest))) tokens.push({ type: 'value', text: match[2]!, limit: match[1] ?? '', cell });
            else if ((match = FLAG.exec(rest))) tokens.push({ type: 'flag', cell });
            else {
                match = /^[^\s;,]+/.exec(rest) ?? /^./.exec(rest)!;
                const units = unitSpellings(match[0]);
                // A unit this reader does not know, such as mL/min/1.73m², is not ignored.
                const unitLike = /^[a-zµμ%]*[/%][a-z0-9µμ.%²³]*$/i.test(match[0]) && /[a-zµμ%]/i.test(match[0]);
                tokens.push(units.length || unitLike ? { type: 'unit', units, cell } : { type: 'other', cell });
            }
            rest = rest.slice(match[0].length).replace(/^[\s;,]+/, '');
        }
    }

    function nameOf(text: string): Named | null {
        // "Creatinine (01.05.2026)" is a creatinine, from another day.
        const read = readName(text.replace(/\(?\b(?:\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\d{4}-\d{2}-\d{2})\b\)?/g, ' '));
        const marker = read && markersByName.get(read.key);
        return marker && read ? { marker, kind: read.kind } : null;
    }

    // A line split into cells by the separators reports use: tabs (tables and
    // spreadsheets), semicolons, bars, or runs of spaces.
    function cellsOf(line: string): string[] {
        const text = line.replace(/^\s*(?:[•·▪◦‣∙●○■□►▶]|[*–—-](?=\s)|\d{1,2}[.)](?=\s))\s*/, '').trimEnd();
        if (/[\t;|]/.test(text)) {
            // Keep empty cells: their position says which column a value is in.
            const cells = text.split(/[\t;|]/).map(cell => cell.trim());
            return cells.some(Boolean) ? cells : [];
        }
        return text.split(/\s{2,}/).map(cell => cell.trim()).filter(Boolean);
    }

    function lineOf(cells: string[]): { named: { at: number; named: Named }[]; tokens: Token[] } {
        const named: { at: number; named: Named }[] = [];
        const tokens: Token[] = [];
        cells.forEach((cell, index) => {
            const whole = nameOf(cell);
            if (whole) {
                named.push({ at: tokens.length, named: whole });
                return;
            }
            if (readDate(cell)) {
                tokens.push({ type: 'other', cell: index });
                return;
            }
            // "Serum" or "Whole blood" in a cell of its own, as a web page puts it
            // under the name, says how the name's result was measured.
            if (/[a-z]/i.test(cell) && !cell.toLowerCase().replace(QUALIFIERS, ' ').replace(/[^a-z0-9]+/g, '')) return;
            if (!named.length) {
                // "Albumin: 46 g/L (35-52)" or "Alkaline phosphatase 58 U/L":
                // a name, then a reading, in one cell.
                const words = cell.replace(/:/g, ': ').trim().split(/\s+/);
                for (let length = Math.min(words.length - 1, 6); length > 0; length--) {
                    const rest = words.slice(length).join(' ');
                    const prefix = READING_START.test(rest) ? nameOf(words.slice(0, length).join(' ')) : null;
                    if (!prefix) continue;
                    named.push({ at: tokens.length, named: prefix });
                    scan(rest.replace(/^[:=]\s*/, ''), index, tokens);
                    return;
                }
            }
            if (cell) scan(cell, index, tokens);
        });
        return { named, tokens };
    }

    interface Reading {
        marker: Marker;
        kind: Kind;
        text: string;
        limit: string;
        units: string[] | null;
    }

    interface Row {
        named: Named;
        tokens: Token[];
        line: number;
        // The table column of the current result, when a header names one and
        // this row lines up with it.
        resultCell: number;
        unsure: boolean;
        spans: boolean;
    }

    function readRow(row: Row): Reading | 'unsure' | null {
        const values = row.tokens.filter((token): token is Extract<Token, { type: 'value' }> => token.type === 'value');
        let value: Extract<Token, { type: 'value' }> | undefined;
        if (row.resultCell >= 0) {
            const current = values.filter(token => token.cell === row.resultCell);
            if (current.length > 1) return 'unsure';
            value = current[0];
        } else {
            value = values[0];
            // A bound after the reading is its reference: "0.4 mg/L < 5.0".
            const index = values.indexOf(value!);
            if (values.some((token, other) => other > index && !token.limit)) return 'unsure';
        }
        if (!value) return null;
        if (row.unsure) return 'unsure';
        const units = row.tokens.filter((token): token is Extract<Token, { type: 'unit' }> => token.type === 'unit');
        if (units.some(token => !token.units.length)) return 'unsure';
        const after = units.find(token => row.tokens.indexOf(token) > row.tokens.indexOf(value!)) ?? units[0];
        if (units.some(token => String(token.units) !== String(after?.units))) return 'unsure';
        const unit = after?.units ?? (row.named.kind === 'percent' ? ['%'] : null);
        return { ...row.named, text: value.text, limit: value.limit, units: unit };
    }

    function readReport(text: string, draw: string): { readings: Reading[]; unsure: Set<Marker> } {
        const readings: Reading[] = [];
        const unsure = new Set<Marker>();
        let header: { cells: number; result: number; earlier: boolean } | null = null;
        let open: Row | null = null;
        const close = () => {
            if (!open) return;
            const reading = readRow(open);
            if (reading === 'unsure') unsure.add(open.named.marker);
            else if (reading) readings.push(reading);
            open = null;
        };
        text.split(/\r\n|\r|\n|\u2028/).forEach((line, index) => {
            const cells = cellsOf(line);
            if (!cells.length) return;
            const { named, tokens } = lineOf(cells);
            if (!named.length) {
                const days = cells.map(readDate);
                const words = cells.map((cell, index) => days[index] ? '' : cell.toLowerCase().replace(/[^a-z]+/g, ''));
                const dates = days.filter(Boolean).length;
                if (!tokens.some(token => token.type === 'value') && words.filter(word => HEADER_WORDS.has(word)).length + dates >= 2) {
                    close();
                    const results = words.flatMap((word, cell) => RESULT_HEADERS.has(word) ? [cell] : []);
                    // A column dated with this draw's date is its result. A date that
                    // reads either way round names no column.
                    const drawn = days.flatMap((day, cell) => day?.length === 1 && day[0] === draw ? [cell] : []);
                    const either = days.some(day => day && day.length > 1 && day.includes(draw));
                    const dated = drawn.length === 1 && !either ? drawn[0]! : -1;
                    header = {
                        cells: cells.length,
                        result: dated >= 0 ? dated : results.length === 1 ? results[0]! : -1,
                        earlier: dates >= 2 || words.some(word => EARLIER_HEADERS.has(word))
                    };
                    return;
                }
                const current = open as Row | null;
                if (!current?.spans) return;
                // One cell per line, as a phone copies a PDF: the reading follows its name.
                if (tokens.some(token => token.type === 'other')) return close();
                // A bound after the reading is its reference, as on one line.
                if (tokens.some(token => token.type === 'value' && !token.limit) && current.tokens.some(token => token.type === 'value')) current.unsure = true;
                current.tokens.push(...tokens);
                if (index - current.line >= 4) close();
                return;
            }
            const aligned = !!header && header.cells === cells.length;
            named.forEach((entry, order) => {
                // Names copied as one column, with the values in another, do not
                // say which value is whose: the last name would collect them all.
                const previous = open as Row | null;
                const stacked = !!previous?.spans && !previous.tokens.length;
                close();
                open = {
                    named: entry.named,
                    tokens: tokens.slice(entry.at, named[order + 1]?.at ?? tokens.length),
                    line: index,
                    spans: false,
                    resultCell: aligned && named.length === 1 ? header!.result : -1,
                    // A table with earlier results is read only where a row lines up with its result column.
                    unsure: stacked || (!!header?.earlier && !(aligned && header.result >= 0))
                };
            });
            const current = open as Row | null;
            if (current && !current.tokens.some(token => token.type === 'value')) current.spans = true;
            else close();
        });
        close();
        return { readings, unsure };
    }

    // --- Filling the fields ----------------------------------------------------

    interface Field { input: HTMLInputElement; select: HTMLSelectElement }
    interface FieldState extends Field {
        value: string;
        unit: number;
        explicit: boolean;
        error: string;
        written: string | undefined;
    }

    // Values this reader wrote, so a later report may replace them. A value the
    // visitor typed, or kept in a saved draft, is theirs and is never replaced.
    const written = new WeakMap<HTMLInputElement, string>();
    type Step = { form: HTMLFormElement; states: FieldState[]; focus: HTMLElement | null };
    let undo: Step | null = null;
    let redo: Step | null = null;

    function stateOf(field: Field, units: LwcBioageUnitsApi): FieldState {
        const { input, select } = field;
        return {
            input, select, value: input.value, unit: select.selectedIndex, explicit: units.explicit.has(select),
            error: input.validity.customError ? input.validationMessage : '', written: written.get(input)
        };
    }

    function put(state: FieldState, units: LwcBioageUnitsApi): void {
        state.input.value = state.value;
        state.select.selectedIndex = state.unit;
        state.input.setCustomValidity(state.error);
        if (state.explicit) units.explicit.add(state.select);
        else units.explicit.delete(state.select);
    }

    // The form hears an edit the way it hears a pasted value and a chosen unit.
    function announce(state: FieldState, unitChanged: boolean): void {
        if (unitChanged) state.select.dispatchEvent(new Event('change', { bubbles: true }));
        state.input.dispatchEvent(new Event('input', { bubbles: true }));
        state.input.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function shown(element: Element): boolean {
        return element.getClientRects().length > 0;
    }

    function fieldsOf(form: HTMLFormElement): Field[] {
        const known = new Set(MARKERS.flatMap(marker => marker.fields));
        return Array.from(form.querySelectorAll<HTMLInputElement>('input[type="text"]'))
            .filter(input => known.has(input.id) && !input.disabled)
            .flatMap(input => {
                const select = form.querySelector<HTMLSelectElement>('#' + input.id + 'Unit');
                return select ? [{ input, select }] : [];
            });
    }

    // The one option a reading names, or the one its number fits when the report
    // gives no unit. Both count notations are the same number: take the WBC's.
    function optionFor(field: Field, reading: Reading, units: LwcBioageUnitsApi): HTMLOptionElement | null {
        const { input, select } = field;
        const options = Array.from(select.options);
        const differential = input.id !== 'wbc' && options.some(option => COUNT_UNITS.has(optionKey(option)));
        const allowed = options.filter(option => {
            const key = optionKey(option);
            const [label, unit] = key.includes(':') ? key.split(':') as [string, string] : ['', key];
            if (!unit || label !== (reading.marker.label ?? '')) return false;
            if (differential && reading.kind === 'percent' && unit !== '%') return false;
            if (differential && reading.kind === 'count' && !COUNT_UNITS.has(unit)) return false;
            return !reading.units || reading.units.includes(unit);
        });
        input.setCustomValidity('');
        const fitting = allowed.filter(option => {
            select.selectedIndex = option.index;
            input.value = reading.text;
            return units.hint(input, select) === null;
        });
        if (fitting.length > 1 && fitting.every(option => COUNT_UNITS.has(optionKey(option)))) {
            const notation = document.querySelector<HTMLSelectElement>('#wbcUnit')?.selectedOptions[0]?.text;
            return fitting.find(option => option.text === notation) ?? fitting[0]!;
        }
        return fitting.length === 1 ? fitting[0]! : null;
    }

    // One reading per marker. The same result printed in two units, such as
    // lymphocytes as % and as a count or HbA1c in mmol/mol and %, is one marker:
    // the field's first unit is taken. Two values in one unit, as from two
    // dates, are not certain.
    function pick(field: Field, readings: Reading[], units: LwcBioageUnitsApi): { reading: Reading; option: HTMLOptionElement } | null {
        const top = Math.max(...readings.map(reading => reading.marker.rank ?? 0));
        const pairs = readings.filter(reading => (reading.marker.rank ?? 0) === top).flatMap(reading => {
            const option = optionFor(field, reading, units);
            return option ? [{ reading, option }] : [];
        });
        const byOption = new Map<number, Set<string>>();
        for (const { reading, option } of pairs) {
            const seen = byOption.get(option.index) ?? new Set<string>();
            byOption.set(option.index, seen.add(reading.limit + reading.text.replace(',', '.')));
        }
        if ([...byOption.values()].some(seen => seen.size > 1)) return null;
        const best = pairs.sort((a, b) => a.option.index - b.option.index)[0];
        // A bound is a reading only where the field takes one: "<0.3" for CRP.
        if (!best || (best.reading.limit && !(field.input.id === 'crp' && best.reading.limit === '<'))) return null;
        return best;
    }

    function fill(form: HTMLFormElement, text: string, origin: HTMLElement | null, units: LwcBioageUnitsApi): boolean {
        const drawDate = form.querySelector<HTMLInputElement>('#blood-draw-date')?.value ?? '';
        const { readings, unsure } = readReport(text, /^\d{4}-\d{2}-\d{2}$/.test(drawDate) ? drawDate : '');
        if (!readings.length) return false;
        const fields = fieldsOf(form);
        // The white cell count first: a count of one cell type is read against it.
        const order = [...fields].sort((a, b) => Number(b.input.id === 'wbc') - Number(a.input.id === 'wbc'));
        const states: FieldState[] = [];
        // Markers read for certain, whether or not their field changes.
        let certain = 0;
        for (const field of order) {
            const own = readings.filter(reading => reading.marker.fields.includes(field.input.id));
            const doubted = MARKERS.some(marker => marker.fields.includes(field.input.id) && unsure.has(marker));
            if (!own.length || doubted) continue;
            const before = stateOf(field, units);
            const chosen = pick(field, own, units);
            put(before, units);
            if (!chosen) continue;
            const value = chosen.reading.limit + chosen.reading.text;
            const kept = before.value.trim();
            const typed = kept && written.get(field.input) !== before.value;
            if (typed || (kept === value && before.unit === chosen.option.index)) {
                certain++;
                continue;
            }
            states.push(before);
            field.input.value = value;
            field.select.selectedIndex = chosen.option.index;
            field.input.setCustomValidity('');
        }
        for (const state of states) announce(state, state.select.selectedIndex !== state.unit);
        // The form's own checks have the last word: a value it refuses goes back.
        for (const state of [...states]) {
            if (state.input.dataset['bioageComplete'] === 'true') {
                units.explicit.add(state.select);
                written.set(state.input, state.input.value);
                continue;
            }
            const unitChanged = state.select.selectedIndex !== state.unit;
            put(state, units);
            announce(state, unitChanged);
            put(state, units);
            states.splice(states.indexOf(state), 1);
        }
        // A report with nothing certain in it pastes as any text does, so the
        // field says what it expects and the browser's undo takes it back.
        certain += states.length;
        if (!certain) return false;
        // A paste that changed nothing leaves the last report's undo in place.
        if (states.length) {
            undo = { form, states, focus: origin };
            redo = null;
        }
        const missing = fields.find(field => shown(field.input) && field.input.dataset['bioageComplete'] !== 'true')?.input;
        if (missing) units.focus(missing);
        else forward(document.activeElement, performance.now());
        return true;
    }

    // With every marker in, the way forward is the result's Next (or Calculate),
    // once the form has worked out the result, unless the visitor moved first.
    function forward(holder: Element | null, started: number): void {
        if (document.activeElement !== holder) return;
        const button = Array.from(document.querySelectorAll<HTMLButtonElement>('#continueButton.show, .bioage-calculate-button'))
            .find(candidate => shown(candidate) && !candidate.disabled);
        if (button) button.focus();
        else if (performance.now() - started < 1500) requestAnimationFrame(() => forward(holder, started));
    }

    // Puts a step's fields back, and returns the step that puts them as they are now.
    function restore(step: Step, units: LwcBioageUnitsApi): Step {
        const active = document.activeElement;
        const now: Step = { form: step.form, states: step.states.map(state => stateOf(state, units)),
            focus: active instanceof HTMLElement && active !== document.body ? active : null };
        for (const state of step.states) {
            const unitChanged = state.select.selectedIndex !== state.unit;
            put(state, units);
            announce(state, unitChanged);
            // The form marks a unit it hears change as chosen; restore it as it was.
            put(state, units);
            if (state.written === undefined) written.delete(state.input);
            else written.set(state.input, state.written);
        }
        if (step.focus?.isConnected) step.focus.focus();
        return now;
    }

    function takeBack(): void {
        const units = window.LwcBioageUnits;
        const last = undo;
        undo = null;
        if (last && units) redo = restore(last, units);
    }

    // Redo right after taking a report back puts all of it in again.
    function bringBack(): void {
        const units = window.LwcBioageUnits;
        const next = redo;
        redo = null;
        if (next && units) undo = restore(next, units);
    }

    function calculatorFor(target: EventTarget | null): HTMLFormElement | null {
        const element = target instanceof Element ? target : null;
        const editable = element?.closest('input, textarea, select, [contenteditable]:not([contenteditable="false"])');
        const forms = Array.from(document.querySelectorAll<HTMLFormElement>('form.bioageform'));
        if (editable) {
            // Only a biomarker field reads a report: dates and other inputs paste as they do.
            const form = editable instanceof HTMLInputElement ? editable.form : null;
            return form && forms.includes(form) && fieldsOf(form).some(field => field.input === editable) ? form : null;
        }
        return forms.find(form => fieldsOf(form).some(field => shown(field.input))) ?? null;
    }

    document.addEventListener('paste', event => {
        const units = window.LwcBioageUnits;
        if (event.defaultPrevented || !units || !event.clipboardData) return;
        const form = calculatorFor(event.target);
        if (!form) return;
        // Only the text: a table copied from a web page has a tab between its
        // cells there, or one cell per line where a cell holds a block.
        const text = event.clipboardData.getData('text/plain');
        if (text.length > 20000 || !/\d/.test(text)) return;
        const active = document.activeElement;
        const origin = active instanceof HTMLElement && active !== document.body ? active : null;
        if (!fill(form, text, origin, units)) return;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, true);

    function stepTarget(step: Step | null, target: EventTarget | null): boolean {
        if (!step) return false;
        const element = target instanceof Element ? target : null;
        const editable = element?.closest('input, textarea, [contenteditable]:not([contenteditable="false"])');
        return !editable || step.form.contains(editable);
    }

    // Ctrl+Z, or the browser's own undo, right after a report takes all of it
    // back; Ctrl+Y or Ctrl+Shift+Z, or the browser's redo, then puts it in again.
    document.addEventListener('keydown', event => {
        if (event.defaultPrevented || event.altKey || !(event.ctrlKey || event.metaKey)) return;
        const key = event.key.toLowerCase();
        const back = key === 'z' && !event.shiftKey;
        if (back ? !stepTarget(undo, event.target) : !((key === 'y' && !event.shiftKey) || (key === 'z' && event.shiftKey)) || !stepTarget(redo, event.target)) return;
        event.preventDefault();
        if (back) takeBack();
        else bringBack();
    }, true);
    document.addEventListener('beforeinput', event => {
        if (event.inputType === 'historyUndo' && stepTarget(undo, event.target)) takeBack();
        else if (event.inputType === 'historyRedo' && stepTarget(redo, event.target)) bringBack();
        else return;
        event.preventDefault();
    }, true);
    // The visitor's next edit, or the submitted form, is theirs to undo.
    for (const type of ['input', 'change', 'submit']) {
        document.addEventListener(type, event => {
            if (!event.isTrusted) return;
            if (undo?.form.contains(event.target as Node)) undo = null;
            if (redo?.form.contains(event.target as Node)) redo = null;
        }, true);
    }
})();
