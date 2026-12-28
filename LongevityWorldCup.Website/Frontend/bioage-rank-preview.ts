type BioageRankClock = 'bortz' | 'pheno';

interface BioageRankPreviewOptions {
    clock?: BioageRankClock;
    ageReduction: unknown;
    dateOfBirth: Date;
    measurements?: Record<string, number>;
    reportedCrp?: boolean;
    updating?: { AthleteSlug?: string; Name: string } | null;
}

interface BioageRankPreviewApi {
    applicationUrl: () => string;
    bindFlagPreview: (input: HTMLInputElement, target: HTMLElement, options: FlagOption[],
        athletes: unknown[], handoff: string | null, clock: string | null) => void;
    render: (targetId: string, options: BioageRankPreviewOptions | null | undefined) => Promise<void>;
    clear: (targetId: string) => void;
}

interface RankPreviewTrackOptions {
    component: string;
    step: string;
    outcome: string;
    metadata: { clock: BioageRankClock };
}

declare global {
    interface Window {
        LwcBioAgeRankPreview: BioageRankPreviewApi;
    }
}

(function () {
    interface AthleteDateOfBirth {
        Year: number;
        Month: number;
        Day: number;
    }

    interface AthleteSource {
        AthleteSlug?: string;
        Flag?: string;
        Name?: string;
        DisplayName?: string;
        ProfilePicThumb?: string;
        ProfilePicLeaderboardThumb?: string;
        ProfilePic?: string;
        DateOfBirth: AthleteDateOfBirth;
        Biomarkers: unknown[];
    }

    // Same canonical units as readMeasuredPanel and the public dated panels.
    const phenoMarkers = {
        AlbGL: ['Albumin', 'g/L'],
        CreatUmolL: ['Creatinine', 'µmol/L'],
        GluMmolL: ['Glucose', 'mmol/L'],
        CrpMgL: ['CRP', 'mg/L'],
        Wbc1000cellsuL: ['White blood cells', '10⁹/L'],
        LymPc: ['Lymphocytes', '%'],
        McvFL: ['MCV', 'fL'],
        RdwPc: ['RDW', '%'],
        AlpUL: ['ALP', 'U/L']
    } as const;
    const extraMarkers = {
        UreaMmolL: ['Urea', 'mmol/L'],
        CholesterolMmolL: ['Total cholesterol', 'mmol/L'],
        CystatinCMgL: ['Cystatin C', 'mg/L'],
        Hba1cMmolMol: ['HbA1c', 'mmol/mol'],
        GgtUL: ['GGT', 'U/L'],
        Rbc10e12L: ['Red blood cells', '10¹²/L'],
        MonocytePc: ['Monocytes', '%'],
        NeutrophilPc: ['Neutrophils', '%'],
        AltUL: ['ALT', 'U/L'],
        ShbgNmolL: ['SHBG', 'nmol/L'],
        VitaminDNmolL: ['Vitamin D', 'nmol/L'],
        MchPg: ['MCH', 'pg'],
        ApoA1GL: ['ApoA1', 'g/L']
    } as const;
    const bortzMarkers = { ...phenoMarkers, ...extraMarkers };
    type Marker = keyof typeof bortzMarkers;
    type PhenoBiomarkerSet = { Date: string } & Record<keyof typeof phenoMarkers, number>;
    type BortzBiomarkerSet = { Date: string } & Record<Marker, number>;
    const phenoKeys = Object.keys(phenoMarkers) as Marker[];
    const extraKeys = Object.keys(extraMarkers) as Marker[];
    const bortzKeys = [...phenoKeys, ...extraKeys];

    interface RankRow {
        slug?: string;
        flag?: string;
        name: string;
        displayName: string;
        profilePicThumb?: string;
        dateOfBirth: Date;
        ageReduction: number | null;
        bortzAgeReduction: number | null;
        phenoDraw?: PhenoBiomarkerSet | undefined;
        bortzDraw?: BortzBiomarkerSet | undefined;
        isYou?: boolean;
    }

    interface BiologicalAgeClock {
        calculatePhenoAge?: (values: number[]) => number;
        calculateBortzAge?: (chronologicalAge: number, values: number[]) => number;
    }

    function isObject(value: unknown): value is object {
        return typeof value === 'object' && value !== null && !Array.isArray(value);
    }

    function getOptionalString(value: object, property: string): string | undefined {
        const candidate = Reflect.get(value, property);
        return typeof candidate === 'string' ? candidate : undefined;
    }

    function isAthleteDateOfBirth(value: unknown): value is AthleteDateOfBirth {
        if (!isObject(value)) return false;
        return ['Year', 'Month', 'Day'].every(function (property) {
            return typeof Reflect.get(value, property) === 'number';
        });
    }

    function toAthleteSource(value: unknown): AthleteSource | null {
        if (!isObject(value)) return null;
        const dateOfBirth = Reflect.get(value, 'DateOfBirth');
        const biomarkers = Reflect.get(value, 'Biomarkers');
        if (!isAthleteDateOfBirth(dateOfBirth) || !Array.isArray(biomarkers)) return null;

        const athlete: AthleteSource = { DateOfBirth: dateOfBirth, Biomarkers: biomarkers };
        const optionalProperties = [
            'AthleteSlug',
            'Flag',
            'Name',
            'DisplayName',
            'ProfilePicThumb',
            'ProfilePicLeaderboardThumb',
            'ProfilePic'
        ] as const;
        optionalProperties.forEach(function (property) {
            const candidate = getOptionalString(value, property);
            if (candidate !== undefined) athlete[property] = candidate;
        });
        return athlete;
    }

    function hasFiniteProperties(value: object, properties: readonly string[]): boolean {
        return properties.every(function (property) {
            return Number.isFinite(Reflect.get(value, property));
        });
    }

    'use strict';

    var athletePlaceholderImage = document.querySelector<HTMLMetaElement>('meta[name="lwc-athlete-placeholder"]')?.content
        || '/assets/content-images/play-athlete-placeholder.webp';
    var targetRenderTokens = new Map<string, number>();
    // What each preview on screen was drawn from, once it has finished drawing.
    var shownPreviews = new Map<string, string>();

    function advanceTargetRenderToken(targetId: string): number {
        var nextToken = (targetRenderTokens.get(targetId) || 0) + 1;
        targetRenderTokens.set(targetId, nextToken);
        return nextToken;
    }

    function isCurrentTargetRenderToken(targetId: string, token: number): boolean {
        return targetRenderTokens.get(targetId) === token;
    }

    async function getSharedAthletes(refresh = false): Promise<unknown[]> {
        // The calculator does not prefetch the directory. Keep its first read
        // fresh, then let later renders share the same request and its retries.
        const directory: Window & {
            initializeSharedPageData?(): void;
            getSharedAthletes?(refresh?: boolean): Promise<unknown>;
        } = window;
        const firstRead = !directory.getSharedAthletes;
        if (firstRead) directory.initializeSharedPageData?.();
        const payload = await directory.getSharedAthletes?.(firstRead || refresh);
        if (!Array.isArray(payload)) throw new TypeError('Athlete response was not an array.');
        return payload;
    }

    function isCompletePhenoBiomarkerSet(set: unknown): set is PhenoBiomarkerSet {
        if (!isObject(set) || !getOptionalString(set, 'Date')) return false;
        return hasFiniteProperties(set, phenoKeys) && Number(Reflect.get(set, 'CrpMgL')) > 0;
    }

    function isCompleteBortzBiomarkerSet(set: unknown): set is BortzBiomarkerSet {
        return isCompletePhenoBiomarkerSet(set) && hasFiniteProperties(set, extraKeys);
    }

    function ageAtLabDate(dob: Date, value: string): number {
        // A lab result has a calendar day. The shared age calculator reads
        // local date fields, so give it the same day shown on the standings.
        const timestamp = new Date(value);
        const date = new Date(timestamp.getUTCFullYear(), timestamp.getUTCMonth(), timestamp.getUTCDate());
        // Skip a bad historical panel without rejecting the entire field.
        if (!Number.isFinite(date.getTime()) || !Number.isFinite(dob.getTime()) || date < dob) return NaN;
        var sharedCalculator = Reflect.get(window, 'calculateAgeAtDate');
        if (typeof sharedCalculator === 'function') {
            return (sharedCalculator as (dob: Date, date: Date) => number).call(window, dob, date);
        }

        var age = date.getFullYear() - dob.getFullYear();
        var monthDiff = date.getMonth() - dob.getMonth();
        if (monthDiff < 0 || (monthDiff === 0 && date.getDate() < dob.getDate())) {
            age--;
        }
        return age;
    }

    function getDisplayName(athlete: AthleteSource): string {
        return athlete && typeof athlete.DisplayName === 'string' && athlete.DisplayName.trim()
            ? athlete.DisplayName.trim()
            : athlete && typeof athlete.Name === 'string' ? athlete.Name : '';
    }

    function mapAthlete(value: unknown, clock: BioageRankClock | 'both'): RankRow | null {
        var athlete = toAthleteSource(value);
        if (!athlete) return null;
        var dob = new Date(athlete.DateOfBirth.Year, athlete.DateOfBirth.Month - 1, athlete.DateOfBirth.Day);
        var displayName = getDisplayName(athlete);
        const phenoSummary = clock === 'bortz' ? null : getPhenoSummary(athlete, dob);
        const bortzSummary = clock === 'pheno' ? null : getBortzSummary(athlete, dob);

        if (!phenoSummary && !bortzSummary) return null;

        return {
            slug: athlete.AthleteSlug || '',
            flag: athlete.Flag || '',
            name: athlete.Name || displayName,
            displayName: displayName,
            profilePicThumb: athlete.ProfilePicThumb || athlete.ProfilePicLeaderboardThumb || athlete.ProfilePic || '',
            dateOfBirth: dob,
            ageReduction: phenoSummary ? phenoSummary.ageReduction : null,
            bortzAgeReduction: bortzSummary ? bortzSummary.ageReduction : null,
            phenoDraw: phenoSummary?.draw,
            bortzDraw: bortzSummary?.draw
        };
    }

    function getPhenoSummary(athlete: AthleteSource, dob: Date) {
        var clock = Reflect.get(window, 'PhenoAge') as BiologicalAgeClock | undefined;
        const calculatePhenoAge = clock?.calculatePhenoAge;
        if (typeof calculatePhenoAge !== 'function') return null;

        return bestDraw(athlete, dob, isCompletePhenoBiomarkerSet, (entry, ageAtEntry) => {
            var values = [
                ageAtEntry,
                entry.AlbGL,
                entry.CreatUmolL,
                entry.GluMmolL,
                Math.log(entry.CrpMgL / 10),
                entry.Wbc1000cellsuL,
                entry.LymPc,
                entry.McvFL,
                entry.RdwPc,
                entry.AlpUL
            ];
            return calculatePhenoAge.call(clock, values);
        });
    }

    function getBortzSummary(athlete: AthleteSource, dob: Date) {
        var clock = Reflect.get(window, 'BortzAge') as BiologicalAgeClock | undefined;
        const calculateBortzAge = clock?.calculateBortzAge;
        if (typeof calculateBortzAge !== 'function') return null;

        return bestDraw(athlete, dob, isCompleteBortzBiomarkerSet, (entry, ageAtEntry) => {
            var wbc = entry.Wbc1000cellsuL;
            var values = [
                ageAtEntry,
                entry.AlbGL,
                entry.AlpUL,
                entry.UreaMmolL,
                entry.CholesterolMmolL,
                entry.CreatUmolL,
                entry.CystatinCMgL,
                entry.Hba1cMmolMol,
                entry.CrpMgL,
                entry.GgtUL,
                entry.Rbc10e12L,
                entry.McvFL,
                entry.RdwPc,
                wbc * entry.MonocytePc / 100,
                wbc * entry.NeutrophilPc / 100,
                entry.LymPc,
                entry.AltUL,
                entry.ShbgNmolL,
                entry.VitaminDNmolL,
                entry.GluMmolL,
                entry.MchPg,
                entry.ApoA1GL
            ];
            return calculateBortzAge.call(clock, ageAtEntry, values);
        });
    }

    // Keep the actual panel behind each rank. PhenoStatsCalculator breaks an exact tie by earlier date.
    function bestDraw<T extends PhenoBiomarkerSet>(athlete: AthleteSource, dob: Date,
        complete: (entry: unknown) => entry is T, calculate: (entry: T, age: number) => number) {
        let best: { ageReduction: number; draw: T } | null = null;
        for (const draw of athlete.Biomarkers) {
            if (!complete(draw)) continue;
            const age = ageAtLabDate(dob, draw.Date);
            if (!Number.isFinite(age)) continue;
            const ageReduction = calculate(draw, age) - age;
            if (!Number.isFinite(ageReduction)) continue;
            if (!best || ageReduction < best.ageReduction ||
                (ageReduction === best.ageReduction && draw.Date < best.draw.Date)) {
                best = { ageReduction, draw };
            }
        }
        return best;
    }

    function compareByClock(clock: BioageRankClock): (a: RankRow, b: RankRow) => number {
        return function (a: RankRow, b: RankRow): number {
            var aReduction = getReduction(a, clock);
            var bReduction = getReduction(b, clock);

            if (aReduction === null) return bReduction === null ? 0 : 1;
            if (bReduction === null) return -1;

            if (aReduction < bReduction) return -1;
            if (aReduction > bReduction) return 1;
            if (a.dateOfBirth < b.dateOfBirth) return -1;
            if (a.dateOfBirth > b.dateOfBirth) return 1;
            if (a.name < b.name) return -1;
            if (a.name > b.name) return 1;
            return 0;
        };
    }

    function formatReduction(value: number | null, precision: number): string {
        if (typeof value !== 'number' || !Number.isFinite(value)) return '';
        return (value > 0 ? '+' : '') + value.toFixed(precision) + 'y';
    }

    function getReduction(row: RankRow, clock: BioageRankClock): number | null {
        return clock === 'bortz' ? row.bortzAgeReduction : row.ageReduction;
    }

    interface MarkerDifference {
        key: Marker;
        yours: number;
        theirs: number;
        gap: number;
    }

    function isUpdatingAthlete(row: RankRow, owner: BioageRankPreviewOptions['updating']): boolean {
        if (!owner) return false;
        const slug = typeof owner.AthleteSlug === 'string' && owner.AthleteSlug.trim();
        return slug
            ? slug.toLowerCase().replace(/-/g, '_') === row.slug?.trim().toLowerCase().replace(/-/g, '_')
            : owner.Name === row.name;
    }

    function closestBloodwork(rows: RankRow[], clock: BioageRankClock, options: BioageRankPreviewOptions) {
        const measurements = options.measurements;
        const keys = clock === 'pheno' ? phenoKeys : bortzKeys;
        if (!measurements || !hasFiniteProperties(measurements, keys)) return null;

        // Use published places, before inserting You. An update must never match its owner.
        const field = rows.slice(0, 100);
        const candidates = field.flatMap((row, index) => {
            const draw: Partial<BortzBiomarkerSet> | undefined = clock === 'pheno' ? row.phenoDraw : row.bortzDraw;
            if (!row.slug || !row.displayName || !draw?.Date) return [];
            if (isUpdatingAthlete(row, options.updating)) return [];
            return [{ row, draw, rank: index + 1 }];
        });
        if (candidates.length < 2) return null;

        // |z(you) - z(athlete)| = |you - athlete| / SD. Fit the population SD only
        // on the ranked draws. A constant marker or a CRP limit cannot separate two readings.
        const scales = keys.flatMap(key => {
            if (key === 'CrpMgL' && options.reportedCrp) return [];
            const values = candidates.map(({ draw }) => draw[key]!);
            if (values.every(value => value === values[0])) return [];
            const mean = values.reduce((sum, value) => sum + value, 0) / values.length;
            const sd = Math.sqrt(values.reduce((sum, value) => sum + (value - mean) ** 2, 0) / values.length);
            return sd > 0 && Number.isFinite(sd) ? [{ key, sd }] : [];
        });
        if (scales.length < 2) return null;

        let best: { row: RankRow; rank: number; date: string; differences: MarkerDifference[]; distance: number } | null = null;
        for (const { row, rank, draw } of candidates) {
            const differences = scales.map(({ key, sd }) => {
                const yours = measurements[key]!;
                const theirs = draw[key]!;
                return { key, yours, theirs, gap: Math.abs(yours - theirs) / sd };
            });
            const distance = differences.reduce((sum, difference) => sum + difference.gap, 0) / differences.length;
            // Keep the higher official rank on ties, including unit-conversion roundoff.
            if (Number.isFinite(distance) && (!best || distance < best.distance - 1e-12)) {
                best = { row, rank, date: draw.Date!, differences, distance };
            }
        }
        if (!best) return null;
        best.differences.sort((a, b) => a.gap - b.gap);
        return { ...best, fieldSize: field.length };
    }

    function comparisonRow({ key, yours, theirs }: MarkerDifference, caption: string): string {
        const [label, unit] = bortzMarkers[key];
        let precision = 2;
        const format = (value: number) => Number(value.toFixed(precision)).toString();
        while (precision < 6 && ((Math.abs(yours - theirs) > 1e-9 && format(yours) === format(theirs))
            || (yours !== 0 && format(yours) === '0') || (theirs !== 0 && format(theirs) === '0'))) precision++;
        return '<tr><th scope="row">' + label + ' <small>' + unit + '</small><span>' + caption + '</span></th>' +
            '<td>' + format(yours) + '</td><td>' + format(theirs) + '</td></tr>';
    }

    function bloodworkHtml(rows: RankRow[], clock: BioageRankClock, options: BioageRankPreviewOptions): string {
        const match = closestBloodwork(rows, clock, options);
        if (!match) return '';
        const { row, differences, rank, fieldSize } = match;
        const first = differences[0]!;
        const last = differences[differences.length - 1]!;
        const tied = last.gap - first.gap < 1e-12;
        const league = clock === 'pheno' ? 'Pheno Age' : 'Bortz Age';
        const date = new Date(match.date).toLocaleDateString('en-GB',
            { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
        const flag = window.LwcFlags?.renderFlagIcon(row.flag, 'bloodwork-flag') ?? '';
        const name = escapeHtml(row.displayName);
        const shortName = row.displayName.split(/\s+/)[0]!;
        const column = /^\p{L}{3,9}$/u.test(shortName) && !/^(you|the|prof)$/i.test(shortName)
            ? escapeHtml(shortName) : 'Athlete';
        const link = '/athlete/' + encodeURIComponent(row.slug!.replace(/_/g, '-'));
        const field = fieldSize === 100 ? 'the top 100 ' + league + ' athletes' : 'all ' + fieldSize + ' ' + league + ' athletes';
        return '<section class="bloodwork-match" aria-label="Closest bloodwork match">' +
            '<details><summary class="bloodwork-heading">Closest bloodwork match<i class="fas fa-circle-info" aria-hidden="true"></i></summary>' +
            '<p>We compare ' + differences.length + ' markers from your test with the ranked tests of ' + field +
            (options.updating ? ', excluding your own' : '') +
            '. We adjust for how much each marker varies across athletes and find the smallest average gap.' +
            (options.reportedCrp ? ' Your CRP report gives no exact value, so we left it out.' : '') + '</p></details>' +
            '<a class="bloodwork-profile" data-bloodwork-clock="' + clock + '" href="' + link + '" referrerpolicy="no-referrer">' +
            '<span class="bloodwork-portrait">' + buildAvatar(row) + flag + '</span>' +
            '<span class="bloodwork-person"><strong>' + name + '</strong>' +
            '<small>#' + rank + ' in ' + league + ' · <time>' + date + '</time></small></span>' +
            '<span class="bloodwork-action"><span>View profile</span><i class="fas fa-chevron-right" aria-hidden="true"></i></span></a>' +
            '<table aria-label="Your blood markers compared with ' + name + '"><thead><tr>' +
            '<th scope="col">Blood marker</th><th scope="col">You</th><th scope="col">' + column + '</th></tr></thead><tbody>' +
            comparisonRow(first, tied ? 'Joint closest' : 'Closest match') +
            comparisonRow(last, tied ? 'Joint closest' : 'Biggest difference') + '</tbody></table></section>';
    }

    function chooseReductionPrecision(rows: RankRow[], clock: BioageRankClock): number {
        var values = rows
            .map(function (row) { return getReduction(row, clock); })
            .filter(function (value): value is number { return Number.isFinite(value); });
        var maxPrecision = 6;

        for (var precision = 1; precision <= maxPrecision; precision++) {
            var buckets = new Map<string, number[]>();
            var hasHiddenDifference = values.some(function (value: number) {
                var key = value.toFixed(precision);
                var bucket = buckets.get(key) || [];
                if (!buckets.has(key)) buckets.set(key, bucket);
                var differs = bucket.some(function (existing: number) {
                    return Math.abs(existing - value) > 1e-9;
                });
                bucket.push(value);
                return differs;
            });

            if (!hasHiddenDifference) return precision;
        }

        return maxPrecision;
    }

    function escapeHtml(text: unknown): string {
        return String(text)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function ordinal(value: number): string {
        var n = Math.abs(Math.round(value));
        var mod100 = n % 100;
        if (mod100 >= 11 && mod100 <= 13) return n + 'th';
        switch (n % 10) {
            case 1: return n + 'st';
            case 2: return n + 'nd';
            case 3: return n + 'rd';
            default: return n + 'th';
        }
    }

    function initialsFromName(name: string): string {
        return String(name || '')
            .trim()
            .split(/\s+/)
            .filter(Boolean)
            .slice(0, 2)
            .map(function (part: string) { return part.charAt(0).toUpperCase(); })
            .join('') || '?';
    }

    function buildAvatar(row: RankRow): string {
        if (row.isYou) {
            return '<span class="bioage-rank-row-avatar bioage-rank-row-avatar-placeholder" data-lwc-image-role="illustration" aria-hidden="true">' +
                '<img src="' + escapeHtml(athletePlaceholderImage) + '" alt="" loading="lazy" decoding="async">' +
                '</span>';
        }

        var name = row.displayName || row.name || '';
        var image = row.profilePicThumb || '';
        if (image) {
            return '<span class="bioage-rank-row-avatar" data-lwc-image-role="athlete" data-athlete-name="' + escapeHtml(name) + '" aria-hidden="true">' +
                '<img src="' + escapeHtml(image) + '" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer">' +
                '</span>';
        }

        return '<span class="bioage-rank-row-avatar bioage-rank-row-avatar-fallback" aria-hidden="true">' +
            escapeHtml(initialsFromName(name)) +
            '</span>';
    }

    function buildNearbyRows(rows: RankRow[], youIndex: number, clock: BioageRankClock): string {
        var start = Math.max(0, youIndex - 2);
        var end = Math.min(rows.length, youIndex + 3);
        var visibleRows = rows.slice(start, end);
        var precision = chooseReductionPrecision(visibleRows, clock);
        var html = '';
        for (var i = start; i < end; i++) {
            var row = rows[i];
            if (!row) continue;
            var isYou = row.isYou;
            var reduction = getReduction(row, clock);
            var nameHtml = escapeHtml(isYou ? 'You' : row.displayName);
            if (!isYou && row.slug) {
                var profileSlug = String(row.slug).trim().replace(/_/g, '-');
                nameHtml = '<a href="/athlete/' + encodeURIComponent(profileSlug) + '">' + nameHtml + '</a>';
            }
            html += '<div class="bioage-rank-row' + (isYou ? ' current' : '') + '" style="--rank-row-offset:' + (i - youIndex) + '">' +
                '<span class="bioage-rank-row-place">#' + (i + 1) + '</span>' +
                buildAvatar(row) +
                '<span class="bioage-rank-row-name">' + nameHtml + '</span>' +
                '<span class="bioage-rank-row-score">' + escapeHtml(formatReduction(reduction, precision)) + '</span>' +
                '</div>';
        }
        return html;
    }

    function installAvatarFallbacks(target: HTMLElement): void {
        target.querySelectorAll<HTMLImageElement>('.bioage-rank-row-avatar img').forEach(function (image) {
            const showInitials = function (): void {
                const avatar = image.parentElement;
                if (!avatar || !avatar.contains(image)) return;
                const name = avatar.dataset['athleteName'] || avatar.closest('.bioage-rank-row')?.querySelector('.bioage-rank-row-name')?.textContent || '';
                avatar.classList.add('bioage-rank-row-avatar-fallback');
                avatar.textContent = initialsFromName(name);
            };
            image.addEventListener('error', showInitials, { once: true });
            if (image.complete && image.naturalWidth === 0) showInitials();
        });
    }

    // Keep the invitation for retries until navigation actually leaves this page.
    let invitationParams = new URLSearchParams(location.search);

    function invitedFlag(): string {
        const flag = invitationParams.get('team')?.trim();
        if (!flag || invitationParams.get('update') === '1' || !window.LwcFlags?.canEnter(flag)) return '';
        return window.LwcFlags.getCanonicalFlagName(flag);
    }

    function applicationUrl(): string {
        const flag = invitedFlag();
        if (!flag) return '/apply';

        // Hand off the invitation once. Returning to this calculator must not
        // overwrite the flag the applicant has since chosen on the form.
        const url = new URL(location.href);
        url.searchParams.delete('team');
        history.replaceState(history.state, '', url);
        return '/apply?team=' + encodeURIComponent(flag);
    }

    function showInvitation(): void {
        const flag = invitedFlag();
        const title = document.getElementById('mainPageTitleH2');
        if (!flag || !title || !window.LwcFlags) return;
        const team = document.createElement('div');
        team.className = 'flag-invitation';
        team.innerHTML = window.LwcFlags.renderFlagIcon(flag);
        team.append('Represent ' + flag);
        title.after(team);
        window.addEventListener('pageshow', event => {
            if (!event.persisted) return;
            invitationParams = new URLSearchParams(location.search);
            if (!invitedFlag()) team.remove();
        });
    }
    // These modules load in parallel. A fast preview import may precede flags.js.
    void Promise.resolve(window.modulesReady).then(() => {
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', showInvitation, { once: true });
        else showInvitation();
    }, () => {});

    function projectFlag(rows: RankRow[], entrant: RankRow, clock: BioageRankClock, flag: string) {
        const flags = window.LwcFlags;
        if (!flags || !flag || !Number.isFinite(getReduction(entrant, clock)) ||
            !rows.some(row => Number.isFinite(getReduction(row, clock)))) return null;
        const key = flags.getFlagRouteSlug(flag);
        const rules: Record<string, FlagRankingRule<RankRow>> = {
            [clock]: [row => getReduction(row, clock)!, row => Number.isFinite(getReduction(row, clock)), compareByClock(clock)]
        };
        const entries = rows.map(athlete => ({ athlete }));
        const before = flags.buildTeams(entries, clock, rules).find(team => team.key === key);
        const you = { ...entrant, flag, isYou: true };
        entries.push({ athlete: you });
        const after = flags.buildTeams(entries, clock, rules).find(team => team.key === key);
        if (!after || (before?.rank && (!after.rank || after.rank >= before.rank))) return null;
        return { clock, before, after };
    }

    function flagImpact(projection: ReturnType<typeof projectFlag>, bothClocks = false): string {
        if (!projection) return '';
        const { clock, before, after } = projection;
        const label = bothClocks ? 'Bortz &amp; Pheno' : clock === 'bortz' ? 'Bortz Age by Flag' : 'Pheno Age by Flag';
        const name = escapeHtml(after.flag);
        const count = after.top.length;
        const headline = before?.rank
            ? name + ' would climb from #' + before.rank + ' to #' + after.rank
            : after.rank ? 'With you, ' + name + ' would rank #' + after.rank
            : before ? 'You’d join ' + escapeHtml(before.top[0]!.displayName) + ' for ' + name
            : 'You’d start ' + name + '’s team';
        const faces = after.top.map(row => row.isYou
            ? '<span class="flag-impact-you">You</span>' : buildAvatar(row)).join('')
            + '<span class="flag-impact-empty"></span>'.repeat(3 - count);
        return '<div class="flag-impact-row" data-clock="' + clock + '" data-rank="' + (after.rank ?? '') + '">' +
            '<span class="flag-impact-faces" aria-hidden="true">' + faces + '</span>' +
            '<span><strong>' + headline + '</strong><small>' + label +
            (after.rank ? '' : ' · <span>' + count + '/3 to qualify</span>') + '</small></span></div>';
    }

    function bindFlagPreview(input: HTMLInputElement, target: HTMLElement, options: FlagOption[],
        athletes: unknown[], handoff: string | null, clock: string | null): void {
        const flags = window.LwcFlags;
        if (!flags || !handoff || (clock !== 'pheno' && clock !== 'bortz')) return;
        // Rebuild from the exact lab panel being submitted. The stored differences
        // are rounded for display and can reverse two closely spaced teams.
        const clocks = clock === 'bortz' ? 'both' : 'pheno';
        let entrant: RankRow | null;
        try { entrant = mapAthlete(JSON.parse(handoff), clocks); }
        catch { return; }
        if (!entrant || !Number.isFinite(getReduction(entrant, clock))) return;
        const rows = athletes.map(value => mapAthlete(value, clocks)).filter((row): row is RankRow => row !== null);
        if (!rows.length) return;
        const names = new Map(options.map(option => [option.key, option.name]));
        let lastFlag: string | undefined;
        const update = () => {
            const flag = flags.canEnter(input.value) ? names.get(flags.getFlagFilterKey(input.value)) : undefined;
            if (lastFlag === flag) return;
            lastFlag = flag;
            const primary = flag ? projectFlag(rows, entrant, clock, flag) : null;
            const secondary = flag && clock === 'bortz' ? projectFlag(rows, entrant, 'pheno', flag) : null;
            // Combine the clocks only if the same teammates and the same change in rank would be shown twice.
            const shared = primary && secondary && primary.before?.rank === secondary.before?.rank &&
                primary.after.rank === secondary.after.rank && primary.after.top.length === secondary.after.top.length &&
                primary.after.top.every(row => row.isYou || secondary.after.top.includes(row));
            target.innerHTML = shared ? flagImpact(primary, true) : flagImpact(primary) + flagImpact(secondary);
            target.hidden = !target.childElementCount;
            installAvatarFallbacks(target);
        };
        input.addEventListener('input', update);
        input.addEventListener('change', update);
        window.addEventListener('pageshow', update);
        update();
    }

    function buildHtml(
        clock: BioageRankClock,
        rank: number,
        rankedFieldSize: number,
        topPercent: number,
        rows: RankRow[],
        youIndex: number
    ): string {
        var title = clock === 'bortz' ? 'Hypothetical Bortz Age rank' : 'Hypothetical Pheno Age rank';
        var leagueName = clock === 'bortz' ? 'Bortz Age' : 'Pheno Age';
        return '<div class="bioage-rank-summary">' +
            '<div class="bioage-rank-number">#' + rank + '</div>' +
            '<div class="bioage-rank-copy">' +
            '<div class="bioage-rank-label">' + title + '</div>' +
            '<div class="bioage-rank-meta">' + leagueName + ' &middot; ' + rank + ' of ' + rankedFieldSize + '</div>' +
            '<div class="bioage-rank-percentile">Top ' + topPercent + '%</div>' +
            '</div>' +
            '</div>' +
            buildFieldStrip(rows, youIndex, clock) +
            '<div class="bioage-rank-neighbors">' + buildNearbyRows(rows, youIndex, clock) + '</div>';
    }

    // The whole field at a glance: a histogram of every ranked age reduction,
    // best on the left, with your place marked. Wordless and decorative; the
    // summary above carries the numbers for assistive technology.
    function buildFieldStrip(rows: RankRow[], youIndex: number, clock: BioageRankClock): string {
        var values = rows.map(function (row) { return getReduction(row, clock); })
            .filter(function (value): value is number { return typeof value === 'number' && Number.isFinite(value); });
        var you = rows[youIndex];
        var youValue = you ? getReduction(you, clock) : null;
        if (values.length < 3 || typeof youValue !== 'number' || !Number.isFinite(youValue)) return '';
        var best = Math.min.apply(null, values);
        var worst = Math.max.apply(null, values);
        var span = worst - best || 1;
        var binCount = Math.min(36, Math.max(12, Math.round(values.length / 6)));
        var bins: number[] = [];
        for (var b = 0; b < binCount; b++) bins.push(0);
        values.forEach(function (value) {
            var index = Math.min(binCount - 1, Math.floor((value - best) / span * binCount));
            bins[index] = (bins[index] || 0) + 1;
        });
        var tallest = Math.max.apply(null, bins) || 1;
        var youBin = Math.min(binCount - 1, Math.floor((youValue - best) / span * binCount));
        var youX = ((youValue - best) / span) * 100;
        var bars = bins.map(function (count, index) {
            var height = count ? Math.max(8, Math.round(count / tallest * 100)) : 0;
            var state = index < youBin ? 'ahead' : index === youBin ? 'you' : 'behind';
            return '<span class="bioage-rank-bin bioage-rank-bin--' + state + '" style="--bin-h:' + height + '%;--bin-i:' + index + '"></span>';
        }).join('');
        return '<div class="bioage-rank-field" aria-hidden="true" style="--rank-you-x:' + youX.toFixed(2) + '%;--rank-bins:' + binCount + '">' +
            '<div class="bioage-rank-bins">' + bars + '</div>' +
            '<span class="bioage-rank-marker"><span class="bioage-rank-marker-dot"></span></span>' +
            '</div>';
    }

    // The actual rank and marker position are available immediately. Only the
    // decorative field and nearby rows animate into place.
    function playRankReveal(target: HTMLElement, renderToken: number): void {
        target.classList.remove('bioage-rank-revealing');
        if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
        void target.offsetWidth;
        target.classList.add('bioage-rank-revealing');
        window.setTimeout(function () {
            if (isCurrentTargetRenderToken(target.id, renderToken)) target.classList.remove('bioage-rank-revealing');
        }, 1600);
    }

    function trackRankPreview(eventName: string, clock: BioageRankClock, outcome: string): void {
        var tracker = Reflect.get(window, 'LwcSiteStats') as LwcSiteStatisticsApi | undefined;
        if (!tracker || typeof tracker.track !== 'function') return;
        tracker.track(eventName, {
            component: 'rank_preview',
            step: 'field_rank',
            outcome: outcome,
            metadata: { clock: clock }
        } satisfies RankPreviewTrackOptions);
    }

    function renderLoadError(
        target: HTMLElement,
        targetId: string,
        options: BioageRankPreviewOptions
    ): void {
        const recovery = document.createElement('div');
        const message = document.createElement('p');
        const retryButton = document.createElement('button');

        recovery.className = 'bioage-rank-error';
        recovery.setAttribute('role', 'alert');
        message.textContent = 'Rank preview could not load.';
        retryButton.type = 'button';
        retryButton.className = 'bioage-rank-retry';
        retryButton.textContent = 'Retry';
        retryButton.addEventListener('click', function () {
            void render(targetId, options, true);
        });

        recovery.append(message, retryButton);
        target.replaceChildren(recovery);
    }

    function previewKey(clock: BioageRankClock, ageReduction: number, options: BioageRankPreviewOptions): string {
        return JSON.stringify([clock, ageReduction, options.dateOfBirth.getTime(), options.measurements ?? null,
            !!options.reportedCrp, options.updating?.AthleteSlug ?? options.updating?.Name ?? null, invitedFlag()]);
    }

    // Patch the preview on screen into the new one node by node. A name under a
    // finger or the keyboard stays the same element in the same place, so a
    // press that began before the update still lands on it.
    function patchPreview(from: Node, to: Node): void {
        if (from instanceof Element && to instanceof Element) {
            Array.from(from.attributes).forEach(function (attribute) {
                // A reader may have opened the bloodwork explanation.
                if (!to.hasAttribute(attribute.name) && !(attribute.name === 'open' && from.localName === 'details')) {
                    from.removeAttribute(attribute.name);
                }
            });
            Array.from(to.attributes).forEach(function (attribute) {
                if (from.getAttribute(attribute.name) !== attribute.value) from.setAttribute(attribute.name, attribute.value);
            });
        } else if (from.nodeValue !== to.nodeValue) {
            from.nodeValue = to.nodeValue;
        }
        var current = Array.from(from.childNodes);
        Array.from(to.childNodes).forEach(function (next, index) {
            var node = current[index];
            if (!node) from.appendChild(next);
            else if (node.nodeType === next.nodeType && node.nodeName === next.nodeName) patchPreview(node, next);
            else from.replaceChild(next, node);
        });
        current.slice(to.childNodes.length).forEach(function (node) { node.remove(); });
    }

    function clearTargetAccessibilityState(target: HTMLElement): void {
        target.removeAttribute('role');
        target.removeAttribute('aria-atomic');
        target.removeAttribute('aria-busy');
        target.setAttribute('aria-live', 'polite');
    }

    function render(
        targetId: string,
        options: BioageRankPreviewOptions | null | undefined,
        refresh = false
    ): Promise<void> {
        const target = document.getElementById(targetId);
        if (!(target instanceof HTMLElement) || !options) return Promise.resolve();
        var clock: BioageRankClock = options.clock === 'bortz' ? 'bortz' : 'pheno';
        var ageReduction = Number(options.ageReduction);
        var key = Number.isFinite(ageReduction) && options.dateOfBirth instanceof Date
            ? previewKey(clock, ageReduction, options) : null;
        // Leaving a field recalculates the same result. Redrawing it would take
        // the name being pressed out from under the press.
        if (key && shownPreviews.get(targetId) === key && !target.hidden) return Promise.resolve();
        var shown = shownPreviews.has(targetId) && !target.hidden;
        shownPreviews.delete(targetId);
        var renderToken = advanceTargetRenderToken(targetId);
        target.classList.remove('bioage-rank-revealing');

        if (!key) {
            target.hidden = true;
            target.innerHTML = '';
            clearTargetAccessibilityState(target);
            return Promise.resolve();
        }

        target.hidden = false;
        target.setAttribute('aria-live', 'polite');
        target.setAttribute('role', 'status');
        target.setAttribute('aria-atomic', 'true');
        target.setAttribute('aria-busy', 'true');
        // A changed result keeps the old rows in place until the new ones are ready.
        if (!shown) {
            const loading = document.createElement('div');
            loading.className = 'bioage-rank-loading';
            loading.textContent = 'Calculating rank...';
            target.replaceChildren(loading);
        }
        trackRankPreview('rank_preview_requested', clock, 'requested');

        return getSharedAthletes(refresh)
            .then(function (athletes: unknown[]) {
                if (!isCurrentTargetRenderToken(targetId, renderToken)) return;

                const compare = compareByClock(clock);
                const published = athletes.map(value => mapAthlete(value, clock))
                    .filter((row): row is RankRow => row !== null)
                    .sort(compare);

                // A new result replaces the entrant's own place in the preview.
                // Keep the published order intact for the bloodwork comparison.
                const matches = options.updating ? published.filter(row => isUpdatingAthlete(row, options.updating)) : [];
                // A legacy selection without a slug can have more than one namesake.
                const prior = matches.length === 1 ? matches[0] : undefined;
                const you: RankRow = {
                    name: prior?.name ?? 'You',
                    displayName: 'You',
                    dateOfBirth: options.dateOfBirth,
                    ageReduction: clock === 'pheno' ? ageReduction : null,
                    bortzAgeReduction: clock === 'bortz' ? ageReduction : null,
                    isYou: true
                };
                const rows = published.filter(row => row !== prior);
                const next = rows.findIndex(row => compare(you, row) < 0);
                const youIndex = next < 0 ? rows.length : next;
                rows.splice(youIndex, 0, you);

                var rank = youIndex + 1;
                var rankedFieldSize = rows.length;
                var topPercent = Math.max(1, Math.ceil(rank / rankedFieldSize * 100));
                const team = flagImpact(projectFlag(published, you, clock, invitedFlag()));
                const html = (team ? '<div class="flag-impact">' + team + '</div>' : '')
                    + buildHtml(clock, rank, rankedFieldSize, topPercent, rows, youIndex)
                    + bloodworkHtml(published, clock, options);
                if (shown) {
                    const next = document.createElement('template');
                    next.innerHTML = html;
                    patchPreview(target, next.content);
                } else {
                    target.innerHTML = html;
                }
                installAvatarFallbacks(target);
                target.setAttribute('aria-busy', 'false');
                shownPreviews.set(targetId, key!);
                if (!shown) playRankReveal(target, renderToken);
            })
            .catch(function () {
                if (!isCurrentTargetRenderToken(targetId, renderToken)) return;

                target.hidden = false;
                target.removeAttribute('aria-live');
                target.removeAttribute('role');
                target.removeAttribute('aria-atomic');
                target.setAttribute('aria-busy', 'false');
                renderLoadError(target, targetId, options);
                trackRankPreview('rank_preview_failed', clock, 'failed');
            });
    }

    function clear(targetId: string): void {
        var target = document.getElementById(targetId);
        if (!(target instanceof HTMLElement)) return;
        advanceTargetRenderToken(targetId);
        shownPreviews.delete(targetId);
        target.classList.remove('bioage-rank-revealing');
        target.hidden = true;
        target.innerHTML = '';
        clearTargetAccessibilityState(target);
    }

    // Reuse the calculator's own directory request without delaying the draft.
    if (invitationParams.get('update') === '1') {
        void Promise.resolve(window.modulesReady).then(async () => {
            const results = window.LwcResultWait;
            if (results?.read().length) results.reconcile(await getSharedAthletes());
        }).catch(() => {});
    }

    window.LwcBioAgeRankPreview = {
        applicationUrl,
        bindFlagPreview,
        render: render,
        clear: clear
    };
})();

export {};
