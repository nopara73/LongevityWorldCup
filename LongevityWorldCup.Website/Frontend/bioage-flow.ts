type BioageBrowserStorageName = 'localStorage' | 'sessionStorage';
type BioageStorageGetter = (key: string) => string | null;
type BioageStorageRemover = (key: string) => void;
type BioageClock = 'pheno' | 'bortz';
declare const EMBEDDED_CLOCK_UNITS: Readonly<Record<string, readonly [string, number, number, Readonly<Record<string, number>>]>>;

interface BioageMeasuredPanel {
    values: Record<string, number>;
    submitted: Record<string, number>;
    count: number;
    complete: boolean;
    phenoCount: number;
    phenoAge: number;
    bortzAge: number;
}

interface BioageSelectedAthleteDateOfBirth {
    Year: unknown;
    Month: unknown;
    Day: unknown;
}

interface BioageSelectedAthlete {
    Name: string;
    DisplayName?: unknown;
    ProfilePicThumb?: unknown;
    ProfilePicLeaderboardThumb?: unknown;
    ProfilePic?: unknown;
    DateOfBirth: BioageSelectedAthleteDateOfBirth;
    Biomarkers?: unknown[];
}

interface BioageLatestBiomarkerValue {
    entry: object;
    value: number;
}

interface BioageBiomarkerComparisonState {
    currentDisplayValue?: unknown;
    previousDisplayValue?: unknown;
    currentScore?: unknown;
    previousScore?: unknown;
    neutral?: boolean;
}

type BioageBiomarkerComparisonGetter = (input: HTMLInputElement) => BioageBiomarkerComparisonState | null | undefined;
type BioageUnitDisplayValue = (
    canonicalValue: number,
    option: HTMLOptionElement,
    unitText: string
) => unknown;

interface BioageResultRevealOptions {
    instant?: boolean;
    userInitiated?: boolean;
}

interface BioageResultScrollState {
    rankRevealCleanup: (() => void) | null;
    revealScrollTop: number | null;
}

interface BioageBiomarkerEntryOptions {
    clock: BioageClock;
    form: HTMLFormElement;
    refreshPlaceholders?: () => void;
    isUpdate?: boolean;
    restoreDraft?: boolean;
}

interface BioageBiomarkerEntryResult {
    restoredDraft: boolean;
    step: 1 | 2;
}

interface BioageDraftField {
    checked?: boolean;
    customDate?: boolean;
    manualUnit?: boolean;
    selectedIndex?: number;
    value: string;
}

type BioageDraftSource = 'preview' | 'prefill' | 'input';

interface BioageDraft {
    athleteName?: string;
    clock: BioageClock;
    fields: Record<string, BioageDraftField>;
    source: BioageDraftSource;
    step: 1 | 2;
    version: 1;
}

interface BioageBiomarkerEntryController {
    athleteName: string | null;
    approvedDraws: Map<string, Record<string, number>>;
    refreshPlaceholders: (() => void) | undefined;
    displayedDraw: Record<string, number> | undefined;
    clock: BioageClock;
    draftFields: Record<string, BioageDraftField>;
    draftKey: string | null;
    draftPersistenceSuppressed: boolean;
    draftSource: BioageDraftSource;
    form: HTMLFormElement;
    hasPersistedDraft: boolean;
    inputs: HTMLInputElement[];
    invalidBatchActive: boolean;
    nextInput: HTMLInputElement | null;
    isUpdate: boolean;
    progress: HTMLParagraphElement;
    restoring: boolean;
    saveTimer: number;
    step: 1 | 2;
}

interface BioageLiveInstrumentOptions {
    clock: BioageClock;
    calculate: () => void;
    hide: () => void;
    getStep: () => number;
}

interface BioageCrpEntry {
    mgL: number;
    report?: string;
    valueWithLimit?: string;
    unit: string;
}

interface BioageLabOffer {
    href: string;
    linkLabel: string;
    descriptionHtml: string;
    unknownRegionDescriptionHtml?: string;
}

interface BioageLabLocation {
    countryCode: string;
    regionCode?: string;
}

interface LwcBioageFlowApi {
    bortzPaymentOffer: (drawDate: string, hasBortz?: boolean) => PendingPaymentOffer | null;
    bindLabAccess: (clock: BioageClock, requestCountry: string, offers: Record<string, BioageLabOffer>) => {
        refresh: () => Promise<void>;
        clearCache: () => void;
    };
    readCrpEntry: () => BioageCrpEntry;
    restoreReportedCrp: (report: unknown) => void;
    beginCalculation: () => void;
    flushLiveInstrument: () => boolean;
    bindLiveInstrument: (options: BioageLiveInstrumentOptions) => void;
    isLiveInstrumentBound: () => boolean;
    readBiomarkerModelValue: (inputId: string, clock: BioageClock, useReference?: boolean) => number;
    fillPanelValues: (clock: BioageClock, read: (key: string) => unknown) => void;
    fillPanelFromUrl: (clock: BioageClock, params: URLSearchParams, updateDays: () => void) => void;
    hasPanelPrefill: (clock: BioageClock, params: URLSearchParams) => boolean;
    readMeasuredPanel: (clock: BioageClock, age: number) => BioageMeasuredPanel | null;
    showPartialReview: (clock: BioageClock, panel: BioageMeasuredPanel) => void;
    readBloodDrawDate: (input: HTMLInputElement, reportError?: boolean) => Date | null;
    hasValidDates: (form: HTMLFormElement) => boolean;
    showDateError: (control: HTMLInputElement | HTMLSelectElement, message: string) => void;
    announceBioageResult: (
        resultElement: HTMLElement | null,
        announcement: string
    ) => void;
    syncBioageResult: (resultElement: HTMLElement, age: number) => void;
    bindBiomarkerComparison: (inputId: string, getState: BioageBiomarkerComparisonGetter) => void;
    clearBioageDraft: (clock?: BioageClock) => void;
    clearStoredBiomarkerHandoff: (removeItem?: BioageStorageRemover) => void;
    buildUnitSpecificBiomarkerPlaceholders: (
        inputId: string,
        canonicalValue: unknown,
        displayValueForUnit?: BioageUnitDisplayValue
    ) => object | null;
    getLatestBiomarkerEntry: (athlete: unknown, fieldNames?: string | readonly string[]) => object | null;
    getLatestBiomarkerValue: (athlete: unknown, fieldNames: string | readonly string[], preferDraw?: BioageClock) => BioageLatestBiomarkerValue | null;
    getBackDestination: (isUpdate: boolean) => '/dashboard' | '/join';
    getBrowserStorageItem: (storageName: BioageBrowserStorageName, key: string) => string | null;
    getLocalItem: BioageStorageGetter;
    getSessionItem: BioageStorageGetter;
    getDraftStep: (clock: BioageClock) => 1 | 2;
    getActiveBioageDraftKey: (clock: BioageClock) => string | null;
    readBiomarkerSheet: (clock: BioageClock) => string;
    resumeBioageResult: (clock: BioageClock, calculate: () => void) => boolean;
    prepareProofReturn: () => boolean;
    hasStoredBioageResult: (clock: BioageClock) => boolean;
    shouldReloadBioageUpdate: (clock: BioageClock) => boolean;
    hasFiniteBiomarkerValue: (value: unknown) => boolean;
    hideUpdateModeStepNavigation: () => void;
    initializeBiomarkerEntry: (options: BioageBiomarkerEntryOptions) => BioageBiomarkerEntryResult;
    isUpdateMode: (search?: string) => boolean;
    isValidSelectedAthlete: (value: unknown) => value is BioageSelectedAthlete;
    navigateBack: (isUpdate: boolean) => void;
    prepareInitialView: (clock: BioageClock) => void;
    completeInitialView: () => void;
    readBiomarkerValue: (entry: unknown, fieldNames: string | readonly string[]) => number | null;
    readSelectedAthlete: (getItem?: BioageStorageGetter) => unknown;
    readStoredBiomarkerData: (clock: BioageClock, athleteName: string | null) => object | null;
    redirectMissingSelectedAthlete: (removeItem?: BioageStorageRemover) => void;
    removeBrowserStorageItem: (storageName: BioageBrowserStorageName, key: string) => void;
    removeLocalItem: BioageStorageRemover;
    removeSessionItem: BioageStorageRemover;
    expandBiomarkerCard: (field: string | Element | null | undefined) => void;
    resetUpdateModeScroll: () => void;
    revealBioageResult: (resultElement: HTMLElement | null, revealOptions?: BioageResultRevealOptions) => void;
    setBrowserStorageItem: (storageName: BioageBrowserStorageName, key: string, value: string) => boolean;
    setLocalItem: (key: string, value: string) => boolean;
    setSubmittedBiomarkerPlaceholders: (placeholdersByInputId: unknown) => void;
    setSessionItem: (key: string, value: string) => boolean;
    setDraftStep: (clock: BioageClock, step: number) => void;
    showStep: (step: number, shouldFocus: boolean) => void;
    syncBioageResultActions: () => void;
    syncBioageResultVisibility: () => void;
    syncBiomarkerExamplePlaceholders: (root?: ParentNode | null) => void;
    parseBiomarkerInput: (value: unknown) => number;
    toFiniteBiomarkerNumber: (value: unknown) => number | null;
    updateBiomarkerComparison: (inputId: string) => void;
    updateBiomarkerExamplePlaceholder: (selectOrInput: Element | null | undefined) => void;
    updateCalculateButton: () => void;
}

interface Window {
    LwcBioageFlow: LwcBioageFlowApi;
}

