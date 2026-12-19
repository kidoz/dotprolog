"""Plan and run groups of isolated core ISO replays."""

import argparse
import csv
import os
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

import iso_history as history
from iso_history import ENGINES, MODES, REPLAY

HERE = Path(__file__).resolve().parent
PROJECT = "tests/Integration/Integration.Tests.csproj"


def inventory(directory=HERE):
    source = (directory / "iso_conformance.pl").read_text(encoding="utf-8")
    ids = re.findall(r"^iso_case\(\s*'([^']+)'\s*,", source, re.M)
    if not ids or len(ids) != len(re.findall(r"^iso_case\(", source, re.M)) or len(ids) != len(set(ids)):
        raise ValueError("Missing or duplicate core case ID in iso_conformance.pl")

    clauses = defaultdict(set)
    for case in ids:
        if not history.CASE.fullmatch(case):
            raise ValueError(f"Invalid core case ID {case!r}")
        parts = case.partition("/")[0].split(".")
        for depth in range(1, len(parts) + 1):
            clauses[".".join(parts[:depth])].add(case)

    mapped = set()
    predicates = defaultdict(set)
    with (directory / "evidence.tsv").open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t", quoting=csv.QUOTE_NONE):
            if row["suite"] != "core":
                continue
            cases = row["cases"].split()
            mapped.update(cases)
            # Use named requirement families, never incidental calls in the goal
            # or mentions in prose. Some requirements cover several arities.
            if row["area"] not in ("Part 1 clause 7", "Part 1 clause 8", "Part 1 clause 9"):
                continue
            for indicator in row["requirement"].split(", "):
                match = re.fullmatch(r"`([^`]+)/[0-9]+(?:(?:,|\.\.)[0-9]+)*`(?:: .*)?", indicator)
                if match:
                    name = match[1]
                    if name.startswith("(") and name.endswith(")"):
                        name = name[1:-1]
                    predicates[name.strip("'")].update(cases)
    if mapped != set(ids):
        raise ValueError(f"Core mapping differs from the fixture: {sorted(mapped ^ set(ids))}")
    return ids, clauses, predicates


def select(ids, clauses, predicates, clause_filters, predicate_filters):
    selected = set(ids)
    for kind, groups, filters in (("clause", clauses, clause_filters), ("predicate", predicates, predicate_filters)):
        if not filters:
            continue
        union = set()
        for key in filters:
            if key not in groups:
                raise ValueError(f"Unknown core {kind} {key!r}. Use --groups to list available names.")
            union.update(groups[key])
        selected.intersection_update(union)
    if not selected:
        raise ValueError("No core cases match the combined filters.")
    return [case for case in ids if case in selected]


def run(rows, baseline=None):
    if baseline is None:
        baseline = history.previous(rows)
    prior = history.load(baseline) if baseline else {}
    if baseline and set(rows) - prior.keys():
        raise ValueError(f"Baseline {baseline} does not cover every requested execution")
    print(f"Baseline {baseline}" if baseline else "No previous complete run for this selection.")
    directory = history.start(rows)
    env = dict(os.environ, DOTPROLOG_ISO_GROUP=str(directory / "plan.tsv"))
    env.pop("DOTPROLOG_ISO_CASE_ID", None)
    env.pop("DOTPROLOG_EVIDENCE_DIRECTORY", None)
    command = [
        "dotnet", "test", "--project", PROJECT, "-c", "Release", "--no-ansi", "--output", "Detailed",
        "--minimum-expected-tests", str(len(rows)), "--results-directory", str(directory),
        "--", "--filter-method", REPLAY, "--fail-skips", "on",
        "--report-xunit-xml", "--report-xunit-xml-filename", "xunit.xml",
    ]
    code = subprocess.run(command, cwd=HERE.parents[1], env=env).returncode
    try:
        history.finish(directory, rows, baseline, prior, code)
    except (OSError, ValueError) as error:
        print(f"Incomplete replay, no report published. {error}", file=sys.stderr)
        return code or 1
    return code


def retry(source, ids, preview):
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
    stale = {row[0] for row in rows} - set(ids)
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
    parser.add_argument("--case", help="one stable case ID")
    parser.add_argument("--baseline", type=Path, help="compare with a complete replay directory")
    parser.add_argument("--failed", nargs="?", const="latest", metavar="DIR", help="retry failed routes from DIR or the latest run")
    parser.add_argument("--clause", action="append", help="ID clause and its descendants, e.g. 8.14 (repeatable)")
    parser.add_argument("--predicate", action="append", help="mapped name across arities, e.g. open (repeatable)")
    parser.add_argument("--engine", action="append", choices=ENGINES, help="bytecode or direct IL (default: both)")
    parser.add_argument("--mode", action="append", choices=MODES, help="language mode (default: both)")
    preview = parser.add_mutually_exclusive_group()
    preview.add_argument("--groups", action="store_true", help="show group names and case counts without running")
    preview.add_argument("--list", action="store_true", help="show the execution plan without running")
    args = parser.parse_args(argv)
    try:
        ids, clauses, predicates = inventory()
        if args.failed is not None:
            if args.groups or args.baseline or args.case is not None or args.clause or args.predicate or args.mode or args.engine:
                parser.error("--failed can only be combined with --list")
            return retry(args.failed, ids, args.list)
        if args.baseline and (args.list or args.groups):
            parser.error("--baseline requires an execution")
        if args.case is not None:
            if args.case not in ids:
                parser.error(f"Unknown core case {args.case!r}")
            ids = [args.case]
        cases = select(ids, clauses, predicates, args.clause, args.predicate)
    except (ValueError, OSError) as error:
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
    engines = [engine for engine in ENGINES if not args.engine or engine in args.engine]
    rows = [(case, mode, engine) for case in cases for mode in modes for engine in engines]
    if args.list:
        for row in rows:
            print(*row, sep="\t")
        return 0
    print(f"Selected {len(cases)} core case{'s' if len(cases) != 1 else ''} on {', '.join(engines)} "
          f"in {', '.join(modes)} ({len(rows)} execution{'s' if len(rows) != 1 else ''}).", flush=True)
    try:
        return run(rows, args.baseline)
    except (ValueError, OSError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    sys.exit(main())
