import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { basename, join } from "node:path";

// These imports are resolved by the browser, outside HTML asset versioning.
// Hash the finished dependencies before the site hashes the importing script.
export const scriptImports = new Map([
    ["bioage-rank-preview.js", ["./biomarker-labels.js"]],
    ["lab-review.js", ["./biomarker-labels.js"]],
    ["web-push-worker.js", ["/js/web-push-sync.js"]],
    ["proof-helpers.js", ["./athlete-status.js", "./pdf.min.js", "./pdf.worker.min.js"]],
    ["proof-censor.js", ["./proof-helpers.js"]]
]);

export function versionScriptImports(outputRoot, name, bytes) {
    const imports = scriptImports.get(name);
    if (!imports) return bytes;

    let source = bytes.toString("utf8");
    for (const path of imports) {
        const specifier = `'${path}'`;
        if (source.split(specifier).length !== 2) throw new Error(`Expected one ${specifier} in ${name}.`);
        const asset = readFileSync(join(outputRoot, basename(path)));
        const version = createHash("sha256").update(asset).digest("hex").slice(0, 16);
        source = source.replace(specifier, `'${path}?v=${version}'`);
    }
    return Buffer.from(source);
}
