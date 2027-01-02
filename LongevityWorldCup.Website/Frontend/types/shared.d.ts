type MentionResolver = (slug: string) => unknown;

interface PhenoBiomarker {
    readonly id: string;
    readonly name: string;
    readonly coeff: number;
    readonly cap?: number;
}

interface PhenoAgeApi {
    readonly biomarkers: readonly PhenoBiomarker[];
    parseInput(value: unknown): number;
    calculateLiverScore(markerValues: readonly number[]): number;
    calculateKidneyScore(markerValues: readonly number[]): number;
    calculateMetabolicScore(markerValues: readonly number[]): number;
    calculateInflammationScore(markerValues: readonly number[]): number;
    calculateImmuneScore(markerValues: readonly number[]): number;
    calculatePhenoAge(markerValues: readonly number[]): number;
    calculateLiverPhenoAgeContributor(markerValues: readonly number[]): number;
    calculateKidneyPhenoAgeContributor(markerValues: readonly number[]): number;
    calculateMetabolicPhenoAgeContributor(markerValues: readonly number[]): number;
    calculateInflammationPhenoAgeContributor(markerValues: readonly number[]): number;
    calculateImmunePhenoAgeContributor(markerValues: readonly number[]): number;
}

type BortzCapMode = "floor" | "ceiling";

interface BortzFeature {
    readonly id: string;
    readonly name: string;
    readonly mean: number;
    readonly baaCoeff: number;
    readonly isLog: boolean;
    readonly cap?: number;
    readonly capMode?: BortzCapMode;
}

interface BortzAgeApi {
    readonly features: readonly BortzFeature[];
    readonly biomarkers: readonly BortzFeature[];
    parseInput(value: unknown): number;
    calculateFeatureContribution(rawValue: number, feature: BortzFeature): number;
    calculateBAA(values: readonly number[] | null | undefined): number;
    calculateBortzAgeFromBAA(chronologicalAgeYears: number, baa: number): number;
    calculateBortzAge(rawValuesInFeatureOrder: readonly number[] | null | undefined): number;
    calculateBortzAge(chronologicalAgeYears: number, rawValuesInFeatureOrder: readonly number[]): number;
}

interface FlagAthlete {
    readonly Flag?: unknown;
    readonly flag?: unknown;
    readonly canonicalFlag?: unknown;
}

interface FlagOption {
    readonly key: string;
    readonly name: string;
    count: number;
}

type FlagRankingRule<A> = [
    metric: (athlete: A) => number,
    eligible: (athlete: A) => boolean,
    compare: (a: A, b: A) => number
];

interface FlagTeam<E extends { athlete: FlagAthlete }> {
    key: string;
    flag: string;
    entries: E[];
    eligibleEntries: E[];
    view: string;
    top: E["athlete"][];
    values: number[];
    score: number;
    rank: number | null;
}

interface LwcFlagsApi {
    buildTeams<E extends { athlete: FlagAthlete }>(entries: E[], view: string, rules: Record<string, FlagRankingRule<E["athlete"]>>): FlagTeam<E>[];
    bindAutocomplete(input: HTMLInputElement, options: FlagAutocompleteOptions): { refresh(): void };
    buildFlagOptions(flags: unknown, athletes: unknown): FlagOption[];
    countFlagUsage(
        athletes: unknown,
        flagAccessor?: (athlete: FlagAthlete) => unknown
    ): FlagOption[];
    getCanonicalFlagName(flag: unknown): string;
    canEnter(flag: string): boolean;
    getFlagFilterKey(flag: unknown): string;
    getFlagHref(flag: unknown): string;
    getFlagIconCode(flag: unknown): string;
    getFlagOtherNames(flag: unknown): readonly FlagOtherName[];
    getFlagRouteSlug(flag: unknown): string;
    matchFlagName(flag: unknown, query: unknown): FlagNameMatch | null;
    matchesFlagOption(option: FlagOption, query: unknown): boolean;
    normalizeFlagKey(flag: unknown): string;
    onFlagNames(listener: () => void): void;
    prepareFlagNames(): Promise<void>;
    renderFlagIcon(flag: unknown, className?: string): string;
    renderFlagTile(flag: unknown): string;
    renderFlagLabel(flag: unknown): string;
    renderFlagOptionLabel(flag: unknown, query?: unknown): string;
}

