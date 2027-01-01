const PRO_BASE_PRICE_USD = 100;
const PERFECT_GUESS_KEY = "gmaHasPerfectGuess";
const PERFECT_GUESS_DISCOUNT = 10;
const BADGE_BG_DEFAULT = "background: linear-gradient(135deg, #2a2a2a, #1e1e1e); border: 2px solid #333333;";
const BADGE_BG_PERSONAL = "background: linear-gradient(135deg, #00bcd4, #006e7a); border: 2px solid #004f56;";
const BADGE_BG_BLACK = "background: linear-gradient(135deg, #2a2a2a, #1e1e1e); border: 2px solid #333333;";

interface ActiveProDiscount {
    readonly code: string;
    readonly label: string;
    readonly percent: number;
}

function isRecord(value: unknown): value is Record<string, unknown> {
    return typeof value === "object" && value !== null && !Array.isArray(value);
}

function canonicalizeBadgeLabel(label: unknown): string {
    const normalized = String(label || "")
        .replace(/â€“/g, "-")
        .replace(/[–—]/g, "-")
        .trim();

    const aliases: Readonly<Record<string, string>> = {
        "Age Reduction": "Age reduction",
        "Chronological Age - Oldest": "Chronological age - oldest",
        "Chronological Age - Youngest": "Chronological age - youngest",
        "PhenoAge - Lowest": "Pheno Age - lowest",
        "PhenoAge Best Improvement": "Pheno Age best improvement",
        "Bortz Age - Lowest": "Bortz Age - lowest",
        "Bortz Age Best Improvement": "Bortz Age best improvement",
        "Pheno Pace of Aging": "Pheno pace of aging",
        "Bortz Pace of Aging": "Bortz pace of aging",
        "Most Submissions": "Most submissions",
        ">=2 Submissions": "≥2 submissions",
        "≥2 Submissions": "≥2 submissions",
        "Crowd - Most Guessed": "Crowd – most guessed",
        "Crowd - Age Gap (Chrono−Crowd)": "Crowd – age gap (chrono−crowd)",
        "Crowd Age - lowest": "Crowd Age – lowest",
        "First Applicants": "First applicants",
        "Perfect Application": "Perfect application"
    };

    const alias = aliases[normalized];
    if (alias) return alias;
    if (normalized.startsWith("Best Domain - ")) {
        const domain = normalized.slice("Best Domain - ".length).trim();
        return "Best domain – " + (domain === "Vitamin D" ? "vitamin D" : domain.toLowerCase());
    }
    return normalized.replace(/ - /g, " – ");
}

function readBadgeLabel(badge: ServerBadge | null | undefined): string {
    return canonicalizeBadgeLabel(badge?.BadgeLabel || badge?.Label || "");
}

function readBadgeCategory(badge: ServerBadge | null | undefined): unknown {
    return badge?.LeagueCategory || badge?.Category || "";
}

function readBadgeLeagueValue(badge: ServerBadge | null | undefined): unknown {
    return badge?.LeagueValue ?? badge?.Value ?? null;
}

function readBadgePlace(badge: ServerBadge | null | undefined): number | null {
    const place = badge?.Place;
    return typeof place === "number" && Number.isSafeInteger(place) && place >= 1 ? place : null;
}

function normalizeCategory(category: unknown): string {
    return String(category || "").trim().toLowerCase();
}

function toTitleCategory(category: unknown): string {
    const c = normalizeCategory(category);
    if (!c) return "Global";
    return c.charAt(0).toUpperCase() + c.slice(1);
}

function isSeasonBadgeLabel(label: unknown): boolean {
    return /^S\d{2}$/i.test(String(label || "").trim());
}

function isInauguralTop20(label: string, place: number | null): boolean {
    return label.toUpperCase() === "S25" && place !== null && place >= 11 && place <= 20;
}

function readServerBadges(athlete: BadgeAthlete | null | undefined): readonly ServerBadge[] {
    if (!athlete) return [];
    if (Array.isArray(athlete.Badges)) return athlete.Badges;
    if (Array.isArray(athlete.badges)) return athlete.badges;
    return [];
}

function hasPersonalLink(athlete: BadgeAthlete | null | undefined): boolean {
    if (!athlete) return false;
    const link = athlete.PersonalLink ?? athlete.personalLink;
    return Boolean(String(link || "").trim());
}

