// A new tab can inherit an unrelated selection, or no session at all.
// Resolve the public profile link before restoring any athlete-specific draft.
async function resolveEditProfileAthlete() {
    const targets = new URLSearchParams(location.hash.slice(1)).getAll('athlete');
    if (targets.length) {
        const [target] = targets;
        if (!target || targets.length !== 1) return null;
        window.initializeSharedPageData();
        const profiles = await window.getSharedAthletes();
        const profile = window.resolveRememberedAthlete(profiles);
        if (!profile || (profile.AthleteSlug || profile.Name) !== target) return null;
        if (!window.persistSelectedAthlete(profile)) return null;
        return profile;
    }

    let selected;
    try {
        selected = JSON.parse(getSessionItem('selectedAthlete'));
    } catch {
        selected = null;
    }
    if (isValidSelectedAthlete(selected) && !selected.Disqualification) return selected;
    removeSessionItem('selectedAthlete');
    clearProfileDraft();
    return null;
}

// Another page in this tab can switch athletes or replace the draft while the
// browser keeps this editor in history. Reuse the form only if it is still current.
window.addEventListener('pagehide', event => {
    if (!event.persisted || !profileEditorReady) return;
    const keys = ['selectedAthlete', 'tempAthlete', 'tempAthleteEdits'];
    const saved = keys.map(getSessionItem);
    window.addEventListener('pageshow', () => {
        if (keys.every((key, i) => getSessionItem(key) === saved[i])) return;
        // Reload paints a loading state first. A blur or late division list
        // must not let the outgoing editor overwrite the current draft.
        profileEditorReady = false;
        window.LwcInitialView.reload();
    }, { once: true });
});
