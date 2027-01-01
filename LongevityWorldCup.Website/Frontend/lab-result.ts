interface PrivateLabResult {
    clock: 'pheno' | 'bortz';
    chronologicalAge: number;
    phenoAge: number;
    bortzAge: number | null;
    rank: number;
    count: number;
    distribution: number[];
    state: 'draft' | 'payment' | 'checking' | 'follow-up' | 'review' | 'approved';
    stage: 1 | 2 | 3 | 4 | 6;
    free: boolean;
    amount: number | null;
    rankClock: 'pheno' | 'bortz';
    name: string | null;
    profile: string | null;
}

(() => {
    const find = (query: string) => document.querySelector<HTMLElement>(query)!;
    const put = (query: string, value: string) => { find(query).textContent = value; };

    function renderScores(result: PrivateLabResult) {
        const { chronologicalAge, phenoAge, bortzAge, clock, rank, count, distribution } = result;
        const age = bortzAge ?? phenoAge;
        const difference = age - chronologicalAge;
        const magnitude = Number(Math.abs(difference).toFixed(1));
        put('.lab-score h1', 'Your ' + clock + ' age');
        put('.lab-age strong', age.toFixed(1));
        put('.lab-age b', magnitude ? magnitude + (magnitude === 1 ? ' year' : ' years') : 'Same');
        put('.lab-age span', magnitude ? (difference < 0 ? 'younger' : 'older') : 'age');
        put('#lab-chronological b', Number(chronologicalAge.toFixed(1)) + ' years');
        if (bortzAge !== null) {
            find('#lab-secondary-age').hidden = false;
            put('#lab-secondary-age b', phenoAge.toFixed(1) + ' years');
        }
        const interval = Math.max(2, Math.ceil(Math.abs(difference) / 4));
        const base = Math.floor((Math.min(age, chronologicalAge) - interval) / interval) * interval;
        const position = (n: number) => (n - base) / (6 * interval) * 100 + '%';
        const gauge = find('.lab-gauge');
        gauge.style.setProperty('--actual', position(chronologicalAge));
        gauge.style.setProperty('--score', position(age));
        if (difference > 0) find('.lab-score').classList.add('older');
        for (let i = 0; i <= 6; i++) {
            const tick = document.createElement('span');
            tick.textContent = String(base + interval * i);
            find('.lab-scale').append(tick);
        }

        const projected = result.state !== 'approved';
        const rankClock = result.rankClock ?? clock;
        const rankedDifference = rankClock === 'pheno' ? phenoAge - chronologicalAge : difference;
        put('.lab-rank h2', (projected ? 'Projected ' + rankClock : rankClock === 'bortz' ? 'Bortz' : 'Pheno') + ' age rank');
        put('.lab-rank strong', '#' + rank.toLocaleString());
        put('.lab-rank span', 'of ' + count.toLocaleString() + (count === 1 ? ' athlete' : ' athletes'));
        if (projected) distribution.push(rankedDifference);
        const lo = Math.min(...distribution, rankedDifference);
        const range = Math.max(...distribution, rankedDifference) - lo;
        const bins = Array<number>(36).fill(0);
        const bucket = (n: number) => range ? Math.min(35, Math.floor((n - lo) / range * 36)) : 18;
        for (const value of distribution) {
            const index = bucket(value);
            bins[index] = bins[index]! + 1;
        }
        const peak = Math.max(1, ...bins);
        bins.forEach((n, index) => {
            const bar = document.createElement('i');
            bar.style.height = 100 * n / peak + '%';
            if (index === bucket(rankedDifference)) {
                bar.className = 'you';
                bar.textContent = 'You';
            } else if (index > bucket(rankedDifference)) bar.className = 'after';
            find('.lab-distribution').append(bar);
        });
    }

    function renderProgress(stage: number) {
        const meter = find('.lab-step ol');
        meter.hidden = false;
        const icons = ['user', 'comment', 'lock', 'camera', 'file-medical', 'globe', 'envelope'];
        ['Profile', 'Why', 'Privacy', 'Photo', 'Proof', 'Media', 'Email'].forEach((label, i) => {
            const step = document.createElement('li');
            const done = i + 1 < stage || i === 4 || i === 6;
            if (done) step.className = 'complete';
            if (i + 1 === stage) step.setAttribute('aria-current', 'step');
            const icon = document.createElement('i');
            icon.className = 'fas fa-' + (done ? 'check' : icons[i]);
            icon.setAttribute('aria-hidden', 'true');
            step.append(icon, label);
            step.setAttribute('aria-label', done ? label + ' complete' : label);
            meter.append(step);
        });
    }

    function renderNext(result: PrivateLabResult, token: string) {
        const { state, stage, name } = result;
        const steps = {
            1: ['arena', 'Labs received', 'Enter the arena', 'Add your athlete profile to compete.', 'Start my profile'],
            2: ['encouragement', 'Profile saved', 'Finding your why', 'Continue with what drives you forward.', 'Continue with my motivation'],
            3: ['interview', 'Progress saved', 'The price of glory', 'Your profile and motivation are saved.', 'Continue to privacy'],
            4: ['reveal', 'Progress saved', name ? 'Almost there, ' + name : 'Almost there', 'Next up, your photo. Smiling is optional!', 'Add profile picture'],
            6: ['daydream', 'Progress saved', 'Final details', 'Add your public media contact.', 'Finish my profile'],
            payment: ['first-step', 'Payment due', 'Your profile is ready', 'One step left to enter the competition.', 'Continue to payment'],
            checking: ['arena', 'Application received', 'Checking your payment', 'We couldn’t confirm your payment status. Your application is saved.', 'Check again'],
            'follow-up': ['arena', 'Application received', 'Check your email', 'Your application is saved. Reply to your result email for help with payment.', ''],
            review: ['arena', 'In review', result.free ? 'Application received' : 'Payment received', 'We’re reviewing your application. We’ll email you when it’s approved.', ''],
            approved: ['daydream', 'Entry approved', 'You’re on the leaderboard', 'Your athlete profile and result are now public.', 'View my leaderboard spot']
        } as const;
        const [scene, tag, title, body, action] = steps[state === 'draft' ? stage : state];
        find('.lab-scene').style.backgroundImage = 'url("/assets/content-images/apply-' + scene + '-1280.webp")';
        find('.lab-scene i').className = 'fas fa-' + (state === 'payment' ? 'credit-card' :
            state === 'review' ? 'clock' : state === 'approved' ? 'trophy' : 'check');
        put('.lab-scene b', tag);
        put('.lab-step h2', title);
        put('.lab-step p', body);
        if (state === 'draft') renderProgress(stage);
        if (state === 'payment' && result.amount !== null) {
            find('#lab-payment').hidden = false;
            put('#lab-payment b', (result.rankClock ?? result.clock) === 'bortz' ? 'Pro entry' : result.clock === 'bortz' ? 'All-time entry' : 'Amateur entry');
            put('#lab-payment strong', '$' + result.amount);
        }
        if (state === 'review') find('#lab-paid').hidden = false;
        if (!action) return;
        const link = find('#lab-continue') as HTMLAnchorElement;
        link.hidden = false;
        put('#lab-continue span', action);
        if (state === 'checking') {
            link.href = '/lab-result';
            link.onclick = event => { event.preventDefault(); location.reload(); };
            return;
        }
        if (state === 'approved') {
            link.href = result.profile || '/leaderboard';
            return;
        }
        // Recheck payment on click. The existing application handoff stores the
        // invoice receipt and can also handle a payment made on another device.
        // A new tab cannot use this tab's private receipt. Make the handoff
        // an in-tab action, so copying a generic /apply link cannot resume a
        // different report.
        const resume = document.createElement('button');
        resume.type = 'button';
        resume.id = link.id;
        resume.append(...link.childNodes);
        link.replaceWith(resume);
        resume.onclick = () => {
            try {
                LabEntry.remember(token);
                location.assign('/apply#labs');
            }
            catch (error) {
                put('.lab-step [role=alert]', (error as Error).message);
            }
        };
    }

    // A saved browser page might predate payment or another device's edits.
    window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
    window.addEventListener('hashchange', () => location.reload());
    // A tab may open several emails. Back and reload should restore the
    // corresponding result, while a bare /lab-result must never reveal one.
    const fragment = location.hash.slice(1);
    const labResultKey = fragment ? 'privateLabResult:' + LabEntry.newKey() : history.state?.labResultKey;
    if (fragment) history.replaceState({ labResultKey }, '', location.pathname);
    void window.LwcInitialView.run(async () => {
        let token = fragment;
        try {
            if (fragment && /^[a-f0-9]{64}$/i.test(fragment)) sessionStorage.setItem(labResultKey, fragment);
            else if (!fragment && labResultKey) token = sessionStorage.getItem(labResultKey) || '';
        } catch { /* The email link also works without storage. */ }
        try {
            if (!/^[a-f0-9]{64}$/i.test(token)) throw new LabEntryError('Open the private link in your result email.');
            const result = await LabEntry.post<PrivateLabResult>('result', { token });
            renderScores(result);
            renderNext(result, token);
            find('#lab-result-view').hidden = false;
        } catch (error) {
            if (!(error instanceof LabEntryError)) throw error;
            put('#lab-result-error p', error.message);
            find('#lab-result-error').hidden = false;
        }
        window.LwcInitialView.complete();
    });
})();