function getPersonalLinkUrl(athlete: BadgeAthlete | null | undefined): string | null {
    const link = athlete?.PersonalLink ?? athlete?.personalLink ?? "";
    return window.normalizeWebUrl(String(link || ""));
}

function hasPerfectGuessMarker() {
    try {
        if (localStorage.getItem(PERFECT_GUESS_KEY) === "1") return true;
        const hasExact = (window.LwcGuessState?.getAll() || [])
            .some(entry => entry.state.exact === true);
        if (hasExact) {
            setPerfectGuessMarker();
            return true;
        }
        return false;
    } catch (_) {
        return false;
    }
}

function setPerfectGuessMarker() {
    try {
        localStorage.setItem(PERFECT_GUESS_KEY, "1");
    } catch (_) {
    }
}

function slugToDisplayName(slug: unknown): string {
    const raw = String(slug || "").trim();
    if (!raw) return "";
    return raw
        .split(/[-_]+/)
        .filter(Boolean)
        .map((part: string) => part.charAt(0).toUpperCase() + part.slice(1))
        .join(" ");
}

function getExactGuessAthleteNames(currentAthlete: BadgeAthlete | null | undefined): string[] {
    try {
        window.LwcGuessState?.get(currentAthlete);
        const exactSlugs = [...new Set((window.LwcGuessState?.getAll() || [])
            .filter(entry => entry.state.exact === true)
            .map(entry => entry.athleteSlug)
            .filter(Boolean))];

        if (exactSlugs.length === 0) return [];

        const selectedName = String(currentAthlete?.Name || currentAthlete?.name || "").trim();
        const selectedSlug = String(currentAthlete?.AthleteSlug || currentAthlete?.athleteSlug || "").trim();
        const slugify = typeof window.slugifyName === "function" ? window.slugifyName : null;
        const normalizedSelectedSlug =
            window.LwcGuessState?.getAthleteSlug(currentAthlete) ||
            (selectedSlug
                ? selectedSlug.replace(/_/g, "-")
                : slugify && selectedName
                    ? slugify(selectedName, true)
                    : "");

        return exactSlugs.map(slug => {
            if (
                selectedName &&
                normalizedSelectedSlug &&
                slugify &&
                slugify(slug, true) === slugify(normalizedSelectedSlug, true)
            ) {
                return selectedName;
            }
            return slugToDisplayName(slug);
        });
    } catch (_) {
        return [];
    }
}

function weightForAgeReduction(category: string, place: number | null): number {
    if (place === null || ![1, 2, 3].includes(place)) return 0;
    if (category === "amateur") return 100;
    if (category === "global") return [100, 50, 40][place - 1] ?? 0;
    if (category === "division") return [100, 50, 20][place - 1] ?? 0;
    if (category === "generation") return [100, 50, 20][place - 1] ?? 0;
    if (category === "exclusive") return [100, 50, 20][place - 1] ?? 0;
    return 0;
}

function weightForBadge(badge: ServerBadge): number {
    const label = readBadgeLabel(badge);
    const place = readBadgePlace(badge);
    const category = normalizeCategory(readBadgeCategory(badge));

    if (label === "Age reduction") return weightForAgeReduction(category, place);

    if (label === "Chronological age – oldest") {
        if (place === 1) return 100;
        if (place === 2) return 50;
        if (place === 3) return 20;
        return 0;
    }
    if (label === "Chronological age – youngest") {
        if (place === 1 || place === 2 || place === 3) return 10;
        return 0;
    }
    if (label === "Pheno Age – lowest") {
        if (place === 1) return 100;
        if (place === 2) return 50;
        if (place === 3) return 20;
        return 0;
    }
    if (label === "Bortz Age – lowest") {
        if (place === 1) return 100;
        if (place === 2) return 50;
        if (place === 3) return 20;
        return 0;
    }
    if (label === "≥2 submissions") return 10;
    if (label === "Most submissions") return 20;
    if (label === "Pheno Age best improvement") return 100;
    if (label === "Bortz Age best improvement") return 100;

    if (
        label === "Best domain – liver" ||
        label === "Best domain – kidney" ||
        label === "Best domain – metabolic" ||
        label === "Best domain – inflammation" ||
        label === "Best domain – immune" ||
        label === "Best domain – vitamin D"
    ) {
        return 20;
    }

    if (label === "Crowd – most guessed") {
        if (place === 1) return 100;
        if (place === 2) return 90;
        if (place === 3) return 80;
        return 0;
    }
    if (label === "Crowd – age gap (chrono−crowd)") {
        if (place === 1) return 30;
        if (place === 2) return 20;
        if (place === 3) return 10;
        return 0;
    }
    if (label === "Crowd Age – lowest") {
        if (place === 1) return 30;
        if (place === 2) return 20;
        if (place === 3) return 10;
        return 0;
    }

    if (label === "First applicants") {
        if (place === 1) return 100;
        if (place === 2) return 90;
        if (place === 3) return 80;
        if (place !== null && place >= 4 && place <= 10) return 70;
        return 0;
    }
    if (label === "Pregnancy") return 10;
    if (label === "Host") return 100;
    if (label === "Perfect application") return 10;

    if (isSeasonBadgeLabel(label)) {
        if (place === 1) return 100;
        if (place === 2) return 90;
        if (place === 3) return 80;
        if (place !== null && place >= 4 && place <= 10) return 70;
        if (isInauguralTop20(label, place)) return 60;
        return 0;
    }

    return 0;
}

