(() => {
    const trigger = document.querySelector<HTMLButtonElement>('.lab-entry #uploadLabs');
    if (!trigger) return;
    const helpersUrl = trigger.dataset.helpers!;
    const dialog = document.createElement('dialog');
    dialog.className = 'lab-upload';
    dialog.setAttribute('aria-labelledby', 'lab-upload-title');
    dialog.innerHTML = `
        <form>
            <h2 id="lab-upload-title">Upload labs
                <button type="button" class="lab-close" aria-label="Close"><i class="fas fa-xmark" aria-hidden="true"></i></button>
            </h2>
            <div class="lab-files">
                <input type="file" id="lab-files" accept="image/*,application/pdf,.pdf,.heic,.heif" multiple hidden>
                <input type="file" id="lab-camera" accept="image/*" capture="environment" hidden>
                <button type="button" class="lab-browse">
                    <i class="fas fa-arrow-up-from-bracket" aria-hidden="true"></i>
                    <strong>Drop files here or <u>browse</u></strong>
                </button>
                <ul aria-label="Selected files"></ul>
                <div class="lab-choices">
                    <button type="button" class="lab-add"><i class="fas fa-plus" aria-hidden="true"></i><span>Choose files</span></button>
                    <button type="button" class="lab-camera"><i class="fas fa-camera" aria-hidden="true"></i>Take photo</button>
                </div>
                <div role="status"></div>
            </div>
            <label for="lab-email">Email address</label>
            <input type="email" id="lab-email" required maxlength="254" autocomplete="email" autocapitalize="none" spellcheck="false">
            <div role="alert"></div>
            <button type="submit" class="lab-submit" disabled><span>Submit labs</span><i class="fas fa-arrow-right" aria-hidden="true"></i></button>
        </form>`;
    document.body.append(dialog);
    const form = dialog.querySelector('form')!;
    const list = dialog.querySelector('ul')!;
    const status = dialog.querySelector<HTMLElement>('[role=status]')!;
    const error = dialog.querySelector<HTMLElement>('[role=alert]')!;
    const email = dialog.querySelector<HTMLInputElement>('#lab-email')!;
    const send = dialog.querySelector<HTMLButtonElement>('.lab-submit')!;
    const close = dialog.querySelector<HTMLButtonElement>('.lab-close')!;
    const picker = dialog.querySelector<HTMLInputElement>('#lab-files')!;
    const camera = dialog.querySelector<HTMLInputElement>('#lab-camera')!;
    const add = dialog.querySelector<HTMLButtonElement>('.lab-add')!;
    const reports: { name: string; pages: string[]; row: HTMLLIElement }[] = [];
    const pendingFiles: File[] = [];
    let preparing = false, sending = false;
    const pages = () => reports.flatMap(report => report.pages);

    function update() {
        const incomplete = reports.some(report => !report.pages.length);
        send.disabled = sending || preparing || !reports.length || incomplete || !email.validity.valid;
        if (!preparing && incomplete) error.textContent = 'Replace or remove the files with errors to continue.';
        close.disabled = sending;
        email.readOnly = sending;
        for (const button of dialog.querySelectorAll<HTMLButtonElement>('.lab-files button'))
            button.disabled = sending || preparing;
        send.querySelector('span')!.textContent = sending ? 'Submitting…' : 'Submit labs';
        add.querySelector('span')!.textContent = reports.length ? 'Add files' : 'Choose files';
        dialog.classList.toggle('has-files', !!reports.length);
    }

    function append(name: string, images: string[], problem?: string) {
        const row = document.createElement('li');
        const report = { name, pages: images, row };
        const previous = reports.findIndex(item => item.name === name && !item.pages.length);
        if (previous >= 0) {
            reports[previous]!.row.replaceWith(row);
            reports[previous] = report;
        } else {
            reports.push(report);
            list.append(row);
        }
        row.innerHTML = `<i class="far fa-file-lines" aria-hidden="true"></i><span dir="auto"></span>
            <button type="button"><i class="fas fa-xmark" aria-hidden="true"></i></button>`;
        if (problem) {
            row.className = 'lab-file-error';
            row.querySelector('i')!.className = 'fas fa-triangle-exclamation';
        }
        row.querySelector('span')!.textContent = problem ? name + ' · ' + problem : name;
        const remove = row.querySelector('button')!;
        remove.disabled = preparing;
        remove.setAttribute('aria-label', 'Remove ' + name);
        remove.onclick = () => {
            reports.splice(reports.indexOf(report), 1);
            row.remove();
            error.textContent = '';
            update();
            if (add.offsetWidth) add.focus();
            else dialog.querySelector<HTMLButtonElement>('.lab-browse')!.focus();
        };
    }

    async function prepare(files: File[]) {
        if (!files.length || sending) return;
        // Drops and pastes can arrive during a read. Keep one ordered batch
        // so page limits, duplicate checks and Submit see every selection.
        pendingFiles.push(...files);
        if (preparing) return;
        preparing = true;
        update();
        error.textContent = '';
        const failed: string[] = [];
        try {
            const helpers: typeof import('./proof-helpers.js') = await import(helpersUrl);
            for (const file of pendingFiles) {
                const name = file.name || 'Photo';
                status.textContent = 'Preparing ' + name;
                try {
                    const selected = pages();
                    const images = await helpers.prepareLabReport(file, 37 - selected.length, (n, total) => {
                        status.textContent = name + ' · Page ' + n + ' of ' + total;
                    });
                    if (!images.length) throw new Error('Choose a readable image or PDF.');
                    const fresh = [...new Set(images)].filter(source => !selected.includes(source));
                    if (fresh.length) {
                        if ([...selected, ...fresh].reduce((bytes, src) => bytes + src.length, 0) > 50 * 1024 * 1024)
                            throw new Error('The upload exceeds 50 MB. Choose smaller files.');
                        append(name, fresh);
                    } else failed.push(name + ' is already included.');
                } catch (reason) {
                    const message = reason instanceof Error && /^(Choose |The upload exceeds)/.test(reason.message)
                        ? reason.message : LwcUploadPhoto.isHeic(file) ? LwcUploadPhoto.recovery : 'Choose a readable image or PDF.';
                    append(name, [], message);
                }
            }
        } catch {
            for (const file of pendingFiles) append(file.name || 'Photo', [], 'Could not load the file reader. Try again.');
        } finally {
            pendingFiles.length = 0;
            status.textContent = '';
            error.textContent = failed.join(' ');
            preparing = false;
            update();
        }
    }

    trigger.addEventListener('click', () => {
        update();
        dialog.showModal();
    });
    close.onclick = () => dialog.close();
    dialog.oncancel = event => { if (sending) event.preventDefault(); };
    dialog.onclick = event => {
        if (!sending && event.target === dialog) dialog.close();
    };
    add.onclick = () => picker.click();
    dialog.querySelector<HTMLButtonElement>('.lab-browse')!.onclick = () => picker.click();
    dialog.querySelector<HTMLButtonElement>('.lab-camera')!.onclick = () => camera.click();
    for (const input of [picker, camera]) {
        input.onchange = () => {
            const files = Array.from(input.files ?? []);
            input.value = '';
            void prepare(files);
        };
    }
    dialog.ondragover = event => {
        event.preventDefault();
        if (!sending) dialog.classList.add('dropping');
    };
    dialog.ondragleave = event => {
        if (!dialog.contains(event.relatedTarget as Node | null)) dialog.classList.remove('dropping');
    };
    dialog.ondrop = event => {
        event.preventDefault();
        dialog.classList.remove('dropping');
        void prepare(Array.from(event.dataTransfer?.files ?? []));
    };
    dialog.onpaste = event => {
        if (!event.clipboardData?.files.length) return;
        event.preventDefault();
        void prepare(Array.from(event.clipboardData.files));
    };
    email.oninput = () => { error.textContent = ''; update(); };
    form.onsubmit = async event => {
        event.preventDefault();
        if (send.disabled) return;
        if (new URLSearchParams(location.search).get('fake') === '1') {
            error.textContent = 'Uploads are disabled in preview mode.';
            return;
        }
        sending = true;
        update();
        error.textContent = '';
        const field = (id: string) => (document.getElementById(id) as HTMLInputElement).value;
        try {
            const drawDate = field('blood-draw-date');
            const offer = document.body.dataset.clock === 'bortz'
                ? window.LwcBioageFlow.bortzPaymentOffer(drawDate)
                : JSON.parse(LabEntry.read('pendingPaymentOffer') || 'null');
            await LabEntry.submit({
                clock: document.body.dataset.clock,
                dateOfBirth: { year: Number(field('dob-year')), month: Number(field('dob-month')) || 12, day: Number(field('dob-day')) || 31 },
                drawDate, accountEmail: email.value.trim(), proofPics: pages(),
                paymentOffer: offer && window.applyPaymentAdjustmentsToPaymentOffer ? window.applyPaymentAdjustmentsToPaymentOffer(offer) : offer,
                freePass: window.getFreePassValue?.(), discount: window.getDiscountValue?.()
            });
            location.replace((window.LwcBioAgeRankPreview?.applicationUrl() || '/apply') + '#labs');
        } catch (reason) {
            error.textContent = reason instanceof LabEntryError ? reason.message : 'Could not submit your labs. Check your connection and try again.';
            sending = false;
            update();
        }
    };
})();
