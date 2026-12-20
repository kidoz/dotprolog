"""Run or recheck the complete local ISO campaign from isolated evidence directories."""

import argparse
import json
import os
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import coverage_report
import iso_properties
import iso_random

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tests" / "Integration"))
import conformance_mutations as mutations  # noqa: E402

SWI_FIRST = 2000332884
SWI_COUNT = 256
MATRIX_COUNT = 2
EXECUTION = "Integration.Tests.ExecutionConformanceTests"
SWI_METHOD = "Integration.Tests.SwiDifferentialTests.GeneratedProgramsMatchSwi"
PLANS = {"managed": mutations.FAULTS, "generated": mutations.GENERATED_FAULTS, "plc": mutations.PLC_FAULTS}


def single(parent, pattern):
    paths = list(parent.glob(pattern))
    if len(paths) != 1 or not paths[0].is_dir():
        raise ValueError(f"Expected one {pattern} directory in {parent}")
    return paths[0]


def passed_tests(path, names):
    xml = ET.parse(path)
    assemblies = xml.findall("assembly")
    if len(assemblies) != 1 or assemblies[0].get("errors") != "0":
        raise ValueError(f"Missing assembly or runner errors in {path}")
    rows = list(xml.iter("test"))
    if (len(rows) != len(names) or {t.get("name") for t in rows} != names
            or any(t.get("result") != "Pass" for t in rows)):
        raise ValueError(f"Missing, duplicate, skipped or failed tests in {path}")


def execution_cases():
    names = {f"{EXECUTION}.GeneratedResourceLimitsUnwindAndRecover(native: {native})" for native in (True, False)}
    for mode in mutations.MODES:
        for enabled in (True, False):
            names.add(f"{EXECUTION}.ResourceLimitsUnwindAndRecover(mode: {mode}, directIl: {enabled})")
            names.add(f"{EXECUTION}.OptimizationsPreserveOrderedAnswers(mode: {mode}, indexed: {enabled})")
    return names


def check_swi(directory):
    seeds = range(SWI_FIRST, SWI_FIRST + SWI_COUNT)
    passed_tests(directory / "swi.xml", {f"{SWI_METHOD}(seed: {n})" for n in seeds})
    for n in seeds:
        prefix = directory / "swi" / f"seed-{n}"
        if not prefix.with_suffix(".pl").read_text(encoding="utf-8").strip():
            raise ValueError(f"Missing program for {n}")
        lines = Path(f"{prefix}-swi.txt").read_text(encoding="utf-8").splitlines()
        if len(lines) != 40 or len({line.partition(" ")[0] for line in lines if line}) != 40:
            raise ValueError(f"Incomplete SWI trace for {n}")
        for mode in mutations.MODES:
            for route in ("vm", "il"):
                if Path(f"{prefix}-{mode}-{route}.txt").read_text(encoding="utf-8").splitlines() != lines:
                    raise ValueError(f"SWI mismatch for {n} on {mode}/{route}")
    return {"programs": len(seeds), "queries": len(seeds) * 40, "comparisons": len(seeds) * 40 * 4}


def mutation_score(directory, plan):
    """Require the original exact symptoms and clean controls, including unaffected routes."""
    summary = json.loads((directory / "summary.json").read_text(encoding="utf-8"))
    planned = [fault.name for faults in plan.values() for fault in faults]
    if not planned or summary["planned"] != planned:
        raise ValueError(f"Different mutation plan in {directory}")
    results = summary["results"]
    labels = set()
    for method, faults in plan.items():
        name = method.split(".")[-1]
        cases = [(name + "-baseline", None), *((f.name, f) for f in faults), (name + "-recovery", None)]
        for label, fault in cases:
            labels.add(label)
            expected = "passed" if fault is None else "killed"
            if results.get(label) != expected:
                raise ValueError(f"{label} was {results.get(label, 'unrun')}, expected {expected}")
            # The campaign also checks process exits and binary hashes before assigning status.
            code = 0 if fault is None else 2
            if mutations.classify(directory / (label + ".xml"), code, method, fault) != expected:
                raise ValueError(f"Mutation evidence differs for {label}")
    if labels != set(results):
        raise ValueError(f"Unexpected mutation results in {directory}")
    return {"planned": len(planned), "killed": len(planned), "faults": planned}


