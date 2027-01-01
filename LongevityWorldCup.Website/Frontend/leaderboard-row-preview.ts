// The homepage and full standings share the same athlete preview.
function initializeLeaderboardRowPreview(main: HTMLElement, table: HTMLTableElement, body: HTMLTableSectionElement): void {
    type RankedAges = { readonly date: string; readonly bio: number; readonly chrono: number };
    type PeekAthlete = {
        readonly ultimateRank: number;
        readonly flag: string;
        readonly chronologicalAge: number;
        readonly bortzRankResult: RankedAges | null;
        readonly phenoRankResult: RankedAges | null;
        readonly crowdAge: number | null;
        readonly crowdCount: number;
        readonly placements: readonly (number | null)[];
    };

    const finePointer = window.matchMedia("(any-hover: hover) and (any-pointer: fine)");
    const rowSelector = "tr[data-athlete-name]";
    const peek = document.createElement("div");
    peek.className = "lb-peek";
    peek.id = "leaderboard-peek";
    peek.setAttribute("role", "group");
    peek.hidden = true;
    const peekRegion = document.createElement("div");
    peekRegion.className = "lb-peek-region";
    peekRegion.dataset["lwcTipHost"] = "";
    peekRegion.append(peek);
    document.body.append(peekRegion);
    let peekTimer = 0;
    let peekRow: HTMLTableRowElement | null = null;
    let openedByTouch = false;
    let pendingPeekRow: HTMLTableRowElement | null = null;
    let peekContentKey = "";
    let refreshing = false;
    let pointerX = 0;
    let placedAtX: number | undefined;
    let peekScrollX = 0;
    let peekScrollY = 0;

    function fact(className: string, label: string, explanation: string, ...children: (Node | string)[]): HTMLButtonElement {
        const button = document.createElement("button");
        button.type = "button";
        button.className = className;
        button.setAttribute("aria-label", label);
        button.dataset["lwcTip"] = explanation;
        button.append(...children);
        return button;
    }

    function sparkline(placements: readonly (number | null)[], rank: number): HTMLButtonElement | null {
        const periods = ["A year ago", "A month ago", "A week ago", "Yesterday", "Today"];
        const history = [placements[3], placements[2], placements[1], placements[0], rank];
        const points = history.flatMap((value, index) => value != null && Number.isFinite(value) && value > 0 ? [{ value, index }] : []);
        if (points.length < 2) return null;
        const ns = "http://www.w3.org/2000/svg";
        const svg = document.createElementNS(ns, "svg");
        svg.setAttribute("class", "lb-peek-spark");
        svg.setAttribute("aria-hidden", "true");
        const best = Math.min(...points.map(point => point.value));
        const range = Math.max(...points.map(point => point.value)) - best;
        // Let the line use the whole width, with round markers at every size.
        const first = points[0]!;
        const last = points[points.length - 1]!;
        const spots = points.map(point => ({
            x: `${100 * (point.index - first.index) / (last.index - first.index)}%`,
            y: `${range ? 4 + (point.value - best) / range * 92 : 50}%`
        }));
        spots.forEach((spot, index) => {
            const previous = spots[index - 1];
            if (previous) {
                const line = document.createElementNS(ns, "line");
                line.setAttribute("x1", previous.x);
                line.setAttribute("y1", previous.y);
                line.setAttribute("x2", spot.x);
                line.setAttribute("y2", spot.y);
                svg.prepend(line);
            }
            const dot = document.createElementNS(ns, "circle");
            dot.setAttribute("cx", spot.x);
            dot.setAttribute("cy", spot.y);
            dot.setAttribute("r", index === spots.length - 1 ? "4.5" : "3");
            svg.append(dot);
        });
        const positions = periods.map((period, i) => {
            const point = points.find(point => point.index === i);
            return `${period} ${point ? `#${point.value}` : "(no record)"}`;
        });
        // The row can show a filtered league rank. Its history is always Ultimate.
        const description = `Ultimate League rank from left to right. Higher is closer to #1. ${positions.join(" · ")}.`;
        const label = "Ultimate League rank history";
        if (last.index !== 4) return fact("lb-peek-history", label, description, svg);
        const current = cell("lb-peek-current", "Ultimate rank ", cell("lb-peek-position", `#${rank}`));
        const month = points.find(point => point.index === 1);
        const change = cell("lb-peek-change");
        let summary: string;
        if (month && month.value !== rank) {
            const up = month.value > rank;
            const count = Math.abs(month.value - rank);
            const amount = cell("lb-peek-position", icon(up ? "fa-arrow-up" : "fa-arrow-up fa-rotate-180"), String(count));
            amount.classList.add(up ? "is-up" : "is-down");
            change.append(amount, " since last month");
            summary = `${up ? "Up" : "Down"} ${count} ${count === 1 ? "place" : "places"} since last month`;
        } else {
            summary = month ? "Same as last month" : `${periods[first.index]} #${first.value}`;
            change.textContent = summary;
        }
        return fact("lb-peek-history", `Ultimate rank #${rank}. ${summary}. Rank history`, description, current, change, svg);
    }

    function cell(className: string, ...children: (Node | string)[]): HTMLElement {
        const element = document.createElement("span");
        element.className = className;
        element.append(...children);
        return element;
    }

    function icon(name: string): HTMLElement {
        const element = document.createElement("i");
        element.className = `fas ${name}`;
        element.setAttribute("aria-hidden", "true");
        return element;
    }

    // The lane the profile draws, for the ages this card shows.
    function ageLane(age: number, bio: number | null, crowd: number | null): HTMLElement {
        const marks = [cell("age-lane-chronological")];
        if (crowd !== null) marks.push(cell("age-lane-crowd"));
        if (bio !== null) marks.unshift(cell("age-lane-reduction"));
        if (bio !== null) marks.push(cell("age-lane-biological"));
        const lane = cell("age-lane", ...marks);
        lane.setAttribute("aria-hidden", "true");
        const ages = { max: Math.max(age, bio ?? 0, crowd ?? 0, 1), to: age, low: bio ?? 0, from: bio ?? age, crowd: crowd ?? 0 };
        Object.entries(ages).forEach(([name, value]) => lane.style.setProperty(`--age-${name}`, value.toFixed(3)));
        lane.toggleAttribute("data-older", bio !== null && bio > age);
        return lane;
    }

    function ageFigure(label: string, value: string, biological = false): HTMLElement {
        return cell("lb-peek-figure", cell("lb-peek-label", label),
            cell(biological ? "lb-peek-age is-bio" : "lb-peek-age", value));
    }

    // Wait for the row to choose a size or recover a failed thumbnail.
    // The visitor may have moved to another athlete by then.
    function showLoadedPortrait(event: Event): void {
        const source = event.currentTarget;
        if (!(source instanceof HTMLImageElement) || !peekRow?.contains(source)) return;
        const picture = peek.querySelector<HTMLImageElement>(".lb-peek-top > img");
        if (picture) picture.src = source.currentSrc || source.src;
    }

    function fillPeek(row: HTMLTableRowElement): boolean {
        const name = row.dataset["athleteName"] || "";
        const rowLink = row.querySelector<HTMLAnchorElement>("a.athlete-name[href]");
        if (!rowLink) return false;
        const displayName = rowLink.textContent?.trim() || name;
        // Reuse the page's calculated clock values. Display metrics can be
        // percentages or improvements, and must never be parsed back into ages.
        const athlete = (window as unknown as { getLeaderboardPeek?: (name: string) => PeekAthlete | null }).getLeaderboardPeek?.(name);
        const rank = row.querySelector(".rank")?.textContent?.trim() || "";
        const metric = row.querySelector(".age-reduction")?.textContent?.trim() || "";
        const portrait = row.querySelector<HTMLImageElement>("img.portrait");
        const view = main.querySelector<HTMLInputElement>("input[name='leaderboardView']:checked")?.value || "ultimate";
        const league = main.querySelector(".collapsed-title")?.getAttribute("aria-label") || "Current standings";
        const photo = portrait?.currentSrc || portrait?.src;
        // Read the displayed columns so the first paint, filters and later
        // changes to the sort order all show the same units and precision.
        const selected = Array.from(row.querySelectorAll<HTMLElement>(".leaderboard-order-value"), column => ({
            label: column.dataset["label"] || "",
            value: column.querySelector(".order-missing")?.getAttribute("aria-label")
                || column.textContent?.trim() || "",
            tested: column.dataset["orderTested"]
        }));
        const contentKey = JSON.stringify([name, displayName, rowLink.href, rank, metric, view, league, photo, athlete, selected]);
        if (row === peekRow && contentKey === peekContentKey) return true;
        peekContentKey = contentKey;
        const improvement = view === "improvement" || view === "bortz-improvement";
        const labScore = !improvement && view !== "crowd";
        const bortz = view === "bortz" || view === "bortz-improvement" || (view === "ultimate" && athlete?.bortzRankResult != null);
        const clock = bortz ? "bortz" : "pheno";
        const result = bortz ? athlete?.bortzRankResult : athlete?.phenoRankResult;
        const content = document.createDocumentFragment();
        peek.setAttribute("aria-label", `${displayName} leaderboard preview`);

        const top = document.createElement("a");
        top.className = "lb-peek-top";
        top.href = rowLink.href;
        top.setAttribute("aria-label", `Open ${displayName}’s profile, ranked #${rank}`);
        top.dataset["lwcTip"] = `${league} · Rank #${rank}. Open ${displayName}’s profile.`;
        // Follow the row's profile flow and return focus there when it closes.
        // Modified clicks and the link menu use the canonical href directly.
        top.addEventListener("click", event => {
            if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            hidePeek();
            row.querySelector<HTMLAnchorElement>("a.athlete-name")?.click();
        });
        if (portrait && photo) {
            const picture = document.createElement("img");
            picture.dataset["lwcImageRole"] = "athlete";
            picture.dataset["displayName"] = displayName;
            if (portrait.complete) picture.src = photo;
            else portrait.addEventListener("load", showLoadedPortrait, { once: true });
            picture.alt = "";
            top.append(picture);
        }
        const standing = cell("lb-peek-standing", cell("lb-peek-rank", rank));
        if (athlete?.flag) {
            const team = cell("lb-peek-team");
            team.id = `${peek.id}-team`;
            team.innerHTML = window.LwcFlags?.renderFlagIcon(athlete.flag) ?? "";
            team.append(athlete.flag);
            standing.append(team);
            top.setAttribute("aria-describedby", team.id);
        }
        top.append(cell("lb-peek-id", standing, cell("lb-peek-name", displayName)));
        content.append(top);
        if (selected.length) {
            const readings = cell("lb-peek-results");
            // Two measurements may come from different blood draws.
            const day = selected[0]?.tested;
            const sharedDay = day && selected.every(item => item.tested === day);
            for (const { label, value, tested } of selected) {
                const reading = cell("lb-peek-value", cell("lb-peek-field", label), " ", cell("lb-peek-result", value));
                if (tested && !sharedDay) reading.append(cell("lb-peek-tested", `Tested ${tested}`));
                readings.append(reading);
            }
            if (sharedDay) readings.append(cell("lb-peek-tested", `Tested ${day}`));
            content.append(readings);
        }
        if (metric) {
            const label = improvement ? `${clock} age improvement` : "Age reduction";
            const estimate = improvement ? `The latest ${clock} age`
                : view === "crowd" ? "The crowd’s age estimate"
                : result ? `The ${clock} biological age estimate` : "The biological age estimate";
            const reference = improvement ? `this athlete’s highest recorded ${clock} age`
                : view === "crowd" ? "the athlete’s age today" : "the athlete’s age at the blood draw";
            let explanation = `${estimate} minus ${reference} comes to ${metric}.`;
            if (metric.startsWith("-") || metric.startsWith("+")) {
                explanation = `${estimate} was ${metric.slice(1)} ${metric.startsWith("-") ? "below" : "above"} ${reference}.`;
            }
            if (labScore && athlete && !result) {
                explanation = `The leaderboard assigns ${metric} when there is no eligible ${clock} result.`;
            } else if (labScore && result) {
                explanation += " The score uses unrounded ages from the test with the best age reduction.";
            }
            content.append(fact("lb-peek-metric", `${label}, ${metric}`, explanation, metric));
        }

        const facts = cell("lb-peek-facts");
        if (athlete) {
            const age = labScore ? result?.chrono : athlete.chronologicalAge;
            const bio = labScore ? result?.bio : null;
            if (age != null && Number.isFinite(age)) {
                const years = age.toFixed(1);
                const ageText = labScore && result ? `${displayName} was ${years} years old at the blood draw on ${result.date}.` : `${displayName} is ${years} years old today.`;
                const children = [ageFigure(labScore ? "At test" : "Today", years)];
                if (bio != null && Number.isFinite(bio)) {
                    const estimate = bio.toFixed(1);
                    children.push(icon("fa-arrow-right-long"), ageFigure(bortz ? "Bortz age" : "Pheno age", estimate, true));
                    facts.append(fact("lb-peek-ages", `Age at test ${years}, ${clock} age ${estimate}`,
                        `${ageText} The ${clock} clock estimated a biological age of ${estimate} years from that sample.`, ...children));
                } else {
                    facts.append(fact("lb-peek-ages", labScore ? `Age at test ${years}` : `Chronological age today ${years}`, ageText, ...children));
                }
            }
        }
        if (athlete && athlete.crowdCount > 0 && athlete.crowdAge != null && Number.isFinite(athlete.crowdAge)) {
            const years = athlete.crowdAge.toFixed(1);
            const guesses = athlete.crowdCount === 1 ? "one accepted guess" : `${athlete.crowdCount.toLocaleString("en-US")} accepted guesses`;
            facts.append(fact("lb-peek-crowd", `Crowd age ${years}`,
                `Visitors guessed this athlete’s age from their current profile photo. The median of ${guesses} is ${years} years.`,
                ageFigure("Crowd age", years)));
        }
        if (facts.childNodes.length) content.append(facts);
        if (athlete && facts.childNodes.length) {
            const finite = (value: number | null | undefined): number | null => value != null && Number.isFinite(value) ? value : null;
            const age = finite(labScore ? result?.chrono : athlete.chronologicalAge);
            const bio = finite(labScore ? result?.bio : null);
            const crowd = athlete.crowdCount > 0 ? finite(athlete.crowdAge) : null;
            if (age !== null && (bio !== null || crowd !== null)) content.append(ageLane(age, bio, crowd));
        }
        if (athlete && view === "ultimate") {
            const spark = sparkline(athlete.placements, athlete.ultimateRank);
            if (spark) content.append(spark);
        }
        const focused = peek.contains(document.activeElement) ? document.activeElement?.classList[0] : null;
        refreshing = true;
        peek.replaceChildren(content);
        if (focused) (peek.querySelector<HTMLElement>("." + CSS.escape(focused)) ?? top).focus({ preventScroll: true });
        refreshing = false;
        return Boolean(rank || metric);
    }

    function placePeek(row: HTMLTableRowElement, clientX?: number): void {
        placedAtX = clientX;
        const rowBox = row.getBoundingClientRect();
        const nameBox = (row.querySelector(".athlete-name") ?? row).getBoundingClientRect();
        const x = clientX ?? nameBox.right;
        const score = clientX === undefined ? null : row.querySelector(".age-reduction")?.getBoundingClientRect();
        // Leave the pointer's column clear to scan vertically in either direction.
        const viewportWidth = document.documentElement.clientWidth;
        const roomRight = viewportWidth - x - 24;
        const roomLeft = x - 24;
        const topEdge = Math.max(window.visualViewport?.offsetTop ?? 0, window.lwcPageHeaderInset?.(row) ?? 0) + 8;
        const bottomEdge = (window.lwcPopupBottom?.(row) ?? window.innerHeight) - 8;
        if (rowBox.bottom <= topEdge || rowBox.top >= bottomEdge) { hidePeek(); return; }
        // The full-height measurement can clamp the reader's position before
        // we know how much room remains on the chosen side of the row.
        const scrollTop = peek.scrollTop;
        peek.classList.remove("is-compact");
        peek.style.maxHeight = `${Math.max(0, bottomEdge - topEdge)}px`;
        peek.style.maxWidth = "";
        const preferred = peek.offsetWidth;
        let right = roomRight >= preferred || (roomLeft < preferred && roomRight >= roomLeft);
        let room = clientX === undefined ? viewportWidth - 24 : right ? roomRight : roomLeft;
        // Leave the scores and their heading visible. Use the gap beside the name
        // if we can do so without narrowing the card by more than 30%.
        let edge = x;
        const readable = preferred * .7;
        if (score && x >= score.left && x <= score.right && score.left - 24 >= readable) {
            right = false;
            const label = table.tHead?.querySelector("#leaderboardMetricHeader")?.getBoundingClientRect();
            edge = Math.max(readable + 24, Math.min(label?.left || score.left, score.left));
            const gap = edge - nameBox.right - 24;
            room = gap >= readable ? gap : edge - 24;
        }
        if (room < preferred) peek.style.maxWidth = `${Math.max(0, room)}px`;
        const width = peek.offsetWidth;
        const left = Math.max(12, Math.min(viewportWidth - width - 12, right ? x + 12 : edge - 12 - width));
        let height = peek.offsetHeight;
        const stickyTop = parseFloat(getComputedStyle(main).getPropertyValue("--site-sticky-height")) || 52;
        const above = rowBox.top - 8 - topEdge;
        const below = bottomEdge - rowBox.bottom - 8;
        let placeBelow = rowBox.top - height - 8 <= stickyTop + (table.tHead?.getBoundingClientRect().height ?? 0);
        if (clientX === undefined && left < nameBox.right && left + width > nameBox.left) {
            // A wide preview can span the whole screen at large text sizes.
            // Fit it to one side of the current row so its name stays visible.
            placeBelow = height > above && below >= above;
            const space = Math.max(above, below);
            if (space >= 96 && height > space) {
                peek.classList.add("is-compact");
                peek.style.maxHeight = space + "px";
                height = peek.offsetHeight;
            } else if (space < 96 && row.querySelector(".athlete-name:focus-visible")) {
                hidePeek();
                return;
            }
        }
        const top = placeBelow ? rowBox.bottom + 8 : rowBox.top - height - 8;
        if (scrollTop) peek.scrollTop = scrollTop;
        peekRegion.classList.toggle("to-right", right);
        peekRegion.classList.toggle("below", placeBelow);
        peekRegion.style.setProperty("--peek-bridge", `${x - edge + 8}px`);
        peekRegion.style.left = left + "px";
        peekRegion.style.top = Math.max(topEdge, Math.min(bottomEdge - height, top)) + "px";
    }

    function cancelPeekTimer(): void {
        window.clearTimeout(peekTimer);
        pendingPeekRow = null;
    }

    function rememberPeekScroll(): void {
        peekScrollX = window.scrollX;
        peekScrollY = window.scrollY;
    }

    function closeCard(): void {
        if (!peekRow) return;
        const link = peekRow.querySelector<HTMLAnchorElement>(".athlete-name");
        if (peek.contains(document.activeElement) && link?.isConnected) link.focus({ preventScroll: true });
        link?.removeAttribute("aria-details");
        peekRow = null;
        openedByTouch = false;
        peek.classList.remove("is-open");
        peek.hidden = true;
        peek.replaceChildren();
    }

    function hidePeek(): void {
        cancelPeekTimer();
        closeCard();
    }

    function rowAvailable(row: HTMLTableRowElement): boolean {
        return row.parentElement?.parentElement === table && !row.parentElement.hasAttribute("data-search-paused")
            && !row.hidden && row.getAttribute("aria-hidden") !== "true" && row.style.display !== "none";
    }

    function checkRows(): void {
        if (pendingPeekRow && !rowAvailable(pendingPeekRow)) cancelPeekTimer();
        if (peekRow && !rowAvailable(peekRow)) closeCard();
    }

    function showPeek(row: HTMLTableRowElement, source: "mouse" | "touch" | "keyboard"): void {
        const clientX = source === "mouse" ? pointerX : undefined;
        cancelPeekTimer();
        if (!rowAvailable(row) || (clientX !== undefined && !row.matches(":hover")) || !fillPeek(row)) {
            hidePeek();
            return;
        }
        peekRow?.querySelector(".athlete-name")?.removeAttribute("aria-details");
        peek.hidden = false;
        if (peekRow !== row) peek.scrollTop = 0;
        peek.classList.add("is-open");
        peekRow = row;
        openedByTouch = source === "touch";
        rememberPeekScroll();
        row.querySelector(".athlete-name")?.setAttribute("aria-details", peek.id);
        placePeek(row, clientX);
        if (clientX !== undefined) row.querySelector("img.portrait")?.dispatchEvent(new Event("lwc:portrait-preview"));
    }

    // Scrolling can send pointerover to a new row under a stationary mouse.
    // Only a mouse move should start a dwell and put a card beside its path.
    table.addEventListener("pointermove", event => {
        if (!finePointer.matches || event.pointerType !== "mouse" || !(event.target instanceof Element)) return;
        if (window.LwcPointer?.isStationary(event)) return;
        // A held button is a drag selecting the rows: no card over them.
        if (event.buttons) {
            cancelPeekTimer();
            return;
        }
        const row = event.target.closest<HTMLTableRowElement>(rowSelector);
        // Badges and contact links own their own tooltips. The spaces between them belong to the row.
        if (!row || !rowAvailable(row) || event.target.closest(".badge-class, button, .media-contact-handle, a:not(.athlete-name, .athlete-profile-link)")) {
            hidePeek();
            return;
        }
        pointerX = event.clientX;
        if (row === pendingPeekRow) return;
        cancelPeekTimer();
        if (row === peekRow) return;
        pendingPeekRow = row;
        rememberPeekScroll();
        peekTimer = window.setTimeout(() => {
            pendingPeekRow = null;
            showPeek(row, "mouse");
        }, peek.hidden ? 420 : 160);
    }, { passive: true });
    function schedulePeekDismiss(event: PointerEvent): void {
        if (event.pointerType !== "mouse") return;
        cancelPeekTimer();
        peekTimer = window.setTimeout(() => {
            if (!peekRegion.matches(":hover, :focus-within") && !peekRow?.querySelector(".athlete-name:focus-visible")) hidePeek();
        }, 160);
    }
    table.addEventListener("pointerleave", schedulePeekDismiss);
    peekRegion.addEventListener("pointerenter", cancelPeekTimer);
    peekRegion.addEventListener("pointerleave", schedulePeekDismiss);
    // A tap can inspect the rank, score or selected values. The name, portrait and
    // remaining row area retain their usual one-tap profile action.
    const previewCells = ".rank-td, .age-reduction-td, .leaderboard-order-value";
    // The row's name link is stretched over the whole row, so a finger on the
    // result lands on that link. Find the cell under the finger instead.
    function previewCellAt(event: PointerEvent): Element | null {
        if (!(event.target instanceof Element)) return null;
        const link = event.target.closest("a, button");
        if (!link) return event.target.closest(previewCells);
        const row = link.matches("a.athlete-name") ? link.closest(rowSelector) : null;
        if (!row || Array.from(link.getClientRects()).some(box => event.clientX >= box.left && event.clientX <= box.right
            && event.clientY >= box.top && event.clientY <= box.bottom)) return null;
        return document.elementsFromPoint(event.clientX, event.clientY)
            .find(element => element.matches(previewCells) && row.contains(element)) ?? null;
    }
    let touchRelease: Element | null = null;
    let pressedOpenRow = false;
    table.addEventListener("pointerup", event => {
        // WebKit can label the click following a finger release as a mouse
        // click. Only match that release within its original cell.
        touchRelease = event.pointerType === "touch" && event.isPrimary ? previewCellAt(event) : null;
    }, true);
    // Avoid focusing the link on a tap that inspects the row. That keeps
    // the preview open if the board renders again after the tap.
    table.addEventListener("mousedown", event => {
        if (touchRelease && event.target instanceof Element && event.target.closest("a.athlete-name")
            && touchRelease.closest(rowSelector)?.contains(event.target)) event.preventDefault();
    }, true);
    table.addEventListener("click", event => {
        const released = touchRelease;
        const dismiss = pressedOpenRow;
        touchRelease = null;
        pressedOpenRow = false;
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey
            || !(event.target instanceof Element)) return;
        const input = event instanceof PointerEvent && event.pointerType
            ? event.pointerType : document.documentElement.dataset["lwcInput"];
        if (input !== "touch" && !(released && input === "mouse" && event.detail > 0)) return;
        // Use the finger's release point even if the viewport moves before
        // click. Never hit-test a keyboard activation or a mouse click.
        const control = event.target.closest("a, button");
        const cell = control ? (control.matches("a.athlete-name") ? released : null) : event.target.closest(previewCells);
        const row = cell?.closest<HTMLTableRowElement>(rowSelector);
        if (!row?.contains(event.target) || (input === "mouse" && cell !== released)) return;
        event.preventDefault();
        event.stopPropagation();
        if (!dismiss) showPeek(row, "touch");
    }, true);
    // Restoring focus after a profile or unfolding ranks should leave the
    // board readable. Normal Tab navigation still shows previews.
    const profile = document.getElementById("detailsModal");
    let returningToBoard = false;
    profile?.addEventListener("athlete-dialog-closing", () => { returningToBoard = true; });
    profile?.addEventListener("athlete-dialog-closed", () => { returningToBoard = false; });
    table.addEventListener("focusin", event => {
        if (event.relatedTarget instanceof Element && event.relatedTarget.closest(".leaderboard-fold[hidden]")) return;
        if (returningToBoard || !(event.target instanceof Element) || !event.target.matches(".athlete-name:focus-visible")
            || document.documentElement.dataset["lwcInput"] === "touch") return;
        const name = event.target;
        const row = name.closest<HTMLTableRowElement>(rowSelector);
        if (!row || row === peekRow) return;
        // Arrow navigation focuses the name before scrolling it clear of
        // the pinned headings. A card placed before that scroll can cover
        // the new link until the browser delivers the scroll event.
        const { scrollX, scrollY } = window;
        queueMicrotask(() => {
            if (document.activeElement === name && window.scrollX === scrollX && window.scrollY === scrollY) {
                showPeek(row, "keyboard");
            }
        });
    });
    table.addEventListener("focusout", event => { if (!peekRegion.contains(event.relatedTarget as Node | null)) hidePeek(); });
    peekRegion.addEventListener("focusout", event => {
        if (!refreshing && !peekRegion.contains(event.relatedTarget as Node | null) && event.relatedTarget !== peekRow?.querySelector(".athlete-name")) hidePeek();
    });
    document.addEventListener("pointerdown", event => {
        touchRelease = null;
        // The press dismisses the card. Tapping a result in the same row
        // should leave it closed when the matching click arrives.
        pressedOpenRow = event.pointerType === "touch" && openedByTouch && !!peekRow?.contains(event.target as Node);
        if (!peekRegion.contains(event.target as Node | null)) hidePeek();
    }, true);
    function refitTouchPeek(): void {
        if (!peekRow && !pendingPeekRow) return;
        if (peekRow && openedByTouch) placePeek(peekRow, placedAtX);
        else hidePeek();
    }
    window.addEventListener("resize", refitTouchPeek);
    window.visualViewport?.addEventListener("resize", refitTouchPeek);
    window.visualViewport?.addEventListener("scroll", refitTouchPeek);
    window.addEventListener("lwc:sticky-header-change", () => { if (peekRow) placePeek(peekRow, placedAtX); });
    window.addEventListener("pagehide", hidePeek);
    window.matchMedia(finePointer.media).addEventListener("change", hidePeek);
    document.addEventListener("lwc:standings-ready", event => {
        if ((event as CustomEvent<{ selectionChanged: boolean }>).detail?.selectionChanged) { hidePeek(); return; }
        // A pull refresh replaces the rows. Keep a touch preview attached to
        // the same athlete, even when someone else now occupies that rank.
        if (peekRow && !peekRow.isConnected && openedByTouch) {
            const name = peekRow.dataset["athleteName"];
            const replacement = name && table.querySelector<HTMLTableRowElement>(`tr[data-athlete-name="${CSS.escape(name)}"]`);
            if (replacement) showPeek(replacement, "touch");
            else hidePeek();
            return;
        }
        checkRows();
        if (peekRow) {
            if (!fillPeek(peekRow)) { closeCard(); return; }
            peekRow.querySelector(".athlete-name")?.setAttribute("aria-details", peek.id);
        }
    });
    // Hydration may insert, remove or move siblings while this athlete is still under the pointer.
    new MutationObserver(checkRows).observe(body, { childList: true });
    if (typeof ResizeObserver === "function") {
        new ResizeObserver(() => {
            // Other rows can finish laying out during a dwell or while the card is being read.
            if (!peekRow || pendingPeekRow) return;
            if (!peekRow.getClientRects().length) { hidePeek(); return; }
            if (peekRegion.matches(":hover, :focus-within")) return;
            if (peekRow.matches(":focus-within") || openedByTouch) placePeek(peekRow);
            else if (peekRow.matches(":hover")) placePeek(peekRow, pointerX);
            else hidePeek();
        }).observe(table);
    }
    window.addEventListener("scroll", () => {
        // A queued scroll event can arrive after the pointer entered at the new position.
        if ((peekRow || pendingPeekRow) && (window.scrollX !== peekScrollX || window.scrollY !== peekScrollY)) hidePeek();
    }, { passive: true });
    document.addEventListener("keydown", event => {
        if (event.defaultPrevented) return;
        const rowLink = peekRow?.querySelector<HTMLAnchorElement>("a.athlete-name");
        const active = document.activeElement;
        if (event.key === "Escape") {
            if (peekRegion.contains(active)) rowLink?.focus({ preventScroll: true });
            hidePeek();
        } else if (rowLink && event.key === "Tab" && !event.altKey && !event.ctrlKey && !event.metaKey) {
            // The floating card lives outside the table. Read its controls in
            // sequence after the row name, then resume the row's native tab order.
            const controls = peek.querySelectorAll<HTMLElement>("a[href], button");
            const first = controls[0];
            if (active === rowLink && !event.shiftKey && first) {
                event.preventDefault();
                first.focus({ preventScroll: true });
            } else if ((event.shiftKey && active === first) || (!event.shiftKey && active === controls[controls.length - 1])) {
                if (event.shiftKey) event.preventDefault();
                rowLink.focus({ preventScroll: true });
            }
        }
    });
}

(() => {
    const main = document.querySelector<HTMLElement>("main.homepage-main, main[data-leaderboard-page='full']");
    const table = main?.querySelector<HTMLTableElement>("#athleteLeaderboard > table");
    const body = table?.tBodies[0];
    if (main && table && body) initializeLeaderboardRowPreview(main, table, body);
})();