/** Another name of a flag's country, as the browser writes it in one language. */
interface FlagOtherName {
    readonly name: string;
    readonly key: string;
    readonly lang: string;
}

interface FlagNameMatch {
    readonly exact: boolean;
    readonly alias?: FlagOtherName | undefined;
}

interface FlagAutocompleteOptions {
    getOptions(): readonly FlagOption[];
    limit?: number;
    hideExactMatch?: boolean;
    inline?: boolean;
}

interface CustomEventMarkupOptions {
    mentionResolver?: MentionResolver | undefined;
    mentionRenderer?: ((slug: string, displayText: string) => unknown) | undefined;
    mentionHrefResolver?: ((slug: string) => unknown) | undefined;
    linkTarget?: string | undefined;
    linkRel?: string | undefined;
    keepHyperlinkLabels?: boolean | undefined;
}

interface CustomEventMarkupApi {
    normalizeNewlines(value: unknown): string;
    splitText(text: unknown): { title: string; content: string };
    containsHyperlink(text: unknown): boolean;
    getSingleHyperlink(text: unknown): string;
    renderMarkup(text: unknown, options?: CustomEventMarkupOptions): string;
    renderMarkupWithBreaks(text: unknown, options?: CustomEventMarkupOptions): string;
    renderWebpageMarkup(text: unknown, options?: CustomEventMarkupOptions): string;
    renderWebpageMarkupWithBreaks(text: unknown, options?: CustomEventMarkupOptions): string;
    renderImageMarkup(text: unknown, options?: CustomEventMarkupOptions): string;
    renderImageMarkupWithBreaks(text: unknown, options?: CustomEventMarkupOptions): string;
    toPlainText(text: unknown, options?: CustomEventMarkupOptions): string;
    setMentionResolver(resolver: MentionResolver | null | undefined): void;
}

interface BestLeagueRank {
    readonly rank: number;
    readonly leagueLabel: string;
    readonly leagueType: string;
}

interface RankedAthlete {
    readonly name: string;
    readonly dateOfBirth: string;
    readonly ageReduction?: number | null;
    readonly bortzAgeReduction?: number | null;
    readonly phenoAgeImprovement?: number | null;
    readonly bortzAgeImprovement?: number | null;
    readonly crowdAgeReduction?: number | null;
    readonly crowdCount?: number | null;
}

interface ImageOptimizationOptions {
    readonly contentType?: string;
    readonly quality?: number;
    readonly maxSize?: number;
    readonly targetMaxBytes?: number;
    readonly minQuality?: number;
    readonly minResizeQuality?: number;
    readonly minMaxSize?: number;
}

interface OptimizedImageResult {
    readonly dataUrl: string | null;
    readonly contentType: string | null;
    readonly extension: string | null;
}

interface ApplicationSubmissionReport {
    readonly submissionId: string;
    readonly phase: string;
    readonly pagePath: string;
    readonly submissionKind: string;
    readonly proofCount: number;
    readonly proofDataUrlLengths: number[];
    readonly profilePicDataUrlLength: number | null;
    readonly jsonBodyLength: number | null;
    readonly errorType: string | null;
}

interface PendingApplicationSubmission {
    readonly submissionId: string;
    readonly payloadFingerprint: string;
    readonly submissionKind: string;
    readonly applicantName: string | null;
    readonly accountEmail: string | null;
    readonly createdAt: number;
    readonly entryId: string | null;
}

interface PendingApplicationSubmissionDetails {
    readonly submissionId: string;
    readonly payloadFingerprint: string;
    readonly submissionKind: string;
    readonly applicantName?: string | null;
    readonly accountEmail?: string | null;
}

interface RecoveredApplicationSubmission {
    readonly pending: PendingApplicationSubmission;
    readonly submitResult: Record<string, unknown>;
}

interface ApplicationSubmissionAttempt {
    readonly ok: boolean;
    readonly response: Response | null;
    readonly submitResult: Record<string, unknown> | null;
    readonly recovered: boolean;
}

