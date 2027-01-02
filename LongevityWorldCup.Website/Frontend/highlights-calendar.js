// One square per local day. Weeks read across the title card or down the desktop rail.
(() => {
    const calendar = document.querySelector('.event-pulse');
    const grid = calendar.querySelector('.event-pulse-grid');
    const slot = calendar.parentElement;
    const rail = document.querySelector('.event-pulse-rail');
    const page = calendar.closest('main');
    const wide = matchMedia('(min-width: 1280px)');
    const dateFormat = options => new Intl.DateTimeFormat(undefined, { ...options, calendar: 'gregory', timeZone: 'UTC' });
    const formatter = dateFormat({ dateStyle: 'full' });
    const dayLabel = dateFormat({ weekday: 'short', month: 'short', day: 'numeric' });
    const dayNumberLabel = new Intl.NumberFormat();
    const monthLabel = dateFormat({ month: 'short' });
    const railLabel = dateFormat({ month: 'long' });
    const railYearLabel = dateFormat({ month: 'long', year: 'numeric' });
    const yearNumber = new Intl.NumberFormat(undefined, { useGrouping: false });
    const years = document.createElement('div');
    years.className = 'event-pulse-years';
    calendar.appendChild(years);

    let entries = new Map();
    const blocks = new Map();
    // One strip of weeks runs through every year with Highlights, as the feed does.
    const weekAt = new Map();
    let order = [];
    let stripFirst = null;
    let stripLast = null;
    let stripYears = '';
    let todayCell = null;
    let litFrame = 0;
    // A strip left at its newest end, today, stays there as it resizes.
    let atNewest = true;
    // The lit year: the one the strip is showing.
    let shown = null;
    let currentCell = null;
    let readingInFeed = false;
    let tabStop = null;
    let revealRow;
    let jump = 0;

    // Deep in the feed the title card is far away. Below the rail's width the
    // pinned month band unfolds the same calendar under itself instead.
    const drop = document.createElement('div');
    drop.className = 'event-pulse-drop';
    drop.id = 'eventPulseDrop';
    drop.hidden = true;
    page.appendChild(drop);
    let dropBand = null;
    let dropWidth = window.innerWidth;
    let leavingRail = false;
    let folding = null;
    let dropTurn = 0;

    // Civil dates already belong to the feed's local timezone. UTC arithmetic
    // keeps their weekday and spacing independent of daylight-saving changes.
    const dayMs = 86400000;
    function dayNumber(key) {
        const [year, month, day] = key.split('-').map(Number);
        const date = new Date(0);
        date.setUTCFullYear(year, month - 1, day);
        return date.getTime() / dayMs;
    }
    const monday = day => day - ((day + 3) % 7 + 7) % 7;
    const yearOf = day => new Date(day * dayMs).getUTCFullYear();
    const yearStart = year => dayNumber(year + '-1-1');
    function today() {
        const now = new Date();
        return dayNumber([now.getFullYear(), now.getMonth() + 1, now.getDate()].join('-'));
    }

    function makeCell(day, active = false) {
        const cell = document.createElement(active ? 'button' : 'span');
        cell.className = 'event-pulse-cell';
        if (active) {
            cell.type = 'button';
            cell.tabIndex = -1;
        } else cell.setAttribute('aria-hidden', 'true');
        if (day === null) cell.classList.add('is-outside');
        else {
            const date = new Date(day * dayMs);
            cell.classList.toggle('is-month-start', date.getUTCDate() === 1);
            cell.classList.toggle('is-month-week', date.getUTCDate() <= 7);
            cell.classList.toggle('is-year-week', date.getUTCDate() <= 7 && date.getUTCMonth() === 0);
        }
        return cell;
    }

    function yearBlock(year) {
        if (blocks.has(year)) return blocks.get(year);
        const element = document.createElement('div');
        element.className = 'event-pulse-year';
        element.dataset.year = year;
        // The rail reads down from the newest year.
        element.style.setProperty('--pulse-order', -year);
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'event-pulse-year-button';
        button.dataset.year = year;
        button.textContent = yearNumber.format(year);
        button.setAttribute('aria-pressed', 'false');
        button.addEventListener('click', () => {
            button.focus({ preventScroll: true });
            openYear(block, true);
        });
        const block = { year, start: yearStart(year), element, button, weeks: new Map() };
        const later = [...years.children].find(b => Number(b.dataset.year) > year);
        years.insertBefore(button, later || null);
        grid.insertBefore(element, later ? blocks.get(Number(later.dataset.year)).element : null);
        blocks.set(year, block);
        return block;
    }

    // While the whole strip is a few weeks of one year, there is room for
    // dates beside the squares. Keep all seven cells per week for focus,
    // navigation and the rail.
    function labelShortYear(block) {
        const weeks = block.weeks.size;
        const month = day => new Date(day * dayMs).getUTCMonth();
        if (blocks.size > 1 || weeks > 5 || (weeks > 1 && month(block.from) !== month(block.to))) {
            delete block.element.dataset.dated;
            return;
        }
        const heading = weeks === 1 ? '' : railLabel.format(block.from * dayMs);
        const changed = block.element.dataset.dated !== heading;
        if (changed) block.element.dataset.dated = heading;
        for (let day = block.from; day <= block.to; day++) {
            const start = monday(day);
            const cell = block.weeks.get(start).children[day - start];
            if (!changed && cell.dataset.label) continue;
            const date = new Date(day * dayMs);
            cell.dataset.label = weeks === 1 ? dayLabel.format(date) : dayNumberLabel.format(date.getUTCDate());
        }
    }

    // The card reads across, the rail down from the most recent week.
    // Label a month at the leading edge of its run in each orientation.
    // A year begins where its January does, so January carries the year.
    function labelMonths() {
        const months = [];
        for (const start of order) {
            const week = weekAt.get(start);
            const end = new Date(Math.min(start + 6, stripLast) * dayMs);
            let run = months.at(-1);
            if (!run || run.date.getUTCMonth() !== end.getUTCMonth() || run.date.getUTCFullYear() !== end.getUTCFullYear()) {
                const january = end.getUTCMonth() === 0;
                run = { date: end, name: january ? yearNumber.format(end.getUTCFullYear()) : monthLabel.format(end), january, first: week, count: 0 };
                months.push(run);
            }
            run.last = week;
            run.count++;
            delete week.dataset.month;
            delete week.dataset.latest;
            delete week.dataset.compact;
            delete week.dataset.edge;
        }
        if (!months.length) return;
        for (const { date, january, last } of months) last.dataset.latest = (january ? railYearLabel : railLabel).format(date);
        weekAt.get(order.at(-1)).dataset.edge = 'end';
        if (order.length > 1) weekAt.get(order.at(-2)).dataset.edge = 'near';

        // Omit a short opening fragment. The newest month can borrow
        // space from its neighbour by aligning to the right.
        if (months.length > 1 && (months[0].count < 3 || order.length < 5)) months.shift();
        const latest = months.at(-1);
        const previous = months.at(-2);
        if (latest.count < 3) {
            if (previous) latest.count = previous.count = (previous.count + latest.count) / 2;
            else latest.count = order.length;
        }
        // Narrow weeks can fit month numbers even in locales with long abbreviations.
        // Use the same scale along the whole row.
        const compact = months.some(({ name, count }) => count < 3.5 && name.length > 4);
        for (const { date, name, january, first, count } of months) {
            first.dataset.month = name;
            if (compact) first.dataset.compact = january ? name : dayNumberLabel.format(date.getUTCMonth() + 1);
            first.style.setProperty('--pulse-month-weeks', count);
        }
    }

    // A day is on the strip from the first Highlight to today, in a year with
    // Highlights. A week belongs to the year of its latest day on the strip,
    // so 31 December and 1 January share one column.
    const onStrip = day => day >= stripFirst && day <= stripLast && blocks.has(yearOf(day));
    function ownerOf(start) {
        for (let day = Math.min(start + 6, stripLast); day >= start; day--) if (onStrip(day)) return yearOf(day);
        return null;
    }

    // Midnight and backfills change the ends of the strip. Keep the other
    // weeks, and any focused day in them, attached.
    function layoutStrip(first, last) {
        const years = [...blocks.keys()].sort((a, b) => a - b).join();
        if (first === stripFirst && last === stripLast && years === stripYears) return;
        stripFirst = first;
        stripLast = last;
        stripYears = years;
        const owners = new Map();
        for (const block of blocks.values()) {
            block.from = Math.max(block.start, first);
            block.to = Math.min(yearStart(block.year + 1) - 1, last);
            for (let start = monday(block.from); start <= block.to; start += 7) {
                const owner = ownerOf(start);
                if (owner !== null) owners.set(start, owner);
            }
        }
        for (const block of blocks.values()) {
            for (const [start, week] of block.weeks) {
                if (owners.get(start) === block.year) continue;
                block.weeks.delete(start);
                // At New Year the shared week moves to the new year with its days.
                if (owners.has(start)) continue;
                week.remove();
                if (weekAt.get(start) === week) weekAt.delete(start);
            }
        }
        order = [...owners.keys()].sort((a, b) => a - b);
        const previous = new Map();
        for (const start of order) {
            const block = blocks.get(owners.get(start));
            let week = block.weeks.get(start);
            if (!week) {
                week = weekAt.get(start);
                if (!week) {
                    week = document.createElement('div');
                    week.className = 'event-pulse-week';
                    weekAt.set(start, week);
                }
                block.weeks.set(start, week);
                const before = previous.get(block);
                block.element.insertBefore(week, before ? before.nextElementSibling : block.element.firstElementChild);
            }
            previous.set(block, week);
            for (let i = 0; i < 7; i++) {
                const day = start + i;
                const outside = !onStrip(day);
                const cell = week.children[i];
                if (cell && cell.classList.contains('is-outside') === outside) continue;
                const replacement = makeCell(outside ? null : day);
                if (cell) cell.replaceWith(replacement);
                else week.appendChild(replacement);
            }
        }
        labelMonths();
        // Years before the newest two render only when they come into view.
        // Their size is exact, so the strip never shifts as they appear.
        const near = [...blocks.keys()].sort((a, b) => b - a)[1];
        for (const block of blocks.values()) {
            block.element.toggleAttribute('data-far', block.year < near);
            block.element.style.setProperty('--pulse-weeks', block.weeks.size);
            block.element.style.setProperty('--pulse-labels', [...block.weeks.values()].filter(week => week.dataset.latest).length);
        }
    }

    const cellOf = day => weekAt.get(monday(day))?.children[day - monday(day)] || null;

    function setTabStop(cell) {
        if (tabStop === cell) return;
        if (tabStop) tabStop.tabIndex = -1;
        tabStop = cell;
        if (cell) cell.tabIndex = 0;
    }

    // A far year contains its layout, so its weeks measure from the year.
    // Add the steps up to the grid.
    function offsetIn(element, vertical) {
        let offset = 0;
        for (let step = element; step && step !== grid; step = step.offsetParent) offset += vertical ? step.offsetTop : step.offsetLeft;
        return offset;
    }

    // Scroll the week inside its grid without moving the reader's page.
    function bringIntoView(cell) {
        const week = cell?.parentElement;
        if (!week?.classList.contains('event-pulse-week') || !grid.contains(week)) return;
        const vertical = wide.matches;
        const view = vertical ? grid.clientHeight : grid.clientWidth;
        // In a short rail the month label and the day may not fit together.
        const dayOnly = vertical && week.offsetHeight + 6 > view;
        const start = offsetIn(week, vertical) + (vertical && dayOnly ? cell.offsetTop : 0);
        const size = vertical ? (dayOnly ? cell.offsetHeight : week.offsetHeight) : week.offsetWidth;
        const scroll = vertical ? grid.scrollTop : grid.scrollLeft;
        const end = start + size + 3;
        const next = start - 3 < scroll ? Math.max(0, start - 3) : end > scroll + view ? end - view : scroll;
        if (next !== scroll) {
            if (vertical) grid.scrollTop = next;
            else grid.scrollLeft = next;
        }
    }

    function keepPlace() {
        if (!atNewest || calendar.contains(document.activeElement)) bringIntoView(tabStop);
        else if (wide.matches) grid.scrollTop = 0;
        else grid.scrollLeft = grid.scrollWidth;
    }

    function placeCalendar() {
        const parent = wide.matches ? rail : dropBand ? drop : slot;
        if (calendar.parentElement === parent) return;
        const focus = calendar.contains(document.activeElement) ? document.activeElement : null;
        // The title card keeps its height while the calendar is out, so the page never shifts.
        if (calendar.parentElement === slot && parent === drop) slot.style.minHeight = `${slot.offsetHeight}px`;
        if (parent !== drop) slot.style.removeProperty('min-height');
        // The rail grows with the year. Keep its year buttons at the top,
        // in visual and keyboard order, even with only one week of dates.
        if (parent === rail) calendar.prepend(years);
        else if (calendar.parentElement === rail) {
            calendar.append(years);
            grid.style.removeProperty('max-height');
        }
        parent.appendChild(calendar);
        fitRail();
        focus?.focus({ preventScroll: true });
        if (parent !== drop) keepPlace();
    }
    placeCalendar();
    wide.addEventListener('change', () => {
        // Let the title take its normal height before the feed picks its pinned month.
        leavingRail = !wide.matches && calendar.contains(document.activeElement);
        if (wide.matches) closeDrop();
        placeCalendar();
    });
    if (typeof ResizeObserver === 'function') {
        new ResizeObserver(keepPlace).observe(grid);
    }

    // A focus-induced page scroll is part of choosing a day. Resume following
    // after a pointer user actually starts reading outside the picker.
    function resumeReading(event) {
        const focus = document.activeElement;
        if (calendar.contains(focus) && !calendar.contains(event.target) && !focus.matches(':focus-visible')) {
            focus.blur();
            readingInFeed = null;
        }
    }
    page.addEventListener('wheel', resumeReading, { passive: true });
    page.addEventListener('pointerdown', resumeReading, { passive: true });

    // Every year stays on the strip. The lit button says which one is in view.
    function show(block) {
        if (shown === block) return false;
        shown?.button.setAttribute('aria-pressed', 'false');
        shown = block;
        block.button.setAttribute('aria-pressed', 'true');
        return true;
    }

    // Positions along the strip grow from the oldest year to the newest:
    // rightwards across the card, upwards on the rail.
    function spanOf(element) {
        return wide.matches ? [-(element.offsetTop + element.offsetHeight), -element.offsetTop]
            : [element.offsetLeft, element.offsetLeft + element.offsetWidth];
    }
    function viewOfStrip() {
        const vertical = wide.matches;
        const size = vertical ? grid.clientHeight : grid.clientWidth;
        const scroll = vertical ? grid.scrollTop : grid.scrollLeft;
        return vertical ? [-(scroll + size), -scroll] : [scroll, scroll + size];
    }

    // Swiping or scrolling the strip carries the lit year along. It stays on
    // the chosen year while any of that year is in view, so New Year never flickers.
    function followView() {
        litFrame = 0;
        if (!order.length || calendar.hidden || calendar.contains(document.activeElement) && document.activeElement !== grid) return;
        // Whole years are measured, never their weeks, so years out of view stay unrendered.
        const [from, to] = viewOfStrip();
        const middle = (from + to) / 2;
        let nearest = null, distance = Infinity;
        for (const block of blocks.values()) {
            if (!block.weeks.size) continue;
            const [start, end] = spanOf(block.element);
            if (block === shown && end > from + 1 && start < to - 1) return;
            const away = middle < start ? start - middle : middle > end ? middle - end : 0;
            if (away < distance) {
                nearest = block;
                distance = away;
            }
        }
        if (nearest) show(nearest);
    }
    grid.addEventListener('scroll', () => {
        atNewest = wide.matches ? grid.scrollTop <= 2 : grid.scrollWidth - grid.clientWidth - grid.scrollLeft <= 2;
        litFrame ||= requestAnimationFrame(followView);
    }, { passive: true });

    // A year button goes to where that year meets the view: an older year
    // by its December, a newer one by its January. The strip jumps there
    // at once; only the chosen year's edge is revealed.
    function openYear(block, animate = false) {
        const before = shown;
        if (!show(block)) return;
        const current = block.year === yearOf(today());
        const older = before ? block.year < before.year : !current;
        const entry = (current && !before ? block.latest : older ? block.latest : block.earliest)
            || (current ? [...entries.values()].at(0) : null);
        setTabStop(entry?.cell || null);
        const vertical = wide.matches;
        const edge = cellOf(older ? block.to : block.from)?.parentElement;
        const scroll = vertical ? grid.scrollTop : grid.scrollLeft;
        if (!before) {
            if (vertical) grid.scrollTop = 0;
            else grid.scrollLeft = grid.scrollWidth;
        } else if (edge) {
            // The newer end of the card is on the right, of the rail at the top.
            const start = offsetIn(edge, vertical);
            const size = vertical ? edge.offsetHeight : edge.offsetWidth;
            const view = vertical ? grid.clientHeight : grid.clientWidth;
            // Across the card, keep one more week of the newer year so its label fits.
            const next = vertical ? (older ? start - 3 : start + size + 3 - view) : (older ? start + 2 * size + 3 - view : start - 3);
            if (vertical) grid.scrollTop = next;
            else grid.scrollLeft = next;
        }
        // A single Highlight in a quiet year should be within reach when chosen.
        if (animate && entry) bringIntoView(entry.cell);
        const moved = Math.abs((vertical ? grid.scrollTop : grid.scrollLeft) - scroll);
        if (animate && moved > (vertical ? grid.clientHeight : grid.clientWidth) && grid.animate &&
            !matchMedia('(prefers-reduced-motion: reduce)').matches) {
            // Reveal from the side where the chosen year meets what was in view.
            const from = vertical ? (older ? 'inset(0 0 100% 0)' : 'inset(100% 0 0 0)') : (older ? 'inset(0 0 0 100%)' : 'inset(0 100% 0 0)');
            grid.animate([{ clipPath: from }, { clipPath: 'inset(0)' }], { duration: 320, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
    }

    // Keep the year controls and the selected day together as the
    // header or footer comes into view. Size just the scrollable weeks
    // so the rest of the calendar doesn't need restyling on every scroll.
    function fitRail() {
        if (!wide.matches || calendar.hidden) return;
        const { top, bottom } = rail.getBoundingClientRect();
        const start = Math.max(top, parseFloat(getComputedStyle(calendar).top));
        const frame = calendar.offsetHeight - grid.offsetHeight;
        const room = Math.floor(Math.min(bottom, innerHeight) - start) - frame;
        grid.style.maxHeight = `calc(${room}px - .75rem)`;
    }

    function setReadingDay(key, inFeed = true) {
        fitRail();
        const entry = entries.get(key);
        const cell = entry?.cell || null;
        if (cell === currentCell && inFeed === readingInFeed) return;
        readingInFeed = inFeed;
        // Focusing an offscreen square can scroll the page before its activation.
        const block = entry && blocks.get(entry.year);
        // At the top, keep the chosen year on the plain board. A dated card
        // has its own day to show, including when Back returns to an older year.
        if (block && !calendar.contains(document.activeElement) &&
            (inFeed || block === shown || page.querySelector('.shared-highlight-date[href]'))) {
            show(block);
            bringIntoView(cell);
            setTabStop(cell);
        }
        if (cell !== currentCell) {
            currentCell?.removeAttribute('aria-current');
            currentCell = cell;
            cell?.setAttribute('aria-current', 'date');
        }
    }

    function bandButton(band) {
        return band?.querySelector('.events-month-calendar') || null;
    }

    // The sheet hangs from the bottom edge of whichever band is pinned.
    function placeDrop(edge) {
        drop.style.setProperty('--drop-band-height', `${edge.height}px`);
        // Line up with the board's own border, which sits just outside the band.
        drop.style.setProperty('--drop-left', `${edge.left - 1}px`);
        drop.style.setProperty('--drop-width', `${edge.width + 2}px`);
    }

    function openDrop(band, fromKeyboard, edge = band.getBoundingClientRect()) {
        if (wide.matches || calendar.hidden || !band.isConnected) return;
        const keepFocus = calendar.contains(document.activeElement);
        dropWidth = window.innerWidth;
        dropTurn++;
        folding?.cancel();
        folding = null;
        if (dropBand && dropBand !== band) bandButton(dropBand)?.setAttribute('aria-expanded', 'false');
        dropBand = band;
        placeDrop(edge);
        bandButton(band)?.setAttribute('aria-expanded', 'true');
        drop.hidden = false;
        placeCalendar();
        const day = keepFocus ? tabStop : currentCell || tabStop;
        const entry = day && entries.get(day.dataset.day);
        if (entry && blocks.get(entry.year) !== shown) show(blocks.get(entry.year));
        setTabStop(day);
        bringIntoView(day);
        if (fromKeyboard) (day || shown?.button)?.focus({ preventScroll: true });
        if (!keepFocus && drop.animate && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
            drop.animate([{ clipPath: 'inset(0 0 100% 0)' }, { clipPath: 'inset(0 0 -40px 0)' }],
                { duration: 260, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
    }

    // A chosen day closes the sheet at once; the jump is the motion. Other
    // closings fold it back into the band.
    function closeDrop(fold = false) {
        if (!dropBand || (fold && folding)) return;
        // An immediate close (resize or navigation) supersedes any fold in progress.
        folding?.cancel();
        const band = dropBand;
        const button = bandButton(band);
        const turn = ++dropTurn;
        button?.setAttribute('aria-expanded', 'false');
        if (!wide.matches && calendar.contains(document.activeElement)) button?.focus({ preventScroll: true });
        const finish = () => {
            if (turn !== dropTurn) return;
            folding = null;
            dropBand = null;
            // On a move to the rail, carry the focused control out before hiding the sheet.
            placeCalendar();
            drop.hidden = true;
        };
        if (fold && band.isConnected && drop.animate && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
            const animation = drop.animate([{ clipPath: 'inset(0 0 -40px 0)' }, { clipPath: 'inset(0 0 100% 0)' }],
                { duration: 160, easing: 'cubic-bezier(0.4, 0, 1, 1)', fill: 'forwards' });
            folding = animation;
            animation.finished.then(() => { animation.cancel(); finish(); }, finish);
        } else finish();
    }

    // The next month takes the sheet over as it pins; with no band pinned the sheet goes home.
    function followBand(band, edge) {
        if (leavingRail) {
            leavingRail = false;
            if (band && calendar.contains(document.activeElement)) openDrop(band, false, edge);
            else revealCalendarFocus();
        }
        if (!dropBand || folding || band === dropBand) return;
        if (!band) {
            closeDrop();
            return;
        }
        const previous = bandButton(dropBand);
        previous?.setAttribute('aria-expanded', 'false');
        dropBand = band;
        bandButton(band)?.setAttribute('aria-expanded', 'true');
        placeDrop(edge);
        if (document.activeElement === previous) bandButton(band)?.focus({ preventScroll: true });
    }

    // Wait for a click. A pointer down on the feed may be the start of a swipe.
    document.addEventListener('click', e => {
        if (wide.matches || drop.contains(e.target)) return;
        const band = e.target.closest?.('tr.events-month-row.is-pinned');
        if (dropBand && !folding) closeDrop(true);
        else if (bandButton(band)) openDrop(band, e.detail === 0);
    }, true);
    document.addEventListener('keydown', e => {
        if (!dropBand || folding) return;
        const button = bandButton(dropBand);
        if (e.key === 'Tab') {
            if (e.target === button && !e.shiftKey) {
                e.preventDefault();
                (tabStop || shown?.button)?.focus({ preventScroll: true });
                return;
            }
            if (e.target === button || (e.shiftKey && e.target === (tabStop || years.firstElementChild)) ||
                (!e.shiftKey && e.target === years.lastElementChild)) {
                if (e.target !== button) e.preventDefault();
                closeDrop();
            }
            return;
        }
        if (e.key !== 'Escape') return;
        e.preventDefault();
        closeDrop(true);
        button?.focus({ preventScroll: true });
    });
    window.addEventListener('pagehide', () => closeDrop());
    window.addEventListener('popstate', () => closeDrop());
    // The week scrolls inside the grid, but a short viewport can also clip
    // the focused weekday or year inside the surrounding sheet.
    function revealCalendarFocus() {
        const active = document.activeElement;
        if (leavingRail || !calendar.contains(active)) return;
        if (dropBand) window.lwcKeepPanelFocusVisible?.(drop);
        else if ((calendar.parentElement === rail) === wide.matches) {
            active.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'instant' });
        }
    }
    calendar.addEventListener('focusin', revealCalendarFocus);
    // Phone toolbars resize the window while scrolling; only a new width moves the bands.
    window.addEventListener('resize', () => {
        // A wider grid can expose a day and then hide it again in one frame.
        if (tabStop === document.activeElement) bringIntoView(tabStop);
        if (window.innerWidth !== dropWidth) {
            dropWidth = window.innerWidth;
            if (dropBand && !wide.matches && calendar.contains(document.activeElement)) {
                placeDrop(dropBand.getBoundingClientRect());
            } else closeDrop();
        }
        revealCalendarFocus();
    });

    function showLoading() {
        closeDrop();
        calendar.hidden = true;
        slot.hidden = false;
        slot.setAttribute('data-waiting', '');
        rail.setAttribute('data-waiting', '');
    }

    function update(units, reveal) {
        jump++;
        revealRow = reveal;
        const last = today();
        let first = last, busiest = 0;
        const next = new Map(), spanned = new Set();
        for (const [row] of units) {
            const key = row.dataset.day;
            if (!key) continue;
            let entry = next.get(key);
            if (!entry) {
                const day = entries.get(key)?.day ?? dayNumber(key);
                if (day > last) continue;
                const year = yearOf(day);
                entry = { day, year, row, count: 0 };
                next.set(key, entry);
                spanned.add(year);
                first = Math.min(first, day);
            }
            // A crowd row still counts each of its highlights.
            busiest = Math.max(busiest, entry.count += row._crowdIds?.size || 1);
        }
        if (next.size) spanned.add(yearOf(last));
        const focus = calendar.contains(document.activeElement) ? document.activeElement : null;
        for (const [year, block] of blocks) {
            if (spanned.has(year)) continue;
            block.element.remove();
            block.button.remove();
            blocks.delete(year);
            if (shown === block) shown = null;
        }
        for (const year of spanned) {
            const block = yearBlock(year);
            block.earliest = block.latest = null;
        }
        layoutStrip(first, last);
        for (const [key, old] of entries) {
            if (!next.has(key) && old.cell.isConnected) old.cell.replaceWith(makeCell(old.day));
        }
        for (const [key, entry] of next) {
            const block = blocks.get(entry.year);
            const old = entries.get(key);
            let cell = old?.cell;
            if (!cell?.isConnected) {
                cell = makeCell(entry.day, true);
                cell.dataset.day = key;
                cell.dataset.date = dayNumberLabel.format(new Date(entry.day * dayMs).getUTCDate());
                cellOf(entry.day).replaceWith(cell);
            }
            entry.cell = cell;
            if (old?.count !== entry.count || old?.cell !== cell) {
                const date = formatter.format(new Date(entry.day * dayMs));
                cell.title = date + ' · ' + entry.count + (entry.count === 1 ? ' highlight' : ' highlights');
                cell.setAttribute('aria-label', cell.title);
            }
            const level = Math.round(18 + 82 * Math.log1p(entry.count) / Math.log1p(busiest)) + '%';
            if (old?.level !== level || old?.cell !== cell) {
                cell.style.setProperty('--pulse-level', level);
                // A date on a square takes whichever of ink and surface stands
                // out more. Dark squares turn to surface sooner in dark mode.
                cell.classList.toggle('is-deep', parseFloat(level) >= 51);
                cell.classList.toggle('is-deeper', parseFloat(level) >= 84);
            }
            entry.level = level;
            if (!block.earliest || entry.day < block.earliest.day) block.earliest = entry;
            if (!block.latest || entry.day > block.latest.day) block.latest = entry;
        }
        entries = next;
        for (const block of blocks.values()) labelShortYear(block);
        // Today is the last square on the strip and carries its date.
        const now = next.size ? cellOf(last) : null;
        if (todayCell !== now || (now && !now.classList.contains('is-today'))) {
            todayCell?.classList.remove('is-today');
            todayCell = now;
            if (now) {
                now.classList.add('is-today');
                now.dataset.date = dayNumberLabel.format(new Date(last * dayMs).getUTCDate());
            }
        }
        // The rail sets its years in even rows of up to four: five as three
        // and two, six as three and three.
        years.style.setProperty('--years-per-row', Math.ceil(blocks.size / Math.ceil(blocks.size / 4)));
        if (dropBand && (!dropBand.isConnected || !next.size)) closeDrop();
        calendar.toggleAttribute('hidden', !next.size);
        slot.toggleAttribute('hidden', !next.size);
        slot.removeAttribute('data-waiting');
        rail.removeAttribute('data-waiting');
        fitRail();
        if (!shown && next.size) openYear(blocks.get(yearOf(last)));
        if (!tabStop?.isConnected) setTabStop(shown?.latest?.cell || [...next.values()].at(0)?.cell || null);
        if (focus && document.activeElement !== focus) (focus.isConnected ? focus : tabStop || shown?.button)?.focus({ preventScroll: true });
    }

    function adjacentEntry(entry, direction, byWeek) {
        const start = monday(entry.day);
        // December and January share a week's column, so the days of New Year
        // are one step apart and the weeks on either side one column.
        const segment = item => monday(item.day);
        const origin = byWeek ? segment(entry) : entry.day;
        let target, best = Infinity, nearestWeekday = Infinity;
        for (const item of entries.values()) {
            const week = monday(item.day);
            if (!byWeek && week !== start) continue;
            const distance = direction * ((byWeek ? segment(item) : item.day) - origin);
            const weekday = Math.abs((item.day - week) - (entry.day - start));
            if (distance <= 0 || distance > best || (distance === best && weekday >= nearestWeekday)) continue;
            target = item;
            best = distance;
            nearestWeekday = weekday;
        }
        return target;
    }

    grid.addEventListener('focusin', e => setTabStop(e.target.closest('button')));
    grid.addEventListener('keydown', e => {
        const entry = entries.get(e.target.dataset.day);
        if (!entry) return;
        let target;
        if (e.key === 'Home') target = blocks.get(entry.year).earliest;
        else if (e.key === 'End') target = blocks.get(entry.year).latest;
        else if (['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(e.key)) {
            const horizontal = e.key === 'ArrowLeft' || e.key === 'ArrowRight';
            const forward = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : -1;
            const byWeek = wide.matches ? !horizontal : horizontal;
            target = adjacentEntry(entry, wide.matches && byWeek ? -forward : forward, byWeek);
        } else return;
        e.preventDefault();
        if (!target) return;
        show(blocks.get(target.year));
        bringIntoView(target.cell);
        target.cell.focus({ preventScroll: true });
    });
    grid.addEventListener('click', async e => {
        const entry = entries.get(e.target.closest('button')?.dataset.day);
        if (!entry) return;
        show(blocks.get(entry.year));
        if (e.isTrusted && document.activeElement !== entry.cell) entry.cell.focus({ preventScroll: true });
        const fromBand = !!dropBand;
        closeDrop();
        const request = ++jump;
        const ready = await revealRow(entry.row, () => request === jump);
        if (!ready || request !== jump || !entry.row.isConnected) return;
        if (fromBand) {
            const target = entry.row.querySelector('a[href], button:not([disabled])') || entry.row;
            if (target === entry.row) target.tabIndex = -1;
            target.focus({ preventScroll: true });
        }
        entry.row.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
    });

    window.highlightsCalendar = { update, setReadingDay, showLoading, followBand };
})();
