"""Cross-check the live ISO tracker tables. Behavioral probes run separately."""

import json
import re
from collections import Counter
from pathlib import Path

REFERENCE = Path(__file__).resolve().parents[2] / "docs/reference"
GAP = re.compile(r"\bGAP-(\d+)(?: to GAP-(\d+))?")


def section(document, start, end):
    _, found_start, remainder = document.partition(f"\n{start}\n")
    content, found_end, _ = remainder.partition(f"\n{end}\n")
    if not found_start or not found_end:
        raise SystemExit(f"Missing section boundaries: {start}, {end}")
    return content


def gaps(text):
    return {
        number
        for first, last in GAP.findall(text)
        for number in range(int(first), int(last or first) + 1)
    }


def fields(line):
    # Table separators are padded. A Prolog list tail can contain a literal bar.
    return [cell.strip() for cell in line[2:-1].split(" | ")]


def check():
    iso = (REFERENCE / "iso-conformance-tracker.md").read_text(encoding="utf-8")
    modern = (REFERENCE / "modern-mode-tracker.md").read_text(encoding="utf-8")
    register = section(iso, "## Gap register", "## Current regression index")
    index = section(iso, "## Current regression index", "## Requirement checklists")
    checklist = section(iso, "## Requirement checklists", "## Implementation recheck")
    overrides = section(modern, "## Requirements that differ from StrictIso", "## Recheck evidence")

    findings = [fields(line) for line in register.splitlines() if line.startswith("| GAP-")]
    ids = [int(row[0].removeprefix("GAP-")) for row in findings]
    if not ids or sorted(ids) != list(range(1, len(ids) + 1)):
        raise SystemExit("Expected unique, consecutive register IDs starting at GAP-01")
    unresolved = {
        number for number, row in zip(ids, findings)
        if not row[-1].startswith(("Fixed ", "Reopened and fixed ", "Closed:"))
    }
    evidence = "\n".join(
        fields(row)[0] for row in index.splitlines() if row.startswith("| GAP-") and fields(row)[-1]
    )
    for name, text in [("regression index", evidence), ("checklist", checklist)]:
        missing = set(ids) - gaps(text)
        unknown = gaps(text) - set(ids)
        if missing or unknown:
            raise SystemExit(f"{name}: missing {sorted(missing)}, unknown {sorted(unknown)}")

    statuses = {}
    requirements = {}
    outstanding = set()
    strict = Counter()
    for line in checklist.splitlines():
        if line.startswith("### "):
            area = line[4:]
        elif line.startswith("| ") and not line.startswith("| Ref |"):
            ref, title, status, notes = fields(line)
            key = area, ref, title
            if key in requirements:
                raise SystemExit(f"Duplicate tracker requirement: {key}")
            requirements[key] = status, notes
            if status in {"Partial", "Missing"}:
                active = gaps(notes) & unresolved
                if not active:
                    raise SystemExit(f"No open finding for {area}, {ref}")
                outstanding.update(active)
            # Some clauses have several requirements. Only unique keys can be overridden.
            statuses.setdefault((area, ref), []).append(status)
            strict[status] += 1

    if outstanding != unresolved:
        raise SystemExit(f"Open findings absent from outstanding rows: {sorted(unresolved - outstanding)}")

    # A fixture topic identifies a section, which may contain several checklist rows.
    sections = {
        number for area, ref in statuses if area.startswith("Part 1 clause ")
        for number in re.findall(r"\b[5-9](?:\.\d+)+\b", ref)
    }
    topics = json.loads(Path(__file__).with_name("logtalk_topics.json").read_text(encoding="utf-8"))
    for fixture, topic in topics.items():
        if unknown := set(topic.split(", ")) - sections:
            raise SystemExit(f"Unknown Part 1 sections for {fixture}: {sorted(unknown)}")

    default = strict.copy()
    seen = set()
    comparisons = {}
    for line in overrides.splitlines():
        if line.startswith("**"):
            area = line.strip("*")
        elif line.startswith("| ") and not line.startswith("| Ref |"):
            ref, _, original, status, notes = fields(line)
            key = area, ref
            if key in seen or statuses.get(key) != [original]:
                raise SystemExit(f"Duplicate, ambiguous or stale Modern comparison for {area}, {ref}")
            seen.add(key)
            comparisons[key] = status, notes
            default[original] -= 1
            default[status] += 1

    summary = section(iso, "### Current checklist", "### Original audit")
    header, *rows = [fields(line) for line in summary.splitlines() if line.startswith("| ")]
    columns = header[2:]
    expected = []
    for mode, counts in [("StrictIso", strict), ("Modern", default)]:
        if unknown := set(counts) - set(columns):
            raise SystemExit(f"{mode}: unknown statuses {sorted(unknown)}")
        expected.append([mode, str(sum(counts.values())), *(str(counts[c]) for c in columns)])
    if rows != expected:
        raise SystemExit(f"Current checklist totals differ. Expected {expected}")
    print(f"{len(ids)} findings indexed, {sum(strict.values())} requirements, {len(seen)} Modern comparisons")
    return {
        key: (strict_row, comparisons.get(key[:2], strict_row))
        for key, strict_row in requirements.items()
    }


if __name__ == "__main__":
    check()