def verify(directory):
    names = execution_cases()
    passed_tests(directory / "execution.xml", names)
    swi = check_swi(directory)
    campaigns = {}
    for folder, route, count in (("random", "vm-il", iso_random.DEFAULT_COUNT), ("matrix", "matrix", MATRIX_COUNT)):
        path = single(directory / folder, "campaign-*")
        summary = iso_random.verify(path)
        if (summary["route"] != route or summary["seeds"] != iso_random.seeds(iso_random.DEFAULT_SEED, count)
                or summary != json.loads((path / "summary.json").read_text(encoding="utf-8"))):
            raise ValueError(f"Incomplete or changed {route} campaign")
        campaigns[route] = summary
    scores = {name: mutation_score(single(directory / name, "run-*"), plan) for name, plan in PLANS.items()}
    mapped = single(directory, "iso-coverage.*")
    coverage_report.report(mapped)
    coverage = json.loads((mapped / "coverage" / "summary.json").read_text(encoding="utf-8"))
    return dict(execution_tests=len(names), swi=swi, campaigns=campaigns, mutations=scores, coverage=coverage)


def run(directory):
    env = os.environ.copy()
    for key in ("DOTPROLOG_ISO_GROUP", "DOTPROLOG_ISO_CASE_ID", "DOTPROLOG_PROGRAM_SEED",
                "DOTPROLOG_EVIDENCE_DIRECTORY", "DOTPROLOG_SWI_PROMOTE"):
        env.pop(key, None)
    env.update(MSBUILDDISABLENODEREUSE="1")
    project = ["dotnet", "test", "--project", "tests/Integration/Integration.Tests.csproj", "-c", "Release",
               "--no-ansi", "--results-directory", str(directory), "--", "--fail-skips", "on", "--report-xunit-xml"]
    python = sys.executable

    def stage(name, command, **variables):
        print(f"Running {name}", flush=True)
        with (directory / (name + ".log")).open("w", encoding="utf-8") as log:
            subprocess.run(command, cwd=ROOT, env={**env, **variables}, stdout=log, stderr=subprocess.STDOUT, check=True)

    stage("execution", [*project, "--report-xunit-xml-filename", "execution.xml", "--filter-class", EXECUTION],
          DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS="1", DOTPROLOG_RUN_AOT_TESTS="1")
    for folder, options in (("random", []), ("matrix", ["--route", "matrix", "--count", str(MATRIX_COUNT)])):
        stage(folder, [python, "tests/conformance/iso_random.py", "--output", str(directory / folder), *options])
    stage("swi", [*project, "--report-xunit-xml-filename", "swi.xml", "--filter-method", SWI_METHOD],
          DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS="1", DOTPROLOG_SWI_SEED=str(SWI_FIRST), DOTPROLOG_SWI_COUNT=str(SWI_COUNT),
          DOTPROLOG_SWI_REPORT_DIRECTORY=str(directory / "swi"))
    for name in PLANS:
        options = [] if name == "managed" else ["--" + name]
        stage(name, [python, "tests/Integration/conformance_mutations.py", *options, "--output", str(directory / name)])
    stage("coverage", ["just", "iso-coverage"], DOTPROLOG_COVERAGE_ROOT=str(directory))


def dashboard(directory, result):
    # Use relative links so an extracted campaign can be inspected without a server.
    paths = {}
    for folder, route in (("random", "vm-il"), ("matrix", "matrix")):
        root = single(directory / folder, "campaign-*")
        paths[route] = [single(batch, "run-*").relative_to(directory).as_posix()
                        for batch in sorted(root.glob("batch-*"))]
    mapped = single(directory, "iso-coverage.*")
    paths["coverage"] = (mapped / "coverage" / "index.html").relative_to(directory).as_posix()
    payload = json.dumps(dict(result=result, paths=paths, families=iso_properties.FAMILIES,
                              batch=iso_random.BATCH_SIZE)).replace("<", "\\u003c")
    template = Path(__file__).with_suffix(".html").read_text(encoding="utf-8")
    (directory / "index.html").write_text(template.replace("<!--DATA-->", payload), encoding="utf-8")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify", type=Path, help="recheck existing evidence without running the engines")
    args = parser.parse_args(argv)
    try:
        if args.verify:
            directory = args.verify.resolve()
        else:
            root = ROOT / "artifacts" / "iso-audits"
            root.mkdir(parents=True, exist_ok=True)
            directory = Path(tempfile.mkdtemp(prefix="audit-", dir=root))
            print(f"Audit directory {directory}", flush=True)
            run(directory)
        result = verify(directory)
        output = directory / "audit.json"
        if args.verify and output.exists():
            if json.loads(output.read_text(encoding="utf-8")) != result:
                raise ValueError("Audit summary disagrees with recorded evidence")
        else:
            output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
        dashboard(directory, result)
        print(f"Verified {output}")
        return 0
    except (OSError, ValueError, KeyError, TypeError, ET.ParseError, subprocess.CalledProcessError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    raise SystemExit(main())
