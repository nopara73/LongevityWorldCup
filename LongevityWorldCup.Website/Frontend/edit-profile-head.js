// The head follows the fields: the flag rides the portrait and the
// motivation reads as the profile's quote, as visitors will see them.
(function () {
    const card = document.querySelector('.edit-profile-card');
    const visual = document.querySelector('.edit-profile-visual');
    const title = document.getElementById('character-title');
    const flagInput = document.getElementById('flagDisplayInput');
    const whyInput = document.getElementById('whyDisplayInput');
    if (!card || !visual || !title || !flagInput || !whyInput) return;
    const quote = document.createElement('p');
    quote.className = 'edit-profile-quote';
    quote.hidden = true;
    title.after(quote);
    const badge = document.createElement('span');
    badge.className = 'edit-profile-flag';
    badge.setAttribute('aria-hidden', 'true');
    badge.hidden = true;
    visual.append(badge);
    const motion = window.matchMedia('(prefers-reduced-motion: no-preference)');
    const settle = { duration: 260, easing: 'cubic-bezier(0.2, 0, 0, 1)' };
    let shownFlag = '';
    let live = false;

    function syncProfileHead() {
        const why = whyInput.value.trim();
        if (quote.textContent !== why) quote.textContent = why;
        quote.hidden = !why;
        const icon = window.LwcFlags?.renderFlagIcon(flagInput.value) || '';
        if (icon === shownFlag) return;
        shownFlag = icon;
        badge.innerHTML = icon;
        badge.hidden = !icon;
        if (live && icon && motion.matches) {
            badge.animate([{ opacity: 0, transform: 'translateY(6px) scale(0.6) rotate(-10deg)' }, { opacity: 1, transform: 'none' }], settle);
        }
    }

    // The portrait settles in when a restore or reset replaces it; a crop
    // already lands with its own flight.
    new MutationObserver(records => {
        if (!live || !motion.matches || !records.some(record => record.attributeName === 'src')) return;
        if (document.querySelector('.lwc-crop-flight')) return;
        visual.querySelector('picture')?.animate([{ transform: 'scale(0.9)', opacity: 0.55 }, { transform: 'none', opacity: 1 }], settle);
    }).observe(visual, { subtree: true, attributes: true, attributeFilter: ['src'] });

    ['input', 'change'].forEach(type => card.addEventListener(type, syncProfileHead));
    // Restores, resets and list picks set values without an input event.
    ['click', 'keydown'].forEach(type => card.addEventListener(type, () => window.setTimeout(syncProfileHead)));
    let frames = 0;
    (function whenEditorReady() {
        if (typeof profileEditorReady !== 'undefined' && profileEditorReady) {
            syncProfileHead();
            window.setTimeout(() => { live = true; }, 400);
        } else if (++frames < 1200) {
            window.requestAnimationFrame(whenEditorReady);
        }
    })();
})();
