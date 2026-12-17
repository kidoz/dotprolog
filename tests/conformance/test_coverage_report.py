"""Offline checks for the conformance plan and its failure modes."""

import csv
import io
import json
import re
import tempfile
import unittest
from collections import Counter
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

import coverage_report as coverage


class CoverageTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.rows, cls.plan = coverage.inventory()

    def test_inventory_matches_named_fixtures(self):
        names = {(suite, case) for suite, case, _, _ in self.plan}
        counts = Counter(suite.partition("/")[0] for suite, _ in names)
        self.assertEqual(counts, {
            "logtalk": 762, "core": 174, "review": 125, "behavior": 14, "index": 6,
            "boundary": 30, "host": 12,
            "mixedSwiModules": 24, "mixedSwiGrammars": 48, "mixedGrammarUpdates": 30,
        })
        for suite, filename, pattern in [
            ("core", "iso_conformance.pl", r"^iso_case\('([^']+/[^']+)'"),
            ("review", "strict_iso_review.pl", r"^iso_review_case\((\w+),"),
            ("boundary", "iso_builtin_boundaries.pl", r"^boundary_case\((\w+),"),
            ("host", "../DotProlog.Compiler.Tests/BuiltinBoundaryTests.cs", r'^\s*Check\("(\w+)",'),
        ]:
            text = (coverage.HERE / filename).read_text(encoding="utf-8")
            self.assertCountEqual(re.findall(pattern, text, re.M), [case for s, case in names if suite == s])
        self.assertEqual(len(self.rows), 2 * 511)
        self.assertEqual(len(self.plan), 8540)

    def test_part_one_semantics_builtins_arithmetic_and_corrections_have_evidence(self):
        areas = ("Part 1 clause 7:", "Part 1 clause 8:", "Part 1 clause 9:", "Corrigenda ")
        for mode in coverage.MODES:
            for area in areas:
                with self.subTest(mode=mode, area=area):
                    required = [row for row in self.rows if row[0] == mode and row[1].startswith(area)
                                and row[5] == "executable"]
                    self.assertTrue(required)
                    self.assertEqual([(r[2], r[3]) for r in required if not r[6]], [])

    def test_seed_replay_cannot_replace_the_generated_suite(self):
        plan = {key for key in self.plan if key[0] == "index"}
        replay = [(key, "passed") for key in plan if key[1] == "index_31337"]
        statuses = Counter(row[-1] for row in coverage.reconcile(plan, replay))
        self.assertEqual(statuses, {"passed": 32, "missing": 160})

    def test_repeated_references_and_language_profiles(self):
        def row(mode, area, ref, prefix):
            match, = [r for r in self.rows if r[0] == mode and r[1].startswith(area)
                      and r[2] == ref and r[3].startswith(prefix)]
            return match

        left = row("StrictIso", "Part 1", "9.1.1", "`abs/")
        right = row("StrictIso", "Part 1", "9.1.1", "`floor/")
        self.assertIn("logtalk/functions/abs_1#iso_abs_1_01", left[6])
        self.assertNotIn("abs_1", right[6])
        self.assertNotIn("logtalk/", row("Modern", "Part 1", "9.1.1", "`abs/")[6])
        self.assertEqual(row("Modern", "Part 1", "5.1 e", "")[5], "N/A")
        self.assertEqual(row("Modern", "Part 1", "5.4", "")[5], "documentation")
        self.assertEqual(row("StrictIso", "Part 2", "4.5.1", "")[5], "Optional")
        self.assertIn("host#halt_zero", row("StrictIso", "Part 1", "8.17.3", "")[6])

    def test_empty_selection_writes_gaps_and_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            with redirect_stdout(io.StringIO()), self.assertRaisesRegex(SystemExit, "execution gaps"):
                coverage.report(directory)
            with (directory / "coverage/execution-gaps.csv").open(encoding="utf-8") as file:
                rows = list(csv.DictReader(file))
            self.assertEqual(len(rows), len(self.plan))
            self.assertEqual({row["status"] for row in rows}, {"missing"})
        with self.assertRaises(ValueError):
            coverage.reconcile(set(), [])

    def test_duplicate_cannot_replace_missing_route(self):
        key = ("behavior", "snapshot", "StrictIso", "managed-il-to-vm")
        reverse = (*key[:3], "managed-vm-to-il")
        unknown = (*key[:3], "other")
        results = [(key, "passed"), (key, "passed"), (unknown, "passed")]
        rows = coverage.reconcile({key, reverse}, results)
        self.assertCountEqual(rows, [(*key, "duplicate"), (*reverse, "missing"), (*unknown, "unexpected")])

    def test_interrupted_report_keeps_other_hosts_results(self):
        key = ("behavior", "snapshot", "StrictIso", "managed-il-to-vm")
        missing = ("logtalk/control/call_1", "iso_call_1_01", "StrictIso", "nativeaot/generated-csharp")
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            (directory / "evidence").mkdir()
            local = directory / "evidence/behavior-StrictIso-managed-il-to-vm.txt"
            local.write_text("snapshot\n", encoding="utf-8")
            (directory / "logtalk-iso-generated-aot.json").write_text('{"cases":[', encoding="utf-8")
            with redirect_stderr(io.StringIO()) as errors:
                results = coverage.reconcile({key, missing}, coverage.observed(directory))
        self.assertIn("Unreadable report", errors.getvalue())
        self.assertCountEqual(results, [(*key, "passed"), (*missing, "missing")])

    def test_failed_or_skipped_execution_is_not_a_pass(self):
        key = next(iter(self.plan))
        for status in ("failed", "skipped", "blocked"):
            self.assertEqual(coverage.reconcile({key}, [(key, status)]), [(*key, status)])

    def test_mixed_answer_mismatch_overrides_passed_status(self):
        row = dict(id="swi-grammar/duplicates", path="nativeaot/generated-to-consulted",
                   status="passed", expected="[a,b,a]", actual="[a,b]")
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            (directory / "iso-parts2-3.json").write_text(
                json.dumps({"mixedSwiGrammars": {"modern": [row]}}), encoding="utf-8"
            )
            result, = coverage.observed(directory)
        self.assertEqual(result, (("mixedSwiGrammars", row["id"], "Modern", row["path"]), "failed"))


if __name__ == "__main__":
    unittest.main()
