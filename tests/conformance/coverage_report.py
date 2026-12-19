"""Compare the checked-in evidence map with results from one fresh CI run."""

import argparse
import csv
import json
import sys
from collections import Counter, defaultdict
from pathlib import Path

import iso_tracker_check
import logtalk_matrix

HERE = Path(__file__).resolve().parent
MODES = ("StrictIso", "Modern")
MIXED = ("mixedSwiModules", "mixedSwiGrammars", "mixedGrammarUpdates")
PROGRAM_ROUTES = ("consulted", "direct-il", "generated-csharp", "nativeaot")
RULE_ROUTES = ("preparation", "generated-csharp-preparation", "nativeaot-preparation")
LOGTALK = {
    "conformance": "managed/consulted",
    "direct-il": "managed/direct-il",
    "generated": "managed",
    "generated-aot": "nativeaot",
}


def expanded_error(variables, expansion):
    return ("subsumes_term(threw(error(type_error(callable,_),_)), Result), "
            "Result = threw(error(type_error(callable,Expansion),_)), "
            f"term_variables(Expansion,{variables}), Expansion == {expansion}")


# Pin the complete alternative checked by IndependentPartsTests, including
# the culprit and variable sharing. A changed upstream result needs review.
DIFFERENCES = {
    ("moduleExamples", "swi/meta_predicate/qualify/118"): "Result == success, X == m2:m1:x",
    ("grammarRules", "logtalk/dcgs_graphic_02"): "predefined predicate",
    ("grammarRules", "logtalk/dcgs_bypass_02"): "accepted at preparation",
    ("grammarExamples", "logtalk/phrase_3_06"): expanded_error("[Input,Rest]", "(1,Input=Rest)"),
    ("grammarExamples", "logtalk/phrase_3_07"): expanded_error("[Token,Mid,Rest]", "([]=[Token|Mid],1,Mid=Rest)"),
    **{("grammarExamples", f"logtalk/phrase_3_{n}"):
       expanded_error("[Input,Token,Rest]", "([Input]=[Token|Rest];1,[Input]=Rest)") for n in ("08", "09")},
    **{("grammarExamples", f"logtalk/phrase_3_{n}"):
       f"subsumes_term(threw(error(existence_error(procedure,{name}/2),_)), Result)"
       for n, name in (("11", "foo"), ("13", "foo"), ("15", "{}"))},
}


def routes(suite, case, mode):
    if suite.startswith("logtalk/"):
        yield "managed/consulted"
        yield "managed/direct-il"
        for host in ("managed", "nativeaot"):
            for route in logtalk_matrix.ROUTES:
                yield f"{host}/{route}"
    elif suite == "extensions":
        if mode == "StrictIso":
            yield from ("reject-consult", "reject-csharp", "reject-il")
        else:
            yield from PROGRAM_ROUTES
    elif suite in ("profiles", "loading", "modules", "grammars"):
        yield from PROGRAM_ROUTES
    elif suite in ("sourceReject", "moduleReject", "grammarReject"):
        yield from ("consult", "csharp", "il")
    elif suite == "grammarRules":
        if mode == "StrictIso" or (suite, case) in DIFFERENCES:
            yield from RULE_ROUTES
    elif suite in MIXED or suite in ("moduleExamples", "grammarExamples"):
        # The independent suite repeats only documented differences in Modern
        # on the four single-backend paths. Both modes run every mixed pair.
        if suite not in MIXED and (mode == "StrictIso" or (suite, case) in DIFFERENCES):
            yield from PROGRAM_ROUTES
        for backend in ("direct-il", "generated-csharp", "nativeaot"):
            for direction in ("generated-to-consulted", "consulted-to-generated"):
                yield f"{backend}/{direction}"
    elif suite == "reader":
        yield "source"
        yield "stream"
    elif suite == "profile" and case == "goal_directive" and mode == "StrictIso":
        # Both front ends must reject this directive before its output can occur.
        yield from ("managed-vm", "reject-il")
    elif suite in ("review", "boundary", "host", "profile"):
        yield from ("managed-vm", "managed-il")
    elif suite == "core":
        yield from ("managed-vm-codes", "managed-il-codes")
    elif suite == "index":
        for variant in ("original", "renamed"):
            for backend in ("managed-vm", "managed-il", "nativeaot-il"):
                for setting in ("linear", "indexed"):
                    yield f"{backend}-{setting}-{variant}"
            # The generated C# emitter always enables first-argument indexing.
            for host in ("managed", "nativeaot"):
                yield f"{host}-csharp-indexed-{variant}"
    elif suite == "behavior" and case == "malformed":
        yield from ("reject-consult", "reject-csharp", "reject-il", "reject-plc")
    elif suite in ("behavior", "effects"):
        if suite == "behavior":
            yield "nativeaot-il"
        elif case in ("stop_zero", "stop_status"):
            yield from ("managed-plc", "nativeaot-plc")
        for host, compiler in (("managed", "il"), ("managed-runner", "csharp"), ("nativeaot-runner", "csharp")):
            for caller in ("vm", compiler):
                for provider in ("vm", compiler):
                    yield f"{host}-{caller}-to-{provider}"
    else:
        raise ValueError(f"Unknown suite {suite}")


