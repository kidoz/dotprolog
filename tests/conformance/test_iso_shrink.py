"""Exercise the actual reduction and evidence checks without launching a compiler."""

import io
import json
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import ExitStack, redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import Mock, patch

import iso_group
import iso_history as history
import iso_properties as properties
import iso_shrink
import iso_regressions


class ShrinkTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        stack.enter_context(patch.object(history, "ROOT", root))
        stack.enter_context(redirect_stdout(io.StringIO()))
        stack.enter_context(redirect_stderr(io.StringIO()))
        self.regressions = root / "iso-regressions"
        stack.enter_context(patch.object(iso_regressions, "ROOT", self.regressions))
        self.row = ("property#walk_v1_6", "Modern", "matrix")
        self.directory = history.start([self.row])
        self.execute(self.directory, [self.row])
        history.finish(self.directory, [self.row], None, {}, 2)

    @staticmethod
    def execute(directory, rows, log=None, *, backend="nativeaot", extra="X=path(d,d,d,d) Y=3"):
        row, = rows
        case, mode, _ = row
        assert history.plan(directory) == [row]
        answers = (directory / "walk_v1_6.events").read_text().splitlines()
        assert answers == ["X=path(d,d,d,d) Y=3"] * 4 + ["end"]
        root = ET.Element("assemblies")
        assembly = ET.SubElement(root, "assembly", errors="0")
        test = ET.SubElement(assembly, "test", name=history.test_name(*row), result="Fail" if backend else "Pass")
        output = []
        for label in ("expected", "vm", "il", "csharp", "nativeaot"):
            actual = answers[:-1] + [extra, extra] if label == backend else answers
            output.extend(f"{label} {item}\n" for item in actual)
        ET.SubElement(test, "output").text = "".join(output)
        if backend:
            failure = ET.SubElement(test, "failure", {"exception-type": "System.InvalidOperationException"})
            ET.SubElement(failure, "message").text = (
                f"System.InvalidOperationException : {case} {mode} event 5 (backend mismatch) | expected end")
        ET.ElementTree(root).write(directory / "xunit.xml")
        return 2 if backend else 0

    def reduction(self):
        path, = self.directory.glob("shrink-*")
        return path, json.loads((path / "reduction.json").read_text())

    def test_candidates_keep_order_multiplicity_and_oracle(self):
        for seed in range(16):
            walk = properties.generate(seed)
            variants = list(iso_shrink.candidates(walk))
            self.assertEqual(len(variants), len({w for _, w in variants}))
            lengths = [len(pos) for pos, _ in variants]
            self.assertEqual(lengths, sorted(lengths))
            for positions, smaller in variants:
                self.assertTrue(0 < len(positions) < len(walk.edges))
                self.assertEqual(tuple(sorted(set(positions))), positions)
                self.assertEqual(smaller.edges, tuple(walk.edges[i-1] for i in positions))
                self.assertEqual(list(smaller.events()), list(walk.events()))
        self.assertFalse(list(iso_shrink.candidates(properties.generate(0))))

    def test_smallest_reproducer_replays_without_changing_history(self):
        original = {p: p.read_bytes() for p in self.directory.iterdir()}
        run = Mock(side_effect=self.execute)
        self.assertEqual(iso_shrink.reduce_failure(self.directory, run), 0)
        self.assertEqual(run.call_count, 2)
        reduced, report = self.reduction()
        self.assertEqual(report["status"], "minimal")
        self.assertEqual((self.directory / "traces.tsv").read_bytes(), (reduced / "traces.tsv").read_bytes())
        self.assertEqual(report["attempts"][-1]["kept"], [1, 7])
        source = (reduced / "walk_v1_6.pl").read_text()
        self.assertEqual(source.count("edge_walk_v1_6(d, d, 1)."), 2)
        self.assertIn("    !,\n", source)
        self.assertEqual(iso_shrink.reproduce(reduced, self.execute), 2)
        self.assertEqual(iso_shrink.reproduce(reduced, lambda *a: self.execute(*a, backend=None)), 0)
        self.assertEqual(iso_shrink.reproduce(reduced, lambda *a: self.execute(*a, backend="il")), 1)
        self.assertEqual(history.runs(), [self.directory])
        self.assertEqual({p: p.read_bytes() for p in original}, original)

    def test_rejects_changed_backend_or_later_event_and_respects_budget(self):
        def changed(directory, rows, log):
            if (directory / "walk_v1_6.pl").read_text() == (self.directory / "walk_v1_6.pl").read_text():
                return self.execute(directory, rows, log)
            self.execute(directory, rows, log)
            xml = directory / "xunit.xml"
            text = xml.read_text()
            pos = text.rindex("nativeaot X=")
            xml.write_text(text[:pos] + text[pos:].replace("Y=3", "Y=4"))
            return 2

        self.assertEqual(iso_shrink.reduce_failure(self.directory, changed, limit=1), 1)
        path, report = self.reduction()
        self.assertEqual(report["status"], "limit-reached")
        self.assertEqual([r["outcome"] for r in report["attempts"]], ["same", "different"])
        self.assertFalse(list(path.glob("*.pl")))

    def test_nonrepeating_original_is_never_reduced(self):
        run = Mock(side_effect=lambda *a: self.execute(*a, backend=None))
        self.assertEqual(iso_shrink.reduce_failure(self.directory, run), 1)
        self.assertEqual(run.call_count, 1)
        self.assertEqual(self.reduction()[1]["status"], "not-reproduced")

    def test_exhausted_search_without_a_match_reports_irreducible(self):
        def changed(directory, rows, log):
            original = (directory / "walk_v1_6.pl").read_text() == (self.directory / "walk_v1_6.pl").read_text()
            return self.execute(directory, rows, log, backend="nativeaot" if original else None)

        self.assertEqual(iso_shrink.reduce_failure(self.directory, changed, limit=126), 0)
        path, report = self.reduction()
        self.assertEqual(report["status"], "irreducible")
        self.assertEqual(len(report["attempts"]), 32)
        self.assertFalse(list(path.glob("*.pl")))

    def test_host_exception_cannot_qualify_as_a_mismatch(self):
        xml = self.directory / "xunit.xml"
        xml.write_text(xml.read_text().replace('exception-type="System.InvalidOperationException"',
                                                'exception-type="System.TimeoutException"'))
        run = Mock()
        with self.assertRaisesRegex(ValueError, "No confirmed differential mismatch"):
            iso_shrink.reduce_failure(self.directory, run)
        run.assert_not_called()

    def test_bad_evidence_and_unexpected_process_exits_stop_the_search(self):
        for code in (0, 1):
            with self.subTest(code=code), self.assertRaises(ValueError):
                iso_shrink.reduce_failure(self.directory, lambda *a: self.execute(*a) and code)
        with self.assertRaises(OSError):
            iso_shrink.reduce_failure(self.directory, lambda *a: 2)
        self.assertFalse(list(self.directory.glob("shrink-*/*.pl")))
        self.assertEqual(history.load(self.directory), {self.row: "failed"})

    def test_changed_source_and_oracle_cannot_be_executed(self):
        iso_shrink.reduce_failure(self.directory, self.execute)
        reduced, _ = self.reduction()
        for filename in ("walk_v1_6.pl", "walk_v1_6.events"):
            path = reduced / filename
            original = path.read_text()
            path.write_text(original + "unexpected.\n")
            run = Mock()
            with self.assertRaises(ValueError):
                iso_shrink.reproduce(reduced, run)
            with patch.object(iso_group, "execute", run):
                self.assertEqual(iso_group.main(["--repro", str(reduced)]), 3)
            run.assert_not_called()
            path.write_text(original)

    def test_automatic_reduction_errors_keep_failed_exit_and_published_result(self):
        with patch.object(iso_group, "execute", side_effect=self.execute), \
                patch.object(iso_shrink, "reduce_failure", side_effect=ValueError("incomplete")) as shrink:
            self.assertEqual(iso_group.run([self.row]), 2)
            latest = history.runs()[0]
            shrink.assert_called_once_with(latest, iso_group.execute, promote=False)
            self.assertEqual(history.load(latest), {self.row: "failed"})

    def test_bad_selection_never_launches(self):
        for flags in ("--mode StrictIso", "--route vm-il", "--seed 4", "--limit 0", "--limit 127",
                      "--count 2", "--list", "--suite property", "--failed", "--repro other"):
            with self.subTest(flags=flags), patch.object(iso_group, "execute") as run:
                with self.assertRaises(SystemExit):
                    iso_group.main(["--shrink", str(self.directory), *flags.split()])
                run.assert_not_called()

    def test_promote_on_failure_saves_the_model_and_preserves_the_failure(self):
        with patch.object(iso_group, "execute", side_effect=self.execute):
            self.assertEqual(iso_group.run([self.row]), 2)
            self.assertFalse(self.regressions.exists())
            self.assertEqual(iso_group.run([self.row], promote=True), 2)
        path, = self.regressions.glob("*.pl")
        self.assertEqual(path.name, "walk_v1_6.pl")
        body = path.read_text()
        self.assertEqual(body.count("% expect X=path(d,d,d,d) Y=3\n"), 4)
        self.assertEqual(body.count("% expect end\n"), 1)
        self.assertEqual(body.count("edge_walk_v1_6(d, d, 1)."), 2)
        self.assertEqual(history.load(history.runs()[0]), {self.row: "failed"})

    def test_promote_after_fix_and_conflicts_preserve_the_first_fixture(self):
        iso_shrink.reduce_failure(self.directory, self.execute)
        reduced, _ = self.reduction()
        command = ["--repro", str(reduced), "--promote"]
        with patch.object(iso_group, "execute", side_effect=lambda *a: self.execute(*a, backend=None)):
            self.assertEqual(iso_group.main(command), 0)
        path, = self.regressions.glob("*.pl")
        original = path.read_bytes()
        with patch.object(iso_group, "execute", side_effect=self.execute):
            self.assertEqual(iso_group.main(command), 2)
            self.assertEqual(path.read_bytes(), original)
            for changed in (original.replace(b"Y=3", b"Y=4"), original.replace(b"!,", b"true,")):
                path.write_bytes(changed)
                self.assertEqual(iso_group.main(command), 3)
                self.assertEqual(path.read_bytes(), changed)
        self.assertEqual(history.runs(), [self.directory])

    def test_no_promotion_for_different_failure_or_unverified_minimum(self):
        iso_shrink.reduce_failure(self.directory, self.execute)
        reduced, report = self.reduction()
        def different(*a):
            return self.execute(*a, backend="il")
        self.assertEqual(iso_shrink.reproduce(reduced, different, promote=True), 1)
        for key, changed in (("status", "limit-reached"), ("route", "vm-il"),
                             ("attempts", report["attempts"][:1]), ("attempts", [])):
            with self.subTest(key=key):
                (reduced / "reduction.json").write_text(json.dumps({**report, key: changed}))
                run = Mock()
                with self.assertRaises(ValueError):
                    iso_shrink.reproduce(reduced, run, promote=True)
                run.assert_not_called()
        (reduced / "reduction.json").write_text(json.dumps(report))
        (reduced / "traces.tsv").write_text("wrong")
        with self.assertRaises(ValueError):
            iso_shrink.reproduce(reduced, self.execute, promote=True)
        self.assertFalse(self.regressions.exists())

    def test_fixed_regression_discovery_is_independent_of_the_generator(self):
        with patch.object(properties, "generate", side_effect=AssertionError):
            ids, clauses, predicates = iso_group.inventory(suites=("differential",))
        key = "differential#walk_v1_6"
        self.assertEqual(ids.count(key), 1)
        self.assertIn(key, clauses["7.8.4"])
        self.assertIn(key, predicates["!"])
        with patch.object(iso_group, "run", return_value=0) as run:
            self.assertEqual(iso_group.main(["--case", key, "--route", "matrix"]), 0)
            self.assertEqual(run.call_args.args[0], [(key, mode, "matrix") for mode in history.MODES])

    def test_malformed_fixtures_and_unsupported_promotion_options_are_rejected(self):
        iso_shrink.reduce_failure(self.directory, self.execute, promote=True)
        path, = self.regressions.glob("*.pl")
        original = path.read_text()
        for bad in ("", original.replace("% expect end", "% expect missing"),
                    original.replace("% group", "% missing"), original.replace("walk_v1_6", "walk_v1_8")):
            path.write_text(bad)
            with self.assertRaises(ValueError):
                list(iso_regressions.inventory(self.regressions.parent))
        for args in (["--suite", "differential"], ["--suite", "property", "--list"], ["--failed"]):
            with self.assertRaises(SystemExit):
                iso_group.main([*args, "--promote"])
