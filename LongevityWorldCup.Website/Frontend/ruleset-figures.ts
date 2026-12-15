// The Ruleset's drawn diagrams (ruleset-figures.css owns the look): a biomarker in the list
// and its row in the diagram light each other up.

(() => {
    // The list and the diagram name the same biomarkers in a different order.
    for (const figure of Array.from(document.querySelectorAll<HTMLElement>(".ruleset-figure"))) {
        const leaves = Array.from(figure.querySelectorAll<HTMLElement>(".rf-leaf[data-term]"));
        const terms = Array.from(figure.parentElement?.querySelectorAll<HTMLElement>(".ruleset-term-list li") ?? []);
        for (const leaf of leaves) {
            const term = terms[Number(leaf.dataset.term)];
            if (!term) continue;
            for (const part of [leaf, term]) {
                part.addEventListener("pointerenter", event => {
                    if (event.pointerType === "touch") return;
                    leaf.classList.add("is-lit");
                    term.classList.add("is-lit");
                });
                part.addEventListener("pointerleave", () => {
                    leaf.classList.remove("is-lit");
                    term.classList.remove("is-lit");
                });
            }
        }
    }
})();
