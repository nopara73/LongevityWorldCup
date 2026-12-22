// A new tab can inherit an unrelated selection, or no session at all.
// Resolve the public profile link before restoring any athlete-specific draft.
async function resolveEditProfileAthlete() {
    const target = new URLSearchParams(location.hash.slice(1)).get('athlete');
    if (target !== null) {
        if (!target) return null;
        const profiles = await window.getSharedAthletes();
        const profile = profiles.find(item => (item.AthleteSlug || item.Name) === target);
        if (!profile || profile.Disqualification || profile.Name !== getLocalItem('selectedAthleteName')?.trim()) return null;
        if (!setSessionItem('selectedAthlete', JSON.stringify(profile))) return null;
        return profile;
    }

    let selected;
    try {
        selected = JSON.parse(getSessionItem('selectedAthlete'));
    } catch {
        selected = null;
    }
    if (isValidSelectedAthlete(selected)) return selected;
    removeSessionItem('selectedAthlete');
    clearProfileDraft();
    return null;
}
