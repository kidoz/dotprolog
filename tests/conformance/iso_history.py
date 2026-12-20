"""Reconcile ISO replay plans with xUnit XML before publishing a comparison."""

import argparse
import csv
import json
import re
import tempfile
import xml.etree.ElementTree as ET
from collections import Counter
from datetime import datetime, timezone
from itertools import zip_longest
from pathlib import Path

import iso_properties

ROOT = Path(__file__).resolve().parents[2] / "artifacts" / "iso-replays"
REPLAY = "Integration.Tests.LocalIsoConformanceTests.ReplayCoreCase"
READER_REPLAY = "Integration.Tests.LocalIsoConformanceTests.ReplayReaderCase"
DIFFERENTIAL_REPLAY = "Integration.Tests.LocalIsoConformanceTests.ReplayDifferentialCase"
MODES = ("StrictIso", "Modern")
ENGINES = ("vm", "il")
READER_ROUTES = ("source", "stream")
COMPARISONS = ("vm-il", "matrix")
SUITES = ("core", "review", "boundary", "host", "profile", "reader", "differential")
CORE_CASE = re.compile(r"[0-9]+(?:\.[0-9]+)+/[a-z][a-z0-9_]*")
NAMED_CASE = re.compile(r"[a-z][a-z0-9_]*")
READER_CASE = re.compile(r"[a-z][a-z0-9-]*\.(?:[A-Za-z0-9._~-]|%[0-9A-F]{2})*")


def routes(case):
    if case.startswith(("differential#", "property#")):
        return COMPARISONS
    return READER_ROUTES if case.startswith("reader#") else ENGINES


def valid_id(case):
    suite, separator, name = case.partition("#")
    if separator:
        if suite == "property":
            return iso_properties.valid(case)
        if suite == "reader":
            return READER_CASE.fullmatch(name) is not None
        return suite in SUITES[1:] and NAMED_CASE.fullmatch(name) is not None
    return CORE_CASE.fullmatch(case) is not None


def start(rows, *, root=None):
    root = ROOT if root is None else root
    root.mkdir(parents=True, exist_ok=True)
    prefix = datetime.now(timezone.utc).strftime("run-%Y%m%dT%H%M%S.%fZ-")
    directory = Path(tempfile.mkdtemp(prefix=prefix, dir=root))
    (directory / "plan.tsv").write_text("".join("\t".join(row) + "\n" for row in rows), encoding="utf-8")
    for _, name, source, events in iso_properties.fixtures(rows):
        (directory / f"{name}.pl").write_text(source, encoding="utf-8")
        (directory / f"{name}.events").write_text("\n".join(events) + "\n", encoding="utf-8")
    print(f"Replay directory {directory}", flush=True)
    return directory


def plan(directory):
    rows = [tuple(line.split("\t")) for line in (directory / "plan.tsv").read_text(encoding="utf-8").splitlines()]
    if not rows or len(set(rows)) != len(rows) or any(
        len(row) != 3 or not valid_id(row[0]) or row[1] not in MODES or row[2] not in routes(row[0]) for row in rows
    ):
        raise ValueError(f"Empty, duplicate or invalid replay plan in {directory}")
    return rows


def test_name(case, mode, route):
    if route in COMPARISONS:
        return f"{DIFFERENTIAL_REPLAY} [{case} {mode} {route}]"
    if route in READER_ROUTES:
        return f"{READER_REPLAY} [{case} {mode} {route}]"
    return f'{REPLAY}(id: "{case}", mode: {mode}, directIl: {route == "il"})'


def paired_events(test, key, result, oracle=None):
    lines = (test.findtext("output") or "").splitlines()
    # A matrix build failure must not mark every selected case as a regression.
    # Preserve the older two-backend format for historical failed replays.
    if oracle is None and not lines and result == "Fail" and key[2] == "vm-il":
        return []
    traces = {"expected": [], "vm": [], "il": []}
    if key[2] == "matrix":
        traces.update(csharp=[], nativeaot=[])
    for line in lines:
        label, _, value = line.partition(" ")
        if label not in traces or not value:
            raise ValueError(f"Missing or invalid differential traces for {key}")
        traces[label].append(value)
    expected = traces["expected"]
    if oracle is not None and expected != iso_properties.mode_events(oracle, key[1]):
        raise ValueError(f"Incorrect property oracle for {key}")
    if (expected.count("end") != 1 or not all(traces.values())
            or (result == "Pass" and any(trace != expected for trace in traces.values()))):
        raise ValueError(f"Differential traces disagree with the reported result for {key}")
    return [(*key, index, *values)
            for index, values in enumerate(zip_longest(*traces.values()), start=1)]


def observed(directory, rows, events=None):
    oracles = {}
    for case, name, source, answers in iso_properties.fixtures(rows):
        if ((directory / f"{name}.pl").read_text(encoding="utf-8") != source
                or (directory / f"{name}.events").read_text(encoding="utf-8").splitlines() != answers):
            raise ValueError(f"Saved property fixture differs from {case}")
        oracles[case] = answers
    return read_results(directory, rows, oracles, events)


