declare const EMBEDDED_CONTACT_ICONS: Readonly<Record<string, string>>;

// A contact field shows the contact the way the board will show it, and lets
// a bare @handle say which network it lives on. Nothing here asks a network.
(() => {
    const FIELDS = '#mediaContact, #personalLink, #mediaContactInput, #personalLinkInput';
    // The board's icon for each host (contact-icons.json, also in misc.ts).
    const ICONS = EMBEDDED_CONTACT_ICONS;

    const style = document.currentScript?.dataset['style'];
    if (style && !document.querySelector(`link[href="${style}"]`)) {
        const sheet = document.createElement('link');
        sheet.rel = 'stylesheet';
        sheet.href = style;
        document.head.append(sheet);
    }

    interface Network { name: string; host: string; profile(handle: string): string; fits(handle: string): boolean; read: RegExp }
    // Networks the board has an icon for, whose profile address follows from
    // the handle alone, with each network's own rules for a handle.
    const NETWORKS: readonly Network[] = [
        { name: 'X', host: 'x.com', profile: handle => `https://x.com/${handle}`, read: /^https:\/\/x\.com\/([\w.-]+)$/, fits: handle => /^\w{1,15}$/.test(handle) },
        {
            name: 'Instagram', host: 'instagram.com', profile: handle => `https://www.instagram.com/${handle}/`, read: /^https:\/\/www\.instagram\.com\/([\w.-]+)\/$/,
            fits: handle => /^[\w.]{1,30}$/.test(handle) && !/^\.|\.$|\.\./.test(handle)
        },
        { name: 'TikTok', host: 'tiktok.com', profile: handle => `https://www.tiktok.com/@${handle}`, read: /^https:\/\/www\.tiktok\.com\/@([\w.-]+)$/, fits: handle => /^[\w.]{2,24}$/.test(handle) && !handle.endsWith('.') },
        { name: 'YouTube', host: 'youtube.com', profile: handle => `https://www.youtube.com/@${handle}`, read: /^https:\/\/www\.youtube\.com\/@([\w.-]+)$/, fits: handle => /^[\w.-]{3,30}$/.test(handle) }
    ];

    // The icon the board shows for a contact, as misc.ts getIcon decides it.
    function iconOf(value: string): string | null {
        const text = value.trim();
        if (!text) return null;
        if (text.startsWith('@')) return 'fas fa-at';
        if (/^[^\s@/:?#]+@[^\s@/:?#]+\.[^\s@/:?#]+$/.test(text)) return 'fas fa-envelope';
        const hasScheme = /^[a-z][a-z\d+.-]*:/i.test(text) && !/^[^/?#]+:\d+(?:[/?#]|$)/.test(text);
        let url: URL;
        try {
            url = new URL(hasScheme ? text : `https://${text.replace(/^\/\//, '')}`);
        } catch {
            return null;
        }
        if (url.protocol === 'mailto:') return 'fas fa-envelope';
        if (url.protocol !== 'http:' && url.protocol !== 'https:') return null;
        const host = url.hostname.toLowerCase().replace(/\.$/, '');
        for (const [key, icon] of Object.entries(ICONS)) {
            if (host === key || host.endsWith(`.${key}`)) return icon;
        }
        return 'fas fa-link';
    }

    // Only "@name", as the field invites it. A bare "name" may be the start of
    // an email or a website, and "first.last" reads as one.
    function handleOf(value: string): string | null {
        const match = /^@([\w.-]+)$/.exec(value.trim());
        return match ? match[1]! : null;
    }

    interface Field {
        input: HTMLInputElement;
        layer: HTMLElement;
        icon: HTMLElement;
        networks: HTMLElement;
        row: HTMLElement;
        shown: string;
        // The application's preview card shows this contact as an icon too.
        chip: { element: Element; icon: string } | null;
    }
    const fields = new Map<HTMLInputElement, Field>();
    const valueOf = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!;

    function networkOf(field: Field): { handle: string; chosen: Network | null } | null {
        const value = valueOf.get!.call(field.input) as string;
        const bare = handleOf(value);
        if (bare) return { handle: bare, chosen: null };
        // An address in the exact form a press writes reads back as its handle,
        // so another press can still move it after a reload, a draft or Back.
        for (const chosen of NETWORKS) {
            const handle = chosen.read.exec(value.trim())?.[1];
            if (handle && chosen.fits(handle)) return { handle, chosen };
        }
        return null;
    }

    function choose(field: Field, network: Network, handle: string, current: Network | null): void {
        const value = network === current ? `@${handle}` : network.profile(handle);
        valueOf.set!.call(field.input, value);
        // The form hears it the way it hears typing, so drafts, checks and Restore follow.
        field.input.dispatchEvent(new Event('input', { bubbles: true }));
        field.input.dispatchEvent(new Event('change', { bubbles: true }));
        sync(field);
        // The address's end says where it lives; a narrow field would show only "https://www.".
        field.input.scrollLeft = field.input.scrollWidth;
    }

    function sync(field: Field): void {
        const { input, icon, networks } = field;
        if (!input.isConnected) return;
        const value = input.value;
        const iconClass = iconOf(value);
        const offer = networkOf(field);
        const fitting = offer ? NETWORKS.filter(network => network.fits(offer.handle)) : [];

        icon.className = `lwc-contact-field__icon ${iconClass ?? ''}`;
        icon.hidden = !iconClass;
        if (field.chip) {
            const { element, icon: original } = field.chip;
            const now = Array.from(element.classList).filter(name => /^fa[bsr]?$|^fa-/.test(name));
            const wanted = (iconClass ?? original).split(' ');
            if (now.join(' ') !== wanted.join(' ')) {
                element.classList.remove(...now);
                element.classList.add(...wanted);
            }
        }
        // Rebuilt only when the networks change, so a pressed one keeps focus.
        const key = fitting.map(network => network.name).join();
        if (key !== field.shown) {
            field.shown = key;
            networks.textContent = '';
            networks.append(...fitting.map(network => {
                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'lwc-contact-field__network';
                button.title = network.name;
                button.dataset['network'] = network.name;
                button.setAttribute('aria-label', network.name);
                button.innerHTML = `<i class="${ICONS[network.host] ?? 'fas fa-link'}" aria-hidden="true"></i>`;
                // A press leaves the caret in the field, so nothing blurs, checks or moves under the finger.
                button.addEventListener('mousedown', event => event.preventDefault());
                button.addEventListener('click', () => {
                    const now = networkOf(field);
                    if (now) choose(field, network, now.handle, now.chosen);
                });
                return button;
            }));
        }
        for (const button of networks.children) {
            button.setAttribute('aria-pressed', String((button as HTMLElement).dataset['network'] === offer?.chosen?.name));
        }
        networks.hidden = !fitting.length;
        place(field);
    }

    // The layer lies over the field, inside its own padding, so nothing on the
    // page moves when an icon or the networks appear. Where they would leave
    // too little room to read the text, the networks take a row under it.
    function place(field: Field): void {
        const { input, layer, icon, networks, row } = field;
        input.style.removeProperty('padding-left');
        input.style.removeProperty('padding-right');
        input.removeAttribute('data-contact-networks');
        if (!input.offsetWidth) {
            layer.hidden = row.hidden = true;
            return;
        }
        layer.hidden = false;
        const computed = getComputedStyle(input);
        // Both ends from the start padding: the end one grows on the application
        // while a finished field shows its check, and the networks must not move.
        const pad = parseFloat(computed.paddingLeft) || 0;
        layer.style.top = `${input.offsetTop}px`;
        // Both edges rather than a width, so a narrowing form takes the layer with it.
        layer.style.left = `${input.offsetLeft}px`;
        layer.style.right = `${(input.offsetParent?.clientWidth ?? 0) - input.offsetLeft - input.offsetWidth}px`;
        layer.style.height = `${input.offsetHeight}px`;
        layer.style.setProperty('--lwc-contact-field-pad', `${pad}px`);
        const start = icon.hidden ? pad : pad + icon.offsetWidth + 8;
        if (!icon.hidden) input.style.setProperty('padding-left', `${start}px`);
        if (networks.hidden) {
            row.hidden = true;
            return;
        }
        if (networks.parentElement !== layer) layer.append(networks);
        const end = pad + networks.offsetWidth + 4;
        if (input.clientWidth - start - end >= (parseFloat(computed.fontSize) || 16) * 5) {
            row.hidden = true;
            input.style.setProperty('padding-right', `${end}px`);
            input.setAttribute('data-contact-networks', '');
        } else {
            row.append(networks);
            row.hidden = false;
        }
    }

    function attach(input: HTMLInputElement): void {
        if (fields.has(input)) return;
        const layer = document.createElement('span');
        layer.className = 'lwc-contact-field';
        layer.dataset['contactFor'] = input.id;
        layer.hidden = true;
        const icon = document.createElement('i');
        icon.setAttribute('aria-hidden', 'true');
        const networks = document.createElement('span');
        networks.className = 'lwc-contact-field__networks';
        networks.setAttribute('role', 'group');
        const label = input.labels?.[0];
        if (label) {
            label.id ||= `${input.id}Label`;
            networks.setAttribute('aria-labelledby', label.id);
        }
        layer.append(icon, networks);
        const row = document.createElement('span');
        row.className = 'lwc-contact-field__row';
        row.dataset['contactFor'] = input.id;
        row.hidden = true;
        // Right after the field in reading and Tab order; after its error line
        // where a rule draws on the field and that line being neighbours.
        const next = input.nextElementSibling;
        (next?.matches('.error-message') ? next : input).after(layer, row);
        const chipElement = document.querySelector(`.apply-card [data-chip="${input.id === 'mediaContact' ? 'media' : 'link'}"]`);
        const chip = chipElement && /^(?:mediaContact|personalLink)$/.test(input.id)
            ? { element: chipElement, icon: Array.from(chipElement.classList).filter(name => /^fa[bsr]?$|^fa-/.test(name)).join(' ') } : null;
        const field: Field = { input, layer, icon, networks, row, shown: '', chip };
        fields.set(input, field);
        // Drafts, Restore and tidying on blur set the value from code.
        Object.defineProperty(input, 'value', {
            configurable: true,
            get(this: HTMLInputElement) { return valueOf.get!.call(this); },
            set(this: HTMLInputElement, value: string) {
                valueOf.set!.call(this, value);
                void Promise.resolve().then(() => sync(field));
            }
        });
        for (const type of ['input', 'change', 'focus', 'blur']) input.addEventListener(type, () => sync(field));
        if (typeof ResizeObserver === 'function') {
            const observer = new ResizeObserver(() => place(field));
            observer.observe(input, { box: 'border-box' });
            // A validation message or a row of network buttons above can move this input without resizing it.
            if (input.parentElement) observer.observe(input.parentElement, { box: 'border-box' });
        } else window.addEventListener('resize', () => place(field));
        sync(field);
    }

    function attachAll(): void {
        document.querySelectorAll<HTMLInputElement>(FIELDS).forEach(input => {
            // A browser without what this needs keeps the plain field.
            try {
                attach(input);
            } catch {
                fields.get(input)?.layer.remove();
            }
        });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', attachAll, { once: true });
    else attachAll();
    window.addEventListener('pageshow', () => fields.forEach(sync));
})();
