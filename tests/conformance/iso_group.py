"""Plan and run groups of isolated ISO replays."""

import argparse
import csv
import os
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

import iso_history as history
import iso_properties
import iso_regressions
import iso_shrink
from iso_history import COMPARISONS, DIFFERENTIAL_REPLAY, ENGINES, MODES, READER_REPLAY, READER_ROUTES, REPLAY, SUITES

HERE = Path(__file__).resolve().parent
PROJECT = "tests/Integration/Integration.Tests.csproj"


def declarations(directory, filename, predicate, suite):
    source = (directory / filename).read_text(encoding="utf-8")
    prefix = rf"^{predicate}\(\s*"
    pattern = r"'([^']+)'" if suite == "core" else r"([a-z][a-z0-9_]*)"
    ids = re.findall(prefix + pattern + r"\s*,", source, re.M)
    if not ids or len(ids) != len(re.findall(prefix, source, re.M)) or len(ids) != len(set(ids)):
        raise ValueError(f"Missing or duplicate {suite} case ID in {filename}")
    return ids


def references(text):
    # A range can vary a middle component, e.g. 9.4.1.4–9.4.4.4.
    for start, end in re.findall(r"([0-9]+(?:\.[0-9]+)+)(?:–([0-9]+(?:\.[0-9]+)+))?", text):
        if not end:
            yield start
            continue
        parts, last = start.split("."), end.split(".")
        changed = [i for i, pair in enumerate(zip(parts, last)) if pair[0] != pair[1]]
        if len(parts) != len(last) or len(changed) != 1 or int(parts[changed[0]]) > int(last[changed[0]]):
            raise ValueError(f"Unsupported clause range: {start}–{end}")
        index = changed[0]
        for number in range(int(parts[index]), int(last[index]) + 1):
            parts[index] = str(number)
            yield ".".join(parts)


def inventory(directory=HERE, suites=("core",)):
    clauses = defaultdict(set)
    predicates = defaultdict(set)
    mapped = defaultdict(set)

    def link(reference, cases):
        parts = reference.split(".")
        for depth in range(1, len(parts) + 1):
            clauses[".".join(parts[:depth])].update(cases)

    with (directory / "evidence.tsv").open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t", quoting=csv.QUOTE_NONE):
            suite = row["suite"]
            if suite not in suites:
                continue
            cases = [name if suite == "core" else f"{suite}#{name}" for name in row["cases"].split()]
            mapped[suite].update(cases)
            if suite != "core":
                for ref in references(row["ref"]):
                    link(ref, cases)
            # Map families from named requirements, not incidental calls in the goal.
            if row["area"] not in ("Part 1 clause 7", "Part 1 clause 8", "Part 1 clause 9"):
                continue
            for indicator in row["requirement"].split(", "):
                match = re.fullmatch(r"`([^`]+)/[0-9]+(?:(?:,|\.\.)[0-9]+)*`(?:: .*)?", indicator)
                if match:
                    name = match[1]
                    if name.startswith("(") and name.endswith(")"):
                        name = name[1:-1]
                    predicates[name.strip("'")].update(cases)

    # Paired comparisons have their own oracle and never count as independent coverage evidence.
    if "differential" in suites:
        with (directory / "differential.tsv").open(encoding="utf-8", newline="") as stream:
            rows = csv.reader(stream, delimiter="\t", quoting=csv.QUOTE_NONE)
            if next(rows, []) != ["case", "clause", "predicate", "events"]:
                raise ValueError("Invalid differential manifest header")
            for row in rows:
                if len(row) < 4 or not re.fullmatch(r"[0-9]+(?:\.[0-9]+)+", row[1]) or not row[2] or row[3:].count("end") != 1:
                    raise ValueError(f"Invalid differential manifest row {rows.line_num}")
                key = "differential#" + row[0]
                if key in mapped["differential"]:
                    raise ValueError(f"Duplicate differential case: {key}")
                mapped["differential"].add(key)
                link(row[1], [key])
                predicates[row[2]].add(key)

        for key, clause, predicate in iso_regressions.inventory(directory):
            if key in mapped["differential"]:
                raise ValueError(f"Duplicate differential case: {key}")
            mapped["differential"].add(key)
            link(clause, [key])
            predicates[predicate].add(key)

    ids = []
    for suite in SUITES:
        if suite not in suites:
            continue
        if suite == "core":
            names = declarations(directory, "iso_conformance.pl", "iso_case", suite)
            for case in names:
                if not history.CORE_CASE.fullmatch(case):
                    raise ValueError(f"Invalid core case ID: {case!r}")
                link(case.partition("/")[0], [case])
        elif suite in ("review", "boundary"):
            file, predicate = (("strict_iso_review.pl", "iso_review_case") if suite == "review"
                               else ("iso_builtin_boundaries.pl", "boundary_case"))
            names = [f"{suite}#{name}" for name in declarations(directory, file, predicate, suite)]
        else:
            # The manifest supplies IDs for host, profile, reader and paired cases.
            names = sorted(mapped[suite])
        if not names or not all(history.valid_id(name) for name in names):
            raise ValueError(f"Missing or invalid {suite} case IDs")
        if mapped[suite] != set(names):
            raise ValueError(f"{suite} mapping differs from the fixture: {sorted(mapped[suite] ^ set(names))}")
        ids.extend(names)
    return ids, clauses, predicates