def read_results(directory, rows, oracles, events=None):
    # Match the entire emitted test name. An adapter or parameter change must
    # fail visibly instead of assigning an outcome to the wrong execution.
    expected = {test_name(*row): row for row in rows}
    try:
        tree = ET.parse(directory / "xunit.xml")
    except ET.ParseError as error:
        raise ValueError(f"Invalid xUnit XML in {directory}: {error}") from error
    assemblies = tree.findall("assembly")
    if len(assemblies) != 1 or assemblies[0].get("errors") != "0":
        raise ValueError(f"Missing assembly or xUnit runner errors in {directory}")
    results = {}
    for test in tree.iter("test"):
        name = test.get("name")
        key = expected.pop(name, None)
        if key is None:
            raise ValueError(f"Duplicate or unexpected replay result {name!r}")
        result = test.get("result")
        if result not in ("Pass", "Fail") or (test.findtext("failure/message") or "").startswith("FAIL_SKIP"):
            raise ValueError(f"Skipped or invalid replay result for {name}")
        if key[2] in COMPARISONS:
            trace = paired_events(test, key, result, oracles.get(key[0]))
            if events is not None:
                events.extend(trace)
        results[key] = "passed" if result == "Pass" else "failed"
    if expected:
        raise ValueError(f"Missing {len(expected)} replay results including {next(iter(expected))}")
    return {row: results[row] for row in rows}


def runs():
    return sorted(ROOT.glob("run-*/"), reverse=True)


def load(directory, events=None):
    # A partial run has no published report. Recheck the raw evidence before
    # using a saved run to narrow another test invocation.
    try:
        report = json.loads((directory / "report.json").read_text(encoding="utf-8"))
        results = observed(directory, plan(directory), events)
    except (OSError, ValueError) as error:
        raise ValueError(f"Cannot use replay {directory}: {error}") from error
    if not isinstance(report, dict) or report.get("version") != 1 or report.get("results") != records(results):
        raise ValueError(f"Replay report disagrees with the evidence in {directory}")
    return results


def previous(rows):
    # An unrelated filtered run must not displace a baseline for this selection.
    wanted = set(rows)
    for directory in runs():
        if (directory / "report.json").is_file() and set(plan(directory)) == wanted:
            return directory
    return None


def records(results):
    return [dict(case=case, mode=mode, engine=engine, status=status)
            for (case, mode, engine), status in results.items()]


def compare(prior, results):
    changes = []
    for row, status in results.items():
        before = prior.get(row)
        if status == "failed":
            kind = {None: "uncompared-failure", "passed": "regression", "failed": "still-failing"}[before]
        elif before == "failed":
            kind = "fixed"
        else:
            continue
        case, mode, engine = row
        changes.append(dict(case=case, mode=mode, engine=engine, change=kind))
        print(f"{kind}  {case}  {mode}  {engine}")

    counts = Counter(item["change"] for item in changes)
    print(f"{len(results)} executions, {sum(status == 'failed' for status in results.values())} failed. "
          f"{counts['regression']} regressions, {counts['still-failing']} still failing, "
          f"{counts['fixed']} fixed, {counts['uncompared-failure']} failures without a baseline.")
    return changes


def write_traces(directory, events):
    if events:
        with (directory / "traces.tsv").open("w", encoding="utf-8", newline="") as stream:
            writer = csv.writer(stream, delimiter="\t", lineterminator="\n")
            if any(row[2] == "matrix" for row in events):
                writer.writerow(("case", "mode", "route", "event", "expected", "vm", "il", "csharp", "nativeaot"))
                for row in sorted(events):
                    writer.writerow(row if row[2] == "matrix" else (*row, "", ""))
            else:
                writer.writerow(("case", "mode", "event", "expected", "vm", "il"))
                writer.writerows((case, mode, *values) for case, mode, _, *values in sorted(events))


def finish(directory, rows, baseline, prior, exit_code):
    events = []
    results = observed(directory, rows, events)
    # Microsoft.Testing.Platform reports test failures with exit code 2.
    if exit_code != (2 if "failed" in results.values() else 0):
        raise ValueError(f"Test process exit {exit_code} disagrees with xUnit results")
    changes = compare(prior, results)
    write_traces(directory, events)
    summary = dict(version=1, baseline=str(baseline) if baseline else None, results=records(results), changes=changes)
    pending = directory / "report.tmp"
    pending.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    pending.replace(directory / "report.json")


def main(argv=None):
    parser = argparse.ArgumentParser(description="Compare two saved ISO replay directories with identical selections.")
    parser.add_argument("baseline", type=Path)
    parser.add_argument("current", type=Path)
    args = parser.parse_args(argv)
    try:
        prior = load(args.baseline)
        current = load(args.current)
    except ValueError as error:
        parser.error(str(error))
    if prior.keys() != current.keys():
        parser.error("Replay selections differ. Compare runs with the same case IDs, modes and routes.")
    changes = compare(prior, current)
    return int(any(item["change"] == "regression" for item in changes))


if __name__ == "__main__":
    raise SystemExit(main())
