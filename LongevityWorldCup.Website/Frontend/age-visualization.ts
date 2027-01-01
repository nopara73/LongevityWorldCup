/**
 * Age Visualization Module
 * Radar chart of domain percentiles (pheno age or Bortz) with age reduction in the center.
 */

(function () {
    'use strict';

    type PhenoDomainKey = 'immune' | 'liver' | 'kidney' | 'metabolic' | 'inflammation';
    type PhenoContributor =
        | 'calculateImmunePhenoAgeContributor'
        | 'calculateLiverPhenoAgeContributor'
        | 'calculateKidneyPhenoAgeContributor'
        | 'calculateMetabolicPhenoAgeContributor'
        | 'calculateInflammationPhenoAgeContributor';
    type BortzDomain = 'Immune' | 'Liver' | 'Kidney' | 'Metabolism' | 'Inflammation' | 'Vitamin D';
    type ChronologicalAgeKey = 'chronoAtLowestPhenoAge' | 'chronoAtLowestBortzAge';

    interface PhenoDomain {
        readonly key: PhenoDomainKey;
        readonly label: string;
        readonly contributor: PhenoContributor;
    }

    interface BiomarkerDisplay {
        readonly short: string;
        readonly unit: string;
        readonly fromStored?: (value: number) => number;
    }

    interface ClockPayload {
        readonly historyIndex?: number | undefined;
        readonly data: RadarData;
        readonly bio: number;
        readonly chrono: number;
        readonly date: string | null;
    }

    interface ClockState {
        readonly readings: readonly ClockPayload[];
        selectedIndex: number;
    }

    interface RadarTooltipItem {
        readonly raw: unknown;
        readonly dataIndex: number;
    }

    interface RadarPoint {
        readonly x: number;
        readonly y: number;
    }

    interface RadarScale {
        readonly xCenter: number;
        readonly yCenter: number;
        readonly drawingArea?: number;
        getPointLabelPosition(index: number): RadarLabelBox;
        getPointPositionForValue(index: number, value: number): RadarPoint;
    }

    interface RadarLabelChart {
        readonly width: number;
        readonly data: { readonly datasets: ReadonlyArray<{ readonly data: readonly unknown[] }> };
    }

    interface RadarPluginChart {
        readonly ctx: CanvasRenderingContext2D;
        readonly width?: number;
        readonly data: RadarChartInstance['data'];
        getActiveElements(): Array<{ index: number }>;
        readonly scales?: { readonly r?: RadarScale };
    }

    // Pheno Age: 5 domains (Immune first for radar; aligned with Best domain badges)
    var PHENO_DOMAINS: readonly PhenoDomain[] = [
        { key: 'immune', label: 'Immune', contributor: 'calculateImmunePhenoAgeContributor' },
        { key: 'liver', label: 'Liver', contributor: 'calculateLiverPhenoAgeContributor' },
        { key: 'kidney', label: 'Kidney', contributor: 'calculateKidneyPhenoAgeContributor' },
        { key: 'metabolic', label: 'Metabolism', contributor: 'calculateMetabolicPhenoAgeContributor' },
        { key: 'inflammation', label: 'Inflammation', contributor: 'calculateInflammationPhenoAgeContributor' }
    ];
    // Pheno biomarker index -> { shortName, unit, fromStored? } for tooltips. Stored order: age, albumin, creatinine, glucose, log(crp/10), wbc, lymphocyte, mcv, rcdw, ap
    var PHENO_BIOMARKER_DISPLAY: Readonly<Record<number, BiomarkerDisplay>> = {
        1: { short: 'Albumin', unit: 'g/L' },
        2: { short: 'Creatinine', unit: 'µmol/L' },
        3: { short: 'Glucose', unit: 'mmol/L' },
        4: { short: 'CRP', unit: 'mg/L', fromStored: function (v: number) { return 10 * Math.exp(v); } },
        5: { short: 'WBC', unit: '10⁹/L' },
        6: { short: 'Lymphocytes', unit: '%' },
        7: { short: 'MCV', unit: 'fL' },
        8: { short: 'RDW', unit: '%' },
        9: { short: 'ALP', unit: 'U/L' }
    };
    var PHENO_DOMAIN_BIOMARKER_INDICES: Readonly<Record<PhenoDomainKey, readonly number[]>> = {
        immune: [5, 6, 7, 8],
        liver: [1, 9],
        kidney: [2],
        metabolic: [3],
        inflammation: [4]
    };

    // Bortz: 6 domains used for athlete profile radar and Best domain badges (aligned with BadgeDataService.cs).
    // Feature indices in window.BortzAge.features: 0=age, 1=albumin, 2=alp, 3=urea, 4=cholesterol, 5=creatinine, 6=cystatin_c, 7=hba1c, 8=crp, 9=ggt, 10=rbc, 11=mcv, 12=rdw, 13=monocyte, 14=neutrophil, 15=lymphocyte, 16=alt, 17=shbg, 18=vitamin_d, 19=glucose, 20=mch, 21=apoa1
    // Excluded from contribution only (controversial direction): urea, cholesterol, creatinine, alt, shbg, mch
    var BORTZ_CONTRIBUTION_EXCLUDED: Readonly<Record<number, 1>> = { 3: 1, 4: 1, 5: 1, 16: 1, 17: 1, 20: 1 };
    var BORTZ_DOMAIN_INDICES: Readonly<Record<BortzDomain, readonly number[]>> = {
        Immune: [15, 14, 13, 10, 11, 20, 12],
        Liver: [1, 16, 2, 9],
        Kidney: [3, 5, 6],
        Metabolism: [19, 7, 4, 21],
        Inflammation: [8],
        'Vitamin D': [17, 18]
    };
    var BORTZ_DOMAIN_LABELS: readonly BortzDomain[] = ['Immune', 'Liver', 'Kidney', 'Metabolism', 'Inflammation', 'Vitamin D'];
    // Bortz feature index -> unit for tooltips (indices match window.BortzAge.features)
    var BORTZ_BIOMARKER_UNITS: Readonly<Record<number, string>> = {
        0: 'years', 1: 'g/L', 2: 'U/L', 3: 'mmol/L', 4: 'mmol/L', 5: 'µmol/L', 6: 'mg/L', 7: 'mmol/mol',
        8: 'mg/L', 9: 'U/L', 10: '10¹²/L', 11: 'fL', 12: '%', 13: '10⁹/L', 14: '10⁹/L', 15: '%',
        16: 'U/L', 17: 'nmol/L', 18: 'nmol/L', 19: 'mmol/L', 20: 'pg', 21: 'g/L'
    };

    /** Bortz domain contribution (sum of (x-mean)*coeff for indices in that domain, excluding controversial biomarkers). Lower = better. */
    function getBortzDomainContribution(
        values: readonly number[],
        featureIndices: readonly number[]
    ): number {
        var bortzAge = window.BortzAge;
        if (!bortzAge || !values || values.length !== bortzAge.features.length)
            return NaN;
        var sum = 0;
        for (var i = 0; i < featureIndices.length; i++) {
            var idx = featureIndices[i];
            if (idx === undefined) continue;
            if (BORTZ_CONTRIBUTION_EXCLUDED[idx]) continue;
            var f = bortzAge.features[idx];
            var x = values[idx];
            if (!f || x === undefined) return NaN;
            var contribution = bortzAge.calculateFeatureContribution(x, f);
            if (!Number.isFinite(contribution)) return NaN;
            sum += contribution;
        }
        return sum * 10;
    }

    function formatTooltipValue(val: number | undefined): string {
        if (val !== val || val === undefined) return '—';
        if (Number.isInteger(val)) return String(val);
        if (Math.abs(val) < 0.005) return String(Number(val.toPrecision(3)));
        return Number(val).toFixed(2).replace(/\.?0+$/, '');
    }

    // Markers a reader may read in their lab's US units (result-units.ts).
    var PHENO_BIOMARKER_FIELDS: Readonly<Record<number, string>> = { 1: 'AlbGL', 2: 'CreatUmolL', 3: 'GluMmolL' };
    var BORTZ_BIOMARKER_FIELDS: Readonly<Record<number, string>> = {
        1: 'AlbGL', 3: 'UreaMmolL', 4: 'CholesterolMmolL', 5: 'CreatUmolL', 6: 'CystatinCMgL', 7: 'Hba1cMmolMol',
        18: 'VitaminDNmolL', 19: 'GluMmolL', 21: 'ApoA1GL'
    };
    function tooltipReading(field: string | undefined, value: number | undefined, unit: string): string {
        var text = formatTooltipValue(value);
        var units = window.LwcResultUnits;
        if (!units || value === undefined || !Number.isFinite(value)) return text + (unit ? ' ' + unit : '');
        var shown = units.unit(field, unit);
        return units.reading(field, value, text) + (shown ? ' ' + shown : '');
    }
    // A domain's readings are written when they are read, in the units chosen then.
    function liveRadarData(labels: string[], values: number[], lines: Array<Array<() => string>>): RadarData {
        return Object.defineProperty({ labels: labels, values: values }, 'tooltipContributors', {
            enumerable: true,
            get: function (): string[][] { return lines.map(function (domain) { return domain.map(function (line) { return line(); }); }); }
        }) as RadarData;
    }

    /** Capitalize biomarker id for tooltip (e.g. "glucose" -> "Glucose", "vitamin_d" -> "Vitamin D"). */
    function formatBortzLabel(id: string): string {
        if (!id) return '—';
        return id.split('_').map(function (part: string) { return part.charAt(0).toUpperCase() + part.slice(1).toLowerCase(); }).join(' ');
    }

    /** For a list of athletes with scores (lower = better), compute percentile for the current athlete. 0–100, higher = better. */
    function scoreToPercentile(currentScore: number | undefined, allScores: readonly number[]): number | null {
        if (allScores.length === 0 || currentScore === undefined || currentScore !== currentScore) return null;
        var sorted = allScores.slice().filter(function (s: number) { return s === s; }).sort(function (a: number, b: number) { return a - b; });
        var n = sorted.length;
        if (n === 0) return null;
        var rank = 1;
        for (var i = 0; i < sorted.length; i++) {
            var score = sorted[i];
            if (score !== undefined && score < currentScore) rank++;
            else break;
        }
        return Math.round((n - rank + 1) / n * 100);
    }

    /** Returns up to 100 athletes closest by chronological age (absolute difference). */
    function getClosestAthletesByAge(
        currentChronoAge: number,
        athletes: readonly AgeVisualizationAthlete[],
        chronoKey: ChronologicalAgeKey
    ): AgeVisualizationAthlete[] {
        if (!Number.isFinite(currentChronoAge) || !Array.isArray(athletes)) return [];

        return athletes
            .filter(function (a) {
                return typeof a[chronoKey] === 'number' && Number.isFinite(a[chronoKey]);
            })
            .sort(function (a, b) {
                var aAge = a[chronoKey];
                var bAge = b[chronoKey];
                return Math.abs((aAge ?? currentChronoAge) - currentChronoAge)
                    - Math.abs((bAge ?? currentChronoAge) - currentChronoAge);
            })
            .slice(0, 100);
    }


    function getPhenoRadarData(
        athleteData: AgeVisualizationAthlete | null | undefined,
        athleteResults: readonly AgeVisualizationAthlete[],
        currentChronoAge: number
    ): RadarData | null {
        var labels: string[] = [];
        var values: number[] = [];
        var tooltipContributors: Array<Array<() => string>> = [];
        var athletesWithPheno = getClosestAthletesByAge(
            currentChronoAge,
            (athleteResults || []).filter(function (a) { return a.bestBiomarkerValues && a.bestBiomarkerValues.length; }),
            'chronoAtLowestPhenoAge'
        );
        if (athletesWithPheno.length === 0 || !athleteData || !athleteData.bestBiomarkerValues) return null;

        var mv = athleteData.bestBiomarkerValues;
        for (var d = 0; d < PHENO_DOMAINS.length; d++) {
            var dom = PHENO_DOMAINS[d];
            if (!dom) continue;
            labels.push(dom.label);
            var phenoAge = window.PhenoAge;
            var contributorFn = phenoAge && phenoAge[dom.contributor];
            if (typeof contributorFn !== 'function') {
                values.push(Number.NaN);
                tooltipContributors.push([]);
                continue;
            }
            const contributor = contributorFn;
            var myScore = contributor(mv);
            var allScores = athletesWithPheno.map(function (a) {
                return a.bestBiomarkerValues ? contributor(a.bestBiomarkerValues) : NaN;
            });
            var pct = scoreToPercentile(myScore, allScores);
            values.push(pct ?? Number.NaN);
            var indices = PHENO_DOMAIN_BIOMARKER_INDICES[dom.key];
            var parts: Array<() => string> = [];
            if (indices) {
                for (var i = 0; i < indices.length; i++) {
                    var idx = indices[i];
                    if (idx === undefined) continue;
                    var disp = PHENO_BIOMARKER_DISPLAY[idx];
                    var v = mv[idx];
                    if (disp) {
                        const short = disp.short, unit = disp.unit, field = PHENO_BIOMARKER_FIELDS[idx];
                        const displayVal = disp.fromStored && v !== undefined ? disp.fromStored(v) : v;
                        parts.push(function () { return short + ': ' + tooltipReading(field, displayVal, unit); });
                    }
                }
            }
            tooltipContributors.push(parts);
        }
        return liveRadarData(labels, values, tooltipContributors);
    }

    function getBortzRadarData(
        athleteData: AgeVisualizationAthlete | null | undefined,
        athleteResults: readonly AgeVisualizationAthlete[],
        currentChronoAge: number
    ): RadarData | null {
        var labels = BORTZ_DOMAIN_LABELS.slice();
        var values: number[] = [];
        var tooltipContributors: Array<Array<() => string>> = [];
        var athletesWithBortz = getClosestAthletesByAge(
            currentChronoAge,
            (athleteResults || []).filter(function (a) { return a.bestBortzValues && a.bestBortzValues.length; }),
            'chronoAtLowestBortzAge'
        );
        if (athletesWithBortz.length === 0 || !athleteData || !athleteData.bestBortzValues) return null;

        var bv = athleteData.bestBortzValues;
        var features = window.BortzAge?.features;
        for (var i = 0; i < BORTZ_DOMAIN_LABELS.length; i++) {
            var name = BORTZ_DOMAIN_LABELS[i];
            if (!name) continue;
            var indices = BORTZ_DOMAIN_INDICES[name];
            var myScore = getBortzDomainContribution(bv, indices);
            var allScores = athletesWithBortz.map(function (a) {
                return a.bestBortzValues ? getBortzDomainContribution(a.bestBortzValues, indices) : NaN;
            });
            var pct = scoreToPercentile(myScore, allScores);
            values.push(pct ?? Number.NaN);
            var parts: Array<() => string> = [];
            if (indices && features) {
                for (var j = 0; j < indices.length; j++) {
                    var idx = indices[j];
                    if (idx === undefined) continue;
                    if (BORTZ_CONTRIBUTION_EXCLUDED[idx]) continue;
                    var f = features[idx];
                    var v = bv[idx];
                    var shortName = f && f.id ? (f.id === 'alp' ? 'ALP' : f.id === 'crp' ? 'CRP' : f.id === 'hba1c' ? 'HbA1c' : f.id === 'ggt' ? 'GGT' : f.id === 'rbc' ? 'RBC' : f.id === 'mcv' ? 'MCV' : f.id === 'mch' ? 'MCH' : f.id === 'rdw' ? 'RDW' : f.id === 'alt' ? 'ALT' : f.id === 'apoa1' ? 'ApoA1' : f.id === 'monocyte_percentage' ? 'Monocytes' : f.id === 'neutrophil_percentage' ? 'Neutrophils' : f.id === 'lymphocyte_percentage' ? 'Lymphocytes' : f.id === 'cystatin_c' ? 'Cystatin C' : f.id === 'vitamin_d' ? 'Vitamin D' : f.id === 'shbg' ? 'SHBG' : formatBortzLabel(f.id)) : '—';
                    const name = shortName, unit = BORTZ_BIOMARKER_UNITS[idx] || '', field = BORTZ_BIOMARKER_FIELDS[idx], value = v;
                    parts.push(function () { return name + ': ' + tooltipReading(field, value, unit); });
                }
            }
            tooltipContributors.push(parts);
        }
        return liveRadarData(labels, values, tooltipContributors);
    }

    var radarChartInstance: RadarChartInstance | null = null;
    // The drawn reading, so its tooltip and description follow the reader's
    // lab units when they switch them (result-units.ts).
    var radarUnitSource: RadarData | null = null;
    document.addEventListener('lwc:result-units', function () {
        const chart = radarChartInstance;
        const data = radarUnitSource;
        if (!chart || !data) return;
        const contributors = data.tooltipContributors;
        chart._radarTooltipContributors = contributors;
        var canvas = document.querySelector('#ageVisualization canvas[aria-description]');
        if (canvas) canvas.setAttribute('aria-description', contributors.flatMap(function (lines, i) {
            return lines.length ? [data.labels[i] + '. ' + lines.join('. ')] : [];
        }).join('. '));
        var active = chart.getActiveElements()[0];
        if (!active) return;
        chart.setActiveElements([]);
        chart.tooltip.setActiveElements([], { x: 0, y: 0 });
        setRadarFocus(chart, active.index);
    });
    var radarInput: AbortController | null = null;
    var radarResizeObserver: ResizeObserver | null = null;
    var clockTabResizeObserver: ResizeObserver | null = null;
    var radarBuildGeneration = 0;
    var radarBuildFrame = 0;
    var radarBuildTimer = 0;
    const RADAR_WEB_BOUNDARY_PERCENTILE = 80;
    const RADAR_SCALE_MAX_PERCENTILE = 100;

    const radarMotionPreference = window.matchMedia?.('(prefers-reduced-motion: reduce)');

    let radarScaleOwner: RadarChartConstructor | undefined;
    function radarScaleType(Chart: RadarChartConstructor): string {
        if (!Chart.RadialLinearScale) return 'radialLinear';
        if (radarScaleOwner !== Chart) {
            class AthleteRadarScale extends Chart.RadialLinearScale {
                static readonly id = 'athleteRadar';

                override setCenterPoint(left: number, right: number, top: number, bottom: number): void {
                    // Chart.js has already measured the real labels. Reserve equal space on
                    // both sides when it fits within the scale's half-radius shrink limit.
                    const side = Math.max(left, right);
                    if (side <= this.drawingArea / 2 - 1) {
                        super.setCenterPoint(side, side, top, bottom);
                    } else {
                        super.setCenterPoint(left, right, top, bottom);
                    }
                }
            }
            Chart.register(AthleteRadarScale);
            radarScaleOwner = Chart;
        }
        return 'athleteRadar';
    }

    function cancelRadarResize() {
        radarResizeObserver?.disconnect();
        radarResizeObserver = null;
    }

    function cancelRadarBuild(): void {
        radarBuildGeneration++;
        cancelAnimationFrame(radarBuildFrame);
        window.clearTimeout(radarBuildTimer);
        radarBuildFrame = 0;
        radarBuildTimer = 0;
    }

    function destroyRadarChart() {
        delete window.selectAgeRadarReading;
        resultTimeline?.dispose();
        resultTimeline = undefined;
        radarInput?.abort();
        radarInput = null;
        cancelRadarDrawIn();
        radarAwaitingView = false;
        cancelRadarTween();
        radarDisplayValues = null;
        cancelRadarBuild();
        cancelRadarResize();
        clockTabResizeObserver?.disconnect();
        clockTabResizeObserver = null;
        if (radarChartInstance) {
            radarChartInstance.destroy();
            radarChartInstance = null;
            radarUnitSource = null;
        }
    }

    function updateCenterAndFallback(bioAge: number, chronoAge: number): void {
        var diff = bioAge - chronoAge;
        // True minus signs, matching every other figure on the site.
        var diffText = (diff > 0 ? '+' : diff < 0 ? '−' : '') + Math.abs(diff).toFixed(1) + ' years';
        var label = diff < 0 ? 'age reduction' : 'age acceleration';
        var bioText = 'biological age: ' + (Number.isFinite(bioAge) ? bioAge.toFixed(1) : '—');

        var centerVal = document.getElementById('ageRadarCenterValue');
        var centerLbl = document.getElementById('ageRadarCenterLabel');
        var centerBio = document.getElementById('ageRadarCenterBio');
        var centerEl = document.getElementById('ageRadarCenter');
        var fallbackVal = document.getElementById('ageRadarFallbackValue');
        var fallbackLbl = document.getElementById('ageRadarFallbackLabel');
        var fallbackBio = document.getElementById('ageRadarFallbackBio');
        if (centerVal) centerVal.textContent = diffText;
        if (centerLbl) centerLbl.textContent = label;
        if (centerBio) centerBio.textContent = bioText;
        if (centerEl) {
            centerEl.classList.remove('positive', 'negative');
            if (diff < 0) centerEl.classList.add('positive');
            else if (diff > 0) centerEl.classList.add('negative');
            centerEl.setAttribute('data-diff-sign', diff < 0 ? 'negative' : diff > 0 ? 'positive' : '');
        }
        if (fallbackVal) fallbackVal.textContent = diffText;
        if (fallbackLbl) fallbackLbl.textContent = label;
        if (fallbackBio) fallbackBio.textContent = bioText;
    }

    // The radar moves like an instrument. Stepping between results morphs the
    // web axis by axis, and its percentiles count with it. Switching clocks
    // (six domains to five) gathers the old web into the centre and unfolds
    // the new one with a settling turn. Only presentation values are tweened:
    // the selected reading, tooltip and accessible values stay exact throughout.
    var radarTweenFrame = 0;
    var radarFoldAnimations: Animation[] = [];
    var radarDisplayValues: number[] | null = null;

    // The radar reads as an instrument rather than a picture:
    // - The result is the one solid, filled web with points; everything else is
    //   a quieter reference behind it.
    // - It compares: the field's middle (the 50th percentile) is a dotted grey
    //   ring with a faint band inside it, and the previous blood test of the
    //   same clock stays as a dashed ghost in the clock's colour, with a short
    //   line showing where each domain moved.
    // - It draws in when it comes into view: a sweep beam turns once round the
    //   dial and the web grows out of the centre behind it. Only the shape
    //   moves; the axis labels always print the real result.
    // - It answers the pointer: the hovered domain's spoke lights from the
    //   centre to its point, and the point rings.
    var radarSweep: number | null = null;
    var radarGhostValues: number[] | null = null;
    var radarDrawInFrame = 0;
    var radarAwaitingView = false;
    var radarDrawInObserver: IntersectionObserver | null = null;
    const RADAR_FIELD_PERCENTILE = 50;

    function cancelRadarDrawIn(): void {
        if (radarDrawInFrame) cancelAnimationFrame(radarDrawInFrame);
        radarDrawInFrame = 0;
        radarDrawInObserver?.disconnect();
        radarDrawInObserver = null;
        radarSweep = null;
    }

    // Stops a draw-in and shows the finished web at once (closing mid-sweep).
    function finishRadarDrawIn(): void {
        var running = radarDrawInFrame !== 0;
        cancelRadarDrawIn();
        if (!running || !radarChartInstance) return;
        drawRadarFrame(radarChartInstance, null);
    }

    // Only a new reading or a resize needs the scale, labels and dataset options rebuilt.
    function drawRadarFrame(chart: RadarChartInstance, values: number[] | null): void {
        radarDisplayValues = values;
        const positions = values ?? chart.data.datasets[0]?.data;
        const scale = chart.scales.r;
        if (!positions || !scale) return;
        var meta = chart.getDatasetMeta(0);
        meta.data.forEach(function (point, index) {
            var value = positions[index];
            if (value === undefined || !Number.isFinite(value) || point.skip) return;
            var position = scale.getPointPositionForValue(index, value);
            point.x = position.x;
            point.y = position.y;
        });
        // Assigning the line's points invalidates its cached Path2D.
        meta.dataset.points = meta.data;
        chart.draw();
    }

    function startRadarDrawIn(chart: RadarChartInstance): void {
        // The clock or date can change while the dial is offscreen.
        const target = chart.data.datasets[0]?.data ?? [];
        if (radarMotionPreference?.matches || !target.length) {
            chart.draw();
            return;
        }
        var sweepMs = 900;
        var growMs = sweepMs * 0.35;
        var clock = function (): number { return Number(document.timeline?.currentTime ?? performance.now()); };
        var start = clock();
        var lastPass = ((target.length - 1) / target.length) * sweepMs;
        function frame(): void {
            if (radarChartInstance !== chart) { radarDrawInFrame = 0; return; }
            var elapsed = clock() - start;
            if (radarMotionPreference?.matches || elapsed >= Math.max(sweepMs, lastPass + growMs)) {
                radarDrawInFrame = 0;
                radarSweep = null;
                drawRadarFrame(chart, null);
                return;
            }
            radarSweep = elapsed < sweepMs ? elapsed / sweepMs : null;
            // Each domain starts growing as the beam passes its spoke.
            var values = target.map(function (value, index) {
                var passAt = (index / target.length) * sweepMs;
                var local = Math.min(1, Math.max(0, (elapsed - passAt) / growMs));
                return Math.max(0, Math.min(RADAR_SCALE_MAX_PERCENTILE, value * easeOutBack(local)));
            });
            drawRadarFrame(chart, values);
            radarDrawInFrame = requestAnimationFrame(frame);
        }
        frame();
    }

    function observeRadarViewport(chart: RadarChartInstance, host: HTMLElement): void {
        const scroller = host.closest<HTMLElement>('.modal-content');
        const header = scroller?.querySelector<HTMLElement>('.modal-sticky-header');
        function updateViewport(): void {
            // The sticky header covers part of the scrollport. Keep the whole dial reachable
            // in short windows and measure its visibility against that same clear space.
            const inset = scroller && header?.offsetHeight
                ? Math.max(0, Math.ceil(header.getBoundingClientRect().bottom - scroller.getBoundingClientRect().top - scroller.clientTop))
                : 0;
            if (scroller) host.style.setProperty('--radar-available-height', Math.max(0, scroller.clientHeight - inset - 2) + 'px');
            if (!radarAwaitingView) return;
            radarDrawInObserver?.disconnect();
            radarDrawInObserver = new IntersectionObserver((entries, observer) => {
                const entry = entries.at(-1);
                if (observer !== radarDrawInObserver || !entry?.isIntersecting || entry.intersectionRatio < 1
                    || !entry.boundingClientRect.width || !entry.boundingClientRect.height) return;
                observer.disconnect();
                radarDrawInObserver = null;
                radarAwaitingView = false;
                startRadarDrawIn(chart);
            }, { root: scroller, rootMargin: '-' + inset + 'px 0px 0px', threshold: 1 });
            radarDrawInObserver.observe(host);
        }
        updateViewport();
        if (scroller && 'ResizeObserver' in window) {
            // Chart.js observes the wrapper's content box. Measuring it again during
            // the clock fold would substitute its transformed size for its layout size.
            radarResizeObserver = new ResizeObserver((_, observer) => {
                if (observer === radarResizeObserver) updateViewport();
            });
            radarResizeObserver.observe(scroller);
            if (header) radarResizeObserver.observe(header);
        }
    }

    function cancelRadarTween(): void {
        if (radarTweenFrame) cancelAnimationFrame(radarTweenFrame);
        radarTweenFrame = 0;
        radarFoldAnimations.forEach(function (animation) { animation.cancel(); });
        radarFoldAnimations = [];
    }

    function easeOutCubic(t: number): number { return 1 - Math.pow(1 - t, 3); }
    function easeOutBack(t: number): number { var c = 1.35; return 1 + (c + 1) * Math.pow(t - 1, 3) + c * Math.pow(t - 1, 2); }

    function tweenRadarValues(chart: RadarChartInstance, from: readonly number[], to: readonly number[], duration: number, stagger: number, ease: (t: number) => number, done?: () => void): void {
        var dataset = chart.data.datasets[0];
        if (!dataset) return;
        // The document timeline is the clock, so the web keeps pace with CSS
        // and Web Animations (and with DevTools slow motion).
        var clock = function (): number { return Number(document.timeline?.currentTime ?? performance.now()); };
        var start = clock();
        var total = duration + stagger * Math.max(0, to.length - 1);
        function frame(): void {
            if (radarChartInstance !== chart || !dataset) { radarTweenFrame = 0; return; }
            if (radarMotionPreference?.matches) {
                cancelRadarTween();
                drawRadarFrame(chart, null);
                return;
            }
            var elapsed = clock() - start;
            if (elapsed >= total) {
                radarTweenFrame = 0;
                drawRadarFrame(chart, done ? to.slice() : null);
                if (done) done();
                else cancelRadarTween();
                return;
            }
            var values = to.map(function (target, index) {
                var previous = from[index];
                var origin = previous !== undefined && Number.isFinite(previous) ? previous : 0;
                var t = Math.min(1, Math.max(0, (elapsed - index * stagger) / duration));
                return Math.max(0, Math.min(RADAR_SCALE_MAX_PERCENTILE, origin + (target - origin) * ease(t)));
            });
            drawRadarFrame(chart, values);
            radarTweenFrame = requestAnimationFrame(frame);
        }
        radarTweenFrame = requestAnimationFrame(frame);
    }

    function setRadarFocus(chart: RadarChartInstance, index: number, announce = false): void {
        if (announce || index < 0) {
            const status = document.getElementById('ageRadarFocus');
            const text = announce ? [chart.data.labels?.[index], 'Percentile ' + chart.data.datasets[0]?.data[index],
                ...(chart._radarTooltipContributors?.[index] || [])].join('. ') : '';
            if (status && status.textContent !== text) status.textContent = text;
        }
        if ((chart.getActiveElements()[0]?.index ?? -1) === index) return;
        var point = chart.getDatasetMeta(0).data[index];
        var active = point ? [{ datasetIndex: 0, index }] : [];
        chart.setActiveElements(active);
        chart.tooltip.setActiveElements(active, point ?? { x: 0, y: 0 });
        chart.render();
    }

    // A domain's point and its label both read it. Where the results sheet below
    // holds that domain's results, a press goes to them: a mouse press at once,
    // a tap on the label of the domain being read (the first tap only reads).
    function domainAt(chart: RadarChartInstance, x: number, y: number): { index: number; label: boolean } {
        var hit = -1;
        var distance = Infinity;
        var points = chart.getDatasetMeta(0).data;
        points.forEach(function (point, index) {
            if (point.skip || !point.inRange(x, y)) return;
            var d = (point.x - x) ** 2 + (point.y - y) ** 2;
            if (d < distance) { hit = index; distance = d; }
        });
        function onLabel(index: number, padX: number, padY: number): boolean {
            var box = chart.scales.r?.getPointLabelPosition(index);
            return !!box && x >= box.left - padX && x <= box.right + padX
                && y >= box.top - padY && y <= box.bottom + padY;
        }
        // At the rim the point's touch radius can cover its own label.
        // Keep the text tappable, but leave the gap around the dot for reading.
        if (hit >= 0) return { index: hit, label: onLabel(hit, 0, 0) };
        for (var i = 0; i < points.length; i++) {
            if (!points[i]?.skip && onLabel(i, 6, 4)) return { index: i, label: true };
        }
        return { index: -1, label: false };
    }

    function radarDomainReachable(chart: RadarChartInstance, index: number): boolean {
        var label = chart.data.labels?.[index];
        return index >= 0 && !!label && !!window.athleteResultDomains?.has(label);
    }

    function bindRadarFocus(chart: RadarChartInstance, canvas: HTMLCanvasElement): void {
        radarInput = new AbortController();
        var options = { signal: radarInput.signal };
        canvas.tabIndex = 0;
        var readAtPress = -1;
        var touchPress = false;
        // The borderless canvas is sized to Chart.js CSS pixels. Pointer offsets
        // keep hit testing local even when the dialog scrolls or the browser zooms.
        function pointAt(event: PointerEvent): void {
            setRadarFocus(chart, domainAt(chart, event.offsetX, event.offsetY).index);
        }
        function go(index: number, keyboard: boolean): void {
            var label = chart.data.labels?.[index];
            if (label) window.athleteResultDomains?.show(label, { keyboard: keyboard });
        }
        var cursorFor = -1;
        canvas.addEventListener('pointermove', event => {
            if (event.pointerType === 'touch') return;
            pointAt(event);
            var active = chart.getActiveElements()[0]?.index ?? -1;
            if (active === cursorFor) return;
            cursorFor = active;
            canvas.style.cursor = radarDomainReachable(chart, active) ? 'pointer' : '';
        }, options);
        canvas.addEventListener('pointerdown', event => {
            // WebKit can report the click following a touch as a mouse click.
            touchPress = event.pointerType === 'touch';
            readAtPress = chart.getActiveElements()[0]?.index ?? -1;
        }, options);
        canvas.addEventListener('pointerup', pointAt, options);
        canvas.addEventListener('click', event => {
            if (event.button !== 0 || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
            var at = domainAt(chart, event.offsetX, event.offsetY);
            if (touchPress && (!at.label || at.index !== readAtPress)) return;
            if (radarDomainReachable(chart, at.index)) go(at.index, false);
        }, options);
        canvas.addEventListener('pointerleave', event => {
            if (event.pointerType === 'touch') return;
            cursorFor = -1;
            canvas.style.cursor = '';
            setRadarFocus(chart, -1);
        }, options);
        canvas.addEventListener('pointercancel', () => setRadarFocus(chart, -1), options);
        canvas.addEventListener('blur', () => setRadarFocus(chart, -1), options);
        canvas.addEventListener('keydown', event => {
            if (event.defaultPrevented || event.altKey || event.metaKey || event.ctrlKey || event.shiftKey) return;
            var points = chart.getDatasetMeta(0).data;
            var active = chart.getActiveElements()[0]?.index;
            if (event.key === 'Escape' && active !== undefined) {
                event.preventDefault();
                event.stopPropagation();
                setRadarFocus(chart, -1);
                return;
            }
            if (event.key === 'Enter' && active !== undefined && radarDomainReachable(chart, active)) {
                event.preventDefault();
                go(active, true);
                return;
            }
            var step = event.key === 'ArrowLeft' || event.key === 'End' ? -1 : 1;
            var from = active ?? (step > 0 ? -1 : points.length);
            if (event.key === 'Home') from = -1;
            else if (event.key === 'End') from = points.length;
            else if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
            event.preventDefault();
            for (var n = 1; n <= points.length; n++) {
                var next = (from + n * step + points.length) % points.length;
                if (!points[next]?.skip) { setRadarFocus(chart, next, true); break; }
            }
        }, options);
        radarInput.signal.addEventListener('abort', () => canvas.removeAttribute('tabindex'), { once: true });
    }

    function applyRadarData(data: RadarData | null): void {
        if (!radarChartInstance || !data) return;
        var chart = radarChartInstance;
        var dataset = chart.data.datasets[0];
        setRadarFocus(chart, -1);
        var previousLabels = chart.data.labels || [];
        var previousValues = radarDisplayValues?.slice() || dataset?.data.slice() || [];
        if (radarDrawInFrame) cancelRadarDrawIn();
        cancelRadarTween();
        var sameShape = previousLabels.length === data.labels.length
            && previousLabels.every(function (label, index) { return label === data.labels[index]; });
        chart.data.labels = data.labels;
        if (dataset) dataset.data = data.values;
        chart._radarTooltipContributors = data.tooltipContributors;
        radarUnitSource = data;
        if (radarAwaitingView || radarMotionPreference?.matches || !dataset) {
            radarDisplayValues = null;
            chart.update('none');
            return;
        }
        // Keep domains aligned even when a new selection interrupts the fold.
        radarDisplayValues = data.labels.map(function (label) { return previousValues[previousLabels.indexOf(label)] ?? 0; });
        chart.update('none');
        if (sameShape) {
            tweenRadarValues(chart, previousValues, data.values, 520, 34, easeOutCubic);
            return;
        }
        var wrapper = document.getElementById('ageRadarWrapper');
        // Phone canvases use the card's full width. Keep their unfolding inside
        // the card instead of rotating labels into horizontal overflow.
        var turn = window.matchMedia?.('(max-width: 768px)').matches ? 0 : 1;
        var unfold = function (): void {
            if (radarChartInstance !== chart || !dataset) return;
            var zeros = data.values.map(function () { return 0; });
            drawRadarFrame(chart, zeros);
            if (wrapper) radarFoldAnimations.push(wrapper.animate(
                [{ transform: 'rotate(' + (16 * turn) + 'deg) scale(.92)', opacity: 0.25 }, { transform: 'none', opacity: 1 }],
                { duration: 560, easing: 'cubic-bezier(.2, 0, 0, 1)' }
            ));
            tweenRadarValues(chart, zeros, data.values, 560, 48, easeOutBack);
        };
        if (!wrapper || !previousLabels.length) { unfold(); return; }
        // The old web gathers into the centre before the new clock opens.
        radarFoldAnimations.push(wrapper.animate(
            [{ transform: 'none', opacity: 1 }, { transform: 'rotate(' + (-12 * turn) + 'deg) scale(.95)', opacity: 0.4 }],
            { duration: 180, easing: 'cubic-bezier(.3, 0, 1, 1)' }
        ));
        tweenRadarValues(chart, radarDisplayValues, data.values.map(function () { return 0; }), 180, 0, function (t) { return t * t; }, unfold);
    }

    var resultDateFormat = new Intl.DateTimeFormat('en-GB', {
        day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC'
    });

    function buildClockState(
        bortz: boolean,
        athleteData: AgeVisualizationAthlete | null | undefined,
        results: readonly AgeVisualizationAthlete[],
        history: AgeVisualizationHistory | undefined
    ): ClockState {
        var readings: ClockPayload[] = [];
        var radarData = bortz ? getBortzRadarData : getPhenoRadarData;
        if (history) {
            var entries = (bortz ? history.bortz : history.pheno).slice()
                .filter(function (entry) {
                    return Number.isFinite(Date.parse(entry.date)) && Number.isFinite(entry.bio)
                        && Number.isFinite(entry.chrono) && entry.values.length >= (bortz ? 22 : 10)
                        && entry.values.every(Number.isFinite);
                }).sort(function (a, b) { return Date.parse(a.date) - Date.parse(b.date); });
            entries.forEach(function (entry) {
                // Every domain and the age summary must describe this same blood draw.
                var values = bortz ? { bestBortzValues: entry.values } : { bestBiomarkerValues: entry.values };
                var data = radarData(values, results, entry.chrono);
                if (data) readings.push({ data: data, bio: entry.bio, chrono: entry.chrono, date: entry.date, historyIndex: entry.historyIndex });
            });
        } else {
            var bio = bortz ? athleteData?.lowestBortzAge : athleteData?.lowestPhenoAge;
            var chrono = bortz ? athleteData?.chronoAtLowestBortzAge : athleteData?.chronoAtLowestPhenoAge;
            if (typeof bio === 'number' && Number.isFinite(bio) && typeof chrono === 'number' && Number.isFinite(chrono)) {
                var data = radarData(athleteData, results, chrono);
                if (data) readings.push({ data: data, bio: bio, chrono: chrono, date: null });
            }
        }
        var selectedIndex = 0;
        readings.forEach(function (reading, index) {
            var selected = readings[selectedIndex];
            if (!selected || reading.bio - reading.chrono < selected.bio - selected.chrono) selectedIndex = index;
        });
        // Open on the competition draw while keeping every report available in the picker.
        const ranked = bortz && athleteData?.bortzRankResult;
        if (ranked) {
            const index = readings.findIndex(reading => reading.date === ranked.date && reading.bio === ranked.bio);
            if (index >= 0) selectedIndex = index;
        }
        return { readings: readings, selectedIndex: selectedIndex };
    }

    function resultLabel(reading: ClockPayload): string {
        var date = reading.date ? resultDateFormat.format(new Date(reading.date)) + ' · ' : '';
        return date + reading.bio.toFixed(1) + ' years';
    }

    // The result picker owns both the dates and their touch targets.
    let resultTimeline: ReturnType<typeof createResultTimeline> | undefined;

    function createResultTimeline(picker: HTMLElement, select: HTMLSelectElement, readings: readonly ClockPayload[]) {
        const track = document.createElement('div');
        track.className = 'age-story-timeline';
        track.setAttribute('aria-hidden', 'true');
        picker.after(track);

        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 100 28');
        svg.setAttribute('preserveAspectRatio', 'none');
        const path = document.createElementNS(ns, 'polyline');
        path.setAttribute('class', 'age-story-timeline-line');
        svg.appendChild(path);
        const dots = document.createElement('div');
        dots.className = 'age-story-timeline-dots';
        track.append(svg, dots);

        const ages = readings.map(reading => reading.bio);
        const low = Math.min(...ages);
        const spread = Math.max(...ages) - low || 1;
        const points = ages.map((age, index) => {
            const x = 4 + index / (ages.length - 1) * 92;
            const y = 6 + (age - low) / spread * 16;
            const dot = document.createElement('span');
            dot.className = 'age-story-timeline-dot';
            dot.style.left = x + '%';
            dot.style.top = y / 28 * 100 + '%';
            dots.appendChild(dot);
            return x + ',' + y;
        });
        path.setAttribute('points', points.join(' '));

        let dragging = -1;
        let startX = 0;
        let startY = 0;
        let active = false;
        const cancelScrub = (): void => {
            const id = dragging;
            dragging = -1;
            active = false;
            track.classList.remove('is-scrubbing');
            if (id >= 0 && track.hasPointerCapture(id)) track.releasePointerCapture(id);
        };
        const choose = (clientX: number): void => {
            const bounds = track.getBoundingClientRect();
            const count = select.options.length;
            if (count < 2 || !bounds.width) return;
            const ratio = (clientX - bounds.left) / bounds.width;
            const index = Math.max(0, Math.min(count - 1, Math.round((ratio * 100 - 4) / 92 * (count - 1))));
            if (index === select.selectedIndex) return;
            select.selectedIndex = index;
            select.dispatchEvent(new Event('change', { bubbles: true }));
        };
        track.addEventListener('pointerdown', event => {
            if (!event.isPrimary || dragging >= 0) { cancelScrub(); return; }
            if (event.button !== 0 || track.closest('.fade-out, .is-loading, .guess-mode')) return;
            // This control owns horizontal gestures; the surrounding profile
            // must not also interpret the same drag as an athlete switch.
            event.stopPropagation();
            dragging = event.pointerId;
            startX = event.clientX;
            startY = event.clientY;
            active = event.pointerType === 'mouse';
            if (active) {
                track.setPointerCapture(event.pointerId);
                track.classList.add('is-scrubbing');
                choose(event.clientX);
            }
        });
        track.addEventListener('pointermove', event => {
            if (event.pointerId !== dragging) return;
            if (!active) {
                const dx = Math.abs(event.clientX - startX);
                const dy = Math.abs(event.clientY - startY);
                if (dy > 8 && dy >= dx) { cancelScrub(); return; }
                if (dx < 8 || dx < dy * 1.5) return;
                active = true;
                track.setPointerCapture(event.pointerId);
                track.classList.add('is-scrubbing');
            }
            choose(event.clientX);
        });
        const stop = (event: PointerEvent): void => {
            if (event.pointerId !== dragging) return;
            if (event.type === 'pointerup') choose(event.clientX);
            cancelScrub();
        };
        track.addEventListener('pointerup', stop);
        track.addEventListener('pointercancel', stop);
        track.addEventListener('lostpointercapture', event => {
            // Touch initially captures the hit dot. Promoting that capture to
            // the track must not cancel the scrub when the dot releases it.
            if (event.target === track) stop(event);
        });
        window.addEventListener('blur', cancelScrub);
        return {
            mark(index: number) {
                dots.querySelector('.is-selected')?.classList.remove('is-selected');
                dots.children[index]?.classList.add('is-selected');
            },
            cancelScrub,
            dispose() {
                cancelScrub();
                window.removeEventListener('blur', cancelScrub);
                track.remove();
            }
        };
    }

    function generateAgeVisualization(
        bioAge: number,
        chronoAge: number,
        athleteData: AgeVisualizationAthlete | null | undefined,
        athleteResults: readonly AgeVisualizationAthlete[] | null | undefined,
        history?: AgeVisualizationHistory,
        loadChart?: () => Promise<unknown>,
        initialClock?: 'pheno' | 'bortz'
    ): void {
        var wrapper = document.getElementById('ageRadarWrapper');
        var fallback = document.getElementById('ageRadarFallback');
        var canvasElement = document.getElementById('ageRadarChart');
        var canvas = canvasElement instanceof HTMLCanvasElement ? canvasElement : null;
        var switchEl = document.getElementById('ageClockSwitch');
        var tabPheno = document.getElementById('ageTabPheno');
        var tabBortz = document.getElementById('ageTabBortz');

        if (!wrapper || !fallback) {
            destroyRadarChart();
            var legacy = document.getElementById('targetShootingVisualization') || document.querySelector('#ageVisualization #targetShootingVisualization');
            if (legacy) {
                generateAgeVisualizationInternal(legacy, bioAge, chronoAge);
            }
            return;
        }

        destroyRadarChart();
        const buildGeneration = radarBuildGeneration;
        var results: readonly AgeVisualizationAthlete[] = Array.isArray(athleteResults) ? athleteResults : [];
        var pheno = buildClockState(false, athleteData, results, history);
        var bortz = buildClockState(true, athleteData, results, history);
        var hasPheno = pheno.readings.length > 0;
        var hasBortz = bortz.readings.length > 0;
        var bothClocks = hasPheno && hasBortz;
        var useBortz: boolean | undefined;
        var visualization = document.getElementById('ageVisualization');
        if (visualization) visualization.hidden = !hasPheno && !hasBortz;
        if (switchEl) switchEl.classList.toggle('visible', hasPheno || hasBortz);
        if (tabPheno) tabPheno.hidden = !hasPheno;
        if (tabBortz) tabBortz.hidden = !hasBortz;

        var picker = document.getElementById('ageResultPicker');
        var selectElement = document.getElementById('ageResultSelect');
        var select = selectElement instanceof HTMLSelectElement ? selectElement : null;
        var earlierElement = document.getElementById('ageResultEarlier');
        var earlier = earlierElement instanceof HTMLButtonElement ? earlierElement : null;
        var laterElement = document.getElementById('ageResultLater');
        var later = laterElement instanceof HTMLButtonElement ? laterElement : null;
        var current = document.getElementById('ageResultCurrent');
        var resultDate = document.getElementById('ageResultDate');
        var chevron = picker?.querySelector<SVGElement>('.age-result-chevron');

        function showReading(index: number): void {
            var state = useBortz ? bortz : pheno;
            const reading = state.readings[index];
            if (!reading) return;
            state.selectedIndex = index;
            var previousReading = index > 0 ? state.readings[index - 1] : undefined;
            radarGhostValues = previousReading && previousReading.data.labels.length === reading.data.labels.length ? previousReading.data.values.slice() : null;
            // The web takes the chosen clock's colour, so set it before the chart redraws.
            if (canvas) canvas.dataset.clock = useBortz ? 'bortz' : 'pheno';
            applyRadarData(reading.data);
            updateCenterAndFallback(reading.bio, reading.chrono);
            if (select) select.value = String(index);
            resultTimeline?.mark(index);
            if ((index === 0 && document.activeElement === earlier)
                || (index === state.readings.length - 1 && document.activeElement === later)) {
                select?.focus({ preventScroll: true });
            }
            if (earlier) earlier.disabled = index === 0;
            if (later) later.disabled = index === state.readings.length - 1;
            if (resultDate) {
                resultDate.textContent = reading.date ? resultDateFormat.format(new Date(reading.date)) : '';
                resultDate.setAttribute('datetime', reading.date?.slice(0, 10) || '');
            }
            if (canvas) {
                canvas.dataset.resultDate = reading.date || '';
                canvas.dataset.resultIndex = String(reading.historyIndex ?? -1);
                const details = reading.data.tooltipContributors.flatMap((lines, i) =>
                    lines.length ? [reading.data.labels[i] + '. ' + lines.join('. ')] : []);
                if (details.length) canvas.setAttribute('aria-description', details.join('. '));
                else canvas.removeAttribute('aria-description');
                canvas.setAttribute('aria-label', (useBortz ? 'Bortz Age' : 'Pheno Age') + ': '
                    + resultLabel(reading) + '. Domain percentiles: ' + reading.data.labels.map(function (label, domainIndex) {
                        var value = reading.data.values[domainIndex];
                        var prior = previousReading?.data.values[domainIndex];
                        return label + ': ' + (Number.isFinite(value) ? value : '—')
                            + (Number.isFinite(prior) ? ' (previous: ' + prior + ')' : '');
                    }).join('; ') + '.');
            }
        }

        function selectClock(isBortz: boolean): void {
            if (isBortz === useBortz) return;
            var state = isBortz ? bortz : pheno;
            var reading = state.readings[state.selectedIndex];
            if (!reading) return;
            useBortz = isBortz;
            var clockName = isBortz ? 'Bortz Age' : 'Pheno Age';
            if (tabPheno) {
                tabPheno.setAttribute('aria-selected', isBortz ? 'false' : 'true');
                tabPheno.tabIndex = isBortz ? -1 : 0;
            }
            if (tabBortz) {
                tabBortz.setAttribute('aria-selected', isBortz ? 'true' : 'false');
                tabBortz.tabIndex = isBortz ? 0 : -1;
            }
            var multiple = state.readings.length > 1;
            if (picker) {
                picker.hidden = !reading.date;
                picker.dataset.multiple = String(multiple);
                window.LwcResultWait?.profile();
            }
            if (select) {
                select.hidden = !multiple;
                select.setAttribute('aria-label', clockName + ' result');
                select.replaceChildren(...state.readings.map(function (entry, index) {
                    var option = document.createElement('option');
                    option.value = String(index);
                    option.textContent = resultLabel(entry);
                    return option;
                }));
            }
            resultTimeline?.dispose();
            resultTimeline = picker && select && multiple && reading.date
                ? createResultTimeline(picker, select, state.readings) : undefined;
            if (earlier) earlier.hidden = !multiple;
            if (later) later.hidden = !multiple;
            if (chevron) chevron.style.display = multiple ? '' : 'none';
            if (current) current.setAttribute('aria-hidden', multiple ? 'true' : 'false');
            placeClockGlide();
            showReading(state.selectedIndex);
        }

        // One underline glides between the clocks and takes the chosen clock's colour.
        var clockTablist = tabBortz?.parentElement || null;
        function placeClockGlide(): void {
            var selected = useBortz ? tabBortz : tabPheno;
            if (!clockTablist || !selected) return;
            const width = selected.offsetWidth;
            if (!width) return;
            const left = selected.offsetLeft;
            const top = selected.offsetTop + selected.offsetHeight - 2;
            clockTablist.dataset.glide = useBortz ? 'bortz' : 'pheno';
            clockTablist.style.setProperty('--clock-tab-x', left + 'px');
            clockTablist.style.setProperty('--clock-tab-y', top + 'px');
            clockTablist.style.setProperty('--clock-tab-w', width + 'px');
        }
        if (clockTablist && 'ResizeObserver' in window) {
            clockTabResizeObserver = new ResizeObserver(placeClockGlide);
            clockTabResizeObserver.observe(clockTablist);
            if (tabBortz) clockTabResizeObserver.observe(tabBortz);
            if (tabPheno) clockTabResizeObserver.observe(tabPheno);
        }

        if (select) select.onchange = function () { showReading(Number(select?.value)); };
        if (earlier) earlier.onclick = function () { showReading((useBortz ? bortz : pheno).selectedIndex - 1); };
        if (later) later.onclick = function () { showReading((useBortz ? bortz : pheno).selectedIndex + 1); };
        if (tabPheno) tabPheno.onclick = function () { selectClock(false); };
        if (tabBortz) tabBortz.onclick = function () { selectClock(true); };
        function handleClockKey(event: KeyboardEvent): void {
            if (!bothClocks || event.defaultPrevented || event.altKey || event.ctrlKey
                || event.metaKey || event.shiftKey || event.isComposing) return;
            if (event.key === 'ArrowLeft' || event.key === 'ArrowRight' || event.key === 'Home' || event.key === 'End') {
                event.preventDefault();
                var nextBortz = event.key === 'Home' || (event.key !== 'End' && !useBortz);
                selectClock(nextBortz);
                (nextBortz ? tabBortz : tabPheno)?.focus();
            }
        }
        if (tabPheno) tabPheno.onkeydown = handleClockKey;
        if (tabBortz) tabBortz.onkeydown = handleClockKey;
        // Reuse the picker and chart when history restores a different draw.
        window.selectAgeRadarReading = function (clock, historyIndex) {
            const state = clock === 'bortz' ? bortz : pheno;
            const index = state.readings.findIndex(reading => reading.historyIndex === historyIndex);
            if (index < 0) return false;
            if (useBortz !== (clock === 'bortz')) {
                state.selectedIndex = index;
                selectClock(clock === 'bortz');
            } else if (state.selectedIndex !== index) showReading(index);
            return true;
        };
        selectClock(hasBortz && !(hasPheno && initialClock === 'pheno'));

        function renderRadar(): void {
            if (buildGeneration !== radarBuildGeneration || !wrapper || !fallback) return;
            var data = (useBortz ? bortz : pheno).readings[(useBortz ? bortz : pheno).selectedIndex]?.data;

            var centerEl = document.getElementById('ageRadarCenter');
            var ChartConstructor = window.Chart;
            var ctx = data && ChartConstructor && canvas?.getContext('2d');
            if (!data || !ChartConstructor || !canvas || !ctx) {
                cancelRadarBuild();
                wrapper.style.display = 'none';
                if (centerEl) centerEl.style.display = 'none';
                fallback.style.display = data ? 'flex' : 'none';
                return;
            }

            wrapper.style.display = 'block';
            if (centerEl) centerEl.style.display = 'flex';
            fallback.style.display = 'none';

            var fontFamily = window.getComputedStyle(document.body).fontFamily || 'system-ui, sans-serif';
            var modal = document.getElementById('detailsModal');
            var modalStyles = modal ? window.getComputedStyle(modal) : null;
            var radarLabelColor = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-muted').trim() || 'rgba(0,0,0,0.7)') : 'rgba(0,0,0,0.7)';
            var radarGridColor = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-chart-grid').trim() || 'rgba(0,0,0,0.08)') : 'rgba(0,0,0,0.08)';
            var radarFill = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-cream-soft').trim() || 'rgba(246,244,237,.18)') : 'rgba(246,244,237,.18)';
            var radarStroke = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-cream').trim() || 'rgba(246,244,237,.92)') : 'rgba(246,244,237,.92)';
            // The web wears the selected clock's colour from Results over time.
            var phenoColor = modalStyles?.getPropertyValue('--athlete-modal-chart-pheno').trim();
            var bortzColor = modalStyles?.getPropertyValue('--athlete-modal-chart-bortz').trim();
            function clockColor(alpha?: number): string {
                var color = canvas?.dataset.clock === 'pheno' ? phenoColor : bortzColor;
                if (!color) return alpha == null ? radarStroke : radarFill;
                if (alpha == null) return color;
                var channels = color.match(/rgba?\(([^)]+)\)/)?.[1]?.split(',').slice(0, 3).join(',');
                return channels ? 'rgba(' + channels + ',' + alpha + ')' : color;
            }
            var radarTooltip = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-chart-tooltip').trim() || 'rgba(0,0,0,0.78)') : 'rgba(0,0,0,0.78)';
            var radarInk = modalStyles ? (modalStyles.getPropertyValue('--athlete-modal-text').trim() || '#fff') : '#fff';
            const radarTextContext = ctx;
            function wrapRadarText(text: string, width: number, size: number, weight = '400'): string[] {
                radarTextContext.save();
                radarTextContext.font = weight + ' ' + size + 'px ' + fontFamily;
                var lines: string[] = [];
                var line = '';
                text.split(/\s+/).forEach(function (word) {
                    var candidate = line ? line + ' ' + word : word;
                    if (line && radarTextContext.measureText(candidate).width <= width) {
                        line = candidate;
                        return;
                    }
                    if (line && radarTextContext.measureText(candidate).width > width) {
                        lines.push(line);
                        line = '';
                    }
                    for (const glyph of word) {
                        if (line && radarTextContext.measureText(line + glyph).width > width) {
                            lines.push(line);
                            line = '';
                        }
                        line += glyph;
                    }
                });
                if (line) lines.push(line);
                radarTextContext.restore();
                return lines;
            }
            // Each domain carries its percentile under its name, like a labelled axis.
            // It always prints the real result: only the shape animates.
            function axisLabelSize(width: number): number { return width >= 420 ? 12 : 11; }
            function axisLabelLines(chart: RadarLabelChart | undefined, label: string, index: number): string[] {
                const width = chart?.width ?? 420;
                const names = width < 260 ? wrapRadarText(label, Math.max(32, width * .28), axisLabelSize(width), '500') : [label];
                const value = Number(chart?.data.datasets[0]?.data[index]);
                return Number.isFinite(value) ? names.concat(String(Math.round(value))) : names;
            }
            function tooltipFont(context: { readonly chart: { readonly width: number } }): { family: string; size: number; lineHeight: number } {
                return { family: fontFamily, size: context.chart.width < 260 ? 11 : 12, lineHeight: context.chart.width < 260 ? 1.1 : 1.2 };
            }
            var radarPointHitRadius = window.matchMedia && window.matchMedia('(pointer: coarse)').matches ? 18 : 8;
            var contributors = data.tooltipContributors || [];
            var radarMotionPlugin = {
                id: 'radarMotion',
                afterDatasetUpdate: function (chart: RadarPluginChart, args: { readonly meta: { readonly data: Array<{ x: number; y: number }> } }): void {
                    const scale = chart.scales?.r;
                    if (!scale || !radarDisplayValues) return;
                    args.meta.data.forEach(function (point, index) {
                        var position = scale.getPointPositionForValue(index, radarDisplayValues?.[index] ?? 0);
                        point.x = position.x;
                        point.y = position.y;
                    });
                }
            };
            // A soft glow under the web in the clock's colour.
            var radarGlowPlugin = {
                id: 'radarGlow',
                beforeDatasetDraw: function (chart: RadarPluginChart): void {
                    chart.ctx.save();
                    chart.ctx.shadowColor = clockColor(0.55);
                    chart.ctx.shadowBlur = 14;
                },
                afterDatasetDraw: function (chart: RadarPluginChart): void {
                    chart.ctx.restore();
                }
            };

            function polygon(chart: RadarPluginChart, values: readonly number[] | number): void {
                var scale = chart.scales?.r;
                if (!scale) return;
                chart.ctx.beginPath();
                var count = chart.data.labels.length;
                // Start after a gap so the last and first valid spokes can still connect.
                var gap = typeof values === 'number' ? -1 : values.findIndex(value => !Number.isFinite(value));
                var move = true;
                for (var step = 0; step < count; step++) {
                    var index = (gap + 1 + step) % count;
                    var value = typeof values === 'number' ? values : values[index];
                    if (value === undefined || !Number.isFinite(value)) { move = true; continue; }
                    var point = scale.getPointPositionForValue(index, value);
                    if (move) chart.ctx.moveTo(point.x, point.y);
                    else chart.ctx.lineTo(point.x, point.y);
                    move = false;
                }
                if (gap === -1) chart.ctx.closePath();
            }

            // Under the web: the field's middle ring and the previous result's ghost.
            var radarComparePlugin = {
                id: 'radarCompare',
                beforeTooltipDraw: () => !radarAwaitingView,
                beforeDatasetsDraw: function (chart: RadarPluginChart): false | void {
                    var count = chart.data.labels?.length ?? 0;
                    if (!count || !chart.scales?.r) return;
                    var c = chart.ctx;
                    c.save();
                    // The field's middle: a dotted grey ring with a faint band inside
                    // it, so it reads as a reference apart from the solid grid rings.
                    c.setLineDash([0, 6]);
                    c.lineCap = 'round';
                    c.lineWidth = 2.25;
                    c.strokeStyle = radarLabelColor;
                    c.globalAlpha = 0.65;
                    polygon(chart, RADAR_FIELD_PERCENTILE);
                    c.stroke();
                    c.globalAlpha = 0.05;
                    c.fillStyle = radarLabelColor;
                    c.fill();
                    if (radarAwaitingView) {
                        c.restore();
                        return false; // Grid and labels only. Skip the ghost, result, sweep and focus layers.
                    }
                    if (radarGhostValues && radarGhostValues.length === count && !radarDisplayValues) {
                        // The previous result: an unfilled dashed web in the clock's colour.
                        c.setLineDash([5, 4]);
                        c.lineWidth = 1.5;
                        c.globalAlpha = 0.55;
                        c.strokeStyle = clockColor();
                        polygon(chart, radarGhostValues);
                        c.stroke();
                        // Each domain's move from the previous result to this one.
                        const scale = chart.scales.r;
                        var now = chart.data.datasets[0]?.data || [];
                        c.setLineDash([]);
                        c.globalAlpha = 0.75;
                        c.lineWidth = 2;
                        c.lineCap = 'round';
                        radarGhostValues.forEach(function (was, index) {
                            var current = now[index];
                            if (current === undefined || !Number.isFinite(was) || !Number.isFinite(current)) return;
                            var from = scale!.getPointPositionForValue(index, was);
                            var to = scale!.getPointPositionForValue(index, current);
                            if (Math.hypot(to.x - from.x, to.y - from.y) < 3) return;
                            c.strokeStyle = current >= was ? clockColor() : radarLabelColor;
                            c.beginPath();
                            c.moveTo(from.x, from.y);
                            c.lineTo(to.x, to.y);
                            c.stroke();
                        });
                    }
                    c.restore();
                }
            };

            function hasRadarArea(scale: RadarScale | undefined): scale is RadarScale & { drawingArea: number } {
                return !!scale && Number.isFinite(scale.xCenter) && Number.isFinite(scale.yCenter)
                    && Number.isFinite(scale.drawingArea) && (scale.drawingArea ?? 0) > 0;
            }

            // A rejected gradient must not interrupt Chart.js or get retried every animation frame.
            const failedGradients = new Set<string>();
            function optionalGradient(kind: 'conic' | 'linear' | 'radial', build: () => CanvasGradient): CanvasGradient | null {
                if (failedGradients.has(kind)) return null;
                try {
                    return build();
                } catch {
                    failedGradients.add(kind);
                    return null;
                }
            }

            // While drawing in, the web is revealed behind a turning beam.
            var radarSweepPlugin = {
                id: 'radarSweep',
                beforeDatasetDraw: function (chart: RadarPluginChart): void {
                    const scale = chart.scales?.r;
                    chart.ctx.save();
                    if (radarSweep === null || !hasRadarArea(scale)) return;
                    var start = -Math.PI / 2;
                    chart.ctx.beginPath();
                    chart.ctx.moveTo(scale.xCenter, scale.yCenter);
                    chart.ctx.arc(scale.xCenter, scale.yCenter, scale.drawingArea * 1.2, start, start + Math.PI * 2 * Math.max(0.001, radarSweep));
                    chart.ctx.closePath();
                    chart.ctx.clip();
                },
                afterDatasetDraw: function (chart: RadarPluginChart): void {
                    chart.ctx.restore();
                },
                afterDatasetsDraw: function (chart: RadarPluginChart): void {
                    const scale = chart.scales?.r;
                    if (radarSweep === null || !hasRadarArea(scale)) return;
                    var angle = -Math.PI / 2 + Math.PI * 2 * radarSweep;
                    var reach = scale.drawingArea * 1.05;
                    var c = chart.ctx;
                    var trail = optionalGradient('conic', () => {
                        const gradient = c.createConicGradient(angle - 0.6, scale.xCenter, scale.yCenter);
                        gradient.addColorStop(0, 'rgba(0,0,0,0)');
                        gradient.addColorStop(0.095, clockColor(0.22));
                        gradient.addColorStop(0.1, 'rgba(0,0,0,0)');
                        return gradient;
                    });
                    c.save();
                    if (trail) {
                        c.fillStyle = trail;
                        c.beginPath();
                        c.moveTo(scale.xCenter, scale.yCenter);
                        c.arc(scale.xCenter, scale.yCenter, reach, angle - 0.6, angle);
                        c.closePath();
                        c.fill();
                    }
                    c.strokeStyle = clockColor();
                    c.lineWidth = 2;
                    c.shadowColor = clockColor(0.8);
                    c.shadowBlur = 10;
                    c.beginPath();
                    c.moveTo(scale.xCenter, scale.yCenter);
                    c.lineTo(scale.xCenter + Math.cos(angle) * reach, scale.yCenter + Math.sin(angle) * reach);
                    c.stroke();
                    c.restore();
                }
            };

            // The hovered domain's spoke lights from the centre to its point.
            var radarFocusPlugin = {
                id: 'radarFocus',
                afterDatasetsDraw: function (chart: RadarPluginChart): void {
                    const scale = chart.scales?.r;
                    var active = chart.getActiveElements();
                    var hit = active[0];
                    if (!hasRadarArea(scale) || !hit || radarSweep !== null) return;
                    var values = radarDisplayValues || chart.data.datasets[0]?.data || [];
                    var point = scale.getPointPositionForValue(hit.index, values[hit.index] ?? 0);
                    var rim = scale.getPointPositionForValue(hit.index, RADAR_SCALE_MAX_PERCENTILE);
                    var c = chart.ctx;
                    var beam = optionalGradient('linear', () => {
                        const gradient = c.createLinearGradient(scale.xCenter, scale.yCenter, rim.x, rim.y);
                        gradient.addColorStop(0, clockColor(0.05));
                        gradient.addColorStop(1, clockColor(0.9));
                        return gradient;
                    });
                    c.save();
                    c.strokeStyle = beam ?? clockColor(0.9);
                    c.lineWidth = 3;
                    c.lineCap = 'round';
                    c.beginPath();
                    c.moveTo(scale.xCenter, scale.yCenter);
                    c.lineTo(point.x, point.y);
                    c.stroke();
                    c.setLineDash([2, 4]);
                    c.lineWidth = 1;
                    c.strokeStyle = clockColor(0.5);
                    c.beginPath();
                    c.moveTo(point.x, point.y);
                    c.lineTo(rim.x, rim.y);
                    c.stroke();
                    c.setLineDash([]);
                    c.lineWidth = 2;
                    c.strokeStyle = clockColor();
                    c.beginPath();
                    c.arc(point.x, point.y, 11, 0, Math.PI * 2);
                    c.stroke();
                    c.restore();
                },
                // A domain whose results are below reads as a link while it is lit:
                // its name brightens and takes the dialog's underline.
                afterDraw: function (chart: RadarPluginChart): void {
                    const scale = chart.scales?.r;
                    var hit = chart.getActiveElements()[0];
                    if (!hit || !scale || radarSweep !== null || !radarChartInstance
                        || !radarDomainReachable(radarChartInstance, hit.index)) return;
                    // The final line is the score, even when a narrow label wraps.
                    const box = scale.getPointLabelPosition(hit.index);
                    const y = Math.round(box.bottom - axisLabelSize(chart.width ?? 420) * 1.2) + .5;
                    const c = chart.ctx;
                    c.save();
                    c.strokeStyle = radarInk;
                    c.lineWidth = 1;
                    c.beginPath();
                    c.moveTo(box.left, y);
                    c.lineTo(box.right, y);
                    c.stroke();
                    c.restore();
                }
            };

            var radarWebSpokesPlugin = {
                id: 'radarWebSpokes',
                beforeDatasetsDraw: function (chart: RadarPluginChart): void {
                    var scale = chart.scales?.r;
                    var labelCount = chart.data.labels?.length ?? 0;
                    if (!scale || labelCount === 0) return;

                    var chartContext = chart.ctx;
                    chartContext.save();
                    chartContext.beginPath();
                    for (var index = 0; index < labelCount; index++) {
                        var boundary = scale.getPointPositionForValue(index, RADAR_WEB_BOUNDARY_PERCENTILE);
                        chartContext.moveTo(scale.xCenter, scale.yCenter);
                        chartContext.lineTo(boundary.x, boundary.y);
                    }
                    chartContext.strokeStyle = radarGridColor;
                    chartContext.lineWidth = 1;
                    chartContext.stroke();
                    // Past the web each spoke runs on as a dotted lane to its label:
                    // the label reads as its axis's end, and an exceptional result
                    // still visibly overflows the web along it.
                    chartContext.beginPath();
                    for (var lane = 0; lane < labelCount; lane++) {
                        var edge = scale.getPointPositionForValue(lane, RADAR_WEB_BOUNDARY_PERCENTILE);
                        var end = scale.getPointPositionForValue(lane, RADAR_SCALE_MAX_PERCENTILE);
                        chartContext.moveTo(edge.x, edge.y);
                        chartContext.lineTo(end.x, end.y);
                    }
                    chartContext.setLineDash([0, 4]);
                    chartContext.lineCap = 'round';
                    chartContext.lineWidth = 1.5;
                    chartContext.strokeStyle = radarLabelColor;
                    chartContext.globalAlpha = 0.45;
                    chartContext.stroke();
                    chartContext.restore();
                }
            };

            radarAwaitingView = 'IntersectionObserver' in window;
            radarChartInstance = new ChartConstructor(ctx, {
                type: 'radar',
                plugins: [radarWebSpokesPlugin, radarComparePlugin, radarGlowPlugin, radarSweepPlugin, radarMotionPlugin, radarFocusPlugin],
                data: {
                    labels: data.labels,
                    datasets: [{
                        label: 'Percentile (higher = better)',
                        data: data.values,
                        // The web deepens toward its rim, so strong domains read as reach, not just area.
                        backgroundColor: function (context: { readonly chart: RadarPluginChart }) {
                            const scale = context.chart.scales?.r;
                            if (!hasRadarArea(scale)) return clockColor(0.16);
                            return optionalGradient('radial', () => {
                                const { xCenter, yCenter, drawingArea } = scale;
                                const gradient = context.chart.ctx.createRadialGradient(xCenter, yCenter, 0, xCenter, yCenter, drawingArea);
                                gradient.addColorStop(0, clockColor(0.04));
                                gradient.addColorStop(0.7, clockColor(0.2));
                                gradient.addColorStop(1, clockColor(0.36));
                                return gradient;
                            }) ?? clockColor(0.16);
                        },
                        borderColor: function () { return clockColor(); },
                        // Results switch in Chart.js's 'active' mode, which would otherwise paint a saturated hover colour.
                        hoverBackgroundColor: function () { return clockColor(0.16); },
                        hoverBorderColor: function () { return clockColor(); },
                        borderWidth: 2.5,
                        pointBackgroundColor: function () { return clockColor(); },
                        pointBorderColor: 'rgba(18,20,20,.95)',
                        pointBorderWidth: 2,
                        pointHoverBackgroundColor: function () { return clockColor(); },
                        borderJoinStyle: 'round',
                        pointHoverBorderColor: 'rgba(18,20,20,.95)',
                        pointHoverBorderWidth: 2,
                        pointRadius: 5,
                        pointHoverRadius: 7,
                        pointHitRadius: radarPointHitRadius,
                        clip: 8
                    }]
                },
                options: {
                    events: [],
                    responsive: true,
                    // The wrapper sets a landscape shape, so side labels no longer shrink the web inside a square.
                    maintainAspectRatio: false,
                    layout: { padding: function (context: { readonly chart: { readonly width: number } }) { return context.chart.width < 160 ? 12 : 4; } },
                    plugins: {
                        legend: { display: false },
                        tooltip: {
                            backgroundColor: radarTooltip,
                            // Place readings on vertical spokes toward the centre.
                            // A sideways tooltip can cover the label needed for a second tap.
                            yAlign: ({ chart }: { chart: RadarPluginChart }) => {
                                const index = chart.getActiveElements()[0]?.index;
                                if (index === 0) return 'top';
                                return index === chart.data.labels.length / 2 ? 'bottom' : undefined;
                            },
                            titleColor: radarInk,
                            bodyColor: radarInk,
                            borderColor: function () { return clockColor(); },
                            borderWidth: 1,
                            displayColors: false,
                            padding: function (context: { readonly chart: { readonly width: number; readonly height: number } }) { return context.chart.width < 260 || context.chart.height < 180 ? 6 : 10; },
                            cornerRadius: 6,
                            // Moving or resizing between contributors can carry stale bounds outside a narrow canvas.
                            animations: {
                                numbers: { duration: 0 },
                                opacity: { duration: () => radarMotionPreference?.matches ? 0 : 200 }
                            },
                            titleFont: function (context: { readonly chart: { readonly width: number } }) { return { ...tooltipFont(context), weight: '600' }; },
                            bodyFont: tooltipFont,
                            bodySpacing: function (context: { readonly chart: { readonly width: number } }) { return context.chart.width < 260 ? 1 : 2; },
                            titleMarginBottom: function (context: { readonly chart: { readonly width: number } }) { return context.chart.width < 260 ? 4 : 6; },
                            callbacks: {
                                title: function (tooltipItems: readonly RadarTooltipItem[]) {
                                    var firstItem = tooltipItems[0];
                                    if (!firstItem) return '';
                                    return String(firstItem.raw) + 'th percentile';
                                },
                                label: function () { return null; },
                                afterBody: function (tooltipItems: readonly RadarTooltipItem[]) {
                                    var firstItem = tooltipItems[0];
                                    if (!firstItem) return [];
                                    const chart = radarChartInstance;
                                    if (!chart) return [];
                                    var contrib = chart._radarTooltipContributors;
                                    var idx = firstItem.dataIndex;
                                    var contributorLines = contrib?.[idx];
                                    if (!contributorLines?.length) return [];
                                    var compact = chart.width < 260 || chart.height < 180;
                                    return contributorLines.flatMap(function (line) {
                                        return wrapRadarText(line, Math.max(32, chart.width - (compact ? 12 : 20)), chart.width < 260 ? 11 : 12);
                                    });
                                }
                            }
                        }
                    },
                    scales: {
                        r: {
                            type: radarScaleType(ChartConstructor),
                            min: 0,
                            max: RADAR_SCALE_MAX_PERCENTILE,
                            beginAtZero: true,
                            ticks: {
                                stepSize: 20,
                                backdropColor: 'transparent',
                                display: false
                            },
                            pointLabels: {
                                font: function (context: { readonly chart: { readonly width: number } }) {
                                    return { family: fontFamily, size: axisLabelSize(context.chart.width), weight: '500' };
                                },
                                color: function (context: { readonly index: number }): string {
                                    var chart = radarChartInstance;
                                    return chart && chart.getActiveElements()[0]?.index === context.index && radarSweep === null
                                        && radarDomainReachable(chart, context.index) ? radarInk : radarLabelColor;
                                },
                                callback: function (this: { readonly chart?: RadarLabelChart }, label: string, index: number): string | string[] {
                                    return axisLabelLines(this?.chart, label, index);
                                },
                                padding: 6,
                                z: 1
                            },
                            grid: {
                                color: function (context: { readonly tick?: { readonly value?: number } }): string {
                                    return (context.tick?.value ?? 0) <= RADAR_WEB_BOUNDARY_PERCENTILE
                                        ? radarGridColor
                                        : 'transparent';
                                },
                                lineWidth: 1
                            },
                            angleLines: { display: false }
                        }
                    },
                    animation: { duration: 0 }, // The visibility-triggered sweep owns the entrance.
                    hover: { mode: 'nearest' }
                }
            });
            radarChartInstance._radarTooltipContributors = contributors;
            radarUnitSource = data;
            bindRadarFocus(radarChartInstance, canvas);
            observeRadarViewport(radarChartInstance, wrapper);
        }

        const load = loadChart;
        if (load && canvas && (hasPheno || hasBortz)) {
            // The current result is readable now. Keep the canvas space stable
            // while its optional dependency and expensive drawing wait to paint.
            wrapper.style.display = 'block';
            const center = document.getElementById('ageRadarCenter');
            if (center) center.style.display = 'flex';
            fallback.style.display = 'none';
            radarBuildFrame = requestAnimationFrame(() => {
                radarBuildFrame = 0;
                if (buildGeneration !== radarBuildGeneration) return;
                radarBuildTimer = window.setTimeout(() => {
                    radarBuildTimer = 0;
                    if (buildGeneration !== radarBuildGeneration) return;
                    try { void load().then(renderRadar, renderRadar); }
                    catch { renderRadar(); }
                }, 0);
            });
        } else renderRadar();
    }

    function generateAgeVisualizationInternal(
        visualizationContainer: HTMLElement,
        bioAge: number,
        chronoAge: number
    ): void {
        var maxAge = 100;
        var bioPct = Math.min((bioAge / maxAge) * 100, 100);
        var chronoPct = Math.min((chronoAge / maxAge) * 100, 100);
        var gradient;
        if (bioAge === chronoAge) {
            gradient = 'radial-gradient(circle, rgba(246,244,237,.72) 100%, rgba(246,244,237,.72) 100%)';
        } else if (bioAge < chronoAge) {
            gradient = 'radial-gradient(circle, rgba(246,244,237,.78) ' + bioPct + '%, rgba(181,226,226,.45) ' + chronoPct + '%, rgba(255,255,255,.18) 100%)';
        } else {
            gradient = 'radial-gradient(circle, rgba(246,244,237,.78) ' + chronoPct + '%, rgba(213,224,221,.42) ' + bioPct + '%, rgba(255,255,255,.18) 100%)';
        }
        visualizationContainer.style.background = gradient;
        visualizationContainer.style.borderRadius = '50%';
        visualizationContainer.style.position = 'relative';
        visualizationContainer.style.border = '2px solid rgba(246,244,237,.5)';
        visualizationContainer.innerHTML = '';
        var difference = bioAge - chronoAge;
        var text = (difference > 0 ? '+' : difference < 0 ? '−' : '') + Math.abs(difference).toFixed(1) + ' yrs';
        visualizationContainer.innerHTML = '<span style="position:absolute;top:50%;left:50%;transform:translate(-50%,-50%);color:var(--light-text-color);font-weight:bold;">' + text + '</span>';
    }

    /** Badge label -> Bortz domain key (same as athlete profile radar). Used so Best domain badge tooltips show the same biomarkers as the profile. */
    var BEST_DOMAIN_LABEL_TO_KEY: Readonly<Record<string, BortzDomain>> = {
        'Best domain – liver': 'Liver',
        'Best domain – kidney': 'Kidney',
        'Best domain – metabolic': 'Metabolism',
        'Best domain – immune': 'Immune',
        'Best domain – inflammation': 'Inflammation',
        'Best domain – vitamin D': 'Vitamin D'
    };

    /** Returns the biomarker part of a Best domain tooltip, e.g. "(albumin 45 g/L, ALP 82 U/L, GGT 3.2 U/L)". Uses same indices and exclusions as athlete profile radar. */
    function getBestDomainBiomarkerTooltip(
        badgeLabel: string,
        bestBortzValues: readonly number[] | null | undefined
    ): string | null {
        if (!bestBortzValues || bestBortzValues.length < 22) return null;
        var key = BEST_DOMAIN_LABEL_TO_KEY[badgeLabel];
        if (!key || !BORTZ_DOMAIN_INDICES[key]) return null;
        var indices = BORTZ_DOMAIN_INDICES[key];
        var features = window.BortzAge?.features;
        var parts: string[] = [];
        for (var j = 0; j < indices.length; j++) {
            var idx = indices[j];
            if (idx === undefined) continue;
            if (BORTZ_CONTRIBUTION_EXCLUDED[idx]) continue;
            var f = features && features[idx];
            var v = bestBortzValues[idx];
            var shortName = f && f.id ? (f.id === 'alp' ? 'ALP' : f.id === 'crp' ? 'CRP' : f.id === 'hba1c' ? 'HbA1c' : f.id === 'ggt' ? 'GGT' : f.id === 'rbc' ? 'RBC' : f.id === 'mcv' ? 'MCV' : f.id === 'mch' ? 'MCH' : f.id === 'rdw' ? 'RDW' : f.id === 'alt' ? 'ALT' : f.id === 'apoa1' ? 'ApoA1' : f.id === 'monocyte_percentage' ? 'Monocytes' : f.id === 'neutrophil_percentage' ? 'Neutrophils' : f.id === 'lymphocyte_percentage' ? 'Lymphocytes' : f.id === 'cystatin_c' ? 'Cystatin C' : f.id === 'vitamin_d' ? 'Vitamin D' : f.id === 'shbg' ? 'SHBG' : formatBortzLabel(f.id)) : '—';
            var unit = BORTZ_BIOMARKER_UNITS[idx] || '';
            parts.push(shortName + ' ' + formatTooltipValue(v) + (unit ? ' ' + unit : ''));
        }
        return parts.length ? '(' + parts.join(', ') + ')' : null;
    }

    // Invalidate pending work at close intent; the drawn chart can leave with
    // its whole card before the existing completion path destroys it.
    function cancelRadarWork(): void {
        resultTimeline?.cancelScrub();
        cancelRadarBuild();
        finishRadarDrawIn();
        cancelRadarTween();
        cancelRadarResize();
    }
    // The radar's domains in its own order, each with the biomarkers either clock reads
    // for it (as 'bortz:<feature id>' and 'pheno:<biomarker id>'). The results sheet groups by these.
    function getResultDomains(): Array<{ label: string; ids: string[] }> {
        var features = window.BortzAge?.features;
        var phenoBiomarkers = window.PhenoAge?.biomarkers;
        return BORTZ_DOMAIN_LABELS.map(function (label) {
            var ids: string[] = [];
            BORTZ_DOMAIN_INDICES[label].forEach(function (index) {
                var id = features?.[index]?.id;
                if (id) ids.push('bortz:' + id);
            });
            var phenoDomain = PHENO_DOMAINS.find(function (domain) { return domain.label === label; });
            if (phenoDomain) PHENO_DOMAIN_BIOMARKER_INDICES[phenoDomain.key].forEach(function (index) {
                var id = phenoBiomarkers?.[index]?.id;
                if (id) ids.push('pheno:' + id);
            });
            return { label: label, ids: ids };
        });
    }

    // Coming back from a domain's results lights that domain again, with focus on the radar.
    function markAgeRadarDomain(label: string, keyboard: boolean): boolean {
        var chart = radarChartInstance;
        var index = chart?.data.labels.indexOf(label) ?? -1;
        if (!chart || index < 0 || chart.getDatasetMeta(0).data[index]?.skip) return false;
        var canvas = document.getElementById('ageRadarChart');
        if (canvas instanceof HTMLCanvasElement) canvas.focus({ preventScroll: true, focusVisible: keyboard } as FocusOptions);
        setRadarFocus(chart, index, keyboard);
        return true;
    }

    document.addEventListener('athlete-dialog-close-requested', cancelRadarWork, true);
    document.addEventListener('athlete-dialog-closing', cancelRadarWork, true);
    window.generateAgeVisualization = generateAgeVisualization;
    window.generateAgeVisualizationInternal = generateAgeVisualizationInternal;
    window.destroyAgeRadarChart = destroyRadarChart;
    window.getBestDomainBiomarkerTooltip = getBestDomainBiomarkerTooltip;
    window.getResultDomains = getResultDomains;
    window.markAgeRadarDomain = markAgeRadarDomain;
})();

export {};
