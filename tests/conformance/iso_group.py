"""Plan and run groups of isolated core ISO replays."""

import argparse
import csv
import os
import re
import subprocess
import sys
import tempfile
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
PROJECT = "tests/Integration/Integration.Tests.csproj"
REPLAY = "Integration.Tests.LocalIsoConformanceTests.ReplayCoreCase"
MODES = ("StrictIso", "Modern")
ENGINES = ("vm", "il")


def inventory(directory=HERE):
    source = (directory / "iso_conformance.pl").read_text(encoding="utf-8")
    ids = re.findall(r"^iso_case\(\s*'([^']+)'\s*,", source, re.M)
    if not ids or len(ids) != len(re.findall(r"^iso_case\(", source, re.M)) or len(ids) != len(set(ids)):
        raise ValueError("Missing or duplicate core case ID in iso_conformance.pl")

    clauses = defaultdict(set)
    for case in ids:
        if not re.fullmatch(r"[0-9]+(?:\.[0-9]+)+/[a-z][a-z0-9_]*", case):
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


def run(rows):
    # The plan is private to this process tree. Keep individual tests discoverable
    # by xUnit without passing thousands of filters on the command line.
    with tempfile.TemporaryDirectory(prefix="dotprolog-iso-group-") as directory:
        path = Path(directory) / "replay.tsv"
        path.write_text("".join("\t".join(row) + "\n" for row in rows), encoding="utf-8")
        env = dict(os.environ, DOTPROLOG_ISO_GROUP=str(path))
        env.pop("DOTPROLOG_ISO_CASE_ID", None)
        env.pop("DOTPROLOG_EVIDENCE_DIRECTORY", None)
        command = [
            "dotnet", "test", "--project", PROJECT, "-c", "Release", "--no-ansi", "--output", "Detailed",
            "--minimum-expected-tests", str(len(rows)), "--", "--filter-method", REPLAY, "--fail-skips", "on",
        ]
        return subprocess.run(command, cwd=HERE.parents[1], env=env).returncode


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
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
        cases = select(ids, clauses, predicates, args.clause, args.predicate)
    except ValueError as error:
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
    print(f"Replaying {len(cases)} core cases on {', '.join(engines)} in {', '.join(modes)} "
          f"({len(rows)} executions).", flush=True)
    return run(rows)


if __name__ == "__main__":
    sys.exit(main())
