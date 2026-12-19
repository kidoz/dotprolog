"""Find the fewest ordered facts preserving a generated program's complete failure."""

import json
import shlex
import shutil
import tempfile
import xml.etree.ElementTree as ET
from dataclasses import replace
from itertools import combinations
from pathlib import Path

import iso_history as history
import iso_properties as properties
import iso_regressions

# Every matrix attempt includes a managed build and a native publish.
DEFAULT_LIMIT = 4
MAX_LIMIT = 126  # Seven facts, excluding both the empty set and the original.


def candidates(program):
    """Enumerate nonempty proper subsequences, shortest first. Positions start at one."""
    seen = set()
    oracle = list(program.events())
    for count in range(1, len(program.facts)):
        for kept in combinations(range(1, len(program.facts) + 1), count):
            facts = tuple(program.facts[i - 1] for i in kept)
            if facts in seen:
                continue
            seen.add(facts)
            smaller = replace(program, facts=facts)
            if list(smaller.events()) == oracle:
                yield kept, smaller


def mismatch(directory, row, events):
    # A host exception or a failing assertion unrelated to CheckTrace is not a reproducer.
    trace = [event for event in events if event[:3] == row]
    for _, _, _, index, expected, *actual in trace:
        if all(value == expected for value in actual):
            continue
        kind = "shared" if len(set(actual)) == 1 else "backend"
        prefix = f"System.InvalidOperationException : {row[0]} {row[1]} event {index} ({kind} mismatch) | "
        test = next(t for t in ET.parse(directory / "xunit.xml").iter("test")
                    if t.get("name") == history.test_name(*row))
        failure = test.find("failure")
        if (failure is not None and failure.get("exception-type") == "System.InvalidOperationException"
                and (failure.findtext("message") or "").startswith(prefix)):
            return trace
        break
    raise ValueError(f"No confirmed differential mismatch for {row}")


def probe(directory, row, program, execute, log=None):
    """Run one isolated case. Never add a candidate to the normal replay history."""
    case, _, _ = row
    name = case.split("#")[1]
    expected = list(program.events())
    (directory / "plan.tsv").write_text("\t".join(row) + "\n", encoding="utf-8")
    (directory / f"{name}.pl").write_text(program.source(name), encoding="utf-8")
    (directory / f"{name}.events").write_text("\n".join(expected) + "\n", encoding="utf-8")
    code = execute(directory, [row], log)
    events = []
    result = history.read_results(directory, [row], {case: expected}, events)[row]
    if code != (2 if result == "failed" else 0):
        raise ValueError(f"Reduction process exit {code} disagrees with xUnit")
    return mismatch(directory, row, events) if result == "failed" else None


