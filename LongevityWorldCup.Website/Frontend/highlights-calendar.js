// The Highlights calendar is a year, one square per day: weeks run left to right,
// weekdays top to bottom, and a square's shade is that day's number of Highlights.
// The current year opens first and ends today; earlier years are a button away.
(() => {
    const calendar = document.querySelector('.event-pulse');
    const grid = calendar.querySelector('.event-pulse-grid');
    const slot = calendar.parentElement;
    const formatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'full', calendar: 'gregory', timeZone: 'UTC' });
    const years = document.createElement('div');
    years.className = 'event-pulse-years';
    calendar.appendChild(years);
    let entries = new Map();
    const cells = new Map();
    const blocks = new Map();
    let shown = null;
    let currentCell = null;
    let tabStop = null;
    let revealRow;
    let jump = 0;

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
    const yearStart = year => dayNumber(`${year}-1-1`);
    const today = () => { const now = new Date(); return dayNumber(`${now.getFullYear()}-${now.getMonth() + 1}-${now.getDate()}`); };

    // A month begins where a stepped line passes: before its first week's days, and above its first day.
    function makeCell(day, active) {
        const cell = document.createElement(active ? 'button' : 'span');
        cell.className = 'event-pulse-cell';
        if (active) {
            cell.type = 'button';
            cell.tabIndex = -1;
        } else cell.setAttribute('aria-hidden', 'true');
        const date = new Date(day * dayMs).getUTCDate();
        cell.classList.toggle('is-month-start', date === 1);
        cell.classList.toggle('is-month-week', date <= 7);
        return cell;
    }

    // Days before the first Highlight and after today are no days of the calendar.
    function buildYear(year, first, last) {
        const from = Math.max(yearStart(year), first), to = Math.min(yearStart(year + 1) - 1, last);
        const signature = from + '/' + to;
        let block = blocks.get(year);
        if (block?.signature === signature) return;
        if (!block) {
            block = { element: document.createElement('div') };
            block.element.className = 'event-pulse-year';
            block.element.dataset.year = year;
            block.element.hidden = true;
            blocks.set(year, block);
        }
        block.signature = signature;
        const weeks = [];
        for (let start = monday(yearStart(year)); start <= to; start += 7) {
            const week = document.createElement('div');
            week.className = 'event-pulse-week';
            for (let day = start; day < start + 7; day++) {
                if (day < from || day > to) {
                    const outside = document.createElement('span');
                    outside.className = 'event-pulse-cell is-outside';
                    outside.setAttribute('aria-hidden', 'true');
                    week.appendChild(outside);
                    continue;
                }
                if (!cells.has(day)) cells.set(day, makeCell(day, false));
                week.appendChild(cells.get(day));
            }
            weeks.push(week);
        }
        block.element.replaceChildren(...weeks);
    }

    function setTabStop(cell) {
        if (tabStop === cell) return;
        if (tabStop) tabStop.tabIndex = -1;
        tabStop = cell;
        if (cell) cell.tabIndex = 0;
    }

    // Move only the calendar's own scrollport. The reader owns the page.
    function bringIntoView(cell) {
        const box = cell.closest('.event-pulse-week');
        if (!box) return;
        if (box.offsetLeft < grid.scrollLeft) grid.scrollLeft = box.offsetLeft;
        else if (box.offsetLeft + box.offsetWidth > grid.scrollLeft + grid.clientWidth)
            grid.scrollLeft = box.offsetLeft + box.offsetWidth - grid.clientWidth;
    }

    function show(year, { animate = false, end = year === yearOf(today()) } = {}) {
        if (!blocks.has(year)) return;
        const changed = shown !== year;
        shown = year;
        for (const [key, block] of blocks) block.element.hidden = key !== year;
        for (const button of years.children) button.setAttribute('aria-pressed', String(Number(button.dataset.year) === year));
        if (!changed) return;
        if (!calendar.contains(document.activeElement) || years.contains(document.activeElement)) {
            const inYear = [...entries.values()].filter(entry => yearOf(entry.day) === year);
            setTabStop((end ? inYear.at(0) : inYear.at(-1))?.cell || tabStop);
        }
        grid.scrollLeft = end ? grid.scrollWidth : 0;
        const element = blocks.get(year).element;
        if (animate && typeof element.animate === 'function' && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
            element.animate([{ clipPath: 'inset(0 100% 0 0)' }, { clipPath: 'inset(0)' }],
                { duration: 320, easing: 'cubic-bezier(0.2, 0, 0, 1)' });
        }
    }

    function setReadingDay(key) {
        const cell = entries.get(key)?.cell || null;
        if (cell === currentCell) return;
        currentCell?.removeAttribute('aria-current');
        currentCell = cell;
        if (!cell) return;
        cell.setAttribute('aria-current', 'date');
        if (calendar.contains(document.activeElement)) return;
        show(yearOf(entries.get(key).day));
        setTabStop(cell);
        bringIntoView(cell);
    }

    // A feed that loads again holds the year's place with its empty squares.
    function showLoading() {
        calendar.hidden = true;
        slot.hidden = false;
        slot.setAttribute('data-waiting', '');
    }

    function update(units, reveal) {
        jump++;
        revealRow = reveal;
        const next = new Map();
        let busiest = 0;
        for (const [row] of units) {
            const key = row.dataset.day;
            if (!key) continue;
            let entry = next.get(key);
            if (!entry) {
                const day = entries.get(key)?.day ?? dayNumber(key);
                entry = { day, row, count: 0 };
                next.set(key, entry);
            }
            busiest = Math.max(busiest, ++entry.count);
        }
        const focus = calendar.contains(document.activeElement) ? document.activeElement : null;
        const days = [...next.values()].map(entry => entry.day);
        const first = Math.min(...days), last = Math.max(today(), ...days);
        const spanned = new Set(next.size ? [yearOf(first), yearOf(last), ...days.map(yearOf)] : []);
        for (const [year, block] of blocks) {
            if (spanned.has(year)) continue;
            block.element.remove();
            blocks.delete(year);
        }
        for (const year of [...spanned].sort((a, b) => a - b)) buildYear(year, first, last);
        // Older years first, as the squares run.
        for (const year of [...blocks.keys()].sort((a, b) => a - b)) grid.appendChild(blocks.get(year).element);

        for (const [key, old] of entries) {
            if (next.has(key) || !old.cell) continue;
            const empty = makeCell(old.day, false);
            if (old.cell.isConnected) old.cell.replaceWith(empty);
            cells.set(old.day, empty);
        }
        for (const [key, entry] of next) {
            const old = entries.get(key);
            let cell = cells.get(entry.day);
            if (!cell?.matches('button')) {
                const button = makeCell(entry.day, true);
                button.dataset.day = key;
                cell?.replaceWith(button);
                cells.set(entry.day, button);
                cell = button;
            }
            entry.cell = cell;
            if (old?.count !== entry.count || old?.cell !== cell) {
                const date = formatter.format(new Date(entry.day * dayMs));
                const label = date + ' · ' + entry.count + (entry.count === 1 ? ' highlight' : ' highlights');
                cell.title = label;
                cell.setAttribute('aria-label', label);
            }
            const level = Math.round(18 + 82 * Math.log1p(entry.count) / Math.log1p(busiest)) + '%';
            if (old?.level !== level || old?.cell !== cell) cell.style.setProperty('--pulse-level', level);
            entry.level = level;
        }
        entries = next;

        const buttons = new Map([...years.children].map(button => [Number(button.dataset.year), button]));
        const listed = [...blocks.keys()].filter(year => year === yearOf(last) || days.some(day => yearOf(day) === year)).sort((a, b) => a - b);
        years.replaceChildren(...listed.map(year => {
            let button = buttons.get(year);
            if (!button) {
                button = document.createElement('button');
                button.type = 'button';
                button.className = 'event-pulse-year-button';
                button.dataset.year = year;
                button.textContent = String(year);
                button.addEventListener('click', () => show(year, { animate: true }));
            }
            return button;
        }));
        calendar.hidden = !next.size;
        slot.hidden = !next.size;
        slot.removeAttribute('data-waiting');
        if (focus?.isConnected && document.activeElement !== focus) focus.focus({ preventScroll: true });
        if (!next.size) return;
        if (shown === null || !blocks.has(shown)) show(yearOf(last));
        else show(shown);
        if (!tabStop?.isConnected) setTabStop(next.values().next().value?.cell || null);
    }

    grid.addEventListener('focusin', e => setTabStop(e.target.closest('button')));
    grid.addEventListener('keydown', e => {
        const entry = entries.get(e.target.dataset.day);
        if (!entry) return;
        const direction = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -1, ArrowDown: 1 }[e.key];
        let target;
        if (e.key === 'Home' || e.key === 'End') {
            const inYear = [...entries.values()].filter(x => yearOf(x.day) === yearOf(entry.day)).sort((a, b) => a.day - b.day);
            target = e.key === 'Home' ? inYear[0] : inYear.at(-1);
        } else if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            // Weeks: the nearest week with Highlights, on the nearest weekday, into the next year if need be.
            const days = [...entries.values()];
            const weeks = days.map(x => monday(x.day)).filter(w => direction * (w - monday(entry.day)) > 0);
            if (weeks.length) {
                const week = direction > 0 ? Math.min(...weeks) : Math.max(...weeks);
                const desired = week + entry.day - monday(entry.day);
                target = days.filter(x => monday(x.day) === week).sort((a, b) => Math.abs(a.day - desired) - Math.abs(b.day - desired))[0];
            }
        } else if (direction) {
            // Weekdays stay within their week.
            const step = direction > 0 ? 'nextElementSibling' : 'previousElementSibling';
            let cell = entry.cell[step];
            while (cell && !cell.matches('button')) cell = cell[step];
            target = entries.get(cell?.dataset.day);
        } else return;
        e.preventDefault();
        if (!target) return;
        show(yearOf(target.day));
        bringIntoView(target.cell);
        target.cell.focus();
    });
    grid.addEventListener('click', async e => {
        const entry = entries.get(e.target.closest('button')?.dataset.day);
        if (!entry) return;
        const request = ++jump;
        await revealRow(entry.row, () => request === jump);
        if (request !== jump || !entry.row.isConnected) return;
        entry.row.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
    });

    window.highlightsCalendar = { update, setReadingDay, showLoading };
})();