function badgeComponentLabel(badge: ServerBadge): string {
    const label = readBadgeLabel(badge);
    const place = readBadgePlace(badge);
    const category = toTitleCategory(readBadgeCategory(badge));
    if (place) return `${label} (${category} #${place})`;
    return `${label} (${category})`;
}

function toMoney(value: number): string {
    const rounded = Math.round(value * 100) / 100;
    const asFixed = rounded.toFixed(2);
    return asFixed.endsWith(".00") ? asFixed.slice(0, -3) : asFixed;
}

function readActiveProDiscount(): ActiveProDiscount | null {
    const getter = window.getActiveProDiscount;
    const discount = typeof getter === "function" ? getter() : null;
    if (!isRecord(discount)) return null;

    const percent = Number(discount.percent);
    if (!Number.isFinite(percent) || percent <= 0) return null;

    return {
        code: String(discount.code || "").trim(),
        label: String(discount.label || discount.code || "discount code").trim(),
        percent
    };
}

function buildDiscountBreakdown(
    athlete: BadgeAthlete | null | undefined,
    options: { readonly isOnLeaderboard?: boolean } = {}
): DiscountBreakdown {
    const components: DiscountComponent[] = [];

    if (options.isOnLeaderboard !== false) {
        components.push({ label: "Leaderboard", percent: 10, isBadge: false, kind: "leaderboard" });
    }

    const activeProDiscount = readActiveProDiscount();
    if (activeProDiscount) {
        components.push({
            label: activeProDiscount.label,
            percent: activeProDiscount.percent,
            isBadge: false,
            kind: "discountCode",
            code: activeProDiscount.code
        });
    }

    if (hasPersonalLink(athlete)) {
        components.push({
            label: "Personal page link",
            percent: 10,
            isBadge: true,
            kind: "personalLink",
            athlete
        });
    }

    if (options.isOnLeaderboard !== false && athlete?.ProUpgradeStoryId?.trim()) {
        components.push({
            label: "Podcast appearance",
            percent: 100,
            isBadge: false,
            kind: "proUpgradeStory"
        });
    }

    if (hasPerfectGuessMarker()) {
        components.push({
            label: "discount for guessing an athlete's age perfectly",
            percent: PERFECT_GUESS_DISCOUNT,
            isBadge: true,
            kind: "perfectGuess",
            athlete
        });
    }

    for (const badge of readServerBadges(athlete)) {
        const percent = weightForBadge(badge);
        if (percent > 0) {
            components.push({
                label: badgeComponentLabel(badge),
                percent,
                isBadge: true,
                kind: "serverBadge",
                badge,
                athlete
            });
        }
    }

    const rawDiscount = components.reduce((sum, c) => sum + c.percent, 0);
    const totalDiscount = Math.min(100, rawDiscount);
    const finalPriceUsd = PRO_BASE_PRICE_USD * (1 - totalDiscount / 100);
    const finalPriceText = finalPriceUsd <= 0 ? "free" : `$${toMoney(finalPriceUsd)}`;

    return {
        basePriceUsd: PRO_BASE_PRICE_USD,
        components,
        rawDiscount,
        totalDiscount,
        finalPriceUsd,
        finalPriceText
    };
}

