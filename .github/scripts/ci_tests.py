"""Partition discovered tests, then require every method on exactly one runner.

Coverage is merged by source line and branch identity, never by averaging rates.
Only timings are cached; a stale cache cannot change the discovered test set.
"""
import argparse
from collections import Counter, defaultdict
import copy
import json
from pathlib import Path
import re
import tarfile
import xml.etree.ElementTree as ET


def plan_tests(names, timings, count, revision, class_collections=None, queued=0):
    cases = Counter(name.strip() for name in names if name.strip())
    if not cases or count < 1:
        raise ValueError("No tests discovered or invalid shard count")
    if queued < 0:
        raise ValueError("Invalid number of queued shards")
    for name in cases:
        if not re.fullmatch(r"[\w.+`]+", name):
            raise ValueError(f"Unsupported fully qualified test name: {name}")
    weights = {}
    measured = set()
    for name, discovered in cases.items():
        previous = timings.get(name, {})
        if not isinstance(previous, dict):
            previous = {}
        seconds = previous.get("seconds")
        if not isinstance(seconds, (float, int)) or not 0 < seconds < 86400:
            seconds = discovered
        else:
            measured.add(name)
        weights[name] = max(.001, seconds)
    shards = [dict(index=i, methods=[], estimatedSeconds=0) for i in range(count + queued)]
    primary = shards[:count]
    # xUnit serializes each named collection within a runner. Balance its work
    # across runners; use total time to break ties and balance ungrouped tests.
    class_collections = class_collections or {}
    collection_seconds = defaultdict(lambda: [0.0] * len(shards))
    for name in sorted(cases, key=lambda name: (-weights[name], name)):
        collection = class_collections.get(name.rpartition(".")[0], "")
        loads = collection_seconds[collection]
        # Give the first slots to finish a small batch of known browser work.
        # Target 1/8 of a full shard to leave room for the next runner's setup.
        # Rank by projected load so a long method cannot monopolize a short batch.
        def finish(shard):
            i = shard["index"]
            scale = 1 if i < count else 8
            return ((loads[i] + weights[name]) * scale,
                    (shard["estimatedSeconds"] + weights[name]) * scale, i)

        can_queue = name in measured and collection.startswith("Browser workload ")
        shard = min(shards if can_queue else primary, key=finish)
        shard["methods"].append(name)
        shard["estimatedSeconds"] += weights[name]
        loads[shard["index"]] += weights[name]
    if any(not shard["methods"] for shard in primary):
        raise ValueError("An empty shard would hide a discovery/planning error")
    # With a cold timing cache all work stays in the initial wave.
    shards = [shard for shard in shards if shard["methods"]]
    return dict(revision=revision, shards=shards, discoveredMethods=len(cases))


def write_plan(plan, directory):
    directory.mkdir(parents=True, exist_ok=True)
    (directory / "plan.json").write_text(json.dumps(plan, indent=2) + "\n")
    for shard in plan["shards"]:
        settings = ET.Element("RunSettings")
        configuration = ET.SubElement(settings, "RunConfiguration")
        ET.SubElement(configuration, "TestCaseFilter").text = "|".join(
            "FullyQualifiedName=" + name for name in shard["methods"])
        ET.ElementTree(settings).write(directory / f"shard-{shard['index']}.runsettings",
                                       encoding="utf-8", xml_declaration=True)


def seconds(value):
    hours, minutes, rest = value.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(rest)


def read_results(path, coverage_file=None):
    root = ET.parse(path).getroot()
    definitions = {}
    for test in root.findall(".//{*}UnitTest"):
        method = test.find("{*}TestMethod")
        definitions[test.attrib["id"]] = method.attrib["className"].split(",")[0] + "." + method.attrib["name"]
    results = []
    for result in root.findall(".//{*}UnitTestResult"):
        results.append(dict(method=definitions[result.attrib["testId"]],
                            id=result.attrib["testId"],
                            executionId=result.attrib["executionId"],
                            name=result.attrib["testName"], outcome=result.attrib["outcome"],
                            seconds=seconds(result.attrib.get("duration", "0:0:0"))))
    if not results:
        raise ValueError(f"No executed tests in {path}")

    # A method can still be present after losing one of its data rows.
    # VSTest records an entry per execution, even for a shared theory ID.
    entries = Counter((entry.get("testId"), entry.get("executionId"))
                      for entry in root.findall("{*}TestEntries/{*}TestEntry"))
    if entries != Counter((row["id"], row["executionId"]) for row in results):
        raise ValueError(f"Test entries do not match recorded executions in {path}")

    summaries = root.findall("{*}ResultSummary")
    if len(summaries) != 1:
        raise ValueError(f"Expected one test run summary in {path}")
    summary = summaries[0]
    if summary.get("outcome") != "Completed":
        raise ValueError(f"Test run failed, skipped or aborted in {path} (outcome: {summary.get('outcome')})")
    if any(info.get("outcome") in {"Error", "Failed", "Aborted"} for info in summary.findall(".//{*}RunInfo")):
        raise ValueError(f"Test runner reported an error in {path}")
    counters = summary.findall("{*}Counters")
    if len(counters) != 1:
        raise ValueError(f"Expected one set of test counters in {path}")
    counts = counters[0].attrib
    expected = dict.fromkeys(("total", "executed", "passed"), str(len(results)))
    if {key: value for key, value in counts.items() if value != "0"} != expected:
        raise ValueError(f"Test counters do not match {len(results)} passing executions in {path}: {counts}")

    if coverage_file is not None:
        # VSTest stores attachments under <run>/In/<host>. Compare the file
        # already found in the artifact, never open a path supplied by the TRX.
        links = [link.get("href", "").replace("\\", "/") for link in summary.findall(".//{*}UriAttachment/{*}A")]
        coverage_links = [link for link in links if link.split("/")[-1] == "coverage.json"]
        # Older MSBuild timing seeds wrote an unattached file at the shard root.
        if coverage_links or coverage_file != "coverage.json":
            deployment = root.find("{*}TestSettings/{*}Deployment")
            run = deployment.get("runDeploymentRoot") if deployment is not None else None
            if not run or len(coverage_links) != 1 or coverage_file != f"{run}/In/{coverage_links[0]}":
                raise ValueError(f"Expected this run's coverage attachment in {path}")
    return results


