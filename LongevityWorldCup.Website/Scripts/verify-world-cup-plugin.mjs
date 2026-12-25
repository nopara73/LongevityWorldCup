import "./package-world-cup-plugin.mjs";
import assert from "node:assert/strict";
import { readFileSync, writeFileSync, mkdirSync, unlinkSync } from "node:fs";
import { resolve } from "node:path";
import { spawnSync } from "node:child_process";
import JSZip from "jszip";

const out = resolve("../.artifacts");
const zip = await JSZip.loadAsync(readFileSync(resolve(out, "longevity-world-cup.zip")), {checkCRC32: true});
// Root plugin.json selects the portable parser, which rejects the required MCP auth extension.
assert.equal(zip.file("plugin.json"), null);
assert.equal(zip.file("mcp.json"), null);
const manifest = JSON.parse(await zip.file(".codex-plugin/plugin.json").async("string"));
assert.equal(manifest.skills, "./skills/");
assert(zip.file("skills/world-cup/SKILL.md"));
assert.equal(manifest.mcpServers, "./.mcp.json");
assert.equal(manifest.interface.category, "Data & Analytics");
const {capabilities} = manifest.interface;
assert(Array.isArray(capabilities) && capabilities.length > 0 && capabilities.length <= 20);
assert(capabilities.every(label => typeof label === "string" && label.trim() && label.length <= 120));
for (const [name,limit] of Object.entries({displayName:30,shortDescription:30,longDescription:4000,developerName:80})) {
    const text = manifest.interface[name];
    assert(text?.trim() && text.length <= limit, name + " is missing or too long");
}
const prompts = manifest.interface.defaultPrompt;
assert(prompts.length <= 3 && new Set(prompts).size === prompts.length);
assert(prompts.every(p => p.length > 0 && p.length <= 128));
for (const name of ["logo", "logoDark", "composerIcon", "composerIconDark"])
    assert(zip.file(manifest.interface[name].slice(2)));
const cases = manifest.extensions["com.openai"].review.test_cases;
assert.equal(cases.positive.length, 5);
assert.equal(cases.negative.length, 3);
assert.deepEqual(JSON.parse(await zip.file(manifest.mcpServers.slice(2)).async("string")), {
    mcpServers: {
        "world-cup": {
            url: "https://longevityworldcup.com/mcp",
            extensions: {"com.openai": {auth: {type:"none"}}}
        }
    }
});
const policy = "skills/world-cup/references/proof-privacy.json";
assert.equal(await zip.file(policy).async("string"), readFileSync(resolve("../LongevityWorldCup.Plugin", policy), "utf8"));
assert(!Object.keys(zip.files).some(path => path.includes("process-athlete-applications")));

const work = resolve(out, "plugin-test");
mkdirSync(work, {recursive:true});
for (const name of ["calculate.py","model.json"])
    writeFileSync(resolve(work,name), await zip.file("skills/world-cup/scripts/"+name).async("nodebuffer"));