def select(ids, clauses, predicates, clause_filters, predicate_filters):
    selected = set(ids)
    for kind, groups, filters in (("clause", clauses, clause_filters), ("predicate", predicates, predicate_filters)):
        if not filters:
            continue
        union = set()
        for key in filters:
            if key not in groups:
                raise ValueError(f"Unknown {kind} in selected suites: {key!r}. Use --groups to list available names.")
            union.update(groups[key])
        selected.intersection_update(union)
    if not selected:
        raise ValueError("No cases match the combined filters.")
    return [case for case in ids if case in selected]


def execute(directory, rows, log=None):
    env = dict(os.environ, DOTPROLOG_ISO_GROUP=str(directory / "plan.tsv"))
    env.pop("DOTPROLOG_ISO_CASE_ID", None)
    env.pop("DOTPROLOG_EVIDENCE_DIRECTORY", None)
    methods = []
    if any(route in ENGINES for _, _, route in rows):
        methods.append(REPLAY)
    if any(route in READER_ROUTES for _, _, route in rows):
        methods.append(READER_REPLAY)
    if any(route in COMPARISONS for _, _, route in rows):
        methods.append(DIFFERENTIAL_REPLAY)
    command = [
        "dotnet", "test", "--project", PROJECT, "-c", "Release", "--no-ansi", "--output", "Detailed",
        "--minimum-expected-tests", str(len(rows)), "--results-directory", str(directory),
        "--", "--filter-method", *methods, "--fail-skips", "on",
        "--report-xunit-xml", "--report-xunit-xml-filename", "xunit.xml",
    ]
    output = {} if log is None else {"stdout": log, "stderr": subprocess.STDOUT}
    return subprocess.run(command, cwd=HERE.parents[1], env=env, **output).returncode


def run(rows, baseline=None, *, promote=False, root=None):
    if baseline is None and root is None:
        baseline = history.previous(rows)
    prior = history.load(baseline) if baseline else {}
    if baseline and set(rows) - prior.keys():
        raise ValueError(f"Baseline {baseline} does not cover every requested execution")
    print(f"Baseline {baseline}" if baseline else "No previous complete run for this selection.")
    directory = history.start(rows, root=root)
    code = execute(directory, rows)
    try:
        history.finish(directory, rows, baseline, prior, code)
    except (OSError, ValueError) as error:
        print(f"Incomplete replay, no report published. {error}", file=sys.stderr)
        return code or 1
    if code == 2 and any(iso_properties.valid(case) for case, _, _ in rows):
        try:
            iso_shrink.reduce_failure(directory, execute, promote=promote)
        except (OSError, ValueError) as error:
            print(f"Could not shrink property failure. {error}", file=sys.stderr)
    return code