interface HypotheticalRankOptions {
    readonly containerId: string;
    readonly calculator: string;
    readonly chronologicalAge: number;
    readonly biologicalAge: number;
    readonly birthYear: number;
    readonly birthMonth: number;
    readonly birthDay: number;
}

interface HypotheticalRankNearbyItem {
    readonly rank?: number;
    readonly name?: string;
    readonly category?: string;
    readonly ageDifference?: number;
    readonly isHypothetical?: boolean;
}

interface HypotheticalRankResult {
    readonly rank: number;
    readonly fieldSize: number;
    readonly currentFieldSize?: number;
    readonly category?: string;
    readonly leagueName?: string;
    readonly nearby?: readonly HypotheticalRankNearbyItem[];
}

interface LwcSiteStatisticsMetadata {
    athleteSlug?: string;
    league?: string;
    targetKind?: string;
    eventType?: string;
    highlightSelection?: string;
    primarySlug?: string;
    progressBucket?: string;
    completionSource?: string;
    ageReductionBucket?: string;
    fileCountBucket?: string;
    fileTypeBucket?: string;
    fileSizeBucket?: string;
    sourceControl?: string;
    track?: string;
    identityMode?: string;
    checkinKind?: string;
    clock?: "bortz" | "pheno";
    stageNumber?: string;
}

interface LwcSiteStatisticsTrackOptions {
    flow?: string;
    component?: string;
    step?: string;
    outcome?: string;
    errorCode?: string | null;
    durationMs?: number;
    metadata?: LwcSiteStatisticsMetadata;
}

interface LwcSiteStatisticsApi {
    track(eventName: string | null, options?: LwcSiteStatisticsTrackOptions): void;
    trackGoogleKeyEvent(eventName: "application_submit_succeeded" | "challenge_signup_succeeded"): void;
    amountBucket(raw: unknown): string;
    fileSizeBucket(file: File | null | undefined): string;
    fileTypeBucket(file: File | null | undefined): string;
    countBucket(count: number): string;
}

interface LwcFlowActionDockApi {
    refresh?: (() => void) | undefined;
}

interface AgeVisualizationAthlete {
    readonly bortzRankResult?: { readonly date: string; readonly bio: number } | null;
    readonly bestBiomarkerValues?: readonly number[];
    readonly bestBortzValues?: readonly number[];
    readonly chronoAtLowestPhenoAge?: number;
    readonly chronoAtLowestBortzAge?: number;
    readonly lowestPhenoAge?: number;
    readonly lowestBortzAge?: number;
}

interface AgeVisualizationReading {
    readonly historyIndex?: number;
    readonly date: string;
    readonly bio: number;
    readonly chrono: number;
    readonly values: readonly number[];
}

interface AgeVisualizationHistory {
    readonly pheno: readonly AgeVisualizationReading[];
    readonly bortz: readonly AgeVisualizationReading[];
}

interface RadarData {
    readonly labels: string[];
    readonly values: number[];
    readonly tooltipContributors: string[][];
}

interface RadarCanvasPoint {
    x: number;
    y: number;
    readonly skip: boolean;
    inRange(x: number, y: number): boolean;
}

interface RadarLabelBox {
    readonly left: number;
    readonly top: number;
    readonly right: number;
    readonly bottom: number;
}

interface RadarChartInstance {
    readonly width: number;
    readonly height: number;
    data: {
        labels: string[];
        datasets: Array<{ data: number[] }>;
    };
    readonly scales: { r?: {
        getPointLabelPosition(index: number): RadarLabelBox;
        getPointPositionForValue(index: number, value: number): { x: number; y: number };
    } };
    getDatasetMeta(index: number): { data: RadarCanvasPoint[]; dataset: { points: RadarCanvasPoint[] } };
    getActiveElements(): Array<{ index: number }>;
    setActiveElements(active: Array<{ datasetIndex: number; index: number }>): void;
    readonly tooltip: { setActiveElements(active: Array<{ datasetIndex: number; index: number }>, point: { x: number; y: number }): void };
    draw(): void;
    render(): void;
    stop(): void;
    _radarTooltipContributors?: string[][];
    destroy(): void;
    update(mode?: string): void;
}