function createBreakdownText(result: DiscountBreakdown): string {
    const ordered = [...result.components].sort((a, b) => {
        if (Boolean(a.isBadge) !== Boolean(b.isBadge)) {
            return a.isBadge ? 1 : -1; // non-badge items first
        }
        if (a.percent !== b.percent) return a.percent - b.percent;
        return String(a.label).localeCompare(String(b.label));
    });
    const pieces = ordered.map(c => formatDiscountLine(c.percent, describeDiscountReason(c)));
    return pieces.length > 0 ? pieces.join("\n") : "0%";
}

function formatDiscountLine(percent: number, reason: unknown): string {
    const raw = String(reason || "").trim();
    if (raw.toLowerCase().startsWith("while ")) {
        return `${percent}% discount ${raw}`;
    }
    return `${percent}% discount for ${raw}`;
}

function formatCompactDiscountLine(component: DiscountComponent | null | undefined): string {
    const percent = component?.percent ?? 0;
    if (component?.kind === "leaderboard") return `${percent}% leaderboard`;
    if (component?.kind === "proUpgradeStory") return `${percent}% podcast appearance`;
    if (component?.kind === "personalLink") return `${percent}% personal page`;
    if (component?.kind === "perfectGuess") return `${percent}% perfect guess`;
    if (component?.kind === "discountCode") {
        return component.code ? `${percent}% code ${component.code}` : `${percent}% discount code`;
    }
    if (component?.kind === "serverBadge") {
        return `${percent}% ${readBadgeLabel(component.badge) || "badge"}`;
    }
    return `${percent}% discount`;
}

function describeDiscountReason(component: DiscountComponent | null | undefined): string {
    if (!component) return "eligible achievements";

    if (component.kind === "leaderboard") return "being on the leaderboard";
    if (component.kind === "discountCode") return component.code ? `using discount code ${component.code}` : "using a discount code";
    if (component.kind === "proUpgradeStory") return "appearing on the Longevity World Cup podcast";
    if (component.kind === "personalLink") return "linking your personal page";
    if (component.kind === "perfectGuess") return "guessing an athlete's age perfectly";

    if (component.kind === "serverBadge" && component.badge) {
        const natural = describeServerBadgeReason(component.badge);
        if (natural) return natural;

        let badgeTitle = "";
        const tooltipBuilder = window.makeTooltipFromServerBadge;
        if (typeof tooltipBuilder === "function") {
            const tooltip = String(tooltipBuilder(component.badge, component.athlete) || "").trim();
            if (tooltip) {
                badgeTitle = extractBadgeTitle(tooltip);
            }
        }

        if (!badgeTitle) {
            const label = readBadgeLabel(component.badge);
            const place = readBadgePlace(component.badge);
            const category = toTitleCategory(readBadgeCategory(component.badge));
            badgeTitle = place ? `${label} #${place} (${category})` : `${label} (${category})`;
        }

        return `holding the ${badgeTitle} badge`;
    }

    return String(component.label || "eligible achievements");
}

