"""Score one draw without network access. Only --prepare writes a private results file."""
import json
import math
from pathlib import Path
import sys
from tempfile import NamedTemporaryFile

MODEL = json.loads(Path(__file__).with_name("model.json").read_text(encoding="utf-8"))
DIFFERENTIALS = {"lymphocyte", "monocyte_percentage", "neutrophil_percentage"}
ALIASES = {"rcdw": "rdw", "ap": "alp", "lymphocyte_percentage": "lymphocyte"}


def unique_panel(pairs):
    if len(dict(pairs)) != len(pairs):
        raise ValueError("Duplicate result. Use one draw and one value per marker.")
    return dict(pairs)


def normalized(panel):
    units = MODEL["units"]
    if not isinstance(panel, dict) or panel.keys() - units.keys():
        raise ValueError("Use one draw, numeric marker IDs and units only. Remove identifiers and dates.")
    values = {}
    for key in units:
        if key not in panel:
            continue
        pair = panel[key]
        if not isinstance(pair, list) or len(pair) != 2:
            raise ValueError(f"Expected [value, unit] for {key}")
        value, unit = pair
        if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value):
            raise ValueError(f"Expected a finite number for {key}")
        _, low, high, divisors = units[key]
        if not isinstance(unit, str) or unit not in divisors:
            raise ValueError(f"Check {key} unit. Choose from {list(divisors)}")
        n = value / divisors[unit]
        if key == "hba1c" and unit != "mmol/mol":
            if unit.startswith("eAG"):
                n = (n * (18.018 if unit == "eAG mmol/L" else 1) + 46.7) / 28.7
            n = 10.929 * (n - 2.15)
        if key in DIFFERENTIALS and unit != "%":
            if "wbc" not in values:
                continue
            n = 100 * n / values["wbc"]
        if not low <= n <= high:
            raise ValueError(f"Check the value and unit for {key}")
        values[key] = n
    return values


def clock_keys(clock):
    return [ALIASES.get(f["id"], f["id"]) for f in MODEL[clock]]


def prepare(panel, clock):
    """Emit only the selected clock's uncapped measurements in website units."""
    values = normalized(panel)
    required = set(clock_keys(clock)) | {"wbc"}
    required.discard("age")
    if not required.issubset(values):
        raise ValueError("Complete this clock's panel from one draw before preparing results.")
    lines = [f"LWC/1 {clock}"]
    for key, (_, _, _, units) in MODEL["units"].items():
        if key in required:
            lines.append(f"{key} {values[key]:.15g} {next(iter(units))}")
    return "\n".join(lines) + "\n"


def score(panel, details=False):
    values = normalized(panel)
    results = {}
    for clock in ("pheno", "bortz"):
        features = MODEL[clock]
        keys = clock_keys(clock)
        missing = [k for k in dict.fromkeys(keys + ["wbc"]) if k not in values]
        if missing:
            results[clock] = {"missing": missing}
            continue
        terms = []
        for key, f in zip(keys, features):
            v = values[key]
            if key in ("monocyte_percentage", "neutrophil_percentage"):
                v = values["wbc"] * v / 100
            if "cap" in f:
                ceiling = f.get("capMode") == "ceiling" if clock == "bortz" else key in ("albumin", "lymphocyte")
                v = (min if ceiling else max)(v, f["cap"])
            if clock == "bortz":
                terms.append(((math.log(v) if f["isLog"] else v) - f["mean"]) * f["baaCoeff"])
            else:
                terms.append((math.log(v / 10) if key == "crp" else v) * f["coeff"])
        if clock == "pheno":
            # Match the site's ordering by domain, including the original final transformation.
            age, alb, creat, glu, crp, wbc, lymph, mcv, rdw, alp = terms
            domains = dict(liver=alb + alp, kidney=creat, metabolic=glu, inflammation=crp,
                           immune=wbc + lymph + mcv + rdw)
            total = age
            for contribution in domains.values():
                total += contribution
            gamma = 0.0076927
            mortality = 1 - math.exp(-math.exp(total - 19.9067) * (math.exp(gamma * 120) - 1) / gamma)
            if mortality in (0, 1):
                raise ValueError("Unable to calculate pheno age. Check units.")
            result = 141.50225 + math.log(-0.00553 * math.log(1 - mortality)) / 0.090165
        else:
            total = 0
            for term in terms:
                total += term
            result = values["age"] + 10 * total
        result = max(0, result)
        difference = result - values["age"]
        if not details:
            results[clock] = {"biologicalAge": result, "difference": difference}
            continue
        # Match the public calculation responses only on explicit request. The
        # derived counts and domain scores stay in the host, never in a rank query.
        record = {"biologicalAge": result, "biologicalAgeDifference": difference,
                  "paceOfAging": result / values["age"]}
        if clock == "pheno":
            record["domainContributions"] = {k: v * (1 / 0.090165) for k, v in domains.items()}
        else:
            record.update(biologicalAgeAcceleration=10 * total,
                          derivedMonocyteCount10e9L=values["wbc"] * values["monocyte_percentage"] / 100,
                          derivedNeutrophilCount10e9L=values["wbc"] * values["neutrophil_percentage"] / 100)
        results[clock] = record
    return results


if __name__ == "__main__":
    try:
        args = sys.argv[1:]
        if args == ["--units"]:
            print(json.dumps(MODEL["units"]))
        elif not args or args == ["--details"]:
            print(json.dumps(score(json.load(sys.stdin.buffer, object_pairs_hook=unique_panel),
                                   details=bool(args)), allow_nan=False))
        elif args in (["--prepare", "pheno"], ["--prepare", "bortz"]):
            panel = json.load(sys.stdin.buffer, object_pairs_hook=unique_panel)
            text = prepare(panel, args[1])
            # Only a fresh file in the host's chosen working directory. Never put
            # the measurements on stdout or reuse an existing download.
            with NamedTemporaryFile("w", prefix=f"lwc-{args[1]}-", suffix=".txt",
                                    dir=Path.cwd(), encoding="utf-8", newline="\n", delete=False) as output:
                output.write(text)
            print(json.dumps({"file": Path(output.name).name}))
        else:
            raise ValueError("Use --units, --details, --prepare pheno, --prepare bortz or no arguments.")
    except OSError:
        print(json.dumps({"error": "Could not prepare the file in this environment."}))
        sys.exit(2)
    except (json.JSONDecodeError, UnicodeError, RecursionError):
        print(json.dumps({"error": "Expected one de-identified panel."}))
        sys.exit(2)
    except (ValueError, KeyError, TypeError, OverflowError) as error:
        print(json.dumps({"error": str(error) if isinstance(error, ValueError) else "Check panel values and units."}))
        sys.exit(2)
