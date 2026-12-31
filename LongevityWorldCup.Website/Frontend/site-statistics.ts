(function () {
    "use strict";

    const trafficOverviewTab = "Traffic Overview";
    const defaultRange = "90d";
    const onboardingDiagnosticsTab = "Onboarding Diagnostics";
    const challengeDiagnosticsTab = "Challenge Diagnostics";
    const sourceQualityTab = "Source Quality";
    const reliabilityDiagnosticsTab = "Reliability Diagnostics";
    const reviewDiagnosticsTab = "Review Queue Diagnostics";
    const publicEventsDiagnosticsTab = "Public Event Diagnostics";
    const trafficOverviewEventLimit = 100;
    const diagnosticEventLimit = 5000;

    type DashboardTab =
        | typeof trafficOverviewTab
        | typeof onboardingDiagnosticsTab
        | typeof challengeDiagnosticsTab
        | typeof sourceQualityTab
        | typeof reliabilityDiagnosticsTab
        | typeof reviewDiagnosticsTab
        | typeof publicEventsDiagnosticsTab;
    type LegacyTab = "Onboarding" | "Challenge" | "Traffic" | "Reliability" | "Review Queue" | "Events";
    type DashboardLoadState = "loading" | "ready" | "unavailable";
    type FunnelFlow = "pheno" | "bortz" | "application" | "challenge";
    type FunnelDefinition = [eventName: string, label: string, follows?: string];
    type OutcomeFilter = string | { key: string; matches: (event: DashboardEvent) => boolean };
    type EventFilter = OutcomeFilter | { eventName: string; frictionStep: string };
    type OutcomeTile = [label: string, filter: OutcomeFilter];

    interface RawDashboardEvent {
        occurredAtUtc: string;
        sessionHash: string;
        actorHash: string | null;
        eventName: string;
        flow: string | null;
        route: string | null;
        component: string | null;
        step: string | null;
        outcome: string | null;
        errorCode: string | null;
        durationMs: number | null;
        deviceClass: string | null;
        browserFamily: string | null;
        referrerDomain: string | null;
        source: string | null;
        landingRoute: string | null;
        firstReferrerDomain: string | null;
        firstSource: string | null;
        firstCampaign: string | null;
        firstUtmSource: string | null;
        firstUtmMedium: string | null;
        firstUtmCampaign: string | null;
        firstUtmTerm: string | null;
        firstUtmContent: string | null;
        aiProvider?: string | null;
        aiAttributionBasis?: string | null;
        metadata: object;
    }

    interface DashboardEvent extends RawDashboardEvent {
        eventName: string;
        sessionHash: string;
        referrerDomain: string;
        source: string;
        landingRoute: string;
        firstReferrerDomain: string;
        firstSource: string;
        firstCampaign: string;
        firstUtmSource: string;
        firstUtmMedium: string;
        firstUtmCampaign: string;
        firstUtmTerm: string;
        firstUtmContent: string;
        metadata: object;
        time: number;
        collapsedCount?: number;
        collapsedFirstTime?: number;
        collapsedLastTime?: number;
        collapsedPageViewPriority?: number;
    }

    interface TrafficTotals {
        sessions: number;
        pageViews: number;
        events: number;
    }

    interface TrafficQuality {
        rawSessions: number;
        cleanSessions: number;
        noisySessions: number;
        topSessionEvents: number;
        topSessionShare: number;
        repeatedPageViewSessions: number;
        pageViewDominantSessions: number;
        noisyPageViews: number;
        noisyPageViewShare: number;
    }

    interface TrafficDailyPoint {
        day: string;
        sessions: number;
        pageViews: number;
        events: number;
        successSessions: number;
        successActions: number;
    }

    interface TrafficOutcomes {
        actions: number;
        sessions: number;
        calculatorResults: number;
        newApplications: number;
        challengeSignups: number;
        resultUploads: number;
        profileEdits: number;
        unknownSubmissions: number;
    }

    interface TrafficPage {
        route: string;
        sessions: number;
        pageViews: number;
    }

    interface TrafficBreakdown {
        label: string;
        sessions: number;
        pageViews: number;
        events: number;
    }

    interface TrafficSummary {
        totals: TrafficTotals;
        previousTotals: TrafficTotals;
        cleanTotals: TrafficTotals;
        quality: TrafficQuality;
        daily: TrafficDailyPoint[];
        topPages: TrafficPage[];
        sources: TrafficBreakdown[];
        referrers: TrafficBreakdown[];
        devices: TrafficBreakdown[];
        browsers: TrafficBreakdown[];
        outcomes: TrafficOutcomes;
    }

    interface RawTrafficSummary {
        totals?: RawTrafficTotals | null;
        previousTotals?: RawTrafficTotals | null;
        cleanTotals?: RawTrafficTotals | null;
        quality?: RawTrafficQuality | null;
        daily?: RawTrafficDailyPoint[] | null;
        topPages?: RawTrafficPage[] | null;
        sources?: RawTrafficBreakdown[] | null;
        referrers?: RawTrafficBreakdown[] | null;
        devices?: RawTrafficBreakdown[] | null;
        browsers?: RawTrafficBreakdown[] | null;
        outcomes?: RawTrafficOutcomes | null;
    }

    interface DashboardFilters {
        range?: string | null;
        flow?: string | null;
        device?: string | null;
        source?: string | null;
        fromUtc?: string | null;
        toUtc?: string | null;
        previousFromUtc?: string | null;
        previousToUtc?: string | null;
        limit?: number | null;
    }

    interface DashboardEventPage {
        hasMore?: boolean;
        nextCursor?: string | null;
    }

    type RawTrafficRecord<T, TextKey extends keyof T = never> =
        { [Key in Exclude<keyof T, TextKey>]?: unknown }
        & { [Key in TextKey]?: string | null };
    type RawTrafficTotals = RawTrafficRecord<TrafficTotals>;
    type RawTrafficOutcomes = RawTrafficRecord<TrafficOutcomes>;
    type RawTrafficQuality = RawTrafficRecord<TrafficQuality>;
    type RawTrafficDailyPoint = RawTrafficRecord<TrafficDailyPoint, "day">;
    type RawTrafficPage = RawTrafficRecord<TrafficPage, "route">;
    type RawTrafficBreakdown = RawTrafficRecord<TrafficBreakdown, "label">;

    interface DashboardPayload {
        canViewEvents?: boolean;
        aiReferrals?: AiReport | null;
        generatedAtUtc?: string | null;
        filters?: DashboardFilters | null;
        events?: RawDashboardEvent[] | null;
        previousEvents?: RawDashboardEvent[] | null;
        eventsPage?: DashboardEventPage | null;
        previousEventsPage?: DashboardEventPage | null;
        trafficSummary?: RawTrafficSummary | null;
    }

    interface AiMetrics {
        key: string;
        label: string;
        visits: number;
        events: number;
        pageViews: number;
        referrerVisits: number;
        campaignVisits: number;
        calculatorUses: number;
        calculatorResults: number;
        applicationStarts: number;
        applications: number;
        applicationEvents: number;
        unknownApplicationSessions: number;
        visitToApplicationRate: number | null;
        startToApplicationRate: number | null;
    }

    interface McpCounts {
        label: string;
        other: number;
        codex: number;
        scanners: number;
        checks: number;
    }

    interface McpUsage {
        trackingSinceUtc: string;
        totals: McpCounts;
        byTool: McpCounts[];
        byDay: McpCounts[];
    }

    interface AiReport {
        mcpUsage?: McpUsage;
        interactionTrackingSinceUtc: string;
        providerOptions: { id: string; name: string }[];
        totals: AiMetrics;
        providers: AiMetrics[];
        landingPages: AiMetrics[];
    }

    interface DashboardEventsPagePayload {
        events?: RawDashboardEvent[] | null;
        page?: DashboardEventPage | null;
    }

    interface DecisionInsight {
        key: string;
        affected: number;
        total?: number;
        title: string;
        flow: string;
        evidence: string;
        hypothesis: string;
        action: string;
        confidence: string;
        severity: string;
        trend: string;
        score: number;
        events: DashboardEvent[];
    }

    interface Investigation {
        insightKey?: string;
        decisionRank?: number;
        heading?: string;
        severity?: string;
        title: string;
        reason: string;
        sessions: number;
        total?: number | undefined;
        events: DashboardEvent[];
    }

    interface SegmentRow {
        dimension: string;
        segment: string;
        sessions: number;
        affected: number;
        frictionRate: string;
        rate: number;
        average: number;
        delta: string;
        confidence: string;
        level: string;
        trend: string;
        score: number;
        events: DashboardEvent[];
        flow: string;
    }

    interface TrendRow {
        label: string;
        rate: number | null;
        previousRate: number | null;
        sessions: number;
        previousSessions: number;
        events: DashboardEvent[];
        higherIsBad?: boolean;
    }

    const decisionEvidence = new Map<string, DecisionAction>();
    let selectedDecision: string | null = null;

    interface DecisionAction {
        label: string;
        events: DashboardEvent[];
    }

    interface BurstGroup {
        key: string;
        count: number;
        first: DashboardEvent;
        last: DashboardEvent;
        firstTime: number;
        lastTime: number;
        sessionHash: string;
        eventName: string;
        flow?: string | null;
        route?: string | null;
        component?: string | null;
        step?: string | null;
        outcome?: string | null;
        errorCode?: string | null;
    }

    interface CollapsedPageViewEvent extends DashboardEvent {
        collapsedCount: number;
        collapsedFirstTime: number;
        collapsedLastTime: number;
        collapsedPageViewPriority: number;
    }

    interface DashboardState {
        aiReferrals: AiReport | null;
        tab: DashboardTab;
        flow: string;
        selectedFlow: string;
        events: DashboardEvent[];
        defaultEvents: DashboardEvent[];
        previousEvents: DashboardEvent[];
        previousDefaultEvents: DashboardEvent[];
        trafficSummary: TrafficSummary;
        filters: DashboardFilters | null;
        eventsPage: DashboardEventPage | null;
        previousEventsPage: DashboardEventPage | null;
        currentWindowComplete: boolean;
        previousWindowComplete: boolean;
        diagnosticWindowsLoaded: boolean;
        generatedAtUtc: string | null;
        selectedFilter: EventFilter | null;
        selectedSession: string | null;
        selectedLabel: string;
    }

    const tabs: DashboardTab[] = [
        trafficOverviewTab,
        onboardingDiagnosticsTab,
        challengeDiagnosticsTab,
        sourceQualityTab,
        reliabilityDiagnosticsTab,
        reviewDiagnosticsTab,
        publicEventsDiagnosticsTab
    ];
    const legacyTabs: Record<LegacyTab, DashboardTab> = {
        "Onboarding": onboardingDiagnosticsTab,
        "Challenge": challengeDiagnosticsTab,
        "Traffic": sourceQualityTab,
        "Reliability": reliabilityDiagnosticsTab,
        "Review Queue": reviewDiagnosticsTab,
        "Events": publicEventsDiagnosticsTab
    };
    const state: DashboardState = {
        aiReferrals: null,
        tab: trafficOverviewTab,
        flow: "all",
        selectedFlow: "pheno",
        events: [],
        defaultEvents: [],
        previousEvents: [],
        previousDefaultEvents: [],
        trafficSummary: emptyTrafficSummary(),
        filters: null,
        eventsPage: null,
        previousEventsPage: null,
        currentWindowComplete: false,
        previousWindowComplete: false,
        diagnosticWindowsLoaded: false,
        generatedAtUtc: null,
        selectedFilter: null,
        selectedSession: null,
        selectedLabel: "all events"
    };
    let activeLoad: AbortController | undefined;
    let statusVersion = 0;
    let dashboardLoadState: DashboardLoadState = "loading";
    let canViewEvents = false;
    let trafficChartObserver: ResizeObserver | null = null;
    let disposeTrafficCrosshair: (() => void) | undefined;
    let selectedTrafficDay: string | null = null;

    // The funnel lists optional actions and failures too. Only compare a step
    // with a named predecessor when its absence can indicate a drop-off.
    function calculatorFunnel(selectionLabel: string): FunnelDefinition[] {
        return [
            ["onboarding_entry_viewed", "Join page viewed"],
            ["onboarding_clock_selected", selectionLabel],
            ["onboarding_biomarker_requirements_opened", "Biomarkers inspected"],
            ["onboarding_page_viewed", "Page viewed", "onboarding_clock_selected"],
            ["calculator_form_visible", "Form visible", "onboarding_page_viewed"],
            ["calculator_started", "Calculator started", "calculator_form_visible"],
            ["calculator_field_touched", "First field touched"],
            ["calculator_field_completed", "Field completed", "calculator_field_touched"],
            ["calculator_required_progress_changed", "Required progress"],
            ["calculator_all_required_fields_completed", "All fields completed", "calculator_required_progress_changed"],
            ["calculator_validation_failed", "Validation failed"],
            ["calculator_result_generated", "Result generated", "calculator_started"],
            ["rank_preview_requested", "Rank preview requested"],
            ["rank_preview_rendered", "Rank preview rendered", "rank_preview_requested"],
            ["calculator_continue_clicked", "Continue clicked"],
            ["payment_offer_stored", "Payment offer stored"],
            ["biomarker_handoff_stored", "Biomarker handoff stored"],
            ["proof_flow_opened", "Proof/profile opened"]
        ];
    }

    const funnelDefs: Record<FunnelFlow, FunnelDefinition[]> = {
        pheno: calculatorFunnel("Amateur selected"),
        bortz: calculatorFunnel("Pro selected"),
        application: [
            ["proof_flow_opened", "Application/proof opened"],
            ["biomarker_handoff_found", "Handoff found"],
            ["proof_flow_missing_handoff", "Missing handoff"],
            ["application_stage_reached", "Application stage reached"],
            ["profile_picture_started", "Profile picture started"],
            ["proof_upload_clicked", "Proof upload clicked"],
            ["proof_camera_clicked", "Proof camera clicked"],
            ["proof_files_selected", "Proof files selected"],
            ["proof_file_rejected", "Proof file rejected"],
            ["proof_processing_succeeded", "Proof processed"],
            ["proof_processing_failed", "Proof processing failed"],
            ["application_submit_clicked", "Submit clicked"],
            ["application_submit_succeeded", "Submit accepted", "application_submit_clicked"],
            ["application_submit_failed", "Submit failed"],
            ["payment_unavailable", "Payment unavailable"],
            ["checkout_redirect_started", "Checkout redirect"],
            ["application_review_opened", "Review opened"],
            ["application_review_context_found", "Review context found"],
            ["application_review_context_missing", "Review context missing"],
            ["payment_status_checked", "Payment status checked"],
            ["payment_status_failed", "Payment status failed"]
        ],
        challenge: [
            ["challenge_page_viewed", "Challenge viewed"],
            ["challenge_public_state_loaded", "Public state loaded"],
            ["challenge_signup_tab_opened", "Signup tab opened"],
            ["challenge_signup_started", "Signup started"],
            ["challenge_email_validation_failed", "Email validation failed"],
            ["challenge_identity_selected", "Identity selected"],
            ["challenge_athlete_search_started", "Athlete search started"],
            ["challenge_athlete_search_result_selected", "Athlete selected"],
            ["challenge_timezone_picker_opened", "Timezone opened"],
            ["challenge_timezone_selected", "Timezone selected"],
            ["challenge_signup_submitted", "Signup submitted", "challenge_signup_started"],
            ["challenge_signup_succeeded", "Signup accepted", "challenge_signup_submitted"],
            ["challenge_signup_failed", "Signup failed"],
            ["challenge_confirmation_link_opened", "Confirmation opened"],
            ["challenge_participant_page_opened", "Participant page opened"],
            ["challenge_participant_state_loaded", "Participant state loaded", "challenge_participant_page_opened"],
            ["challenge_practice_checkin_started", "Practice started"],
            ["challenge_practice_checkin_submitted", "Practice submitted", "challenge_practice_checkin_started"],
            ["challenge_scored_checkin_started", "Scored check-in started"],
            ["challenge_scored_checkin_submitted", "Scored check-in submitted", "challenge_scored_checkin_started"],
            ["challenge_stop_email_clicked", "Stop emails clicked"]
        ]
    };

    const outcomeTiles: OutcomeTile[] = [
        ["Page views", { key: "page-views", matches: isPageViewEvent }],
        ["Calculator starts", "calculator_started"],
        ["Calculator results", "calculator_result_generated"],
        ["Rank previews", "rank_preview_rendered"],
        ["Application/proof views", "proof_flow_opened"],
        ["Submissions accepted", "application_submit_succeeded"],
        ["Challenge signups", "challenge_signup_succeeded"],
        ["Practice check-ins", "challenge_practice_checkin_submitted"],
        ["First scored", "challenge_scored_checkin_submitted"],
        ["Pending review", "application_review_opened"],
        ["Friction", { key: "friction", matches: isFrictionEvent }],
        ["Error rate", { key: "error-rate", matches: isFrictionEvent }]
    ];

    document.addEventListener("DOMContentLoaded", () => window.LwcInitialView.run(init));

    function isLegacyTab(value: string): value is LegacyTab {
        return Object.prototype.hasOwnProperty.call(legacyTabs, value);
    }

    function isDashboardTab(value: string): value is DashboardTab {
        return tabs.some(tab => tab === value);
    }

    function isFunnelFlow(value: string): value is FunnelFlow {
        return value === "pheno" || value === "bortz" || value === "application" || value === "challenge";
    }

    function funnelDefinitionsFor(value: string): FunnelDefinition[] {
        return isFunnelFlow(value) ? funnelDefs[value] : funnelDefs.pheno;
    }

    function errorMessage(error: unknown): string {
        if (typeof error !== "object" || error === null || !("message" in error)) return "unknown error";
        return typeof error.message === "string" && error.message ? error.message : "unknown error";
    }

    function init(): void {
        wireControls();
        wireOperatorAccess();
        readUrlState();
        wireFeel();
        renderTabs();
        window.LwcInitialView.complete();
        loadDashboard();
    }

    function wireOperatorAccess(): void {
        const dialog = el("statsLogin") as HTMLDialogElement;
        const form = el("statsLoginForm") as HTMLFormElement;
        const secret = el("statsSecret") as HTMLInputElement;
        const submit = form.querySelector<HTMLButtonElement>('button[type="submit"]')!;
        const error = el("statsLoginError");
        const endpoint = "/api/internal-tools/session";
        let designer = window.location.hash === "#designer";
        let enroll = window.location.hash === "#passkey";
        let pending = "";
        let retryAt = 0;
        const code = el("statsCode") as HTMLInputElement;
        const recover = el("statsRecover") as HTMLButtonElement;
        const download = el("statsCodes") as HTMLAnchorElement;
        function showCode(visible: boolean): void {
            code.hidden = code.disabled = !visible;
            code.required = visible;
            code.placeholder = pending ? "First recovery code" : enroll ? "Setup or recovery code" : "Recovery code";
            recover.hidden = visible || enroll;
        }
        function clearPending(): void {
            if (download.href) URL.revokeObjectURL(download.href);
            download.removeAttribute("href");
            el("statsSaveCodes").hidden = true;
            secret.hidden = secret.disabled = false;
            pending = "";
            form.reset();
            showCode(enroll);
            submit.textContent = enroll ? "Create passkey" : "Unlock";
        }
        recover.addEventListener("click", () => { showCode(true); code.focus(); });
        function showLogin(): void {
            clearPending();
            error.hidden = true;
            el("statsLoginTitle").textContent = enroll ? "Set up a passkey" :
                designer ? "Unlock Social Post Manager" : "Unlock diagnostics";
            dialog.showModal();
        }
        if (designer || enroll) showLogin();
        dialog.addEventListener("close", () => {
            if (designer || enroll) history.replaceState(history.state, "", location.pathname + location.search);
            designer = enroll = false;
            clearPending();
        });
        el("statsCancel").addEventListener("click", () => dialog.close());
        dialog.addEventListener("cancel", event => { if (submit.disabled) event.preventDefault(); });
        el("statsAccess").addEventListener("click", async () => {
            if (!canViewEvents) return showLogin();
            try {
                const response = await fetch(endpoint, { method: "DELETE", redirect: "error" });
                if (!response.ok) throw new Error();
                location.reload();
            } catch { setStatus("Could not sign out. Try again.", true); }
        });
        async function send(path: string, body: object): Promise<Response> {
            const response = await fetch(endpoint + path, {
                method: "POST", headers: { "Content-Type": "application/json" }, redirect: "error",
                body: JSON.stringify(body)
            });
            if (response.status === 429 || response.status === 401 && response.headers.has("Retry-After")) {
                const wait = Math.min(3600, Number(response.headers.get("Retry-After")) || 60);
                retryAt = Date.now() + wait * 1000;
                window.setTimeout(() => { submit.disabled = false; }, wait * 1000);
                throw new Error("cooldown");
            }
            if (!response.ok) throw new Error("denied");
            return response;
        }
        async function credential(options: string, create: boolean): Promise<string> {
            const data = JSON.parse(options);
            const key = create
                ? await navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(data) })
                : await navigator.credentials.get({ publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(data) });
            if (!(key instanceof PublicKeyCredential)) throw new Error();
            return JSON.stringify(key.toJSON());
        }
        form.addEventListener("submit", async event => {
            event.preventDefault();
            if (submit.disabled) return;
            const cancel = el("statsCancel") as HTMLButtonElement;
            submit.disabled = cancel.disabled = recover.disabled = true;
            error.hidden = true;
            try {
                const login = { secret: secret.value, recoveryCode: code.disabled ? null : code.value.trim() };
                if (enroll && !pending) {
                    const setup = await (await send("/enroll", login)).json();
                    const credentialJson = await credential(setup.options, true);
                    const result = await (await send("/register", { credentialJson })).json();
                    pending = result.options;
                    form.reset();
                    secret.hidden = secret.disabled = true;
                    download.href = URL.createObjectURL(new Blob([result.codes.join("\n") + "\n"], { type: "text/plain" }));
                    el("statsSaveCodes").hidden = false;
                    showCode(true);
                    submit.textContent = "Activate";
                    download.focus();
                    return;
                }
                const response = pending ? null : await send("", login);
                if (!response || response.status === 202) {
                    const options = pending || (await response!.json()).options;
                    const credentialJson = await credential(options, false);
                    await send("/verify", { credentialJson, secret: secret.value, code: code.value.trim() });
                } else if (response.status !== 204) throw new Error();
                clearPending();
                if (designer) location.replace("/internal/custom-event-designer.html");
                else if (enroll) location.replace(location.pathname + location.search);
                else location.reload();
                return;
            } catch (failure) {
                if (retryAt > Date.now()) error.textContent = "Please wait before trying again.";
                else if (failure instanceof Error && failure.message === "denied") {
                    if (pending) clearPending();
                    error.textContent = code.disabled ? "Check the designer secret." : "Check the secret and code. Try again.";
                } else error.textContent = "Could not sign in. Try again.";
            } finally {
                submit.disabled = retryAt > Date.now();
                cancel.disabled = recover.disabled = false;
            }
            error.hidden = false;
            (secret.disabled ? code : secret).select();
        });
        window.addEventListener("pageshow", event => { if (event.persisted) location.reload(); });
    }

    function setEventAccess(allowed: boolean): void {
        canViewEvents = allowed;
        el("statsTabs").hidden = !allowed;
        el("statsExport").hidden = !allowed;
        const access = el("statsAccess");
        access.title = allowed ? "Sign out of diagnostics" : "Unlock diagnostics";
        access.setAttribute("aria-label", access.title);
        access.querySelector("path")!.setAttribute("d", allowed ? "M8 10V7a4 4 0 0 1 8 0" : "M8 10V7a4 4 0 0 1 8 0v3");
        if (!allowed) {
            state.tab = trafficOverviewTab;
            state.selectedSession = null;
            state.selectedFilter = null;
            selectedDecision = null;
        }
    }

    function wireControls(): void {
        for (const id of ["statsRange", "statsFlow", "statsDevice", "statsSource"] as const) {
            el(id).addEventListener("change", () => {
                if (id === "statsFlow") state.flow = el(id).value;
                markActiveFilters();
                updateUrl();
                loadDashboard();
            });
        }
        el("statsReset").addEventListener("click", () => {
            el("statsRange").value = defaultRange;
            el("statsFlow").value = "all";
            el("statsDevice").value = "all";
            el("statsSource").value = "all";
            selectedDecision = null;
            state.selectedLabel = "all events";
            state.tab = trafficOverviewTab;
            state.flow = "all";
            state.selectedFlow = "pheno";
            state.selectedFilter = null;
            state.selectedSession = null;
            updateUrl();
            loadDashboard();
        });
        el("aiReferralReport").addEventListener("click", event => {
            const provider = event.target instanceof Element ? event.target.closest<HTMLButtonElement>("[data-ai-source]")?.dataset.aiSource : null;
            if (!provider) return;
            el("statsSource").value = "ai:" + provider;
            updateUrl();
            loadDashboard();
        });
        el("statsExport").addEventListener("click", exportCsv);
        el("resetDrilldown").addEventListener("click", () => selectDrilldown(null, "all events"));
        el("copyLink").addEventListener("click", copyLink);
    }

    function readUrlState(): void {
        const params = new URLSearchParams(window.location.search);
        const requestedTab = params.get("tab");
        if (requestedTab && isLegacyTab(requestedTab)) state.tab = legacyTabs[requestedTab];
        else if (requestedTab && isDashboardTab(requestedTab)) state.tab = requestedTab;
        const selectedFlow = params.get("selectedFlow");
        if (selectedFlow && isFunnelFlow(selectedFlow)) state.selectedFlow = selectedFlow;
        for (const [id, key] of [["statsRange", "range"], ["statsFlow", "flow"], ["statsDevice", "device"], ["statsSource", "source"]] as const) {
            const value = params.get(key);
            if (id === "statsSource" && value && /^ai:[a-z]+$/.test(value)) {
                const option = new Option(value.slice(3), value);
                option.dataset.aiProvider = "true";
                el(id).add(option);
            }
            if (value && Array.from(el(id).options).some(option => option.value === value)) el(id).value = value;
        }
        state.flow = el("statsFlow").value;
        const eventName = params.get("event");
        const frictionStep = params.get("frictionStep");
        const metric = params.get("metric");
        const tile = outcomeTiles.find(([, filter]) => eventName
            ? filter === eventName
            : typeof filter !== "string" && filter.key === metric);
        state.selectedFilter = eventName && frictionStep ? { eventName, frictionStep } : tile?.[1] ?? eventName;
        if (state.tab !== trafficOverviewTab && !state.selectedFilter) selectedDecision = params.get("decision");
        state.selectedSession = params.get("session");
        if (eventName && frictionStep) state.selectedLabel = frictionStep;
        else if (tile) state.selectedLabel = tile[0];
        else if (eventName) state.selectedLabel = primaryFunnelDefinitions().find(([name]) => name === eventName)?.[1] ?? eventName;
    }

    function selectedFrictionGroup() {
        const filter = state.selectedFilter;
        return filter && typeof filter !== "string" && "frictionStep" in filter ? filter : null;
    }

    function updateUrl(): void {
        const url = new URL(window.location.href);
        const filter = state.selectedFilter;
        const group = selectedFrictionGroup();
        const values: [key: string, value: string, defaultValue: string][] = [
            ["tab", state.tab, trafficOverviewTab],
            ["range", el("statsRange").value, defaultRange],
            ["flow", el("statsFlow").value, "all"],
            ["device", el("statsDevice").value, "all"],
            ["source", el("statsSource").value, "all"],
            ["selectedFlow", state.selectedFlow, "pheno"],
            ["event", typeof filter === "string" ? filter : group?.eventName ?? "", ""],
            ["frictionStep", group?.frictionStep ?? "", ""],
            ["metric", filter && typeof filter !== "string" && "key" in filter ? filter.key : "", ""],
            ["decision", selectedDecision ?? "", ""],
            ["session", state.selectedSession || "", ""]
        ];
        values.forEach(([key, value, defaultValue]) => {
            if (value === defaultValue) url.searchParams.delete(key);
            else url.searchParams.set(key, value);
        });
        const target = `${url.pathname}${url.search}${url.hash}`;
        if (target !== `${window.location.pathname}${window.location.search}${window.location.hash}`)
            history.replaceState(history.state, "", target);
    }

    // Reports and exports share a single dashboard. Stop the previous read
    // so a stale window does not hold up the next query on the server.
    function beginLoad(): AbortController {
        activeLoad?.abort();
        activeLoad = new AbortController();
        return activeLoad;
    }

    async function readDashboardJson<T>(url: string, signal: AbortSignal): Promise<T> {
        const response = await fetch(url, { headers: { "Accept": "application/json" }, signal });
        signal.throwIfAborted();
        if (!response.ok) throw new Error(`HTTP ${response.status}`);
        return await response.json() as T;
    }

    async function loadDashboard(): Promise<void> {
        const load = beginLoad();
        const loadCompleteDiagnostics = state.tab !== trafficOverviewTab;
        // Switching back to diagnostics mid-refresh must not reuse the
        // previous filters' complete windows for a sampled overview.
        if (!loadCompleteDiagnostics) state.diagnosticWindowsLoaded = false;
        setDashboardLoadState("loading");
        setStatus("Loading redacted analytics...");
        const params = new URLSearchParams({
            range: el("statsRange").value,
            flow: el("statsFlow").value,
            device: el("statsDevice").value,
            source: el("statsSource").value,
            limit: String(loadCompleteDiagnostics ? diagnosticEventLimit : trafficOverviewEventLimit)
        });

        try {
            const payload = await readDashboardJson<DashboardPayload>(`/api/site-statistics/dashboard?${params.toString()}`, load.signal);
            if (load.signal.aborted) return;

            const allowed = payload.canViewEvents ?? Array.isArray(payload.events);
            const filters = payload.filters || null;
            const initialEvents = Array.isArray(payload.events) ? payload.events.map(normalizeEvent) : [];
            const initialPreviousEvents = Array.isArray(payload.previousEvents) ? payload.previousEvents.map(normalizeEvent) : [];
            let events = initialEvents;
            let previousEvents = initialPreviousEvents;

            if (allowed && loadCompleteDiagnostics) {
                setStatus(`Loading the complete ${selectedRangeLabel()} diagnostic windows...`);
                [events, previousEvents] = await Promise.all([
                    loadCompleteEventWindow(initialEvents, payload.eventsPage, filters, false, load.signal),
                    loadCompleteEventWindow(initialPreviousEvents, payload.previousEventsPage, filters, true, load.signal)
                ]);
                if (load.signal.aborted) return;
            }

            await travel(() => {
                // A view transition paints asynchronously. A newer filter request
                // must keep its loading state until its own response is painted.
                if (load.signal.aborted) return;
                const morph = captureMorph();
                setEventAccess(allowed);
                state.events = events;
                state.previousEvents = previousEvents;
                state.trafficSummary = normalizeTrafficSummary(payload.trafficSummary);
                state.aiReferrals = payload.aiReferrals || null;
                updateAiProviderOptions();
                state.filters = filters;
                state.eventsPage = payload.eventsPage || null;
                state.previousEventsPage = payload.previousEventsPage || null;
                state.currentWindowComplete = loadCompleteDiagnostics || !hasMoreEvents(payload.eventsPage);
                state.previousWindowComplete = loadCompleteDiagnostics || !hasMoreEvents(payload.previousEventsPage);
                state.diagnosticWindowsLoaded = allowed && loadCompleteDiagnostics;
                state.generatedAtUtc = payload.generatedAtUtc || null;
                state.defaultEvents = collapseRepeatedPageViewBursts(state.events);
                state.previousDefaultEvents = collapseRepeatedPageViewBursts(state.previousEvents);
                setDashboardLoadState("ready");
                renderLoadedStatus();
                renderAll();
                playMorph(morph);
            });
        } catch (error) {
            if (load.signal.aborted) return;
            // The other diagnostic window may still be paging after one failed.
            load.abort();
            state.events = [];
            state.defaultEvents = [];
            state.previousEvents = [];
            state.previousDefaultEvents = [];
            state.trafficSummary = emptyTrafficSummary();
            state.aiReferrals = null;
            state.filters = null;
            state.eventsPage = null;
            state.previousEventsPage = null;
            state.currentWindowComplete = false;
            state.previousWindowComplete = false;
            state.diagnosticWindowsLoaded = false;
            state.generatedAtUtc = null;
            setDashboardLoadState("unavailable");
            setStatus(`Dashboard data could not be loaded: ${errorMessage(error)}.`, true);
            renderAll();
        }
    }

    async function loadCompleteEventWindow(
        initialEvents: DashboardEvent[],
        initialPage: DashboardEventPage | null | undefined,
        filters: DashboardFilters | null,
        previous: boolean,
        signal: AbortSignal): Promise<DashboardEvent[]> {
        if (!hasMoreEvents(initialPage)) return initialEvents;
        const events = initialEvents.slice();
        const requested = new Set<string>();
        let page = initialPage || null;
        let cursor = page && page.nextCursor;
        while (hasMoreEvents(page)) {
            if (!filters || !cursor)
                throw new Error("The dashboard returned an incomplete event window without a continuation cursor.");

            requested.add(cursor);
            const fromUtc = previous ? filters.previousFromUtc : filters.fromUtc;
            const toUtc = previous ? filters.previousToUtc : filters.toUtc;
            if (!fromUtc || !toUtc)
                throw new Error("The dashboard returned an incomplete event window without stable boundaries.");

            const params = new URLSearchParams({
                fromUtc,
                toUtc,
                flow: filters.flow || "all",
                device: filters.device || "all",
                source: filters.source || "all",
                limit: String(diagnosticEventLimit),
                cursor
            });
            const payload = await readDashboardJson<DashboardEventsPagePayload>(`/api/site-statistics/dashboard/events?${params.toString()}`, signal);
            signal.throwIfAborted();

            const nextEvents = Array.isArray(payload.events) ? payload.events.map(normalizeEvent) : [];
            events.push(...nextEvents);
            page = payload.page || null;
            const nextCursor = page && page.nextCursor;
            if (hasMoreEvents(page) && (!nextEvents.length || !nextCursor || requested.has(nextCursor)))
                throw new Error("Dashboard event pagination did not advance.");
            cursor = nextCursor;
        }

        return events;
    }

    function hasMoreEvents(page: DashboardEventPage | null | undefined): boolean {
        return Boolean(page && page.hasMore);
    }

    function renderLoadedStatus(): void {
        if (dashboardLoadState !== "ready") return;
        setStatus(state.tab !== trafficOverviewTab
            ? `Complete ${selectedRangeLabel()} diagnostic windows loaded: ${formatNumber(state.events.length)} current and ${formatNumber(state.previousEvents.length)} previous redacted events. Generated ${formatTime(state.generatedAtUtc)}.`
            : `Updated ${formatTime(state.generatedAtUtc)}`);
    }

    function setDashboardLoadState(loadState: DashboardLoadState): void {
        // A transition can defer its paint beyond the fetch. Keep it
        // cancellable until that paint actually settles the dashboard.
        if (loadState !== "loading") activeLoad = undefined;
        dashboardLoadState = loadState;
        (el("statsExport") as HTMLButtonElement).disabled = !canViewEvents || loadState !== "ready";
        document.querySelector(".stats-page")?.setAttribute("aria-busy", String(loadState === "loading"));
    }

    function needsDiagnosticEventReload(): boolean {
        return state.tab !== trafficOverviewTab && !state.diagnosticWindowsLoaded;
    }

    function renderAll(): void {
        markActiveFilters();
        renderTabs();
        renderPageMode();
        renderTrafficOverview();
        decisionEvidence.clear();
        if (state.tab === trafficOverviewTab) {
            // Drop the previous drilldown and its event handlers. Rebuild the
            // diagnostic panels only when the reader opens them again.
            updateContent(el("eventSamples"), "");
            updateContent(el("sessionTimeline"), "");
            if (state.selectedSession) releaseMissingSession(selectedEvents());
            updateUrl();
            return;
        }
        renderDataQuality();
        renderDecisionLayer();
        renderOutcomeStrip();
        renderPrimaryPanel();
        renderFriction();
        renderDetailSections();
        renderDrilldown();
    }

    function renderPageMode(): void {
        const traffic = state.tab === trafficOverviewTab;
        document.body.classList.toggle("stats-diagnostic-mode", !traffic);
        el("trafficOverview").hidden = !traffic;
        el("aiReferralReport").hidden = canViewEvents && state.tab !== sourceQualityTab;
        renderAiReferrals();
        for (const id of ["dataQualityStrip", "decisionGrid", "decisionSupportGrid", "outcomeStrip", "drilldownPanel", "statsMainGrid", "detailSections"]) {
            el(id).hidden = traffic;
        }
    }

    function updateAiProviderOptions(): void {
        const select = el("statsSource");
        const selected = select.value;
        const providers = state.aiReferrals?.providerOptions || [];
        const existing = Array.from(select.querySelectorAll<HTMLOptionElement>("[data-ai-provider]"));
        if (existing.length === providers.length && providers.every((provider, index) => {
            const option = existing[index];
            return option?.value === "ai:" + provider.id && option.text === "AI · " + provider.name;
        })) return;
        existing.forEach(option => option.remove());
        providers.forEach(provider => {
            const option = new Option(`AI · ${provider.name}`, `ai:${provider.id}`);
            option.dataset.aiProvider = "true";
            select.add(option);
        });
        select.value = selected;
    }

    function mcpReport(usage?: McpUsage): string {
        const source = state.filters?.source || "all";
        if (!usage || !["all", "ai", "ai:mcp"].includes(source)) return "";
        const { other, codex, scanners, checks } = usage.totals;
        const calls = other + codex + scanners + checks;
        const breakdown = (heading: string, rows: McpCounts[]): string => `
            <div class="mcp-table" role="region" aria-label="${heading}" tabindex="0">
                <table class="stats-table"><thead><tr><th>${heading}</th><th>Other</th><th>Codex</th><th>Scans</th><th>Checks</th></tr></thead>
                <tbody>${rows.map(row => `<tr><td>${esc(row.label)}</td><td>${formatNumber(row.other)}</td>
                    <td>${formatNumber(row.codex)}</td><td>${formatNumber(row.scanners)}</td><td>${formatNumber(row.checks)}</td></tr>`).join("")}</tbody></table>
            </div>`;
        return `<section class="mcp-usage" aria-label="MCP tool usage">
            <div class="panel-heading"><h3>MCP tool calls</h3>
                ${source === "ai:mcp" ? "" : '<button class="stats-button small" type="button" data-ai-source="mcp">View MCP visits</button>'}</div>
            <div class="ai-rates"><span><strong>${formatNumber(calls)}</strong> successful</span>
                <span>Other clients <strong>${formatNumber(other)}</strong></span><span>Codex <strong>${formatNumber(codex)}</strong></span>
                <span>Scanners <strong>${formatNumber(scanners)}</strong></span><span>LWC checks <strong>${formatNumber(checks)}</strong></span></div>
            <details class="mcp-details"><summary>By tool and UTC day</summary>
                ${calls ? `<div class="ai-breakdowns">${breakdown("Tool", usage.byTool)}${breakdown("UTC day", usage.byDay)}</div>` : ""}
                <p>Since ${esc(formatTime(usage.trackingSinceUtc))}. Counts cover whole UTC dates through today. Website filters apply only to visits. Client labels can miss automation. Codex includes development work.</p>
                <p>Calls exclude discovery and errors. MCP visits start on tagged links. Calls and visits are counted separately and cannot be matched to a person.</p>
            </details></section>`;
    }

    function renderAiReferrals(): void {
        const host = el("aiReferralReport");
        if (canViewEvents && state.tab !== sourceQualityTab) return;
        const report = state.aiReferrals;
        if (!report) {
            updateContent(host, empty("AI reporting is unavailable."));
            return;
        }
        const totals = report.totals;
        const rate = (value: number | null): string => value === null || !Number.isFinite(value) || value < 0 || value > 1
            ? "—" : new Intl.NumberFormat(undefined, { style: "percent", maximumFractionDigits: 1 }).format(value);
        const stages: [string, number][] = [["Visits", totals.visits], ["Calculator use", totals.calculatorUses],
            ["Results", totals.calculatorResults], ["Application starts", totals.applicationStarts], ["Applications", totals.applications]];
        const rows = (items: AiMetrics[], provider: boolean): string => `
            <div class="ai-table-scroll" tabindex="0" role="region" aria-label="${provider ? "Provider" : "Landing page"}"><table class="stats-table">
                <thead><tr><th>${provider ? "Provider" : "Landing page"}</th><th>Visits</th><th>Results</th><th>Starts</th><th>Apps</th><th>Apps / visits</th></tr></thead>
                <tbody>${items.map(row => `<tr><td>${provider
                    ? `<button class="stats-button small" type="button" data-ai-source="${escAttr(row.key)}">${esc(row.label)}</button>`
                    : esc(row.label)}</td><td>${formatNumber(row.visits)}</td><td>${formatNumber(row.calculatorResults)}</td>
                    <td>${formatNumber(row.applicationStarts)}</td><td>${formatNumber(row.applications)}</td><td>${rate(row.visitToApplicationRate)}</td></tr>`).join("")}</tbody>
            </table></div>`;
        const markup = `
            <div class="panel-heading"><h2>AI referrals</h2><span class="panel-meta">${formatNumber(totals.referrerVisits)} referrer · ${formatNumber(totals.campaignVisits)} campaign</span></div>
            <div class="ai-stages">${stages.map(([label, count]) => `<div class="ai-stage"><span>${esc(label)}</span><strong>${formatNumber(count)}</strong>
                <progress max="${Math.max(1, totals.visits)}" value="${count}" aria-label="${escAttr(label)} sessions"></progress></div>`).join("")}</div>
            <div class="ai-rates"><span><strong>${rate(totals.visitToApplicationRate)}</strong> visits → applications</span>
                <span><strong>${rate(totals.startToApplicationRate)}</strong> starts → applications</span>
                <span>${formatNumber(totals.pageViews)} page-view events · ${formatNumber(totals.events)} total events</span>
                <span>Use &amp; starts since ${esc(formatDay(report.interactionTrackingSinceUtc.slice(0, 10)))}</span></div>
            ${totals.visits ? `<div class="ai-breakdowns"><div><h3>Providers</h3>${rows(report.providers, true)}</div>
                <div><h3>Landing pages</h3>${rows(report.landingPages, false)}</div></div>` : empty("No identifiable AI visits in this window and filter selection.")}
            ${mcpReport(report.mcpUsage)}
            <details class="ai-definitions"><summary>Measurement and coverage</summary>
                <p>Visits and steps count distinct recorded sessions in the selected UTC window and filters; a session can span multiple days. Steps show independent reach, not an ordered funnel. Apps / visits uses all matching sessions; starts → applications uses sessions with both steps divided by sessions that started.</p>
                <p>Calculator use = user input, change, or submit. Application start = user input or change on the new-application form. These two steps are recorded since ${esc(formatTime(report.interactionTrackingSinceUtc))}; older visits can have results and applications without them. Results and accepted submissions retain their existing history.</p>
                <p>Applications are server-confirmed full applications, before approval or payment. Result uploads and profile edits are excluded. ${formatNumber(totals.applicationEvents)} successful application events; ${formatNumber(totals.unknownApplicationSessions)} sessions have older submissions of unknown type and are excluded from the application rate.</p>
                <p>Recognized utm_source tags take precedence over recognized referrers. Campaign attribution is a link label, not proof of origin. Missing referrers remain unassigned to AI. These are recorded browser sessions, not verified humans, crawls, or citations. With storage blocked, correlation lasts only for the current document.</p>
            </details>`;
        if (renderedContent.get(host) === markup) return;
        const open = Array.from(host.querySelectorAll("details[open]"), node => node.className);
        const focused = document.activeElement;
        const provider = focused instanceof HTMLButtonElement && host.contains(focused) ? focused.dataset.aiSource : undefined;
        const focusedSummary = focused?.matches("summary") && host.contains(focused) ? focused.parentElement?.className : null;
        const region = focused instanceof HTMLElement && focused.matches(".ai-table-scroll, .mcp-table") && host.contains(focused)
            ? focused.getAttribute("aria-label") : null;
        updateContent(host, markup);
        for (const details of host.querySelectorAll("details")) details.open = open.includes(details.className);
        if (provider) {
            const button = host.querySelector<HTMLElement>('[data-ai-source="' + CSS.escape(provider) + '"]');
            (button || el("statsSource")).focus({ preventScroll: true });
        } else if (focusedSummary) {
            host.querySelector<HTMLElement>("." + CSS.escape(focusedSummary) + " summary")?.focus({ preventScroll: true });
        } else if (region) {
            host.querySelector<HTMLElement>('[aria-label="' + CSS.escape(region) + '"]')?.focus({ preventScroll: true });
        }
    }

    function renderTrafficOverview(): void {
        const host = el("trafficOverview");
        disposeTrafficCrosshair?.();
        disposeTrafficCrosshair = undefined;
        trafficChartObserver?.disconnect();
        trafficChartObserver = null;
        el("statsWindow").textContent = formatTrafficWindow();
        if (state.tab !== trafficOverviewTab || !state.generatedAtUtc) {
            host.innerHTML = "";
            return;
        }

        const openSections = new Set(Array.from(host.querySelectorAll<HTMLDetailsElement>("details[open]"), detail => detail.dataset.trafficDisclosure));
        const summary = state.trafficSummary;
        const points = trafficDailyPoints(summary.daily);
        const outcomes = summary.outcomes;
        host.innerHTML = `
            <div class="traffic-summary-grid">
                <section class="traffic-audience" aria-label="Traffic">
                    <div class="traffic-metrics" aria-label="Traffic totals">
                        ${trafficMetric("Recorded sessions", summary.totals.sessions, summary.previousTotals.sessions)}
                        ${trafficMetric("Page views", summary.totals.pageViews, summary.previousTotals.pageViews)}
                    </div>
                    <div class="traffic-chart-heading">
                        <h2>Daily sessions</h2>
                        <label class="traffic-day-picker"><span class="sr-only">Selected day (UTC)</span>
                            <select id="trafficDay">${points.map(point => `<option value="${escAttr(point.day)}">${esc(formatTrafficDay(point.day))}${isPartialTrafficDay(point.day) ? " · partial day" : ""}</option>`).join("")}</select>
                        </label>
                    </div>
                    <div class="traffic-chart"><svg id="trafficDailyChart" role="img" aria-label="Daily recorded sessions, by UTC date"></svg></div>
                    <div id="trafficDayDetail" class="traffic-chart-detail" role="status" aria-live="polite"></div>
                    <p class="traffic-chart-note">UTC dates.${points.some(point => isPartialTrafficDay(point.day)) ? " Hatched bars cover part of a day." : ""}</p>
                </section>
                <section class="traffic-outcomes" aria-label="Results and submissions">
                    <h2>Results &amp; submissions</h2>
                    <p class="traffic-caption">Recorded actions in this period</p>
                    ${trafficOutcome("New applications", outcomes.newApplications, "Submitted for review")}
                    ${trafficOutcome("Challenge signups", outcomes.challengeSignups, "Successful signups")}
                    ${trafficOutcome("Calculator results", outcomes.calculatorResults, "Results generated")}
                    ${trafficOtherOutcomes(outcomes)}
                </section>
            </div>
            <div class="traffic-breakdowns">
                ${trafficRankedList("Where sessions came from", "Sessions", summary.sources.map(row => ({ label: trafficSourceLabel(row.label), value: row.sessions })), "sources")}
                ${trafficRankedList("Most viewed pages", "Page views", summary.topPages.map(row => ({ label: trafficPageLabel(row.route), value: row.pageViews })), "pages")}
            </div>
            ${trafficQualityPanel(summary)}
            <details class="traffic-disclosure" data-traffic-disclosure="breakdowns">
                <summary>More traffic breakdowns</summary>
                <div class="traffic-detail-grid">
                    ${trafficBreakdownTable("Referrers", summary.referrers)}
                    ${trafficBreakdownTable("Devices", summary.devices)}
                    ${trafficBreakdownTable("Browsers", summary.browsers)}
                </div>
            </details>
        `;
        host.querySelectorAll<HTMLDetailsElement>("details").forEach(detail => {
            detail.open = openSections.has(detail.dataset.trafficDisclosure);
        });
        bindTrafficChart(points);
    }

    function trafficMetric(label: string, current: number, previous: number): string {
        let delta = "";
        if (el("statsRange").value !== "alltime") {
            if (previous > 0) {
                const change = (current - previous) / previous;
                const percent = new Intl.NumberFormat(undefined, { style: "percent", maximumFractionDigits: 1 }).format(Math.abs(change));
                const period = selectedRangeLabel().replace(/^last /i, "").toLowerCase();
                delta = `${change < 0 ? "↓" : change > 0 ? "↑" : ""} ${percent} vs previous ${/\d/.test(period) ? period : "period"}`;
            } else delta = "No activity in the previous period";
        }
        const formatted = formatNumber(current);
        const trend = previous > 0 && current !== previous ? (current > previous ? "up" : "down") : "flat";
        return `<div class="traffic-metric" data-wide-value="${formatted.length > 8}"><span>${esc(label)}</span><strong data-morph="metric:${escAttr(label)}" data-value="${current}">${esc(formatted)}</strong>${delta ? `<em data-trend="${trend}">${esc(delta)}</em>` : ""}</div>`;
    }

    function trafficOutcome(label: string, value: number, detail: string): string {
        return `<div class="traffic-outcome"><div><span>${esc(label)}</span><small>${esc(detail)}</small></div><strong data-morph="outcome:${escAttr(label)}" data-value="${value}">${formatNumber(value)}</strong></div>`;
    }

    function trafficOtherOutcomes(outcomes: TrafficOutcomes): string {
        const items = [
            outcomes.resultUploads ? `${formatNumber(outcomes.resultUploads)} result ${outcomes.resultUploads === 1 ? "upload" : "uploads"}` : "",
            outcomes.profileEdits ? `${formatNumber(outcomes.profileEdits)} profile ${outcomes.profileEdits === 1 ? "edit" : "edits"}` : "",
            outcomes.unknownSubmissions ? `${formatNumber(outcomes.unknownSubmissions)} ${outcomes.unknownSubmissions === 1 ? "submission" : "submissions"} of unknown type` : ""
        ].filter(Boolean);
        return items.length ? `<p class="traffic-other-outcomes">Also: ${esc(items.join(" · "))}</p>` : "";
    }

    function trafficQualityPanel(summary: TrafficSummary): string {
        const quality = summary.quality;
        const outcomes = summary.outcomes;
        return `<details class="traffic-disclosure traffic-quality-panel" data-traffic-disclosure="quality">
            <summary><span>Traffic quality &amp; measurement</span><span class="traffic-caption">${formatNumber(quality.noisySessions)} flagged sessions · ${formatNumber(quality.noisyPageViews)} page views in flagged sessions</span></summary>
            <div class="traffic-measurement">
                ${table(["Metric", "Recorded", "After filtering"], [
                    ["Sessions", formatNumber(summary.totals.sessions), formatNumber(summary.cleanTotals.sessions)],
                    ["Page views", formatNumber(summary.totals.pageViews), formatNumber(summary.cleanTotals.pageViews)]
                ])}
                <p>The overview shows recorded traffic. Filtering excludes sessions flagged for repeated refreshes or unusually concentrated page views. Recorded sessions are browser sessions, not unique people.</p>
                <p>${formatNumber(outcomes.actions)} result and submission actions came from <strong>${formatNumber(outcomes.sessions)} distinct sessions</strong> across this period. Daily session counts can include the same session on multiple dates.</p>
                <p>Results and submissions count actions separately. New applications are server-confirmed full applications, before approval or payment confirmation. Result uploads, profile edits, and submissions of unknown type are excluded from that count.</p>
                <p>Daily bars use UTC dates. The first and last dates can cover part of a day. Comparisons use the preceding period of the same duration.</p>
                ${table(["Additional measurement", "Value"], [
                    ["Tracked events", formatNumber(summary.totals.events)],
                    ["Largest session", `${formatNumber(quality.topSessionEvents)} events · ${percentNumber(quality.topSessionShare)} of events`],
                    ["Repeated-refresh sessions", formatNumber(quality.repeatedPageViewSessions)],
                    ["Page-view-heavy sessions", formatNumber(quality.pageViewDominantSessions)]
                ])}
            </div>
        </details>`;
    }

    function trafficRankedList(title: string, unit: string, rows: { label: string; value: number }[], key: string): string {
        const maxValue = Math.max(1, ...rows.map(row => numberValue(row.value)));
        const list = (items: typeof rows): string => `<div class="traffic-ranked-list">${items.map(row => `
            <div class="traffic-ranked-row" data-morph-row="${escAttr(key)}:${escAttr(row.label)}"><span>${esc(row.label)}</span><span class="traffic-meter" aria-hidden="true"><i style="width:${barWidth(row.value, maxValue)}%"></i></span><span>${formatNumber(row.value)}</span></div>`).join("")}</div>`;
        return `<section class="traffic-ranked-panel"><div class="traffic-list-heading"><h2>${esc(title)}</h2><span class="traffic-caption">${esc(unit)}</span></div>
            ${rows.length ? list(rows.slice(0, 4)) : empty("No traffic for the active filters.")}
            ${rows.length > 4 ? `<details class="traffic-more" data-traffic-disclosure="${escAttr(key)}"><summary>${formatNumber(rows.length - 4)} more ${esc(key)}</summary>${list(rows.slice(4))}</details>` : ""}
        </section>`;
    }

    function trafficSourceLabel(value: string): string {
        if (value === "ai") return "AI";
        if (value === "internal") return "Internal links";
        return value.charAt(0).toUpperCase() + value.slice(1);
    }

    function trafficPageLabel(route: string): string {
        const labels: Record<string, string> = { "/": "Homepage", "/leaderboard": "Leaderboard", "/join": "Join", "/play": "Play", "/pheno-age": "pheno age", "/bortz-age": "bortz age", "/longevitymaxxing": "Longevitymaxxing" };
        return labels[route] || route;
    }

    function trafficBreakdownTable(title: string, rows: TrafficBreakdown[]): string {
        return `<section><h2>${esc(title)}</h2>${table(["Name", "Sessions", "Page views"], rows.map(row => [row.label, formatNumber(row.sessions), formatNumber(row.pageViews)]))}</section>`;
    }

    function selectedRangeLabel(): string {
        const range = el("statsRange");
        const option = range.options[range.selectedIndex];
        return option ? option.text : "selected timeframe";
    }

    function formatTrafficWindow(): string {
        if (!state.filters?.fromUtc || !state.filters.toUtc) return "";
        const showYear = state.filters.fromUtc.slice(0, 4) !== state.filters.toUtc.slice(0, 4);
        const format = (value: string): string => new Date(value).toLocaleString(undefined, { month: "short", day: "numeric", ...(showYear ? { year: "numeric" } as const : {}), hour: "2-digit", minute: "2-digit", hour12: false, timeZone: "UTC" });
        return `${format(state.filters.fromUtc)} – ${format(state.filters.toUtc)} UTC`;
    }

    function formatTrafficDay(day: string): string {
        if (state.filters?.fromUtc?.slice(0, 4) === state.filters?.toUtc?.slice(0, 4)) return formatDay(day);
        return new Date(`${day}T00:00:00Z`).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric", timeZone: "UTC" });
    }

    function trafficDailyPoints(points: TrafficDailyPoint[]): TrafficDailyPoint[] {
        const from = Date.parse(state.filters?.fromUtc || "");
        const to = Date.parse(state.filters?.toUtc || "");
        if (!Number.isFinite(from) || !Number.isFinite(to) || to <= from) return points;
        const byDay = new Map(points.map(point => [point.day, point]));
        const filled: TrafficDailyPoint[] = [];
        // SQL only returns active dates. Preserve zero-activity days on the time axis.
        for (let time = Math.floor(from / 86400000) * 86400000; time < to; time += 86400000) {
            const day = new Date(time).toISOString().slice(0, 10);
            filled.push(byDay.get(day) || { day, sessions: 0, pageViews: 0, events: 0, successSessions: 0, successActions: 0 });
        }
        return filled;
    }

    function isPartialTrafficDay(day: string): boolean {
        const start = Date.parse(`${day}T00:00:00Z`);
        return Date.parse(state.filters?.fromUtc || "") > start || Date.parse(state.filters?.toUtc || "") < start + 86400000;
    }

    function bindTrafficChart(points: TrafficDailyPoint[]): void {
        const svg = document.getElementById("trafficDailyChart");
        if (!(svg instanceof SVGSVGElement)) return;
        const select = el("trafficDay") as HTMLSelectElement;
        if (!points.length) return;
        if (!points.some(point => point.day === selectedTrafficDay)) {
            selectedTrafficDay = points.slice().reverse().find(point => !isPartialTrafficDay(point.day))?.day || points[points.length - 1]?.day || null;
        }
        const selectDay = (day: string): void => {
            const point = points.find(item => item.day === day);
            if (!point) return;
            const changedDay = selectedTrafficDay !== day;
            selectedTrafficDay = day;
            select.value = day;
            if (changedDay && feelMotion()) animateFeel(el("trafficDayDetail"),
                [{ opacity: 0, transform: "translateY(4px)" }, { opacity: 1, transform: "none" }],
                { duration: 180, easing: morphEase });
            el("trafficDayDetail").textContent = `${formatTrafficDay(day)} · ${formatNumber(point.sessions)} sessions · ${formatNumber(point.pageViews)} page views${isPartialTrafficDay(day) ? " · partial day" : ""}`;
            svg.querySelectorAll<SVGRectElement>("[data-day]").forEach(bar => bar.classList.toggle("is-selected", bar.dataset.day === day));
        };
        select.addEventListener("change", () => selectDay(select.value));
        svg.addEventListener("click", event => {
            if (window.LwcCharts) return;
            const bounds = svg.getBoundingClientRect();
            const x = event.clientX - bounds.left;
            if (x < 44 || x > bounds.width - 12) return;
            const point = points[Math.min(points.length - 1, Math.floor((x - 44) / (bounds.width - 56) * points.length))];
            if (point) selectDay(point.day);
        });
        let drawnWidth = -1;
        const draw = (): void => {
            // The observer's first call repeats the synchronous draw; skip it so
            // morphing bars are not replaced mid-flight.
            const width = svg.parentElement?.clientWidth || 0;
            if (width === drawnWidth) return;
            drawnWidth = width;
            drawTrafficChart(svg, points);
            if (selectedTrafficDay) selectDay(selectedTrafficDay);
        };
        trafficChartObserver = new ResizeObserver(draw);
        trafficChartObserver.observe(svg.parentElement!);
        draw();
        // The shared crosshair reads the same day the bar click would pick.
        const narrow = window.matchMedia("(max-width: 900px)");
        const header = document.querySelector<HTMLElement>(".stats-header");
        const tabs = el("statsTabs");
        disposeTrafficCrosshair = window.LwcCharts?.crosshair(svg, {
            stickyHeader: () => narrow.matches ? tabs : header,
            points: () => Array.from(svg.querySelectorAll<SVGRectElement>("rect[data-day]")).map(bar => {
                const day = bar.dataset["day"] || "";
                const point = points.find(item => item.day === day);
                const x = bar.x.baseVal.value + bar.width.baseVal.value / 2;
                return {
                    key: day,
                    x,
                    y: bar.y.baseVal.value,
                    title: formatTrafficDay(day) + (isPartialTrafficDay(day) ? " · partial day" : ""),
                    lines: point ? [`${formatNumber(point.sessions)} sessions`, `${formatNumber(point.pageViews)} page views`] : []
                };
            }),
            onPick: selectDay
        });
    }

    function drawTrafficChart(svg: SVGSVGElement, points: TrafficDailyPoint[]): void {
        const width = svg.parentElement?.clientWidth || 300;
        const height = 250;
        const left = 44;
        const right = 12;
        const top = 26;
        const bottom = height - 32;
        const plotWidth = Math.max(1, width - left - right);
        const peak = Math.max(1, ...points.map(point => point.sessions));
        const power = 10 ** Math.floor(Math.log10(peak / 3));
        const step = ([1, 2, 5, 10].find(value => value * power >= peak / 3) || 10) * power;
        const maxValue = Math.max(1, Math.ceil(peak / step) * step);
        const y = (value: number): number => bottom - value / maxValue * (bottom - top);
        const slot = plotWidth / points.length;
        const barWidth = Math.min(42, slot * 0.65);
        const labelEvery = Math.max(1, Math.ceil(points.length / (width < 480 ? 4 : 7)));
        const ticks: string[] = [];
        for (let value = 0; value <= maxValue + step / 2; value += step) {
            if (!Number.isInteger(value)) continue;
            ticks.push(`<line x1="${left}" y1="${y(value)}" x2="${width - right}" y2="${y(value)}" class="traffic-chart-grid"></line><text x="${left - 9}" y="${y(value) + 4}" text-anchor="end">${esc(formatNumber(value))}</text>`);
        }
        svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
        svg.innerHTML = `<desc>${points.length} UTC dates. Use the selected-day control for session and page-view counts.</desc>
            <defs><pattern id="trafficPartialPattern" width="6" height="6" patternUnits="userSpaceOnUse"><rect width="6" height="6" class="traffic-partial-background"></rect><path d="M-1,1 L1,-1 M0,6 L6,0 M5,7 L7,5" class="traffic-partial-stripe"></path></pattern></defs>
            ${ticks.join("")}
            ${points.map((point, index) => {
                const x = left + slot * (index + 0.5);
                const showLabel = index === points.length - 1 || index % labelEvery === 0 && (index === 0 || index < points.length - labelEvery / 2);
                return `<rect data-day="${escAttr(point.day)}" x="${x - barWidth / 2}" y="${y(point.sessions)}" width="${barWidth}" height="${bottom - y(point.sessions)}" rx="2" style="--lwc-bar-index:${index}" class="traffic-session-bar${isPartialTrafficDay(point.day) ? " partial" : ""}"><title>${esc(`${formatDay(point.day)}: ${formatNumber(point.sessions)} sessions${isPartialTrafficDay(point.day) ? ", partial day" : ""}`)}</title></rect>
                    ${slot >= 35 ? `<text x="${x}" y="${y(point.sessions) - 7}" text-anchor="middle" class="traffic-bar-value">${formatNumber(point.sessions)}</text>` : ""}
                    ${showLabel ? `<text class="traffic-date-label" x="${index === 0 ? left : index === points.length - 1 ? width - right : x}" y="${height - 9}" text-anchor="${index === 0 ? "start" : index === points.length - 1 ? "end" : "middle"}">${esc(formatTrafficDay(point.day))}</text>` : ""}`;
            }).join("")}`;
        const labels = Array.from(svg.querySelectorAll<SVGTextElement>(".traffic-date-label"));
        const lastLabel = labels[labels.length - 1];
        if (!lastLabel) return;
        const lastLeft = lastLabel.getBoundingClientRect().left;
        // At browser zoom the two endpoint dates can be wider than the plot.
        // Use the free space below the y-axis before removing any middle ticks.
        const firstLabel = labels[0];
        if (firstLabel && firstLabel !== lastLabel && firstLabel.getBoundingClientRect().right + 8 > lastLeft) {
            firstLabel.setAttribute("x", "0");
        }
        let previousRight = -Infinity;
        labels.forEach((label, index) => {
            const bounds = label.getBoundingClientRect();
            if (index > 0 && index < labels.length - 1 && (bounds.left < previousRight + 8 || bounds.right > lastLeft - 8)) label.remove();
            else previousRight = bounds.right;
        });
    }

    function renderDataQuality(): void {
        const host = el("dataQualityStrip");
        const active = decisionScopeEvents(defaultEvents());
        const previous = decisionScopeEvents(defaultPreviousEvents());
        const rawActive = decisionScopeEvents(state.events);
        const rawPrevious = decisionScopeEvents(state.previousEvents);
        const quality = dataQualityStats(rawActive, rawPrevious);
        const cards = [
            {
                label: "Sample size",
                value: `${quality.sessions} sessions`,
                detail: `${active.length} default events from ${quality.events} raw`,
                level: quality.sessions >= 10 ? "good" : quality.sessions >= 4 ? "warn" : ""
            },
            {
                label: "Noisy sessions",
                value: String(quality.noisySessions),
                detail: `${quality.cleanSessions} clean sessions`,
                level: quality.noisySessions ? "warn" : "good"
            },
            {
                label: "Top-session share",
                value: percentNumber(quality.topSessionShare),
                detail: quality.topSessionEvents ? `${quality.topSessionEvents} events in one anonymous session` : "no events yet",
                level: quality.topSessionShare >= 0.5 ? "bad" : quality.topSessionShare >= 0.25 ? "warn" : "good"
            },
            {
                label: "Comparison baseline",
                value: uniqueSessions(previous) ? `${uniqueSessions(previous)} sessions` : "pending",
                detail: uniqueSessions(previous) ? `${previous.length} default events from ${quality.previousEvents} raw` : "trends should be read as sparse",
                level: uniqueSessions(previous) ? "good" : "warn"
            }
        ];

        host.innerHTML = cards.map(card => `
            <div class="quality-card ${escAttr(card.level)}">
                <span>${esc(card.label)}</span>
                <strong>${esc(card.value)}</strong>
                <em>${esc(card.detail)}</em>
            </div>
        `).join("");
    }

    function renderDecisionLayer(): void {
        const active = decisionScopeEvents(defaultEvents());
        const previous = decisionScopeEvents(defaultPreviousEvents());
        const segments = buildSegmentRows(active, previous);
        const insights = buildDecisionInsights(active, previous, segments).slice(0, 7);
        renderDecisionBrief(insights, active, previous);
        renderRecommendedInvestigations(insights, active);
        renderSegmentComparisons(segments.slice(0, 10));
        renderTrendWatch(active, previous);
        showInsightPair(el("decisionGrid").querySelector(":focus-visible[data-insight], :hover[data-insight]") || document.activeElement);
    }

    function renderDecisionBrief(insights: DecisionInsight[], active: DashboardEvent[], previous: DashboardEvent[]): void {
        const host = el("decisionBrief");
        el("decisionBriefMeta").textContent = `${uniqueSessions(active)} sessions / ${uniqueSessions(previous)} previous`;
        if (!insights.length) {
            renderDiagnosticButtons(host, active.length ? [decisionButton("calm", "decision-card calm",
                "Inspect active onboarding sessions", active, `
                    <span class="decision-rank">0</span>
                    <span class="decision-body">
                        <span class="decision-head">
                            <span class="decision-title">No high-confidence product issue detected</span>
                            <span class="severity low">LOW</span>
                        </span>
                        <span class="decision-evidence">
                            <span class="chip">${esc(decisionLensLabel())}</span>
                            <span>${uniqueSessions(active)} sessions across ${active.length} events</span>
                            <span class="decision-footer"><span>confidence low</span></span>
                        </span>
                        <span class="decision-reasoning">
                            <span class="decision-gridline"><strong>Hypothesis</strong><span>Current sample is too small or too healthy to prioritize a fix.</span></span>
                            <span class="decision-gridline"><strong>Action</strong><span>Inspect recent sessions or wait for more data.</span></span>
                        </span>
                    </span>`)] : [], "No decision signal yet for the active filters.");
            return;
        }
        renderDiagnosticButtons(host, insights.map((insight, index) => decisionButton(
            "decision:" + insight.key, "decision-card " + insight.severity, insight.title, insight.events, `
                <span class="decision-rank">${index + 1}</span>
                <span class="decision-body">
                    <span class="decision-head">
                        <span class="decision-title">${esc(insight.title)}</span>
                        <span class="severity ${escAttr(insight.severity)}">${esc(insight.severity.toUpperCase())}</span>
                    </span>
                    <span class="decision-evidence">
                        <span class="chip">${esc(flowLabel(insight.flow))}</span>
                        <span>${esc(insight.evidence)}</span>
                        <span class="decision-footer">
                            <span>${esc(insight.confidence)} confidence</span>
                            <span>${esc(insight.trend)}</span>
                        </span>
                    </span>
                    <span class="decision-reasoning">
                        <span class="decision-gridline"><strong>Hypothesis</strong><span>${esc(insight.hypothesis)}</span></span>
                        <span class="decision-gridline"><strong>Action</strong><span>${esc(insight.action)}</span></span>
                    </span>
                </span>`,
            insight.key)));
    }

    function renderRecommendedInvestigations(insights: DecisionInsight[], active: DashboardEvent[]): void {
        const items = buildRecommendedInvestigations(insights, active).slice(0, Math.max(6, insights.length));
        el("investigationMeta").textContent = `${items.length} next clicks`;
        // Evidence can include successful sessions for comparison. Only the
        // affected sessions set the shared scale and the length of each bar.
        const most = Math.max(1, ...items.map(item => item.sessions));
        renderDiagnosticButtons(el("recommendedInvestigations"), items.map(item => decisionButton(
            "investigation:" + (item.insightKey || item.title), `investigation-row ${item.severity || ""}`.trim(), item.title, item.events, `
                <span class="decision-rank" aria-hidden="true">${item.decisionRank || ""}</span>
                <strong>${esc(item.heading || item.title)}</strong>
                <em>${item.sessions}${item.total === undefined ? "" : ` of ${item.total}`} sessions</em>
                ${item.heading ? "" : `<span>${esc(item.reason)}</span>`}
                ${meter(item.sessions / most, "investigation-meter")}`,
            item.insightKey)), "No concrete investigation is ready for this sample.");
    }

    function renderSegmentComparisons(rows: SegmentRow[]): void {
        const host = el("segmentComparisons");
        el("segmentMeta").textContent = `${rows.length} segments`;
        // Every friction meter shares one scale and carries the overall rate as a tick,
        // so a segment above average reads as a bar past the line.
        const scale = Math.max(0.05, ...rows.map(row => Math.max(row.rate, row.average)));
        host.style.setProperty("--segment-rows", String(Math.max(1, Math.ceil(rows.length / 2))));
        renderDiagnosticButtons(host, rows.map(row => decisionButton(
            JSON.stringify(["comparison", row.dimension, row.segment]), "segment-row " + row.level,
            `${row.dimension}: ${row.segment}`, row.events, `
                <span><strong>${esc(row.segment)}</strong><em>${esc(row.dimension)}</em></span>
                <span>${row.sessions} sessions</span>
                <span>${esc(row.frictionRate)} friction</span>
                <span>${esc(row.delta)}</span>
                ${meter(row.rate / scale, "segment-meter", row.average / scale)}`)),
            "No segment comparison is available yet.");
    }

    function renderTrendWatch(active: DashboardEvent[], previous: DashboardEvent[]): void {
        const host = el("trendWatch");
        const rows = buildTrendRows(active, previous);
        el("trendMeta").textContent = `${rows.length} metrics`;
        renderDiagnosticButtons(host, rows.map(row => {
            const { rate, previousRate, sessions, previousSessions } = row;
            const delta = rate === null || previousRate === null ? null : rate - previousRate;
            const change = delta === null ? 0 : row.higherIsBad ? -delta : delta;
            const level = change <= -0.15 ? "high" : change < -0.05 ? "med" : change > 0.05 ? "good" : "low";
            const confidence = rate === null ? "no current data" : previousRate === null ? "baseline pending"
                : `${confidenceFor(sessions, previousSessions)} confidence`;
            return decisionButton("trend:" + row.label, "trend-row " + level, row.label, row.events, `
                <span><strong>${esc(row.label)}</strong><em>${esc(confidence)}</em></span>
                <span><span class="sr-only">Current </span>${rate === null ? "—" : `${percentNumber(rate)} (${sessions} sessions)`}</span>
                <span><span class="sr-only">Previous </span>${previousRate === null ? "no baseline" : percentNumber(previousRate)}</span>
                <span>${delta === null ? "" : percentagePoints(delta)}</span>
                ${trendTrack(row)}`);
        }), "No previous-period trend data yet.");
    }

    function percentagePoints(delta: number): string {
        const points = Math.round(delta * 100);
        return `${points > 0 ? "+" : ""}${points} pp`;
    }

    function clampShare(value: number): number {
        return Number.isFinite(value) ? Math.min(1, Math.max(0, value)) : 0;
    }

    function shareStyle(value: number): string {
        return `${clampShare(value) * 100}%`;
    }

    function meter(share: number, className: string, mark?: number): string {
        const tick = mark === undefined ? "" : `<b style="left:clamp(1px, ${shareStyle(mark)}, 100% - 1px)"></b>`;
        return `<span class="${className}" aria-hidden="true"><i style="width:${shareStyle(share)}"></i>${tick}</span>`;
    }

    // Previous period to current on one 0-100% rail: a hollow mark where it was,
    // a solid one where it is, joined by the distance it moved.
    function trendTrack(row: TrendRow): string {
        const { rate, previousRate } = row;
        const position = (value: number) => `calc(6px + (100% - 12px) * ${clampShare(value)})`;
        const line = rate === null || previousRate === null ? "" :
            `<i style="left:${position(Math.min(rate, previousRate))};width:calc((100% - 12px) * ${Math.abs(rate - previousRate)})"></i>`;
        return `<span class="trend-track" aria-hidden="true">
            ${line}
            ${previousRate === null ? "" : `<b class="trend-was" style="left:${position(previousRate)}"></b>`}
            ${rate === null ? "" : `<b class="trend-now" style="left:${position(rate)}"></b>`}
        </span>`;
    }

    function buildDecisionInsights(active: DashboardEvent[], previous: DashboardEvent[], segments: SegmentRow[]): DecisionInsight[] {
        const insights: DecisionInsight[] = [
            ...joinTrackSelectionInsights(active, previous),
            ...funnelBottleneckInsights(active, previous),
            ...frictionInsights(active, previous),
            ...continuationInsights(active, previous),
            ...segmentIssueInsights(segments)
        ];

        const seen = new Set<string>();
        return insights
            .filter(item => {
                const key = item.key;
                if (seen.has(key)) return false;
                seen.add(key);
                return item.events.length > 0;
            })
            .sort((a, b) => b.score - a.score);
    }

    // A flow filter can remove one side of Join or the calculator → proof handoff.
    function includesOnboardingFlows(): boolean {
        return state.flow === "all" && (state.tab === onboardingDiagnosticsTab || state.tab === sourceQualityTab);
    }

    function joinTrackSelectionInsights(active: DashboardEvent[], previous: DashboardEvent[]): DecisionInsight[] {
        if (!includesOnboardingFlows()) return [];
        const entrySessions = sessionsForNames(active, ["onboarding_entry_viewed"]);
        const selectedSessions = sessionsForNames(active, ["onboarding_clock_selected"]);
        const base = entrySessions.size;
        if (base < 3) return [];

        const missing = difference(entrySessions, selectedSessions);
        const dropRate = missing.size / base;
        if (dropRate < 0.35 && missing.size < 3) return [];

        const previousEntries = sessionsForNames(previous, ["onboarding_entry_viewed"]);
        const previousSelected = sessionsForNames(previous, ["onboarding_clock_selected"]);
        const previousDropRate = previousEntries.size
            ? Math.max(0, previousEntries.size - intersectionSize(previousEntries, previousSelected)) / previousEntries.size
            : null;
        const support = active.filter(e =>
            (missing.has(e.sessionHash) && e.eventName === "onboarding_entry_viewed") ||
            (entrySessions.has(e.sessionHash) && e.eventName === "onboarding_clock_selected"));
        const trend = trendPhrase(dropRate, previousDropRate, true);

        return [{
            key: "join-track",
            affected: missing.size,
            total: base,
            title: "Join track selection bottleneck",
            flow: "onboarding",
            evidence: `${missing.size} of ${base} Join sessions did not choose Pro or Amateur (${percentNumber(dropRate)})`,
            hypothesis: "The Join page is being seen, but the next track choice may not be obvious or the traffic may be repeated refresh noise.",
            action: "Inspect the anonymous Join sessions, then compare repeated page-view bursts against sessions that choose a track.",
            confidence: confidenceFor(base, previousEntries.size),
            severity: severityFor(dropRate, missing.size),
            trend,
            score: 72 + dropRate * 70 + missing.size * 5 + trendScore(trend),
            events: support
        }];
    }

    function funnelBottleneckInsights(active: DashboardEvent[], previous: DashboardEvent[]): DecisionInsight[] {
        const flows: FunnelFlow[] = state.tab === challengeDiagnosticsTab ? ["challenge"] : ["pheno", "bortz", "application", "challenge"];
        const insights: DecisionInsight[] = [];
        flows.forEach(flow => {
            const defs = funnelDefs[flow];
            for (const [eventName, label, priorName] of defs) {
                if (!priorName) continue;
                const priorLabel = defs.find(([name]) => name === priorName)?.[1];
                if (!priorLabel) continue;
                const priorSessions = sessionsForFunnelStep(active, flow, priorName);
                const reachedSessions = sessionsForFunnelStep(active, flow, eventName);
                const base = priorSessions.size;
                if (base < 3) continue;

                const missing = difference(priorSessions, reachedSessions);
                const dropRate = missing.size / base;
                if (dropRate < 0.35 && missing.size < 3) continue;

                const previousPrior = sessionsForFunnelStep(previous, flow, priorName);
                const previousReached = sessionsForFunnelStep(previous, flow, eventName);
                const previousDropRate = previousPrior.size
                    ? difference(previousPrior, previousReached).size / previousPrior.size
                    : null;
                const support = active.filter(e => e.flow === flow && priorSessions.has(e.sessionHash));
                const trend = trendPhrase(dropRate, previousDropRate, true);
                insights.push({
                    key: JSON.stringify(["funnel", flow, eventName]),
                    affected: missing.size,
                    total: base,
                    title: `${flowLabel(flow)} bottleneck at ${label}`,
                    flow,
                    evidence: `${missing.size} of ${base} sessions dropped after ${priorLabel} (${percentNumber(dropRate)})`,
                    hypothesis: hypothesisFor(eventName),
                    action: actionFor(eventName),
                    confidence: confidenceFor(base, previousPrior.size),
                    severity: severityFor(dropRate, missing.size),
                    trend,
                    score: 45 + dropRate * 70 + missing.size * 3 + flowPriority(flow) + trendScore(trend),
                    events: support
                });
            }
        });
        return insights;
    }

    function frictionInsights(active: DashboardEvent[], previous: DashboardEvent[]): DecisionInsight[] {
        const byFlow = (e: DashboardEvent) => e.flow || "site";
        const byStep = (e: DashboardEvent) => JSON.stringify(["friction", byFlow(e), e.eventName, frictionStep(e)]);
        const repeated = Array.from(groupBy(frictionEvents(active), byStep)).filter(([, events]) => events.length >= 2);
        if (!repeated.length) return [];

        const flowSessions = sessionCountsBy(active, byFlow);
        const priorFlows = sessionCountsBy(previous, byFlow);
        const priorSteps = sessionCountsBy(frictionEvents(previous), byStep);
        return repeated.map(([key, items]) => {
            const first = items[0]!;
            const flow = byFlow(first);
            const eventName = first.eventName;
            const step = frictionStep(first);
            const affected = uniqueSessions(items);
            const previousAffected = priorSteps.get(key) ?? 0;
            const previousFlowSessions = priorFlows.get(flow) ?? 0;
            const activeRate = affected / flowSessions.get(flow)!;
            const previousRate = previousFlowSessions ? previousAffected / previousFlowSessions : null;
            const trend = trendPhrase(activeRate, previousRate, true);
            return {
                key,
                affected,
                title: `${friendlyEvent(eventName)} repeats at ${step}`,
                flow,
                evidence: `${affected} affected sessions (${items.length} events)`,
                hypothesis: hypothesisFor(eventName),
                action: actionFor(eventName),
                confidence: confidenceFor(affected, previousAffected),
                severity: severityFor(activeRate, affected),
                trend,
                score: 32 + affected * 14 + Math.min(items.length, affected * 4) * 2 + flowPriority(flow) + trendScore(trend),
                events: items
            };
        });
    }

    function continuationInsights(active: DashboardEvent[], previous: DashboardEvent[]): DecisionInsight[] {
        const insights: DecisionInsight[] = [];
        const calcResults = sessionsForNames(active, ["calculator_result_generated"]);
        const proofOpened = sessionsForNames(active, ["proof_flow_opened"]);
        const calcMissing = difference(calcResults, proofOpened);
        if (includesOnboardingFlows() && calcResults.size >= 2 && calcMissing.size > 0) {
            const previousRate = missingRate(previous, ["calculator_result_generated"], ["proof_flow_opened"]);
            const activeRate = calcMissing.size / calcResults.size;
            const support = active.filter(e => calcMissing.has(e.sessionHash));
            const trend = trendPhrase(activeRate, previousRate, true);
            insights.push({
                key: "calculator-proof",
                affected: calcMissing.size,
                total: calcResults.size,
                title: "Calculator completions are not reaching proof flow",
                flow: "application",
                evidence: `${calcMissing.size} of ${calcResults.size} result sessions stopped before proof/profile upload`,
                hypothesis: "The continue handoff, payment offer storage, or proof entry step may be unclear or brittle.",
                action: "Inspect these sessions, then tighten the continue state and handoff recovery.",
                confidence: confidenceFor(calcResults.size, sessionsForNames(previous, ["calculator_result_generated"]).size),
                severity: severityFor(activeRate, calcMissing.size),
                trend,
                score: 54 + activeRate * 80 + calcMissing.size * 6 + trendScore(trend),
                events: support
            });
        }

        const signups = sessionsForNames(active, ["challenge_signup_succeeded"]);
        const practice = sessionsForNames(active, ["challenge_practice_checkin_submitted"]);
        const noPractice = difference(signups, practice);
        if (signups.size >= 2 && noPractice.size > 0) {
            const previousRate = missingRate(previous, ["challenge_signup_succeeded"], ["challenge_practice_checkin_submitted"]);
            const activeRate = noPractice.size / signups.size;
            const support = active.filter(e => noPractice.has(e.sessionHash));
            const trend = trendPhrase(activeRate, previousRate, true);
            insights.push({
                key: "challenge-practice",
                affected: noPractice.size,
                total: signups.size,
                title: "Challenge signups are not reaching practice check-in",
                flow: "challenge",
                evidence: `${noPractice.size} of ${signups.size} signup sessions stopped before practice`,
                hypothesis: "Post-confirmation or participant-page activation may not be obvious enough.",
                action: "Inspect signup-to-practice sessions and improve the first check-in prompt.",
                confidence: confidenceFor(signups.size, sessionsForNames(previous, ["challenge_signup_succeeded"]).size),
                severity: severityFor(activeRate, noPractice.size),
                trend,
                score: 50 + activeRate * 72 + noPractice.size * 6 + trendScore(trend),
                events: support
            });
        }

        const missingReview = active.filter(e => e.eventName === "application_review_context_missing" && !isBenignMissingContextEvent(e));
        if (missingReview.length > 0) {
            const affected = uniqueSessions(missingReview);
            const previousAffected = uniqueSessions(previous.filter(e => e.eventName === "application_review_context_missing" && !isBenignMissingContextEvent(e)));
            const trend = trendPhrase(affected, previous.some(e => e.flow === "application") ? previousAffected : null, true);
            insights.push({
                key: "review-context",
                affected,
                title: "Application review opens without stored context",
                flow: "application",
                evidence: `${affected} sessions opened review without stored context (${missingReview.length} events)`,
                hypothesis: "Review links or storage recovery may be losing the invoice/submission context.",
                action: "Inspect review sessions and add clearer recovery for missing context.",
                confidence: confidenceFor(affected, previousAffected),
                severity: severityFor(affected / Math.max(3, uniqueSessions(active)), affected),
                trend,
                score: 46 + affected * 12 + Math.min(missingReview.length, affected * 4) + trendScore(trend),
                events: missingReview
            });
        }

        return insights;
    }

    function segmentIssueInsights(rows: SegmentRow[]): DecisionInsight[] {
        return rows
            .filter(row => row.level === "high" || row.level === "med")
            .slice(0, 3)
            .map(row => ({
                key: JSON.stringify(["segment", row.dimension, row.segment]),
                affected: row.affected,
                total: row.sessions,
                title: `${row.segment} ${row.dimension} segment is over-friction`,
                flow: row.flow || "site",
                evidence: `${row.frictionRate} friction across ${row.sessions} sessions (${row.delta})`,
                hypothesis: "This segment may be hitting a device, traffic-quality, or flow-specific issue.",
                action: "Inspect the segment sessions and compare the first failing step against healthier segments.",
                confidence: row.confidence,
                severity: row.level === "high" ? "high" : "med",
                trend: row.trend,
                score: row.score,
                events: row.events
            }));
    }

    function buildRecommendedInvestigations(insights: DecisionInsight[], active: DashboardEvent[]): Investigation[] {
        const items: Investigation[] = insights.map((insight, index) => ({
            decisionRank: index + 1,
            insightKey: insight.key,
            heading: insights.some(other => other !== insight && other.title === insight.title)
                ? `${flowLabel(insight.flow)} · ${insight.title}` : insight.title,
            severity: insight.severity,
            title: `Inspect: ${insight.title}`,
            reason: insight.evidence,
            sessions: insight.affected,
            total: insight.total,
            events: insight.events
        }));
        addInvestigation(items, active, ["proof_processing_failed", "proof_file_rejected"], "Inspect failed proof upload sessions", "Proof upload friction blocks application completion.");
        if (!items.some(item => item.insightKey === "review-context"))
            addInvestigation(items, active, ["application_review_context_missing"], "Inspect application-review sessions with missing context", "Missing review context points at brittle storage or handoff recovery.");
        if (!items.some(item => item.insightKey === "challenge-practice"))
            addInvestigation(items, active, ["challenge_signup_succeeded"], "Inspect Challenge signups that did not reach practice", "Activation depends on the first eligible practice check-in.", sessionsMissing(active, ["challenge_signup_succeeded"], ["challenge_practice_checkin_submitted"]));
        if (includesOnboardingFlows() && !items.some(item => item.insightKey === "calculator-proof"))
            addInvestigation(items, active, ["calculator_result_generated"], "Inspect calculator completions without proof flow", "These sessions generated a result but did not open proof/profile upload.", sessionsMissing(active, ["calculator_result_generated"], ["proof_flow_opened"]));
        return items.filter(item => item.events.length > 0);
    }

    function addInvestigation(
        items: Investigation[],
        events: DashboardEvent[],
        names: string[],
        title: string,
        reason: string,
        sessionFilter?: ReadonlySet<string>
    ): void {
        const filtered = events.filter(e => names.includes(e.eventName) && !isBenignMissingContextEvent(e) && (!sessionFilter || sessionFilter.has(e.sessionHash)));
        if (!filtered.length || items.some(item => item.title === title)) return;
        items.push({ title, reason, sessions: uniqueSessions(filtered), events: filtered });
    }

    function buildSegmentRows(active: DashboardEvent[], previous: DashboardEvent[]): SegmentRow[] {
        const previousSessions = new Set<string>(previous.map(e => e.sessionHash));
        const dimensions: [dimension: string, picker: (event: DashboardEvent) => string][] = [
            ["device", e => e.deviceClass || "unknown"],
            ["source", acquisitionSource],
            ["flow", e => flowLabel(e.flow || "site")],
            ["session", e => previousSessions.has(e.sessionHash) ? "returning" : "new"]
        ];
        const overallRate = frictionSessionRate(active);
        const rows: SegmentRow[] = [];
        dimensions.forEach(([dimension, picker]) => {
            const grouped = groupBy(active, picker);
            // Classifying the prior window as new/returning would require a third window.
            const priorGroups = dimension === "session" ? null : groupBy(previous, picker);
            grouped.forEach((events, segment) => {
                const sessions = uniqueSessions(events);
                if (sessions < 2) return;
                const affected = uniqueSessions(frictionEvents(events));
                const rate = affected / sessions;
                const previousMatching = priorGroups?.get(segment) ?? [];
                const previousSessionCount = uniqueSessions(previousMatching);
                const previousRate = previousSessionCount ? frictionSessionRate(previousMatching) : null;
                const delta = rate - overallRate;
                const trend = trendPhrase(rate, previousRate, true);
                rows.push({
                    dimension,
                    segment,
                    sessions,
                    affected,
                    frictionRate: percentNumber(rate),
                    rate,
                    average: overallRate,
                    delta: `${percentagePoints(delta)} vs avg`,
                    confidence: confidenceFor(sessions, previousSessionCount),
                    level: delta >= 0.25 && sessions >= 4 ? "high" : delta >= 0.12 ? "med" : "low",
                    trend,
                    score: rate * 70 + delta * 80 + sessions * 2 + trendScore(trend),
                    events,
                    flow: mostCommon(events.map(e => e.flow || "site"))
                });
            });
        });
        return rows.sort((a, b) => b.score - a.score);
    }

    function buildTrendRows(active: DashboardEvent[], previous: DashboardEvent[]): TrendRow[] {
        const rows = [
            rateTrend("Calculator result conversion", active, previous, ["calculator_started"], ["calculator_result_generated"]),
            includesOnboardingFlows() ? rateTrend("Result to proof handoff", active, previous, ["calculator_result_generated"], ["proof_flow_opened"]) : null,
            rateTrend("Application submit conversion", active, previous, ["proof_flow_opened"], ["application_submit_succeeded"]),
            rateTrend("Challenge signup to practice", active, previous, ["challenge_signup_succeeded"], ["challenge_practice_checkin_submitted"]),
            frictionTrend("Friction rate", active, previous)
        ].filter((row): row is TrendRow => row !== null);
        return rows;
    }

    function rateTrend(
        label: string,
        active: DashboardEvent[],
        previous: DashboardEvent[],
        startNames: string[],
        finishNames: string[]
    ): TrendRow | null {
        const starts = sessionsForNames(active, startNames);
        const previousStarts = sessionsForNames(previous, startNames);
        if (starts.size === 0 && previousStarts.size === 0) return null;
        return {
            label,
            sessions: starts.size,
            previousSessions: previousStarts.size,
            rate: starts.size ? intersectionSize(starts, sessionsForNames(active, finishNames)) / starts.size : null,
            previousRate: previousStarts.size ? intersectionSize(previousStarts, sessionsForNames(previous, finishNames)) / previousStarts.size : null,
            events: active.filter(e => starts.has(e.sessionHash) && (startNames.includes(e.eventName) || finishNames.includes(e.eventName)))
        };
    }

    function frictionTrend(label: string, active: DashboardEvent[], previous: DashboardEvent[]): TrendRow | null {
        if (!active.length && !previous.length) return null;
        return {
            label,
            sessions: uniqueSessions(active),
            previousSessions: uniqueSessions(previous),
            rate: active.length ? frictionSessionRate(active) : null,
            previousRate: previous.length ? frictionSessionRate(previous) : null,
            higherIsBad: true,
            events: frictionEvents(active)
        };
    }

    interface DiagnosticButton {
        key: string;
        className: string;
        html: string;
        select: () => void;
        insight?: string | undefined;
        session?: string;
        pressed?: boolean;
        label?: string;
    }

    const renderedContent = new WeakMap<HTMLElement, string>();

    function updateContent(node: HTMLElement, html: string): void {
        if (renderedContent.get(node) === html) return;
        node.innerHTML = html;
        renderedContent.set(node, html);
    }

    function renderDiagnosticButtons(host: HTMLElement, items: DiagnosticButton[], emptyMessage?: string): void {
        if (!items.length) {
            updateContent(host, emptyMessage ? empty(emptyMessage) : "");
            return;
        }
        if (renderedContent.has(host)) {
            host.replaceChildren();
            renderedContent.delete(host);
        }
        const buttons = host.querySelectorAll<HTMLButtonElement>(":scope > button");
        const existing = new Map(Array.from(buttons, button => [button.dataset.key, button]));
        const focused = document.activeElement;
        let next = host.firstElementChild;
        for (const item of items) {
            let button = existing.get(item.key);
            if (!button) {
                button = document.createElement("button");
                button.type = "button";
                button.dataset.key = item.key;
                if (item.insight) button.dataset.insight = item.insight;
                if (item.session) button.dataset.session = item.session;
            }
            existing.delete(item.key);
            const classes = item.className + (item.insight && button.classList.contains("is-paired") ? " is-paired" : "");
            if (button.className !== classes) button.className = classes;
            if (item.pressed !== undefined && button.getAttribute("aria-pressed") !== String(item.pressed))
                button.setAttribute("aria-pressed", String(item.pressed));
            if (item.label && button.getAttribute("aria-label") !== item.label) button.setAttribute("aria-label", item.label);
            updateContent(button, item.html);
            button.onclick = item.select;
            if (button !== next) host.insertBefore(button, next);
            next = button.nextElementSibling;
        }
        existing.forEach(button => button.remove());
        if (focused instanceof HTMLButtonElement && host.contains(focused) && document.activeElement !== focused)
            focused.focus({ preventScroll: true });
    }

    function decisionButton(key: string, className: string, label: string, events: DashboardEvent[], html: string, insight?: string): DiagnosticButton {
        decisionEvidence.set(key, { label, events });
        return { key, className, html, insight, select: () => {
            selectDrilldown(null, label, key);
            el("drilldownTitle").focus({ preventScroll: true });
            revealDrilldown();
        } };
    }

    function stickyBarBottom(): number {
        const bar = window.matchMedia("(max-width: 900px)").matches
            ? el("statsTabs")
            : document.querySelector<HTMLElement>(".stats-header");
        // Where the bar will rest once it sticks, wherever it sits right now.
        return bar ? (parseFloat(getComputedStyle(bar).top) || 0) + bar.getBoundingClientRect().height : 0;
    }

    // Browser focus scrolling doesn't account for the sticky tabs on Shift+Tab.
    function revealTableFocus(): void {
        const target = document.activeElement;
        if (!target?.closest(".table-scroll, .ai-table-scroll, .mcp-table") || !target.matches(":focus-visible")) return;
        requestAnimationFrame(() => {
            if (document.activeElement !== target) return;
            const box = target.getBoundingClientRect();
            const top = stickyBarBottom() + 8;
            const bottom = window.innerHeight - 8;
            const offset = box.top < top || box.height > bottom - top ? box.top - top : Math.max(0, box.bottom - bottom);
            if (Math.abs(offset) > 1) window.scrollBy({ top: offset, behavior: "instant" });
        });
    }

    // The evidence opens below the lists, so bring the whole panel up under the
    // stuck bar rather than leaving only its heading peeking at the bottom edge.
    function revealDrilldown(): void {
        const offset = el("drilldownPanel").getBoundingClientRect().top - stickyBarBottom() - 12;
        // A short trip glides so the reader sees where the evidence lives; a long one
        // (phones stack every list above it) jumps instead of scrolling for a second.
        const glide = feelMotion() && Math.abs(offset) <= window.innerHeight * 2;
        if (Math.abs(offset) > 4) window.scrollBy({ top: offset, behavior: glide ? "smooth" : "auto" });
    }

    let pairedButtons: HTMLElement[] = [];
    function showInsightPair(target: EventTarget | null): void {
        const card = target instanceof Element ? target.closest<HTMLElement>("[data-insight]") : null;
        if (card && pairedButtons.includes(card) && pairedButtons.every(button => button.isConnected)) return;
        pairedButtons.forEach(button => button.classList.remove("is-paired"));
        pairedButtons = [];
        if (!card?.dataset.insight) return;
        const matches = el("decisionGrid").querySelectorAll<HTMLElement>(`[data-insight="${CSS.escape(card.dataset.insight)}"]`);
        if (matches.length !== 2) return;
        pairedButtons = Array.from(matches);
        pairedButtons.forEach(button => button.classList.add("is-paired"));
    }

    // ---------------------------------------------------------------- feel layer
    // A filter change moves what changed instead of replaying the whole
    // dashboard: figures count on from their old value, bars and meters
    // stretch from their old size, and ranked rows slide to their new place.

    interface MorphSnapshot {
        figures: Map<string, number>;
        meters: Map<string, number>;
        rows: Map<string, number>;
        bars: Map<string, number>;
    }

    const reducedFeel = window.matchMedia("(prefers-reduced-motion: reduce)");
    const morphEase = "cubic-bezier(0.2, 0, 0, 1)";
    const feelAnimations = new Set<Animation>();
    let viewTravel: ViewTransition | null = null;

    window.matchMedia(reducedFeel.media).addEventListener("change", event => {
        if (!event.matches) return;
        feelAnimations.forEach(animation => animation.cancel());
        feelAnimations.clear();
        viewTravel?.skipTransition();
    });

    function animateFeel(element: Element, frames: Keyframe[], options: KeyframeAnimationOptions): void {
        const animation = element.animate(frames, options);
        feelAnimations.add(animation);
        const release = (): void => { feelAnimations.delete(animation); };
        void animation.finished.then(release, release);
    }

    function feelMotion(): boolean {
        return !reducedFeel.matches;
    }

    function captureMorph(): MorphSnapshot | null {
        const host = el("trafficOverview");
        if (!feelMotion() || host.hidden || !host.firstElementChild) return null;
        const snapshot: MorphSnapshot = { figures: new Map(), meters: new Map(), rows: new Map(), bars: new Map() };
        host.querySelectorAll<HTMLElement>("[data-morph]").forEach(figure => {
            snapshot.figures.set(figure.dataset["morph"] || "", Number(figure.dataset["value"]));
        });
        host.querySelectorAll<HTMLElement>("[data-morph-row]").forEach(row => {
            const key = row.dataset["morphRow"] || "";
            const meter = row.querySelector<HTMLElement>(".traffic-meter > i");
            if (row.offsetParent) snapshot.rows.set(key, row.getBoundingClientRect().top);
            if (meter) snapshot.meters.set(key, parseFloat(meter.style.width) || 0);
        });
        host.querySelectorAll<SVGRectElement>("rect[data-day]").forEach(bar => {
            snapshot.bars.set(bar.dataset["day"] || "", bar.height.baseVal.value);
        });
        return snapshot;
    }

    function playMorph(snapshot: MorphSnapshot | null): void {
        const page = document.querySelector<HTMLElement>(".stats-page");
        // The first render assembles the page once; every later render morphs.
        if (page && !page.hasAttribute("data-stats-settled")) {
            window.setTimeout(() => page.setAttribute("data-stats-settled", ""), 900);
        }
        const host = el("trafficOverview");
        if (!snapshot || host.hidden || !feelMotion()) return;

        // charts.js counts a figure on from data-lwc-number and leaves a draw
        // alone once it is claimed, so the shared helpers continue instead of restarting.
        host.querySelectorAll<HTMLElement>("[data-morph]").forEach(figure => {
            const previous = snapshot.figures.get(figure.dataset["morph"] || "");
            if (previous === undefined || !Number.isFinite(previous)) return;
            figure.dataset["lwcNumber"] = String(previous);
            const next = Number(figure.dataset["value"]);
            if (next !== previous) figure.dataset["morphTrend"] = next > previous ? "up" : "down";
        });

        const claim = (element: HTMLElement | SVGElement): void => {
            element.dataset["lwcDraw"] = "morph";
            window.setTimeout(() => {
                if (element.dataset["lwcDraw"] === "morph") delete element.dataset["lwcDraw"];
            }, 700);
        };

        host.querySelectorAll<HTMLElement>("[data-morph-row]").forEach((row, index) => {
            const key = row.dataset["morphRow"] || "";
            const meterHost = row.querySelector<HTMLElement>(".traffic-meter");
            const meter = meterHost?.querySelector<HTMLElement>("i");
            if (meterHost) claim(meterHost);
            const oldWidth = snapshot.meters.get(key);
            const newWidth = meter ? parseFloat(meter.style.width) || 0 : 0;
            if (meter && newWidth > 0 && Math.abs((oldWidth ?? 0) - newWidth) > 0.2) {
                animateFeel(meter, [{ transform: `scaleX(${(oldWidth ?? 0) / newWidth})` }, { transform: "none" }],
                    { duration: 320, easing: morphEase });
            }
            if (!row.offsetParent) return;
            const oldTop = snapshot.rows.get(key);
            if (oldTop === undefined) {
                animateFeel(row, [{ opacity: 0, transform: "translateY(6px)" }, { opacity: 1, transform: "none" }],
                    { duration: 220, delay: Math.min(index, 6) * 24, easing: morphEase, fill: "backwards" });
                return;
            }
            const shift = oldTop - row.getBoundingClientRect().top;
            if (Math.abs(shift) > 1) animateFeel(row, [{ transform: `translateY(${shift}px)` }, { transform: "none" }],
                { duration: 300, easing: morphEase });
        });

        const svg = document.getElementById("trafficDailyChart");
        if (svg instanceof SVGSVGElement && snapshot.bars.size) {
            claim(svg);
            const bars = Array.from(svg.querySelectorAll<SVGRectElement>("rect[data-day]"));
            bars.forEach((bar, index) => {
                const oldHeight = snapshot.bars.get(bar.dataset["day"] || "");
                const newHeight = bar.height.baseVal.value;
                const delay = Math.round(index / Math.max(1, bars.length) * 90);
                if (oldHeight === undefined) {
                    animateFeel(bar, [{ opacity: 0 }, { opacity: 1 }], { duration: 220, delay, easing: morphEase, fill: "backwards" });
                } else if (newHeight > 0 && Math.abs(oldHeight - newHeight) > 0.5) {
                    animateFeel(bar, [{ transform: `scaleY(${Math.max(0, oldHeight / newHeight)})` }, { transform: "none" }],
                        { duration: 320, delay, easing: morphEase, fill: "backwards" });
                }
            });
        }
    }

    // Overview and diagnostics sit side by side: when a render crosses between
    // them, the page slides that way while the header and switcher hold still.
    async function travel(paint: () => void): Promise<void> {
        const showingOverview = !el("trafficOverview").hidden;
        const toOverview = state.tab === trafficOverviewTab;
        if (!state.generatedAtUtc || showingOverview === toOverview || !feelMotion() || !document.startViewTransition) {
            paint();
            return;
        }
        const root = document.documentElement;
        viewTravel?.skipTransition();
        root.dataset["statsTravel"] = toOverview ? "back" : "forward";
        const transition = document.startViewTransition(paint);
        viewTravel = transition;
        const finish = (): void => {
            if (viewTravel !== transition) return;
            viewTravel = null;
            delete root.dataset["statsTravel"];
        };
        void transition.finished.then(finish, finish);
        await transition.updateCallbackDone;
    }

    function markActiveFilters(): void {
        const defaults: Record<string, string> = { statsRange: defaultRange, statsFlow: "all", statsDevice: "all", statsSource: "all" };
        let active = state.tab !== trafficOverviewTab;
        for (const [id, value] of Object.entries(defaults)) {
            const select = el(id) as HTMLSelectElement;
            const changed = select.value !== value;
            select.closest("label")?.toggleAttribute("data-filter-active", changed);
            active ||= changed;
        }
        el("statsReset").toggleAttribute("data-idle", !active);
    }

    function placeTabIndicator(): void {
        const host = el("statsTabs");
        const target = host.querySelector<HTMLElement>(state.tab === trafficOverviewTab
            ? ":scope > .stats-tab"
            : ".stats-diagnostics-toggle");
        if (!target) return;
        const hostBox = host.getBoundingClientRect();
        const box = target.getBoundingClientRect();
        if (!box.width) return;
        const style = getComputedStyle(target);
        const left = parseFloat(style.paddingLeft);
        const right = parseFloat(style.paddingRight);
        const chevron = target.matches("summary") ? 16 : 0;
        host.style.setProperty("--stats-tab-x", `${box.left - hostBox.left + left}px`);
        host.style.setProperty("--stats-tab-y", `${box.bottom - hostBox.top - 4}px`);
        host.style.setProperty("--stats-tab-w", `${Math.max(0, box.width - left - right - chevron)}px`);
        host.dataset["indicator"] = "ready";
    }

    function wireFeel(): void {
        // The filter band tucks into a slim bar once the page scrolls.
        const header = document.querySelector<HTMLElement>(".stats-header");
        const page = header?.parentElement;
        if (header && page) {
            let ticking = false;
            const update = (): void => {
                ticking = false;
                const condensed = window.scrollY > 24;
                if (header.hasAttribute("data-condensed") === condensed) return;

                // Reserve the expanded row before the sticky filters reflow. Otherwise a
                // sample can move out from under the pointer between press and release.
                if (condensed && getComputedStyle(header).position === "sticky") {
                    page.style.setProperty("--stats-header-space", `${header.getBoundingClientRect().height}px`);
                } else {
                    page.style.removeProperty("--stats-header-space");
                }
                header.toggleAttribute("data-condensed", condensed);
            };
            window.addEventListener("scroll", () => {
                if (ticking) return;
                ticking = true;
                requestAnimationFrame(update);
            }, { passive: true });
            update();
        }
        window.addEventListener("resize", placeTabIndicator, { passive: true });
        window.addEventListener("resize", revealTableFocus);
        page?.addEventListener("focusin", revealTableFocus);
        const decisions = el("decisionGrid");
        decisions.addEventListener("pointerover", event => showInsightPair(event.target));
        decisions.addEventListener("pointerdown", event => showInsightPair(event.target));
        decisions.addEventListener("pointerleave", () => showInsightPair(document.activeElement));
        decisions.addEventListener("focusin", event => showInsightPair(event.target));
        decisions.addEventListener("focusout", event => showInsightPair(event.relatedTarget));
        new ResizeObserver(placeTabIndicator).observe(el("statsTabs"));
        void document.fonts?.ready.then(placeTabIndicator);
    }

    function renderTabs(): void {
        const host = el("statsTabs");
        const existingPicker = host.querySelector<HTMLDetailsElement>("details");
        if (existingPicker) {
            if (state.tab !== trafficOverviewTab) existingPicker.open = true;
            for (const button of host.querySelectorAll<HTMLButtonElement>("button")) {
                const selected = button.dataset.tab === state.tab;
                button.classList.toggle("active", selected);
                if (button.getAttribute("aria-pressed") !== String(selected)) button.setAttribute("aria-pressed", String(selected));
            }
            placeTabIndicator();
            return;
        }
        const picker = document.createElement("details");
        picker.id = "statsDiagnostics";
        picker.className = "stats-diagnostics";
        picker.open = state.tab !== trafficOverviewTab;
        const toggle = document.createElement("summary");
        toggle.textContent = "Diagnostics";
        toggle.className = "stats-tab stats-diagnostics-toggle";
        picker.appendChild(toggle);
        const diagnosticTabs = document.createElement("div");
        diagnosticTabs.className = "stats-diagnostic-tabs";
        picker.appendChild(diagnosticTabs);
        tabs.forEach(tab => {
            const button = document.createElement("button");
            button.type = "button";
            button.className = `stats-tab${state.tab === tab ? " active" : ""}`;
            button.textContent = tab === trafficOverviewTab ? "Overview" : tab;
            button.dataset.tab = tab;
            button.setAttribute("aria-pressed", String(state.tab === tab));
            button.addEventListener("click", () => {
                if (tab === trafficOverviewTab) picker.open = false;
                selectedDecision = null;
                state.tab = tab;
                if (tab === onboardingDiagnosticsTab && state.selectedFlow === "challenge") state.selectedFlow = "pheno";
                state.selectedFilter = null;
                state.selectedSession = null;
                state.selectedLabel = "all events";
                placeTabIndicator();
                if (dashboardLoadState === "unavailable" || needsDiagnosticEventReload()) loadDashboard();
                else void travel(() => {
                    renderLoadedStatus();
                    renderAll();
                }).catch(error => setStatus(`Dashboard data could not be loaded: ${errorMessage(error)}.`, true));
            });
            (tab === trafficOverviewTab ? host : diagnosticTabs).appendChild(button);
        });
        host.appendChild(picker);
        placeTabIndicator();
    }

    function renderOutcomeStrip(): void {
        const host = el("outcomeStrip");
        const events = scopedEvents();
        const totalSessions = uniqueSessions(events);
        renderDiagnosticButtons(host, outcomeTiles.map(([label, filter]) => {
            const tileEvents = filterEvents(events, filter);
            const sessions = uniqueSessions(tileEvents);
            const value = label === "Error rate" ? (totalSessions ? percent(sessions, totalSessions) : "—")
                : label === "Friction" || label === "Submissions accepted" ? sessions
                : tileEvents.length;
            const footer = label === "Friction" ? `${tileEvents.length} events`
                : label === "Error rate" && totalSessions ? `${sessions}/${totalSessions} sessions`
                : `${sessions} sessions`;
            return { key: label, className: `metric-tile${state.selectedLabel === label ? " active" : ""}`, html: `
                <span class="metric-label">${esc(label).replace(/\//g, "/<wbr>")}</span>
                <strong class="metric-value">${esc(String(value))}</strong>
                <span class="metric-footer"><span>${esc(footer)}</span>${spark(tileEvents)}</span>
            `, select: () => selectDrilldown(filter, label) };
        }));
    }

    function renderPrimaryPanel(): void {
        const title = state.tab === challengeDiagnosticsTab
            ? "Challenge Activation Funnel"
            : state.tab === sourceQualityTab
                ? "Source Quality Funnel"
                : state.tab === reliabilityDiagnosticsTab
                    ? "Reliability Funnel"
                    : state.tab === reviewDiagnosticsTab
                        ? "Review Handoff Funnel"
                        : state.tab === publicEventsDiagnosticsTab
                            ? "Public Event Funnel"
                            : "Onboarding Funnel";
        el("primaryTitle").textContent = title;
        const events = scopedEvents();
        el("primaryMeta").textContent = `${uniqueSessions(events)} sessions / ${events.length} events`;
        renderFlowSelectors();
        renderFunnel(primaryFunnelDefinitions(), events);
    }

    function primaryFunnelDefinitions(): FunnelDefinition[] {
        return state.tab === challengeDiagnosticsTab
            ? funnelDefs.challenge
            : state.tab === sourceQualityTab
                ? sourceFunnelDefs()
                : state.tab === reliabilityDiagnosticsTab
                    ? reliabilityFunnelDefs()
                    : state.tab === reviewDiagnosticsTab
                        ? funnelDefs.application.slice(10)
                        : state.tab === publicEventsDiagnosticsTab
                            ? eventsFunnelDefs()
                            : funnelDefinitionsFor(state.selectedFlow);
    }

    function renderFlowSelectors(): void {
        const host = el("flowSelectors");
        const flows = state.tab === onboardingDiagnosticsTab ? ["pheno", "bortz", "application"] : [];
        renderDiagnosticButtons(host, flows.map(flow => {
            const events = defaultEvents().filter(e => e.flow === flow);
            const starts = sessionsForNames(events, flow === "application" ? ["proof_flow_opened"] : ["calculator_started"]);
            const started = starts.size;
            const completed = uniqueSessionsFor(events, flow === "application" ? ["application_submit_succeeded"] : ["calculator_result_generated"]);
            const converted = intersectionSize(starts, sessionsForNames(events, flow === "application" ? ["application_submit_succeeded"] : ["calculator_result_generated"]));
            const failed = uniqueSessions(frictionEvents(events));
            const selected = state.selectedFlow === flow;
            return { key: flow, className: `flow-card${selected ? " active" : ""}`, pressed: selected, html: `
                <strong>${flowLabel(flow)}</strong>
                <span class="flow-card-grid">
                    <span>started ${started}</span><span>done ${completed}</span>
                    <span>conv ${percent(converted, started)}</span><span>fail ${failed}</span>
                </span>
            `, select: () => {
                if (state.selectedFlow === flow && !state.selectedFilter && !state.selectedSession && !selectedDecision) return;
                state.selectedFlow = flow;
                state.selectedFilter = null;
                state.selectedSession = null;
                state.selectedLabel = "all events";
                selectedDecision = null;
                renderOutcomeStrip();
                renderPrimaryPanel();
                renderFriction();
                renderDetailSections();
                renderDrilldown();
            } };
        }));
    }

    function renderFunnel(defs: FunnelDefinition[], events: DashboardEvent[]): void {
        const sessions = groupBy(events, event => event.eventName);
        const steps = defs.map(([name, label]) => ({
            name, label, reached: new Set((sessions.get(name) || []).map(event => event.sessionHash))
        }));
        const scale = Math.max(0, ...steps.map(step => step.reached.size));
        const items = steps.map(({ name, label, reached }, index) => {
            const prior = steps[index - 1]?.reached;
            const previous = prior || reached;
            const count = reached.size;
            const converted = intersectionSize(previous, reached);
            const rate = percent(converted, previous.size);
            const drop = previous.size - converted;
            const pressed = state.selectedFilter === name;
            return {
                key: JSON.stringify([state.tab, state.tab === onboardingDiagnosticsTab ? state.selectedFlow : "", name]),
                className: `funnel-row${pressed ? " active" : ""}`, pressed,
                label: `${label}, ${count} reached, ${rate}, drop ${drop}${prior ? ` of ${prior.size} from previous step` : ""}`,
                html: `
                    <span class="funnel-name">${esc(label)}</span>
                    <span class="funnel-bar" aria-hidden="true">
                        <span class="funnel-fill" style="width:${barWidth(count, scale)}%"></span>
                        <span class="funnel-cohort" style="width:${barWidth(prior?.size || 0, scale)}%">
                            <span class="funnel-leak" style="width:${barWidth(drop, previous.size)}%"></span>
                        </span>
                    </span>
                    <span class="funnel-number">${count}</span>
                    <span class="funnel-rate">${rate}</span>
                    <span class="funnel-drop${drop > Math.max(2, previous.size * 0.35) ? " high" : ""}">drop ${drop}</span>`,
                select: () => selectDrilldown(name, label)
            };
        });
        renderDiagnosticButtons(el("primaryFunnel"), items, "No funnel data for the active filters.");
    }

    function frictionStep(event: DashboardEvent): string {
        return event.step || event.errorCode || "general";
    }

    function renderFriction(): void {
        const host = el("frictionRadar");
        const events = frictionEvents(scopedEvents());
        el("frictionMeta").textContent = `${uniqueSessions(events)} affected sessions / ${events.length} events`;
        if (!events.length) {
            renderDiagnosticButtons(host, [], "No friction events for the active filters.");
            return;
        }

        const grouped = groupBy(events, e => JSON.stringify([e.eventName, frictionStep(e)]));
        const rows = Array.from(grouped.entries()).map(([key, items]) => {
            const first = items[0]!;
            return {
                key,
                eventName: first.eventName,
                step: frictionStep(first),
                count: items.length,
                sessions: new Set(items.map(i => i.sessionHash)).size,
                flow: mostCommon(items.map(i => i.flow || "site")),
                error: mostCommon(items.map(i => i.errorCode || i.outcome || "friction"))
            };
        }).sort((a, b) => b.sessions - a.sessions || b.count - a.count).slice(0, 12);

        const group = selectedFrictionGroup();
        renderDiagnosticButtons(host, rows.map(row => {
            const severity = row.sessions >= 10 ? "high" : row.sessions >= 3 ? "med" : "low";
            const pressed = group?.eventName === row.eventName && group.frictionStep === row.step;
            if (pressed) state.selectedLabel = row.error;
            return { key: row.key, pressed, className: `friction-row${pressed ? " active" : ""}`, html: `
                <span class="friction-name">
                    <strong>${esc(row.error)}</strong>
                    <span>${esc(row.flow)} / ${esc(row.step)} / ${esc(row.eventName)}</span>
                </span>
                <span class="friction-count">${row.count} events<br>${row.sessions} sessions</span>
                <span class="friction-severity ${severity}">${severity}</span>
            `, select: () => selectDrilldown({ eventName: row.eventName, frictionStep: row.step }, row.error) };
        }));
    }

    function renderDetailSections(): void {
        const host = el("detailSections");
        const events = scopedEvents();
        if (state.tab === challengeDiagnosticsTab) {
            updateContent(host, [
                detailPanel("Challenge activation", challengeActivationTable(events)),
                detailPanel("Check-in detail", groupedTable(events, ["challenge_practice_checkin_started", "challenge_practice_checkin_submitted", "challenge_scored_checkin_started", "challenge_scored_checkin_submitted", "challenge_scored_checkin_failed"]))
            ].join(""));
            return;
        }
        if (state.tab === sourceQualityTab) {
            updateContent(host, [
                detailPanel("Acquisition quality", sourceQualityTable(events)),
                detailPanel("Campaigns", campaignTable(events)),
                detailPanel("Device split", splitTable(events, e => e.deviceClass || "unknown")),
                detailPanel("First referrers", referrerQualityTable(events))
            ].join(""));
            return;
        }
        if (state.tab === reliabilityDiagnosticsTab) {
            updateContent(host, [
                detailPanel("Error codes", splitTable(frictionEvents(events), e => e.errorCode || e.eventName)),
                detailPanel("Affected components", splitTable(frictionEvents(events), e => e.component || "unknown")),
                detailPanel("Slow steps", slowStepTable(events))
            ].join(""));
            return;
        }
        if (state.tab === reviewDiagnosticsTab) {
            updateContent(host, [
                detailPanel("Review states", groupedTable(events, ["application_review_opened", "application_review_context_found", "application_review_context_missing", "payment_status_checked", "payment_status_failed"])),
                detailPanel("Payment handoff", groupedTable(events, ["payment_offer_stored", "payment_unavailable", "checkout_redirect_started", "payment_status_checked"])),
                detailPanel("Recent sessions", sessionStateTable(events))
            ].join(""));
            return;
        }
        if (state.tab === publicEventsDiagnosticsTab) {
            updateContent(host, [
                detailPanel("Public events", groupedTable(events, ["event_viewed", "event_link_clicked", "homepage_highlight_viewed", "homepage_highlight_clicked"])),
                detailPanel("Profile traffic", groupedTable(events, ["athlete_profile_viewed", "league_viewed"])),
                detailPanel("Social/output", splitTable(events.filter(e => /event|highlight|social/i.test(e.eventName)), e => e.eventName))
            ].join(""));
            return;
        }
        if (state.tab === onboardingDiagnosticsTab && state.selectedFlow === "application") {
            updateContent(host, [
                detailPanel("Application stage completion", applicationStageTable(events)),
                detailPanel("Proof upload", proofUploadTable(events)),
                detailPanel("Handoff integrity", handoffTable(events))
            ].join(""));
            return;
        }
        updateContent(host, [
            detailPanel("Calculator completion sources", calculatorCompletionSourceTable(events)),
            detailPanel("Calculator fields", fieldFrictionTable(events)),
            detailPanel("Proof upload", proofUploadTable(events)),
            detailPanel("Handoff integrity", handoffTable(events))
        ].join(""));
    }

    function releaseMissingSession(selected: DashboardEvent[]): void {
        if (dashboardLoadState === "ready" && state.currentWindowComplete && state.selectedSession &&
            !selected.some(event => event.sessionHash === state.selectedSession))
            state.selectedSession = null;
    }

    function renderDrilldown(explicitEvents?: DashboardEvent[]): void {
        const action = selectedDecision ? decisionEvidence.get(selectedDecision) : undefined;
        if (action) state.selectedLabel = action.label;
        else if (selectedDecision && dashboardLoadState === "ready") {
            selectedDecision = null;
            state.selectedSession = null;
            state.selectedLabel = "all events";
        }
        // A sample focuses the timeline and export, but the other samples stay selectable.
        const selected = explicitEvents || action?.events || selectedEvents();
        releaseMissingSession(selected);
        const session = state.selectedSession || selected[0]?.sessionHash;
        el("drilldownTitle").textContent = state.selectedLabel || "Drilldown";
        const flow = state.tab === onboardingDiagnosticsTab && !action ? state.selectedFlow : state.flow;
        el("drilldownBreadcrumb").textContent = [state.tab, flow === "all" ? "" : flowLabel(flow), state.selectedLabel || "all events"]
            .filter(Boolean).join(" / ");
        const bursts = collapseEventBursts(selected);
        renderSummary(selected, bursts);
        renderSamples(selected, bursts);
        renderTimeline(session, action?.events ?? state.events);
        updateUrl();
    }

    function renderSummary(events: DashboardEvent[], bursts: BurstGroup[]): void {
        const failures = frictionEvents(events).length;
        const median = medianDuration(events);
        const quality = dataQualityStats(events, []);
        const burstCount = bursts.filter(group => group.count > 1).length;
        updateContent(el("drilldownSummary"), `
            <div class="summary-grid">
                ${summaryItem("Events", events.length)}
                ${summaryItem("Sessions", quality.sessions)}
                ${summaryItem("Friction", failures)}
                ${summaryItem("Median duration", median)}
                ${summaryItem("Top source", mostCommon(events.map(acquisitionSource)))}
                ${summaryItem("Top device", mostCommon(events.map(e => e.deviceClass || "unknown")))}
                ${summaryItem("Noisy sessions", quality.noisySessions)}
                ${summaryItem("Burst groups", burstCount)}
            </div>
            <div class="chip-row" style="margin-top:10px">
                ${Array.from(new Set(events.slice(0, 40).map(e => e.flow || "site"))).map(v => `<span class="chip">${esc(v)}</span>`).join("")}
            </div>
        `);
    }

    function renderSamples(events: DashboardEvent[], bursts: BurstGroup[]): void {
        const host = el("eventSamples");
        const rows = bursts.sort((a, b) => b.lastTime - a.lastTime).slice(0, 50);
        renderDiagnosticButtons(host, rows.map(group => ({
            key: group.key, session: group.sessionHash, className: `sample-row${state.selectedSession === group.sessionHash ? " active" : ""}`,
            html: `
                <span class="sample-main"><strong>${esc(group.eventName)}</strong><span>${esc(group.sessionHash)}</span></span>
                <span class="sample-meta">${esc(formatTime(group.last.occurredAtUtc))} / ${esc(group.flow || "site")} / ${esc(group.step || group.component || "-")} / ${esc(group.errorCode || group.outcome || "-")}${burstLabel(group)}</span>
            `, select: () => {
                state.selectedSession = group.sessionHash;
                renderDrilldown(events);
            }
        })), "No event samples.");
    }

    function renderTimeline(sessionHash: string | null | undefined, contextEvents: DashboardEvent[]): void {
        const host = el("sessionTimeline");
        if (!sessionHash) {
            updateContent(host, empty("Select an event sample to inspect an anonymous session timeline."));
            return;
        }
        const rows = contextEvents
            .filter(e => e.sessionHash === sessionHash)
            .sort((a, b) => a.time - b.time);
        if (!rows.length) {
            updateContent(host, empty("No events found for that session."));
            return;
        }
        const started = rows[0]?.time || 0;
        const groups = collapseEventBursts(rows, true);
        updateContent(host, `
            <h3 style="margin-bottom:8px">Session ${esc(sessionHash)}</h3>
            ${groups.map(group => `
                <div class="timeline-row">
                    <span class="timeline-main"><strong>${esc(offset(group.firstTime - started))}</strong><span>${esc(group.eventName)}</span></span>
                    <span class="timeline-meta">${esc(group.route || "-")} / ${esc(group.step || group.component || "-")} / ${esc(group.errorCode || group.outcome || "-")}${metadataChips(group.last.metadata)}${burstLabel(group)}</span>
                </div>
            `).join("")}
        `);
    }

    function decisionScopeEvents(events: DashboardEvent[]): DashboardEvent[] {
        if (state.tab === onboardingDiagnosticsTab) {
            return events.filter(e => ["onboarding", "pheno", "bortz", "application", "challenge"].includes(e.flow || ""));
        }
        return scopeEventsFor(events, state.tab, state.selectedFlow);
    }

    function defaultEvents(): DashboardEvent[] {
        return state.defaultEvents;
    }

    function defaultPreviousEvents(): DashboardEvent[] {
        return state.previousDefaultEvents;
    }

    function scopeEventsFor(events: DashboardEvent[], tab: DashboardTab, selectedFlow: string): DashboardEvent[] {
        events = events.slice();
        if (tab === onboardingDiagnosticsTab) {
            if (selectedFlow === "application") return events.filter(e => e.flow === "application");
            return events.filter(e => e.flow === selectedFlow || e.flow === "onboarding");
        }
        if (tab === challengeDiagnosticsTab) return events.filter(e => e.flow === "challenge");
        if (tab === reliabilityDiagnosticsTab) return frictionEvents(events);
        if (tab === reviewDiagnosticsTab) return events.filter(e => e.flow === "application" || /(?:^|_)(?:application|payment|review)(?:_|$)/.test(e.eventName));
        if (tab === publicEventsDiagnosticsTab) return events.filter(e => /event|highlight|athlete_profile|league/.test(e.eventName));
        return events;
    }

    function decisionLensLabel(): string {
        return state.tab === onboardingDiagnosticsTab ? "onboarding + activation" : state.tab;
    }

    function scopedEvents(): DashboardEvent[] {
        return scopeEventsFor(defaultEvents(), state.tab, state.selectedFlow);
    }

    function exportEvents(): DashboardEvent[] {
        const action = selectedDecision ? decisionEvidence.get(selectedDecision) : undefined;
        const events = action?.events ?? selectedEvents(scopeEventsFor(state.events, state.tab, state.selectedFlow));
        const evidence = state.selectedSession ? events.filter(e => e.sessionHash === state.selectedSession) : events;
        if (!action) return evidence;

        // An investigation can span flows and its page views represent entire bursts.
        // Expand those groups back to the original rows in the dashboard's export order.
        const selected = new Set(evidence);
        const pageViews = new Set(evidence.filter(isPageViewEvent).map(pageViewKey));
        return state.events.filter(event => selected.has(event) || (isPageViewEvent(event) && pageViews.has(pageViewKey(event))));
    }

    function filterEvents(events: DashboardEvent[], filter: EventFilter): DashboardEvent[] {
        if (typeof filter === "string") return events.filter(e => e.eventName === filter);
        if ("frictionStep" in filter)
            return events.filter(e => e.eventName === filter.eventName && isFrictionEvent(e) && frictionStep(e) === filter.frictionStep);
        return events.filter(filter.matches);
    }

    function selectedEvents(events = scopedEvents()): DashboardEvent[] {
        return state.selectedFilter ? filterEvents(events, state.selectedFilter) : events;
    }

    function selectDrilldown(filter: EventFilter | null, label: string, decision: string | null = null): void {
        selectedDecision = decision;
        state.selectedFilter = filter;
        state.selectedSession = null;
        state.selectedLabel = label;
        renderOutcomeStrip();
        renderFriction();
        renderFunnel(primaryFunnelDefinitions(), scopedEvents());
        renderDrilldown();
    }

    function isIgnoredClientError(e: DashboardEvent | null | undefined): boolean {
        if (!e || e.eventName !== "client_error_observed") return false;
        const errorCode = String(e.errorCode || "").trim();
        return errorCode === "ResizeObserver loop completed with undelivered notifications." ||
            errorCode === "ResizeObserver loop completed with undelivered notifications" ||
            errorCode === "ResizeObserver loop limit exceeded";
    }

    function isBenignMissingContextEvent(e: DashboardEvent | null | undefined): boolean {
        if (!e) return false;
        const route = String(e.route || "").toLowerCase();
        if (e.eventName === "proof_flow_missing_handoff") {
            return route === "/apply" || route.startsWith("/apply?") || route.includes("convergence");
        }
        if (e.eventName === "application_review_context_missing") {
            return route.includes("from=proof-upload") || route.includes("from=edit-profile");
        }
        return false;
    }

    function isFrictionEvent(e: DashboardEvent): boolean {
        return !isIgnoredClientError(e) &&
            !isBenignMissingContextEvent(e) &&
            (/failed|failure|missing|rejected|unavailable|invalid|error|blocked/.test(e.eventName) ||
                /failed|missing|error|blocked/.test(e.outcome || "") ||
                !!e.errorCode);
    }

    function frictionEvents(events: DashboardEvent[]): DashboardEvent[] {
        return events.filter(isFrictionEvent);
    }

    function dataQualityStats(events: DashboardEvent[], previous: DashboardEvent[]): {
        events: number;
        sessions: number;
        cleanSessions: number;
        noisySessions: number;
        topSessionEvents: number;
        topSessionShare: number;
        previousEvents: number;
        previousSessions: number;
    } {
        const sessionGroups = groupBy(events, e => e.sessionHash);
        let topSessionEvents = 0;
        let noisySessions = 0;
        for (const items of sessionGroups.values()) {
            topSessionEvents = Math.max(topSessionEvents, items.length);
            if (isNoisySession(items)) noisySessions++;
        }
        return {
            events: events.length,
            sessions: sessionGroups.size,
            cleanSessions: sessionGroups.size - noisySessions,
            noisySessions,
            topSessionEvents,
            topSessionShare: events.length ? topSessionEvents / events.length : 0,
            previousEvents: previous.length,
            previousSessions: uniqueSessions(previous)
        };
    }

    function isNoisySession(events: DashboardEvent[]): boolean {
        if (events.length < 20) return false;
        const counts = new Map<string, number>();
        let pageViews = 0;
        for (const event of events) {
            const key = burstSignature(event);
            const count = (counts.get(key) ?? 0) + (event.collapsedCount || 1);
            if (count >= 20) return true;
            counts.set(key, count);
            if (isPageViewEvent(event)) pageViews++;
        }
        return pageViews >= 20 && pageViews / events.length >= 0.6;
    }

    function isPageViewEvent(event: DashboardEvent): boolean {
        return ["site_page_viewed", "onboarding_entry_viewed", "onboarding_page_viewed", "challenge_page_viewed"].includes(event.eventName);
    }

    function pageViewKey(event: DashboardEvent): string {
        return [event.sessionHash, event.route || ""].join("|");
    }

    function collapseRepeatedPageViewBursts(events: DashboardEvent[]): DashboardEvent[] {
        const collapsed: DashboardEvent[] = [];
        const pageViewsByRoute = new Map<string, CollapsedPageViewEvent>();
        events.slice().sort((a, b) => a.time - b.time).forEach(event => {
            if (!isPageViewEvent(event)) {
                collapsed.push(event);
                return;
            }

            const key = pageViewKey(event);
            const existing = pageViewsByRoute.get(key);
            if (!existing) {
                const copy: CollapsedPageViewEvent = Object.assign({}, event, {
                    collapsedCount: 1,
                    collapsedFirstTime: event.time || 0,
                    collapsedLastTime: event.time || 0,
                    collapsedPageViewPriority: pageViewPriority(event)
                });
                pageViewsByRoute.set(key, copy);
                collapsed.push(copy);
                return;
            }

            existing.collapsedCount += 1;
            if (pageViewPriority(event) > existing.collapsedPageViewPriority) {
                existing.eventName = event.eventName;
                existing.flow = event.flow;
                existing.component = event.component;
                existing.step = event.step;
                existing.outcome = event.outcome;
                existing.errorCode = event.errorCode;
                existing.collapsedPageViewPriority = pageViewPriority(event);
            }
            if ((event.time || 0) >= existing.collapsedLastTime) {
                existing.collapsedLastTime = event.time || 0;
                existing.time = event.time;
                existing.occurredAtUtc = event.occurredAtUtc;
                existing.durationMs = event.durationMs;
            }
        });

        return collapsed.sort((a, b) => b.time - a.time);
    }

    function pageViewPriority(event: DashboardEvent): number {
        if (event.eventName === "challenge_page_viewed") return 4;
        if (event.eventName === "onboarding_entry_viewed") return 3;
        if (event.eventName === "onboarding_page_viewed") return 3;
        if (event.eventName === "site_page_viewed") return 1;
        return 0;
    }

    function collapseEventBursts(events: DashboardEvent[], sequential?: boolean): BurstGroup[] {
        const sorted = events.slice().sort((a, b) => a.time - b.time);
        if (sequential) {
            const groups: BurstGroup[] = [];
            sorted.forEach(event => {
                const key = burstSignature(event);
                const last = groups[groups.length - 1];
                if (last && last.key === key) {
                    addToBurst(last, event);
                } else {
                    groups.push(createBurst(key, event));
                }
            });
            return groups;
        }

        const groups = new Map<string, BurstGroup>();
        sorted.forEach(event => {
            const key = burstSignature(event);
            if (!groups.has(key)) groups.set(key, createBurst(key, event));
            else {
                const group = groups.get(key);
                if (group) addToBurst(group, event);
            }
        });
        return Array.from(groups.values());
    }

    function burstSignature(event: DashboardEvent): string {
        return [
            event.sessionHash,
            event.eventName,
            event.flow || "",
            event.route || "",
            event.component || "",
            event.step || "",
            event.outcome || "",
            event.errorCode || ""
        ].join("|");
    }

    function createBurst(key: string, event: DashboardEvent): BurstGroup {
        const count = event.collapsedCount || 1;
        return {
            key,
            count,
            first: event,
            last: event,
            firstTime: event.collapsedFirstTime || event.time || 0,
            lastTime: event.collapsedLastTime || event.time || 0,
            sessionHash: event.sessionHash,
            eventName: event.eventName,
            flow: event.flow,
            route: event.route,
            component: event.component,
            step: event.step,
            outcome: event.outcome,
            errorCode: event.errorCode
        };
    }

    function addToBurst(group: BurstGroup, event: DashboardEvent): void {
        const count = event.collapsedCount || 1;
        const firstTime = event.collapsedFirstTime || event.time || 0;
        const lastTime = event.collapsedLastTime || event.time || 0;
        group.count += count;
        if (firstTime < group.firstTime) {
            group.first = event;
            group.firstTime = firstTime;
        }
        if (lastTime >= group.lastTime) {
            group.last = event;
            group.lastTime = lastTime;
        }
    }

    function burstLabel(group: BurstGroup | null | undefined): string {
        if (!group || group.count <= 1) return "";
        const span = Math.max(0, group.lastTime - group.firstTime);
        return ` / burst x${group.count}${span >= 60000 ? ` over ${timeSpan(span)}` : ""}`;
    }

    function timeSpan(value: unknown): string {
        const totalMinutes = Math.max(1, Math.round((Number(value) || 0) / 60000));
        if (totalMinutes < 60) return `${totalMinutes}m`;
        const hours = totalMinutes / 60;
        if (hours < 24) return `${hours.toFixed(hours >= 10 ? 0 : 1)}h`;
        const days = hours / 24;
        return `${days.toFixed(days >= 10 ? 0 : 1)}d`;
    }

    function sessionsForNames(events: DashboardEvent[], names: string[]): Set<string> {
        return new Set<string>(events.filter(e => names.includes(e.eventName)).map(e => e.sessionHash));
    }

    function sessionsForFunnelStep(events: DashboardEvent[], flow: string, name: string): Set<string> {
        return new Set(events.filter(e => e.eventName === name && e.flow === flow).map(e => e.sessionHash));
    }

    function difference(left: ReadonlySet<string>, right: ReadonlySet<string>): Set<string> {
        const missing = new Set(left);
        right.forEach(item => missing.delete(item));
        return missing;
    }

    function intersectionSize(left: ReadonlySet<string>, right: ReadonlySet<string>): number {
        let count = 0;
        left.forEach(item => {
            if (right.has(item)) count++;
        });
        return count;
    }

    function sessionsMissing(events: DashboardEvent[], startNames: string[], finishNames: string[]): Set<string> {
        return difference(sessionsForNames(events, startNames), sessionsForNames(events, finishNames));
    }

    function missingRate(events: DashboardEvent[], startNames: string[], finishNames: string[]): number | null {
        const starts = sessionsForNames(events, startNames);
        if (!starts.size) return null;
        return difference(starts, sessionsForNames(events, finishNames)).size / starts.size;
    }

    function frictionSessionRate(events: DashboardEvent[]): number {
        const sessions = uniqueSessions(events);
        if (!sessions) return 0;
        return uniqueSessions(frictionEvents(events)) / sessions;
    }

    function percentNumber(value: unknown): string {
        const numericValue = Number(value);
        if (!Number.isFinite(numericValue)) return "0%";
        return `${Math.round(numericValue * 100)}%`;
    }

    function severityFor(rate: number, count: number): string {
        if (rate >= 0.6 || count >= 10) return "high";
        if (rate >= 0.35 || count >= 4) return "med";
        return "low";
    }

    function confidenceFor(currentSessions: number, previousSessions: number): string {
        const total = (Number(currentSessions) || 0) + (Number(previousSessions) || 0);
        if (total >= 30 && currentSessions >= 10) return "high";
        if (total >= 10 && currentSessions >= 4) return "medium";
        return "low";
    }

    function trendPhrase(current: unknown, previous: unknown, higherIsBad: boolean): string {
        if (previous === null || previous === undefined || !Number.isFinite(Number(previous))) return "trend sparse";
        const numericCurrent = Number(current) || 0;
        const numericPrevious = Number(previous) || 0;
        const delta = numericCurrent - numericPrevious;
        if (Math.abs(delta) < 0.03) return "flat";
        const bad = higherIsBad ? delta > 0 : delta < 0;
        return bad ? "worse vs previous" : "better vs previous";
    }

    function trendScore(trend: string): number {
        if (trend === "worse vs previous") return 18;
        if (trend === "trend sparse") return -4;
        if (trend === "better vs previous") return -8;
        return 0;
    }

    function flowPriority(flow: string): number {
        if (flow === "application") return 14;
        if (flow === "pheno" || flow === "bortz") return 12;
        if (flow === "challenge") return 10;
        return 0;
    }

    function friendlyEvent(eventName: string): string {
        return String(eventName || "event").replace(/_/g, " ");
    }

    function hypothesisFor(eventName: string): string {
        if (/validation/.test(eventName)) return "The field expectation, default, or browser validation state is unclear.";
        if (/missing_handoff|context_missing/.test(eventName)) return "Browser storage or handoff recovery is failing for some sessions.";
        if (/proof|upload|file_rejected/.test(eventName)) return "File type, file size, camera, or PDF processing may be blocking submission.";
        if (/rank_preview/.test(eventName)) return "Rank preview latency or API failure may be weakening result confidence.";
        if (/payment|checkout/.test(eventName)) return "Payment handoff or recovery may be interrupting continuation.";
        if (/challenge_.*signup|practice|checkin/.test(eventName)) return "Challenge activation may not make the next required action obvious.";
        if (/calculator_continue|biomarker_handoff/.test(eventName)) return "The result-to-application transition may not be durable enough.";
        return "This step is behaving worse than nearby steps or segments.";
    }

    function actionFor(eventName: string): string {
        if (/validation/.test(eventName)) return "Inspect field-level failures, then adjust labels, defaults, or validation recovery.";
        if (/missing_handoff|context_missing/.test(eventName)) return "Inspect affected timelines and add a visible recovery path for missing context.";
        if (/proof|upload|file_rejected/.test(eventName)) return "Compare failed uploads by device and file bucket, then improve upload guidance or fallback handling.";
        if (/rank_preview/.test(eventName)) return "Check API latency/failures and keep the result state useful when preview is unavailable.";
        if (/payment|checkout/.test(eventName)) return "Verify handoff state, failure copy, and retry paths before changing payment logic.";
        if (/challenge_.*signup|practice|checkin/.test(eventName)) return "Inspect signup-to-practice sessions and sharpen the first check-in call to action.";
        if (/calculator_continue|biomarker_handoff/.test(eventName)) return "Inspect stopped calculator sessions and harden the continue/handoff state.";
        return "Open supporting sessions and compare the failing step against healthier cohorts.";
    }

    function countMatching(events: DashboardEvent[], names: string[]): number {
        if (!names.length) return 0;
        return events.filter(e => names.includes(e.eventName)).length;
    }

    function uniqueSessionsFor(events: DashboardEvent[], names: string[]): number {
        const filtered = names && names.length ? events.filter(e => names.includes(e.eventName)) : events;
        return new Set(filtered.map(e => e.sessionHash)).size;
    }

    function metadataValue(event: DashboardEvent | null | undefined, key: string): string {
        if (!event || !event.metadata || !Object.prototype.hasOwnProperty.call(event.metadata, key)) return "";
        return String(Reflect.get(event.metadata, key) || "");
    }

    function calculatorEntryMode(event: DashboardEvent): string {
        return metadataValue(event, "entryMode") || "standard";
    }

    function completionSource(event: DashboardEvent): string {
        return metadataValue(event, "completionSource") || "legacy";
    }

    function completionSourceLabel(source: string): string {
        const normalized = String(source || "legacy").toLowerCase();
        if (normalized === "pageshow") return "page restore";
        return normalized || "legacy";
    }

    function isAutomaticCompletion(event: DashboardEvent): boolean {
        const source = completionSource(event).toLowerCase();
        return source === "initial" || source === "autofill" || source === "pageshow";
    }

    function isLateCompletion(event: DashboardEvent): boolean {
        const source = completionSource(event).toLowerCase();
        return source === "submit" || source === "result";
    }

    function isManualCompletion(event: DashboardEvent): boolean {
        const source = completionSource(event).toLowerCase();
        return source === "change" || source === "input";
    }

    function completionSourceClass(source: string): string {
        source = String(source || "legacy").toLowerCase();
        if (source === "initial" || source === "autofill" || source === "pageshow" || source === "page restore") return "auto";
        if (source === "submit" || source === "result") return "late";
        if (source === "change" || source === "input") return "manual";
        return "legacy";
    }

    function firstEntryMode(events: DashboardEvent[]): string {
        return events.map(calculatorEntryMode).find(mode => mode && mode !== "standard") || "standard";
    }

    function calculatorCompletionSourceTable(events: DashboardEvent[]): string {
        const completions = events.filter(e => e.eventName === "calculator_field_completed");
        if (!completions.length) return empty("No calculator completion-source events yet.");

        const eventsBySession = groupBy(events, e => e.sessionHash);
        const sessions = Array.from(groupBy(completions, e => e.sessionHash).entries()).map(([sessionHash, items]) => {
            const sessionEvents = eventsBySession.get(sessionHash) || items;
            return {
                entryMode: firstEntryMode(sessionEvents.concat(items)),
                source: completionSourceLabel(mostCommon(items.map(completionSource))),
                flow: mostCommon(sessionEvents.map(e => e.flow || "site")),
                fields: items.length,
                allFields: sessionEvents.some(e => e.eventName === "calculator_all_required_fields_completed"),
                result: sessionEvents.some(e => e.eventName === "calculator_result_generated")
            };
        });

        const rows = Array.from(groupBy(sessions, s => `${s.entryMode}|${s.source}`).entries())
            .map(([key, items]) => {
                const [entryMode = "standard", source = "legacy"] = key.split("|");
                const fields = items.reduce((sum, item) => sum + item.fields, 0);
                return {
                    entryMode,
                    source,
                    sessions: items.length,
                    fields,
                    allFields: items.filter(item => item.allFields).length,
                    results: items.filter(item => item.result).length,
                    flow: flowLabel(mostCommon(items.map(item => item.flow)))
                };
            })
            .sort((a, b) => b.results - a.results || b.sessions - a.sessions || b.fields - a.fields)
            .slice(0, 12);

        const maxFields = Math.max(1, ...rows.map(row => row.fields));
        return `
            <div class="source-visual-list">
                ${completionLegend()}
                ${rows.map(row => {
                    const sourceClass = completionSourceClass(row.source);
                    return `
                        <div class="source-visual-row">
                            <div class="source-identity">
                                <strong>${esc(row.entryMode)} / ${esc(row.source)}</strong>
                                <span>
                                    <span class="source-pill entry">${esc(row.entryMode)}</span>
                                    <span class="source-pill ${escAttr(sourceClass)}">${esc(row.source)}</span>
                                    <span class="source-pill flow">${esc(row.flow)}</span>
                                </span>
                            </div>
                            <div class="visual-meter" title="${escAttr(`${row.fields} completed required fields`)}">
                                <span class="visual-meter-fill ${escAttr(sourceClass)}" style="width:${barWidth(row.fields, maxFields)}%"></span>
                            </div>
                            <div class="source-metrics">
                                ${metricChip(row.sessions, "sessions")}
                                ${metricChip(row.fields, "fields")}
                                ${metricChip(row.allFields, "all")}
                                ${metricChip(row.results, "results")}
                            </div>
                        </div>
                    `;
                }).join("")}
            </div>
        `;
    }

    function fieldFrictionTable(events: DashboardEvent[]): string {
        const relevant = events.filter(e => /^calculator_field_|calculator_validation_failed/.test(e.eventName));
        if (!relevant.length) return empty("No calculator field events yet.");
        const rows = Array.from(groupBy(relevant, e => e.step || "unknown").entries()).map(([field, items]) => {
            const completions = items.filter(e => e.eventName === "calculator_field_completed");
            const auto = completions.filter(isAutomaticCompletion).length;
            const late = completions.filter(isLateCompletion).length;
            const manual = completions.filter(isManualCompletion).length;
            const failed = countMatching(items, ["calculator_validation_failed"]);
            return {
                field,
                touched: countMatching(items, ["calculator_field_touched"]),
                completed: completions.length,
                manual,
                auto,
                late,
                legacy: Math.max(0, completions.length - manual - auto - late),
                failed,
                top: failed
                    ? mostCommon(items.filter(i => i.eventName === "calculator_validation_failed").map(i => i.errorCode || i.outcome || "-"))
                    : mostCommon(completions.map(e => completionSourceLabel(completionSource(e))))
            };
        }).sort((a, b) => b.failed - a.failed || b.late - a.late || b.auto - a.auto || b.touched - a.touched).slice(0, 12);
        return `
            <div class="field-visual-list">
                ${completionLegend(true)}
                ${rows.map(row => {
                    const total = Math.max(1, row.manual + row.auto + row.late + row.legacy + row.failed);
                    return `
                        <div class="field-visual-row">
                            <div class="field-visual-head">
                                <strong>${esc(row.field)}</strong>
                                <span>${esc(row.top)}</span>
                            </div>
                            <div class="stacked-bar" title="${escAttr(`${row.completed} completed, ${row.failed} failed`)}">
                                ${barSegment(row.manual, total, "manual", "manual")}
                                ${barSegment(row.auto, total, "auto", "auto")}
                                ${barSegment(row.late, total, "late", "late")}
                                ${barSegment(row.legacy, total, "legacy", "legacy")}
                                ${barSegment(row.failed, total, "failed", "failed")}
                            </div>
                            <div class="field-metrics">
                                ${metricChip(row.touched, "touch")}
                                ${metricChip(row.completed, "done")}
                                ${metricChip(row.auto, "auto")}
                                ${metricChip(row.late, "late")}
                                ${metricChip(row.failed, "fail")}
                            </div>
                        </div>
                    `;
                }).join("")}
            </div>
        `;
    }

    function completionLegend(includeFailed?: boolean): string {
        const entries: [className: string, label: string][] = [
            ["manual", "Manual"],
            ["auto", "Auto"],
            ["late", "Late"],
            ["legacy", "Legacy"]
        ];
        if (includeFailed) entries.push(["failed", "Failed"]);
        return `<div class="visual-legend">${entries.map(([key, label]) => `<span><i class="${escAttr(key)}"></i>${esc(label)}</span>`).join("")}</div>`;
    }

    function metricChip(value: unknown, label: string): string {
        return `<span class="metric-chip"><strong>${esc(String(value))}</strong>${esc(label)}</span>`;
    }

    function barWidth(value: unknown, total: unknown): number {
        const numericValue = numberValue(value);
        const numericTotal = numberValue(total);
        if (numericValue <= 0 || numericTotal <= 0) return 0;
        return Math.min(100, Math.max(0, numericValue / numericTotal * 100));
    }

    function barSegment(value: unknown, total: unknown, className: string, label: string): string {
        const numericValue = Number(value) || 0;
        if (numericValue <= 0) return "";
        return `<span class="${escAttr(className)}" style="width:${barWidth(numericValue, total)}%" title="${escAttr(`${numericValue} ${label}`)}"></span>`;
    }

    function proofUploadTable(events: DashboardEvent[]): string {
        const names = ["proof_upload_clicked", "proof_camera_clicked", "proof_files_selected", "proof_file_rejected", "proof_processing_succeeded", "proof_processing_failed"];
        const relevant = events.filter(e => names.includes(e.eventName));
        if (!relevant.length) return empty("No proof upload events yet.");
        return groupedTable(relevant, names);
    }

    function applicationStageTable(events: DashboardEvent[]): string {
        const stages: FunnelDefinition[] = [
            ["identity", "Identity"],
            ["motivation", "Motivation"],
            ["price-and-privacy", "Price and privacy"],
            ["profile-picture", "Profile picture"],
            ["proof", "Proof"],
            ["final-details", "Final details"],
            ["contact-email", "Contact email"]
        ];
        const stageEvents = events.filter(e => e.eventName === "application_stage_reached");
        if (!stageEvents.length) return empty("No application stage data yet.");

        const firstStep = stages[0]?.[0];
        const firstSessions = new Set(stageEvents.filter(e => e.step === firstStep).map(e => e.sessionHash));
        if (!firstSessions.size) return empty("No application stage data yet.");

        const rows = stages.map(([step, label]) => {
            const reached = new Set(stageEvents
                .filter(e => e.step === step && firstSessions.has(e.sessionHash))
                .map(e => e.sessionHash));
            return { label, count: reached.size };
        });
        const submitted = new Set(events
            .filter(e => e.eventName === "application_submit_succeeded" && firstSessions.has(e.sessionHash))
            .map(e => e.sessionHash));
        rows.push({ label: "Submitted", count: submitted.size });

        return table(["Stage", "Reached", "Stopped before next", "Share of starters"], rows.map((row, index) => {
            const nextCount = rows[index + 1]?.count;
            return [
                row.label,
                row.count,
                nextCount === undefined ? "-" : Math.max(0, row.count - nextCount),
                percent(row.count, firstSessions.size)
            ];
        }));
    }

    function handoffTable(events: DashboardEvent[]): string {
        const relevant = events.filter(e => /handoff|context|payment_offer|browser_storage|review/.test(e.eventName));
        if (!relevant.length) return empty("No handoff events yet.");
        return splitTable(relevant, e => e.eventName);
    }

    function challengeActivationTable(events: DashboardEvent[]): string {
        return groupedTable(events, [
            "challenge_signup_started",
            "challenge_signup_succeeded",
            "challenge_participant_page_opened",
            "challenge_practice_checkin_submitted",
            "challenge_scored_checkin_submitted"
        ]);
    }

    function sourceQualityTable(events: DashboardEvent[]): string {
        const rows: [string, number, number, number, number, number][] = Array.from(groupBy(events, acquisitionSource).entries()).map(([source, items]) => {
            const results = uniqueSessionsFor(items, ["calculator_result_generated"]);
            const applications = uniqueSessionsFor(items, ["application_submit_succeeded"]);
            const challenge = uniqueSessionsFor(items, ["challenge_scored_checkin_submitted"]);
            const quality = applications * 5 + challenge * 4 + results;
            return [source, uniqueSessions(items), results, applications, challenge, quality] as [string, number, number, number, number, number];
        }).sort((a, b) => b[5] - a[5]);
        return table(["Source", "Sessions", "Results", "Submissions", "Challenge", "Quality"], rows.slice(0, 12));
    }

    function referrerQualityTable(events: DashboardEvent[]): string {
        const rows = Array.from(groupBy(events, firstReferrer).entries()).map(([referrer, items]) => [
            referrer,
            uniqueSessions(items),
            uniqueSessionsFor(items, ["application_submit_succeeded"])
        ] as [string, number, number]).sort((a, b) => b[2] - a[2] || b[1] - a[1]);
        return table(["Referrer", "Sessions", "Submissions"], rows.slice(0, 12));
    }

    function campaignTable(events: DashboardEvent[]): string {
        const rows: [string, number, string, number, number][] = Array.from(groupBy(events, campaignLabel).entries())
            .filter(([campaign]) => campaign !== "none")
            .map(([campaign, items]) => [
                campaign,
                uniqueSessions(items),
                mostCommon(items.map(acquisitionSource)),
                uniqueSessionsFor(items, ["calculator_result_generated"]),
                uniqueSessionsFor(items, ["application_submit_succeeded", "challenge_signup_succeeded"])
            ] as [string, number, string, number, number])
            .sort((a, b) => b[1] - a[1] || b[4] - a[4])
            .slice(0, 12);
        return rows.length ? table(["Campaign", "Sessions", "Top source", "Results", "Conversions"], rows) : empty("No campaign-tagged sessions yet.");
    }

    function slowStepTable(events: DashboardEvent[]): string {
        const rows = events.filter(e => Number(e.durationMs) > 5000)
            .sort((a, b) => Number(b.durationMs) - Number(a.durationMs))
            .slice(0, 12)
            .map(e => [e.eventName, e.step || e.component || "-", ms(e.durationMs), e.sessionHash]);
        return rows.length ? table(["Event", "Step", "Duration", "Session"], rows) : empty("No slow events over 5s.");
    }

    function sessionStateTable(events: DashboardEvent[]): string {
        const rows = Array.from(groupBy(events, e => e.sessionHash).entries()).map(([session, items]) => {
            const sorted = items.slice().sort((a, b) => b.time - a.time);
            const last = sorted[0]!;
            return [session, last.eventName, last.outcome || "-", formatTime(last.occurredAtUtc)];
        }).slice(0, 12);
        return rows.length ? table(["Session", "Last event", "State", "Time"], rows) : empty("No review sessions yet.");
    }

    function groupedTable(events: DashboardEvent[], names: string[]): string {
        const rows = names.map(name => {
            const items = events.filter(e => e.eventName === name);
            return [name, items.length, new Set(items.map(i => i.sessionHash)).size, mostCommon(items.map(acquisitionSource))] as [string, number, number, string];
        }).filter(r => r[1] > 0);
        return rows.length ? table(["Event", "Events", "Sessions", "Top source"], rows) : empty("No matching events yet.");
    }

    function splitTable(events: DashboardEvent[], picker: (event: DashboardEvent) => string): string {
        const rows = Array.from(groupBy(events, picker).entries())
            .map(([key, items]) => [key || "unknown", items.length, new Set(items.map(i => i.sessionHash)).size] as [string, number, number])
            .sort((a, b) => b[1] - a[1])
            .slice(0, 12);
        return rows.length ? table(["Segment", "Events", "Sessions"], rows) : empty("No data for this split.");
    }

    function sourceFunnelDefs(): FunnelDefinition[] {
        return [["site_page_viewed", "Site viewed"], ["calculator_result_generated", "Calculator result"], ["application_submit_succeeded", "Application submitted"], ["challenge_signup_succeeded", "Challenge signup"], ["challenge_scored_checkin_submitted", "Scored check-in"]];
    }

    function reliabilityFunnelDefs(): FunnelDefinition[] {
        return [["client_error_observed", "Client errors"], ["api_request_failed", "API failures"], ["calculator_validation_failed", "Calculator validation"], ["rank_preview_failed", "Rank preview failed"], ["application_submit_failed", "Application submit failed"], ["challenge_signup_failed", "Challenge signup failed"], ["challenge_scored_checkin_failed", "Check-in failed"]];
    }

    function eventsFunnelDefs(): FunnelDefinition[] {
        return [["homepage_highlight_viewed", "Highlight viewed"], ["homepage_highlight_clicked", "Highlight clicked"], ["event_viewed", "Event viewed"], ["event_link_clicked", "Event link clicked"], ["athlete_profile_viewed", "Athlete profile"], ["league_viewed", "League viewed"]];
    }

    function normalizeEvent(event: RawDashboardEvent): DashboardEvent {
        const referrerDomain = event.referrerDomain || "";
        return Object.assign({}, event, {
            eventName: event.eventName || "",
            sessionHash: event.sessionHash || "S-UNKNOWN",
            referrerDomain,
            source: effectiveSource(event.source, referrerDomain),
            landingRoute: event.landingRoute || "",
            firstReferrerDomain: event.firstReferrerDomain || "",
            firstSource: event.firstSource
                ? effectiveSource(event.firstSource, event.firstReferrerDomain)
                : effectiveSource(event.source, referrerDomain),
            firstCampaign: event.firstCampaign || "",
            firstUtmSource: event.firstUtmSource || "",
            firstUtmMedium: event.firstUtmMedium || "",
            firstUtmCampaign: event.firstUtmCampaign || "",
            firstUtmTerm: event.firstUtmTerm || "",
            firstUtmContent: event.firstUtmContent || "",
            metadata: event.metadata || {},
            time: Date.parse(event.occurredAtUtc || "") || 0
        });
    }

    function normalizeTrafficSummary(summary: RawTrafficSummary | null | undefined): TrafficSummary {
        summary = summary && typeof summary === "object" ? summary : {};
        return {
            totals: normalizeTrafficTotals(summary.totals),
            previousTotals: normalizeTrafficTotals(summary.previousTotals),
            cleanTotals: normalizeTrafficTotals(summary.cleanTotals),
            quality: normalizeTrafficQuality(summary.quality),
            daily: normalizeTrafficRows(summary.daily, row => ({
                day: row.day || "",
                sessions: numberValue(row.sessions),
                pageViews: numberValue(row.pageViews),
                events: numberValue(row.events),
                successSessions: numberValue(row.successSessions),
                successActions: numberValue(row.successActions)
            })),
            topPages: normalizeTrafficRows(summary.topPages, row => ({
                route: row.route || "unknown",
                sessions: numberValue(row.sessions),
                pageViews: numberValue(row.pageViews)
            })),
            sources: normalizeTrafficRows(summary.sources, normalizeTrafficBreakdown),
            referrers: normalizeTrafficRows(summary.referrers, normalizeTrafficBreakdown),
            devices: normalizeTrafficRows(summary.devices, normalizeTrafficBreakdown),
            browsers: normalizeTrafficRows(summary.browsers, normalizeTrafficBreakdown),
            outcomes: normalizeTrafficOutcomes(summary.outcomes)
        };
    }

    function normalizeTrafficOutcomes(outcomes: RawTrafficOutcomes | null | undefined): TrafficOutcomes {
        return {
            actions: numberValue(outcomes?.actions),
            sessions: numberValue(outcomes?.sessions),
            calculatorResults: numberValue(outcomes?.calculatorResults),
            newApplications: numberValue(outcomes?.newApplications),
            challengeSignups: numberValue(outcomes?.challengeSignups),
            resultUploads: numberValue(outcomes?.resultUploads),
            profileEdits: numberValue(outcomes?.profileEdits),
            unknownSubmissions: numberValue(outcomes?.unknownSubmissions)
        };
    }

    function normalizeTrafficTotals(totals: RawTrafficTotals | null | undefined): TrafficTotals {
        totals = totals && typeof totals === "object" ? totals : {};
        return {
            sessions: numberValue(totals.sessions),
            pageViews: numberValue(totals.pageViews),
            events: numberValue(totals.events)
        };
    }

    function normalizeTrafficRows<TInput, TOutput>(
        rows: TInput[] | null | undefined,
        mapper: (row: TInput) => TOutput
    ): TOutput[] {
        return Array.isArray(rows) ? rows.map(mapper) : [];
    }

    function normalizeTrafficBreakdown(row: RawTrafficBreakdown): TrafficBreakdown {
        return {
            label: row.label || "unknown",
            sessions: numberValue(row.sessions),
            pageViews: numberValue(row.pageViews),
            events: numberValue(row.events)
        };
    }

    function normalizeTrafficQuality(quality: RawTrafficQuality | null | undefined): TrafficQuality {
        quality = quality && typeof quality === "object" ? quality : {};
        return {
            rawSessions: numberValue(quality.rawSessions),
            cleanSessions: numberValue(quality.cleanSessions),
            noisySessions: numberValue(quality.noisySessions),
            topSessionEvents: numberValue(quality.topSessionEvents),
            topSessionShare: numberValue(quality.topSessionShare),
            repeatedPageViewSessions: numberValue(quality.repeatedPageViewSessions),
            pageViewDominantSessions: numberValue(quality.pageViewDominantSessions),
            noisyPageViews: numberValue(quality.noisyPageViews),
            noisyPageViewShare: numberValue(quality.noisyPageViewShare)
        };
    }

    function emptyTrafficSummary(): TrafficSummary {
        return {
            totals: emptyTrafficTotals(),
            previousTotals: emptyTrafficTotals(),
            cleanTotals: emptyTrafficTotals(),
            quality: emptyTrafficQuality(),
            daily: [],
            topPages: [],
            sources: [],
            referrers: [],
            devices: [],
            browsers: [],
            outcomes: normalizeTrafficOutcomes(null)
        };
    }

    function emptyTrafficTotals(): TrafficTotals {
        return { sessions: 0, pageViews: 0, events: 0 };
    }

    function emptyTrafficQuality(): TrafficQuality {
        return {
            rawSessions: 0,
            cleanSessions: 0,
            noisySessions: 0,
            topSessionEvents: 0,
            topSessionShare: 0,
            repeatedPageViewSessions: 0,
            pageViewDominantSessions: 0,
            noisyPageViews: 0,
            noisyPageViewShare: 0
        };
    }

    function numberValue(value: unknown): number {
        const numericValue = Number(value);
        return Number.isFinite(numericValue) ? numericValue : 0;
    }

    function effectiveSource(source: string | null | undefined, referrerDomain: string | null | undefined): string {
        return source || "direct";
    }

    function acquisitionSource(event: DashboardEvent): string {
        return event.firstSource || event.source || "direct";
    }

    function firstReferrer(event: DashboardEvent): string {
        return event.firstReferrerDomain || (event.landingRoute
            ? acquisitionSource(event)
            : event.referrerDomain || acquisitionSource(event));
    }

    function campaignLabel(event: DashboardEvent): string {
        return event.firstCampaign
            || event.firstUtmCampaign
            || event.firstUtmSource
            || "none";
    }

    function isInternalReferrer(referrerDomain: string | null | undefined): boolean {
        if (!referrerDomain) return false;
        const normalized = String(referrerDomain).toLowerCase().replace(/^www\./, "");
        return normalized === "longevityworldcup.com";
    }

    function table(headers: readonly string[], rows: readonly (readonly unknown[])[]): string {
        return `
            <div class="table-scroll" tabindex="0" role="region" aria-label="${escAttr(headers.join(", "))}"><table class="compact-table">
                <thead><tr>${headers.map(h => `<th>${esc(h)}</th>`).join("")}</tr></thead>
                <tbody>${rows.map(row => `<tr>${row.map(cell => `<td>${esc(String(cell ?? ""))}</td>`).join("")}</tr>`).join("")}</tbody>
            </table></div>
        `;
    }

    function detailPanel(title: string, content: string): string {
        return `<section class="detail-panel"><div class="panel-heading"><h2>${esc(title)}</h2></div>${content}</section>`;
    }

    function summaryItem(label: string, value: unknown): string {
        return `<div class="summary-item"><span>${esc(label)}</span><strong>${esc(String(value))}</strong></div>`;
    }

    function spark(events: DashboardEvent[], names?: string[]): string {
        const buckets = Array.from({ length: 7 }, () => 0);
        const now = Date.now();
        const day = 24 * 60 * 60 * 1000;
        const filtered = names && names.length ? events.filter(e => names.includes(e.eventName)) : events;
        filtered.forEach(e => {
            const index = 6 - Math.floor((now - e.time) / day);
            if (index >= 0 && index < buckets.length) {
                buckets[index] = (buckets[index] ?? 0) + 1;
            }
        });
        const max = Math.max(1, ...buckets);
        return `<span class="spark" aria-hidden="true">${buckets.map(v => `<span style="height:${Math.max(2, Math.round((v / max) * 18))}px"></span>`).join("")}</span>`;
    }

    function groupBy<TItem>(items: TItem[], picker: (item: TItem) => string | null | undefined): Map<string, TItem[]> {
        const map = new Map<string, TItem[]>();
        items.forEach(item => {
            const key = picker(item) || "unknown";
            const group = map.get(key);
            if (group) group.push(item);
            else map.set(key, [item]);
        });
        return map;
    }

    function mostCommon(values: (string | null | undefined)[]): string {
        const map = new Map<string, number>();
        values.filter((value): value is string => Boolean(value)).forEach(v => map.set(v, (map.get(v) || 0) + 1));
        return Array.from(map.entries()).sort((a, b) => b[1] - a[1])[0]?.[0] || "-";
    }

    function medianDuration(events: DashboardEvent[]): string {
        const values = events.map(e => e.durationMs)
            .filter((value): value is number => Number.isFinite(value))
            .sort((a, b) => a - b);
        if (!values.length) return "-";
        const middle = Math.floor(values.length / 2);
        return ms(values.length % 2 ? values[middle] : (values[middle - 1]! + values[middle]!) / 2);
    }

    function percent(value: number, total: number): string {
        if (!total) return "0%";
        return `${Math.round((value / total) * 100)}%`;
    }

    function ratio(value: unknown, total: unknown): number {
        const numericTotal = Number(total) || 0;
        return numericTotal ? (Number(value) || 0) / numericTotal : 0;
    }

    function formatNumber(value: unknown): string {
        // Match the shared chart counter's grouping and decimal convention.
        return numberValue(value).toLocaleString("en-US");
    }

    function signedNumber(value: unknown): string {
        const numericValue = Number(value) || 0;
        if (numericValue === 0) return "0";
        return `${numericValue > 0 ? "+" : "-"}${formatNumber(Math.abs(numericValue))}`;
    }

    function formatDay(value: string): string {
        const date = new Date(`${value}T00:00:00Z`);
        if (Number.isNaN(date.getTime())) return value || "-";
        return date.toLocaleDateString(undefined, { month: "short", day: "numeric", timeZone: "UTC" });
    }

    function sessionCountsBy(events: DashboardEvent[], key: (event: DashboardEvent) => string): Map<string, number> {
        return new Map(Array.from(groupBy(events, key), ([label, items]) => [label, uniqueSessions(items)]));
    }

    function uniqueSessions(items: DashboardEvent[]): number {
        return new Set(items.map(i => i.sessionHash)).size;
    }

    function ms(value: unknown): string {
        const numericValue = Number(value);
        if (!Number.isFinite(numericValue)) return "-";
        if (numericValue < 1000) return `${Math.round(numericValue)}ms`;
        return `${(numericValue / 1000).toFixed(1)}s`;
    }

    function offset(value: unknown): string {
        const numericValue = Math.max(0, Number(value) || 0);
        const total = Math.floor(numericValue / 1000);
        const min = Math.floor(total / 60);
        const sec = total % 60;
        return `${String(min).padStart(2, "0")}:${String(sec).padStart(2, "0")}`;
    }

    function metadataChips(metadata: object | null | undefined): string {
        const entries = Object.entries(metadata || {}).slice(0, 4);
        if (!entries.length) return "";
        return ` / ${entries.map(([k, v]) => `${k}=${v}`).join(" / ")}`;
    }

    function formatTime(value: string | number | Date | null | undefined): string {
        if (value === null || value === undefined) return "-";
        const date = value instanceof Date ? new Date(value.getTime()) : new Date(value);
        if (Number.isNaN(date.getTime())) return "-";
        return date.toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" });
    }

    function flowLabel(flow: string | null | undefined): string {
        return flow === "pheno" ? "pheno age" : flow === "bortz" ? "bortz age" : flow === "challenge" ? "Challenge" : flow === "application" ? "application" : flow === "onboarding" ? "onboarding" : "all";
    }

    function setStatus(message: string, error?: boolean): void {
        ++statusVersion;
        const host = el("statsStatus");
        host.textContent = message;
        host.classList.toggle("error", !!error);
    }

    async function exportCsv(): Promise<void> {
        if (!canViewEvents || dashboardLoadState !== "ready") return;
        if (!state.currentWindowComplete) {
            const load = beginLoad();
            setDashboardLoadState("loading");
            setStatus(`Loading the complete ${selectedRangeLabel()} event window for export...`);
            try {
                const events = await loadCompleteEventWindow(
                    state.events,
                    state.eventsPage,
                    state.filters,
                    false,
                    load.signal);
                if (load.signal.aborted) return;
                state.events = events;
                state.defaultEvents = collapseRepeatedPageViewBursts(events);
                state.currentWindowComplete = true;
                state.eventsPage = { hasMore: false, nextCursor: null };
                setDashboardLoadState("ready");
            } catch (error) {
                if (load.signal.aborted) return;
                setDashboardLoadState("ready");
                setStatus(`The complete event window could not be exported: ${errorMessage(error)}.`, true);
                return;
            }
        }

        const events = exportEvents();
        const headers: (keyof RawDashboardEvent)[] = ["occurredAtUtc", "sessionHash", "actorHash", "eventName", "flow", "route", "component", "step", "outcome", "errorCode", "durationMs", "deviceClass", "browserFamily", "referrerDomain", "source", "landingRoute", "firstReferrerDomain", "firstSource", "firstCampaign", "firstUtmSource", "firstUtmMedium", "firstUtmCampaign", "firstUtmTerm", "firstUtmContent", "aiProvider", "aiAttributionBasis"];
        const lines = [headers.join(",")].concat(events.map(e => headers.map(h => csv(e[h])).join(",")));
        const blob = new Blob([lines.join("\n")], { type: "text/csv;charset=utf-8" });
        const url = URL.createObjectURL(blob);
        const a = document.createElement("a");
        a.href = url;
        a.download = "site-statistics-redacted.csv";
        a.click();
        setTimeout(() => URL.revokeObjectURL(url), 500);
        setStatus(`Exported ${formatNumber(events.length)} redacted events for ${selectedRangeLabel().toLowerCase()}.`);
    }

    async function copyLink(): Promise<void> {
        const version = ++statusVersion;
        const url = window.location.href;
        let copied = false;
        try {
            await navigator.clipboard.writeText(url);
            copied = true;
        } catch { /* The address bar remains available. */ }
        if (version !== statusVersion || url !== window.location.href) return;
        setStatus(copied ? "Copied dashboard link." : "Copy failed; the URL is already in the address bar.", !copied);
    }

    function csv(value: unknown): string {
        const text = String(value ?? "");
        return /[",\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
    }

    function empty(message: string): string {
        return `<div class="empty-state">${esc(message)}</div>`;
    }

    function el(id: "statsRange" | "statsFlow" | "statsDevice" | "statsSource"): HTMLSelectElement;
    function el(id: string): HTMLElement;
    function el(id: string): HTMLElement {
        const element = document.getElementById(id);
        if (!element) throw new Error(`Missing site statistics element #${id}.`);
        return element;
    }

    function esc(value: unknown): string {
        return String(value ?? "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;");
    }

    function escAttr(value: unknown): string {
        return esc(value).replace(/'/g, "&#39;");
    }
})();