def verify_results(plan, reports):
    planned = [name for shard in plan["shards"] for name in shard["methods"]]
    if len(planned) != len(set(planned)) or len(planned) != plan["discoveredMethods"]:
        raise ValueError("The plan omitted a method or assigned it to multiple runners")
    if set(reports) != {shard["index"] for shard in plan["shards"]}:
        raise ValueError("Missing or unexpected shard reports")
    identities = set()
    timings = defaultdict(lambda: dict(seconds=0, cases=0))
    for shard in plan["shards"]:
        results = reports[shard["index"]]
        actual = {result["method"] for result in results}
        if actual != set(shard["methods"]):
            raise ValueError(f"Shard {shard['index']} did not execute its exact planned methods: "
                             f"missing={set(shard['methods']) - actual}; extra={actual - set(shard['methods'])}")
        for result in results:
            # Deferred data rows can share both testId and a truncated name.
            # TRX executionId identifies the actual execution record; the
            # disjoint method plan prevents overlap between runners.
            identity = result["executionId"]
            if identity in identities:
                raise ValueError(f"Duplicate test execution: {identity}")
            identities.add(identity)
            if result["outcome"] != "Passed":
                raise ValueError(f"Test failed, skipped or aborted: {result['name']} ({result['outcome']})")
            timing = timings[result["method"]]
            timing["seconds"] += max(.001, result["seconds"])
            timing["cases"] += 1
    return len(identities), dict(timings)


def merge_coverage(reports):
    merged = {}
    for report in reports:
        if not report:
            raise ValueError("Empty coverage report")
        for module, documents in report.items():
            for document, classes in documents.items():
                for class_name, methods in classes.items():
                    target = merged.setdefault(module, {}).setdefault(document, {}).setdefault(class_name, {})
                    for method, observed in methods.items():
                        if method not in target:
                            target[method] = copy.deepcopy(observed)
                            continue
                        combined = target[method]
                        for line, hits in observed["Lines"].items():
                            combined["Lines"][line] = combined["Lines"].get(line, 0) + hits
                        branches = {branch_key(branch): branch for branch in combined["Branches"]}
                        for branch in observed["Branches"]:
                            key = branch_key(branch)
                            if key in branches:
                                branches[key]["Hits"] += branch["Hits"]
                            else:
                                branches[key] = copy.deepcopy(branch)
                        combined["Branches"] = list(branches.values())
    return merged


def branch_key(branch):
    return tuple(branch[key] for key in ("Line", "Offset", "EndOffset", "Path", "Ordinal"))


def coverage_totals(coverage):
    lines, branches = [], []
    for documents in coverage.values():
        for classes in documents.values():
            for methods in classes.values():
                for method in methods.values():
                    lines.extend(method["Lines"].values())
                    branches.extend(branch["Hits"] for branch in method["Branches"])
    if not lines:
        raise ValueError("Coverage contains no source lines")
    return dict(linesValid=len(lines), linesCovered=sum(hits > 0 for hits in lines),
                branchesValid=len(branches), branchesCovered=sum(hits > 0 for hits in branches))


def latest_attempt(directory, name):
    # Partial reruns retain successful jobs from earlier attempts. Keep that
    # evidence, but never let an older result hide a failed/incomplete retry.
    candidates = [(0, directory / name)] if (directory / name).is_dir() else []
    for folder in directory.glob(name + "-attempt-*"):
        match = re.fullmatch(re.escape(name) + r"-attempt-([1-9][0-9]*)", folder.name)
        if not match or not folder.is_dir():
            raise ValueError(f"Invalid attempt artifact: {folder}")
        candidates.append((int(match[1]), folder))
    if not candidates:
        raise ValueError(f"Missing artifact: {name}")
    return max(candidates, key=lambda candidate: candidate[0])[1]


