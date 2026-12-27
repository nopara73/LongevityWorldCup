(() => {
    const script = document.currentScript;
    const list = script?.previousElementSibling;
    if (!list?.matches('.ro-milestones')) return;

    const guide = list.closest('.ro-guide');
    const standings = guide?.querySelector('[data-ro-standings]');
    // No-script pages go straight from the timeline to the actions. Measure the board only after revealing it.
    if (standings) standings.hidden = false;
    const defaultPortrait = script.dataset.defaultPortrait || '';
    const motionQuery = typeof window.matchMedia === 'function' ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
    const motionChanges = motionQuery && window.matchMedia(motionQuery.media);
    const moving = () => !motionQuery?.matches;

    // ---- Closing timeline: live states, meter progress and the ticking clock ----

    const items = [...list.children];
    // Date-only milestones include their entire UTC calendar day, independently
    // of the visitor's timezone. Keep the authored dates as the source of truth.
    const ends = items.map(item => Date.parse(item.querySelector('time')?.dateTime) + 864e5);
    const timelineValid = items.length && !ends.some((end, i) => !Number.isFinite(end) || (i > 0 && end <= ends[i - 1]));

    const labels = { past: 'Deadline passed.', next: 'Next deadline.', future: 'Upcoming deadline.' };
    let timer;
    let clockTimer;
    let clock;

    // The clock is a row of single characters so only the digits that change roll.
    const renderClock = (host, text) => {
        if (!clock || clock.parentElement !== host) {
            clock?.remove();
            clock = document.createElement('span');
            clock.className = 'ro-clock';
            clock.setAttribute('aria-hidden', 'true');
            // Clear the flip when it finishes so the next tick can start it without a layout read.
            const finishRoll = event => event.target.classList.remove('is-rolling');
            clock.addEventListener('animationend', finishRoll);
            clock.addEventListener('animationcancel', finishRoll);
            host.querySelector('time')?.after(clock);
        }
        const glyphs = clock.querySelectorAll('.ro-clock-part > span > span');
        if (glyphs.length !== text.replace(' ', '').length) {
            clock.replaceChildren(...text.split(' ').map(part => {
                const group = document.createElement('span');
                group.className = 'ro-clock-part';
                group.append(...[...part].map(char => {
                    const cell = document.createElement('span');
                    const glyph = document.createElement('span');
                    glyph.textContent = char;
                    cell.append(glyph);
                    if (!/\d/.test(char)) cell.className = 'is-sep';
                    return cell;
                }));
                return group;
            }));
            return;
        }
        [...text.replace(' ', '')].forEach((char, i) => {
            const glyph = glyphs[i];
            if (glyph.textContent === char) return;
            glyph.firstChild.data = char;
            if (moving()) glyph.classList.add('is-rolling');
        });
    };

    const pad = value => String(value).padStart(2, '0');
    const tick = () => {
        clearTimeout(clockTimer);
        const next = ends.findIndex(end => Date.now() < end);
        if (next === -1) {
            clock?.remove();
            clock = null;
            return;
        }
        const left = Math.max(0, ends[next] - Date.now());
        const days = Math.floor(left / 864e5);
        const hours = Math.floor(left / 36e5) % 24;
        const minutes = Math.floor(left / 6e4) % 60;
        const seconds = Math.floor(left / 1e3) % 60;
        renderClock(items[next], `${days}d ${pad(hours)}:${pad(minutes)}:${pad(seconds)}`);
        if (!document.hidden) clockTimer = setTimeout(tick, 1000 - (Date.now() % 1000) + 8);
    };

    const refresh = () => {
        clearTimeout(timer);
        const now = Date.now();
        if (!Number.isFinite(now)) return;
        const next = ends.findIndex(end => now < end);
        items.forEach((item, i) => {
            const state = next === -1 || i < next ? 'past' : i === next ? 'next' : 'future';
            if (item.dataset.roState !== state) {
                item.dataset.roState = state;
                item.setAttribute('aria-label', labels[state]);
                if (state === 'next') item.setAttribute('aria-current', 'step');
                else item.removeAttribute('aria-current');
            }
            // Each deadline's meter fills with the share of its run-up already behind us.
            const progress = state === 'past' ? 1 : state === 'next' && i > 0 ? (now - ends[i - 1]) / (ends[i] - ends[i - 1]) : 0;
            item.style.setProperty('--ro-progress', String(Math.min(1, Math.max(0, progress))));
        });
        list.toggleAttribute('data-ro-live', true);
        tick();
        // Refresh progress while open, and meet the next deadline exactly.
        if (next !== -1 && !document.hidden) timer = setTimeout(refresh, Math.min(60000, ends[next] - now));
    };

    if (timelineValid) {
        refresh();
        window.addEventListener('pageshow', refresh);
        document.addEventListener('visibilitychange', () => {
            if (!document.hidden) refresh();
            else { clearTimeout(timer); clearTimeout(clockTimer); }
        });
    }

    // ---- Scroll reveals: below-the-fold bands arrive as they enter the viewport ----

    const revealed = new WeakMap();
    const onReveal = (element, callback) => {
        if (!element) return;
        const callbacks = revealed.get(element);
        if (callbacks === true) callback();
        else if (callbacks) callbacks.push(callback);
        else revealed.set(element, [callback]);
    };
    const reveal = element => {
        const callbacks = revealed.get(element);
        revealed.set(element, true);
        element.classList.add('is-in');
        if (Array.isArray(callbacks)) callbacks.forEach(callback => callback());
    };

    const bands = guide ? [...guide.querySelectorAll('.ro-timeline, .ro-standings, .ro-actions')] : [];
    if (bands.length && 'IntersectionObserver' in window && moving()) {
        const fold = window.innerHeight;
        const visible = bands.map(band => band.getBoundingClientRect().top < fold);
        // Include the page above the viewport. A jump past a whole band would
        // otherwise go from non-intersecting to non-intersecting without a callback.
        const observer = new IntersectionObserver(entries => {
            const readingLine = window.innerHeight - 88;
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                observer.unobserve(entry.target);
                if (entry.boundingClientRect.top < readingLine) entry.target.classList.remove('ro-reveal');
                reveal(entry.target);
            }
        }, { rootMargin: `${document.documentElement.scrollHeight}px 0px 112px 0px` });
        bands.forEach((band, i) => {
            // Anything already on screen when the script runs stays put: no flash, no late entrance.
            if (visible[i]) {
                reveal(band);
                return;
            }
            band.classList.add('ro-reveal');
            observer.observe(band);
        });
    } else {
        bands.forEach(reveal);
    }

    // ---- Standings board: the current top of the Ultimate League ----

    if (!standings) return;

    const podium = standings.querySelector('.ro-podium');
    const board = standings.querySelector('.ro-board');
    const formatScore = (value, decimals) => Number.isFinite(value)
        ? (value > 0 ? '+' : '') + value.toFixed(decimals) + ' years' : '\u2014';

    const make = (tag, className, text) => {
        const element = document.createElement(tag);
        if (className) element.className = className;
        if (text != null) element.textContent = text;
        return element;
    };

    const portrait = (row, className) => {
        const img = make('img', className);
        img.src = row.thumb || defaultPortrait;
        if (img.getAttribute('src') === defaultPortrait) img.dataset.lwcImageRole = 'brand';
        img.alt = '';
        img.dataset.athleteName = row.name;
        img.width = 96;
        img.height = 96;
        img.decoding = 'async';
        img.addEventListener('error', () => {
            if (defaultPortrait && img.getAttribute('src') !== defaultPortrait) {
                img.dataset.lwcImageRole = 'brand';
                img.src = defaultPortrait;
            } else {
                img.classList.add('is-missing');
            }
        });
        return img;
    };

    const climbOf = row => Number.isFinite(row.lastMonthRank) && row.lastMonthRank > row.rank
        ? row.lastMonthRank - row.rank
        : 0;

    const climbCue = places => {
        const cue = make('span', 'ro-climb');
        const label = places === 1 ? 'Ranked up 1 place since last month' : `Ranked up ${places} places since last month`;
        cue.title = label;
        cue.setAttribute('aria-label', label);
        cue.innerHTML = '<svg viewBox="0 0 10 10" aria-hidden="true"><path d="M5 1.5 9 7H1z" fill="currentColor"/></svg>';
        cue.append(make('span', null, String(places)));
        return cue;
    };

    const scoreCell = (className, row, scale) => {
        const score = make('span', className, formatScore(row.ageReduction, row.decimals));
        if (Number.isFinite(row.ageReduction)) score.dataset.value = String(row.ageReduction);
        score.dataset.decimals = String(row.decimals);
        score.style.setProperty('--ro-score', scale.toFixed(3));
        return score;
    };

    const renderStep = (row, scale) => {
        const step = make('li', 'ro-step');
        step.dataset.place = String(row.rank);
        const link = make('a', 'ro-step-link');
        link.href = row.path;
        link.setAttribute('aria-label', `${row.name}, rank ${row.rank}, age reduction ${formatScore(row.ageReduction, row.decimals)}`);
        const frame = make('span', 'ro-step-portrait');
        frame.append(portrait(row, null));
        const block = make('span', 'ro-step-block');
        block.append(make('span', 'ro-step-rank', String(row.rank)));
        link.append(frame, make('span', 'ro-step-name', row.name), scoreCell('ro-step-score', row, scale), block);
        const climb = climbOf(row);
        if (climb) link.setAttribute('aria-label', `${link.getAttribute('aria-label')}, ranked up ${climb} ${climb === 1 ? 'place' : 'places'} since last month`);
        if (climb) frame.append(climbCue(climb));
        step.append(link);
        return step;
    };

    const renderRow = (row, scale) => {
        const item = make('li', 'ro-row');
        item.dataset.rank = String(row.rank);
        const link = make('a', 'ro-row-link');
        link.href = row.path;
        link.setAttribute('aria-label', `${row.name}, rank ${row.rank}, age reduction ${formatScore(row.ageReduction, row.decimals)}`);
        const bar = make('span', 'ro-row-bar');
        bar.style.setProperty('--ro-score', scale.toFixed(3));
        bar.setAttribute('aria-hidden', 'true');
        bar.append(make('span'));
        link.append(
            make('span', 'ro-row-rank', String(row.rank)),
            portrait(row, 'ro-row-portrait'),
            make('span', 'ro-row-name', row.name),
            bar,
            scoreCell('ro-row-score', row, scale));
        const climb = climbOf(row);
        if (climb) link.setAttribute('aria-label', `${link.getAttribute('aria-label')}, ranked up ${climb} ${climb === 1 ? 'place' : 'places'} since last month`);
        if (climb) {
            item.classList.add('is-climber');
            link.append(climbCue(climb));
        }
        item.append(link);
        return item;
    };

    // Keep scores readable throughout the race. Only the bars and positions move.
    const entranceTimers = new Set();
    // A continuous flick can cross the approach and reading positions
    // in separate frames. Stop the race before the reader reaches its rows.
    let readAt = Infinity;
    const followEntrance = () => {
        if (window.scrollY >= readAt) settleEntrance();
    };
    const later = (callback, delay) => {
        const id = setTimeout(() => { entranceTimers.delete(id); callback(); }, delay);
        entranceTimers.add(id);
    };
    const settleEntrance = () => {
        if (standings.classList.contains('is-settled')) return;
        window.removeEventListener('scroll', followEntrance);
        window.removeEventListener('resize', settleEntrance);
        entranceTimers.forEach(clearTimeout);
        entranceTimers.clear();
        standings.classList.remove('is-playing');
        standings.classList.add('is-settled', 'is-in');
        standings.querySelectorAll('.is-overtaking').forEach(row => row.classList.remove('is-overtaking'));
        if (typeof standings.getAnimations === 'function') {
            // Commit final styles before canceling transitions created by settling.
            void standings.offsetWidth;
            standings.getAnimations({ subtree: true }).forEach(animation => animation.cancel());
        }
    };

    const ease = 'cubic-bezier(0.2, 0.8, 0.2, 1)';
    const settle = 'cubic-bezier(0.34, 1.4, 0.64, 1)';

    const playEntrance = (rows, steps, boardRows) => {
        const boardTop = standings.getBoundingClientRect().top;
        if (!moving() || typeof Element.prototype.animate !== 'function' || standings.classList.contains('is-settled')
            || document.hidden || !standings.classList.contains('ro-reveal')
            || boardTop < window.innerHeight - 88) {
            settleEntrance();
            return;
        }
        readAt = window.scrollY + boardTop - window.innerHeight + 160;
        window.addEventListener('scroll', followEntrance, { passive: true });
        window.addEventListener('resize', settleEntrance);
        standings.classList.add('is-playing');
        // Podium: third, then second, then the champion lands last for the biggest moment.
        const order = [3, 2, 1];
        steps.forEach(step => {
            const beat = order.indexOf(Number(step.dataset.place));
            const delay = 80 + beat * 150;
            step.querySelector('.ro-step-block')?.animate(
                [{ transform: 'scaleY(0)' }, { transform: 'scaleY(1)' }],
                { duration: 340, delay, easing: ease, fill: 'backwards' });
            step.querySelector('.ro-step-portrait')?.animate(
                [{ opacity: 0, transform: 'translateY(-28px) scale(0.86)' }, { opacity: 1, transform: 'none' }],
                { duration: 420, delay: delay + 140, easing: settle, fill: 'backwards' });
            step.querySelectorAll('.ro-step-name, .ro-step-score').forEach(text => text.animate(
                [{ opacity: 0, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }],
                { duration: 260, delay: delay + 260, easing: ease, fill: 'backwards' }));
            if (step.dataset.place === '1') {
                later(() => step.classList.add('is-crowned'), delay + 520);
            }
        });

        // Rows start from last month's order and overtake into today's, climbers flashing on arrival.
        const lastOrder = [...rows.slice(3)].sort((a, b) =>
            (Number.isFinite(a.lastMonthRank) ? a.lastMonthRank : 1e6 + a.rank) -
            (Number.isFinite(b.lastMonthRank) ? b.lastMonthRank : 1e6 + b.rank));
        const heights = new Map(boardRows.map(item => [Number(item.dataset.rank), item.getBoundingClientRect().height]));
        const top = (order, index) => order.slice(0, index).reduce((sum, row) => sum + heights.get(row.rank), 0);
        boardRows.forEach((item, i) => {
            const was = lastOrder.findIndex(row => String(row.rank) === item.dataset.rank);
            const offset = top(lastOrder, was) - top(rows.slice(3), i);
            const delay = 520 + i * 70;
            item.animate(
                [
                    { opacity: 0, transform: `translateY(${offset + 18}px)` },
                    { opacity: 1, transform: `translateY(${offset}px)`, offset: 0.35 },
                    { opacity: 1, transform: 'none' }
                ],
                { duration: offset ? 760 : 460, delay, easing: ease, fill: 'backwards' });
            // A climber passes over the rows it overtakes.
            if (offset > 0) later(() => item.classList.add('is-overtaking'), delay);
            later(() => {
                item.classList.remove('is-overtaking');
                item.classList.add('is-landed');
            }, delay + (offset ? 760 : 460));
        });
        later(settleEntrance, 520 + boardRows.length * 70 + 900);
    };

    const guideViewport = () => {
        const view = window.visualViewport;
        const left = view?.offsetLeft || 0;
        const top = view?.offsetTop || 0;
        const header = document.getElementById('site-sticky-header');
        return {
            top: Math.max(top, header?.getBoundingClientRect().bottom || 0),
            left, right: left + (view?.width || window.innerWidth),
            bottom: top + (view?.height || window.innerHeight)
        };
    };

    const render = rows => {
        if (!Array.isArray(rows) || rows.length < 3) throw new Error('No standings');
        const best = Math.max(...rows.map(row => Math.abs(Math.min(0, Number(row.ageReduction) || 0))), 1);
        const scaleOf = row => Math.max(0.04, Math.abs(Math.min(0, Number(row.ageReduction) || 0)) / best);
        const bronze = rows[2].ageReduction;
        const cut = scaleOf(rows[2]).toFixed(3);
        const steps = rows.slice(0, 3).map(row => renderStep(row, scaleOf(row)));
        const boardRows = rows.slice(3).map(row => {
            const scale = scaleOf(row);
            const item = renderRow(row, scale);
            // A tie, a stronger fill (possible across tracks), or a placeholder
            // score has no visible distance left to this bronze marker.
            item.classList.toggle('is-chasing', Number.isFinite(bronze) && bronze < 0
                && Number.isFinite(row.ageReduction) && Number(scale.toFixed(3)) < Number(cut));
            return item;
        });
        podium.replaceChildren(...steps);
        board.replaceChildren(...boardRows);
        board.start = 4;
        // The chasing pack measures itself against the last podium place.
        board.style.setProperty('--ro-cut', cut);
        standings.removeAttribute('aria-busy');
        standings.classList.add('is-ready');
        onReveal(standings, () => playEntrance(rows, steps, boardRows));
        if (!standings.classList.contains('ro-reveal') && !standings.classList.contains('is-in')) reveal(standings);
    };

    guide.addEventListener('focusin', event => {
        // Keyboard users need the final positions. A pointer press must keep its target until release.
        if (!event.target.matches(':focus-visible')) return;
        const band = event.target.closest('.ro-reveal');
        if (band) { band.classList.remove('ro-reveal'); reveal(band); }
        settleEntrance();

        // A wide link may be visible after pinch zoom while its name is offscreen.
        const view = window.visualViewport;
        if (view?.scale > 1 && event.target.matches('a')) {
            const name = event.target.querySelector('.ro-step-name, .ro-row-name');
            const label = name || event.target;
            const box = label.getBoundingClientRect();
            const { left, top, right, bottom } = guideViewport();
            if (box.left >= left && box.right <= right && box.top >= top && box.bottom <= bottom) return;
            // Centering a wrapped link can show only the gap between lines.
            // Keep wide buttons centered on their labels.
            const prose = !event.target.closest('.ro-standings, .ro-actions');
            const inline = (name || prose) && box.width > view.width ? 'start' : 'center';
            label.scrollIntoView({ block: 'end', inline, behavior: 'instant' });
        }
    });
    motionChanges?.addEventListener('change', event => {
        if (event.matches) { bands.forEach(reveal); settleEntrance(); }
    });
    document.addEventListener('visibilitychange', () => { if (document.hidden) settleEntrance(); });
    window.addEventListener('pagehide', () => {
        clearTimeout(timer);
        clearTimeout(clockTimer);
        settleEntrance();
    });

    const fail = () => {
        // The standings title links to the same leaderboard as the closing
        // action. Keep that destination focused if loading fails mid-navigation.
        const hadFocus = standings.contains(document.activeElement);
        settleEntrance();
        standings.remove();
        if (hadFocus) guide.querySelector('.ro-actions a[href="/leaderboard"]')?.focus();
    };

    // A touch can land on a different link if the board moves between
    // pointerdown and the browser's click. Let that press finish first.
    let press;
    const holdLinks = ({ isPrimary, button, target, pointerId }) => {
        if (!isPrimary || button !== 0 || !target.closest('.ro-standings-title a, .ro-actions a')) return;
        press = new Promise(resolve => {
            const listeners = new AbortController();
            let fallback;
            const done = () => {
                listeners.abort();
                clearTimeout(fallback);
                requestAnimationFrame(resolve);
            };
            const release = end => {
                if (end.pointerId != null && end.pointerId !== pointerId) return;
                // Touch browsers can hit-test the click several frames after
                // pointerup. A drag or long press may produce no click at all.
                if (end.type === 'pointerup') fallback = setTimeout(done, 500);
                else done();
            };
            for (const type of ['pointerup', 'pointercancel', 'click', 'blur', 'pagehide'])
                window.addEventListener(type, release, { capture: type === 'click' || type.startsWith('pointer'), signal: listeners.signal });
        });
    };
    guide.addEventListener('pointerdown', holdLinks);

    const finish = async rows => {
        clearTimeout(deadline);
        while (press) {
            const current = press;
            press = null;
            await current;
        }
        guide.removeEventListener('pointerdown', holdLinks);
        // The board can grow with wrapped names or disappear on failure.
        // Keep a visible keyboard target below it in place.
        const action = guide.querySelector('.ro-actions a:focus-visible');
        const before = action?.getBoundingClientRect();
        const bounds = action && guideViewport();
        if (rows) {
            try { render(rows); }
            catch { fail(); }
        } else fail();
        if (before && before.top < bounds.bottom && before.bottom > bounds.top &&
            before.left < bounds.right && before.right > bounds.left) {
            const shift = action.getBoundingClientRect().top - before.top;
            if (Math.abs(shift) > 1) window.scrollBy({ top: shift, behavior: 'instant' });
        }
    };

    const controller = new AbortController();
    // The deadline includes JSON body consumption, not just response headers.
    const deadline = setTimeout(() => { controller.abort(); finish(); }, 10000);
    fetch('/api/data/standings', { signal: controller.signal, headers: { Accept: 'application/json' } })
        .then(response => {
            if (!response.ok) throw new Error(String(response.status));
            return response.json();
        })
        .catch(() => null)
        .then(rows => { if (!controller.signal.aborted) return finish(rows); });
})();
