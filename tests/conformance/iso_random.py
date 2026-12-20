"""Run reproducible nonconsecutive property seeds in bounded, independently replayable batches."""

import argparse
import filecmp
import hashlib
import json
import tempfile
from pathlib import Path

import iso_group
import iso_history as history
import iso_properties as properties

BATCH_SIZE = 16
DEFAULT_SEED = 20261220
DEFAULT_COUNT = 128


def seeds(seed, count):
    if type(seed) is not int or not 0 <= seed <= properties.MAX_SEED:
        raise ValueError("The campaign seed must be an unsigned 32-bit integer.")
    if type(count) is not int or not 1 <= count <= 4096:
        raise ValueError("Select between 1 and 4096 distinct seeds.")
    # A stable sample without replacement, independent of Python's random module.
    selected = {}
    i = 0
    while len(selected) < count:
        digest = hashlib.sha256(f"dotprolog-v1/{seed}/{i}".encode("ascii")).digest()
        selected[int.from_bytes(digest[:4], "big")] = None
        i += 1
    return list(selected)


def batches(seed, count, route):
    if route not in history.COMPARISONS:
        raise ValueError("Invalid property route.")
    sample = seeds(seed, count)
    for start in range(0, count, BATCH_SIZE):
        chunk = sample[start:start + BATCH_SIZE]
        rows = [(f"property#{family}_v1_{n}", mode, route)
                for family in properties.FAMILIES for n in chunk for mode in history.MODES]
        yield f"batch-{start // BATCH_SIZE + 1:04d}", rows


def verify(directory):
    """Rebuild the plan and oracle. A passing subset cannot stand in for the campaign."""
    spec = json.loads((directory / "campaign.json").read_text(encoding="utf-8"))
    if spec.get("version") != 1 or spec.get("families") != list(properties.FAMILIES):
        raise ValueError("Campaign version or families differ.")
    seed, count, route = spec["seed"], spec["count"], spec["route"]
    planned = dict(batches(seed, count, route))
    if {p.name for p in directory.glob("batch-*")} != set(planned):
        raise ValueError("Missing or unexpected campaign batch.")
    events = comparisons = 0
    for name, rows in planned.items():
        runs = list((directory / name).glob("run-*"))
        if len(runs) != 1 or history.plan(runs[0]) != rows:
            raise ValueError(f"{name} must contain exactly the requested plan.")
        trace = []
        results = history.load(runs[0], trace)
        if set(results.values()) != {"passed"}:
            raise ValueError(f"Unsuccessful replay in {name}.")
        with tempfile.TemporaryDirectory() as tmp:
            history.write_traces(Path(tmp), trace)
            if not filecmp.cmp(Path(tmp) / "traces.tsv", runs[0] / "traces.tsv", shallow=False):
                raise ValueError(f"Trace export disagrees with xUnit in {name}.")
        events += len(trace)
        comparisons += len(results)
    return dict(seed=seed, seeds=seeds(seed, count), route=route, batches=len(planned),
                programs=comparisons // len(history.MODES), comparisons=comparisons, events_per_backend=events)


def run(root, seed, count, route):
    plan = list(batches(seed, count, route))
    root.mkdir(parents=True, exist_ok=True)
    directory = Path(tempfile.mkdtemp(prefix="campaign-", dir=root))
    print(f"Campaign directory {directory}", flush=True)
    spec = dict(version=1, seed=seed, count=count, route=route, families=properties.FAMILIES)
    (directory / "campaign.json").write_text(json.dumps(spec, indent=2) + "\n", encoding="utf-8")
    for name, rows in plan:
        code = iso_group.run(rows, root=directory / name)
        if code:
            return code
    summary = verify(directory)
    (directory / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(f"{summary['programs']} programs, {summary['comparisons']} comparisons passed on {route}.")
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seed", type=int, default=DEFAULT_SEED, help="campaign seed, not the first property seed")
    parser.add_argument("--count", type=int, default=DEFAULT_COUNT, help="distinct property seeds per family")
    parser.add_argument("--route", choices=history.COMPARISONS, default="vm-il")
    parser.add_argument("--output", type=Path, default=history.ROOT.parent / "iso-random")
    args = parser.parse_args(argv)
    try:
        return run(args.output, args.seed, args.count, args.route)
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    raise SystemExit(main())
