interface LabResume {
    applicationId: string;
    clock: 'pheno' | 'bortz';
    email: string;
    draft: { stage: number; name: string | null; division: string | null; flag: string | null; why: string | null;
        personalLink: string | null; mediaContact: string | null };
    version: number;
    portrait: string | null;
    submitted: boolean;
    paid: boolean;
    checkoutLink: string | null;
    invoiceId: string | null;
    profileImageId: string | null;
    name: string | null;
}

class LabEntryError extends Error {}

// The URL only signals the route. The private receipt stays in this tab,
// separate from the manual calculator and its proof/redaction drafts.
class LabEntry {
    private static readonly key = 'labEntryToken';
    readonly token: string;
    readonly data: LabResume;
    private savedPortrait: string | null;
    private saving = Promise.resolve();
    private pending = 0;
    private failed = false;

    constructor(token: string, data: LabResume) {
        this.token = token;
        this.data = data;
        this.savedPortrait = data.portrait;
    }

    static newKey() {
        return Array.from(crypto.getRandomValues(new Uint8Array(32)), b => b.toString(16).padStart(2, '0')).join('');
    }

    static remember(token: string) {
        try {
            sessionStorage.setItem(this.key, token);
        } catch {
            throw new LabEntryError('Allow storage in this tab to continue your application.');
        }
    }

    static async post<T>(method: 'submit' | 'progress' | 'resume' | 'result', payload: object): Promise<T> {
        const ticket = method === 'submit' ? await window.formTicket('/api/labs/submit') : {};
        const response = await fetch('/api/labs/' + method, {
            method: 'POST', cache: 'no-store', headers: { 'Content-Type': 'application/json', ...ticket },
            body: JSON.stringify(payload), signal: AbortSignal.timeout(method === 'submit' ? 310000 : 30000)
        });
        if (!response.ok) {
            if (response.status === 413) throw new LabEntryError('The upload exceeds 50 MB. Choose smaller files.');
            if (response.status === 429) throw new LabEntryError('Too many attempts. Please try again in a few minutes.');
            if (response.status === 404) throw new LabEntryError('This link has expired or is invalid.');
            if (response.status < 500 && response.headers.get('content-type')?.includes('text/plain'))
                throw new LabEntryError(await response.text());
            throw new Error('Could not complete the request.');
        }
        return response.json();
    }

    static async resume() {
        // Back to an older entry must not pick up another person's later upload
        // in the same tab. Keep credentials out of the URL and history state.
        const key = history.state?.labKey || this.key;
        const token = sessionStorage.getItem(key);
        if (!token) throw new LabEntryError('Open your private result email to resume your application.');
        const data = await this.post<LabResume>('resume', { token });
        const labKey = this.key + ':' + data.applicationId;
        sessionStorage.setItem(labKey, token);
        history.replaceState({ ...history.state, labKey }, '');
        return new LabEntry(token, data);
    }

    static markReceived() {
        document.body.classList.add('assisted', 'proof-upload-has-proofs');
        const proof = document.getElementById('subStage5')!;
        const mail = document.getElementById('subStage7')!;
        mail.dataset.kit = 'mail';
        mail.insertAdjacentHTML('beforeend', '<span class="sub-progress-kit" aria-hidden="true"><i class="far fa-envelope"></i></span>');
        for (const stop of [proof, mail]) {
            stop.dataset.kitReady = '';
            stop.dataset.received = '';
            stop.setAttribute('role', 'img');
            stop.setAttribute('aria-label', stop === proof ? 'Lab reports received' : 'Email address received');
        }
        document.querySelector('.convergence-visual')!.insertAdjacentHTML('beforeend',
            '<span class="receipt-labs"><i class="fas fa-circle-check" aria-hidden="true"></i>Labs received</span>');
    }

    hasPortrait(photo: string) { return photo === this.savedPortrait; }
    get canReload() { return !this.pending && !this.failed; }

    // Snapshot completed steps in order, without making people wait for a
    // network round trip on Next. Only send a portrait when it has changed.
    save(stage: number, portrait: string | null) {
        const value = (id: string) => (document.getElementById(id) as HTMLInputElement).value.trim();
        const draft = { stage, name: value('name'), division: value('division'), flag: value('flag'),
            why: value('why'), mediaContact: value('mediaContact'), personalLink: value('personalLink') };
        this.pending++;
        this.saving = this.saving.then(async () => {
            const notice = document.getElementById('lab-save-status')!;
            try {
                const result = await LabEntry.post<{ version: number }>('progress', {
                    token: this.token, version: this.data.version, draft,
                    portrait: portrait === this.savedPortrait ? null : portrait
                });
                this.data.version = result.version;
                this.savedPortrait = portrait;
                this.failed = false;
                notice.hidden = true;
            } catch (error) {
                this.failed = true;
                notice.hidden = false;
                notice.textContent = error instanceof LabEntryError ? error.message :
                    'Could not save your progress. Keep this tab open to finish applying.';
            } finally {
                this.pending--;
            }
        });
    }
}
