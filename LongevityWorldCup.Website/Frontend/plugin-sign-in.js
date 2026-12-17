(() => {
    const button = document.querySelector('button[value="session"]');
    if (!button || document.querySelector('[role="alert"]')) return;
    try {
        const token = localStorage.getItem('lmxAccessToken');
        if (!token) return;
        button.hidden = false;
        button.addEventListener('click', () => { button.form.elements.session.value = token; });
    } catch { /* Private browsing still supports email sign-in. */ }
})();