def extract_seed_plan(directory, output):
    # Read only this known member, without extracting untrusted archive paths.
    # download-artifact flattens a single match, even when selected by pattern.
    archive = directory / "ci-build.tgz"
    if archive.is_file():
        if any(folder.is_dir() for folder in directory.glob("ci-build*")):
            raise ValueError("Flat and named build artifacts cannot be mixed")
    else:
        archive = latest_attempt(directory, "ci-build") / "ci-build.tgz"
    with tarfile.open(archive, "r:gz") as build:
        member = build.getmember(".artifacts/ci-tests/plan.json")
        if not member.isfile():
            raise ValueError("Seed test plan must be a regular file")
        plan = json.load(build.extractfile(member))
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(plan))


def aggregate(plan, directory, output):
    reports, coverage = {}, {}
    website = "LongevityWorldCup.Website.dll"
    for shard in plan["shards"]:
        folder = latest_attempt(directory, f"test-results-{shard['index']}")
        files = list(folder.rglob("coverage.json"))
        if len(files) != 1:
            raise ValueError(f"Expected one coverage.json in {folder}, found {len(files)}")
        reports[shard["index"]] = read_results(folder / "tests.trx", files[0].relative_to(folder).as_posix())
        coverage[folder] = json.loads(files[0].read_text())
        if not coverage[folder].get(website):
            raise ValueError(f"Missing website coverage in {folder}")
    total, timings = verify_results(plan, reports)
    merged = merge_coverage(coverage.values())
    totals = coverage_totals(merged)
    if not coverage_totals({website: merged[website]})["linesCovered"]:
        raise ValueError("No website lines executed in combined coverage")
    # Every runner uses the same instrumented build. The merge takes the union
    # of line and branch identities, so even equal-sized, different sets fail.
    for folder, report in coverage.items():
        observed = coverage_totals(report)
        if any(observed[key] != totals[key] for key in ("linesValid", "branchesValid")):
            raise ValueError(f"Source lines or branches missing from coverage in {folder}")
    output.mkdir(parents=True, exist_ok=True)
    (output / "coverage.json").write_text(json.dumps(merged))
    (output / "timings.json").write_text(json.dumps(timings))
    (output / "verification.json").write_text(json.dumps(dict(
        revision=plan["revision"], passed=total, methods=plan["discoveredMethods"],
        shards=len(reports), coverage=totals), indent=2) + "\n")
    summary = ("## .NET test coverage\n\n"
               f"- Tests: **{total:,} passed**, across {len(reports)} isolated runners\n"
               f"- All {plan['discoveredMethods']:,} discovered methods executed in their assigned shard\n"
               f"- Line coverage: {totals['linesCovered'] / totals['linesValid']:.1%}\n"
               f"- Branch coverage: {totals['branchesCovered'] / max(1, totals['branchesValid']):.1%}\n")
    (output / "summary.md").write_text(summary)
    print(summary)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    partition = commands.add_parser("plan")
    partition.add_argument("--discovery", type=Path, required=True)
    partition.add_argument("--timings", type=Path)
    partition.add_argument("--collections", type=Path)
    partition.add_argument("--output", type=Path, required=True)
    partition.add_argument("--revision", required=True)
    partition.add_argument("--shards", type=int, default=4)
    partition.add_argument("--queued-shards", type=int, default=0)
    report = commands.add_parser("aggregate")
    report.add_argument("--plan", type=Path, required=True)
    report.add_argument("--results", type=Path, required=True)
    report.add_argument("--output", type=Path, required=True)
    seed = commands.add_parser("extract-seed-plan")
    seed.add_argument("--builds", type=Path, required=True)
    seed.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.command == "plan":
        timings = {}
        if args.timings and args.timings.exists():
            try:
                timings = json.loads(args.timings.read_text())
                if not isinstance(timings, dict):
                    timings = {}
            except (OSError, ValueError):
                print("Ignoring unreadable optional timing cache; all discovered tests remain included")
        collections = json.loads(args.collections.read_text(encoding="utf-8-sig")) if args.collections else {}
        plan = plan_tests(args.discovery.read_text(encoding="utf-8-sig").splitlines(),
                          timings, args.shards, args.revision, collections, args.queued_shards)
        write_plan(plan, args.output)
        print(f"Assigned {plan['discoveredMethods']} discovered methods to {len(plan['shards'])} shards")
        measured = sum(name in timings for shard in plan["shards"] for name in shard["methods"])
        print(f"Measured durations available for {measured} methods")
    elif args.command == "extract-seed-plan":
        extract_seed_plan(args.builds, args.output)
    else:
        aggregate(json.loads(args.plan.read_text()), args.results, args.output)


if __name__ == "__main__":
    main()