def classification(area, ref, status):
    if status in ("Optional", "N/A"):
        return status
    if area == "Implementation defined documentation" or ref in ("5.1 d", "5.4", "4.1 d, 4.5"):
        return "documentation"
    if ref.endswith("editorial items"):
        return "editorial"
    if area.startswith("Corrigenda") and ref in ("Cor.1 7.9.2", "Cor.1 8.10.3.4"):
        return "superseded"
    if ref == "7.9.2 e":
        return "unreachable"
    return "executable"


def inventory(manifest=HERE / "evidence.tsv"):
    tracker = iso_tracker_check.check()
    keys = {(area.split(":")[0], ref, title): (area, ref, title) for area, ref, title in tracker}
    if len(keys) != len(tracker):
        raise ValueError("Ambiguous tracker area abbreviation")
    links = defaultdict(set)
    with manifest.open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t", quoting=csv.QUOTE_NONE):
            key = row["area"], row["ref"], row["requirement"]
            if key not in keys or not row["cases"].split():
                raise ValueError(f"Stale or empty mapping {key}")
            mapped = links[keys[key]]
            for case in row["cases"].split():
                link = row["suite"], case
                if link in mapped:
                    raise ValueError(f"Duplicate mapping {key} {link}")
                mapped.add(link)

    # Deduplicate executions when one probe exercises several requirements.
    plan = set()
    rows = []
    for key, profiles in tracker.items():
        area, ref, title = key
        for mode, (status, notes) in zip(MODES, profiles):
            kind = classification(area, ref, status)
            if kind == "documentation":
                notes = "docs/reference/iso-processor-characteristics.md " + notes
            elif kind in ("superseded", "editorial"):
                notes = "docs/reference/iso-conformance-tracker.md#corrigenda-1-2-and-3 " + notes
            ids = []
            for suite, case in sorted(links[key]):
                # The same probes exercise Modern extensions, but only StrictIso
                # has a requirement to provide a strictly conforming mode.
                if ref in ("5.1 e", "4.1 e") and kind == "N/A":
                    continue
                if suite.startswith("logtalk/") and mode == "Modern":
                    continue
                if kind not in ("executable", "Optional"):
                    raise ValueError(f"Unexpected execution for {kind} {key}")
                paths = list(routes(suite, case, mode))
                if paths:
                    ids.append(f"{suite}#{case}")
                    plan.update((suite, case, mode, route) for route in paths)
            rows.append((mode, area, ref, title, status, kind, " ".join(ids), notes))
    if not plan:
        raise ValueError("Empty execution plan")
    return rows, plan


def read_results(path):
    # A terminated process can leave an incomplete file. Keep results from the
    # other hosts and let reconciliation list every absent execution.
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return {}
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        print(f"Unreadable report {path}: {error}", file=sys.stderr)
        return {}


