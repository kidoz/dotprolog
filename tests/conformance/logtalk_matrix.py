"""Join the four Part 1 reports by source and upstream ID, preserving every route."""

import argparse
import csv
import json
from collections import Counter
from pathlib import Path

ROUTES = ("generated-csharp", "generated-to-consulted", "consulted-to-generated")


def read_report(directory, name, backend):
    path = directory / f"logtalk-iso-{name}.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    if data.pop("backend") != backend:
        raise ValueError(f"{path} expected backend {backend}")
    # File enumeration varies by checkout. Keep conditional declarations as a multiset.
    data["cases"].sort(key=lambda case: json.dumps(case, sort_keys=True))
    return data


def matrix(directory):
    baseline = read_report(directory, "conformance", "consulted")
    direct = read_report(directory, "direct-il", "direct-il")
    if baseline != direct:
        raise ValueError("Consulted and direct IL ISO reports differ")
    counts = Counter(row["status"] for row in baseline["cases"])
    if counts != {"passed": 762, "upstream-disabled": 29, "not-applicable": 10, "audit-only": 1}:
        raise ValueError(f"Unexpected Logtalk inventory {counts}")

    def executable(report):
        return {
            (row["source"], row["id"]): row
            for row in report["cases"] if row["status"] == "passed"
        }

    cases = executable(baseline)
    if len(cases) != counts["passed"]:
        raise ValueError("Duplicate executable source and ID")
    topics = json.loads(Path(__file__).with_name("logtalk_topics.json").read_text(encoding="utf-8"))
    fixtures = {source.removesuffix("/tests.lgt") for source, _ in cases}
    if fixtures != topics.keys():
        raise ValueError(f"Review Part 1 fixture topics {sorted(fixtures ^ topics.keys())}")

    columns = {"managed/consulted": cases, "managed/direct-il": executable(direct)}
    rid = None
    for deployment, name in (("managed", "generated"), ("nativeaot", "generated-aot")):
        report = read_report(directory, name, "generated-csharp")
        if any(report[key] != baseline[key] for key in ("repository", "tag", "commit")):
            raise ValueError(f"{name} uses a different Logtalk revision")
        if (report["deployment"], report["mode"], report["double_quotes"]) != (deployment, "strict-iso", "codes"):
            raise ValueError(f"Unexpected {name} configuration")
        if rid is not None and report["rid"] != rid:
            raise ValueError("Generated reports target different platforms")
        rid = report["rid"]
        routes = {route: {} for route in ROUTES}
        for row in report["cases"]:
            route = row["route"]
            key = row["source"], row["id"]
            if route not in routes or key not in cases or key in routes[route]:
                raise ValueError(f"Unexpected or duplicate {name} result {route} {key}")
            if row["expectation"] != cases[key]["expectation"] or row["status"] != "passed" or "failure" in row:
                raise ValueError(f"Incorrect {name} result {row}")
            routes[route][key] = row
        for route, results in routes.items():
            missing = cases.keys() - results.keys()
            if missing:
                raise ValueError(f"Missing {name} result {route} {min(missing)}")
            columns[f"{deployment}/{route}"] = results
        total = len(cases) * len(ROUTES)
        if report["summary"] != {"total": total, "passed": total, "failed": 0}:
            raise ValueError(f"Incorrect {name} summary")

    # Only complete, independently checked runs produce a combined inventory.
    with (directory / "logtalk-iso-matrix.csv").open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output)
        writer.writerow(["case", "part1_fixture_topic", "expectation", *columns])
        for key in sorted(cases):
            source, identifier = key
            topic = topics[source.removesuffix("/tests.lgt")]
            writer.writerow([
                f"{source}#{identifier}", topic, cases[key]["expectation"],
                *(results[key]["status"] for results in columns.values()),
            ])
    print(f"{len(cases)} executable cases across {len(columns)} paths, {len(fixtures)} fixtures")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, nargs="?", default=Path("artifacts"))
    matrix(parser.parse_args().directory)