interface RadarChartConstructor {
    new (context: CanvasRenderingContext2D, configuration: unknown): RadarChartInstance;
    readonly RadialLinearScale?: new () => {
        readonly drawingArea: number;
        setCenterPoint(left: number, right: number, top: number, bottom: number): void;
    };
    register(component: unknown): void;
}

interface ServerBadge {
    readonly BadgeLabel?: unknown;
    readonly Label?: unknown;
    readonly LeagueCategory?: unknown;
    readonly Category?: unknown;
    readonly LeagueValue?: unknown;
    readonly Value?: unknown;
    readonly Place?: unknown;
    readonly order?: unknown;
}

interface BadgeAthlete extends AgeVisualizationAthlete {
    readonly Badges?: readonly ServerBadge[];
    readonly badges?: readonly ServerBadge[];
    readonly PersonalLink?: unknown;
    readonly personalLink?: unknown;
    readonly Name?: unknown;
    readonly name?: unknown;
    readonly displayName?: unknown;
    readonly AthleteSlug?: unknown;
    readonly athleteSlug?: unknown;
    readonly ProfileImageId?: unknown;
    readonly profileImageId?: unknown;
    readonly Slug?: unknown;
    readonly slug?: unknown;
    readonly DisplayName?: unknown;
    readonly ProUpgradeStoryId?: string;
    readonly ProUpgradeStoryUrl?: string;
    readonly BestBortzValues?: readonly number[];
    readonly BestMarkerValues?: readonly number[];
    readonly ChronoAge?: unknown;
    readonly chronologicalAge?: unknown;
    readonly chronological_age?: unknown;
    readonly crowdAge?: unknown;
    readonly CrowdAge?: unknown;
    readonly CrowdCount?: unknown;
    readonly LowestBortzAge?: unknown;
    readonly LowestPhenoAge?: unknown;
    readonly lowestPhenoAge?: number;
    readonly SubmissionCount?: unknown;
    readonly submissionCount?: unknown;
    readonly crowdCount?: unknown;
    readonly bortzAgeImprovement?: unknown;
    readonly BortzAgeImprovementFromWorst?: unknown;
    readonly phenoAgeImprovement?: unknown;
    readonly PhenoAgeImprovementFromWorst?: unknown;
}

type DiscountComponentKind =
    | "leaderboard"
    | "discountCode"
    | "proUpgradeStory"
    | "personalLink"
    | "perfectGuess"
    | "serverBadge";

interface DiscountComponent {
    readonly label: string;
    readonly percent: number;
    readonly isBadge: boolean;
    readonly kind: DiscountComponentKind;
    readonly code?: string;
    readonly badge?: ServerBadge;
    readonly athlete?: BadgeAthlete | null | undefined;
}

interface DiscountBreakdown {
    readonly basePriceUsd: number;
    readonly components: DiscountComponent[];
    readonly rawDiscount: number;
    readonly totalDiscount: number;
    readonly finalPriceUsd: number;
    readonly finalPriceText: string;
}

interface ProDiscountsApi {
    readonly PERFECT_GUESS_KEY: string;
    setPerfectGuessMarker(): void;
    weightForBadge(badge: ServerBadge): number;
    buildDiscountBreakdown(
        athlete: BadgeAthlete | null | undefined,
        options?: { readonly isOnLeaderboard?: boolean }
    ): DiscountBreakdown;
    createBreakdownText(result: DiscountBreakdown): string;
    createBreakdownHtml(result: DiscountBreakdown): string;
    createPriceHtml(result: DiscountBreakdown): string;
}

interface HTMLElement {
    __hypotheticalRankRequestId?: number;
}

interface GuessMyAgeState {
    value: unknown;
    skipped: boolean;
    first: boolean;
    exact: boolean;
    beatCrowd?: boolean;
}

interface GuessMyAgeStoredEntry {
    readonly athleteSlug: string;
    readonly profileImageId: string | null;
    readonly state: GuessMyAgeState;
}