function describeServerBadgeReason(badge: ServerBadge): string | null {
    const label = readBadgeLabel(badge);
    const place = readBadgePlace(badge);
    const category = toTitleCategory(readBadgeCategory(badge));
    const leagueValue = readBadgeLeagueValue(badge);

    if (isSeasonBadgeLabel(label)) {
        const seasonTag = `LWC${String(label).replace(/^S/i, "")}`;
        if (place === 1) return `winning ${seasonTag}`;
        if (place === 2) return `a 2nd-place finish in ${seasonTag}`;
        if (place === 3) return `a 3rd-place finish in ${seasonTag}`;
        if (place !== null && place >= 4 && place <= 10) return `a top-10 finish in ${seasonTag}`;
        if (isInauguralTop20(label, place)) return `a top-20 finish in ${seasonTag}`;
        return `a seasonal finish in ${seasonTag}`;
    }

    if (label === "First applicants") {
        if (place === 1) return "being the first applicant to join";
        if (place === 2) return "being the second applicant to join";
        if (place === 3) return "being the third applicant to join";
        if (place !== null && place >= 4 && place <= 10) return "being among the first 10 applicants";
        return "being an early applicant";
    }

    if (label === "Host") return "hosting the Longevity World Cup";
    if (label === "Perfect application") return "submitting a perfect application";
    if (label === "Most submissions") return "having the most submissions";
    if (label === "≥2 submissions") return "submitting at least two results";
    if (label === "Pheno Age best improvement") return "having the best pheno age improvement";
    if (label === "Bortz Age best improvement") return "having the best bortz age improvement";
    if (label === "Pregnancy") return "holding the Pregnancy badge";

    if (label.startsWith("Best domain")) {
        const domain = label.replace("Best domain – ", "").trim();
        return `having the best ${domain} domain profile`;
    }

    if (label === "Age reduction" && place) {
        if (category === "Amateur") return `while #${place} in the Amateur League`;
        if (category === "Global") return `while #${place} in the Ultimate League`;
        if (category === "Division" && leagueValue) return `while #${place} in the ${leagueValue} League`;
        if (category === "Generation" && leagueValue) return `while #${place} in the ${leagueValue} League`;
        if (category === "Exclusive" && leagueValue) return `while #${place} in the ${leagueValue} League`;
        return `while #${place} in the ${category} League`;
    }

    if ((label === "Chronological age – youngest" || label === "Chronological age – oldest") && place) {
        const which = label.endsWith("youngest") ? "youngest" : "oldest";
        return `while being the #${place} ${which} athlete`;
    }

    if ((label === "Pheno Age – lowest" || label === "Bortz Age – lowest") && place) {
        const which = label.startsWith("Pheno") ? "pheno age" : "bortz age";
        return `while being #${place} lowest by ${which}`;
    }

    if (label === "Crowd – most guessed" && place) {
        return `while being #${place} most-guessed by the crowd`;
    }
    if (label === "Crowd – age gap (chrono−crowd)" && place) {
        return `while being #${place} in age-gap vs the crowd`;
    }
    if (label === "Crowd Age – lowest" && place) {
        return `while being #${place} youngest-looking to the crowd`;
    }

    return null;
}

function extractBadgeTitle(tooltip: unknown): string {
    const raw = String(tooltip || "").trim();
    if (!raw) return "";
    const beforeColon = raw.includes(":") ? raw.slice(0, raw.indexOf(":")).trim() : raw;
    return beforeColon
        .replace(/\s*\([^)]*\)\s*$/g, "")
        .trim();
}

function escapeHtml(text: unknown): string {
    return String(text)
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;")
        .replaceAll('"', "&quot;")
        .replaceAll("'", "&#39;");
}

function getDiscountIconClass(component: DiscountComponent | null | undefined): string | null {
    if (!component || !component.isBadge) return null;
    if (component.kind === "personalLink") return "fa-link";
    if (component.kind === "perfectGuess") return "fa-bullseye";
    if (component.kind === "serverBadge") {
        const picker = window.pickIconForServerBadge;
        if (typeof picker === "function" && component.badge) {
            const icon = picker(component.badge);
            if (icon) return icon;
        }
        return "fa-award";
    }
    return "fa-award";
}

function getDiscountBadgeBackground(component: DiscountComponent | null | undefined): string {
    if (!component || !component.isBadge) return BADGE_BG_DEFAULT;
    if (component.kind === "personalLink") return BADGE_BG_PERSONAL;
    if (component.kind === "perfectGuess") return BADGE_BG_BLACK;
    if (component.kind === "serverBadge") {
        const picker = window.pickBackgroundForServerBadge;
        if (typeof picker === "function" && component.badge) {
            const bg = picker(component.badge);
            if (bg) return bg;
        }
    }
    return BADGE_BG_DEFAULT;
}

function getDiscountBadgeFamilyClass(component: DiscountComponent | null | undefined): string {
    if (!component || !component.isBadge) return "";
    if (component.kind === "serverBadge" && component.badge) {
        const picker = window.getBadgeFamilyClass;
        if (typeof picker === "function") {
            return picker(component.badge) || "";
        }
    }
    return "badge-family-utility";
}

function getDiscountBadgeStyle(component: DiscountComponent | null | undefined): string {
    const background = getDiscountBadgeBackground(component);
    if (component?.kind === "serverBadge" && typeof window.styleWithBadgeVars === "function") {
        return window.styleWithBadgeVars(background);
    }
    return background;
}

