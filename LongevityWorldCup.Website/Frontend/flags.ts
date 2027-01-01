declare const EMBEDDED_FLAG_ICON_CODES: Readonly<Record<string, string>>;

(function () {
    const flagAliases = new Map<string, string>([
        ["america", "United States"],
        ["brasil", "Brazil"],
        ["magyarorszag", "Hungary"],
        ["nld", "Netherlands"],
        ["nz", "New Zealand"],
        ["nzd", "New Zealand"],
        ["slovak republic", "Slovakia"],
        ["svk", "Slovakia"],
        ["turkiye", "Turkey"],
        ["u s", "United States"],
        ["u s a", "United States"],
        ["united states of america", "United States"],
        ["us", "United States"],
        ["usa", "United States"]
    ]);

    const flagIconCodes = new Map<string, string>(
        Object.entries(EMBEDDED_FLAG_ICON_CODES).map(([name, code]) => [normalizeFlagKey(name), code])
    );

    function normalizeFlagKey(flag: unknown): string {
        return String(flag || "").normalize("NFD").replace(/\p{Mn}/gu, "").toLowerCase()
            .replace(/[._-]+/g, " ")
            .replace(/[^\p{L}\p{Nd}\s]/gu, " ")
            .replace(/\s+/g, " ")
            .trim();
    }

    function getCanonicalFlagName(flag: unknown): string {
        const cleaned = String(flag || "").trim().replace(/\s+/g, " ");
        if (!cleaned) return "";
        return flagAliases.get(normalizeFlagKey(cleaned)) ?? cleaned;
    }

    function canEnter(flag: string): boolean {
        return /^[A-Za-zÀ-ÖØ-öø-ÿ][A-Za-zÀ-ÖØ-öø-ÿ0-9\s'(),.\-]{2,99}$/.test(flag.trim());
    }

    function getFlagFilterKey(flag: unknown): string {
        return normalizeFlagKey(getCanonicalFlagName(flag));
    }

    function getFlagRouteSlug(flag: unknown): string {
        return getCanonicalFlagName(flag).normalize("NFD").replace(/\p{Mn}/gu, "").toLowerCase()
            .replace(/[^\p{L}\p{Nd}]+/gu, "-")
            .replace(/^-+|-+$/g, "");
    }

    function getFlagHref(flag: unknown): string {
        const slug = getFlagRouteSlug(flag);
        return slug ? `/flag/${encodeURIComponent(slug)}` : "/leaderboard";
    }

    function getFlagIconCode(flag: unknown): string {
        return flagIconCodes.get(getFlagFilterKey(flag)) ?? "";
    }

    // ===== Other names =====
    // A visitor may call a flag by the name its people write ("Deutschland"),
    // by its short English name ("UK") or in their own language. The browser
    // names every two-letter region, so there is no list to keep. The
    // languages stay few on purpose: all of the browser's languages at once
    // turn everyday words into countries ("man", "tai", "sec", "bi").
    // The European Union's flag belongs to no country, and Holland is the
    // one common name the browser doesn't know.
    const unnamedRegions = new Set(["EU"]);
    const extraRegionNames: Readonly<Record<string, readonly string[]>> = { NL: ["Holland"] };
    const regionNames = new Map<string, FlagOtherName[]>();
    const regionsByName = new Map<string, Set<string>>();
    const regionNamers = new Map<string, Intl.DisplayNames | null>();
    const flagNameListeners = new Set<() => void>();
    const searchKeys = new Map<string, string>();
    let flagNamesWork: ((budget: number) => boolean) | null = null;
    let flagNamesReady: Promise<void> | null = null;

    // Accents fold in Latin, Greek and Cyrillic, as the site's keys already do.
    // Elsewhere a mark is part of the letter (Thai vowels, Japanese voicing).
    function searchKey(value: unknown): string {
        const text = String(value || "");
        let key = searchKeys.get(text);
        if (key === undefined) {
            key = text.normalize("NFD")
                .replace(/([\u0041-\u052f\u1e00-\u1fff])[\u0300-\u036f\u0483-\u0489]+/g, "$1")
                .normalize("NFC").toLowerCase()
                .replace(/[^\p{L}\p{M}\p{Nd}]+/gu, " ")
                .trim();
            if (searchKeys.size < 4000) searchKeys.set(text, key);
        }
        return key;
    }

    function regionNamer(language: string, style: "long" | "short"): Intl.DisplayNames | null {
        const id = language + " " + style;
        let namer = regionNamers.get(id);
        if (namer === undefined) {
            namer = null;
            try {
                const candidate = new Intl.DisplayNames([language], { type: "region", style, fallback: "none" });
                // A language the browser lacks falls back to another; that one is not the one asked for.
                if (new Intl.Locale(candidate.resolvedOptions().locale).language === new Intl.Locale(language).language) namer = candidate;
            } catch {
                // An unknown language names nothing.
            }
            regionNamers.set(id, namer);
        }
        return namer;
    }

    function addRegionName(region: string, name: string | undefined, lang: string): void {
        const key = searchKey(name);
        if (!name || !key) return;
        let names = regionNames.get(region);
        if (!names) regionNames.set(region, names = []);
        if (!names.some(other => other.key === key)) names.push({ name, key, lang });
        let regions = regionsByName.get(key);
        if (!regions) regionsByName.set(key, regions = new Set());
        regions.add(region);
    }

    function nameRegion(region: string, language: string, style: "long" | "short" = "long"): void {
        const namer = regionNamer(language, style);
        if (namer) addRegionName(region, namer.of(region), namer.resolvedOptions().locale);
    }

    function later(callback: () => void): void {
        if (typeof window.requestIdleCallback === "function") window.requestIdleCallback(callback, { timeout: 120 });
        else window.setTimeout(callback, 16);
    }

    // Naming some 250 regions takes a slow phone a few hundred milliseconds,
    // so the names arrive in short slices between key presses, starting when
    // a flag field is first used. The visitor's languages and English come first.
    function prepareFlagNames(): Promise<void> {
        if (flagNamesReady) return flagNamesReady;
        const regions = Array.from(new Set(Array.from(flagIconCodes.values())
            .filter(code => /^[a-z]{2}$/.test(code))
            .map(code => code.toUpperCase())))
            .filter(region => !unnamedRegions.has(region));
        const visitor = Array.from(new Set([...(navigator.languages ?? []), navigator.language].filter(Boolean)));
        const passes: ((region: string) => void)[] = [
            region => {
                for (const language of visitor) nameRegion(region, language);
                nameRegion(region, "en");
                nameRegion(region, "en", "short");
                extraRegionNames[region]?.forEach(name => addRegionName(region, name, "en"));
            },
            region => {
                let own = "";
                try {
                    own = new Intl.Locale("und", { region }).maximize().language;
                } catch {
                    // A region without a likely language keeps the names it has.
                }
                if (own && own !== "und") nameRegion(region, own);
            }
        ];
        let pass = 0;
        let index = 0;
        flagNamesWork = budget => {
            const until = performance.now() + budget;
            while (pass < passes.length) {
                passes[pass]!(regions[index]!);
                if (++index === regions.length) {
                    pass++;
                    index = 0;
                    queueMicrotask(() => flagNameListeners.forEach(listener => listener()));
                }
                if (performance.now() >= until) break;
            }
            return pass === passes.length;
        };
        flagNamesReady = new Promise(resolve => {
            const step = (): void => {
                if (!flagNamesWork || flagNamesWork(4)) {
                    flagNamesWork = null;
                    resolve();
                } else {
                    later(step);
                }
            };
            later(step);
        });
        return flagNamesReady;
    }

    // A decision about a typed name waits for every name, not a slice of them.
    function finishFlagNames(): void {
        void prepareFlagNames();
        if (flagNamesWork?.(Infinity)) flagNamesWork = null;
    }

    function onFlagNames(listener: () => void): void {
        flagNameListeners.add(listener);
    }

    // Every key press compares the query with some 400 flags, so what each
    // flag and the query fold to is worked out once.
    interface FlagFacts { key: string; filterKey: string; region: string }
    const flagFacts = new Map<string, FlagFacts>();
    let queryFacts: { text: string; typed: string; terms: string[]; filterKey: string } | null = null;

    function factsOf(flag: unknown): FlagFacts {
        const text = String(flag || "");
        let facts = flagFacts.get(text);
        if (!facts) {
            const name = getCanonicalFlagName(text);
            const filterKey = normalizeFlagKey(name);
            const code = flagIconCodes.get(filterKey) ?? "";
            facts = { key: searchKey(name), filterKey, region: /^[a-z]{2}$/.test(code) ? code.toUpperCase() : "" };
            if (flagFacts.size < 4000) flagFacts.set(text, facts);
        }
        return facts;
    }

    function factsOfQuery(query: unknown) {
        const text = String(query || "");
        if (queryFacts?.text !== text) {
            const typed = searchKey(text);
            queryFacts = { text, typed, terms: typed.split(" "), filterKey: getFlagFilterKey(text) };
        }
        return queryFacts;
    }

    // Folded between key presses while the field waits, so the first letter
    // costs no more than the next.
    function warmFlagFacts(names: readonly unknown[]): void {
        let index = 0;
        const step = (): void => {
            const until = performance.now() + 4;
            while (index < names.length && performance.now() < until) factsOf(names[index++]);
            if (index < names.length) later(step);
        };
        later(step);
    }

    function getFlagOtherNames(flag: unknown): readonly FlagOtherName[] {
        const region = factsOf(flag).region;
        return region ? regionNames.get(region) ?? [] : [];
    }

    function startsWord(text: string, term: string): boolean {
        return text.startsWith(term) || text.includes(" " + term);
    }

    // A query finds a flag by the site's name for it, as before, or by one of
    // its other names, which then shows why the flag is there. An exact name
    // in any of them comes before a partial one.
    function matchFlagName(flag: unknown, query: unknown): FlagNameMatch | null {
        const { typed, terms, filterKey } = factsOfQuery(query);
        if (!typed) return { exact: false };
        const facts = factsOf(flag);
        const own = terms.every(term => startsWord(facts.key, term));
        const exact = facts.filterKey === filterKey;
        const others = facts.region ? regionNames.get(facts.region) ?? [] : [];
        const alias = others.find(other => other.key === typed)
            ?? (own ? undefined : others.find(other => terms.every(term => startsWord(other.key, term))));
        if (!own && !exact && !alias) return null;
        return { exact: exact || alias?.key === typed, alias: own ? undefined : alias };
    }

    // A whole name that belongs to exactly one country on offer. A name the
    // site already flies, the visitor's own team included, is never replaced.
    function findFlagByName(query: unknown, options: readonly FlagOption[]): FlagOption | null {
        const typed = searchKey(query);
        const flagKey = getFlagFilterKey(query);
        if (Array.from(typed).length < 2 || options.some(option => option.key === flagKey)) return null;
        finishFlagNames();
        const regions = regionsByName.get(typed);
        if (regions?.size !== 1) return null;
        const region = Array.from(regions)[0]!;
        // A flag of its own by that name, such as England, stays itself.
        const catalogued = flagIconCodes.get(flagKey);
        if (catalogued && catalogued !== region.toLowerCase()) return null;
        return options.find(option => factsOf(option.name).region === region) ?? null;
    }

    function escapeHtml(text: unknown): string {
        if (typeof window.escapeHTML === "function") {
            return window.escapeHTML(String(text || ""));
        }

        const div = document.createElement("div");
        div.textContent = String(text || "");
        return div.innerHTML;
    }

    function renderFlagIcon(flag: unknown, className = "lwc-flag-icon"): string {
        const iconCode = getFlagIconCode(flag);
        return iconCode
            ? `<span class="fi fi-${escapeHtml(iconCode)} ${escapeHtml(className)}" aria-hidden="true"></span>`
            : "";
    }

    function renderFlagLabel(flag: unknown): string {
        const canonicalFlag = getCanonicalFlagName(flag);
        return `${renderFlagIcon(canonicalFlag)}${escapeHtml(canonicalFlag)}`;
    }

    function isFlagAthlete(value: unknown): value is FlagAthlete {
        return typeof value === "object" && value !== null;
    }

    function getAthleteFlag(athlete: FlagAthlete | null | undefined): unknown {
        if (!athlete) return "";
        return athlete.Flag || athlete.flag || athlete.canonicalFlag || "";
    }

    function countFlagUsage(
        athletes: unknown,
        flagAccessor: (athlete: FlagAthlete) => unknown = getAthleteFlag
    ): FlagOption[] {
        const flagCounts = new Map<string, FlagOption>();
        const athleteValues: readonly unknown[] = Array.isArray(athletes) ? athletes : [];
        athleteValues.forEach(value => {
            if (!isFlagAthlete(value)) return;
            const athlete = value;
            const flagName = getCanonicalFlagName(flagAccessor(athlete));
            const flagKey = getFlagFilterKey(flagName);
            if (!flagName || !flagKey) return;

            const existing = flagCounts.get(flagKey);
            if (existing) {
                existing.count += 1;
            } else {
                flagCounts.set(flagKey, { key: flagKey, name: flagName, count: 1 });
            }
        });

        return Array.from(flagCounts.values()).sort(compareFlagOptions);
    }

    // The live board and a prospective entrant must use the same eligible trio,
    // unrounded total, clock precedence and competition ranks (1, 1, 3).
    function buildTeams<E extends { athlete: FlagAthlete }>(
        entries: E[], view: string, rules: Record<string, FlagRankingRule<E["athlete"]>>
    ): FlagTeam<E>[] {
        const groups = new Map<string, E[]>();
        for (const entry of entries) {
            const key = getFlagRouteSlug(entry.athlete.flag);
            if (!key) continue;
            const group = groups.get(key);
            if (group) group.push(entry);
            else groups.set(key, [entry]);
        }
        const clocks = view === "ultimate" ? ["bortz", "pheno"] : [view];
        const teams: FlagTeam<E>[] = [];
        for (const [key, members] of groups) {
            let best: FlagTeam<E> | undefined;
            for (const clock of clocks) {
                const [metric, eligible, compare] = rules[clock]!;
                const eligibleEntries = members.filter(entry => eligible(entry.athlete));
                // Bortz wins a same-size tie in Ultimate. A fourth member never scores.
                if (eligibleEntries.length === 0 || (best && Math.min(3, eligibleEntries.length) <= best.top.length)) continue;
                const top = eligibleEntries.map(entry => entry.athlete).sort(compare).slice(0, 3);
                const values = top.map(metric);
                best = {
                    key, flag: getCanonicalFlagName(members[0]!.athlete.flag), entries: members,
                    eligibleEntries, view: clock, top, values,
                    score: values.reduce((sum, value) => sum + value, 0), rank: null
                };
            }
            if (best) teams.push(best);
        }
        teams.sort((a, b) => b.top.length - a.top.length ||
            Number(b.view === "bortz") - Number(a.view === "bortz") ||
            a.score - b.score || (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
        for (const [index, team] of teams.entries()) {
            if (team.top.length < 3) break;
            const previous = teams[index - 1];
            team.rank = previous?.view === team.view && previous.score === team.score ? previous.rank : index + 1;
        }
        return teams;
    }

    function compareFlagOptions(a: FlagOption, b: FlagOption): number {
        return b.count - a.count || a.name.localeCompare(b.name);
    }

    function buildFlagOptions(flags: unknown, athletes: unknown): FlagOption[] {
        const optionsByKey = new Map<string, FlagOption>(
            countFlagUsage(athletes).map(option => [option.key, { ...option }])
        );
        const flagValues: readonly unknown[] = Array.isArray(flags) ? flags : [];
        flagValues.forEach(flag => {
            const name = getCanonicalFlagName(flag);
            const key = getFlagFilterKey(name);
            if (!name || !key || optionsByKey.has(key)) return;
            optionsByKey.set(key, { key, name, count: 0 });
        });

        return Array.from(optionsByKey.values()).sort(compareFlagOptions);
    }

    function escapeRegExp(value: unknown): string {
        return String(value || "").replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    }

    function matchesFlagOption(option: FlagOption, query: unknown): boolean {
        return matchFlagName(option.name, query) !== null;
    }

    function foldCharacter(character: string): string {
        const parts = character.normalize("NFD");
        return (/^[\u0041-\u052f\u1e00-\u1fff]/.test(parts) ? parts.replace(/[\u0300-\u036f\u0483-\u0489]/g, "") : character).toLowerCase();
    }

    // "Osterr" lights up the start of "Österreich", as the search found it.
    function renderHighlightedFlagName(name: unknown, query: unknown): string {
        const text = String(name || "");
        const trimmedQuery = String(query || "").trim();
        if (!trimmedQuery) return escapeHtml(text);

        let folded = "";
        const origins: number[] = [];
        for (let index = 0; index < text.length;) {
            const character = String.fromCodePoint(text.codePointAt(index)!);
            for (const unit of foldCharacter(character).split("")) {
                folded += unit;
                origins.push(index);
            }
            index += character.length;
        }
        const foldedQuery = Array.from(trimmedQuery, foldCharacter).join("");
        const pattern = new RegExp(`(^|[^\\p{L}\\p{Nd}])${escapeRegExp(foldedQuery)}`, "u");
        const found = pattern.exec(folded);
        if (!found) return escapeHtml(text);
        const start = found.index + (found[1] || "").length;
        const from = origins[start] ?? text.length;
        const to = origins[start + foldedQuery.length] ?? text.length;

        return `${escapeHtml(text.slice(0, from))}<strong>${escapeHtml(text.slice(from, to))}</strong>${escapeHtml(text.slice(to))}`;
    }

    function renderFlagOptionLabel(flag: unknown, query: unknown = ""): string {
        const canonicalFlag = getCanonicalFlagName(flag);
        return `${renderFlagIcon(canonicalFlag)}<span class="lwc-flag-name">${renderHighlightedFlagName(canonicalFlag, query)}</span>`;
    }

    // A flag tile: the real flag when one exists, otherwise a monogram tile of the
    // same size, so custom flags line up with countries in lists and the field.
    function renderFlagTile(flag: unknown): string {
        const canonicalFlag = getCanonicalFlagName(flag);
        const icon = renderFlagIcon(canonicalFlag, "lwc-flag-icon lwc-flag-tile");
        if (icon) return icon;
        const letter = Array.from(canonicalFlag.replace(/[^\p{L}\p{Nd}]/gu, ""))[0] ?? "";
        return `<span class="lwc-flag-tile lwc-flag-tile--mono" aria-hidden="true">${escapeHtml(letter.toUpperCase())}</span>`;
    }

    function prefersMotion(): boolean {
        if (typeof Element.prototype.animate !== "function" || typeof Element.prototype.getAnimations !== "function") return false;
        if (window.LwcMotion) return window.LwcMotion.enabled();
        return !window.matchMedia?.("(prefers-reduced-motion: reduce)").matches
            && document.documentElement.dataset["lwcMotion"] !== "off";
    }

    function bindAutocomplete(input: HTMLInputElement, options: FlagAutocompleteOptions): { refresh(): void } {
        const listId = input.id + "-autocomplete-list";
        let list: HTMLDivElement | null = null;
        let currentFocus = -1;
        let wantsSuggestions = false;
        let choosing = false;
        let composing = false;
        let clearanceFrame = 0;
        const geometryObserver = new ResizeObserver(resizeList);
        let flagObserver: IntersectionObserver | undefined;
        input.setAttribute("role", "combobox");
        input.setAttribute("aria-autocomplete", "list");
        input.setAttribute("aria-controls", listId);
        input.setAttribute("aria-expanded", "false");

        // Field slot: the flag being typed sits at the start of the field and
        // turns over when the value lands on a different flag.
        const slot = document.createElement("span");
        slot.className = "lwc-flag-slot";
        slot.setAttribute("aria-hidden", "true");
        let slotKey = "\u0000";
        input.classList.add("lwc-flag-input");
        input.parentElement?.appendChild(slot);

        // A whole country name typed and left without a pick becomes that
        // country. The words typed wait at the field's end, in the tile a
        // custom flag wears, one press from coming back. A name brought back
        // this way is the visitor's own and is never changed again.
        const undo = document.createElement("button");
        undo.type = "button";
        undo.className = "lwc-flag-undo";
        undo.title = "Restore flag";
        undo.hidden = true;
        undo.innerHTML = `<i class="fas fa-undo" aria-hidden="true"></i><span class="lwc-flag-undo__name"></span>`;
        input.parentElement?.appendChild(undo);
        let settledFlag = "";
        let typedFlag = "";
        let keptFlag = "";
        let settledAt = -Infinity;
        let holdOpen = false;

        function placeSlot(): void {
            const parent = input.parentElement;
            if (!parent || slot.parentElement !== parent) return;
            if (window.getComputedStyle(parent).position === "static") parent.style.position = "relative";
            slot.style.left = input.offsetLeft + "px";
            slot.style.top = input.offsetTop + input.offsetHeight / 2 + "px";
            slot.hidden = input.offsetHeight === 0;
            placeUndo();
        }

        // Inside the field's end, where a finished field shows its check. At
        // high zoom it sits on the corner, as the check does, and the flag
        // name keeps the line.
        function placeUndo(): void {
            const parent = input.parentElement;
            // A tile on its way out gives the field its end back at once.
            if (undo.hidden || undo.disabled || !parent) return;
            const corner = getComputedStyle(undo).getPropertyValue("--lwc-flag-undo-corner").trim() === "1";
            const inset = corner ? -2 : 7;
            undo.style.right = parent.clientWidth - input.offsetLeft - input.offsetWidth + inset + "px";
            undo.style.top = input.offsetTop + (corner ? input.offsetHeight + 5 : input.offsetHeight / 2) + "px";
            if (corner) input.style.removeProperty("padding-right");
            else input.style.paddingRight = undo.offsetWidth + 2 * inset + "px";
        }

        function showUndo(typed: string, flag: string): void {
            const appearing = undo.hidden || undo.disabled;
            typedFlag = typed;
            settledFlag = flag;
            undo.querySelector(".lwc-flag-undo__name")!.textContent = typed;
            undo.setAttribute("aria-label", "Restore flag: " + typed);
            undo.disabled = false;
            undo.hidden = false;
            undo.getAnimations().forEach(animation => animation.cancel());
            input.classList.add("lwc-flag-input--undo");
            placeUndo();
            if (appearing && prefersMotion()) {
                undo.animate([{ opacity: 0, translate: "-12px 0" }, { opacity: 1, translate: "0 0" }],
                    { duration: 220, delay: 120, easing: "cubic-bezier(0.2, 0, 0, 1)", fill: "backwards" });
            }
        }

        function hideUndo(): void {
            if (undo.hidden) return;
            undo.getAnimations().forEach(animation => animation.cancel());
            undo.hidden = true;
            undo.disabled = false;
            settledFlag = "";
            input.classList.remove("lwc-flag-input--undo");
            input.style.removeProperty("padding-right");
        }

        // Turn a typed country name into the country, as a pick would. The
        // tile flies from its row when the list still shows it.
        function settleTypedFlag(): boolean {
            const typed = input.value.trim();
            if (composing || !typed || typed === settledFlag || searchKey(typed) === keptFlag) return false;
            const option = findFlagByName(typed, options.getOptions());
            if (!option) return false;
            const row = optionRows().find(item => item.dataset["value"] === option.name);
            const tile = row?.querySelector(".lwc-flag-tile")?.getBoundingClientRect();
            try {
                choosing = !!tile?.width && prefersMotion();
                input.value = option.name;
                choosing = true;
                input.dispatchEvent(new Event("input", { bubbles: true }));
            } finally {
                choosing = false;
            }
            showUndo(typed, option.name);
            dismiss();
            flyToSlot(tile);
            return true;
        }

        undo.addEventListener("click", event => {
            if (undo.disabled || undo.hidden) return;
            const typed = typedFlag;
            keptFlag = searchKey(typed);
            // A second press lands on the fading tile, not on the field under it.
            undo.disabled = true;
            if (event.detail === 0) {
                holdOpen = true;
                try {
                    input.focus({ preventScroll: true });
                } finally {
                    holdOpen = false;
                }
            }
            try {
                input.value = typed;
                choosing = true;
                input.dispatchEvent(new Event("input", { bubbles: true }));
            } finally {
                choosing = false;
            }
            settledFlag = "";
            input.classList.remove("lwc-flag-input--undo");
            input.style.removeProperty("padding-right");
            const leave = () => {
                if (undo.disabled) {
                    undo.hidden = true;
                    undo.disabled = false;
                }
            };
            if (prefersMotion()) {
                undo.animate([{ opacity: 1 }, { opacity: 0, translate: "8px 0" }],
                    { duration: 160, easing: "cubic-bezier(0.3, 0, 1, 1)", fill: "forwards" });
            } else {
                undo.style.visibility = "hidden";
            }
            window.setTimeout(() => {
                undo.style.removeProperty("visibility");
                leave();
            }, 450);
        });

        let activeFlight: Animation | null = null;

        function stopFlight(): void {
            if (activeFlight) {
                activeFlight.cancel();
                activeFlight = null;
                slot.querySelector(".lwc-flag-flight")?.classList.remove("lwc-flag-flight");
            }
            input.classList.remove("lwc-flag-input--landed");
        }

        // The shared motion gate also closes when the device requests reduced motion.
        const gate = new MutationObserver(() => {
            if (prefersMotion()) return;
            stopFlight();
            slot.getAnimations?.({ subtree: true }).forEach(animation => animation.cancel());
        });
        gate.observe(document.documentElement, { attributes: true, attributeFilter: ["data-lwc-motion"] });

        function syncSlot(): void {
            if (composing) return;
            const value = getCanonicalFlagName(input.value);
            const code = getFlagIconCode(value);
            const key = code ? "flag:" + code : value ? "mono:" + normalizeFlagKey(value).charAt(0) : "";
            if (key === slotKey) return;
            stopFlight();
            const first = slotKey === "\u0000";
            slotKey = key;
            const face = document.createElement("span");
            face.className = "lwc-flag-slot__face";
            face.innerHTML = key ? renderFlagTile(value) : `<span class="lwc-flag-tile lwc-flag-tile--empty"></span>`;
            const previous = Array.from(slot.querySelectorAll<HTMLElement>(".lwc-flag-slot__face:not(.is-leaving)"));
            slot.appendChild(face);
            slot.dataset["state"] = code ? "flag" : key ? "custom" : "empty";
            if (first || !prefersMotion()) {
                previous.forEach(element => element.remove());
                return;
            }
            previous.forEach(element => {
                element.classList.add("is-leaving");
                element.animate([{ transform: "rotateX(0deg)", opacity: 1 }, { transform: "rotateX(90deg)", opacity: 0 }],
                    { duration: 140, easing: "cubic-bezier(0.3, 0, 1, 1)", fill: "forwards" })
                    .finished.then(() => element.remove(), () => element.remove());
            });
            if (choosing) return;
            face.animate([{ transform: "rotateX(-90deg)", opacity: 0 }, { transform: "rotateX(0deg)", opacity: 1 }],
                { duration: 240, delay: previous.length ? 110 : 0, easing: "cubic-bezier(0.34, 1.4, 0.64, 1)", fill: "backwards" });
        }

        // Scripts restore drafts and originals by assigning value directly.
        const valueDescriptor = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value");
        if (valueDescriptor?.get && valueDescriptor.set) {
            const { get, set } = valueDescriptor;
            Object.defineProperty(input, "value", {
                configurable: true,
                get() { return get.call(this); },
                set(next: string) {
                    set.call(this, next);
                    syncSlot();
                    // A restored draft or original replaces the settled flag.
                    if (!undo.disabled && String(next).trim() !== settledFlag) hideUndo();
                }
            });
        }
        // Leaving the field settles a typed country name before anything else reads it.
        input.addEventListener("change", () => {
            if (!settleTypedFlag()) syncSlot();
        });
        // Native autofill/history restoration can bypass the instance setter.
        window.addEventListener("pageshow", event => {
            if (event.persisted) composing = false;
            syncSlot();
            placeSlot();
        });
        new ResizeObserver(placeSlot).observe(input);
        if (input.parentElement) new ResizeObserver(placeSlot).observe(input.parentElement);
        syncSlot();
        placeSlot();

        // A press that takes focus from the field, such as on Next below an
        // inline list, must end on what it began on. The list's room stays,
        // unseen, until the press ends; the form closes up after its click.
        let pressing = false;
        const heldLists: HTMLElement[] = [];
        document.addEventListener("pointerdown", event => {
            pressing = !input.parentElement?.contains(event.target as Node);
        }, true);
        function endPress(): void {
            if (!pressing) return;
            pressing = false;
            window.setTimeout(releaseHeldLists);
        }
        document.addEventListener("pointerup", endPress, true);
        document.addEventListener("pointercancel", endPress, true);
        window.addEventListener("blur", endPress);

        function releaseHeldLists(): void {
            heldLists.splice(0).forEach(held => leave(held, true));
        }

        function close(): void {
            flagObserver?.disconnect();
            flagObserver = undefined;
            geometryObserver.disconnect();
            if (clearanceFrame) window.cancelAnimationFrame(clearanceFrame);
            clearanceFrame = 0;
            const closing = list;
            list = null;
            currentFocus = -1;
            input.setAttribute("aria-expanded", "false");
            input.removeAttribute("aria-activedescendant");
            if (!closing) return;
            // The id moves on so a new list can open at once.
            closing.removeAttribute("id");
            closing.querySelectorAll("[id]").forEach(option => option.removeAttribute("id"));
            if (pressing && closing.isConnected && closing.classList.contains("lwc-flag-suggestions--inline")) {
                closing.classList.add("lwc-flag-suggestions--leaving");
                closing.setAttribute("aria-hidden", "true");
                if (prefersMotion()) {
                    closing.animate([{ opacity: 1, transform: "none" }, { opacity: 0, transform: "translateY(-4px) scale(0.985)" }],
                        { duration: 130, easing: "cubic-bezier(0.3, 0, 1, 1)", fill: "forwards" });
                } else {
                    closing.style.visibility = "hidden";
                }
                heldLists.push(closing);
                return;
            }
            leave(closing, false);
        }

        function leave(closing: HTMLElement, hidden: boolean): void {
            if (!closing.isConnected) return;
            // Removing an inline tray can clamp scrollY. Move the contents
            // together without turning main into a containing block for fixed bars.
            const main = options.inline ? input.closest("main") : null;
            if (main && window.scrollY > 0 && window.LwcMotion?.enabled()) {
                const sections = Array.from(main.children).filter(child => child.clientHeight && getComputedStyle(child).position !== "fixed");
                window.LwcMotion.flip(sections, () => {
                    closing.remove();
                    // Include the action bar returning to the form in the same layout change.
                    window.LwcFlowActionDock?.refreshNow?.();
                });
            } else if (!hidden && prefersMotion()) {
                // Fade out where it is.
                if (closing.classList.contains("lwc-flag-suggestions--inline")) {
                    // An inline list leaves the flow at once so the form does not wait for it.
                    Object.assign(closing.style, {
                        position: "absolute", top: closing.offsetTop + "px", left: closing.offsetLeft + "px", marginTop: "0",
                        width: closing.offsetWidth + "px", maxHeight: closing.offsetHeight + "px"
                    });
                }
                closing.classList.add("lwc-flag-suggestions--leaving");
                closing.setAttribute("aria-hidden", "true");
                closing.animate([{ opacity: 1, transform: "none" }, { opacity: 0, transform: "translateY(-4px) scale(0.985)" }],
                    { duration: 130, easing: "cubic-bezier(0.3, 0, 1, 1)", fill: "forwards" })
                    .finished.then(() => closing.remove(), () => closing.remove());
            } else {
                closing.remove();
            }
        }

        function optionRows(): HTMLElement[] {
            return list ? Array.from(list.querySelectorAll<HTMLElement>(":scope > [role='option']")) : [];
        }

        // The form can move when an inline list closes. Fly the slot's own
        // tile from the selected row so it stays attached to the destination.
        function flyToSlot(from: DOMRect | undefined): void {
            const face = slot.querySelector<HTMLElement>(".lwc-flag-slot__face:not(.is-leaving)");
            if (!from?.width || !face || !prefersMotion()) return;
            const box = slot.getBoundingClientRect();
            if (!box.width || slot.hidden) return;
            stopFlight();
            face.getAnimations().forEach(animation => animation.cancel());
            const dx = from.left + from.width / 2 - (box.left + box.width / 2);
            const dy = from.top + from.height / 2 - (box.top + box.height / 2);
            const scale = from.width / box.width;
            face.classList.add("lwc-flag-flight");
            const flight = face.animate([
                { transform: `translate(${dx}px, ${dy}px) scale(${scale})` },
                { transform: `translate(${dx * 0.35}px, ${dy * 0.35 - 10}px) scale(${1 + (scale - 1) * 0.3})`, offset: 0.6 },
                { transform: "none" }
            ], { duration: 340, easing: "cubic-bezier(0.45, 0, 0.15, 1)" });
            activeFlight = flight;
            const finish = (landed: boolean) => {
                if (activeFlight !== flight) return;
                activeFlight = null;
                face.classList.remove("lwc-flag-flight");
                if (!landed || !prefersMotion() || !face.isConnected || slot.hidden) return;
                face.animate([{ transform: "scale(1.22)" }, { transform: "scale(0.94)", offset: 0.55 }, { transform: "none" }],
                    { duration: 260, easing: "ease-out" });
                input.classList.add("lwc-flag-input--landed");
            };
            void flight.finished.then(() => finish(true), () => finish(false));
        }
        input.addEventListener("animationend", () => input.classList.remove("lwc-flag-input--landed"));

        function dismiss(): void {
            wantsSuggestions = false;
            close();
        }

        function scheduleClearance(): void {
            if (!list || clearanceFrame) return;
            clearanceFrame = window.requestAnimationFrame(() => {
                clearanceFrame = 0;
                if (list && document.activeElement === input) {
                    // An inline list resizes its own container. Recalculate outside
                    // the observer callback to avoid a resize loop.
                    positionList();
                    // A popup can switch sides on scroll. Bring its input back
                    // first, then let the list follow it.
                    const target = options.inline ? list.parentElement ?? list : input;
                    window.LwcFlowActionDock?.ensureClear?.(target, {
                        margin: 8,
                        context: input.labels?.[0] ?? null,
                        behavior: prefersMotion() ? "smooth" : "instant"
                    });
                }
            });
        }

        function resizeList(): void {
            if (options.inline) scheduleClearance();
            else positionList();
        }

        function positionList(): void {
            const parent = input.parentElement;
            if (!list || !parent) return;
            const active = currentFocus >= 0 && window.lwcVisibleOption?.(list);
            const inputBox = input.getBoundingClientRect();
            const viewport = window.visualViewport;
            const gap = 8;
            // Read the preferred size without expanding a scrolled list to measure it.
            const preferredHeight = Math.min(parseFloat(getComputedStyle(list).maxHeight) || Infinity,
                list.scrollHeight + list.offsetHeight - list.clientHeight);
            let room: number;
            if (options.inline) {
                // Long forms can reserve space below the field instead of covering
                // earlier inputs with an upward-opening popup.
                const top = Math.max(viewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(input) ?? 0);
                const bottom = window.lwcPopupBottom?.(input) ?? window.innerHeight;
                const available = bottom - top - (list.getBoundingClientRect().top - inputBox.top) - 2 * gap;
                // Keep the label with the field if at least one result fits below it.
                const label = input.labels?.[0]?.getBoundingClientRect();
                const caption = label?.height ? Math.max(0, inputBox.top - label.top) : 0;
                const first = list.querySelector<HTMLElement>('[role="option"]');
                const minimum = (first?.offsetHeight ?? 48) + 2 * gap;
                const height = Math.max(available - caption, Math.min(minimum, available));
                room = Math.max(48, Math.min(height, (viewport?.height ?? window.innerHeight) * 0.42));
            } else {
                const visibleTop = (viewport?.offsetTop ?? 0) + gap;
                let visibleBottom = (viewport?.offsetTop ?? 0) + (viewport?.height ?? window.innerHeight) - gap;
                const dock = document.querySelector(".flow-action-stack--docked")?.getBoundingClientRect();
                if (dock && dock.height > 0 && dock.bottom > visibleTop && dock.top < visibleBottom) {
                    visibleBottom = dock.top - gap;
                }
                const above = Math.max(0, inputBox.top - visibleTop - gap);
                const below = Math.max(0, visibleBottom - inputBox.bottom - gap);
                const openAbove = below < preferredHeight && above > below;
                const inputTop = inputBox.top - parent.getBoundingClientRect().top - parent.clientTop + parent.scrollTop;
                const bottom = openAbove ? parent.clientHeight - inputTop + gap + "px" : "auto";
                room = openAbove ? above : below;
                list.style.marginTop = "0";
                list.style.top = openAbove ? "auto" : inputTop + inputBox.height + gap + "px";
                list.style.bottom = bottom;
            }
            list.style.height = room < preferredHeight ? room + "px" : "";
            if (active) window.lwcKeepPanelFocusVisible?.(list, active);
        }

        function setActive(index: number, scroll = true): void {
            const items = optionRows();
            if (!items.length) return;
            const previous = items[currentFocus];
            currentFocus = (index + items.length) % items.length;
            const activeItem = items[currentFocus];
            if (!activeItem || !list) return;
            previous?.classList.remove("autocomplete-active");
            previous?.setAttribute("aria-selected", "false");
            activeItem.classList.add("autocomplete-active");
            activeItem.setAttribute("aria-selected", "true");
            input.setAttribute("aria-activedescendant", activeItem.id);
            if (scroll) window.lwcKeepPanelFocusVisible?.(list, activeItem);
        }

        // The list keeps its order by team size; a whole name, in any
        // language, comes before every partial one.
        function suggestionsFor(query: string, available: readonly FlagOption[]) {
            return options.hideExactMatch && available.some(option => option.name === query)
                ? []
                : available.flatMap(option => {
                    const match = matchFlagName(option.name, query);
                    return match ? [{ option, match }] : [];
                }).sort((a, b) => Number(b.match.exact) - Number(a.match.exact)).slice(0, options.limit);
        }

        function rowsShown(found: ReturnType<typeof suggestionsFor>): string {
            return found.map(({ option, match }) => option.name + "\u0000" + (match.alias?.key ?? "")).join("\u0001");
        }
        let shownRows = "";

        function render(): void {
            const query = input.value.trim();
            const available = options.getOptions();
            const found = suggestionsFor(query, available);
            shownRows = rowsShown(found);
            const matches = found.map(entry => entry.option);
            if (!matches.length || !input.parentElement) {
                close();
                return;
            }

            // Animate the first reveal only. While filtering, a retained flag
            // can travel several rows and cross a different option mid-tap.
            const reuse = list !== null && list.parentElement === input.parentElement;
            if (reuse) {
                optionRows().forEach(row => row.remove());
                currentFocus = -1;
                input.removeAttribute("aria-activedescendant");
            } else {
                close();
                releaseHeldLists();
                list = document.createElement("div");
                list.id = listId;
                list.className = "autocomplete-items lwc-flag-suggestions";
                if (options.inline) list.classList.add("lwc-flag-suggestions--inline");
                list.setAttribute("role", "listbox");
                list.setAttribute("aria-label", "Flag suggestions");
            }
            const activeList = list!;
            activeList.style.height = "";
            // Keep the whole list searchable. Load the first screen immediately,
            // then fetch flags up to two more screens ahead of a scroll.
            const initialRows = 6;
            flagObserver?.disconnect();
            if (matches.length > initialRows && typeof IntersectionObserver === "function") {
                flagObserver ??= new IntersectionObserver((entries, observer) => {
                    for (const entry of entries) {
                        if (!entry.isIntersecting) continue;
                        entry.target.classList.remove("lwc-flag-pending");
                        observer.unobserve(entry.target);
                    }
                }, { root: activeList, rootMargin: "440px 0px" });
            }
            const busiest = Math.max(1, ...available.map(option => option.count));
            found.forEach(({ option, match }, index) => {
                const item = document.createElement("div");
                item.className = "autocomplete-item";
                item.id = listId + "-option-" + index;
                item.setAttribute("role", "option");
                item.setAttribute("aria-selected", "false");
                item.dataset["value"] = option.name;
                item.style.setProperty("--lwc-flag-share", String(option.count / busiest));
                // The site's name stays the row's name. The name that was
                // typed sits under it, so a row the query doesn't spell explains itself.
                const alias = match.alias
                    ? ` <span class="lwc-flag-alias" lang="${escapeHtml(match.alias.lang)}">${renderHighlightedFlagName(match.alias.name, query)}</span>`
                    : "";
                item.innerHTML = renderFlagTile(option.name)
                    + `<span class="lwc-flag-name">${renderHighlightedFlagName(getCanonicalFlagName(option.name), match.alias ? "" : query)}${alias}</span>`
                    + (option.count > 0 ? `<span class="lwc-flag-share" aria-hidden="true"></span>` : "");
                if (flagObserver && index >= initialRows) {
                    item.classList.add("lwc-flag-pending");
                    flagObserver.observe(item);
                }
                item.addEventListener("mousedown", event => {
                    event.preventDefault();
                    const tile = item.querySelector(".lwc-flag-tile")?.getBoundingClientRect();
                    // Notify the form without filtering the tray just before closing it.
                    choosing = true;
                    try {
                        input.value = option.name;
                        input.dispatchEvent(new Event("input", { bubbles: true }));
                    } finally {
                        choosing = false;
                    }
                    dismiss();
                    flyToSlot(tile);
                });
                item.addEventListener("pointermove", event => {
                    if (event.pointerType !== "touch" && currentFocus !== index) setActive(index, false);
                });
                activeList.appendChild(item);
            });
            if (!reuse) input.parentElement.appendChild(activeList);
            else activeList.scrollTop = 0;
            input.setAttribute("aria-expanded", "true");
            positionList();
            if (options.inline) scheduleClearance();
            // Docking and font/layout changes can move the available space without a viewport event.
            geometryObserver.observe(input, { box: "border-box" });
            geometryObserver.observe(input.parentElement, { box: "border-box" });
            document.querySelectorAll("[data-flow-dock]").forEach(dock => {
                geometryObserver.observe(dock, { box: "border-box" });
            });
        }

        function open(): void {
            if (composing) return;
            wantsSuggestions = true;
            render();
        }

        input.addEventListener("focus", () => {
            void prepareFlagNames();
            warmFlagFacts(options.getOptions().map(option => option.name));
            if (!holdOpen) open();
        });
        // Names arriving while the visitor types can add rows, such as Germany
        // under "Deutsch". A list they leave as it was keeps the row being chosen.
        onFlagNames(() => {
            const query = input.value.trim();
            if (!wantsSuggestions || composing || document.activeElement !== input || !query) return;
            if (rowsShown(suggestionsFor(query, options.getOptions())) === shownRows) return;
            const active = currentFocus >= 0 ? optionRows()[currentFocus]?.dataset["value"] : undefined;
            render();
            const index = active === undefined ? -1 : optionRows().findIndex(row => row.dataset["value"] === active);
            if (index >= 0) setActive(index, false);
        });
        // Keep the last committed flag while the keyboard is choosing a character.
        function startComposition(): void {
            if (composing) return;
            composing = true;
            dismiss();
        }
        function finishComposition(): void {
            if (!composing) return;
            composing = false;
            syncSlot();
        }
        input.addEventListener("compositionstart", startComposition);
        input.addEventListener("input", event => {
            if (event instanceof InputEvent && event.isComposing) startComposition();
            if (composing) return;
            syncSlot();
            if (choosing) return;
            hideUndo();
            open();
        });
        input.addEventListener("compositionend", () => {
            finishComposition();
            if (document.activeElement === input) open();
        });
        input.addEventListener("blur", () => {
            finishComposition();
            dismiss();
        });
        input.addEventListener("keydown", event => {
            if (composing || event.isComposing || event.keyCode === 229) return;
            if (event.key === "ArrowDown" || event.key === "ArrowUp") {
                if (!list) open();
                if (!list) return;
                event.preventDefault();
                const next = currentFocus < 0
                    ? (event.key === "ArrowDown" ? 0 : optionRows().length - 1)
                    : currentFocus + (event.key === "ArrowDown" ? 1 : -1);
                setActive(next);
                scheduleClearance();
            } else if (event.key === "Enter" && currentFocus >= 0 && list) {
                event.preventDefault();
                optionRows()[currentFocus]?.dispatchEvent(new MouseEvent("mousedown"));
            } else if (event.key === "Enter") {
                // Enter on a typed country name shows the country first; the
                // form's own Enter waits for a press made after seeing it.
                if (event.timeStamp < settledAt + 450) {
                    event.preventDefault();
                } else if (!event.repeat && settleTypedFlag()) {
                    event.preventDefault();
                    settledAt = event.timeStamp;
                }
            } else if (event.key === "Escape") {
                if (list) event.preventDefault();
                dismiss();
            } else if (event.key === "Tab") {
                // Settle before the list closes, so the tile can fly from its row.
                settleTypedFlag();
                dismiss();
            }
        });
        input.setAttribute("data-keydown-listener", "true");
        document.addEventListener("click", event => {
            if (event.target !== input && (!(event.target instanceof Node) || !list?.contains(event.target))) dismiss();
        });
        window.addEventListener("resize", resizeList);
        window.addEventListener("scroll", event => { if (event.target !== list) positionList(); }, true);
        window.visualViewport?.addEventListener("resize", resizeList);
        window.visualViewport?.addEventListener("scroll", positionList);
        // The directory can arrive as the user taps the field below the list.
        // Recheck focus after that tap without delaying edits to the input.
        function refresh(): void {
            if (!wantsSuggestions || document.activeElement !== input) return;
            const press = window.LwcTouch?.waitForPress?.();
            if (press) void press.then(refresh);
            else render();
        }
        return { refresh };
    }

    window.LwcFlags = {
        bindAutocomplete,
        buildTeams,
        buildFlagOptions,
        countFlagUsage,
        canEnter,
        getCanonicalFlagName,
        getFlagFilterKey,
        getFlagHref,
        getFlagIconCode,
        getFlagOtherNames,
        getFlagRouteSlug,
        matchFlagName,
        matchesFlagOption,
        normalizeFlagKey,
        onFlagNames,
        prepareFlagNames,
        renderFlagIcon,
        renderFlagTile,
        renderFlagLabel,
        renderFlagOptionLabel
    };
})();

export {};