interface LwcGuessStateApi {
    setAthleteSlugs(slugs: readonly string[]): void;
    shouldSkipAll(): boolean;
    skipAll(): void;
    hasSeenPrompt(): boolean;
    markPromptSeen(): void;
    getAthleteSlug(athleteOrSlug: unknown): string;
    getProfileImageId(athleteOrSlug: unknown): string;
    get(athleteOrSlug: unknown): GuessMyAgeState | null;
    getMany(athletes: readonly unknown[]): (GuessMyAgeState | null)[];
    set(athleteOrSlug: unknown, state: GuessMyAgeState): void;
    ensureSkipped(athleteOrSlug: unknown): GuessMyAgeState | null;
    ensureSkippedMany(athletes: readonly unknown[]): void;
    getAll(): readonly GuessMyAgeStoredEntry[];
}

interface MediaContactLink {
    readonly href: string | null;
    readonly isEmail: boolean;
    readonly hostname: string;
}

interface HighlightsFiguresApi {
    ladder(place: number, start: number | null): string;
    gain(years: number, longest: number): string;
    flag(value: unknown): string;
    watch(rows: Iterable<Element>): void;
}

interface StashedBadge { readonly text: string; readonly html: string; }

interface ApplicationWait {
    waitId: string;
    profileImageId: string | null;
    name: string;
    sentAt: number;
    portrait: string | null;
    flag: string | null;
}

interface ApplicationWaitApi {
    readonly href: string;
    read(): ApplicationWait | null;
    remember(name: string, portrait: string | null, flag: string | null, receipt?: {
        profileImageId?: string; paymentUnavailable?: boolean; contact?: string;
    }): string | null;
    matches(query: string, exact?: boolean): ApplicationWait | null;
    reconcile(athletes: PlayAthlete[]): void;
    takeArrival(name: string): boolean;
}