(function () {
    // Input handlers also wake shared DOM observers. Publish only changed state.
    function setAttributeIfChanged(element: Element, name: string, value: string): void {
        if (element.getAttribute(name) !== value) element.setAttribute(name, value);
    }

    function setTextIfChanged(element: Element, value: string): void {
        if (element.textContent === value) return;
        if (element.childNodes.length === 1 && element.firstChild instanceof Text) element.firstChild.data = value;
        else element.textContent = value;
    }

    function isObject(value: unknown): value is object {
        return typeof value === 'object' && value !== null && !Array.isArray(value);
    }

    function removeBrowserStorageItem(storageName: BioageBrowserStorageName, key: string): void {
        try {
            window[storageName].removeItem(key);
        } catch (_) {
        }
    }

    function getBrowserStorageItem(storageName: BioageBrowserStorageName, key: string): string | null {
        try {
            return window[storageName].getItem(key);
        } catch (_) {
            return null;
        }
    }

    function setBrowserStorageItem(storageName: BioageBrowserStorageName, key: string, value: string): boolean {
        try {
            window[storageName].setItem(key, value);
            return true;
        } catch (_) {
            return false;
        }
    }

    function setSessionItem(key: string, value: string): boolean { return setBrowserStorageItem('sessionStorage', key, value); }
    function getSessionItem(key: string): string | null { return getBrowserStorageItem('sessionStorage', key); }
    function removeSessionItem(key: string): void { removeBrowserStorageItem('sessionStorage', key); }
    function setLocalItem(key: string, value: string): boolean { return setBrowserStorageItem('localStorage', key, value); }
    function getLocalItem(key: string): string | null { return getBrowserStorageItem('localStorage', key); }
    function removeLocalItem(key: string): void { removeBrowserStorageItem('localStorage', key); }

    function localLabPreview(): BioageLabLocation | undefined {
        if (!['localhost', '127.0.0.1', '[::1]'].includes(location.hostname)) return;
        const override = new URLSearchParams(location.search).get('labGeo')?.trim().toUpperCase();
        const match = override?.match(/^([A-Z]{2})(?:-([A-Z0-9]{2,3}))?$/);
        return match?.[1] ? { countryCode: match[1], regionCode: match[2] ?? '' } : undefined;
    }

    function browserLabLocation(clock: BioageClock): BioageLabLocation | undefined {
        try {
            const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
            if (zone === 'Pacific/Auckland' || zone === 'Pacific/Chatham') return { countryCode: 'NZ' };
            if (zone?.startsWith('Australia/')) return { countryCode: 'AU' };
            // The US panel needs a region. Don't infer eligibility from en-US
            // when the browser already has a time zone.
            if (clock === 'bortz' && zone) {
                return zone === 'Pacific/Honolulu' ? { countryCode: 'US', regionCode: 'HI' } : undefined;
            }
        } catch { /* The browser may withhold its time zone. */ }
        try {
            for (const language of [...(navigator.languages ?? []), navigator.language]) {
                const countryCode = language?.trim().toUpperCase().match(/[-_]([A-Z]{2})(?:\b|$)/)?.[1];
                if (countryCode === 'NZ' || countryCode === 'AU' || (clock === 'bortz' && countryCode === 'US')) {
                    return { countryCode };
                }
            }
        } catch { /* Continue with the saved lookup. */ }
        return undefined;
    }

    function bindLabAccess(clock: BioageClock, requestCountry: string, offers: Record<string, BioageLabOffer>) {
        const panel = document.getElementById(clock + 'LabAccessPanel');
        const description = document.getElementById(clock + 'LabAccessDescription');
        const link = document.getElementById(clock + 'LabAccessLink');
        const key = clock + 'LabGeoEligibility';
        const blockedStates = new Set(['HI', 'NY', 'NJ', 'RI']);
        const code = (value: unknown) => typeof value === 'string' ? value.trim().toUpperCase() : '';
        const country = code(requestCountry);
        let shown: string | undefined;
        let current: AbortController | undefined;
        let timer = 0;

        function render(location: BioageLabLocation, fromLookup = false): void {
            if (!panel || !description || !(link instanceof HTMLAnchorElement)) return;
            let selected = code(location.countryCode);
            let region = code(location.regionCode);
            // A cached lookup and its original response must agree. Only an
            // inconclusive lookup can fall back to a US request without a state.
            if (fromLookup && country === 'US' && selected !== 'NZ' && selected !== 'AU' && selected !== 'US') {
                selected = 'US';
                region = '';
            }
            const offer = selected === 'AU' || selected === 'NZ' || (selected === 'US' && !blockedStates.has(region))
                ? offers[selected] : undefined;
            panel.hidden = !offer;
            if (!offer) return;
            const html = (!region && offer.unknownRegionDescriptionHtml) || offer.descriptionHtml;
            // Keep a focused profile link and any pending activation intact.
            if (shown === html) return;
            shown = html;
            description.innerHTML = html;
            link.href = offer.href;
            link.innerHTML = offer.linkLabel + '&nbsp;<i class="fas fa-external-link-alt" aria-hidden="true"></i>';
        }

        function cachedLocation(): BioageLabLocation | undefined {
            try {
                const cached = JSON.parse(getLocalItem(key) ?? 'null');
                const age = Date.now() - cached?.timestamp;
                if (typeof cached?.countryCode === 'string' && age >= 0 && age <= 86400000) return cached;
            } catch { /* Discard an unreadable entry. */ }
            return undefined;
        }

        function cancel(): void {
            window.clearTimeout(timer);
            current?.abort();
            current = undefined;
        }

        async function lookup(): Promise<void> {
            const request = new AbortController();
            current = request;
            // Cover the body too. A slow or superseded response must never
            // replace a newer decision or refill a cleared cache.
            timer = window.setTimeout(() => {
                cancel();
                render({ countryCode: '' }, true);
            }, 3500);
            let result: BioageLabLocation | undefined;
            try {
                const response = await fetch('https://ipapi.co/json/', { cache: 'no-store', signal: request.signal });
                const data = response.ok ? await response.json() : null;
                if (data) {
                    result = { countryCode: code(data.country_code || data.country) };
                    if (clock === 'bortz') result.regionCode = code(data.region_code);
                }
            } catch { /* Use the request country if the lookup fails. */ }
            if (request !== current) return;
            window.clearTimeout(timer);
            current = undefined;
            if (result) setLocalItem(key, JSON.stringify({ ...result, timestamp: Date.now() }));
            render(result ?? { countryCode: '' }, true);
        }

        async function refresh(): Promise<void> {
            cancel();
            if (!panel || !description || !link) return;
            const direct = localLabPreview() ?? (country === 'NZ' || country === 'AU'
                ? { countryCode: country } : browserLabLocation(clock));
            if (direct) return render(direct);
            const cached = cachedLocation();
            if (cached) return render(cached, true);
            panel.hidden = true;
            await lookup();
        }

        void refresh();
        return { refresh, clearCache() { cancel(); removeLocalItem(key); } };
    }

    const biomarkerExamplePlaceholders = {
        albumin: { 'g/L': '44', 'g/dL': '4.4' },
        alt: { 'U/L': '22', 'µkat/L': '0.37' },
        alp: { 'U/L': '70', 'µkat/L': '1.17' },
        ap: { 'U/L': '70', 'µkat/L': '1.17' },
        apoa1: { 'g/L': '1.5', 'mg/dL': '150' },
        cholesterol: { 'mmol/L': '4.8', 'mg/dL': '185' },
        creatinine: { 'µmol/L': '80', 'mg/dL': '0.9' },
        crp: { 'mg/L': '0.8', 'mg/dL': '0.08' },
        cystatin_c: { 'mg/L': '0.9', 'mg/dL': '0.09' },
        ggt: { 'U/L': '24', 'µkat/L': '0.40' },
        glucose: { 'mmol/L': '5.2', 'mg/dL': '94' },
        hba1c: { 'mmol/mol (IFCC)': '35', '%': '5.4', 'eAG (mmol/L)': '6.0', 'eAG (mg/dL)': '108' },
        lymphocyte: { '%': '32', '10⁹/L': '1.8', '10³/µL': '1.8' },
        lymphocyte_percentage: { '%': '32', '10⁹/L': '1.8', '10³/µL': '1.8' },
        mch: { 'pg': '30' },
        mcv: { 'fL': '90' },
        monocyte_percentage: { '%': '7', '10⁹/L': '0.4', '10³/µL': '0.4' },
        neutrophil_percentage: { '%': '58', '10⁹/L': '3.2', '10³/µL': '3.2' },
        rbc: { '10¹²/L': '4.8', '10⁶/µL': '4.8' },
        rcdw: { '%': '13.0' },
        rdw: { '%': '13.0' },
        shbg: { 'nmol/L': '45', 'µg/dL': '1.6' },
        urea: { 'Urea (mmol/L)': '5.0', 'Urea (mg/dL)': '30', 'BUN (mg/dL)': '14' },
        vitamin_d: { 'nmol/L': '75', 'ng/mL': '30', 'µg/L': '30' },
        wbc: { '10⁹/L': '5.5', '10³/µL': '5.5' }
    };

    // References are model inputs only: never put them in controls, drafts or
    // submitted panels. Pheno uses the existing example panel; Bortz uses its
    // published feature means (back-transformed for logarithmic features).
    const phenoReferenceValues: Readonly<Record<string, number>> = {
        albumin: Number(biomarkerExamplePlaceholders.albumin['g/L']),
        creatinine: Number(biomarkerExamplePlaceholders.creatinine['µmol/L']),
        glucose: Number(biomarkerExamplePlaceholders.glucose['mmol/L']),
        crp: Math.log(Number(biomarkerExamplePlaceholders.crp['mg/dL'])),
        wbc: Number(biomarkerExamplePlaceholders.wbc['10⁹/L']),
        lymphocyte: Number(biomarkerExamplePlaceholders.lymphocyte['%']),
        mcv: Number(biomarkerExamplePlaceholders.mcv['fL']),
        rcdw: Number(biomarkerExamplePlaceholders.rcdw['%']),
        ap: Number(biomarkerExamplePlaceholders.ap['U/L'])
    };

    function readBiomarkerModelValue(inputId: string, clock: BioageClock, useReference = false): number {
        return readConvertedBiomarkerValue(inputId, clock, 'model', useReference);
    }

    const phenoFields = {
        AlbGL: 'albumin', CreatUmolL: 'creatinine', GluMmolL: 'glucose', CrpMgL: 'crp',
        Wbc1000cellsuL: 'wbc', LymPc: 'lymphocyte', McvFL: 'mcv', RdwPc: 'rcdw', AlpUL: 'ap'
    };
    const bortzFields = {
        ...phenoFields, LymPc: 'lymphocyte_percentage', RdwPc: 'rdw', AlpUL: 'alp',
        NeutrophilPc: 'neutrophil_percentage', MonocytePc: 'monocyte_percentage',
        Rbc10e12L: 'rbc', MchPg: 'mch', AltUL: 'alt', GgtUL: 'ggt', UreaMmolL: 'urea',
        CystatinCMgL: 'cystatin_c', Hba1cMmolMol: 'hba1c', CholesterolMmolL: 'cholesterol',
        ApoA1GL: 'apoa1', ShbgNmolL: 'shbg', VitaminDNmolL: 'vitamin_d'
    };
    const keyByInput = new Map([...Object.entries(phenoFields), ...Object.entries(bortzFields)]
        .map(([key, id]) => [id, key]));

    function panelFields(clock: BioageClock): Record<string, string> {
        return clock === 'pheno' ? phenoFields : bortzFields;
    }

    // Build this once per selected athlete. A date input only yields a valid
    // calendar date or an empty string. Never use "last measured" as a fallback.
    function indexApprovedDraws(athlete: BioageSelectedAthlete | null): Map<string, Record<string, number>> {
        const draws = new Map<string, Record<string, number>>();
        if (!Array.isArray(athlete?.Biomarkers)) return draws;
        for (const entry of athlete.Biomarkers) {
            if (!isObject(entry)) continue;
            const date = window.biomarkerTestDay(Reflect.get(entry, 'Date'));
            if (!date) continue;
            const values = draws.get(date) ?? {};
            for (const key of Object.keys(bortzFields)) {
                const value = readBiomarkerValue(entry, key);
                if (value !== null) values[key] = value;
            }
            draws.set(date, values);
        }
        return draws;
    }

    function approvedDraw(clock: BioageClock): Record<string, number> | undefined {
        const draws = biomarkerEntryControllers.get(clock)?.approvedDraws;
        if (!draws?.size) return undefined;
        const date = document.querySelector<HTMLInputElement>('#blood-draw-date')?.value;
        return date ? draws.get(date) : undefined;
    }

    function drawForInput(input: HTMLInputElement): Record<string, number> | undefined {
        for (const controller of biomarkerEntryControllers.values()) {
            if (controller.form === input.form) return approvedDraw(controller.clock);
        }
        return undefined;
    }

    function drawWbc(): string {
        const input = document.querySelector<HTMLInputElement>('#wbc');
        if (!input) return '';
        return input.value.trim() || String(drawForInput(input)?.Wbc1000cellsuL ?? '');
    }

    function panelPrefillKeys(clock: BioageClock): string[] {
        return ['Year', 'Month', 'Day', 'Date', ...Object.keys(panelFields(clock))];
    }

    function hasPanelPrefill(clock: BioageClock, params: URLSearchParams): boolean {
        return panelPrefillKeys(clock).some(key => params.has(key));
    }

    function fillPanelFromUrl(clock: BioageClock, params: URLSearchParams, updateDays: () => void): void {
        if (document.querySelector('.bioage-shared-result')) return;
        const year = params.get('Year');
        const month = params.get('Month');
        const day = params.get('Day');
        const draw = params.get('Date');
        // Month and day options use unpadded numbers, even when the link uses 01–09.
        const unpad = (value: string) => value.replace(/^0([1-9])$/, '$1');
        if (year) document.querySelector<HTMLSelectElement>('#dob-year')!.value = year;
        if (month) document.querySelector<HTMLSelectElement>('#dob-month')!.value = unpad(month);
        if (year || month || day) updateDays();
        if (day) document.querySelector<HTMLSelectElement>('#dob-day')!.value = unpad(day);
        if (draw) document.querySelector<HTMLInputElement>('#blood-draw-date')!.value = draw;
        fillPanelValues(clock, key => params.get(key));
    }

    // A supplied panel or an explicit selection owns its unit, including on reload.
    const explicitUnits = new WeakSet<HTMLSelectElement>();

    // Display hints only. Neither scoring nor submission infers a unit from a number.
    type BioageUnitBand = readonly [units: readonly string[], low: number, high: number, suggest?: false];
    const BIOAGE_COUNT_UNITS = ['10⁹/L', '10³/µL'];
    const bioageUnitBands: Readonly<Record<string, readonly BioageUnitBand[]>> = {
        wbc: [[BIOAGE_COUNT_UNITS, 1, 50]],
        lymphocyte: [[['%'], 5, 80], [BIOAGE_COUNT_UNITS, 0.1, 10]],
        neutrophil_percentage: [[['%'], 15, 95], [BIOAGE_COUNT_UNITS, 0.3, 30]],
        monocyte_percentage: [[['%'], 1.5, 30], [BIOAGE_COUNT_UNITS, 0.02, 3]],
        rbc: [[['10¹²/L', '10⁶/µL'], 2, 8]],
        mcv: [[['fL'], 50, 150]],
        mch: [[['pg'], 15, 50]],
        rdw: [[['%'], 8, 30]],
        albumin: [[['g/L'], 10, 69], [['g/dL'], 1, 6.9]],
        alt: [[['U/L'], 4, 2000], [['µkat/L'], 0.05, 3]],
        alp: [[['U/L'], 15, 2000], [['µkat/L'], 0.2, 5]],
        ggt: [[['U/L'], 3, 2000], [['µkat/L'], 0.03, 2.9]],
        urea: [[['Urea (mmol/L)'], 1, 40], [['Urea (mg/dL)'], 10, 240], [['BUN (mg/dL)'], 7.5, 110]],
        creatinine: [[['µmol/L'], 20, 1500], [['mg/dL'], 0.2, 15]],
        cystatin_c: [[['mg/L'], 0.3, 8], [['mg/dL'], 0.02, 0.29]],
        glucose: [[['mmol/L'], 2, 30], [['mg/dL'], 30, 600]],
        hba1c: [[['mmol/mol (IFCC)'], 15, 200], [['%'], 3, 20], [['eAG (mmol/L)'], 3, 30, false], [['eAG (mg/dL)'], 50, 500, false]],
        cholesterol: [[['mmol/L'], 1, 15], [['mg/dL'], 50, 600]],
        apoa1: [[['g/L'], 0.3, 4], [['mg/dL'], 30, 400]],
        crp: [[['mg/L'], 0.01, 300], [['mg/dL'], 0.001, 30]],
        shbg: [[['nmol/L'], 5, 250], [['µg/dL'], 0.15, 8]],
        vitamin_d: [[['nmol/L'], 10, 400], [['ng/mL', 'µg/L'], 4, 160]]
    };
    const bioageUnitBandAliases: Readonly<Record<string, string>> = { lymphocyte_percentage: 'lymphocyte', ap: 'alp', rcdw: 'rdw' };
    const BORTZ_DIFFERENTIALS = [bortzFields.LymPc, bortzFields.NeutrophilPc, bortzFields.MonocytePc];
    const BIOAGE_DIFFERENTIALS = new Set([phenoFields.LymPc, ...BORTZ_DIFFERENTIALS]);
    const DIFFERENTIAL_TOTAL_ERROR_ID = 'differential-total-error';
    const DIFFERENTIAL_TOTAL_ERROR = 'Combined total exceeds 100% of WBC.';

    // A differential can account for the entire WBC, but never more. Both
    // count notations use the same scale and share the option value of %.
    function differentialError(input: HTMLInputElement): string {
        if (!BIOAGE_DIFFERENTIALS.has(input.id)) return '';
        const value = parseBiomarkerInput(input.value);
        const select = document.getElementById(input.id + 'Unit');
        if (!Number.isFinite(value) || !(select instanceof HTMLSelectElement)) return '';
        if (select.selectedOptions[0]?.text === '%') {
            return value > 100 ? 'Percentage cannot exceed 100%.' : '';
        }
        const total = parseBiomarkerInput(drawWbc());
        return value > total ? 'Count cannot exceed WBC.' : '';
    }

    function excessiveDifferentials(clock: BioageClock): string[] | null {
        const saved = approvedDraw(clock);
        if (clock !== 'bortz' && !saved) return null;
        // All stored differentials are percentages. A typed value replaces its
        // own saved measurement, including when entered as an absolute count.
        let total = 0;
        const contributors: string[] = [];
        for (const key of ['LymPc', 'NeutrophilPc', 'MonocytePc']) {
            const id = panelFields(clock)[key];
            if (!id || !document.querySelector<HTMLInputElement>('#' + id)?.value.trim()) {
                total += Math.max(0, saved?.[key] ?? 0);
                continue;
            }
            const percent = readConvertedBiomarkerValue(id, clock, 'submission');
            if (!(percent > 0)) continue;
            total += percent;
            contributors.push(id);
        }
        // Allow only floating-point error in the conversions and sum. For
        // example, 2.1 + 2.2 + 0.7 of 5 can convert to 100.00000000000001%.
        if (total <= 100 + 2 * Number.EPSILON * 100) return null;
        return contributors.length ? contributors : [panelFields(clock).LymPc!];
    }

    function unitHint(input: HTMLInputElement, select: HTMLSelectElement): HTMLOptionElement | 'far' | null {
        const field = bioageUnitBandAliases[input.id] ?? input.id;
        const bands = bioageUnitBands[field];
        const text = input.value.trim();
        const value = parseBiomarkerInput(text);
        if (!bands || !Number.isFinite(value) || !value || /[.,]$/.test(text)) return null;

        const label = select.selectedOptions[0]?.text;
        const selected = bands.find(([units]) => units.includes(label ?? ''));
        if (!selected) return null;
        const differential = BIOAGE_DIFFERENTIALS.has(input.id);
        if (differential && input.validity.customError) return null;
        const wbc = differential ? drawWbc() : undefined;
        const total = parseBiomarkerInput(wbc);
        const fits = ([units, low, high]: BioageUnitBand) => value >= low && value <= high
            && !(differential && units === BIOAGE_COUNT_UNITS && total > 0 && value >= total);
        if (fits(selected)) return null;
        if (explicitUnits.has(select)) return 'far';

        const alternatives = bands.filter(fits);
        const candidate = alternatives[0];
        if (!candidate || alternatives.length !== 1 || candidate[3] === false) return 'far';
        const [units] = candidate;
        // Counts need a total from this draw. Match its notation, since both
        // count options and % have the same numeric option value.
        if (differential && units === BIOAGE_COUNT_UNITS) {
            if (!wbc || /[.,]$/.test(wbc) || !(total > value)) return 'far';
            const notation = document.querySelector<HTMLSelectElement>('#wbcUnit')?.selectedOptions[0]?.text;
            return Array.from(select.options).find(option => option.text === notation) ?? 'far';
        }
        if (units.length !== 1) return 'far';
        return Array.from(select.options).find(option => option.text === units[0]) ?? 'far';
    }

    function syncUnitSuggestion(input: HTMLInputElement, select: HTMLSelectElement, option: HTMLOptionElement | null): void {
        const id = input.id + '-unit-suggestion';
        let button = document.getElementById(id) as HTMLButtonElement | null;
        if (!option) {
            if (button && !button.hidden) button.hidden = true;
            return;
        }
        if (!button) {
            button = document.createElement('button');
            button.type = 'button';
            button.id = id;
            button.className = 'bioage-unit-suggestion';
            button.addEventListener('focus', function () { ensureBioageControlVisible(this); });
            button.addEventListener('click', function () {
                const current = unitHint(input, select);
                if (!(current instanceof HTMLOptionElement) || current.text !== this.value) return;
                select.selectedIndex = current.index;
                select.dispatchEvent(new Event('input', { bubbles: true }));
                select.dispatchEvent(new Event('change', { bubbles: true }));
                select.focus({ preventScroll: true });
            });
            select.after(button);
        }
        if (button.value !== option.text) {
            button.value = option.text;
            button.textContent = 'Use ' + option.text;
            button.setAttribute('aria-label', button.textContent + ' for ' + getBiomarkerLabel(input));
        }
        if (button.hidden) button.hidden = false;
    }

    // A lab prints a report in one system, except where it doesn't. The
    // board's proof pages (US, Argentina, India, Portugal, Germany, Hungary,
    // the UK, Malaysia) always printed glucose, creatinine and cholesterol
    // together, in mg/dL or in SI. Albumin in g/dL went with mg/dL, but g/L
    // did too (Germany), so only g/dL tells. These fields' numbers also tell
    // the two units apart, so a settled field can carry the rest of the report.
    // Urea, vitamin D and CRP split across labs inside one system, and their
    // numbers fit either unit: only the reader can say which one the lab used.
    type BioageReportSystem = 'si' | 'us';
    const bioageReportUnits: Readonly<Record<string, Readonly<Record<BioageReportSystem, string>> & { reveals: readonly BioageReportSystem[] }>> = {
        albumin: { si: 'g/L', us: 'g/dL', reveals: ['us'] },
        creatinine: { si: 'µmol/L', us: 'mg/dL', reveals: ['si', 'us'] },
        glucose: { si: 'mmol/L', us: 'mg/dL', reveals: ['si', 'us'] },
        cholesterol: { si: 'mmol/L', us: 'mg/dL', reveals: ['si', 'us'] },
        apoa1: { si: 'g/L', us: 'mg/dL', reveals: ['si', 'us'] },
        // Both are printed in both systems, so HbA1c follows but never leads.
        hba1c: { si: 'mmol/mol (IFCC)', us: '%', reveals: [] }
    };
    // mg/dL urea is urea in some labs and BUN (about 2.1× lower) in others.
    const bioageReportQuestions: Readonly<Record<string, Readonly<Record<BioageReportSystem, readonly string[]>>>> = {
        urea: { si: ['Urea (mmol/L)'], us: ['Urea (mg/dL)', 'BUN (mg/dL)'] },
        vitamin_d: { si: ['nmol/L'], us: ['ng/mL'] },
        crp: { si: ['mg/L'], us: ['mg/L', 'mg/dL'] }
    };
    // The profile's reader units (result-units.ts): "us", or nothing for the
    // stored units. Only the calculators write "stored", so a reader whose
    // browser starts in US units can keep a report system too.
    const BIOAGE_REPORT_UNITS_KEY = 'lwcResultUnits';
    const BIOAGE_FOLLOW_ICON = 'M9 5 4 10l5 5M4 10h10a6 6 0 0 1 0 12';
    type BioageUnitMove = { select: HTMLSelectElement; from: number; to: number };
    type BioageReportState = {
        anchor: HTMLSelectElement | null;
        remembered: BioageReportSystem | null;
        undo: { anchor: HTMLSelectElement; moves: BioageUnitMove[]; storage: string | null } | null;
    };
    const reportStates = new WeakMap<HTMLFormElement, BioageReportState>();
    const reportSyncs = new WeakSet<BioageBiomarkerEntryController>();
    let movingReportUnits = false;
    // Strips come and go in fields other than the one in use, often above it
    // (urea above glucose). The control in use stays where the finger left it.
    let reportKeepArmed = false;
    let reportKeepTarget: EventTarget | null | undefined = null;
    type BioageReportKeep = { element: HTMLElement; top: number };
    let reportKeep: BioageReportKeep | null = null;

    function beforeReportChange(): void {
        if (!reportKeepArmed) return;
        reportKeepArmed = false;
        // The field just edited, or else the control in use. A pressed band is
        // already gone by now; its field is what the finger is over.
        const edited = reportKeepTarget instanceof HTMLElement && reportKeepTarget.getClientRects().length ? reportKeepTarget : null;
        const focused = edited ?? document.activeElement;
        if (focused instanceof HTMLElement && focused !== document.body) reportKeep = { element: focused, top: focused.getBoundingClientRect().top };
    }

    function getReportState(form: HTMLFormElement): BioageReportState {
        let state = reportStates.get(form);
        if (!state) reportStates.set(form, state = { anchor: null, remembered: null, undo: null });
        return state;
    }

    // Units whose band holds the typed number, in band order. Empty while the
    // number is incomplete, as unitHint reads it.
    function fittingUnitOptions(input: HTMLInputElement, select: HTMLSelectElement): HTMLOptionElement[] {
        const bands = bioageUnitBands[bioageUnitBandAliases[input.id] ?? input.id];
        const text = input.value.trim();
        const value = parseBiomarkerInput(text);
        if (!bands || BIOAGE_DIFFERENTIALS.has(input.id) || !Number.isFinite(value) || !value || /[.,]$/.test(text)) return [];
        const options = Array.from(select.options);
        return bands.filter(([, low, high]) => value >= low && value <= high)
            .flatMap(([units]) => options.filter(option => units.includes(option.text)));
    }

    function revealedSystem(input: HTMLInputElement, select: HTMLSelectElement): BioageReportSystem | null {
        const units = bioageReportUnits[input.id];
        if (!units || !explicitUnits.has(select)) return null;
        const system = units.reveals.find(candidate => units[candidate] === select.selectedOptions[0]?.text) ?? null;
        // A chosen unit its own number contradicts says nothing about the report.
        return system && (!input.value.trim() || fittingUnitOptions(input, select).includes(select.selectedOptions[0]!)) ? system : null;
    }

    function readReportSystem(controller: BioageBiomarkerEntryController): { system: BioageReportSystem | null; anchor: HTMLSelectElement | null } {
        const state = getReportState(controller.form);
        const found = new Map<HTMLSelectElement, BioageReportSystem>();
        for (const input of controller.inputs) {
            const select = document.getElementById(input.id + 'Unit');
            const system = select instanceof HTMLSelectElement ? revealedSystem(input, select) : null;
            if (system) found.set(select as HTMLSelectElement, system);
        }
        const systems = new Set(found.values());
        // A mixed report is read field by field, as before.
        if (systems.size > 1) return { system: null, anchor: null };
        if (!systems.size) return { system: state.remembered, anchor: null };
        const anchor = state.anchor && found.has(state.anchor) ? state.anchor : [...found.keys()].pop()!;
        return { system: found.get(anchor)!, anchor };
    }

    // Menus the report would move. A typed number moves only when it is read
    // in the report's unit and not in the current one; a unit chosen by hand stays.
    function reportFollowMoves(controller: BioageBiomarkerEntryController, system: BioageReportSystem): BioageUnitMove[] {
        const moves: BioageUnitMove[] = [];
        for (const input of controller.inputs) {
            const units = bioageReportUnits[input.id];
            const select = document.getElementById(input.id + 'Unit');
            if (!units || !(select instanceof HTMLSelectElement) || explicitUnits.has(select)) continue;
            const option = Array.from(select.options).find(candidate => candidate.text === units[system]);
            if (!option || option.index === select.selectedIndex) continue;
            if (input.value.trim()) {
                const fitting = fittingUnitOptions(input, select);
                if (!fitting.includes(option) || fitting.includes(select.selectedOptions[0]!)) continue;
            }
            moves.push({ select, from: select.selectedIndex, to: option.index });
        }
        return moves;
    }

    // Units to choose between: a number no single unit explains, or, once the
    // report's system is known, a field whose number cannot tell its unit.
    function unitChoices(input: HTMLInputElement, select: HTMLSelectElement, system: BioageReportSystem | null): HTMLOptionElement[] {
        if (explicitUnits.has(select)) return [];
        const fitting = fittingUnitOptions(input, select);
        const current = select.selectedOptions[0];
        if (!current) return [];
        if (!fitting.includes(current)) return unitHint(input, select) === 'far' && fitting.length > 1 ? fitting : [];
        const asked = system ? bioageReportQuestions[input.id]?.[system] : undefined;
        if (!asked || (asked.length === 1 && asked[0] === current.text)) return [];
        const choices = [current, ...fitting.filter(option => option !== current && asked.includes(option.text))];
        return choices.length > 1 ? choices : [];
    }

    function chooseUnit(select: HTMLSelectElement, index: number): void {
        select.selectedIndex = index;
        select.dispatchEvent(new Event('input', { bubbles: true }));
        select.dispatchEvent(new Event('change', { bubbles: true }));
        select.focus({ preventScroll: true });
    }

    // A second click of a double press, or a tap that lands as a control
    // changes under the pointer, must not act a second time.
    function isRepeatedUnitPress(event: MouseEvent, shownAt: number): boolean {
        return event.isTrusted && (event.detail > 1 || event.timeStamp < shownAt + 450);
    }

    function guardHeldUnitKey(button: HTMLElement): void {
        button.addEventListener('keydown', event => {
            if (event.repeat && (event.key === 'Enter' || event.key === ' ')) event.preventDefault();
        });
    }

    function syncUnitChoices(input: HTMLInputElement, select: HTMLSelectElement, choices: HTMLOptionElement[]): void {
        const id = input.id + '-unit-choices';
        let strip = document.getElementById(id);
        const key = choices.map(option => option.index).join(' ');
        if (!choices.length) {
            if (strip && !strip.hidden) {
                beforeReportChange();
                strip.hidden = true;
            }
            return;
        }
        if (!strip) {
            strip = document.createElement('div');
            strip.id = id;
            strip.className = 'bioage-unit-choices';
            strip.setAttribute('role', 'group');
            strip.setAttribute('aria-label', getBiomarkerLabel(input) + ' unit');
            strip.addEventListener('click', event => {
                const button = (event.target as Element).closest<HTMLButtonElement>('.bioage-unit-choice');
                if (!button || isRepeatedUnitPress(event, Number(strip!.dataset.shownAt))) return;
                const option = select.options[Number(button.value)];
                if (option && unitChoices(input, select, readReportSystem(getControllerForInput(input)!).system).includes(option)) {
                    chooseUnit(select, option.index);
                }
            });
            strip.addEventListener('focusin', event => {
                if (event.target instanceof HTMLButtonElement) ensureBioageControlVisible(event.target);
            });
            guardHeldUnitKey(strip);
            strip.dataset.shownAt = String(performance.now());
            beforeReportChange();
            (document.getElementById(input.id + '-unit-suggestion') ?? select).after(strip);
        }
        if (strip.dataset.choices !== key) {
            beforeReportChange();
            strip.dataset.choices = key;
            const lead = document.createElement('span');
            lead.textContent = 'Use';
            lead.setAttribute('aria-hidden', 'true');
            const list = document.createElement('span');
            strip.replaceChildren(lead, list);
            list.append(...choices.map(option => {
                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'bioage-unit-choice';
                button.value = String(option.index);
                button.textContent = option.text;
                button.setAttribute('aria-label', `Use ${option.text} for ${getBiomarkerLabel(input)}`);
                return button;
            }));
        }
        if (strip.hidden) {
            beforeReportChange();
            strip.hidden = false;
            strip.dataset.shownAt = String(performance.now());
        }
    }

    function getControllerForInput(input: HTMLInputElement): BioageBiomarkerEntryController | null {
        for (const controller of biomarkerEntryControllers.values()) {
            if (controller.inputs.includes(input)) return controller;
        }
        return null;
    }

    function listUnits(options: (HTMLOptionElement | undefined)[]): string {
        return [...new Set(options.map(option => option?.text ?? ''))].filter(Boolean).join(' · ');
    }

    function listFields(moves: BioageUnitMove[]): string {
        const names = moves.map(move => getBiomarkerLabel(getBiomarkerInputForUnitSelect(move.select)!));
        return names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}` : names[0] ?? '';
    }

    function previewReportMoves(moves: BioageUnitMove[], on: boolean): void {
        for (const { select } of moves) select.closest('.input-group')?.classList.toggle('bioage-unit--preview', on);
    }

    function syncReportFollow(controller: BioageBiomarkerEntryController, input: HTMLInputElement, select: HTMLSelectElement,
        offer: { system: BioageReportSystem; moves: BioageUnitMove[] } | null): void {
        const state = getReportState(controller.form);
        const undo = state.undo?.anchor === select ? state.undo : null;
        const id = input.id + '-unit-follow';
        let button = document.getElementById(id) as HTMLButtonElement | null;
        if (!undo && !offer?.moves.length) {
            if (button && !button.hidden) {
                beforeReportChange();
                button.hidden = true;
                button.dispatchEvent(new Event('lwc:unit-follow-hidden'));
            }
            return;
        }
        if (!button) {
            const created = document.createElement('button');
            button = created;
            created.type = 'button';
            created.id = id;
            created.className = 'bioage-unit-follow';
            created.addEventListener('focus', () => ensureBioageControlVisible(created));
            const moves = () => {
                const current = getReportState(controller.form);
                return current.undo?.anchor === select ? current.undo.moves
                    : readReportSystem(controller).anchor === select ? reportFollowMoves(controller, readReportSystem(controller).system!) : [];
            };
            const preview = (on: boolean) => previewReportMoves(moves(), on && !created.hidden);
            created.addEventListener('pointerenter', event => { if (event.pointerType === 'mouse') preview(true); });
            created.addEventListener('pointerleave', () => preview(false));
            created.addEventListener('focus', () => { if (created.matches(':focus-visible')) preview(true); });
            created.addEventListener('blur', () => preview(false));
            created.addEventListener('lwc:unit-follow-hidden', () => controller.form.querySelectorAll('.bioage-unit--preview').forEach(group => group.classList.remove('bioage-unit--preview')));
            created.addEventListener('click', event => {
                if (isRepeatedUnitPress(event, Number(created.dataset.shownAt))) return;
                const before = moves();
                previewReportMoves(before, false);
                if (created.dataset.bioageFollow === 'undo') undoReportFollow(controller);
                else followReport(controller, select);
                // A tap leaves :hover behind on touch screens.
                if ((event.pointerType === 'mouse' && created.matches(':hover')) || created.matches(':focus-visible')) previewReportMoves(moves(), true);
            });
            guardHeldUnitKey(created);
            const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
            icon.setAttribute('viewBox', '0 0 24 24');
            icon.setAttribute('aria-hidden', 'true');
            icon.setAttribute('focusable', 'false');
            const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
            path.setAttribute('d', BIOAGE_FOLLOW_ICON);
            icon.append(path);
            const text = document.createElement('span');
            created.append(icon, text);
            beforeReportChange();
            (document.getElementById(input.id + '-unit-choices') ?? document.getElementById(input.id + '-unit-suggestion') ?? select).after(created);
        }
        const mode = undo ? 'undo' : 'follow';
        const moves = undo ? undo.moves : offer!.moves;
        // The offer names the units it would use. The way back is the arrow of
        // the proof editor's undo, right where the offer was pressed.
        const units = listUnits(moves.map(move => move.select.options[undo ? move.from : move.to]));
        const text = undo ? '' : 'Use ' + units;
        const label = undo ? `Undo: ${units} for ${listFields(moves)}` : `Use ${units} for ${listFields(moves)}`;
        const span = button.querySelector('span')!;
        if (button.dataset.bioageFollow !== mode || span.textContent !== text) {
            beforeReportChange();
            if (button.dataset.bioageFollow !== mode) button.dataset.shownAt = String(performance.now());
            button.dataset.bioageFollow = mode;
            span.textContent = text;
        }
        setAttributeIfChanged(button, 'aria-label', label);
        if (button.hidden) {
            beforeReportChange();
            button.hidden = false;
            button.dataset.shownAt = String(performance.now());
        }
    }

    function moveReportUnits(controller: BioageBiomarkerEntryController, moves: BioageUnitMove[], back: boolean): void {
        movingReportUnits = true;
        try {
            for (const move of moves) {
                move.select.selectedIndex = back ? move.from : move.to;
                move.select.dispatchEvent(new Event('change', { bubbles: true }));
                if (!isLiveInstrumentBound()) morphUnitSelect(move.select);
            }
        } finally {
            movingReportUnits = false;
        }
        syncReportUnits(controller);
        saveBioageDraft(controller);
    }

    function followReport(controller: BioageBiomarkerEntryController, anchor: HTMLSelectElement): void {
        const { system, anchor: current } = readReportSystem(controller);
        if (!system || current !== anchor) return;
        const moves = reportFollowMoves(controller, system);
        if (!moves.length) return;
        const state = getReportState(controller.form);
        state.undo = { anchor, moves, storage: getLocalItem(BIOAGE_REPORT_UNITS_KEY) };
        setLocalItem(BIOAGE_REPORT_UNITS_KEY, system === 'us' ? 'us' : 'stored');
        moveReportUnits(controller, moves, false);
    }

    function undoReportFollow(controller: BioageBiomarkerEntryController): void {
        const state = getReportState(controller.form);
        const undo = state.undo;
        if (!undo) return;
        state.undo = null;
        // A menu changed since is the reader's, and stays.
        const moves = undo.moves.filter(move => move.select.selectedIndex === move.to && !explicitUnits.has(move.select));
        if (undo.storage === null) removeLocalItem(BIOAGE_REPORT_UNITS_KEY);
        else setLocalItem(BIOAGE_REPORT_UNITS_KEY, undo.storage);
        moveReportUnits(controller, moves, true);
    }

    // Check again once the current edit is over: a script that fills several
    // fields (a pasted report) can mark their units chosen after their events.
    function scheduleReportUnits(controller: BioageBiomarkerEntryController, edit?: EventTarget | null): void {
        syncReportUnits(controller, edit);
        if (reportSyncs.has(controller)) return;
        reportSyncs.add(controller);
        queueMicrotask(() => {
            reportSyncs.delete(controller);
            if (!controller.restoring) syncReportUnits(controller);
        });
    }

    function syncReportUnits(controller: BioageBiomarkerEntryController, edit?: EventTarget | null): void {
        const { system, anchor } = readReportSystem(controller);
        const undo = getReportState(controller.form).undo;
        const offer = !undo && system && anchor ? { system, moves: reportFollowMoves(controller, system) } : null;
        reportKeepArmed = true;
        reportKeepTarget = edit;
        reportKeep = null;
        try {
            for (const input of controller.inputs) {
                const select = document.getElementById(input.id + 'Unit');
                if (!(select instanceof HTMLSelectElement) || select.classList.contains('bioage-fixed-unit-select')) continue;
                syncUnitChoices(input, select, unitChoices(input, select, system));
                if (bioageReportUnits[input.id] || document.getElementById(input.id + '-unit-follow')) {
                    syncReportFollow(controller, input, select, select === anchor ? offer : null);
                }
            }
        } finally {
            reportKeepArmed = false;
            reportKeepTarget = null;
        }
        // Set by beforeReportChange while the fields were synced.
        const keep = reportKeep as BioageReportKeep | null;
        reportKeep = null;
        if (!keep?.element.isConnected) return;
        const moved = keep.element.getBoundingClientRect().top - keep.top;
        if (Math.abs(moved) >= 1) window.scrollBy({ top: moved, behavior: 'instant' });
    }

    // A report system chosen on an earlier visit starts the fields whose
    // numbers tell it. Urea, vitamin D and CRP keep the browser's units and ask.
    function applyRememberedReportUnits(controller: BioageBiomarkerEntryController): void {
        const stored = getLocalItem(BIOAGE_REPORT_UNITS_KEY);
        const system: BioageReportSystem | null = stored === 'us' ? 'us' : stored === 'stored' ? 'si' : null;
        if (!system || new URLSearchParams(location.search).get('fake') === '1') return;
        let moved = false;
        for (const input of controller.inputs) {
            const units = bioageReportUnits[input.id];
            const select = document.getElementById(input.id + 'Unit');
            if (!units || !(select instanceof HTMLSelectElement) || explicitUnits.has(select) || input.value.trim()) continue;
            const option = Array.from(select.options).find(candidate => candidate.text === units[system]);
            if (!option || option.index === select.selectedIndex) continue;
            select.selectedIndex = option.index;
            moved = true;
        }
        if (moved) getReportState(controller.form).remembered = system;
    }

    function fillPanelValues(clock: BioageClock, read: (key: string) => unknown): void {
        for (const [key, id] of Object.entries(panelFields(clock))) {
            const value = toFiniteBiomarkerNumber(read(key));
            if (value === null) continue;
            const input = document.querySelector<HTMLInputElement>(`#${id}`);
            const unit = document.querySelector<HTMLSelectElement>(`#${id}Unit`);
            if (!input || !unit) continue;
            // URL and proof handoffs use canonical units, independent of the user's last selection.
            input.value = String(value);
            unit.value = clock === 'pheno' && id === 'crp' ? '10' : '1';
            explicitUnits.add(unit);
        }
    }

    // This fragment selects a local import control only. Never parse measurements
    // from the fragment, persist the text, or put the selected file in a form.
    function offerResultImport(controller: BioageBiomarkerEntryController): void {
        if (controller.isUpdate) return;
        const { form, clock } = controller;
        const syncImport = () => {
            // A same-tab link can reopen the importer after its controls became a receipt.
            form.querySelector('.result-import')?.remove();
            const startWithPaste = location.hash === '#paste-results';
            if (!startWithPaste && location.hash !== '#import-results') return;
            const box = document.createElement('section');
            box.className = 'result-import';
            box.setAttribute('aria-label', 'Load LWC results');
            box.innerHTML = '<div><strong>Use saved results</strong><small role="status">LWC text file · Opens on this device</small></div>' +
                '<button type="button"><i class="fa-solid fa-file-import" aria-hidden="true"></i> Open file</button>' +
                '<button type="button" aria-expanded="false">Paste</button>';
            const note = box.querySelector('small')!;
            const open = box.querySelector('button')!;
            const paste = box.querySelector('button:last-child') as HTMLButtonElement;
            const input = document.createElement('textarea');
            input.setAttribute('aria-label', 'Paste one LWC results block');
            input.placeholder = 'Paste one LWC results block';
            input.rows = 2;
            input.autocomplete = 'off';
            input.spellcheck = false;
            input.hidden = !startWithPaste;
            paste.setAttribute('aria-expanded', String(startWithPaste));
            box.append(input);
            form.querySelector('.lwc-wizard-nav')!.after(box);

            function invalid(): void {
                note.textContent = 'Use a complete LWC ' + clock + ' age file from one draw.';
                note.setAttribute('role', 'alert');
            }
            function load(text: string): void {
                if (text.length > 2048) return invalid();
                const lines = text.trim().split(/\r?\n/);
                const fields = Object.entries(panelFields(clock));
                if (lines.shift() !== 'LWC/1 ' + clock || lines.length !== fields.length) return invalid();
                const values = new Map<string, number>();
                const aliases: Record<string, string> = { rcdw: 'rdw', ap: 'alp', lymphocyte_percentage: 'lymphocyte' };
                for (const line of lines) {
                    const match = /^([a-z0-9_]+)\s+(\d+(?:\.\d+)?(?:e[+-]?\d+)?)\s+(\S+)$/.exec(line);
                    const field = match && fields.find(([, id]) => (aliases[id] ?? id) === match[1]);
                    if (!match || !field || values.has(field[0])) return invalid();
                    const [key, id] = field;
                    const definition = EMBEDDED_CLOCK_UNITS[match[1]!];
                    if (!definition) return invalid();
                    const [, low, high, units] = definition;
                    const value = Number(match[2]);
                    if (match[3] !== Object.keys(units)[0] || !Number.isFinite(value) || value < low || value > high ||
                        !form.querySelector('#' + id + 'Unit')) return invalid();
                    values.set(key, value);
                }

                // Replace an entire draw atomically, never merge it with a previous draft.
                if (controller.inputs.some(field => field.value.trim()) &&
                    !window.confirm('Replace the current results and draw date with this panel?')) return;
                if (controller.step === 2) form.querySelector<HTMLElement>('#lwcDot1')?.click();
                const draw = form.querySelector<HTMLInputElement>('#blood-draw-date')!;
                draw.value = '';
                draw.dispatchEvent(new Event('input', { bubbles: true }));
                fillPanelValues(clock, key => values.get(key));
                for (const field of controller.inputs) {
                    field.dispatchEvent(new Event('input', { bubbles: true }));
                }
                syncBiomarkerExamplePlaceholders(form);
                syncBiomarkerCompletion(controller);
                saveBioageDraft(controller);
                box.replaceChildren(note);
                note.setAttribute('role', 'status');
                note.textContent = values.size + ' results loaded. Check the dates and values against your report.';
                box.classList.add('is-loaded');
                history.replaceState(history.state, '', location.pathname + location.search);
                const year = form.querySelector<HTMLSelectElement>('#dob-year')!;
                (year.value ? draw : year).focus({ preventScroll: true });
            }
            const file = document.createElement('input');
            file.type = 'file';
            file.accept = '.txt,text/plain';
            open.onclick = () => file.click();
            // The latest selection or paste owns both the results and any error.
            let importAttempt = 0;
            file.onchange = async () => {
                const selected = file.files?.[0];
                file.value = '';
                if (!selected) return;
                const attempt = ++importAttempt;
                if (selected.size > 2048) return invalid();
                const current = () => open.isConnected && attempt === importAttempt;
                // A new edit belongs to the draw on screen, not the file still opening.
                const edited = () => { ++importAttempt; };
                form.addEventListener('input', edited, { once: true });
                try {
                    const text = await selected.text();
                    if (current()) load(text);
                } catch {
                    if (current()) invalid();
                } finally {
                    form.removeEventListener('input', edited);
                }
            };
            paste.onclick = () => {
                input.hidden = !input.hidden;
                paste.setAttribute('aria-expanded', String(!input.hidden));
                if (!input.hidden) input.focus();
            };
            input.oninput = () => {
                const text = input.value;
                input.value = '';
                if (!text.trim()) return;
                ++importAttempt;
                load(text);
            };
        };
        syncImport();
        window.addEventListener('hashchange', syncImport);
    }

    // Only the fresh measurements go to proof. Score the union for this exact draw.
    function readMeasuredPanel(clock: BioageClock, age: number): BioageMeasuredPanel | null {
        const excess = excessiveDifferentials(clock);
        if (excess) {
            document.getElementById(excess.at(-1)!)?.focus();
            return null;
        }
        const submitted: Record<string, number> = {};
        const fields = panelFields(clock);
        for (const [key, id] of Object.entries(fields)) {
            const input = document.querySelector<HTMLInputElement>(`#${id}`);
            if (!input) return null;
            if (!input.value.trim() && !input.validity.badInput) continue;
            const value = readConvertedBiomarkerValue(id, clock, 'submission');
            if (!isCompleteBiomarkerInput(input) || !Number.isFinite(value) || (id === 'wbc' && value <= 0)) {
                if (differentialError(input)) {
                    setBiomarkerError(input, true);
                    input.focus();
                    return null;
                }
                const needsWbc = BIOAGE_DIFFERENTIALS.has(id)
                    && !Number.isFinite(value) && isCompleteBiomarkerInput(input);
                const target = needsWbc ? document.getElementById('wbc') : input;
                const message = needsWbc
                    ? 'Enter WBC from this draw to convert absolute counts, or enter the differential as a percentage.'
                    : `Please enter a valid value for ${getBiomarkerLabel(input)}.`;
                void window.customAlert(message).then(() => target?.focus());
                return null;
            }
            submitted[key] = value;
        }

        if (!Object.keys(submitted).length) return null;
        const draw = { ...approvedDraw(clock), ...submitted };
        const values = Object.fromEntries(Object.keys(fields).filter(key => key in draw).map(key => [key, draw[key]!]));
        const count = Object.keys(values).length;
        const complete = count === Object.keys(fields).length;
        if (!complete && !isUpdateMode()) return null;

        const phenoKeys = Object.keys(phenoFields);
        const pheno = window.PhenoAge;
        const bortz = window.BortzAge;
        if (!pheno || (clock === 'bortz' && !bortz)) return null;
        const phenoCount = phenoKeys.filter(key => key in values).length;
        const phenoAge = phenoCount === phenoKeys.length
            ? pheno.calculatePhenoAge([
                age, values.AlbGL!, values.CreatUmolL!, values.GluMmolL!, Math.log(values.CrpMgL! / 10),
                values.Wbc1000cellsuL!, values.LymPc!, values.McvFL!, values.RdwPc!, values.AlpUL!
            ])
            : NaN;
        let bortzAge = NaN;
        if (bortz && Object.keys(bortzFields).every(key => key in draw)) {
            const model = new Map(Object.entries(bortzFields).map(([key, id]) => [id, draw[key]!]));
            // Bortz takes these two as counts, even when the WBC and the
            // percentages came from separate reports for the same draw.
            model.set(bortzFields.MonocytePc, draw.Wbc1000cellsuL! * draw.MonocytePc! / 100);
            model.set(bortzFields.NeutrophilPc, draw.Wbc1000cellsuL! * draw.NeutrophilPc! / 100);
            bortzAge = bortz.calculateBortzAge([age, ...bortz.features.slice(1).map(marker => model.get(marker.id)!)]);
        }
        return { values, submitted, count, complete, phenoCount, phenoAge, bortzAge };
    }

    function showPartialReview(clock: BioageClock, panel: BioageMeasuredPanel): void {
        const result = document.getElementById(`${clock}AgeResult`)!;
        document.getElementById('animatedAge')?.classList.remove('age-average', 'age-good', 'age-excellent');
        delete result.dataset.chronologicalAge;
        const review = document.createElement('div');
        review.className = 'bioage-partial-review';
        review.setAttribute('role', 'status');
        const heading = document.createElement('strong');
        heading.textContent = `${panel.count} measurement${panel.count === 1 ? '' : 's'}`;
        review.append(heading);

        function clockRow(label: string, count: number, total: number, score: number): void {
            const row = document.createElement('div');
            row.className = 'bioage-clock-coverage';
            const name = document.createElement('span');
            name.textContent = label;
            const value = document.createElement('strong');
            value.textContent = Number.isFinite(score) ? `${score.toFixed(1)} years` : `${count} / ${total} markers`;
            const track = document.createElement('span');
            track.setAttribute('aria-hidden', 'true');
            track.style.setProperty('--coverage', `${100 * count / total}%`);
            row.classList.toggle('is-scored', Number.isFinite(score));
            row.append(name, value, track);
            review.append(row);
        }
        clockRow('PhenoAge', panel.phenoCount, Object.keys(phenoFields).length, panel.phenoAge);
        if (clock === 'bortz') clockRow('Bortz Age', panel.count, Object.keys(bortzFields).length, panel.bortzAge);

        document.getElementById('validAgeInput')!.style.display = 'none';
        document.getElementById('ensureCorrectInputSuggestion')!.style.display = 'none';
        result.append(review);
        result.classList.add('show');
        const next = document.querySelector<HTMLButtonElement>('#continueButton')!;
        next.disabled = false;
        next.classList.add('show');
        updateCalculateButton();
        syncBioageResultVisibility();
    }

    function readConvertedBiomarkerValue(
        inputId: string,
        clock: BioageClock,
        representation: 'model' | 'submission',
        useReference = false
    ): number {
        const input = document.getElementById(inputId);
        const unit = document.getElementById(`${inputId}Unit`);
        if (!(input instanceof HTMLInputElement) || !(unit instanceof HTMLSelectElement)) return NaN;
        if (inputId === 'wbc' && !input.value.trim() && !input.validity.badInput && !useReference) {
            return approvedDraw(clock)?.Wbc1000cellsuL ?? NaN;
        }
        if (!input.value.trim() && !input.validity.badInput && useReference) {
            if (clock === 'pheno' || inputId === 'wbc') return phenoReferenceValues[inputId] ?? NaN;
            const feature = window.BortzAge?.features.find(candidate => candidate.id === inputId);
            return feature ? (feature.isLog ? Math.exp(feature.mean) : feature.mean) : NaN;
        }
        if (inputId === 'crp') {
            const { mgL } = readCrpEntry();
            return representation === 'model' && clock === 'pheno' ? Math.log(mgL / 10) : mgL;
        }
        const raw = toFiniteBiomarkerNumber(input.value);
        const conversion = Number(unit.value);
        if (raw === null || !Number.isFinite(conversion) || conversion <= 0 || differentialError(input)) return NaN;
        const unitText = unit.selectedOptions[0]?.textContent?.trim() ?? '';
        if (inputId === 'hba1c') {
            if (unitText.includes('%')) return 10.929 * (raw - 2.15);
            if (unitText.includes('eAG')) {
                const mgDl = unitText.includes('mmol/L') ? raw * 18.018 : raw;
                return 10.929 * ((mgDl + 46.7) / 28.7 - 2.15);
            }
        }
        const value = raw / conversion;
        // The application stores every differential as a percentage. The Bortz
        // model uses absolute counts for monocytes and neutrophils.
        const modelUsesCount = representation === 'model'
            && (inputId === 'monocyte_percentage' || inputId === 'neutrophil_percentage');
        if (BIOAGE_DIFFERENTIALS.has(inputId) && unitText !== '%') {
            // A reference WBC cannot validate a measured count, even for a partial reading.
            const wbc = readBiomarkerModelValue('wbc', clock);
            if (!(wbc > 0)) return NaN;
            return modelUsesCount ? value : value / wbc * 100;
        }
        if (modelUsesCount) {
            const wbc = readBiomarkerModelValue('wbc', clock, useReference);
            return wbc > 0 ? wbc * raw / 100 : NaN;
        }
        return value;
    }

    function normalizeUnitText(value: unknown): string {
        return String(value || '').replace(/\s+/g, ' ').trim();
    }

    // Preserve what was typed/pasted in the text field. Parse only at the
    // numeric boundary, before unit conversion, scoring, or submission.
    function parseBiomarkerInput(value: unknown): number {
        if (typeof value === 'number') return Number.isFinite(value) ? value : NaN;
        if (typeof value !== 'string') return NaN;
        let text = value.trim().replace(/\u2212/g, '-');
        // A lone comma followed by three digits can be either a decimal or
        // a thousands separator. Never decide that from the browser's locale.
        if (/^[+-]?[1-9]\d{0,2},\d{3}$/.test(text)) return NaN;
        if (/^[+-]?\d{1,3}(?:,\d{3})+\.\d+$/.test(text)) {
            text = text.replace(/,/g, '');
        } else if (/^[+-]?\d{1,3}(?:\.\d{3})+,\d+$/.test(text)) {
            text = text.replace(/\./g, '').replace(',', '.');
        } else if (/^[+-]?\d{1,3}(?:[ \u00a0\u202f]\d{3})+(?:[.,]\d+)?$/.test(text)) {
            text = text.replace(/[ \u00a0\u202f]/g, '').replace(',', '.');
        } else {
            text = text.replace(',', '.');
        }
        if (!/^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?$/.test(text)) return NaN;
        const number = Number(text);
        return Number.isFinite(number) ? number : NaN;
    }

    // Keep the reported limit separate from the concentration used by both clocks.
    function parseCrpEntry(text: string, selectedUnit: string): BioageCrpEntry {
        const value = text.trim();
        if (/^negative$/i.test(value)) return { mgL: 1, report: value, unit: selectedUnit };
        const bound = /^((?:<\s*|less\s+than\s+)([0-9]*[.,]?[0-9]+))\s*(mg\/(?:dL|L))?$/i.exec(value);
        const unit = bound?.[3] ? (/dl$/i.test(bound[3]) ? 'mg/dL' : 'mg/L') : selectedUnit;
        const number = parseBiomarkerInput(bound ? bound[2] : value);
        const mgL = unit === 'mg/dL' ? Number((number * 10).toPrecision(15)) : number;
        if (!bound) return { mgL, unit };
        if (!Number.isFinite(mgL) || mgL <= 0) return { mgL: NaN, unit };
        return { mgL, unit, valueWithLimit: bound[1]!, report: bound[1] + ' ' + unit };
    }

    // A lab report prints a unit beside the number, and often a high or low
    // flag. Only text the field refuses is read this way, and only a unit that
    // names one of this field's own units is taken. Nothing else is guessed.
    const SUPERSCRIPT_DIGITS = '⁰¹²³⁴⁵⁶⁷⁸⁹';
    function canonicalUnit(text: string): string {
        // Keep 109/L distinct from 10⁹/L, and the prefix µ distinct from a
        // unit of enzyme activity (U). Never join separate digits or words.
        return text.trim().toLowerCase().replace(/\s*([/()])\s*/g, '$1')
            .replace(/[µμ](?=[a-z])/g, 'u')
            .replace(/[⁰¹²³⁴⁵⁶⁷⁸⁹]+(?=\/)/g, power => '^' + Array.from(power, digit => SUPERSCRIPT_DIGITS.indexOf(digit)).join(''))
            .replace(/^(?:[x×*]\s*)?10\s*(?:\^|e|\*\*)\s*(?=\d)/, '10^');
    }

    function unitNames(label: string, field: string): string[] {
        const names = [label];
        const parts = /^(.*?)\s*\((.+)\)$/.exec(label.trim());
        // "mmol/mol (IFCC)" also answers to "mmol/mol". "BUN (mg/dL)" answers to
        // "mg/dL" on the Urea/BUN field, but "eAG (mg/dL)" is not HbA1c.
        if (parts && /[/%]/.test(parts[1]!)) names.push(parts[1]!);
        else if (parts && field.toLowerCase().includes(parts[1]!.toLowerCase())) names.push(parts[2]!);
        return names.map(canonicalUnit);
    }

    function matchUnitOption(select: HTMLSelectElement, unit: string): HTMLOptionElement | null {
        const wanted = canonicalUnit(unit);
        const field = select.getAttribute('aria-label') ?? '';
        // "mg/dL" names both urea units on Bortz. A name that fits two is refused.
        const matches = Array.from(select.options).filter(option => unitNames(option.text, field).includes(wanted));
        return matches.length === 1 ? matches[0]! : null;
    }

    // The editor owns the text history. Only pair unit switches with the
    // corresponding raw/normalized edits, so undo can't rescore an old number
    // in the new unit. Manual unit choices supersede these switches.
    type LabUnitEdit = { raw: string; number: string; before: number; after: number; manual: boolean };
    const labUnits = new WeakMap<HTMLInputElement, { undo: LabUnitEdit[]; redo: LabUnitEdit[] }>();

    function setLabUnit(select: HTMLSelectElement, index: number, manual: boolean): void {
        if (manual) explicitUnits.add(select);
        else explicitUnits.delete(select);
        if (select.selectedIndex === index) return;
        select.selectedIndex = index;
        // Refresh the unit's own listeners. The enclosing field edit already
        // updates completion, drafts and the score for the entire form.
        select.dispatchEvent(new Event('change'));
        if (isLiveInstrumentBound()) morphUnitSelect(select);
    }

    function restoreLabUnit(input: HTMLInputElement, undo: boolean): void {
        const history = labUnits.get(input);
        if (!history) return;
        const from = undo ? history.undo : history.redo;
        const edit = from.at(-1);
        if (!edit || input.value !== (undo ? edit.raw : edit.number)) return;
        const select = document.getElementById(input.id + 'Unit');
        if (!(select instanceof HTMLSelectElement) || select.selectedIndex !== (undo ? edit.after : edit.before)) return;
        from.pop();
        (undo ? history.redo : history.undo).push(edit);
        setLabUnit(select, undo ? edit.before : edit.after, !undo || edit.manual);
    }

    function takeLabSpelling(input: HTMLInputElement, pasted = false): void {
        const select = document.getElementById(input.id + 'Unit');
        const raw = input.value;
        let text = raw.trim();
        if (!(select instanceof HTMLSelectElement) || !text || hasValidEntry(input)) return;
        const lead = /^(?:\([HL]\)|[HL])\s+/.exec(text);
        if (lead) text = text.slice(lead[0].length);
        const trail = /\s+(?:\([HL]\)|[HL])$/.exec(text);
        if (trail) {
            if (lead) return;
            text = text.slice(0, -trail[0].length);
        }
        const reading = /^([+-]?(?:\d[\d.,]*|[.,]\d+))\s*(\S.*)?$/.exec(text);
        if (!reading || !Number.isFinite(parseBiomarkerInput(reading[1]))) return;
        const option = reading[2] ? matchUnitOption(select, reading[2]) : null;
        if (reading[2] ? !option : !(lead || trail)) return;
        // Replace through the editor while the field has focus, so Ctrl+Z
        // brings back the text exactly as it was pasted.
        const number = reading[1]!;
        const focused = document.activeElement === input;
        const before = select.selectedIndex;
        const replace = () => {
            if (focused) input.select();
            const manual = explicitUnits.has(select);
            if (option) setLabUnit(select, option.index, true);
            if (!focused || !document.execCommand('insertText', false, number)) {
                input.value = number;
                labUnits.delete(input);
                if (focused) input.dispatchEvent(new Event('input', { bubbles: true }));
            } else if (option && option.index !== before) {
                const history = labUnits.get(input) ?? { undo: [], redo: [] };
                history.undo.push({ raw, number, before, after: option.index, manual });
                history.redo.length = 0;
                labUnits.set(input, history);
            }
        };

        if (!pasted || !focused) {
            replace();
            return;
        }
        // WebKit records the paste after its input event. A nested replacement
        // makes Undo restore the previous number with the pasted unit.
        window.setTimeout(() => {
            if (document.activeElement === input && input.value === raw && select.selectedIndex === before) replace();
        }, 0);
    }

    function readCrpEntry(): BioageCrpEntry {
        const input = document.querySelector<HTMLInputElement>('#crp');
        const select = document.querySelector<HTMLSelectElement>('#crpUnit');
        return parseCrpEntry(input?.value || '', select?.selectedOptions[0]?.textContent?.trim() || 'mg/L');
    }

    function restoreReportedCrp(report: unknown): void {
        if (typeof report !== 'string') return;
        const entry = parseCrpEntry(report, 'mg/L');
        const input = document.querySelector<HTMLInputElement>('#crp');
        const select = document.querySelector<HTMLSelectElement>('#crpUnit');
        const option = select && Array.from(select.options).find(option => option.text === entry.unit);
        if (entry.report && input && select && option) {
            input.value = entry.valueWithLimit ?? entry.report;
            select.value = option.value;
        }
    }

    function hasValidEntry(input: HTMLInputElement): boolean {
        return Number.isFinite(input.id === 'crp' ? readCrpEntry().mgL : parseBiomarkerInput(input.value));
    }

    function toFiniteBiomarkerNumber(value: unknown): number | null {
        const number = parseBiomarkerInput(value);
        return Number.isFinite(number) ? number : null;
    }

    function hasFiniteBiomarkerValue(value: unknown): boolean {
        return toFiniteBiomarkerNumber(value) !== null;
    }

    function formatBiomarkerPlaceholderValue(value: unknown): string | null {
        const number = toFiniteBiomarkerNumber(value);
        if (number === null) return null;

        return Number(number.toFixed(2)).toString();
    }

    function readBiomarkerValue(entry: unknown, fieldNames: string | readonly string[]): number | null {
        if (!entry || typeof entry !== 'object' || Array.isArray(entry)) return null;

        const fields = Array.isArray(fieldNames) ? fieldNames : [fieldNames];
        for (const field of fields) {
            const value = toFiniteBiomarkerNumber(Reflect.get(entry, field));
            if (value !== null) return value;
        }

        return null;
    }

    function getLatestBiomarkerEntry(athlete: unknown, fieldNames?: string | readonly string[]): object | null {
        if (!isObject(athlete)) return null;
        const biomarkers = Reflect.get(athlete, 'Biomarkers');
        if (!Array.isArray(biomarkers)) return null;

        let latestEntry: object | null = null;
        let latestTime = Number.NEGATIVE_INFINITY;
        let latestIndex = -1;

        biomarkers.forEach((entry: unknown, index: number) => {
            if (!entry || typeof entry !== 'object' || Array.isArray(entry)) return;
            if (fieldNames !== undefined && readBiomarkerValue(entry, fieldNames) === null) return;

            const parsedTime = Date.parse(String(Reflect.get(entry, 'Date')));
            const entryTime = Number.isFinite(parsedTime) ? parsedTime : Number.NEGATIVE_INFINITY;
            if (!latestEntry || entryTime > latestTime || (entryTime === latestTime && index > latestIndex)) {
                latestEntry = entry;
                latestTime = entryTime;
                latestIndex = index;
            }
        });

        return latestEntry;
    }

    function getLatestBiomarkerValue(
        athlete: unknown,
        fieldNames: string | readonly string[],
        preferDraw?: BioageClock
    ): BioageLatestBiomarkerValue | null {
        // Placeholders show what's used for scoring. Comparison chips still
        // compare to the last available measurement, regardless of draw date.
        const saved = preferDraw && approvedDraw(preferDraw);
        if (saved) {
            const value = readBiomarkerValue(saved, fieldNames);
            if (value !== null) return { entry: saved, value };
        }
        const entry = getLatestBiomarkerEntry(athlete, fieldNames);
        if (!entry) return null;
        const value = readBiomarkerValue(entry, fieldNames);
        return value === null ? null : { entry, value };
    }

    function buildUnitSpecificBiomarkerPlaceholders(
        inputId: string,
        canonicalValue: unknown,
        displayValueForUnit?: BioageUnitDisplayValue
    ): object | null {
        const canonicalNumber = toFiniteBiomarkerNumber(canonicalValue);
        const select = document.getElementById(`${inputId}Unit`);
        if (canonicalNumber === null || !(select instanceof HTMLSelectElement)) return null;

        const placeholderEntries: Array<[string, string]> = [];
        Array.from(select.options).forEach((option: HTMLOptionElement) => {
            const unitText = normalizeUnitText(option.textContent);
            if (!unitText) return;

            const optionValue = toFiniteBiomarkerNumber(option.value);
            const displayValue = typeof displayValueForUnit === 'function'
                ? displayValueForUnit(canonicalNumber, option, unitText)
                : optionValue === null
                    ? null
                    : canonicalNumber * optionValue;
            const formatted = formatBiomarkerPlaceholderValue(displayValue);
            if (formatted !== null) {
                placeholderEntries.push([unitText, formatted]);
            }
        });

        return placeholderEntries.length ? Object.fromEntries(placeholderEntries) : null;
    }

    function readSubmittedPlaceholder(input: HTMLInputElement, unitText: string): string | null {
        if (!input?.dataset?.bioageSubmittedPlaceholders) return null;

        try {
            const placeholders: unknown = JSON.parse(input.dataset.bioageSubmittedPlaceholders);
            const value = isObject(placeholders) ? Reflect.get(placeholders, unitText) : undefined;
            return typeof value === 'string' && value !== '' ? value : null;
        } catch (_) {
            delete input.dataset.bioageSubmittedPlaceholders;
            return null;
        }
    }

    function cleanSubmittedPlaceholderMap(placeholdersByUnit: unknown): object | null {
        if (!isObject(placeholdersByUnit)) return null;

        const cleanedEntries: Array<[string, string]> = [];
        Object.entries(placeholdersByUnit).forEach(([unitText, value]) => {
            const normalizedUnitText = normalizeUnitText(unitText);
            const formatted = typeof value === 'string' && value.trim()
                ? value.trim()
                : formatBiomarkerPlaceholderValue(value);

            if (normalizedUnitText && formatted !== null) {
                cleanedEntries.push([normalizedUnitText, formatted]);
            }
        });

        return cleanedEntries.length ? Object.fromEntries(cleanedEntries) : null;
    }

    function setSubmittedBiomarkerPlaceholders(placeholdersByInputId: unknown): void {
        const assignedIds = new Set<string>();
        const placeholderEntries = isObject(placeholdersByInputId) ? Object.entries(placeholdersByInputId) : [];
        placeholderEntries.forEach(([inputId, placeholdersByUnit]) => {
            const input = document.getElementById(inputId);
            if (!(input instanceof HTMLInputElement)) return;

            const cleaned = cleanSubmittedPlaceholderMap(placeholdersByUnit);
            if (cleaned) {
                input.dataset.bioageSubmittedPlaceholders = JSON.stringify(cleaned);
                assignedIds.add(inputId);
            } else {
                delete input.dataset.bioageSubmittedPlaceholders;
            }

            updateBiomarkerExamplePlaceholder(input);
        });

        document.querySelectorAll<HTMLInputElement>('input[data-bioage-submitted-placeholders]').forEach(input => {
            if (assignedIds.has(input.id)) return;

            delete input.dataset.bioageSubmittedPlaceholders;
            updateBiomarkerExamplePlaceholder(input);
        });
    }

    const biomarkerComparisonBindings = new Map<string, { getState: BioageBiomarkerComparisonGetter }>();

    function formatBiomarkerComparisonDelta(value: unknown): string | null {
        const number = toFiniteBiomarkerNumber(value);
        if (number === null) return null;

        const abs = Math.abs(number);
        if (abs < 0.005) return '0';
        return abs < 10
            ? Number(abs.toFixed(2)).toString()
            : Number(abs.toFixed(1)).toString();
    }

    function ensureBiomarkerComparisonChip(input: HTMLInputElement): HTMLSpanElement {
        let chip = input.closest('.biomarker-card-content')?.querySelector<HTMLSpanElement>(`.bioage-input-comparison-chip[data-bioage-comparison-for="${input.id}"]`);
        if (chip) return chip;

        chip = document.createElement('span');
        chip.className = 'bioage-input-comparison-chip';
        chip.dataset.bioageComparisonFor = input.id;
        chip.setAttribute('role', 'note');
        chip.hidden = true;

        const previous = document.createElement('span');
        previous.className = 'bioage-input-comparison-chip__previous';
        previous.setAttribute('aria-hidden', 'true');
        const icon = document.createElement('i');
        icon.setAttribute('aria-hidden', 'true');
        const label = document.createElement('span');
        label.className = 'bioage-input-comparison-chip__text';
        chip.append(previous, icon, label);
        // Keep the measurement's border/clipping intact and let comparisons
        // take their natural height, including with enlarged or wrapped text.
        input.parentElement?.insertAdjacentElement('afterend', chip);
        return chip;
    }

    function hideBiomarkerComparison(input: HTMLInputElement): void {
        input.classList.remove('bioage-input-has-comparison');
        const chip = input.closest('.biomarker-card-content')?.querySelector<HTMLSpanElement>(`.bioage-input-comparison-chip[data-bioage-comparison-for="${input.id}"]`);
        if (chip) {
            if (!chip.hidden) chip.hidden = true;
        }
    }

    function setBiomarkerComparisonChipContent(
        chip: HTMLSpanElement,
        text: string,
        direction: 'down' | 'up' | null,
        previous: string
    ): void {
        const previousValue = chip.querySelector<HTMLElement>('.bioage-input-comparison-chip__previous');
        const icon = chip.querySelector<HTMLElement>('i');
        const label = chip.querySelector<HTMLElement>('.bioage-input-comparison-chip__text');
        if (previousValue) setTextIfChanged(previousValue, previous);
        if (label) setTextIfChanged(label, text);
        if (icon) {
            setAttributeIfChanged(icon, 'class', direction ? `fas fa-arrow-${direction}` : '');
            if (icon.hidden !== !direction) icon.hidden = !direction;
        }
    }

    function updateBiomarkerComparison(inputId: string): void {
        const input = document.getElementById(inputId);
        const binding = biomarkerComparisonBindings.get(inputId);
        if (!(input instanceof HTMLInputElement) || !binding) return;

        let state: BioageBiomarkerComparisonState | null | undefined = null;
        try {
            state = binding.getState(input);
        } catch (_) {
            state = null;
        }

        const currentDisplay = toFiniteBiomarkerNumber(state?.currentDisplayValue);
        const previousDisplay = toFiniteBiomarkerNumber(state?.previousDisplayValue);
        if (currentDisplay === null || previousDisplay === null) {
            hideBiomarkerComparison(input);
            return;
        }

        const displayDelta = currentDisplay - previousDisplay;
        const deltaMagnitude = formatBiomarkerComparisonDelta(displayDelta);
        if (deltaMagnitude === null) {
            hideBiomarkerComparison(input);
            return;
        }

        const isSameDisplay = Math.abs(displayDelta) < 0.005;
        let stateClass = 'is-neutral';
        if (!state?.neutral) {
            const currentScore = toFiniteBiomarkerNumber(state?.currentScore);
            const previousScore = toFiniteBiomarkerNumber(state?.previousScore);
            if (currentScore === null || previousScore === null) {
                hideBiomarkerComparison(input);
                return;
            }

            const scoreDelta = currentScore - previousScore;
            if (Math.abs(scoreDelta) >= 0.000001) {
                stateClass = scoreDelta < 0 ? 'is-improved' : 'is-regressed';
            }
        }

        const text = isSameDisplay
            ? 'same as last'
            : `${deltaMagnitude} ${displayDelta < 0 ? 'lower' : 'higher'}`;
        const direction = isSameDisplay ? null : (displayDelta < 0 ? 'down' : 'up');
        const chip = ensureBiomarkerComparisonChip(input);
        const previous = formatBiomarkerPlaceholderValue(previousDisplay)!;
        setAttributeIfChanged(chip, 'class', `bioage-input-comparison-chip ${stateClass}`);
        setBiomarkerComparisonChipContent(chip, text, direction, previous);
        if (chip.hidden) chip.hidden = false;
        setAttributeIfChanged(chip, 'title', `Last ${previous}`);
        setAttributeIfChanged(chip, 'aria-label', `${text}; last ${previous}`);
        input.classList.add('bioage-input-has-comparison');
    }

    function bindBiomarkerComparison(inputId: string, getState: BioageBiomarkerComparisonGetter): void {
        const input = document.getElementById(inputId);
        if (!(input instanceof HTMLInputElement)) return;

        biomarkerComparisonBindings.set(inputId, { getState });
        ensureBiomarkerComparisonChip(input);

        if (input.dataset.bioageComparisonBound !== 'true') {
            input.dataset.bioageComparisonBound = 'true';
            input.addEventListener('input', () => updateBiomarkerComparison(inputId));

            const unitSelect = document.getElementById(`${inputId}Unit`);
            if (unitSelect instanceof HTMLSelectElement) {
                unitSelect.addEventListener('change', () => updateBiomarkerComparison(inputId));
            }
        }

        updateBiomarkerComparison(inputId);
    }

    function getBiomarkerInputForUnitSelect(select: Element | null | undefined): HTMLInputElement | null {
        if (!select || !select.id || !select.id.endsWith('Unit')) return null;

        const input = document.getElementById(select.id.slice(0, -4));
        return input instanceof HTMLInputElement && input.matches('input[type="text"]') ? input : null;
    }

    function updateBiomarkerExamplePlaceholder(selectOrInput: Element | null | undefined): void {
        const selectCandidate = selectOrInput?.matches('select')
            ? selectOrInput
            : document.getElementById(`${selectOrInput?.id || ''}Unit`);
        const select = selectCandidate instanceof HTMLSelectElement ? selectCandidate : null;
        const inputCandidate = selectOrInput?.matches('input[type="text"]')
            ? selectOrInput
            : getBiomarkerInputForUnitSelect(select);
        const input = inputCandidate instanceof HTMLInputElement ? inputCandidate : null;

        if (!select || !input) return;

        const examplesByUnit = Object.hasOwn(biomarkerExamplePlaceholders, input.id)
            ? biomarkerExamplePlaceholders[input.id as keyof typeof biomarkerExamplePlaceholders]
            : undefined;
        const selectedOption = select.options[select.selectedIndex];
        const unitText = normalizeUnitText(selectedOption?.textContent);
        const submittedExample = readSubmittedPlaceholder(input, unitText);
        const candidateExample = submittedExample ?? (examplesByUnit && Object.hasOwn(examplesByUnit, unitText)
            ? Reflect.get(examplesByUnit, unitText)
            : undefined);
        const example = typeof candidateExample === 'string' ? candidateExample : null;

        if (example) {
            const saved = drawForInput(input)?.[keyByInput.get(input.id)!] !== undefined;
            const prefix = submittedExample ? (saved ? 'Saved' : 'Last') : 'e.g.';
            input.placeholder = `${prefix} ${example}`;
        } else {
            input.removeAttribute('placeholder');
        }
    }

    function syncBiomarkerExamplePlaceholders(root?: ParentNode | null): void {
        const scope = root || document;
        scope.querySelectorAll<HTMLSelectElement>('.biomarker-card-content .input-group select[id$="Unit"]').forEach(select => {
            updateBiomarkerExamplePlaceholder(select);

            if (select.dataset.bioageExamplePlaceholderBound === 'true') return;

            select.dataset.bioageExamplePlaceholderBound = 'true';
            select.addEventListener('change', () => updateBiomarkerExamplePlaceholder(select));
        });
    }

    const BIOAGE_DRAFT_VERSION = 1;
    const bioageMobileMedia = window.matchMedia(
        '(max-width: 600px), (max-width: 1024px) and (max-height: 600px) and (orientation: landscape)'
    );
    const biomarkerEntryControllers = new Map<BioageClock, BioageBiomarkerEntryController>();

    function getBioageDraftKey(clock: BioageClock, athleteName?: string | null): string {
        const owner = athleteName ? `update:${encodeURIComponent(athleteName)}:` : '';
        return `bioageDraft:${clock}:${owner}v${BIOAGE_DRAFT_VERSION}`;
    }

    function getActiveBioageDraftKey(clock: BioageClock): string | null {
        return biomarkerEntryControllers.get(clock)?.draftKey || null;
    }

    // Use the same field map as readMeasuredPanel, with the selected unit.
    // Keep the spelling on the report (including CRP bounds and decimal commas).
    function readBiomarkerSheet(clock: BioageClock): string {
        const fields: Record<string, string> = {};
        for (const [key, id] of Object.entries(panelFields(clock))) {
            const input = document.getElementById(id);
            const unit = document.getElementById(id + 'Unit');
            if (!(input instanceof HTMLInputElement) || !input.value.trim() || !(unit instanceof HTMLSelectElement)) continue;
            const label = unit.selectedOptions[0]?.textContent?.trim();
            const report = id === 'crp' ? readCrpEntry().report : undefined;
            fields[key] = report || [input.value.trim(), label].filter(Boolean).join(' ');
        }
        return JSON.stringify({ date: document.querySelector<HTMLInputElement>('#blood-draw-date')?.value, fields });
    }

    // An opener or a duplicated tab may inherit session storage. Hold the
    // one-use proof return in this document until its own Next is pressed.
    let returningPages: string | null = null;

    function hasStoredBioageResult(clock: BioageClock): boolean {
        return getSessionItem('bioageResultPath') === location.pathname + location.search
            && getSessionItem('bioageClock') === clock
            && getSessionItem('biomarkerDraftKey') === getActiveBioageDraftKey(clock)
            && !!getSessionItem('biomarkerData');
    }

    function resumeBioageResult(clock: BioageClock, calculate: () => void): boolean {
        const historyReturn = performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming | undefined;
        const recovered = window.proofRecovery?.read();
        const pages = recovered || getSessionItem('proofReturn');
        const resume = hasStoredBioageResult(clock)
            && (getSessionItem('bioageResumeResult') === '1' || historyReturn?.type === 'back_forward' || !!recovered);
        removeSessionItem('proofReturn');
        removeSessionItem('bioageResumeResult');
        // Editing a number invalidates the result, but the pages still belong to
        // this draft. Keep them through a refresh while the athlete is checking it.
        if (pages && (resume || recovered)) {
            returningPages = pages;
            preserveReturningProofs(pages);
        }
        if (!resume) return false;
        calculate();
        completeInitialView();
        const result = document.getElementById(clock + 'AgeResult');
        if (result?.classList.contains('show')) {
            revealBioageResult(result, { instant: true, userInitiated: true });
        }
        return true;
    }

    // Publish the key only as this document leaves. Next has its own handoff.
    function preserveReturningProofs(pages: string): void {
        window.proofRecovery.track(() => returningPages);
        window.addEventListener('beforeunload', event => {
            if (!returningPages || getSessionItem('proofPagesReturn') === pages || window.proofRecovery.save(pages, true)) return;
            event.preventDefault();
            event.returnValue = '';
        });
        window.addEventListener('pagehide', () => {
            returningPages = null;
            if (getSessionItem('proofPagesReturn') === pages) return;
            if (!window.proofRecovery.save(pages)) {
                removeSessionItem('proofTrackerTicks');
                try {
                    const id: unknown = JSON.parse(pages)?.id;
                    if (typeof id === 'string') setSessionItem('abandonedProofId', id);
                } catch { /* Invalid handoffs cannot be restored. */ }
            }
        }, { once: true });
    }

    function prepareProofReturn(): boolean {
        if (!returningPages) window.proofRecovery?.discard();
        return setSessionItem('bioageResultPath', location.pathname + location.search)
            && (!returningPages || setSessionItem('proofPagesReturn', returningPages));
    }

    function shouldReloadBioageUpdate(clock: BioageClock): boolean {
        // Restore a cached update from the raw draft, including the original units.
        return biomarkerEntryControllers.get(clock)?.isUpdate === true;
    }

    function localDate(date: Date): string {
        return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
    }

    // Older drafts saved the entire form, including December 31 and today's
    // draw on an untouched visit. Preserve any evidence of a deliberate edit.
    function inferDraftSource(fields: Record<string, BioageDraftField>, clock: BioageClock): BioageDraftSource {
        const draw = fields['blood-draw-date'];
        if (fields['dob-year']?.value || (fields['dob-month']?.value || '12') !== '12'
            || (fields['dob-day']?.value || '31') !== '31' || draw?.customDate
            || (draw?.value && draw.value !== localDate(new Date()))) return 'input';
        for (const id of Object.values(panelFields(clock))) {
            const value = fields[id]?.value;
            if ((typeof value === 'string' && value.trim()) || fields[id + 'Unit']?.manualUnit) return 'input';
        }
        return 'preview';
    }

    function readBioageDraft(clock: BioageClock, athleteName?: string | null, preserveInvalid = false): BioageDraft | null {
        const key = getBioageDraftKey(clock, athleteName);
        const raw = getSessionItem(key);
        if (!raw) return null;

        try {
            const draft: unknown = JSON.parse(raw);
            if (!isObject(draft)
                || Reflect.get(draft, 'version') !== BIOAGE_DRAFT_VERSION
                || Reflect.get(draft, 'clock') !== clock
                || (Reflect.get(draft, 'athleteName') || null) !== (athleteName || null)
                || !isObject(Reflect.get(draft, 'fields'))) {
                throw new Error('Invalid biological age draft');
            }

            const stepValue = Reflect.get(draft, 'step');
            const fields = Reflect.get(draft, 'fields') as Record<string, BioageDraftField>;
            const source = Reflect.get(draft, 'source');
            return {
                version: BIOAGE_DRAFT_VERSION,
                clock,
                step: stepValue === 2 ? 2 : 1,
                fields,
                source: source === 'preview' || source === 'prefill' || source === 'input'
                    ? source : inferDraftSource(fields, clock)
            };
        } catch (_) {
            if (!preserveInvalid) removeSessionItem(key);
            return null;
        }
    }

    function clearBioageDraft(clock?: BioageClock): void {
        const clocks: BioageClock[] = clock ? [clock] : ['pheno', 'bortz'];
        clocks.forEach(draftClock => {
            const controller = biomarkerEntryControllers.get(draftClock);
            if (controller) {
                controller.draftPersistenceSuppressed = true;
                if (controller.saveTimer) window.clearTimeout(controller.saveTimer);
            }
            biomarkerEntryControllers.delete(draftClock);
            removeSessionItem(controller?.draftKey || getBioageDraftKey(draftClock));
        });
    }

    function getDraftControls(form: HTMLFormElement): Array<HTMLInputElement | HTMLSelectElement> {
        return Array.from(form.querySelectorAll<HTMLInputElement | HTMLSelectElement>(
            '#dob-year, #dob-month, #dob-day, #blood-draw-date, .biomarker-card input[id], .biomarker-card select[id]'
        ));
    }

    function serializeDraftFields(form: HTMLFormElement, isUpdate: boolean): Record<string, BioageDraftField> {
        const fields: Record<string, BioageDraftField> = {};
        getDraftControls(form).forEach(control => {
            if (!control.id || (isUpdate && control.id.startsWith('dob-'))) return;

            const field: BioageDraftField = { value: control.value };
            if (control.id === 'blood-draw-date') {
                field.customDate = control.value === '';
            }
            if (control instanceof HTMLInputElement && control.type === 'checkbox') {
                field.checked = control.checked;
            }
            if (control instanceof HTMLSelectElement) {
                field.selectedIndex = control.selectedIndex;
                if (explicitUnits.has(control)) field.manualUnit = true;
            }
            fields[control.id] = field;
        });
        return fields;
    }

    function canPersistBioageDraft(controller: BioageBiomarkerEntryController): boolean {
        if (!controller.draftKey || controller.restoring || controller.draftPersistenceSuppressed) return false;

        // A preview belongs to the other draft. Don't leave a copy behind
        // when that draft is cleared. Join claims the displayed panel too.
        if (!controller.isUpdate && controller.draftSource === 'preview') {
            if (getSessionItem('biomarkerDraftKey') !== controller.draftKey) return false;
            controller.draftSource = 'input';
        }

        if (controller.hasPersistedDraft && getSessionItem(controller.draftKey) === null) {
            controller.draftPersistenceSuppressed = true;
            if (controller.saveTimer) window.clearTimeout(controller.saveTimer);
            controller.saveTimer = 0;
            return false;
        }

        return true;
    }

    function captureBioageDraftEdit(controller: BioageBiomarkerEntryController, target: EventTarget | null): void {
        if (!controller.isUpdate || controller.restoring
            || !(target instanceof HTMLInputElement || target instanceof HTMLSelectElement)) return;

        const fields = serializeDraftFields(controller.form, true);
        // Keep entered values and their units together. A unit-only edit owns just that control.
        const card = target instanceof HTMLInputElement ? target.closest('.biomarker-card') : null;
        const controls = card ? card.querySelectorAll<HTMLInputElement | HTMLSelectElement>('input[id], select[id]') : [target];
        controls.forEach(control => {
            const field = fields[control.id];
            if (field) controller.draftFields[control.id] = field;
        });
    }

    function saveBioageDraft(controller: BioageBiomarkerEntryController): boolean {
        if (controller.saveTimer) window.clearTimeout(controller.saveTimer);
        controller.saveTimer = 0;
        if (!canPersistBioageDraft(controller) || !controller.draftKey) return false;
        const draft: BioageDraft = {
            version: BIOAGE_DRAFT_VERSION,
            clock: controller.clock,
            step: controller.step,
            source: controller.draftSource,
            // Calculations fill blank DOM inputs from published results. Only
            // explicit edits belong in an update draft, including on pagehide.
            fields: controller.isUpdate ? controller.draftFields : serializeDraftFields(controller.form, false),
            ...(controller.athleteName ? { athleteName: controller.athleteName } : {})
        };

        if (!setSessionItem(controller.draftKey, JSON.stringify(draft))) return false;
        controller.hasPersistedDraft = true;
        return true;
    }

    function scheduleBioageDraftSave(controller: BioageBiomarkerEntryController): void {
        if (!canPersistBioageDraft(controller)) return;
        if (controller.saveTimer) window.clearTimeout(controller.saveTimer);
        controller.saveTimer = window.setTimeout(() => saveBioageDraft(controller), 100);
    }

    function applyDraftField(
        form: HTMLFormElement,
        fields: Record<string, BioageDraftField>,
        id: string
    ): void {
        const field = fields[id];
        const control = document.getElementById(id);
        if (!field || !control || !form.contains(control)) return;

        if (control instanceof HTMLSelectElement) {
            // The raw draft supersedes the canonical proof handoff, including
            // whether the athlete had actually chosen this unit.
            if (field.manualUnit === true) explicitUnits.add(control);
            else explicitUnits.delete(control);
            const selectedIndex = Number(field.selectedIndex);
            // Unit labels can share a value. Retain the exact option when it
            // still matches, and follow the saved value when options move.
            if (Number.isInteger(selectedIndex) && control.options[selectedIndex]?.value === field.value) {
                control.selectedIndex = selectedIndex;
            } else {
                control.value = typeof field.value === 'string' ? field.value : '';
            }
            return;
        }

        if (!(control instanceof HTMLInputElement)) return;
        if (control.type === 'checkbox') {
            control.checked = field.checked === true;
        } else {
            control.value = typeof field.value === 'string' ? field.value : '';
        }
    }

    function takePublicDraft(controller: BioageBiomarkerEntryController, restoreDraft: boolean): void {
        const { clock, athleteName, draftKey, inputs, form } = controller;
        const choice = getSessionItem('bioageForUpdate');
        removeSessionItem('bioageForUpdate');
        removeSessionItem('bioageForPlay');
        if (!restoreDraft || !choice || !athleteName || !draftKey || choice !== JSON.stringify([clock, athleteName])
            || getSessionItem(draftKey) !== null || getSessionItem('biomarkerData')) return;

        const draft = readBioageDraft(clock, null, true);
        if (!draft || draft.step !== 2) return;
        const fields: Record<string, BioageDraftField> = {};
        const controls = new Map(getDraftControls(form).map(control => [control.id, control]));
        for (const [id, field] of Object.entries(draft.fields)) {
            if (id.startsWith('dob-')) continue;
            const control = controls.get(id);
            if (!control || !field || typeof field.value !== 'string') return;
            if (control instanceof HTMLSelectElement) {
                // Several options share a conversion factor but mean different things.
                const matches = Array.from(control.options).filter(option => option.value === field.value);
                if (matches.length !== 1 && !matches.some(option => option.index === field.selectedIndex)) return;
            }
            fields[id] = field;
        }
        if (!inputs.some(input => fields[input.id]?.value.trim())) return;
        // A missing date in an older partial draft must never turn into today's draw.
        if (!fields['blood-draw-date']?.value) fields['blood-draw-date'] = { value: '', customDate: true };
        else {
            const date = document.createElement('input');
            date.type = 'date';
            date.value = fields['blood-draw-date'].value;
            if (!date.value) return;
        }

        if (setSessionItem(draftKey, JSON.stringify({ ...draft, fields, athleteName }))) {
            removeSessionItem(getBioageDraftKey(clock));
        }
    }

    function otherClock(clock: BioageClock): BioageClock {
        return clock === 'pheno' ? 'bortz' : 'pheno';
    }

    function otherEntry(clock: BioageClock): BioageDraft | null {
        const draft = readBioageDraft(otherClock(clock), null, true);
        return draft?.source === 'input' ? draft : null;
    }

    // Map only shared measurements. Keep a preview replaceable on a second
    // switch until the visitor makes an edit in this calculator.
    function carryBioageDraft({ clock, form }: BioageBiomarkerEntryController, draft: BioageDraft): BioageDraft {
        const fields: Record<string, BioageDraftField> = {};
        for (const id of ['dob-year', 'dob-month', 'dob-day', 'blood-draw-date']) {
            const field = draft.fields[id];
            if (typeof field?.value === 'string') fields[id] = field;
        }
        if (!fields['blood-draw-date']?.value) fields['blood-draw-date'] = { value: '', customDate: true };
        const target = panelFields(clock);
        let carriedMarker = false;
        for (const [key, fromId] of Object.entries(panelFields(draft.clock))) {
            const id = target[key];
            const value = draft.fields[fromId]?.value;
            if (!id || typeof value !== 'string' || !value.trim()) continue;
            // Shared units have the same order. CRP conversion factors differ
            // between clocks, while lymphocyte counts and percentages share one.
            const unit = draft.fields[fromId + 'Unit'];
            if (typeof unit?.selectedIndex !== 'number') continue;
            const option = form.querySelector<HTMLSelectElement>('#' + id + 'Unit')?.options[unit.selectedIndex];
            if (!option || (id !== 'crp' && unit.value !== option.value)) continue;
            fields[id] = { value };
            fields[id + 'Unit'] = { ...unit, value: option.value, selectedIndex: option.index };
            carriedMarker = true;
        }
        // Open on the markers that came along, once the dates allow it.
        const step = carriedMarker && fields['dob-year']?.value && fields['blood-draw-date']?.value ? 2 : 1;
        return { version: BIOAGE_DRAFT_VERSION, clock, step, fields, source: 'preview' };
    }

    function restoreBioageDraft(controller: BioageBiomarkerEntryController): boolean {
        if (!controller.draftKey) return false;
        const saved = readBioageDraft(controller.clock, controller.athleteName);
        const other = !controller.isUpdate && (!saved || saved.source === 'preview') && !getSessionItem('biomarkerData')
            ? otherEntry(controller.clock) : null;
        const draft = other ? carryBioageDraft(controller, other) : saved;
        if (!draft) return false;

        controller.draftFields = draft.fields;
        controller.draftSource = draft.source;
        controller.hasPersistedDraft = !!saved;
        controller.restoring = true;
        try {
            if (!controller.isUpdate) {
                applyDraftField(controller.form, draft.fields, 'dob-year');
                applyDraftField(controller.form, draft.fields, 'dob-month');
                controller.form.querySelector<HTMLSelectElement>('#dob-month')
                    ?.dispatchEvent(new Event('change', { bubbles: true }));
                applyDraftField(controller.form, draft.fields, 'dob-day');
            }

            Object.keys(draft.fields)
                .filter(id => !['dob-year', 'dob-month', 'dob-day'].includes(id))
                .forEach(id => applyDraftField(controller.form, draft.fields, id));

            // Refresh comparisons and completion for the restored draw.
            if (controller.isUpdate) {
                controller.inputs.forEach(input => {
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                    if (input.value.trim()) expandBiomarkerCard(input);
                });
            }

            controller.step = draft.step;
            return true;
        } finally {
            controller.restoring = false;
        }
    }

    function getBiomarkerInput(field: string | Element | null | undefined): HTMLInputElement | null {
        const candidate = typeof field === 'string' ? document.getElementById(field) : field;
        if (candidate instanceof HTMLInputElement) return candidate;
        return candidate?.closest<HTMLElement>('.biomarker-card')
            ?.querySelector<HTMLInputElement>('input[type="text"]') || null;
    }

    function expandBiomarkerCard(field: string | Element | null | undefined): void {
        const input = getBiomarkerInput(field);
        // Keep the existing restoration API, but the sheet's size and visibility
        // belong to CSS. Focus and errors must never revive accordion controls.
        input?.closest<HTMLElement>('.biomarker-card')?.classList.add('active');
    }

    function getBiomarkerLabel(input: HTMLInputElement): string {
        return input.getAttribute('aria-label')
            || input.closest('.biomarker-card')
            ?.querySelector<HTMLElement>('.biomarker-card-header')
            ?.childNodes[0]
            ?.textContent
            ?.trim()
            || 'this biomarker';
    }

    function isCompleteBiomarkerInput(input: HTMLInputElement): boolean {
        const value = input.value.trim();
        return value !== ''
            && hasValidEntry(input)
            && input.validity.valid;
    }

    function getOrCreateBiomarkerError(input: HTMLInputElement): HTMLParagraphElement {
        const cardContent = input.closest<HTMLElement>('.biomarker-card-content');
        const errorId = `${input.id}-entry-error`;
        let error = cardContent?.querySelector<HTMLParagraphElement>(`#${errorId}`) || null;
        if (!error) {
            error = document.createElement('p');
            error.id = errorId;
            error.className = 'bioage-biomarker-error';
            error.hidden = true;
            error.setAttribute('role', 'alert');
            error.textContent = `Enter ${getBiomarkerLabel(input)}.`;
            cardContent?.appendChild(error);
        }

        const describedBy = new Set((input.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean));
        describedBy.add(errorId);
        setAttributeIfChanged(input, 'aria-describedby', Array.from(describedBy).join(' '));
        return error;
    }

    function biomarkerInputMessage(input: HTMLInputElement): string {
        const text = input.value.trim();
        if (!text) return `Enter ${getBiomarkerLabel(input)}.`;
        const conflict = differentialError(input);
        if (conflict) return conflict;
        if (/^[+-]?[1-9]\d{0,2},\d{3}$/.test(text)) {
            return `Use ${text.replace(',', '.')} for a decimal, or ${text.replace(',', '')} for a whole number.`;
        }
        if (input.id === 'crp') return 'Enter a number, a limit such as <1, or “negative”.';
        return 'Enter one number, using a dot or comma for decimals.';
    }

    function syncBiomarkerValidity(input: HTMLInputElement, combined = false): string {
        if (input.id === 'crp') {
            const entry = readCrpEntry();
            input.toggleAttribute('data-crp-default', !!entry.report && !entry.valueWithLimit);
            const note = document.getElementById('crp-score-note');
            if (note) {
                const message = entry.valueWithLimit ? `Scored using the lab limit of ${entry.mgL} mg/L.`
                    : entry.report ? 'Scored using the LWC default of 1 mg/L.' : '';
                setTextIfChanged(note, message);
            }
        }
        const conflict = combined ? DIFFERENTIAL_TOTAL_ERROR : differentialError(input);
        input.setCustomValidity(input.value.trim() && !hasValidEntry(input)
            ? biomarkerInputMessage(input) : conflict);
        return conflict;
    }

    // Link the conflicting fields to one explanation below the last contributor.
    function syncDifferentialTotalError(excess: string[] | null): void {
        let error = document.getElementById(DIFFERENTIAL_TOTAL_ERROR_ID);
        if (!excess) {
            if (error && !error.hidden) error.hidden = true;
            return;
        }
        const content = document.getElementById(excess.at(-1)!)?.closest('.biomarker-card-content');
        if (!content) return;
        if (!error) {
            error = document.createElement('p');
            error.id = DIFFERENTIAL_TOTAL_ERROR_ID;
            error.className = 'bioage-biomarker-error';
            error.setAttribute('role', 'alert');
            error.textContent = DIFFERENTIAL_TOTAL_ERROR;
        }
        if (error.parentElement !== content) content.append(error);
        if (error.hidden) error.hidden = false;
    }

    function setBiomarkerError(input: HTMLInputElement, visible: boolean): void {
        const error = getOrCreateBiomarkerError(input);
        const showMessage = visible && input.getAttribute('aria-errormessage') !== DIFFERENTIAL_TOTAL_ERROR_ID;
        if (showMessage) setTextIfChanged(error, biomarkerInputMessage(input));
        if (error.hidden !== !showMessage) {
            error.hidden = !showMessage;
            // Feedback may appear after a tap has focused the adjacent unit.
            // Keep its explanation above the fixed action bar without moving focus.
            const focused = document.activeElement;
            if (showMessage && (focused instanceof HTMLInputElement || focused instanceof HTMLSelectElement)
                && input.closest('.biomarker-card')?.contains(focused)) {
                ensureBioageControlVisible(focused);
            }
        }
        setAttributeIfChanged(input, 'aria-invalid', visible ? 'true' : 'false');
        document.querySelector<HTMLElement>(`[data-bioage-pip="${input.id}"]`)
            ?.classList.toggle('bioage-domain-pip--invalid', visible);
    }

    // Each domain title carries one pip per biomarker, so a long panel shows
    // where the gaps are without reading the rows.
    function getOrCreateDomainPip(input: HTMLInputElement): HTMLElement | null {
        const existing = document.querySelector<HTMLElement>(`[data-bioage-pip="${input.id}"]`);
        if (existing) return existing;
        const legend = input.closest<HTMLFieldSetElement>('fieldset')?.querySelector<HTMLLegendElement>(':scope > legend');
        if (!legend) return null;
        let tally = legend.querySelector<HTMLElement>('.bioage-domain-tally');
        if (!tally) {
            tally = document.createElement('span');
            tally.className = 'bioage-domain-tally';
            tally.setAttribute('aria-hidden', 'true');
            legend.appendChild(tally);
        }
        const pip = document.createElement('span');
        pip.className = 'bioage-domain-pip';
        pip.dataset.bioagePip = input.id;
        tally.appendChild(pip);
        return pip;
    }

    const primedBiomarkerControllers = new WeakSet<BioageBiomarkerEntryController>();
    function syncDomainTallies(controller: BioageBiomarkerEntryController): void {
        const domains = new Map<HTMLFieldSetElement, boolean>();
        controller.inputs.forEach(input => {
            const isComplete = input.dataset.bioageComplete === 'true';
            getOrCreateDomainPip(input)?.classList.toggle('bioage-domain-pip--complete', isComplete);
            const domain = input.closest<HTMLFieldSetElement>('fieldset');
            if (domain) domains.set(domain, (domains.get(domain) ?? true) && isComplete);
        });
        domains.forEach((complete, domain) => {
            const wasComplete = domain.classList.contains('bioage-domain--complete');
            domain.classList.toggle('bioage-domain--complete', complete);
            if (complete && !wasComplete && !controller.isUpdate && !controller.restoring && primedBiomarkerControllers.has(controller)) pulseClass(domain, 'bioage-domain--sealed', 720);
        });
        syncDomainWake(controller, domains);
    }

    // Domains wake one at a time: the panel being filled and the next one are
    // fully lit, later ones wait slightly dimmed (still usable) until reached.
    function syncDomainWake(
        controller: BioageBiomarkerEntryController,
        domains: Map<HTMLFieldSetElement, boolean>
    ): void {
        const ordered = Array.from(domains.keys());
        if (controller.isUpdate || ordered.length < 3) {
            ordered.forEach(domain => delete domain.dataset.bioageWake);
            return;
        }

        const firstIncomplete = ordered.findIndex(domain => !domains.get(domain));
        const frontier = firstIncomplete < 0 ? ordered.length : firstIncomplete;
        ordered.forEach((domain, index) => {
            const hasValue = Array.from(domain.querySelectorAll<HTMLInputElement>('input[type="text"]'))
                .some(input => input.value.trim() !== '');
            const awake = index <= frontier + 1 || domains.get(domain) || hasValue;
            const next = awake ? 'awake' : 'dormant';
            if (domain.dataset.bioageWake === 'dormant' && next === 'awake') {
                domain.classList.add('bioage-domain--waking');
                window.setTimeout(() => domain.classList.remove('bioage-domain--waking'), 520);
            }
            setAttributeIfChanged(domain, 'data-bioage-wake', next);
        });
    }

    function pulseClass(element: Element, className: string, durationMs: number): void {
        // One WBC edit can change several differential hints. Let active
        // pulses finish instead of forcing a layout to restart each one.
        if (prefersReducedBioageResultMotion() || element.classList.contains(className)) return;
        element.classList.add(className);
        window.setTimeout(() => element.classList.remove(className), durationMs);
    }

    function syncBiomarkerFieldFeel(card: HTMLElement, input: HTMLInputElement, justCompleted: boolean, isUpdate: boolean): void {
        const select = document.getElementById(input.id + 'Unit');
        if (!(select instanceof HTMLSelectElement)) return;
        const hint = unitHint(input, select);
        syncUnitSuggestion(input, select, hint instanceof HTMLOptionElement ? hint : null);
        if (isUpdate) return;
        const far = hint === 'far';
        const wasFar = card.dataset.bioageRange === 'far';
        if (far) setAttributeIfChanged(card, 'data-bioage-range', 'far');
        else delete card.dataset.bioageRange;

        if (far && !wasFar) {
            pulseClass(card, 'bioage-card--nudge', 560);
        } else if (justCompleted && !far) {
            pulseClass(card, 'bioage-card--settled', 620);
            const pip = document.querySelector<HTMLElement>(`[data-bioage-pip="${input.id}"]`);
            if (pip) pulseClass(pip, 'bioage-domain-pip--pop', 420);
        }
    }

    // Section bands stick below whichever fixed site bars are showing.
    let sectionBandOffsetFrame = 0;
    function syncSectionBandOffset(): void {
        sectionBandOffsetFrame = 0;
        let top = 0;
        ['site-sticky-header', 'site-sticky-progress'].forEach(id => {
            const bar = document.getElementById(id);
            if (!bar) return;
            const style = getComputedStyle(bar);
            if (style.position !== 'fixed' || style.visibility === 'hidden') return;
            const rect = bar.getBoundingClientRect();
            // The progress row starts at the header's bottom, not at zero.
            if (rect.height > 0 && rect.bottom > 0 && rect.top < window.innerHeight) top = Math.max(top, rect.bottom);
        });
        // Use the same frame and visible bars for the result pointer. A scroll
        // can jump over the entire number without crossing an observer threshold.
        syncLiveResultPlace();
        const offset = `${Math.ceil(top)}px`;
        if (document.documentElement.style.getPropertyValue('--bioage-band-top') !== offset) {
            document.documentElement.style.setProperty('--bioage-band-top', offset);
        }
    }

    function watchSectionBandOffset(): void {
        if (document.documentElement.dataset.bioageBandOffset === 'true') return;
        document.documentElement.dataset.bioageBandOffset = 'true';
        let resized = false;
        const schedule = () => {
            if (sectionBandOffsetFrame) return;
            sectionBandOffsetFrame = window.requestAnimationFrame(() => {
                syncSectionBandOffset();
                // Refit a date after the dock settles, never while the reader scrolls.
                if (resized) {
                    resized = false;
                    const input = document.activeElement;
                    if (isDateControl(input)) ensureBioageControlVisible(input);
                }
            });
        };
        const resize = () => {
            resized = true;
            schedule();
        };
        const bars = ['site-sticky-header', 'site-sticky-progress']
            .map(id => document.getElementById(id))
            .filter((bar): bar is HTMLElement => bar !== null);
        // Font loading, the dock and a newly visible result can change these
        // bounds without a scroll. Neither indicator changes its box size.
        const sizeObserver = new ResizeObserver(schedule);
        const visibilityObserver = new MutationObserver(schedule);
        let watching = false;
        const start = () => {
            if (watching) return;
            watching = true;
            bars.forEach(bar => {
                sizeObserver.observe(bar);
                visibilityObserver.observe(bar, { attributes: true, attributeFilter: ['class', 'style', 'hidden', 'aria-hidden'] });
            });
            document.querySelectorAll('form.bioageform, #phenoAgeResult, #bortzAgeResult, #continueButton')
                .forEach(element => sizeObserver.observe(element));
            window.addEventListener('scroll', schedule, { passive: true });
            window.addEventListener('resize', resize, { passive: true });
            window.visualViewport?.addEventListener('resize', resize);
            schedule();
        };
        const stop = () => {
            watching = false;
            sizeObserver.disconnect();
            visibilityObserver.disconnect();
            window.removeEventListener('scroll', schedule);
            window.removeEventListener('resize', resize);
            window.visualViewport?.removeEventListener('resize', resize);
            window.cancelAnimationFrame(sectionBandOffsetFrame);
            sectionBandOffsetFrame = 0;
        };
        window.addEventListener('pagehide', stop);
        window.addEventListener('pageshow', start);
        start();
    }

    function ensureBioageControlVisible(input: HTMLInputElement | HTMLSelectElement | HTMLButtonElement, immediate = false): void {
        const reveal = () => {
            if (document.activeElement !== input || !input.isConnected) return;
            const dock = getFlowActionDock();
            dock?.refreshNow?.();
            // The instrument controller may still be queued when a date receives
            // focus. Read the fixed bars now, before relying on their observer.
            if (immediate) {
                window.cancelAnimationFrame(sectionBandOffsetFrame);
                syncSectionBandOffset();
            }
            const card = input.closest('.biomarker-card');
            const error = card?.querySelector<HTMLElement>('.bioage-biomarker-error:not([hidden])');
            dock?.ensureClear?.(error || input, { margin: 16, behavior: immediate ? 'instant' : 'auto' });

            const visualViewport = window.visualViewport;
            const top = visualViewport?.offsetTop || 0;
            const bottom = top + (visualViewport?.height || window.innerHeight);
            const band = input.closest('fieldset')?.querySelector<HTMLElement>(':scope > legend');
            const bandHeight = band && getComputedStyle(band).position === 'sticky'
                ? band.getBoundingClientRect().height : 0;
            const rootStyle = getComputedStyle(document.documentElement);
            const fixedBottom = parseFloat(rootStyle.getPropertyValue('--bioage-band-top')) || 0;
            const clearTop = Math.max(top, fixedBottom) + bandHeight + 16;
            const dockHeight = parseFloat(rootStyle.getPropertyValue('--flow-action-dock-height')) || 0;
            const clearBottom = bottom - dockHeight - 16;
            const rect = input.getBoundingClientRect();
            const label = card?.querySelector('.biomarker-card-header') ?? input.labels?.item(0);
            const labelRect = label?.getBoundingClientRect();
            let upperEdge = rect.top;
            if (labelRect && labelRect.bottom <= rect.top + 1) {
                // Show as much of a stacked caption as fits without hiding
                // the focused control or its feedback behind the action bar.
                const feedbackBottom = error?.getBoundingClientRect().bottom ?? rect.bottom;
                const availableHeight = clearBottom - clearTop;
                upperEdge = Math.min(rect.top, Math.max(labelRect.top, feedbackBottom - availableHeight));
            }
            if (upperEdge < clearTop - 1) {
                window.scrollBy({ top: Math.floor(upperEdge - clearTop), behavior: immediate ? 'instant' : 'auto' });
            } else if (rect.bottom > clearBottom + 1) {
                input.scrollIntoView({
                    block: 'center',
                    inline: 'nearest',
                    behavior: immediate ? 'instant'
                        : window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth'
                });
            }
        };

        if (immediate) reveal();
        const initialScroll = window.scrollY;
        window.requestAnimationFrame(() => window.requestAnimationFrame(() => {
            // A new focus or deliberate scroll supersedes a pending correction.
            if (!immediate || Math.abs(window.scrollY - initialScroll) <= 1) reveal();
        }));
    }

    function syncFixedUnitPresentation(input: HTMLInputElement): void {
        const group = input.closest<HTMLElement>('.input-group');
        const select = group?.querySelector<HTMLSelectElement>('select');
        if (!group || !select || select.options.length !== 1) return;

        select.classList.add('bioage-fixed-unit-select');
        let suffix = group.querySelector<HTMLElement>('.bioage-fixed-unit');
        if (!suffix) {
            suffix = document.createElement('span');
            suffix.className = 'bioage-fixed-unit';
            suffix.id = `${input.id}-fixed-unit`;
            group.appendChild(suffix);
        }
        suffix.textContent = select.options[0]?.textContent?.trim() || '';

        const describedBy = new Set((input.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean));
        describedBy.add(suffix.id);
        input.setAttribute('aria-describedby', Array.from(describedBy).join(' '));
    }

    // Every biomarker stays open, so headers are plain labels with a completion dot.
    function syncBiomarkerHeaderSemantics(controller: BioageBiomarkerEntryController): void {
        controller.form.querySelectorAll<HTMLElement>('.biomarker-card-header').forEach(header => {
            const icon = header.querySelector<HTMLElement>('.toggle-icon');
            header.style.pointerEvents = '';
            header.style.cursor = '';
            header.removeAttribute('aria-disabled');
            header.removeAttribute('role');
            header.removeAttribute('tabindex');
            header.removeAttribute('aria-expanded');
            icon?.setAttribute('aria-hidden', 'true');
            if (icon) icon.textContent = '';
        });
    }

    function syncBiomarkerCompletion(controller: BioageBiomarkerEntryController, edit?: EventTarget | null): void {
        const changed = edit instanceof HTMLSelectElement ? getBiomarkerInputForUnitSelect(edit) : edit;
        const wbcChanged = changed instanceof HTMLInputElement && (changed.id === 'wbc' || changed.id === 'blood-draw-date');
        const excess = excessiveDifferentials(controller.clock);
        syncDifferentialTotalError(excess);
        const saved = approvedDraw(controller.clock);
        if (controller.displayedDraw !== saved) {
            controller.displayedDraw = saved;
            controller.refreshPlaceholders?.();
        }
        let onFile = 0;
        let completed = 0;
        const incompleteInputs: HTMLInputElement[] = [];
        controller.inputs.forEach(input => {
            if (saved && !input.value.trim() && keyByInput.get(input.id)! in saved) onFile++;
            const combined = excess?.includes(input.id) ?? false;
            if (combined) setAttributeIfChanged(input, 'aria-errormessage', DIFFERENTIAL_TOTAL_ERROR_ID);
            else if (input.getAttribute('aria-errormessage') === DIFFERENTIAL_TOTAL_ERROR_ID) input.removeAttribute('aria-errormessage');
            const conflict = syncBiomarkerValidity(input, combined);
            const isComplete = isCompleteBiomarkerInput(input);
            const wasComplete = input.dataset.bioageComplete === 'true';
            setAttributeIfChanged(input, 'data-bioage-complete', String(isComplete));
            const card = input.closest<HTMLElement>('.biomarker-card');
            card?.classList.toggle('biomarker-card--complete', isComplete);
            const checkUnit = !edit || changed === input
                || ((wbcChanged || isComplete !== wasComplete) && BIOAGE_DIFFERENTIALS.has(input.id));
            if (card && !controller.restoring && checkUnit) {
                syncBiomarkerFieldFeel(card, input, primedBiomarkerControllers.has(controller) && isComplete && !wasComplete, controller.isUpdate);
            }
            if (isComplete) {
                completed += 1;
                setBiomarkerError(input, false);
            } else if (combined || (conflict && document.activeElement !== input)) {
                // Recheck confirmed and restored counts. While typing in the
                // count itself, keep the usual feedback on blur.
                setBiomarkerError(input, true);
            } else if (controller.isUpdate && input.value.trim() === '') {
                setBiomarkerError(input, false);
            }
            if (!isComplete) incompleteInputs.push(input);
        });
        const next = incompleteInputs.find(input => !input.disabled) ?? null;
        if (next !== controller.nextInput) {
            controller.nextInput?.closest('.biomarker-card')?.classList.remove('is-next');
            next?.closest('.biomarker-card')?.classList.add('is-next');
            controller.nextInput = next;
        }
        syncDomainTallies(controller);
        if (!controller.restoring) scheduleReportUnits(controller, edit);
        controller.inputs.forEach((input, index) => {
            const hasOtherIncompleteInput = incompleteInputs.some(candidate => candidate !== input);
            const enterKeyHint = (controller.isUpdate
                ? index < controller.inputs.length - 1
                : hasOtherIncompleteInput)
                ? 'next'
                : 'done';
            setAttributeIfChanged(input, 'enterkeyhint', enterKeyHint);
        });

        const total = controller.inputs.length;
        const bloodDrawDate = controller.form.querySelector<HTMLInputElement>('#blood-draw-date');
        const hasBloodDrawDate = !!bloodDrawDate?.value && bloodDrawDate.validity.valid;
        const ready = controller.isUpdate
            ? !excess && completed > 0 && hasBloodDrawDate && controller.inputs.every(input => !input.value.trim() || isCompleteBiomarkerInput(input))
            : total > 0 && completed === total;
        setTextIfChanged(controller.progress, controller.isUpdate
            ? `${completed} new biomarker${completed === 1 ? '' : 's'}` +
                (completed > 0 && !hasBloodDrawDate ? ' · blood draw date required' : onFile ? ` · ${onFile} on file for this draw` : '')
            : `${completed} of ${total} biomarkers entered`);
        controller.progress.classList.toggle('bioage-biomarker-progress--complete', ready);
        if (controller.isUpdate) setAttributeIfChanged(controller.progress, 'data-updates', String(completed));
        primedBiomarkerControllers.add(controller);
        controller.form.style.setProperty('--bioage-entry-progress', `${total > 0 ? Math.round(completed / total * 100) : 0}%`);

        // The flow dock portals the action stack out of the form on small screens.
        const calculateButton = document.querySelector<HTMLButtonElement>('.bioage-calculate-button');
        if (calculateButton) {
            if (calculateButton.disabled !== !ready) calculateButton.disabled = !ready;
            setAttributeIfChanged(calculateButton, 'aria-describedby', controller.progress.id);
            if (controller.isUpdate) {
                const label = calculateButton.querySelector('.flow-action__label');
                const action = completed + onFile === total ? 'Calculate' : 'Review results';
                if (label) setTextIfChanged(label, action);
                setAttributeIfChanged(calculateButton, 'aria-label', action);
                setAttributeIfChanged(calculateButton, 'data-flow-dock-label', action);
            }
            if (!document.getElementById('continueButton')?.classList.contains('show')) {
                calculateButton.classList.toggle('green', ready);
                calculateButton.classList.toggle('grey', !ready);
                calculateButton.classList.toggle('flow-action--secondary', !ready);
            }
        }
    }

    function refreshAllBiomarkerCompletion(): void {
        biomarkerEntryControllers.forEach(controller => syncBiomarkerCompletion(controller));
    }

    function focusBiomarkerInput(input: HTMLInputElement): void {
        expandBiomarkerCard(input);
        input.focus();
        // Correct native centering before the first paint on a short screen.
        ensureBioageControlVisible(input, true);
    }

    function getFollowingBiomarkerInput(
        controller: BioageBiomarkerEntryController,
        input: HTMLInputElement
    ): HTMLInputElement | null {
        const index = controller.inputs.indexOf(input);
        return controller.inputs.slice(index + 1).find(candidate => !candidate.disabled) || null;
    }

    function moveToNextBiomarker(
        controller: BioageBiomarkerEntryController,
        input: HTMLInputElement
    ): void {
        const index = controller.inputs.indexOf(input);
        const nextInput = controller.inputs.slice(index + 1)
            .find(candidate => !candidate.disabled && !isCompleteBiomarkerInput(candidate))
            || (!controller.isUpdate
                ? controller.inputs.slice(0, index)
                    .find(candidate => !candidate.disabled && !isCompleteBiomarkerInput(candidate))
                : null)
            || (controller.isUpdate ? getFollowingBiomarkerInput(controller, input) : null);
        if (!nextInput) {
            // Blur commits the current value. Use that reading if the change
            // handler already calculated it, or flush the pending edit once.
            input.blur();
            if (isLiveInstrumentBound() && (document.querySelector('#continueButton.show:enabled') || flushLiveInstrument())) {
                window.requestAnimationFrame(() => {
                    if (document.activeElement === document.body && liveReadout?.dataset.complete === 'true') {
                        revealBioageResult(getShownBioageResultElement(), { userInitiated: true });
                    }
                });
            }
            return;
        }

        focusBiomarkerInput(nextInput);
    }

    function flyToDomainPip(input: HTMLInputElement): void {
        if (prefersReducedBioageResultMotion()) return;
        window.requestAnimationFrame(() => {
            if (!isCompleteBiomarkerInput(input) || prefersReducedBioageResultMotion()) return;
            const from = input.closest('.biomarker-card')?.querySelector('.toggle-icon')?.getBoundingClientRect();
            const to = document.querySelector(`[data-bioage-pip="${input.id}"]`)?.getBoundingClientRect();
            if (!from?.width || !to?.width || to.bottom < 0 || to.top >= window.innerHeight) return;
            const x = from.left + from.width / 2;
            const y = from.top + from.height / 2;
            const dx = to.left + to.width / 2 - x;
            const dy = to.top + to.height / 2 - y;
            const dot = document.createElement('span');
            dot.className = 'bioage-run-spark';
            dot.setAttribute('aria-hidden', 'true');
            dot.style.left = `${x}px`;
            dot.style.top = `${y}px`;
            document.body.append(dot);
            const flight = dot.animate([
                { transform: 'translate(-50%, -50%)' },
                { transform: `translate(calc(-50% + ${dx * 0.55}px), calc(-50% + ${dy * 0.55 - 18}px))`, offset: 0.55 },
                { transform: `translate(calc(-50% + ${dx}px), calc(-50% + ${dy}px)) scale(.6)` }
            ], { duration: 400, easing: 'ease-out' });
            flight.onfinish = flight.oncancel = () => dot.remove();
        });
    }

    function bindBiomarkerEntry(controller: BioageBiomarkerEntryController): void {
        // Validate before existing input/change handlers recalculate or save.
        const validateNumber = (event: Event) => {
            const input = event.target;
            if (!(input instanceof HTMLInputElement) || !controller.inputs.includes(input)) return;
            if (input.id === 'crp' && /mg\/d?l\s*$/i.test(input.value)) {
                // A complete pasted result sets the existing unit control in this same edit.
                restoreReportedCrp(input.value);
            }
            if (event instanceof InputEvent && (event.inputType === 'historyUndo' || event.inputType === 'historyRedo')) {
                restoreLabUnit(input, event.inputType === 'historyUndo');
            } else {
                // A new edit discards the browser's redo branch, even when
                // the next number happens to match a previous lab reading.
                const history = labUnits.get(input);
                if (history && event.type === 'input') history.redo.length = 0;
                if (event.type === 'change' || (event instanceof InputEvent && !event.isComposing
                    && /^(?:insertFromPaste(?:AsQuotation)?|insertFromDrop|insertReplacementText)$/.test(event.inputType))) {
                    takeLabSpelling(input, event.type === 'input');
                }
            }
            syncBiomarkerValidity(input);
        };
        controller.form.addEventListener('input', validateNumber, true);
        controller.form.addEventListener('change', validateNumber, true);
        const params = new URLSearchParams(location.search);
        const shared = !!document.querySelector('.bioage-shared-result');
        const demo = params.get('fake') === '1';
        // Viewing someone else's result must neither restore nor replace the
        // reader's personal draft, even on pagehide. Their first edit starts it.
        if (shared) controller.draftKey = null;
        let prefilled = shared || (!demo && hasPanelPrefill(controller.clock, params));
        let editedPanel = !controller.isUpdate && getSessionItem('bioageForPlay') === controller.clock
            && (performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming | undefined)?.type === 'reload';
        const recordDraftInput = (event: Event) => {
            if (!controller.restoring) {
                if (!demo) controller.draftSource = 'input';
                if (event.target instanceof HTMLInputElement && controller.inputs.includes(event.target)) editedPanel = true;
                if (shared && !controller.draftKey) controller.draftKey = getBioageDraftKey(controller.clock);
                clearStoredBiomarkerHandoff();
                removeSessionItem('proofTrackerTicks');
            }
            // Menus the report moved stay open to their own numbers' hints.
            if (!controller.restoring && !movingReportUnits) getReportState(controller.form).undo = null;
            if (!controller.restoring && !movingReportUnits && event.target instanceof HTMLSelectElement && event.target.id.endsWith('Unit')) {
                explicitUnits.add(event.target);
                const input = getBiomarkerInputForUnitSelect(event.target);
                if (input) labUnits.delete(input);
                if (input && bioageReportUnits[input.id]?.reveals.length) getReportState(controller.form).anchor = event.target;
            }
            captureBioageDraftEdit(controller, event.target);
            syncBiomarkerCompletion(controller, event.target);
            // A fresh link wins over an older draft. Once the first edit is saved,
            // Back and reload should resume it without replaying the link's values.
            if (prefilled && saveBioageDraft(controller)) {
                const url = new URL(location.href);
                panelPrefillKeys(controller.clock).forEach(key => url.searchParams.delete(key));
                if (shared) ['age', 'gap', 'pheno', 'phenoGap'].forEach(key => url.searchParams.delete(key));
                history.replaceState(history.state, '', url);
                prefilled = false;
                return;
            }
            if (returningPages && event.type === 'change') saveBioageDraft(controller);
            else scheduleBioageDraftSave(controller);
        };

        function releaseEditSpace(): void {
            const focused = document.activeElement;
            if (focused instanceof HTMLInputElement && controller.inputs.includes(focused)) return;
            document.documentElement.style.removeProperty('min-height');
        }

        controller.inputs.forEach(input => {
            syncFixedUnitPresentation(input);
            getOrCreateBiomarkerError(input);

            let awaitingEntry = false;
            input.addEventListener('focus', () => {
                awaitingEntry = !isCompleteBiomarkerInput(input);
                expandBiomarkerCard(input);
                ensureBioageControlVisible(input);
                // At the end of the page, removing a hint, error or old result
                // can clamp scrollY mid-keystroke. Reserve only this viewport
                // for the duration of the edit, without measuring on input.
                if (!controller.isUpdate) {
                    document.documentElement.style.minHeight = `${window.scrollY + window.innerHeight}px`;
                }
            });
            const unit = controller.form.querySelector<HTMLSelectElement>(`#${input.id}Unit`);
            unit?.addEventListener('focus', () => ensureBioageControlVisible(unit));
            window.LwcFieldValidation.bind(input, {
                validate: () => {
                    const valid = isCompleteBiomarkerInput(input)
                        || (controller.isUpdate && input.value.trim() === '' && !input.validity.badInput);
                    setBiomarkerError(input, !valid);
                    return valid;
                },
                clear: () => setBiomarkerError(input, false),
                isRestoring: () => controller.restoring
            });
            input.addEventListener('input', event => {
                recordDraftInput(event);
                if (!event.isTrusted || controller.restoring || document.activeElement !== input) return;
                if (!input.value && event instanceof InputEvent && event.inputType.startsWith('delete')) awaitingEntry = true;
                if (awaitingEntry && isCompleteBiomarkerInput(input)) {
                    awaitingEntry = false;
                    flyToDomainPip(input);
                }
            });
            input.addEventListener('blur', () => {
                if (!controller.isUpdate) {
                    // Releasing the scroll range at pointerdown can move the
                    // pressed field before its native click reaches it.
                    const press = window.LwcTouch?.waitForPress?.();
                    if (press) void press.then(releaseEditSpace);
                    else releaseEditSpace();
                }
                scheduleBioageDraftSave(controller);
            });
            input.addEventListener('keydown', event => {
                if (event.defaultPrevented || event.isComposing || event.keyCode === 229) return;
                if (event.key === 'Tab' && !event.shiftKey && bioageMobileMedia.matches) {
                    // Keep the unit and its confirmation in keyboard order on phones too.
                    if (input.parentElement?.querySelector(':is(.bioage-unit-suggestion, .bioage-unit-choices, .bioage-unit-follow):not([hidden])')) return;
                    const nextInput = getFollowingBiomarkerInput(controller, input);
                    if (!nextInput) return;
                    event.preventDefault();
                    focusBiomarkerInput(nextInput);
                    return;
                }
                if (event.key !== 'Enter' || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
                if (!bioageMobileMedia.matches) {
                    // Desktop Tab visits units. Enter follows the remaining readings,
                    // leaving optional updates and invalid dates to the form.
                    if (!isLiveInstrumentBound()) return;
                    if (!controller.nextInput && !isLivePanelReady(controller)) return;
                }
                event.preventDefault();
                if (event.repeat) return;
                if (controller.isUpdate && input.value.trim() === '') {
                    moveToNextBiomarker(controller, input);
                    return;
                }
                // Keyboard Next validates before blur can commit the typed unit.
                takeLabSpelling(input);
                if (!isCompleteBiomarkerInput(input)) {
                    setBiomarkerError(input, true);
                    ensureBioageControlVisible(input);
                    return;
                }
                moveToNextBiomarker(controller, input);
            });
        });

        controller.form.querySelector<HTMLInputElement>('#blood-draw-date')?.addEventListener('input', recordDraftInput);
        controller.form.addEventListener('change', recordDraftInput);
        controller.form.addEventListener('invalid', event => {
            const input = event.target;
            if (!(input instanceof HTMLInputElement) || !controller.inputs.includes(input)) return;
            if (controller.invalidBatchActive) {
                event.preventDefault();
                return;
            }

            controller.invalidBatchActive = true;
            expandBiomarkerCard(input);
            setBiomarkerError(input, true);
            input.focus();
            ensureBioageControlVisible(input);
            window.setTimeout(() => {
                controller.invalidBatchActive = false;
            }, 0);
        }, true);

        bioageMobileMedia.addEventListener?.('change', () => {
            syncBiomarkerHeaderSemantics(controller);
            getFlowActionDock()?.refresh?.();
        });
        window.addEventListener('pagehide', () => {
            const saved = saveBioageDraft(controller);
            // Offer PLAY only the panel just entered here. Merely opening an
            // old draft, another person's shared result or a demo isn't an edit.
            if (!controller.isUpdate && saved && !demo
                && (editedPanel || controller.draftKey === getSessionItem('biomarkerDraftKey'))
                && controller.inputs.some(input => input.value.trim())) {
                setSessionItem('bioageForPlay', controller.clock);
            }
            // Update views reload on cached return. Late commits from their
            // calculated DOM must not replace the raw draft while inactive.
            if (controller.isUpdate) controller.restoring = true;
        });
    }

    // The stamp describes this sample's date window. The hypothetical rank
    // still compares it with the current field, including other years.
    function readBortzSeason() {
        const meta = document.querySelector<HTMLMetaElement>('meta[name="lwc-season"]');
        const year = Number(meta?.content);
        const close = Date.parse(meta?.dataset.closesAt ?? '');
        if (!Number.isInteger(year) || year < 1 || !Number.isFinite(close)) return;

        function stampState(now: Date, sample: number | undefined) {
            if (sample === undefined) return;
            if (now.getTime() >= close || sample !== year) return 'misses';
            return now.getFullYear() > year ? 'counts' : undefined;
        }
        return { year, close, stampState };
    }

    // Requote at handoff as well as on the date field. The original Join
    // selection predates the draw and a saved draft can cross season close.
    function bortzPaymentOffer(drawDate: string, hasBortz = true): PendingPaymentOffer | null {
        const season = readBortzSeason();
        if (!season || !drawDate) throw new Error('Missing season or draw date.');
        const pro = hasBortz && Number(drawDate.slice(0, 4)) === season.year && Date.now() < season.close;
        const update = isUpdateMode();
        const athlete = update ? readSelectedAthlete() : null;
        if (update && (!pro || window.isAthletePro?.(athlete) ||
            (!window.isAthletePro && new URLSearchParams(location.search).get('upgrade') !== '1'))) return null;

        let source = update ? 'go-pro-upgrade' : 'direct-bortz-age';
        if (!update) {
            try {
                const previous = JSON.parse(getSessionItem('pendingPaymentOffer') || 'null');
                if (previous?.source === 'join-game' && previous.offerType === 'pro') source = 'join-game';
            } catch { /* Replace an unreadable offer with a fresh quote. */ }
        }
        const discount = pro ? window.proDiscounts?.buildDiscountBreakdown(
            isValidSelectedAthlete(athlete) ? athlete as BadgeAthlete : null, { isOnLeaderboard: update }) : null;
        const code = discount?.components.find(component => component.kind === 'discountCode');
        const price = pro ? discount?.finalPriceUsd ?? 100 : 10;
        return {
            source, offerType: pro ? 'pro' : 'amateur', currency: 'USD',
            amountUsd: window.hasFreePass?.() ? 0 : Math.round(price * 100) / 100,
            ...(code?.code ? { discountCode: code.code, discountPercent: code.percent } : {}),
            ...(discount?.components.some(component => component.kind === 'perfectGuess') ? { perfectGuessDiscount: true } : {})
        };
    }

    function initializeBortzSeason(input: HTMLInputElement, control: HTMLElement) {
        delete document.documentElement.dataset.pendingSeasonStamp;
        const season = readBortzSeason();
        const field = control.querySelector<HTMLElement>('.season-stamp--field');
        const tag = field?.querySelector<HTMLElement>('.season-stamp-tag');
        if (!season || !field || !tag) return;
        const { year, close, stampState } = season;
        tag.textContent = `LWC${String(year).slice(-2)}`;
        const rank = field.cloneNode(true) as HTMLElement;
        const price = document.createElement('strong');
        price.className = 'season-price';
        field.prepend(price);
        rank.className = 'season-stamp season-stamp--rank';

        // The preview replaces its immediate children on load, retry and clear.
        const preview = document.getElementById('bortzAgeRankPreview');
        const attachRank = () => {
            if (!rank.hidden && !rank.isConnected) preview?.querySelector('.bioage-rank-copy')?.append(rank);
        };
        if (preview) new MutationObserver(attachRank).observe(preview, { childList: true });

        const sync = (now: Date) => {
            const sample = readBloodDrawDate(input)?.getUTCFullYear();
            const state = stampState(now, sample);
            const offer = state ? bortzPaymentOffer(input.value) : null;
            const amount = offer?.amountUsd ?? 0;
            const quote = amount ? '$' + amount : 'Free';
            if (field.dataset.state === state && (!state || price.textContent === quote)) return;
            setTextIfChanged(price, quote);
            setTextIfChanged(tag, (state === 'counts' ? 'LWC' : 'Outside LWC') + String(year).slice(-2));

            // Date validation owns aria-describedby and takes precedence on errors.
            const label = now.getTime() >= close ? `The ${year} Bortz season has closed.`
                : state === 'counts' ? `This draw is in ${year} and must be accepted before the season closes.`
                : `This draw is outside the ${year} Bortz season.`;
            if (state) input.setAttribute('aria-description', label);
            else input.removeAttribute('aria-description');
            for (const stamp of [field, rank]) {
                stamp.hidden = !state;
                if (!state) {
                    delete stamp.dataset.state;
                    stamp.removeAttribute('aria-label');
                    continue;
                }
                stamp.dataset.state = state;
                stamp.setAttribute('aria-label', stamp === field ? quote + '. ' + label : label);
            }
            attachRank();
        };
        return { close, sync };
    }

    function initializeBloodDrawDate(form: HTMLFormElement, defaultToToday: boolean): void {
        const input = form.querySelector<HTMLInputElement>('#blood-draw-date');
        const control = input?.closest<HTMLElement>('.blood-draw-date-control');
        const label = control?.querySelector<HTMLElement>('.blood-draw-relative-label');
        if (!input || !control || !label) return;

        const season = form.id === 'bortzAgeForm' ? initializeBortzSeason(input, control) : undefined;
        if (!input.value && defaultToToday) input.value = localDate(new Date());

        const sync = () => {
            const now = new Date();
            const today = localDate(now);
            const yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1);
            const relative = input.value === today ? 'Today' : input.value === localDate(yesterday) ? 'Yesterday' : '';
            setAttributeIfChanged(input, 'max', today);
            setTextIfChanged(label, relative);
            label.toggleAttribute('hidden', !relative);
            control.classList.toggle('has-relative-date', !!relative);
            season?.sync(now);
            if (form.classList.contains('bioage-update')) window.LwcResultWait?.form();
            return now;
        };
        // Preserve the selected sample across local midnight. Re-arm daily so
        // even a long-lived tab reaches the exact UTC cutoff within timer limits.
        let timer = 0;
        const refreshClock = () => {
            window.clearTimeout(timer);
            const now = sync();
            const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1).getTime();
            const next = season && season.close > now.getTime() ? Math.min(midnight, season.close) : midnight;
            timer = window.setTimeout(refreshClock, next - now.getTime());
        };
        const openPicker = () => {
            if (typeof input.showPicker !== 'function' || input.disabled) return false;
            try {
                input.showPicker();
                return true;
            } catch {
                return false;
            }
        };

        input.addEventListener('input', sync);
        input.addEventListener('change', sync);
        input.addEventListener('click', openPicker);
        // Some browsers scroll a page instead of opening the calendar on a long form.
        input.addEventListener('keydown', event => {
            if (event.key === 'ArrowDown' && event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey
                && openPicker()) event.preventDefault();
        });
        if (season) window.modulesReady?.then(refreshClock, () => {});
        window.addEventListener('pageshow', refreshClock);
        document.addEventListener('visibilitychange', () => {
            if (!document.hidden) refreshClock();
        });
        refreshClock();
    }

    function initializeUpdateSheet(form: HTMLFormElement, athlete: BioageSelectedAthlete): void {
        // Both rows can move out of the form. Let the dock keep Tab order in
        // sync with the inline layout, including while the keyboard is open.
        document.querySelectorAll('#lwcStepTwoActions, .phenoage-result-actions, .bioage-result-actions').forEach(actions => {
            actions.classList.add('bioage-update-actions');
            actions.setAttribute('data-flow-dock-inline-back-first', '');
        });

        const title = document.getElementById('mainPageTitleH2');
        const instructions = document.getElementById('mainInstructions');
        if (!title || !instructions) return;
        const displayName = typeof athlete.DisplayName === 'string' ? athlete.DisplayName.trim() : '';
        title.textContent = displayName || athlete.Name;
        instructions.textContent = 'Enter only measurements from this blood draw. Leave untested markers blank.';

        const placeholder = document.querySelector<HTMLMetaElement>('meta[name="lwc-athlete-placeholder"]')?.content;
        const source = [athlete.ProfilePicThumb, athlete.ProfilePicLeaderboardThumb, athlete.ProfilePic]
            .find((value): value is string => typeof value === 'string' && value.trim() !== '');
        const image = document.createElement('img');
        image.className = 'bioage-update-portrait-image';
        image.alt = '';
        image.width = 52;
        image.height = 52;
        image.decoding = 'async';
        if (source && placeholder) {
            image.addEventListener('error', () => { image.src = placeholder; }, { once: true });
        }
        const imageSource = source?.trim() || placeholder;
        if (imageSource) image.src = imageSource;

        const head = document.createElement('div');
        head.className = 'bioage-update-head';
        head.dataset.athlete = athlete.Name;
        const text = document.createElement('div');
        text.className = 'bioage-update-head-text';
        text.append(title, instructions);
        head.append(image, text);
        form.prepend(head);
    }

    function initializeBiomarkerEntry(options: BioageBiomarkerEntryOptions): BioageBiomarkerEntryResult {
        options.form.classList.toggle('bioage-update', options.isUpdate === true);
        if (options.isUpdate) {
            options.form.querySelectorAll<HTMLInputElement>('.biomarker-card input[required]').forEach(input => {
                input.required = false;
                input.removeAttribute('aria-required');
            });
        }
        const existing = biomarkerEntryControllers.get(options.clock);
        if (existing?.form === options.form) {
            syncBiomarkerCompletion(existing);
            return { restoredDraft: false, step: existing.step };
        }

        const stepTwo = options.form.querySelector<HTMLElement>('#lwc-step-2');
        const stepHeading = stepTwo?.querySelector('h2');
        if (!options.isUpdate) bindEntryHero(options.form);
        if (options.isUpdate && stepTwo) {
            const bloodDrawDateFieldset = options.form.querySelector<HTMLInputElement>('#blood-draw-date')
                ?.closest<HTMLFieldSetElement>('fieldset');
            const firstBiomarkerFieldset = stepTwo.querySelector<HTMLFieldSetElement>(':scope > fieldset');
            if (bloodDrawDateFieldset && firstBiomarkerFieldset) {
                bloodDrawDateFieldset.classList.add('bioage-update-date-fieldset');
                stepTwo.insertBefore(bloodDrawDateFieldset, firstBiomarkerFieldset);
            }
        }
        const progress = document.createElement('p');
        progress.id = `${options.clock}BiomarkerProgress`;
        progress.className = 'bioage-biomarker-progress';
        progress.setAttribute('role', 'status');
        progress.setAttribute('aria-live', 'polite');
        progress.setAttribute('aria-atomic', 'true');
        stepHeading?.insertAdjacentElement('afterend', progress);

        const selectedAthlete = options.isUpdate ? readSelectedAthlete() : null;
        const updateAthlete = isValidSelectedAthlete(selectedAthlete) ? selectedAthlete : null;
        if (updateAthlete) initializeUpdateSheet(options.form, updateAthlete);
        const athleteName = updateAthlete?.Name ?? null;
        const controller: BioageBiomarkerEntryController = {
            athleteName,
            approvedDraws: indexApprovedDraws(updateAthlete),
            displayedDraw: undefined,
            refreshPlaceholders: options.refreshPlaceholders,
            clock: options.clock,
            draftFields: {},
            draftKey: options.isUpdate && !athleteName ? null : getBioageDraftKey(options.clock, athleteName),
            draftPersistenceSuppressed: false,
            draftSource: options.restoreDraft === false ? 'prefill' : 'preview',
            form: options.form,
            hasPersistedDraft: false,
            inputs: Array.from(options.form.querySelectorAll<HTMLInputElement>(
                '.biomarker-card input[type="text"]'
            )),
            invalidBatchActive: false,
            nextInput: null,
            isUpdate: options.isUpdate === true,
            progress,
            restoring: false,
            saveTimer: 0,
            step: 1
        };

        // The saved draft owns the whole form. Native history restoration must
        // not overwrite its dates/units or resurrect only part of a cleared draft.
        options.form.autocomplete = 'off';
        options.form.classList.add('bioage-biomarker-entry-ready');
        biomarkerEntryControllers.set(options.clock, controller);
        bindBiomarkerEntry(controller);
        syncBiomarkerHeaderSemantics(controller);
        watchSectionBandOffset();

        applyRememberedReportUnits(controller);
        takePublicDraft(controller, options.restoreDraft !== false);
        const restoredDraft = options.restoreDraft !== false && restoreBioageDraft(controller);
        offerResultImport(controller);
        initializeBloodDrawDate(controller.form, !restoredDraft || controller.draftFields['blood-draw-date']?.customDate !== true);
        controller.draftFields = serializeDraftFields(controller.form, controller.isUpdate);
        // A fresh date step is interactive while the deferred scripts load.
        if (!restoredDraft && !controller.isUpdate && controller.draftSource === 'preview' && !getSessionItem('biomarkerData')) {
            controller.draftSource = inferDraftSource(controller.draftFields, controller.clock);
        }
        syncBiomarkerExamplePlaceholders(options.form);
        syncBiomarkerCompletion(controller);
        removeSessionItem('lwcStep');

        return {
            restoredDraft,
            step: controller.step
        };
    }

    function getDraftStep(clock: BioageClock): 1 | 2 {
        return biomarkerEntryControllers.get(clock)?.step
            || readBioageDraft(clock)?.step
            || 1;
    }

    const desktopEntry = window.matchMedia('(min-width: 850px)');

    function bindEntryHero(form: HTMLFormElement): void {
        const hero = document.querySelector('.lab-entry .lab-hero');
        const upload = form.querySelector('#lwc-step-2 .lab-alternative');
        if (!hero || !upload) return;

        // Mobile shares the banner across steps. On desktop it belongs to Biomarkers.
        const mobileAnchor = hero.nextElementSibling ?? form;
        const place = () => (desktopEntry.matches ? upload : mobileAnchor).before(hero);
        if (desktopEntry.matches) {
            place();
            // Warm the hidden panel's background before the first crossfade.
            const artwork = new Image();
            artwork.fetchPriority = 'low';
            artwork.src = '/assets/content-images/apply-bloodwork-1280.webp';
        }
        desktopEntry.addEventListener('change', place);
    }

    function showStep(step: number, shouldFocus: boolean): void {
        if (shouldFocus && desktopEntry.matches && document.body.classList.contains('lab-entry')
            && !prefersReducedBioageResultMotion() && document.startViewTransition) {
            document.startViewTransition(() => paintStep(step, shouldFocus)).types?.add('lwc-lab-steps');
            return;
        }
        paintStep(step, shouldFocus);
    }

    let stepFrame = 0;
    function paintStep(step: number, shouldFocus: boolean): void {
        window.cancelAnimationFrame(stepFrame);
        for (const index of [1, 2]) {
            const current = step === index;
            const panel = document.getElementById('lwc-step-' + index);
            if (panel) {
                panel.classList.toggle('lwc-step--active', current);
                panel.classList.remove('lwc-step--visible');
                panel.style.pointerEvents = 'none';
            }
            const dot = document.getElementById('lwcDot' + index);
            if (dot) {
                dot.classList.toggle('lwc-dot--on', current);
                dot.setAttribute('aria-disabled', String(current));
                dot.tabIndex = current ? -1 : 0;
            }
        }
        const active = document.getElementById('lwc-step-' + step);
        if (!active) return;
        const heading = active.querySelector('h2');
        if (shouldFocus && heading) {
            heading.tabIndex = -1;
            heading.focus({ preventScroll: true });
            // Swap the date actions for the readout before the user can scroll.
            // Otherwise moving the dock on the next frame shortens the sheet.
            getFlowActionDock()?.refreshNow?.();
        }

        // The transition needs the next frame. Focus and scrolling may
        // already belong to the reader by then.
        const start = shouldFocus && step === 2 ? window.scrollY : null;
        stepFrame = window.requestAnimationFrame(() => {
            active.classList.add('lwc-step--visible');
            active.style.pointerEvents = 'auto';
            if (start === null || document.activeElement !== heading || window.scrollY !== start) return;
            if (document.body.classList.contains('lab-entry')) {
                window.scrollTo({ top: 0, behavior: 'auto' });
            } else if (window.matchMedia(
                '(max-width: 760px), (max-width: 1024px) and (max-height: 600px) and (orientation: landscape)'
            ).matches) {
                window.scrollTo({ top: Math.max(0, start + active.getBoundingClientRect().top - 12), behavior: 'auto' });
            }
        });
    }

    function setDraftStep(clock: BioageClock, step: number): void {
        const controller = biomarkerEntryControllers.get(clock);
        if (!controller) return;
        controller.step = step === 2 ? 2 : 1;
        scheduleBioageDraftSave(controller);
        if (isLiveInstrumentBound()) {
            if (step === 1) {
                cancelLiveCalculation();
                liveInstrumentOptions?.hide();
                syncLiveReadout();
            } else {
                scheduleLiveInstrument(true);
            }
        }
    }

    function isUpdateMode(search?: string): boolean {
        return new URLSearchParams(search || window.location.search).get('update') === '1';
    }

    function prepareInitialView(clock: BioageClock): void {
        const params = new URLSearchParams(window.location.search);
        if (isUpdateMode() || readBioageDraft(clock) || params.get('fake') === '1'
            || hasPanelPrefill(clock, params) || getSessionItem('biomarkerData') || otherEntry(clock)) {
            window.LwcInitialView.prepare();
        } else if (clock === 'bortz') {
            const now = new Date();
            if (readBortzSeason()?.stampState(now, now.getFullYear())) {
                document.documentElement.dataset.pendingSeasonStamp = '';
            }
        }
    }

    function completeInitialView(): void {
        window.LwcBioageDates?.refresh();
        window.LwcInitialView.complete();
    }

    function getBackDestination(isUpdate: boolean): '/dashboard' | '/join' {
        return isUpdate ? '/dashboard' : '/join';
    }

    function navigateBack(isUpdate: boolean): void {
        window.navigateToFlowDestination(getBackDestination(isUpdate));
    }

    function resetUpdateModeScroll(): void {
        const reset = () => window.scrollTo({ top: 0, left: 0, behavior: 'auto' });
        reset();
        window.requestAnimationFrame(() => {
            reset();
            getFlowActionDock()?.refresh?.();
        });
    }

    function getFlowActionDock(): LwcFlowActionDockApi | undefined {
        return Reflect.get(window, 'LwcFlowActionDock') as LwcFlowActionDockApi | undefined;
    }

    function isValidSelectedAthlete(value: unknown): value is BioageSelectedAthlete {
        if (!isObject(value)) return false;
        const name = Reflect.get(value, 'Name');
        const dateOfBirth = Reflect.get(value, 'DateOfBirth');
        return typeof name === 'string'
            && name.trim().length > 0
            && hasSelectedAthleteDateOfBirth(dateOfBirth);
    }

    function hasSelectedAthleteDateOfBirth(value: unknown): value is BioageSelectedAthleteDateOfBirth {
        if (!isObject(value)) return false;

        const year = toSelectedAthleteDatePart(Reflect.get(value, 'Year'), 1, 9999);
        const month = toSelectedAthleteDatePart(Reflect.get(value, 'Month'), 1, 12);
        const day = toSelectedAthleteDatePart(Reflect.get(value, 'Day'), 1, 31);

        if (year === null || month === null || day === null) return false;

        const date = new Date(0);
        date.setUTCFullYear(year, month - 1, day);
        date.setUTCHours(0, 0, 0, 0);
        return date.getUTCFullYear() === year
            && date.getUTCMonth() === month - 1
            && date.getUTCDate() === day;
    }

    function toSelectedAthleteDatePart(value: unknown, min: number, max: number): number | null {
        if (typeof value === 'boolean' || value === null || value === undefined) return null;

        const number: unknown = typeof value === 'string' && value.trim()
            ? Number(value)
            : value;
        return typeof number === 'number' && Number.isInteger(number) && number >= min && number <= max
            ? number
            : null;
    }

    function readSelectedAthlete(getItem?: BioageStorageGetter): unknown {
        const readItem = typeof getItem === 'function' ? getItem : getSessionItem;
        try {
            const selectedAthleteJson = readItem('selectedAthlete');
            return selectedAthleteJson ? JSON.parse(selectedAthleteJson) : null;
        } catch (_) {
            return null;
        }
    }

    function redirectMissingSelectedAthlete(removeItem?: BioageStorageRemover): void {
        const remove = typeof removeItem === 'function' ? removeItem : removeSessionItem;
        remove('selectedAthlete');
        remove('tempAthlete');
        remove('tempAthleteEdits');
        window.location.replace('/select-athlete');
    }

    function readStoredBiomarkerData(clock: BioageClock, athleteName: string | null): object | null {
        const raw = getSessionItem('biomarkerData');
        if (!raw) return null;

        // All calculators share one handoff. Leave another draft's result intact.
        // Older handoffs may have only the clock or neither identifier.
        const storedClock = getSessionItem('bioageClock');
        const draftKey = getSessionItem('biomarkerDraftKey');
        if (storedClock && storedClock !== clock) return null;
        if (draftKey && draftKey !== getBioageDraftKey(clock, athleteName)) return null;

        try {
            const parsed: unknown = JSON.parse(raw);
            if (isObject(parsed) && Array.isArray(Reflect.get(parsed, 'Biomarkers'))) return parsed;
        } catch (_) {
        }

        clearStoredBiomarkerHandoff();
        return null;
    }

    function clearStoredBiomarkerHandoff(removeItem?: BioageStorageRemover): void {
        const remove = typeof removeItem === 'function' ? removeItem : removeSessionItem;
        remove('biomarkerData');
        remove('bioageClock');
        remove('chronoPhenoDifference');
        remove('chronoBortzDifference');
        remove('biomarkerDraftKey');
        remove('biomarkerSheet');
        remove('bioageResultPath');
        remove('proofPagesReturn');
    }

    function updateCalculateButton(): void {
        const calculateButton = document.querySelector('.bioage-calculate-button');
        const nextButton = document.getElementById('continueButton');
        if (!calculateButton || !nextButton) return;

        if (nextButton.classList.contains('show')) {
            calculateButton.classList.toggle('green', false);
            calculateButton.classList.toggle('grey', true);
            calculateButton.classList.toggle('flow-action--secondary', true);
        }

        syncBioageResultActions();
        refreshAllBiomarkerCompletion();
    }

    function syncBioageResultActions(): void {
        const nextButton = document.getElementById('continueButton');
        const resultActions = nextButton?.closest<HTMLElement>('.flow-action-stack');
        if (!nextButton || !resultActions || !document.body) return;

        const hasResult = nextButton.classList.contains('show');
        document.body.classList.toggle('bioage-result-ready', hasResult);
        const actionsChanged = resultActions.hidden !== !hasResult;
        if (actionsChanged) resultActions.hidden = !hasResult;
        if (isLiveInstrumentBound()) {
            const entryActions = document.getElementById('lwcStepTwoActions');
            if (entryActions && entryActions.hidden !== hasResult) entryActions.hidden = hasResult;
            syncLiveReadout();
        }
        if (actionsChanged) getFlowActionDock()?.refreshNow?.();

        if (hasResult && !lastBioageResultActionsVisible) {
            scheduleBioageResultReveal(getShownBioageResultElement());
        } else if (!hasResult) {
            clearScheduledBioageResultReveals();
        }

        lastBioageResultActionsVisible = hasResult;
    }

    let lastBioageResultShown = false;
    let lastBioageResultActionsVisible = false;
    let resultRevealFrame = 0;
    let pendingResultRevealElement: HTMLElement | null = null;
    let pendingResultRevealInstant = false;
    const BIOAGE_RESULT_SCROLL_SETTLE_MS = 360;
    const resultScrolls = new WeakMap<HTMLElement, BioageResultScrollState>();

    function clearResultScroll(resultElement: HTMLElement): void {
        resultScrolls.get(resultElement)?.rankRevealCleanup?.();
        resultScrolls.delete(resultElement);
    }

    function getBioageResultValueContainer(resultElement: HTMLElement): HTMLElement | null {
        return resultElement.querySelector<HTMLElement>('.bio-age-number-container');
    }

    function announceBioageResult(
        resultElement: HTMLElement | null,
        announcement: string
    ): void {
        if (!resultElement?.classList.contains('show')) return;

        // Expose the status region before changing its text so assistive technology
        // observes a live-region update rather than newly unhidden static content.
        syncBioageResultVisibility();
        const liveRegion = resultElement.querySelector<HTMLElement>('[data-bioage-result-announcement]');
        if (liveRegion) liveRegion.textContent = announcement;
    }

    function prefersReducedBioageResultMotion(): boolean {
        return typeof window.matchMedia === 'function'
            && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    }

    function formatBioageResultVisualValue(value: number): string {
        return (Math.abs(value) < 0.05 ? 0 : value).toFixed(1);
    }

    // Keep the result, its comparison and the shortcut in sync on every calculation.
    function syncBioageResult(resultElement: HTMLElement, age: number): void {
        clearResultScroll(resultElement);
        syncResultShare(resultElement, age);
        if (!Number.isFinite(age)) {
            liveResultValues.delete(resultElement);
            syncLiveReadout();
            return;
        }

        const value = resultElement.querySelector<HTMLElement>('#animatedAge');
        const text = formatBioageResultVisualValue(age);
        const chronological = Number(resultElement.dataset.chronologicalAge);
        const gap = age - chronological;
        const tone = gap < -2 ? 'excellent' : gap < 0 ? 'good' : 'average';
        if (value) {
            setTextIfChanged(value, text);
            value.style.setProperty('--bioage-result-characters', String(text.length));
            value.classList.remove('age-excellent', 'age-good', 'age-average');
            value.classList.add('age-' + tone);
        }
        const lane = resultElement.querySelector<HTMLElement>('.bioage-age-lane');
        if (lane && Number.isFinite(chronological)) {
            const decades = Math.max(1, Math.ceil((Math.max(age, chronological) + 1) / 10));
            lane.style.setProperty('--lane-decades', String(decades));
            lane.style.setProperty('--lane-chronological', String(chronological));
            lane.style.setProperty('--lane-age', text);
            setAttributeIfChanged(lane, 'data-bioage-gap-tone', tone);
        }

        liveResultValues.set(resultElement, age);
        syncLiveReadout();
        if (!liveRunActive && isLiveInstrumentBound()) scheduleBioageResultReveal(resultElement, { instant: true });
    }

    function getShownBioageResultElement(): HTMLElement | null {
        return document.querySelector<HTMLElement>('#phenoAgeResult.show, #bortzAgeResult.show');
    }

    function isRenderedElement(element: HTMLElement | null): element is HTMLElement {
        if (!element) return false;

        const rect = element.getBoundingClientRect();
        const style = window.getComputedStyle(element);
        return rect.width > 0
            && rect.height > 0
            && style.display !== 'none'
            && style.visibility !== 'hidden';
    }

    function getCssPixelValue(element: Element, propertyName: string): number {
        const value = parseFloat(window.getComputedStyle(element).getPropertyValue(propertyName));
        return Number.isFinite(value) ? value : 0;
    }

    function getVisualViewportBounds(): { top: number; bottom: number; height: number } {
        const visualViewport = window.visualViewport;
        const top = visualViewport && Number.isFinite(visualViewport.offsetTop) ? visualViewport.offsetTop : 0;
        const height = visualViewport && Number.isFinite(visualViewport.height)
            ? visualViewport.height
            : window.innerHeight;

        return {
            top,
            bottom: top + height,
            height
        };
    }

    function getBioageResultViewportBounds(): { top: number; bottom: number; height: number } {
        const rootStyle = window.getComputedStyle(document.documentElement);
        const scrollPaddingTop = parseFloat(rootStyle.scrollPaddingTop);
        const reservedTop = Number.isFinite(scrollPaddingTop) ? scrollPaddingTop : 52;
        const dockHeight = getCssPixelValue(document.documentElement, '--flow-action-dock-height');
        const reservedBottom = dockHeight + 16;
        const viewport = getVisualViewportBounds();
        const top = viewport.top + reservedTop;
        const bottom = viewport.bottom - reservedBottom;

        return {
            top,
            bottom,
            height: Math.max(0, bottom - top)
        };
    }

    function isBioageResultComfortablyVisible(resultElement: HTMLElement): boolean {
        const rect = resultElement.getBoundingClientRect();
        const viewportBounds = getBioageResultViewportBounds();

        return rect.top >= viewportBounds.top
            && rect.bottom <= viewportBounds.bottom;
    }

    function getBioageResultRevealScrollTop(resultElement: HTMLElement): number {
        const rect = resultElement.getBoundingClientRect();
        const viewportBounds = getBioageResultViewportBounds();
        // A large heading and a tall dock can leave the age below the visible
        // area in landscape. Keep the heading whenever both fit.
        const figure = getBioageResultValueContainer(resultElement)?.getBoundingClientRect();
        if (figure && figure.bottom - rect.top > viewportBounds.height) {
            return Math.max(0, window.scrollY + figure.top - viewportBounds.top
                + (figure.height - viewportBounds.height) / 2);
        }
        // Align a pending rank near the top rather than centring its temporary
        // loading state. Later reader movement must retain its own position.
        const rankPending = resultElement.querySelector('[data-bioage-result-rank][aria-busy="true"]');
        const targetTop = rankPending || rect.height >= viewportBounds.height
            ? viewportBounds.top
            : viewportBounds.top + ((viewportBounds.height - rect.height) / 2);

        return Math.max(0, window.scrollY + rect.top - targetTop);
    }

    function revealBioageResult(
        resultElement: HTMLElement | null,
        revealOptions: BioageResultRevealOptions = {}
    ): void {
        if (!resultElement) return;

        getFlowActionDock()?.refreshNow?.();
        if (revealOptions.userInitiated) {
            clearResultScroll(resultElement);
            resultElement.tabIndex = -1;
            resultElement.focus({ preventScroll: true });
        }
        const state = resultScrolls.get(resultElement) ?? { rankRevealCleanup: null, revealScrollTop: null };
        resultScrolls.set(resultElement, state);
        if (state.revealScrollTop !== null && Math.abs(window.scrollY - state.revealScrollTop) > 2) return;
        const rankPending = resultElement.querySelector('[data-bioage-result-rank][aria-busy="true"]');
        if (!rankPending && isBioageResultComfortablyVisible(resultElement)) return;

        const prefersReducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        const targetScrollTop = getBioageResultRevealScrollTop(resultElement);
        const maxScrollTop = Math.max(document.documentElement.scrollHeight, document.body.scrollHeight) - window.innerHeight;
        // A long jump from the form can span several screens at large text sizes.
        const longScroll = Math.abs(targetScrollTop - window.scrollY) > window.innerHeight;
        const instant = prefersReducedMotion || revealOptions.instant || longScroll;
        window.scrollTo({
            top: targetScrollTop,
            behavior: instant ? 'instant' : 'smooth',
        });
        if (instant) state.revealScrollTop = window.scrollY;

        // The loading card can leave too little document below it to reach the
        // target yet. Finish that initial scroll once, when rank loading ends,
        // only if the reader has not moved or interacted in the meantime.
        if (rankPending && targetScrollTop > maxScrollTop + 2) {
            state.rankRevealCleanup?.();
            const expectedScroll = Math.max(0, maxScrollTop);
            const inputEvents = ['pointerdown', 'touchstart', 'wheel', 'keydown'] as const;
            let settleTimer = 0;
            let cancelled = false;
            const cleanup = (): void => {
                cancelled = true;
                window.clearTimeout(settleTimer);
                observer.disconnect();
                inputEvents.forEach(event => window.removeEventListener(event, cleanup));
                state.rankRevealCleanup = null;
            };
            const observer = new MutationObserver(() => {
                if (rankPending.getAttribute('aria-busy') === 'true') return;
                observer.disconnect();
                settleTimer = window.setTimeout(() => {
                    const mayReveal = !cancelled
                        && getShownBioageResultElement() === resultElement
                        && Math.abs(window.scrollY - expectedScroll) <= 2;
                    cleanup();
                    if (!mayReveal) return;
                    revealBioageResult(resultElement, { instant: true });
                }, prefersReducedMotion ? 0 : BIOAGE_RESULT_SCROLL_SETTLE_MS);
            });
            state.rankRevealCleanup = cleanup;
            inputEvents.forEach(event => window.addEventListener(event, cleanup, { passive: true, once: true }));
            observer.observe(rankPending, { attributes: true, attributeFilter: ['aria-busy'] });
        }

        window.setTimeout(
            () => getFlowActionDock()?.refresh?.(),
            prefersReducedMotion ? 0 : BIOAGE_RESULT_SCROLL_SETTLE_MS);
    }

    function clearScheduledBioageResultReveals(): void {
        if (resultRevealFrame) {
            window.cancelAnimationFrame(resultRevealFrame);
            resultRevealFrame = 0;
        }

        pendingResultRevealElement = null;
        pendingResultRevealInstant = false;
    }

    function scheduleBioageResultReveal(
        resultElement: HTMLElement | null,
        revealOptions: BioageResultRevealOptions = {}
    ): void {
        if (!resultElement) return;
        if (isLiveRevealSuppressed()) return;
        pendingResultRevealElement = resultElement;
        pendingResultRevealInstant ||= !!revealOptions.instant;
        if (resultRevealFrame) return;

        resultRevealFrame = window.requestAnimationFrame(() => {
            resultRevealFrame = window.requestAnimationFrame(() => {
                resultRevealFrame = 0;
                const pendingElement = pendingResultRevealElement;
                const pendingInstant = pendingResultRevealInstant;
                pendingResultRevealElement = null;
                pendingResultRevealInstant = false;

                if (!isRenderedElement(pendingElement)) return;
                if (getShownBioageResultElement() !== pendingElement) return;

                revealBioageResult(pendingElement, { instant: pendingInstant });
            });
        });
    }

    function syncBioageResultVisibility(): void {
        document.querySelectorAll<HTMLElement>('#phenoAgeResult, #bortzAgeResult')
            .forEach(candidate => {
                const isShown = candidate.classList.contains('show');
                candidate.toggleAttribute('inert', !isShown);
                if (isShown) candidate.removeAttribute('aria-hidden');
                else {
                    candidate.setAttribute('aria-hidden', 'true');
                    const announcement = candidate.querySelector<HTMLElement>('[data-bioage-result-announcement]');
                    if (announcement) announcement.textContent = '';
                    clearResultScroll(candidate);
                }
            });

        const resultElement = getShownBioageResultElement();
        const hasShownResult = !!resultElement;

        if (hasShownResult && !lastBioageResultShown) {
            scheduleBioageResultReveal(resultElement);
        }

        if (!hasShownResult) {
            clearScheduledBioageResultReveals();
        }

        lastBioageResultShown = hasShownResult;
    }

    function bindBioageResultActions(): void {
        const nextButton = document.getElementById('continueButton');
        if (!nextButton) return;

        const label = nextButton.querySelector('.flow-action__label');
        if (label && !isUpdateMode()) label.textContent = 'Join the leaderboard';

        syncBioageResultActions();
        syncBioageResultVisibility();

        const observer = new MutationObserver(syncBioageResultActions);
        observer.observe(nextButton, {
            attributes: true,
            attributeFilter: ['class']
        });

        const resultObserver = new MutationObserver(syncBioageResultVisibility);
        document.querySelectorAll('#phenoAgeResult, #bortzAgeResult').forEach(resultElement => {
            resultObserver.observe(resultElement, {
                attributes: true,
                attributeFilter: ['class']
            });
        });
    }

    function hideUpdateModeStepNavigation(): void {
        const wizardNav = document.querySelector<HTMLElement>('.lwc-wizard-nav');
        if (wizardNav) wizardNav.hidden = true;
    }

    // ---- Live instrument -------------------------------------------------
    // Refresh the result in place without scrolling away from the field being edited.
    const BIOAGE_LIVE_INPUT_IDLE_MS = 420;
    const BIOAGE_LIVE_COMMIT_IDLE_MS = 90;
    let liveInstrumentOptions: BioageLiveInstrumentOptions | null = null;
    let liveRunActive = false;
    let liveRevealSuppressed = false;
    let liveResultForm = '';
    let liveTimer = 0;
    let liveReadout: HTMLButtonElement | null = null;
    let clockSource: HTMLAnchorElement | null = null;
    let livePartialAge = NaN;
    let liveProgress: HTMLElement | null = null;
    const liveResultValues = new WeakMap<HTMLElement, number>();

    function cancelLiveCalculation(): void {
        if (liveTimer) window.clearTimeout(liveTimer);
        liveTimer = 0;
    }

    function beginCalculation(): void {
        document.querySelector('.bioage-partial-review')?.remove();
        if (!isLiveInstrumentBound()) return;
        cancelLiveCalculation();
        if (!liveRunActive) liveRevealSuppressed = false;
        getLiveResultElement()?.classList.remove('bioage-result--stale');
        const next = document.querySelector<HTMLButtonElement>('#continueButton');
        if (next) next.disabled = true;
    }

    // A handoff must use one validated reading of the current fields, even when
    // invoked before input/change debounce or outside the button's click path.
    function flushLiveInstrument(): boolean {
        if (!isLiveInstrumentBound()) return true;
        cancelLiveCalculation();
        return runLiveInstrument();
    }

    function isLiveInstrumentBound(): boolean {
        return !!liveInstrumentOptions && !isUpdateMode();
    }

    function isLiveRevealSuppressed(): boolean {
        return liveRunActive || liveRevealSuppressed;
    }

    function getLiveResultElement(): HTMLElement | null {
        if (!liveInstrumentOptions) return null;
        return document.getElementById(liveInstrumentOptions.clock === 'pheno' ? 'phenoAgeResult' : 'bortzAgeResult');
    }

    // Match BioageResultCard's limits before offering a link. A finite result
    // can still fall outside the card range. Compare rounded ages in tenths.
    function sharedDrawAge(age: number, gap: number): number | null {
        const tenths = Math.round(Number(age.toFixed(1)) * 10);
        const draw = tenths - Math.round(gap * 10);
        return tenths >= 0 && tenths <= 1500 && Math.abs(gap) <= 100 && draw > 0 && draw <= 1500 ? draw : null;
    }

    // The result's Share carries the result: its clock, its age and the years beside it,
    // as the card shows them. Birth date, draw date and biomarkers stay on the page.
    function syncResultShare(resultElement: HTMLElement, age: number): void {
        const trigger = resultElement.querySelector<HTMLButtonElement>('.bioage-result-share');
        if (!trigger) return;
        const clock: BioageClock = resultElement.id === 'bortzAgeResult' ? 'bortz' : 'pheno';
        const page = `/${clock}-age`;
        const gap = readResultGap(resultElement);
        const draw = gap === null ? null : sharedDrawAge(age, gap);
        const disable = () => {
            trigger.disabled = true;
            trigger.dataset.shareUrl = page;
            delete trigger.dataset.shareImage;
            delete trigger.dataset.shareTitle;
        };
        if (draw === null || gap === null || !Number.isFinite(Number(resultElement.dataset.chronologicalAge))) return disable();
        const query = new URLSearchParams({ age: age.toFixed(1), gap: gap.toFixed(1) });
        const phenoRow = clock === 'bortz' ? document.getElementById('phenoAgeRow') : null;
        const pheno = Number.parseFloat(document.getElementById('phenoAgeValue')?.textContent || '');
        if (phenoRow && phenoRow.style.display !== 'none' && Number.isFinite(pheno)) {
            const delta = (document.getElementById('phenoAgeDelta')?.textContent || '').match(/([↓↑])\s*(\d+(?:\.\d+)?)/);
            const phenoGap = delta ? Number(delta[2]) * (delta[1] === '↓' ? -1 : 1) : 0;
            const phenoDraw = sharedDrawAge(pheno, phenoGap);
            if (phenoDraw === null || Math.abs(phenoDraw - draw) > 1) return disable();
            query.set('pheno', pheno.toFixed(1));
            query.set('phenoGap', phenoGap.toFixed(1));
        }
        const years = resultElement.querySelector<HTMLElement>('[data-bioage-result-difference]')?.textContent?.trim() || 'years';
        setAttributeIfChanged(trigger, 'data-share-url', `${page}?${query}`);
        setAttributeIfChanged(trigger, 'data-share-image', `/og/result/${clock}-age.png?${query}&v=${trigger.dataset['resultVersion']}`);
        setAttributeIfChanged(trigger, 'data-share-title', `${clock === 'pheno' ? 'Pheno Age' : 'Bortz Age'} ${age.toFixed(1)} · ${years}`);
        if (trigger.disabled) trigger.disabled = false;
    }

    function readResultGap(resultElement: HTMLElement): number | null {
        const text = resultElement.querySelector<HTMLElement>('[data-bioage-result-difference]')?.textContent || '';
        const match = text.match(/([+-])\s*(\d+(?:\.\d+)?)/);
        if (!match) return /years/.test(text) ? 0 : null;
        const magnitude = Number(match[2]);
        return match[1] === '-' ? -magnitude : magnitude;
    }

    // Both ages on one scale from birth, as on an athlete's profile: the knob is the
    // biological age, the upright tick the age at the blood draw, and the bar between
    // them the years the result is younger or older. A tick stands every ten years.
    function ensureAgeLane(resultElement: HTMLElement): HTMLElement | null {
        const difference = resultElement.querySelector<HTMLElement>('[data-bioage-result-difference]');
        if (!difference) return null;
        let lane = resultElement.querySelector<HTMLElement>('.bioage-age-lane');
        if (!lane) {
            lane = document.createElement('div');
            lane.className = 'bioage-age-lane';
            lane.setAttribute('aria-hidden', 'true');
            ['bar', 'tick', 'knob'].forEach(part => {
                const piece = document.createElement('span');
                piece.className = `bioage-age-lane__${part}`;
                lane?.appendChild(piece);
            });
            difference.insertAdjacentElement('afterend', lane);
        }
        return lane;
    }

    function ensureLiveReadout(): HTMLButtonElement {
        if (liveReadout) return liveReadout;
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'bioage-live-readout';
        button.hidden = true;
        // A separate link keeps the clock reference usable before a result,
        // without nesting an interactive element in the result button.
        const label = document.createElement('a');
        label.className = 'bioage-live-readout__label';
        label.textContent = `${liveInstrumentOptions?.clock} age`;
        label.href = liveInstrumentOptions?.clock === 'bortz'
            ? 'https://www.nature.com/articles/s42003-023-05456-z'
            : 'https://github.com/nopara73/LongevityWorldCup/blob/master/LongevityWorldCup.Documentation/pheno-age.pdf';
        label.target = '_blank';
        label.rel = 'noopener noreferrer';
        label.setAttribute('aria-label', `Read about ${label.textContent} (opens in a new tab)`);
        clockSource = label;
        const value = document.createElement('span');
        value.className = 'bioage-live-readout__value';
        const way = document.createElement('span');
        way.className = 'bioage-live-readout__way';
        way.setAttribute('aria-hidden', 'true');
        button.append(value, way);
        button.addEventListener('click', () => {
            const resultElement = getShownBioageResultElement();
            if (button.getAttribute('aria-disabled') !== 'true' && resultElement) {
                revealBioageResult(resultElement, { userInitiated: true });
            }
        });
        liveReadout = button;
        return button;
    }

    function syncLiveResultPlace(): void {
        if (liveReadout?.dataset.complete !== 'true') return;
        const result = getShownBioageResultElement();
        const figure = result && getBioageResultValueContainer(result);
        if (!figure) return;
        const rect = figure.getBoundingClientRect();
        const bounds = getBioageResultViewportBounds();
        const middle = rect.top + rect.height / 2;
        setAttributeIfChanged(liveReadout, 'data-result-place',
            middle < bounds.top ? 'above' : middle > bounds.bottom ? 'below' : 'here');
    }

    function syncLiveReadout(): void {
        if (!isLiveInstrumentBound()) return;
        const options = liveInstrumentOptions!;
        const controller = biomarkerEntryControllers.get(options.clock);
        const entryActions = document.getElementById('lwcStepTwoActions');
        const next = document.getElementById('continueButton') as HTMLButtonElement | null;
        const resultActions = next?.closest<HTMLElement>('.flow-action-stack');
        if (!controller || !entryActions || !resultActions || !next) return;
        const resultElement = getShownBioageResultElement();
        const readout = ensureLiveReadout();
        const complete = next.classList.contains('show') && !next.disabled
            && !!resultElement && !resultElement.classList.contains('bioage-result--stale')
            && Number.isFinite(liveResultValues.get(resultElement));
        let age = complete ? liveResultValues.get(resultElement!)! : livePartialAge;
        const gap = resultElement ? readResultGap(resultElement) : null;
        let completed = 0;
        for (const input of controller.inputs) {
            if (isCompleteBiomarkerInput(input)) completed += 1;
            // Never carry a stale reading through the live calculation delay.
            else if (BIOAGE_DIFFERENTIALS.has(input.id) && input.validity.customError) age = NaN;
        }
        const total = controller.inputs.length;
        // Leave a visible hollow cap until every value is ready; the font's
        // ascender space would make a 95% gradient look completely filled.
        const fill = complete ? 100 : completed / total * 80;
        const shouldShow = options.getStep() === 2;
        const parent = next.classList.contains('show') ? resultActions : entryActions;
        if (readout.parentElement !== parent) parent.insertBefore(readout, parent === resultActions ? next : liveProgress);
        if (clockSource) {
            if (clockSource.parentElement !== parent) parent.insertBefore(clockSource, readout);
            if (clockSource.hidden !== !shouldShow) clockSource.hidden = !shouldShow;
        }
        if (readout.hidden !== !shouldShow) readout.hidden = !shouldShow;
        readout.classList.toggle('bioage-live-readout--shown', shouldShow);
        if (readout.inert !== !shouldShow) readout.inert = !shouldShow;
        setAttributeIfChanged(readout, 'tabindex', complete ? '0' : '-1');
        setAttributeIfChanged(readout, 'aria-disabled', String(!complete));
        setAttributeIfChanged(readout, 'data-complete', String(complete));
        readout.style.setProperty('--bioage-number-fill', `${Number.isFinite(age) ? fill : 0}%`);
        const valueText = Number.isFinite(age) ? formatBioageResultVisualValue(age) : '—';
        const valueElement = readout.querySelector<HTMLElement>('.bioage-live-readout__value');
        if (valueElement) setTextIfChanged(valueElement, valueText);
        if (liveProgress) {
            liveProgress.style.setProperty('--bioage-entry-progress', `${completed / total * 100}%`);
            liveProgress.style.setProperty('--bioage-marker-count', String(total));
            const count = liveProgress.querySelector('span');
            if (count) setTextIfChanged(count, `${completed} / ${total}`);
        }
        setAttributeIfChanged(readout, 'data-bioage-gap-tone', gap === null ? 'good' : gap < -2 ? 'excellent' : gap < 0 ? 'good' : 'average');
        setAttributeIfChanged(readout, 'aria-label', complete
            ? `${options.clock} age ${valueText} years. View complete result.`
            : `${options.clock} age ${valueText} years, incomplete. ${completed} of ${total} biomarkers entered. Missing biomarkers use reference values.`);
    }

    function morphUnitSelect(select: HTMLSelectElement): void {
        const group = select.closest<HTMLElement>('.input-group');
        const input = group?.querySelector<HTMLInputElement>('input[type="text"]');
        if (prefersReducedBioageResultMotion() || !group) return;
        const easing = 'cubic-bezier(0.2, 0, 0, 1)';
        select.animate([
            { transform: 'translateY(55%)', opacity: 0 },
            { transform: 'translateY(0)', opacity: 1 }
        ], { duration: 240, easing });
        input?.animate([
            { transform: 'scale(0.96)', opacity: 0.35, filter: 'blur(1.5px)' },
            { transform: 'scale(1)', opacity: 1, filter: 'blur(0)' }
        ], { duration: 280, easing });
        pulseClass(group, 'bioage-unit--morph', 700);
    }

    // Date controls fall back to text in some browsers. Match the native
    // UTC calendar day and reject dates that roll into the following month.
    function readBloodDrawDate(input: HTMLInputElement, reportError = false): Date | null {
        const value = input.value;
        const date = input.valueAsDate ?? new Date(`${value}T00:00:00Z`);
        let error: string;
        if (!value) {
            error = 'Please enter the date when your blood was drawn.';
        } else if (!(date.getUTCFullYear() > 0) || date.toISOString().slice(0, 10) !== value) {
            error = 'Please enter a valid blood draw date (YYYY-MM-DD).';
        } else if (input.max && value > input.max) {
            error = 'Blood draw date cannot be in the future.';
        } else {
            return date;
        }
        if (reportError) showDateError(input, error);
        return null;
    }

    function readBioageDates(form: HTMLFormElement): { birth: Date; draw: Date } | null {
        const year = form.querySelector<HTMLSelectElement>('#dob-year');
        const drawDate = form.querySelector<HTMLInputElement>('#blood-draw-date');
        const month = Number(form.querySelector<HTMLSelectElement>('#dob-month')?.value || 12);
        const day = Number(form.querySelector<HTMLSelectElement>('#dob-day')?.value || 31);
        const birth = new Date(Number(year?.value), month - 1, day);
        const draw = new Date(`${drawDate?.value}T00:00:00`);
        const valid = !!year?.value && year.validity.valid
            && !!drawDate && !!readBloodDrawDate(drawDate)
            && Number.isFinite(birth.getTime()) && Number.isFinite(draw.getTime())
            && birth <= draw;
        return valid ? { birth, draw } : null;
    }

    function hasValidDates(form: HTMLFormElement): boolean {
        return readBioageDates(form) !== null;
    }

    // A date that stops Continue is marked in its own card, the way step 2 marks
    // a biomarker. Where that card is out of sight, the dialog still says it.
    function showDateError(control: HTMLInputElement | HTMLSelectElement, message: string): void {
        const card = control.closest<HTMLElement>('form[data-bioage-dates] #lwc-step-1.lwc-step--active > fieldset');
        const step = card?.parentElement;
        if (!card || !step) {
            void window.customAlert(message).then(() => control.focus());
            return;
        }

        clearDateErrors(step);
        const error = document.createElement('p');
        error.id = `${control.id}-error`;
        error.className = 'bioage-biomarker-error bioage-date-error';
        error.setAttribute('role', 'alert');
        error.textContent = message;
        // Directly after the control, so it stays under it when the strip stacks.
        if (control.parentElement === card) control.after(error);
        else card.append(error);
        card.classList.add('has-date-error');
        control.setAttribute('aria-invalid', 'true');
        control.setAttribute('aria-describedby', error.id);
        control.focus();
        getFlowActionDock()?.ensureClear?.(control, { feedback: error, margin: 16, behavior: 'instant' });
        pulseClass(card, 'bioage-date--nudge', 460);
        step.addEventListener('input', onDateEdit);
        step.addEventListener('change', onDateEdit);
    }

    // A single listener pair even when Continue is pressed repeatedly.
    function onDateEdit(this: HTMLElement): void {
        this.removeEventListener('input', onDateEdit);
        this.removeEventListener('change', onDateEdit);
        clearDateErrors(this);
    }

    function clearDateErrors(step: HTMLElement): void {
        step.querySelectorAll('.bioage-date-error').forEach(error => {
            const control = step.querySelector(`[aria-describedby="${error.id}"]`);
            control?.removeAttribute('aria-invalid');
            control?.removeAttribute('aria-describedby');
            error.closest('fieldset')?.classList.remove('has-date-error');
            error.remove();
        });
    }

    function readChronologicalAge(form: HTMLFormElement): number {
        const dates = readBioageDates(form);
        return dates ? window.calculateAgeAtDate(dates.birth, dates.draw) : NaN;
    }

    function isLivePanelReady(controller: BioageBiomarkerEntryController): boolean {
        return Number.isFinite(readChronologicalAge(controller.form))
            && (controller.clock !== 'bortz' || parseBiomarkerInput(controller.form.querySelector<HTMLInputElement>('#wbc')?.value) > 0)
            && controller.inputs.length > 0
            && controller.inputs.every(isCompleteBiomarkerInput);
    }

    function calculateIncompleteAge(controller: BioageBiomarkerEntryController): number {
        const age = readChronologicalAge(controller.form);
        if (!Number.isFinite(age) || controller.inputs.some(input => input.validity.badInput
            || (input.value.trim() !== '' && !isCompleteBiomarkerInput(input)))) return NaN;
        const wbc = controller.form.querySelector<HTMLInputElement>('#wbc');
        if (controller.clock === 'bortz' && wbc?.value.trim() && parseBiomarkerInput(wbc.value) <= 0) return NaN;
        const api = controller.clock === 'pheno' ? window.PhenoAge : window.BortzAge;
        if (!api) return NaN;
        const markers = api.biomarkers;
        const values = [age, ...markers.slice(1).map(marker => readBiomarkerModelValue(marker.id, controller.clock, true))];
        if (values.some(value => !Number.isFinite(value))) return NaN;
        return 'calculatePhenoAge' in api ? api.calculatePhenoAge(values) : api.calculateBortzAge(values);
    }

    // Include units and dates. A change-only edit can commit more than the
    // focused field, while a normal blur commits values we already calculated.
    function readLiveForm(form: HTMLFormElement): string {
        return JSON.stringify(getDraftControls(form).map(control =>
            control instanceof HTMLSelectElement ? control.selectedIndex :
            control.type === 'checkbox' ? control.checked : control.value));
    }

    function runLiveInstrument(): boolean {
        liveTimer = 0;
        liveResultForm = '';
        const options = liveInstrumentOptions;
        if (!options || isUpdateMode() || options.getStep() !== 2) return false;
        const controller = biomarkerEntryControllers.get(options.clock);
        const resultElement = getLiveResultElement();
        if (!controller || !resultElement) return false;

        if (!isLivePanelReady(controller)) {
            livePartialAge = calculateIncompleteAge(controller);
            resultElement.classList.remove('bioage-result--stale');
            options.hide();
            syncLiveReadout();
            return false;
        }

        livePartialAge = NaN;
        resultElement.classList.remove('bioage-result--stale');
        liveRunActive = true;
        liveRevealSuppressed = true;
        try {
            options.calculate();
        } finally {
            liveRunActive = false;
        }
        liveResultForm = readLiveForm(controller.form);
        const next = document.querySelector<HTMLButtonElement>('#continueButton');
        syncLiveReadout();
        return !!next && next.classList.contains('show') && !next.disabled
            && Number.isFinite(liveResultValues.get(resultElement));
    }

    function scheduleLiveInstrument(commit: boolean): void {
        cancelLiveCalculation();
        clearScheduledBioageResultReveals();
        const next = document.querySelector<HTMLButtonElement>('#continueButton');
        const result = getLiveResultElement();
        if (next && !next.disabled && result) {
            livePartialAge = liveResultValues.get(result) ?? livePartialAge;
            // The visible number can stay in place during the debounce, but
            // neither the sheet nor a late native fallback may share it.
            const share = result.querySelector<HTMLButtonElement>('.bioage-result-share');
            if (share) {
                share.disabled = true;
                if (share.getAttribute('aria-expanded') === 'true' || share.hasAttribute('aria-busy')) window.LwcShare?.close();
            }
        }
        if (next) next.disabled = true;
        if (result?.classList.contains('show')) result.classList.add('bioage-result--stale');
        if (liveInstrumentOptions?.getStep() !== 2) {
            liveInstrumentOptions?.hide();
            syncLiveReadout();
            return;
        }
        syncLiveReadout();
        liveTimer = window.setTimeout(
            () => runLiveInstrument(),
            commit ? BIOAGE_LIVE_COMMIT_IDLE_MS : BIOAGE_LIVE_INPUT_IDLE_MS);
    }

    function bindLiveInstrument(options: BioageLiveInstrumentOptions): void {
        if (isUpdateMode()) return;
        liveInstrumentOptions = options;
        const controller = biomarkerEntryControllers.get(options.clock);
        const resultElement = getLiveResultElement();
        if (!controller || !resultElement) return;

        controller.form.classList.add('bioage-live-instrument');
        document.querySelector<HTMLButtonElement>('.bioage-calculate-button')?.setAttribute('hidden', '');
        const entryActions = document.getElementById('lwcStepTwoActions');
        if (entryActions && document.body.classList.contains('lab-entry')) entryActions.dataset.flowDock = 'always';
        const resultActions = document.getElementById('continueButton')?.closest<HTMLElement>('.flow-action-stack');
        for (const actions of [entryActions, resultActions]) {
            actions?.classList.add('bioage-live-actions');
            const back = actions?.querySelector<HTMLElement>('.back-button');
            if (back) {
                back.setAttribute('aria-label', 'Back');
                actions?.prepend(back);
            }
        }
        liveProgress = document.createElement('div');
        liveProgress.className = 'bioage-live-progress';
        liveProgress.setAttribute('aria-hidden', 'true');
        liveProgress.append(document.createElement('span'));
        entryActions?.append(liveProgress);
        ensureAgeLane(resultElement);
        syncLiveReadout();
        controller.form.addEventListener('input', event => {
            if (event.target instanceof HTMLInputElement || event.target instanceof HTMLSelectElement) scheduleLiveInstrument(false);
        });
        controller.form.addEventListener('change', event => {
            // Blur commits between pointerdown and click. Recheck a changed
            // result synchronously for Join, but leave a current result alone.
            if (event.target instanceof HTMLInputElement && controller.inputs.includes(event.target)
                && document.querySelector('#continueButton.show:enabled')) {
                if (readLiveForm(controller.form) !== liveResultForm) flushLiveInstrument();
                return;
            }
            if (event.target instanceof HTMLSelectElement && /Unit$/.test(event.target.id)) {
                morphUnitSelect(event.target);
            }
            scheduleLiveInstrument(true);
        });
        controller.form.addEventListener('focusout', event => {
            if (liveTimer && event.target instanceof HTMLInputElement) scheduleLiveInstrument(true);
        });
        const otherKey = getBioageDraftKey(otherClock(controller.clock));
        let draftOnHide: string | null | undefined;
        let otherOnHide: string | null | undefined;
        window.addEventListener('pageshow', event => {
            if (event.persisted && draftOnHide !== undefined && controller.draftKey) {
                const previewChanged = otherOnHide !== undefined && getSessionItem(otherKey) !== otherOnHide
                    && !getSessionItem('biomarkerData');
                if (getSessionItem(controller.draftKey) !== draftOnHide || previewChanged) {
                    window.LwcInitialView.reload();
                    return;
                }
                controller.restoring = false;
                draftOnHide = undefined;
                otherOnHide = undefined;
            }
            // Back/Forward can restore controls without input/change events,
            // including after the old submission cleared its saved draft.
            // Wait until native history restoration has finished before reading.
            window.setTimeout(() => {
                if (options.getStep() === 2 && !hasValidDates(controller.form)) {
                    document.getElementById('lwcDot1')?.click();
                }
                refreshAllBiomarkerCompletion();
                scheduleLiveInstrument(true);
            }, 0);
        });
        window.addEventListener('pagehide', event => {
            cancelLiveCalculation();
            // The form saved its last edit before this handler. Only resume
            // writes if the tab still has that draft when we return.
            if (event.persisted && controller.draftKey) {
                draftOnHide = getSessionItem(controller.draftKey);
                if (controller.draftSource === 'preview') otherOnHide = getSessionItem(otherKey);
                controller.restoring = true;
            }
        });
    }

    // When the keyboard displaces the action bar after focus settles, the
    // measurement name can slip behind its section heading.
    window.addEventListener('lwc:flow-dock-change', () => {
        if (!document.documentElement.classList.contains('flow-input-keyboard-open')) return;
        const input = document.activeElement;
        if (input instanceof HTMLInputElement && input.closest('.biomarker-card')) {
            ensureBioageControlVisible(input);
        }
    });

    function isDateControl(input: EventTarget | null): input is HTMLInputElement | HTMLSelectElement {
        return (input instanceof HTMLInputElement || input instanceof HTMLSelectElement)
            && input.matches('#dob-year, #dob-month, #dob-day, #blood-draw-date')
            && !!input.closest('form.bioageform');
    }

    // This module blocks parsing before the form. Capture date focus from the
    // first interactive frame, independently of the later instrument setup.
    document.addEventListener('focus', event => {
        if (isDateControl(event.target)) ensureBioageControlVisible(event.target, true);
    }, true);

    window.LwcBioageFlow = {
        bortzPaymentOffer,
        bindLabAccess,
        beginCalculation,
        flushLiveInstrument,
        bindLiveInstrument,
        isLiveInstrumentBound,
        readBiomarkerModelValue,
        hasPanelPrefill,
        fillPanelFromUrl,
        fillPanelValues,
        readMeasuredPanel,
        showPartialReview,
        readCrpEntry,
        restoreReportedCrp,
        readBloodDrawDate,
        hasValidDates,
        showDateError,
        announceBioageResult,
        syncBioageResult,
        bindBiomarkerComparison,
        clearBioageDraft,
        clearStoredBiomarkerHandoff,
        buildUnitSpecificBiomarkerPlaceholders,
        expandBiomarkerCard,
        getDraftStep,
        getActiveBioageDraftKey,
        readBiomarkerSheet,
        resumeBioageResult,
        prepareProofReturn,
        hasStoredBioageResult,
        shouldReloadBioageUpdate,
        getLatestBiomarkerEntry,
        getLatestBiomarkerValue,
        getBackDestination,
        getBrowserStorageItem,
        getLocalItem,
        getSessionItem,
        hasFiniteBiomarkerValue,
        hideUpdateModeStepNavigation,
        initializeBiomarkerEntry,
        isUpdateMode,
        isValidSelectedAthlete,
        navigateBack,
        prepareInitialView,
        completeInitialView,
        readBiomarkerValue,
        readSelectedAthlete,
        readStoredBiomarkerData,
        redirectMissingSelectedAthlete,
        removeBrowserStorageItem,
        removeLocalItem,
        removeSessionItem,
        resetUpdateModeScroll,
        revealBioageResult,
        setBrowserStorageItem,
        setLocalItem,
        setSubmittedBiomarkerPlaceholders,
        setSessionItem,
        setDraftStep,
        showStep,
        syncBioageResultActions,
        syncBioageResultVisibility,
        syncBiomarkerExamplePlaceholders,
        parseBiomarkerInput,
        toFiniteBiomarkerNumber,
        updateBiomarkerComparison,
        updateBiomarkerExamplePlaceholder,
        updateCalculateButton
    };

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', bindBioageResultActions, { once: true });
    } else {
        bindBioageResultActions();
    }
})();
