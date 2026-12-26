import { readFileSync, mkdirSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import JSZip from "jszip";

// The public ZIP contains an explicit allowlist. No site config, build caches or user data.
const site = fileURLToPath(new URL("../", import.meta.url));
const plugin = resolve(site, "../LongevityWorldCup.Plugin");
const output = resolve(site, "../.artifacts");
globalThis.window = {};
for (const name of ["pheno-age", "bortz-age"]) {
    const bytes = readFileSync(resolve(site, "wwwroot/js/" + name + ".js"));
    await import("data:text/javascript;base64," + bytes.toString("base64"));
}
const model = {
    units: JSON.parse(readFileSync(resolve(site, "Frontend/clock-units.json"))),
    pheno: window.PhenoAge.biomarkers, bortz: window.BortzAge.features
};
if (model.pheno.length !== 10 || model.bortz.length !== 22) throw Error("Review changed clock definitions");
const zip = new JSZip();
const add = (path, bytes) => zip.file(path, bytes, {createFolders:false, date:new Date("2026-01-01T00:00:00Z")});
const skill = "skills/world-cup/";
for (const path of [".codex-plugin/plugin.json",".mcp.json",skill+"SKILL.md",skill+"scripts/calculate.py",skill+"references/proof-privacy.json"]) {
    add(path,readFileSync(resolve(plugin,path)));
}
add(skill+"scripts/model.json",JSON.stringify(model));
for (const variant of ["", "-dark"]) {
    for (const [name,size] of [["logo",512],["icon",96]]) {
        const asset = "favicon"+variant+"-"+size+"x"+size+".png";
        add("assets/"+name+variant+".png",readFileSync(resolve(site,"wwwroot/assets",asset)));
    }
}
mkdirSync(output,{recursive:true});
const file = resolve(output,"longevity-world-cup.zip");
writeFileSync(file, await zip.generateAsync({type:"nodebuffer",compression:"DEFLATE"}));
console.log(file);