interface Window {
    formTicket(form: string): Promise<Record<string, string>>;
    PhenoAge?: PhenoAgeApi;
    BortzAge?: BortzAgeApi;
    TryGetExclusiveLeagueFaIcon?: ((league: string) => string) | undefined;
    TryGetDivisionFaIcon?: ((division: string) => string) | undefined;
    TryGetLeagueTrackFaIcon?: ((leagueTrack: string | null | undefined) => string) | undefined;
    TryGetGenerationFaIcon?: ((generation: string) => string) | undefined;
    LwcFlags?: LwcFlagsApi;
    LwcLeaderboardBestRank?: {
        bestRanksBySlug(athletes: readonly object[]): ReadonlyMap<string, BestLeagueRank>;
    };
    highlightsFigures?: HighlightsFiguresApi;
    CustomEventMarkup?: CustomEventMarkupApi;
    __lwcPlayFlowScrollInitialized?: boolean;
    LwcFlowActionDock?: LwcFlowActionDockApi;
    LwcGuessState?: LwcGuessStateApi;
    refreshAthleteAfterStaleGuess?: ((athleteSlug: string) => Promise<boolean>) | undefined;
    parseMediaContact(link: string | null | undefined): MediaContactLink | null;
    normalizeWebUrl(link: string | null | undefined): string | null;
    getIcon(link: string): string;
    slugifyName(name: string, encode?: boolean): string;
    normalizeString?: ((value: string) => string) | undefined;
    /** People whose names nearly match a search that found nobody. `words` are the parts of the name it was read as. */
    findSimilarNames?: ((
        query: string,
        people: readonly { readonly name: string; readonly displayName?: string; readonly matches: (term: string) => boolean }[]
    ) => readonly { readonly index: number; readonly words: readonly string[] }[]) | undefined;
    escapeHTML?: ((value: string | null) => string) | undefined;
    compareAthleteRank(a: RankedAthlete, b: RankedAthlete): number;
    compareAthleteRankPhenoOnly(a: RankedAthlete, b: RankedAthlete): number;
    compareAthleteRankPhenoImprovement(a: RankedAthlete, b: RankedAthlete): number;
    compareAthleteRankBortzImprovement(a: RankedAthlete, b: RankedAthlete): number;
    compareAthleteRankCrowdAge(a: RankedAthlete, b: RankedAthlete): number;
    getGeneration(birthYear: number): string;
    showWithDelay(element: HTMLElement): void;
    biomarkerTestDay(value: unknown): string | null;
    isBortzSeasonDay(day: string | null): boolean;
    calculateAgeAtDate(birthDate: Date, atDate: Date): number;
    calculateCompletedYearsAtDate(birthDate: Date, atDate: Date): number;
    removeAllHighlights(root?: ParentNode): void;
    findHighlightRanges?(text: string, terms: readonly string[]): { start: number; end: number }[];
    highlightText(element: HTMLElement, searchTerms: readonly string[]): void;
    goBackOrHome(): void;
    navigateToFlowDestination(destination: unknown): void;
    optimizeImageClient(
        dataUri: string,
        options?: ImageOptimizationOptions | null
    ): Promise<OptimizedImageResult>;
    PROFILE_IMAGE_OPTIMIZATION_OPTIONS: ImageOptimizationOptions;
    __pendingApplicationSubmissionId?: string;
    __pendingApplicationSubmissionFingerprint?: string;
    createApplicationSubmissionPayloadKey(applicantData: unknown): string;
    createApplicationSubmissionId(payloadFingerprint?: string): string;
    proofRecovery: {
        noteExpiry(id: string): void;
        sweep(store: IDBObjectStore): void;
        read(): string | null;
        track(current: () => string | null): void;
        save(raw: string, probe?: boolean): boolean;
        discard(): void;
    };
    beginApplicationEntry(): boolean;
    rememberPendingApplicationSubmission(details: PendingApplicationSubmissionDetails): void;
    getPendingApplicationSubmission(submissionKind?: string): PendingApplicationSubmission | null;
    clearPendingApplicationSubmission(submissionId?: string): void;
    LwcApplicationWait?: ApplicationWaitApi;
    clearPaymentInvoiceForSubmission(submissionId: string): void;
    tryRecoverPendingApplicationSubmission(submissionKind: string): Promise<RecoveredApplicationSubmission | null>;
    submitApplicationWithRecovery(applicantData: unknown, timeoutMs?: number): Promise<ApplicationSubmissionAttempt>;
    getApplicationCheckoutLink(result: unknown): string | null;
    applicationSubmissionWarning(error: unknown, kind: string, submissionId: string): string;
    APPLICATION_SUBMISSION_TIMEOUT_MS: number;
    APPLICATION_SUBMISSION_REPORT_TIMEOUT_MS: number;
    readApplicationErrorMessage(response: Response | null | undefined): Promise<string>;
    readApplicationError(response: Response | null | undefined): Promise<{ message: string; field: 'profilePic' | null }>;
    isProfileImageDataUrl(value: unknown): value is string;
    focusProfileImageRecovery(control: HTMLElement, feedback: HTMLElement): Promise<void>;
    showUploadProblem(control: HTMLElement, feedback: HTMLElement, message: string, focus?: boolean): void;
    clearUploadProblem(feedback: HTMLElement): void;
    extractApplicationErrorMessage(text: unknown, fallback?: string): string;
    buildApplicationSubmissionReport(
        applicantData: unknown,
        submissionId: string,
        phase: string,
        submissionKind: string,
        error: unknown
    ): ApplicationSubmissionReport;
    sendApplicationSubmissionReport(report: ApplicationSubmissionReport): Promise<void>;
    trySendApplicationSubmissionReport(
        applicantData: unknown,
        submissionId: string,
        phase: string,
        submissionKind: string,
        error: unknown
    ): void;
    __hypotheticalRankRequestSequence?: number;
    LwcSiteStats?: LwcSiteStatisticsApi;
    updateHypotheticalRankResult(options: HypotheticalRankOptions): Promise<void>;
    renderHypotheticalRankResult(container: HTMLElement, result: unknown): void;
    Chart?: RadarChartConstructor;
    generateAgeVisualization?(
        bioAge: number,
        chronoAge: number,
        athleteData: AgeVisualizationAthlete | null | undefined,
        athleteResults: readonly AgeVisualizationAthlete[] | null | undefined,
        history?: AgeVisualizationHistory,
        loadChart?: () => Promise<unknown>,
        initialClock?: 'pheno' | 'bortz'
    ): void;
    generateAgeVisualizationInternal?(
        visualizationContainer: HTMLElement,
        bioAge: number,
        chronoAge: number
    ): void;
    destroyAgeRadarChart?(): void;
    getBestDomainBiomarkerTooltip?(
        badgeLabel: string,
        bestBortzValues: readonly number[] | null | undefined
    ): string | null;
    getResultDomains?(): Array<{ label: string; ids: string[] }>;
    selectAgeRadarReading?(clock: 'pheno' | 'bortz', historyIndex: number): boolean;
    markAgeRadarDomain?(label: string, keyboard: boolean): boolean;
    athleteResultDomains?: {
        has(domain: string): boolean;
        show(domain: string, options?: { keyboard?: boolean }): boolean;
    };
    getActiveProDiscount?: (() => unknown) | undefined;
    proDiscounts: ProDiscountsApi;
    pickIconForServerBadge?(badge: ServerBadge): string;
    pickBackgroundForServerBadge?(badge: ServerBadge): string;
    makeTooltipFromServerBadge?(
        badge: ServerBadge,
        athlete?: BadgeAthlete | null,
        options?: unknown
    ): string;
    pickClickUrl?(badge: ServerBadge, athlete?: BadgeAthlete | null): string | null;
    finalStandingsUrl?(season: unknown, place: unknown): string | null;
    getBadgeFamilyClass?(badge: ServerBadge): string;
    styleWithBadgeVars?(style: string): string;
    __lwcBadgeTipBound?: boolean;
    lwcInitialJump?: AbortSignal;
    lwcReadingState?: {
        restored?: { lwcSeasonLink?:
            | { source: '#athleteHighlights'; href: string; slug: string; top: number }
            | { source: '#modalBadgeStrip' | '.badge-section' | '.pro-discount-badge-slot'; href: string }
        } | null;
    };
    __lwcBadgeLightBound?: boolean;
    getBadgeRarity?(badge: ServerBadge): 'legendary' | 'rare' | '';
    lwcVisibleFrame: () => { top: number; bottom: number };
    lwcPageHeaderInset?: (owner: Element) => number;
    lwcPopupBottom?: (owner: Element) => number;
    lwcFitSheetViewport?: (sheet: HTMLElement) => void;
    lwcObserveVisiblePortion: (targets: Element[], options: { ratio: number; viewportRatio: number; header?: Element | null },
        onVisible: (target: Element) => void) => { disconnect(): void };
    lwcVisibleOption?: (list: HTMLElement, option?: HTMLElement | null) => HTMLElement | null;
    lwcKeepPanelFocusVisible?: (panel: HTMLElement, active?: Element | null) => void;
    lwcKeepPanelWheel?: (event: WheelEvent) => void;
    lwcPopupLeftBeside?: (anchor: DOMRect, width: number, gap: number, margin: number) => number | null;
    LwcBadges?: {
        searchParts(athlete: BadgeAthlete, guess: unknown, exact?: boolean): readonly string[];
        celebrate(scope: Element | null | undefined): void;
        rarity(badge: ServerBadge): 'legendary' | 'rare' | '';
        makeMedal(source: Element, extraClass: string): HTMLElement;
        makeOverflowMedal(entry: StashedBadge, extraClass: string): HTMLElement | null;
        overflowItems(owner: HTMLElement): readonly StashedBadge[] | undefined;
        stashOverflow(owner: HTMLElement, html: string): void;
        openProfileBadgeCard(owner: HTMLElement, badges: readonly StashedBadge[] | undefined): void;
    };
    setBadges(athlete: BadgeAthlete, athleteCell: HTMLElement | null | undefined, guess?: GuessMyAgeState | null): void;
    computeBadges: (...args: unknown[]) => unknown;
    openAthleteModalBySlug?(
        slug: string,
        options: { readonly suppressGuessMyAge: boolean }
    ): boolean;
}

type ResultWaitClock = 'pheno' | 'bortz';

interface ResultWait {
    name: string;
    date: string;
    clocks: ResultWaitClock[];
    sentAt: number;
    receipt: string;
    panels: { keys: string[]; signature: string; prior: number }[];
}

interface Window {
    LwcResultWait?: {
        remember(athlete: { Name: string; Biomarkers?: unknown }, clocks: string[], draws: unknown[],
            submissionId: string, sentAt?: number): void;
        read(): ResultWait[];
        reconcile(athletes: unknown): void;
        menu(): void;
        form(): void;
        profile(): void;
        row(row: HTMLElement): void;
    };
}