def independent_status(row, key):
    if row["failure"] is not None or row["exclusion"] is not None:
        return "failed"
    expected = DIFFERENCES.get(key[:2])
    if expected is not None:
        if row["status"] == "different" and row["difference"] == expected:
            return "expected-difference"
    elif row["status"] == "passed" and row["difference"] is None:
        return "passed"
    return "failed"


def independent_results(data):
    for mode, section, label in (("StrictIso", "results", "strictIso"), ("Modern", "modernRecheck", "modern")):
        for row in data.get(section, []):
            path = row["path"]
            if path == "excluded":
                continue
            suite = "moduleExamples" if row["part"] == 2 else "grammarExamples"
            if path in RULE_ROUTES:
                suite = "grammarRules"
            key = suite, row["id"], mode, path
            valid = row["part"] in (2, 3) and (path in PROGRAM_ROUTES or (row["part"] == 3 and path in RULE_ROUTES))
            yield key, independent_status(row, key) if valid else "failed"

        for part, group, suite in ((2, "mixedModules", "moduleExamples"), (3, "mixedGrammars", "grammarExamples")):
            for row in data.get(group, {}).get(label, []):
                key = suite, row["id"], mode, row["path"]
                valid = row["part"] == part and row["path"] not in PROGRAM_ROUTES
                yield key, independent_status(row, key) if valid else "failed"


def observed(directory):
    for path in sorted((directory / "evidence").glob("*.txt")):
        suite, mode, route = path.stem.split("-", 2)
        for case in path.read_text(encoding="utf-8").splitlines():
            yield (suite, case, mode, route), "passed"

    data = read_results(directory / "iso-parts2-3.json")
    yield from independent_results(data)
    for suite in MIXED:
        for mode, label in zip(MODES, ("strictIso", "modern")):
            for row in data.get(suite, {}).get(label, []):
                status = row["status"]
                if row.get("failure") or row.get("expected") is None or row.get("actual") != row["expected"]:
                    status = "failed"
                yield (suite, row["id"], mode, row["path"]), status

    # Read individual results even when the existing matrix gate rejected a partial run.
    for name, prefix in LOGTALK.items():
        data = read_results(directory / f"logtalk-iso-{name}.json")
        for row in data.get("cases", []):
            if row["status"] in ("audit-only", "upstream-disabled", "not-applicable"):
                continue
            suite = "logtalk/" + row["source"].removesuffix("/tests.lgt")
            route = prefix + "/" + row["route"] if name.startswith("generated") else prefix
            yield (suite, row["id"], "StrictIso", route), "failed" if row.get("failure") else row["status"]


def reconcile(plan, results):
    if not plan:
        raise ValueError("Empty execution plan")
    actual = {}
    for key, status in results:
        if key not in plan:
            actual[key] = "unexpected"
        elif key in actual:
            actual[key] = "duplicate"
        else:
            actual[key] = status
    return [(*key, actual.get(key, "missing")) for key in sorted(plan | actual.keys())]


def write_csv(path, columns, rows):
    with path.open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output)
        writer.writerow(columns)
        writer.writerows(rows)


def expected_status(suite, case):
    return "expected-difference" if (suite, case) in DIFFERENCES else "passed"


def matches_expectation(row):
    return row[-1] == expected_status(*row[:2])


def requirement_results(rows, results):
    # One case can support several requirements. Join on the named case and
    # profile, keeping repeated clause numbers separate and all routes intact.
    by_case = defaultdict(list)
    for suite, case, mode, route, status in results:
        if status != "unexpected":
            by_case[mode, f"{suite}#{case}"].append((suite, case, route, status, expected_status(suite, case)))
    for mode, area, ref, title, tracker, kind, cases, notes in rows:
        checks = [check for name in cases.split() for check in by_case[mode, name]]
        counts = Counter()
        for _, _, _, status, expected in checks:
            counts[status if status == expected else "gaps"] += 1
        if not checks:
            outcome = "unmapped" if kind == "executable" else "not-planned"
        elif counts["gaps"]:
            outcome = "gap"
        elif counts["expected-difference"]:
            outcome = "expected-difference"
        else:
            outcome = "passed"
        yield dict(mode=mode, area=area, ref=ref, requirement=title, tracker_status=tracker,
                   kind=kind, result=outcome, cases=len(cases.split()), routes=len({c[2] for c in checks}),
                   planned=len(checks), passed=counts["passed"],
                   differences=counts["expected-difference"], gaps=counts["gaps"],
                   tracker_notes=notes, checks=checks)


