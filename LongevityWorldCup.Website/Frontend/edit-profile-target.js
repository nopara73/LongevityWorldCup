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