def reduce_failure(directory, execute, seed=None, modes=None, routes=None, limit=None, *, family=None, promote=False):
    limit = DEFAULT_LIMIT if limit is None else limit
    if not 1 <= limit <= MAX_LIMIT:
        raise ValueError(f"Reduction limit must be 1–{MAX_LIMIT}")
    events = []
    results = history.load(directory, events)
    failures = [row for row, status in results.items() if status == "failed" and properties.valid(row[0])
                and (family in (None, "all") or properties.identity(row[0])[0] == family)
                and (seed is None or properties.identity(row[0])[1] == seed)
                and (not modes or row[1] in modes) and (not routes or row[2] in routes)]
    if not failures:
        raise ValueError("No matching failed property in this replay")
    row = failures[0]
    target = mismatch(directory, row, events)
    program = properties.from_case(row[0])
    root = Path(tempfile.mkdtemp(prefix="shrink-", dir=directory.resolve()))
    print(f"Shrinking {' '.join(row)} (first of {len(failures)} matching failures) in {root}", flush=True)
    attempts = []

    def attempt(kept, candidate):
        number = len(attempts)
        with tempfile.TemporaryDirectory(dir=root) as tmp, (root / f"attempt-{number}.log").open("w") as log:
            observed = probe(Path(tmp), row, candidate, execute, log)
            same = observed == target
            outcome = "passed" if observed is None else "different"
            attempts.append(dict(kept=kept, outcome="same" if same else outcome))
            if same and number:
                name = row[0].split("#")[1]
                for filename in (f"{name}.pl", f"{name}.events", "plan.tsv", "xunit.xml"):
                    shutil.copyfile(Path(tmp) / filename, root / filename)
                history.write_traces(root, observed)
            return same

    def finish(status):
        report = dict(case=row[0], mode=row[1], route=row[2], status=status, attempts=attempts)
        (root / "reduction.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(f"Reduction {status}. {len(attempts)} isolated runs including the original.")
        return int(status not in ("minimal", "irreducible"))

    if not attempt(tuple(range(1, len(program.facts) + 1)), program):
        return finish("not-reproduced")
    for kept, candidate in candidates(program):
        if len(attempts) - 1 >= limit:
            return finish("limit-reached")
        if attempt(kept, candidate):
            print(f"Kept {len(kept)} of {len(program.facts)} facts. Replay with just iso-repro {shlex.quote(str(root))}")
            status = finish("minimal")
            if promote:
                iso_regressions.save(row, candidate)
            return status
    return finish("irreducible")


def verify_minimum(directory, row, original, program, target):
    """Match the saved search order and fact positions to this version of the generator."""
    report = json.loads((directory / "reduction.json").read_text(encoding="utf-8"))
    case, mode, route = row
    if (not isinstance(report, dict) or report.get("status") != "minimal"
            or (report.get("case"), report.get("mode"), report.get("route")) != (case, mode, route)):
        raise ValueError("Promotion needs a completed minimal reduction for this execution")
    attempts = report.get("attempts")
    first = {"kept": list(range(1, len(original.facts) + 1)), "outcome": "same"}
    if not isinstance(attempts, list) or not attempts or attempts[0] != first:
        raise ValueError("Missing confirmation of the original failure")
    for index, (kept, candidate) in enumerate(candidates(original), 1):
        outcomes = ("same",) if candidate == program else ("passed", "different")
        if index >= len(attempts) or attempts[index] not in [dict(kept=list(kept), outcome=o) for o in outcomes]:
            raise ValueError("Reduction attempts disagree with the generated candidates")
        if candidate == program:
            if len(attempts) != index + 1:
                raise ValueError("Unexpected attempts after the minimal reduction")
            break
    with tempfile.TemporaryDirectory() as tmp:
        history.write_traces(Path(tmp), target)
        if (directory / "traces.tsv").read_text(encoding="utf-8") != (Path(tmp) / "traces.tsv").read_text(encoding="utf-8"):
            raise ValueError("Reduction traces disagree with xUnit")


def reproduce(directory, execute, *, promote=False):
    rows = history.plan(directory)
    if len(rows) != 1 or not properties.valid(rows[0][0]):
        raise ValueError("Expected one reduced property")
    row, = rows
    case, _, _ = row
    name = case.split("#")[1]
    original = properties.from_case(case)
    source = (directory / f"{name}.pl").read_text(encoding="utf-8")
    answers = (directory / f"{name}.events").read_text(encoding="utf-8").splitlines()
    # Only execute code regenerated from the seed, never arbitrary Prolog from a saved directory.
    program = next((w for _, w in candidates(original) if w.source(name) == source), None)
    if program is None or answers != list(program.events()):
        raise ValueError("Reduction disagrees with the generated program or model")
    events = []
    history.read_results(directory, rows, {case: answers}, events)
    target = mismatch(directory, row, events)
    if promote:
        verify_minimum(directory, row, original, program, target)
    with tempfile.TemporaryDirectory() as tmp:
        observed = probe(Path(tmp), row, program, execute)
    if promote and (observed is None or observed == target):
        iso_regressions.save(row, program)
    if observed is None:
        print("Reduced example passed.")
        return 0
    if observed != target:
        print("Reduced example failed with a different trace.")
        return 1
    print("Reproduced the exact recorded failure.")
    return 2