function createDiscountBadgeChipHtml(component: DiscountComponent | null | undefined): string {
    if (!component || !component.isBadge) return "";
    const icon = getDiscountIconClass(component) || "fa-award";
    const familyClass = getDiscountBadgeFamilyClass(component);
    const badgeClasses = `badge-class${familyClass ? ` ${familyClass}` : ""}`;
    const badgeStyle = getDiscountBadgeStyle(component);
    const compact = "display:inline-flex;vertical-align:middle;align-items:center;justify-content:center;width:22px;height:22px;font-size:0.78rem;margin:0;";
    let tooltip = "";
    let clickUrl = null;

    if (component.kind === "personalLink") {
        tooltip = "Personal page";
        clickUrl = getPersonalLinkUrl(component.athlete);
    } else if (component.kind === "perfectGuess") {
        const names = getExactGuessAthleteNames(component.athlete);
        if (names.length === 1) {
            tooltip = `Bullseye: you guessed ${names[0]}'s age perfectly!`;
        } else if (names.length > 1) {
            tooltip = `Bullseye: you guessed these athletes' ages perfectly: ${names.join(", ")}`;
        } else {
            tooltip = "Bullseye: you guessed an athlete's age perfectly!";
        }
    } else if (component.kind === "serverBadge" && component.badge) {
        if (typeof window.makeTooltipFromServerBadge === "function") {
            tooltip = window.makeTooltipFromServerBadge(component.badge, component.athlete) || "";
        }
        if (typeof window.pickClickUrl === "function") {
            clickUrl = window.pickClickUrl(component.badge, component.athlete);
        }
    }

    const titleAttr = tooltip ? ` title="${escapeHtml(tooltip)}"` : "";
    const rarity = component.kind === 'serverBadge' && component.badge ? window.getBadgeRarity?.(component.badge) : '';
    const rarityAttr = rarity ? ` data-badge-rarity="${rarity}"` : '';
    const accessibleNameAttr = tooltip ? ` aria-label="${escapeHtml(tooltip)}"` : "";
    const chipInner = `<i class="fa ${escapeHtml(icon)}" aria-hidden="true"></i>`;
    if (clickUrl) {
        const personalLinkAttrs = component.kind === "personalLink"
            ? ` target="_blank" rel="noopener"`
            : "";
        return `<a class="${escapeHtml(`${badgeClasses} badge-clickable`)}" href="${escapeHtml(clickUrl)}"${personalLinkAttrs}${accessibleNameAttr}${titleAttr}${rarityAttr} style="${escapeHtml(badgeStyle)} ${compact}">${chipInner}</a>`;
    }
    return tooltip
        ? `<span class="${escapeHtml(`${badgeClasses} badge-explained`)}" role="button" aria-haspopup="dialog" tabindex="0"${accessibleNameAttr}${titleAttr}${rarityAttr} style="${escapeHtml(badgeStyle)} ${compact}">${chipInner}</span>`
        : `<span class="${escapeHtml(badgeClasses)}" aria-hidden="true" style="${escapeHtml(badgeStyle)} ${compact}">${chipInner}</span>`;
}

function createBreakdownHtml(result: DiscountBreakdown): string {
    const ordered = [...result.components].sort((a, b) => {
        if (Boolean(a.isBadge) !== Boolean(b.isBadge)) {
            return a.isBadge ? 1 : -1; // non-badge items first
        }
        if (a.percent !== b.percent) return a.percent - b.percent;
        return String(a.label).localeCompare(String(b.label));
    });
    if (ordered.length === 0) return "0%";

    return ordered.map(c => {
        const badgeChipHtml = createDiscountBadgeChipHtml(c);
        const badgeSlotHtml = `<span class="pro-discount-badge-slot">${badgeChipHtml}</span>`;
        const compactText = escapeHtml(formatCompactDiscountLine(c));
        const textHtml = `<span class="pro-discount-text" data-compact-text="${compactText}">${escapeHtml(formatDiscountLine(c.percent, describeDiscountReason(c)))}</span>`;
        return `<span class="pro-discount-line">${badgeSlotHtml}${textHtml}</span>`;
    }).join("");
}

function createPriceHtml(result: DiscountBreakdown): string {
    const oldText = `$${result.basePriceUsd}`;
    if (result.finalPriceUsd < result.basePriceUsd) {
        return `<span class="pro-old-price">${oldText}</span> <span class="pro-new-price">${result.finalPriceText}</span>`;
    }
    return `<span class="pro-new-price">${oldText}</span>`;
}

window.proDiscounts = {
    PERFECT_GUESS_KEY,
    setPerfectGuessMarker,
    weightForBadge,
    buildDiscountBreakdown,
    createBreakdownText,
    createBreakdownHtml,
    createPriceHtml
};

export {};