const units = JSON.parse(readFileSync(resolve(work,"model.json"))).units;
const example = [45.5,44,79,5.2,1,6,30,89,13,62,4.5,5,0.89,35,21,4.3,6,54,19,45,74,31,1.4];
const base = Object.fromEntries(Object.keys(units).map((key,i) => [key, example[i]]));
const panel = v => Object.fromEntries(Object.entries(v).map(([id,n])=>[id,[n,Object.keys(units[id][3])[0]]]));
function invoke(input, args, expected = 0) {
    const proc = spawnSync(process.env.PYTHON || "python", ["-I","calculate.py", ...args],
        {cwd:work, input, encoding:"utf8", timeout:10000});
    if (proc.error) throw proc.error;
    assert.equal(proc.status, expected, proc.stderr || proc.stdout);
    return proc.stdout;
}
function run(data, expected = 0) {
    return JSON.parse(invoke(JSON.stringify(data), [], expected));
}
function check(values, input = panel(values)) {
    const output = run(input);
    const details = JSON.parse(invoke(JSON.stringify(input),["--details"]));
    const v = values;
    const p = [v.age,v.albumin,v.creatinine,v.glucose,Math.log(v.crp/10),v.wbc,v.lymphocyte,v.mcv,v.rdw,v.alp];
    const b = [v.age,v.albumin,v.alp,v.urea,v.cholesterol,v.creatinine,
        v.cystatin_c,v.hba1c,v.crp,v.ggt,v.rbc,v.mcv,v.rdw,v.wbc*v.monocyte_percentage/100,
        v.wbc*v.neutrophil_percentage/100,v.lymphocyte,v.alt,v.shbg,v.vitamin_d,v.glucose,v.mch,v.apoa1];
    const pheno = window.PhenoAge.calculatePhenoAge(p);
    const bortz = window.BortzAge.calculateBortzAge(b);
    const near = (a,b) => assert(Math.abs(a-b)<1e-9);
    for (const [key,score] of Object.entries({pheno,bortz})) {
        assert.deepEqual(Object.keys(output[key]),["biologicalAge","difference"]);
        near(output[key].biologicalAge,score);
        near(output[key].difference,score-v.age);
        near(details[key].biologicalAge,score);
        near(details[key].biologicalAgeDifference,score-v.age);
        near(details[key].paceOfAging,score/v.age);
    }
    for (const domain of ["Liver","Kidney","Metabolic","Inflammation","Immune"])
        near(details.pheno.domainContributions[domain.toLowerCase()],window.PhenoAge["calculate"+domain+"PhenoAgeContributor"](p));
    near(details.bortz.biologicalAgeAcceleration,window.BortzAge.calculateBAA(b));
    near(details.bortz.derivedMonocyteCount10e9L,b[13]);
    near(details.bortz.derivedNeutrophilCount10e9L,b[14]);
}
check(base);
for (const albumin of [53.999,54,54.001,62]) check({...base,albumin});
check({...base,age:20,creatinine:39,glucose:4,crp:0.01,rdw:10,wbc:3,lymphocyte:63,alt:40,vitamin_d:135});
check({...base,age:1,creatinine:160,albumin:60,glucose:4,crp:.001,rdw:10,alt:40,vitamin_d:135});
check({...base,age:80,creatinine:123,glucose:8,crp:12,albumin:38,ggt:130,apoa1:2,urea:10});
const converted = panel(base);
Object.assign(converted, {
    wbc:[6000,"cells/µL"],lymphocyte:[1800,"cells/µL"],monocyte_percentage:[0.36,"10⁹/L"],
    neutrophil_percentage:[3.24,"10³/µL"],albumin:[4.4,"g/dL"], glucose:[5.2*18.016,"mg/dL"],
    creatinine:[79*.0113,"mg/dL"], crp:[.1,"mg/dL"], urea:[4.5*2.801,"BUN mg/dL"],
    hba1c:[35/10.929+2.15,"%"], vitamin_d:[74*.4,"ng/mL"], apoa1:[140,"mg/dL"]
});
check(base,converted);
for (const [scale,unit] of [[1,"eAG mg/dL"],[18.018,"eAG mmol/L"]])
    check(base,{...converted,hba1c:[((35/10.929+2.15)*28.7-46.7)/scale,unit]});
const {urea, ...short} = converted;
assert.deepEqual(run(short).bortz.missing,["urea"]);
assert(Number.isFinite(run(short).pheno.biologicalAge));
// A complete Amateur draw can be scored and ranked before any Pro-only values arrive.
const amateur = Object.fromEntries(Object.entries(panel(base)).slice(0,10));
const amateurScore = run(amateur);
assert.deepEqual(amateurScore.pheno, run(panel(base)).pheno);
assert.equal(amateurScore.bortz.missing.length, 13);
assert.deepEqual(run({...amateur,age:undefined}).pheno.missing, ["age"]);
assert.deepEqual(run({...amateur,crp:undefined}).pheno.missing, ["crp"]);
for (const invalid of [[],[short,short],{birthDate:"invalid"},{wbc:[0,"10⁹/L"]},{albumin:[4.2,"?"]},{age:[true,"years"]}])
    assert(run(invalid,2).error);
// Test the actual ZIP to catch stale coefficients, stray fields and unit drift.
assert.deepEqual(JSON.parse(invoke("", ["--units"])),units);
function prepare(source, clock) {
    const response = JSON.parse(invoke(JSON.stringify(source),["--prepare",clock]));
    assert.deepEqual(Object.keys(response),["file"]);
    assert.match(response.file, new RegExp("^lwc-" + clock + "-[a-z0-9_]+[.]txt$"));
    const path = resolve(work,response.file);
    try { return readFileSync(path,"utf8"); }
    finally { unlinkSync(path); }
}
for (const clock of ["pheno","bortz"]) {
    const source = {...converted, albumin:[5.6,"g/dL"]};
    const text = prepare(source,clock);
    const [header, ...rows] = text.trim().split("\n");
    assert.equal(header,"LWC/1 "+clock);
    const expected = Object.keys(units).slice(1,clock === "pheno" ? 10 : 23);
    assert.deepEqual(rows.map(row=>row.split(" ")[0]),expected);
    for (const row of rows) {
        const [id,value,unit] = row.split(" ");
        assert.equal(unit,Object.keys(units[id][3])[0]);
        assert(Math.abs(Number(value)-(id === "albumin" ? 56 : base[id])) < 1e-10, row);
    }
    assert.equal(prepare({...source,age:undefined},clock),text);
}
for (const input of [short, {...converted, date:"2026-05-05"}, {...converted, id:"person"}, [converted, converted]]) {
    const error = invoke(JSON.stringify(input),["--prepare","bortz"],2);
    assert(!error.includes("person") && !error.includes("2026-05-05") && !error.includes("LWC/1"));
}
assert.match(invoke('{"albumin":[43,"g/L"],"albumin":[45,"g/L"]}', [], 2),/Duplicate result/);
console.log("Verified package, scoring parity, conversions, caps, partial panels, private text export and rejected inputs.");