def write_report(out, rows, results, problem):
    requirements = list(requirement_results(rows, results))
    fields = ("mode", "area", "ref", "requirement", "tracker_status", "kind", "result",
              "cases", "routes", "planned", "passed", "differences", "gaps", "tracker_notes")
    write_csv(out / "requirement-results.csv", fields,
              ([entry[key] for key in fields] for entry in requirements))
    write_csv(out / "requirement-executions.csv",
              (*fields[:4], "suite", "case", "route", "status", "expected_status"),
              ((entry["mode"], entry["area"], entry["ref"], entry["requirement"], *check)
               for entry in requirements for check in entry["checks"]))

    # Count distinct executions before joining. Stray routes have no requirement.
    totals = Counter({"passed": 0, "expected-difference": 0, "gaps": 0})
    unexpected = []
    for row in results:
        if row[-1] == "unexpected":
            unexpected.append(row)
        totals[row[-1] if matches_expectation(row) else "gaps"] += 1
    summary = dict(problem=problem, executions=totals, unexpected=unexpected,
                   required={mode: Counter(r["result"] for r in requirements
                                           if r["mode"] == mode and r["kind"] == "executable")
                             for mode in MODES})
    (out / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    # Reports must open offline, including from file://. Never interpolate
    # tracker text or test names into HTML or executable JavaScript.
    payload = json.dumps(dict(**summary, requirements=requirements),
                         separators=(",", ":")).replace("<", "\\u003c")
    template = (HERE / "coverage_report.html").read_text(encoding="utf-8")
    (out / "index.html").write_text(template.replace("<!--DATA-->", payload), encoding="utf-8")


def report(directory):
    out = directory / "coverage"
    out.mkdir(parents=True, exist_ok=True)
    rows, plan = inventory()
    columns = ("mode", "area", "ref", "requirement", "tracker_status", "kind", "mapped_cases", "tracker_notes")
    write_csv(out / "requirements.csv", columns, rows)
    unmapped = [row for row in rows if row[5] == "executable" and not row[6]]
    write_csv(out / "unmapped.csv", columns, unmapped)
    for mode in MODES:
        executable = [row for row in rows if row[0] == mode and row[5] == "executable"]
        mapped = sum(bool(row[6]) for row in executable)
        print(f"{mode}: {mapped}/{len(executable)} required rows have mapped evidence, {len(executable)-mapped} unmapped")

    results = reconcile(plan, observed(directory))
    failed = [row for row in results if not matches_expectation(row)]
    columns = ("suite", "case", "mode", "route", "status")
    write_csv(out / "executions.csv", columns, results)
    write_csv(out / "execution-gaps.csv", columns, failed)
    print(f"{len(plan)} planned executions, {dict(Counter(row[-1] for row in results))}")
    problem = None
    if failed:
        suite, case, mode, route, status = failed[0]
        problem = (f"{len(failed):,} execution gaps. The first is {suite}#{case} "
                   f"on {mode} · {route} ({status}). See execution-gaps.csv.")
    elif unmapped:
        problem = f"Missing evidence for {len(unmapped)} required tracker row(s). See unmapped.csv."
    else:
        # A mismatched upstream revision or host configuration invalidates an
        # otherwise complete set of observations. Keep the report for diagnosis.
        try:
            logtalk_matrix.matrix(directory)
        except (ValueError, KeyError, OSError, TypeError) as error:
            problem = f"Logtalk matrix rejected: {error}"
    write_report(out, rows, results, problem)
    print(f"Requirement report: {out / 'index.html'}")
    if problem:
        raise SystemExit(problem)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, nargs="?", default=Path("artifacts"))
    report(parser.parse_args().directory)
