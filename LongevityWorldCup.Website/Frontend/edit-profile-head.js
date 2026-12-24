// Use the same normalized fields as comparison, draft recovery and submission.
window.LwcEditProfileHead = (() => {
    const badge = document.querySelector('.edit-profile-flag');
    const quote = document.querySelector('.edit-profile-quote');
    const text = document.createTextNode('');
    quote.append(text);

    const motion = window.matchMedia('(prefers-reduced-motion: no-preference)');
    const settle = { duration: 260, easing: 'cubic-bezier(0.2, 0, 0, 1)' };
    let shownFlag;
    let shownIcon = '';

    function update({ Flag, Why }) {
        if (text.data !== Why) {
            text.data = Why;
            quote.hidden = !Why;
        }
        if (shownFlag === Flag) return;

        const first = shownFlag === undefined;
        shownFlag = Flag;
        const icon = window.LwcFlags.renderFlagIcon(Flag, 'portrait-flag-icon');
        if (icon === shownIcon) return;
        shownIcon = icon;
        badge.innerHTML = icon;
        badge.hidden = !icon;
        if (!first && icon && motion.matches) {
            badge.animate([{ opacity: 0, transform: 'translateY(6px) scale(0.6) rotate(-10deg)' }, { opacity: 1, transform: 'none' }], settle);
        }
    }

    function restorePortrait(image) {
        if (!motion.matches) return;
        image.closest('picture').animate([{ transform: 'scale(0.9)', opacity: 0.55 }, { transform: 'none', opacity: 1 }], settle);
    }

    return { update, restorePortrait };
})();
