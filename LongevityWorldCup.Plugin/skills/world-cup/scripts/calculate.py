"""Score one de-identified blood draw. No network, persistence or third-party imports."""
import json
import math
from pathlib import Path
import sys

MODEL = json.loads(Path(__file__).with_name("model.json").read_text(encoding="utf-8"))
DIFFERENTIALS = {"lymphocyte", "monocyte_percentage", "neutrophil_percentage"}
ALIASES = {"rcdw": "rdw", "ap": "alp", "lymphocyte_percentage": "lymphocyte"}


def normalized(panel):
    units = MODEL["units"]
    if not isinstance(panel, dict) or panel.keys() - units.keys():
        raise ValueError("Use one draw, numeric marker IDs and units only. Remove identifiers and dates.")
    values = {}
    for key, pair in panel.items():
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
            if "wbc" not in panel:
                continue
            wbc, wbc_unit = panel["wbc"]
            if wbc <= 0:
                raise ValueError("Check WBC")
            n = 100 * n / (wbc / units["wbc"][3][wbc_unit])
        if not low <= n <= high:
            raise ValueError(f"Check the value and unit for {key}")
        values[key] = n
    return values


def score(panel):
    values = normalized(panel)
    results = {}
    for clock in ("pheno", "bortz"):
        features = MODEL[clock]
        keys = [ALIASES.get(f["id"], f["id"]) for f in features]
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
            total = age + (alb + alp) + creat + glu + crp + (wbc + lymph + mcv + rdw)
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
        results[clock] = {"biologicalAge": result, "difference": result - values["age"]}
    return results


if __name__ == "__main__":
    try:
        output = MODEL["units"] if sys.argv[1:] == ["--units"] else score(json.load(sys.stdin.buffer))
        print(json.dumps(output, allow_nan=False))
    except (ValueError, KeyError, TypeError, OverflowError) as error:
        print(json.dumps({"error": str(error) if isinstance(error, ValueError) else "Check panel values and units."}))
        sys.exit(2)
