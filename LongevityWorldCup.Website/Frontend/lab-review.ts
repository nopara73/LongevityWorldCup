import { phenoMarkers, bortzMarkers } from './biomarker-labels.js';

interface LabCase {
    clock: 'pheno' | 'bortz';
    receivedAt: string;
    pageCount: number;
    birth: { year: number; month: number; day: number };
    drawDate: string;
    email: string;
    applied: boolean;
    paid: boolean;
    approvedPages: boolean;
    paymentDue: string | null;
}

interface QueueEntry extends Pick<LabCase, 'clock' | 'receivedAt' | 'pageCount'> { id: string }

const find = <T extends HTMLElement = HTMLElement>(selector: string) => document.querySelector<T>(selector)!;
const api = '/api/internal-tools/labs';
const session = '/api/internal-tools/session';
const id = location.hash.slice(1);
const caseUrl = api + '/' + encodeURIComponent(id);
const show = (selector: string) => { find(selector).hidden = false; };
let editing = false;

async function read<T>(url: string): Promise<T | null> {
    const response = await fetch(url, { cache: 'no-store' });
    if (response.status === 401 || response.status === 403) {
        show('#signin');
        return null;
    }
    if (response.status === 404) {
        show('#case');
        find('#case h1').textContent = 'Report unavailable';
        return null;
    }
    if (!response.ok) throw new Error('Could not load the review queue.');
    show('#logout');
    return response.json();
}

async function list() {
    const cases = await read<QueueEntry[]>(api);
    if (!cases) return;
    for (const item of cases) {
        const link = document.createElement('a');
        link.href = '#' + item.id;
        link.textContent = [new Date(item.receivedAt).toLocaleString(), item.clock === 'bortz' ? 'Pro' : 'Amateur',
            item.pageCount + (item.pageCount === 1 ? ' page' : ' pages'), item.id.slice(0, 8)].join(' · ');
        const row = document.createElement('li');
        row.append(link);
        find('#pending ul').append(row);
    }
    if (!cases.length) show('#pending p');
    show('#pending');
}

async function pageSource(page: number) {
    const response = await fetch(caseUrl + '/pages/' + page, { cache: 'no-store' });
    if (!response.ok) throw new Error('Could not load the report. Reload to try again.');
    const blob = await response.blob();
    return new Promise<string>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result));
        reader.onerror = () => reject(new Error('Could not open this page.'));
        reader.readAsDataURL(blob);
    });
}

function reviewed(applied: boolean) {
    editing = false;
    find('.lab-columns').hidden = true;
    find('#case-state').textContent = 'Private result queued.' + (applied ? '' : ' The application is still in progress.');
    if (applied) {
        find<HTMLAnchorElement>('#case-archive').href = caseUrl + '/archive';
        show('#case-archive');
    }
}

async function loadReport(data: LabCase) {
    const status = find('#case-state');
    const pages: string[] = [];
    for (let page = 1; page <= data.pageCount; page++) {
        status.textContent = 'Loading page ' + page + ' of ' + data.pageCount + '…';
        pages.push(await pageSource(page));
    }
    const send = find<HTMLButtonElement>('#sendResult');
    const consent = find<HTMLInputElement>('#proofChecked');
    const form = find<HTMLFormElement>('#panel');
    const error = find('#panel [role=alert]');
    const container = find('#proofImageContainer');
    const inputs = new Map<string, HTMLInputElement>();
    for (const [key, [name, unit]] of Object.entries(data.clock === 'bortz' ? bortzMarkers : phenoMarkers)) {
        const label = document.createElement('label');
        const units = document.createElement('span');
        units.textContent = ' (' + unit + ')';
        const input = document.createElement('input');
        input.type = 'number';
        input.inputMode = 'decimal';
        input.min = '0';
        input.step = 'any';
        input.required = true;
        input.id = key;
        inputs.set(key, input);
        label.append(name, units, input);
        find('#measurements').append(label);
    }
    window.setupProofUploadHTML(send, find('#uploadProofButton'), find('#proofPicInput'), container, pages, null, [], {
        shouldWarnBeforeLeaving: () => editing
    });
    // After any proof change require a fresh check of the public copy.
    new MutationObserver(() => { consent.checked = false; }).observe(container, { childList: true, subtree: true });
    form.oninput = event => { if (event.target !== consent) consent.checked = false; };
    form.onsubmit = async event => {
        event.preventDefault();
        if (send.disabled || !consent.checked || !pages.length) return;
        const panel = { Date: data.drawDate, ...Object.fromEntries([...inputs].map(([key, input]) => [key, input.valueAsNumber])) };
        send.disabled = true;
        error.textContent = '';
        find('.lab-columns').inert = true;
        status.textContent = 'Saving reviewed proof…';
        try {
            const response = await fetch(caseUrl + '/review', {
                method: 'POST', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ panel, proofPics: pages, proofChecked: true })
            });
            if (response.ok) {
                // Discard private page previews after replacement. Reload the state
                // in case the application was submitted during review.
                editing = false;
                location.reload();
                return;
            }
            if (response.status === 401 || response.status === 403) {
                show('#signin');
                find('#secret').focus();
                error.textContent = 'Sign in again, then retry.';
            } else if (response.status === 413) error.textContent = 'Reviewed files must fit within 50 MB.';
            else error.textContent = response.headers.get('content-type')?.includes('text/plain')
                ? await response.text() : 'Could not send this result. Check all fields and retry.';
        } catch {
            error.textContent = 'Check the connection and retry. A result will only be queued once.';
        } finally {
            find('.lab-columns').inert = false;
            status.textContent = '';
            send.disabled = false;
        }
    };
    status.textContent = '';
    editing = true;
    show('.lab-columns');
}

async function openCase() {
    const data = await read<LabCase>(caseUrl);
    if (!data) return;
    const birth = data.birth;
    find('#case h1').textContent = (data.clock === 'bortz' ? 'Pro' : 'Amateur') + ' · Drawn ' + data.drawDate;
    find('#case-info').textContent = ['Born ' + [birth.year, birth.month, birth.day].join('-'), data.email,
        data.applied ? (data.paid ? 'Paid or free' : 'Applied · ' + data.paymentDue) : 'Not applied yet',
        'Received ' + new Date(data.receivedAt).toLocaleString()].join(' · ');
    show('#case');
    if (data.approvedPages) reviewed(data.applied);
    else {
        // Do not hold the initial page behind a long multi-page download.
        void loadReport(data).catch(() => {
            find('#case-state').textContent = 'Could not open the report. Reload to try again.';
        });
    }
}

find<HTMLFormElement>('#signin').onsubmit = async event => {
    event.preventDefault();
    const input = find<HTMLInputElement>('#secret');
    const secret = input.value;
    input.value = '';
    try {
        const response = await fetch(session, {
            method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ secret })
        });
        if (!response.ok) throw new Error();
        if (editing) find('#signin').hidden = true;
        else location.reload();
    } catch { find('#signin [role=alert]').textContent = 'Sign-in failed. Check your access key and try again.'; }
};
find('#logout').onclick = async () => {
    const response = await fetch(session, { method: 'DELETE' });
    if (response.ok) {
        editing = false;
        location.replace('/internal/lab-review.html');
        location.reload();
    }
};
window.addEventListener('hashchange', () => location.reload());
window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });
void window.LwcInitialView.run(async () => {
    if (/^[a-f0-9]{32}$/.test(id)) await openCase();
    else await list();
    window.LwcInitialView.complete();
});