def retry(source, preview):
    if source == "latest":
        runs = history.runs()
        if not runs:
            raise ValueError("No previous replay. Run just iso-group first.")
        directory = runs[0]
        if not (directory / "report.json").is_file():
            raise ValueError(f"Latest replay {directory} is incomplete. Specify a complete run directory.")
    else:
        directory = Path(source)
    prior = history.load(directory)
    rows = [row for row, status in prior.items() if status == "failed"]
    fixed = {case for case, _, _ in rows if not iso_properties.valid(case)}
    suites = {case.partition("#")[0] if "#" in case else "core" for case in fixed}
    stale = fixed - set(inventory(suites=suites)[0]) if fixed else set()
    if stale:
        raise ValueError(f"Failed cases missing from the current fixture: {sorted(stale)}")
    if preview:
        for row in rows:
            print(*row, sep="\t")
        return 0
    if not rows:
        print(f"No failed executions in {directory}.")
        return 0
    print(f"Retrying {len(rows)} failed executions from {directory}.")
    return run(rows, directory)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--suite", action="append", choices=(*SUITES, "property", "all"),
                        help="suite to replay (default: core, all selects fixed suites, property runs separately)")
    parser.add_argument("--family", choices=(*iso_properties.FAMILIES, "all"),
                        help="generated property family (default: walk, all selects every family)")
    parser.add_argument("--seed", type=int, help="first 32-bit property seed (default: 0)")
    parser.add_argument("--count", type=int, help="number of property seeds (1–32, default: 16 or 1 with --seed)")
    parser.add_argument("--case", help="stable core ID or suite#name, e.g. review#xor_value")
    parser.add_argument("--baseline", type=Path, help="compare with a complete replay directory")
    parser.add_argument("--shrink", type=Path, metavar="DIR", help="reduce a failed generated property in a saved replay")
    parser.add_argument("--repro", type=Path, metavar="DIR", help="run a saved reduction without changing replay history")
    parser.add_argument("--promote", action="store_true", help="save a confirmed minimal property as a fixed regression")
    parser.add_argument("--limit", type=int, help="maximum smaller programs to try with --shrink")
    parser.add_argument("--failed", nargs="?", const="latest", metavar="DIR", help="retry failed routes from DIR or the latest run")
    parser.add_argument("--clause", action="append", help="ISO clause and its descendants, e.g. 8.14 (repeatable)")
    parser.add_argument("--predicate", action="append", help="mapped name across arities, e.g. open (repeatable)")
    parser.add_argument("--route", "--engine", action="append", choices=(*ENGINES, *READER_ROUTES, *COMPARISONS),
                        help="execution route (matrix needs NativeAOT tools and is the default for property only)")
    parser.add_argument("--mode", action="append", choices=MODES, help="language mode (default: both)")
    preview = parser.add_mutually_exclusive_group()
    preview.add_argument("--groups", action="store_true", help="show group names and case counts without running")
    preview.add_argument("--list", action="store_true", help="show the execution plan without running")
    args = parser.parse_args(argv)
    try:
        if args.shrink or args.repro:
            if (args.failed is not None or args.suite or args.case is not None or args.groups or args.list
                    or args.baseline or args.clause or args.predicate or args.count is not None):
                parser.error("Reduction requires a saved directory without suite or group filters")
            if args.repro:
                if args.shrink or args.family or args.seed is not None or args.mode or args.route or args.limit is not None:
                    parser.error("--repro accepts only a reduction directory")
                return iso_shrink.reproduce(args.repro, execute, promote=args.promote)
            return iso_shrink.reduce_failure(args.shrink, execute, args.seed, args.mode, args.route, args.limit,
                                             family=args.family, promote=args.promote)
        if args.promote and (args.failed is not None or args.list):
            parser.error("--promote needs a property execution, reduction or reproduction")
        if args.limit is not None:
            parser.error("--limit requires --shrink")
        if args.failed is not None:
            if (args.groups or args.baseline or args.case is not None or args.suite or args.clause
                    or args.predicate or args.mode or args.route or args.family or args.seed is not None or args.count is not None):
                parser.error("--failed can only be combined with --list")
            return retry(args.failed, args.list)
        suites = list(dict.fromkeys(args.suite or ["core"]))
        if args.case and "#" in args.case and not args.suite:
            suites = [args.case.partition("#")[0]]
        generated = "property" in suites
        if args.case and "#" not in args.case and len(suites) == 1 and suites[0] in (*SUITES[1:], "property"):
            args.case = f"{suites[0]}#{args.case}"
        seeded = args.family is not None or args.seed is not None or args.count is not None
        if generated:
            if len(suites) != 1 or args.groups or args.clause or args.predicate:
                parser.error("Select the property suite alone by seed or case")
            if args.case is not None and (seeded or not iso_properties.valid(args.case)):
                parser.error("Select a single property case or a seed range")
            ids = [args.case] if args.case else iso_properties.selection(args.seed, args.count, args.family or "walk")
            clauses, predicates = {}, {}
        else:
            if seeded or args.promote:
                parser.error("--family, --seed, --count and --promote require --suite property")
            ids, clauses, predicates = inventory(suites=SUITES if "all" in suites else suites)
        if args.baseline and (args.list or args.groups):
            parser.error("--baseline requires an execution")
        if args.case is not None:
            if args.case not in ids:
                parser.error(f"Unknown case in selected suites: {args.case!r}")
            ids = [args.case]
        cases = select(ids, clauses, predicates, args.clause, args.predicate)
        if args.route:
            cases = [case for case in cases if set(args.route).intersection(history.routes(case))]
            if not cases:
                parser.error("No cases match the selected routes.")
    except (ValueError, OSError) as error:
        if args.repro:
            print(f"Cannot verify reduction. {error}", file=sys.stderr)
            return 3
        parser.error(str(error))

    if args.groups:
        selected = set(cases)
        numbers = sorted(clauses, key=lambda clause: tuple(map(int, clause.split("."))))
        for kind, groups, names in (("clause", clauses, numbers), ("predicate", predicates, sorted(predicates))):
            for name in names:
                if count := len(groups[name] & selected):
                    print(kind, name, count, sep="\t")
        return 0

    modes = [mode for mode in MODES if not args.mode or mode in args.mode]
    requested = args.route or (("matrix",) if generated else (*ENGINES, *READER_ROUTES, "vm-il"))
    rows = [(case, mode, route) for case in cases for mode in modes for route in history.routes(case)
            if route in requested]
    if args.list:
        for row in rows:
            print(*row, sep="\t")
        return 0
    routes = dict.fromkeys(route for _, _, route in rows)
    print(f"Selected {len(cases)} case{'s' if len(cases) != 1 else ''} on {', '.join(routes)} "
          f"in {', '.join(modes)} ({len(rows)} execution{'s' if len(rows) != 1 else ''}).", flush=True)
    try:
        return run(rows, args.baseline, promote=args.promote)
    except (ValueError, OSError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    sys.exit(main())
