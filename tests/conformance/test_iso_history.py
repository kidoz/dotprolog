"""Offline checks for regression classification and failed replay selection."""

import io
import json
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import ExitStack, redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_group
import iso_history as history

ROWS = [
    ("7.8.2/fail", "StrictIso", "vm"),
    ("7.8.2/fail", "StrictIso", "il"),
    ("7.8.2/fail", "Modern", "vm"),
    ("7.8.2/fail", "Modern", "il"),
]


def xml(directory, results, errors="0"):
    root = ET.Element("assemblies")
    assembly = ET.SubElement(root, "assembly", errors=errors)
    for (case, mode, engine), status in results:
        if case.startswith("differential#"):
            name = f"Integration.Tests.LocalIsoConformanceTests.ReplayDifferentialCase [{case} {mode} {engine}]"
        elif case.startswith("reader#"):
            name = f"Integration.Tests.LocalIsoConformanceTests.ReplayReaderCase [{case} {mode} {engine}]"
        else:
            name = (f'Integration.Tests.LocalIsoConformanceTests.ReplayCoreCase(id: "{case}", '
                    f'mode: {mode}, directIl: {engine == "il"})')
        test = ET.SubElement(assembly, "test", name=name, result=status)
        if case.startswith("differential#"):
            labels = ["expected", "vm", "il"]
            if engine == "matrix":
                labels.extend(["csharp", "nativeaot"])
            ET.SubElement(test, "output").text = "".join(
                f"{label} end\n" if status == "Fail" and label == labels[-1]
                else f"{label} X=a Y=a\n{label} end\n" for label in labels)
        if status == "Fail":
            ET.SubElement(ET.SubElement(test, "failure"), "message").text = "wrong outcome"
    ET.ElementTree(root).write(directory / "xunit.xml", encoding="utf-8")


class HistoryTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        directory = stack.enter_context(tempfile.TemporaryDirectory())
        stack.enter_context(patch.object(history, "ROOT", Path(directory)))
        stack.enter_context(redirect_stdout(io.StringIO()))
        stack.enter_context(redirect_stderr(io.StringIO()))

    def save(self, statuses, rows=ROWS, baseline=None):
        directory = history.start(rows)
        xml(directory, reversed(list(zip(rows, statuses, strict=True))))
        history.finish(directory, rows, baseline, history.load(baseline) if baseline else {},
                       2 if "Fail" in statuses else 0)
        return directory

    def test_compare_matches_exact_routes_even_when_report_order_changes(self):
        before = self.save(["Pass", "Fail", "Pass", "Fail"])
        after = self.save(["Pass", "Pass", "Fail", "Fail"], baseline=before)
        changes = json.loads((after / "report.json").read_text())["changes"]
        self.assertEqual([(i["mode"], i["engine"], i["change"]) for i in changes], [
            ("StrictIso", "il", "fixed"), ("Modern", "vm", "regression"), ("Modern", "il", "still-failing"),
        ])
        self.assertEqual(history.main([str(before), str(after)]), 1)
        self.assertEqual(history.main([str(after), str(after)]), 0)

    def test_first_failure_has_no_baseline_and_is_retried_on_its_own_route(self):
        before = self.save(["Pass", "Pass", "Pass", "Fail"])
        change, = json.loads((before / "report.json").read_text())["changes"]
        self.assertEqual(change["change"], "uncompared-failure")
        with patch.object(iso_group, "run", return_value=2) as run:
            self.assertEqual(iso_group.main(["--failed"]), 2)
            run.assert_called_once_with([ROWS[3]], before)
        fixed = self.save(["Pass"], [ROWS[3]], before)
        self.assertEqual(json.loads((fixed / "report.json").read_text())["changes"][0]["change"], "fixed")
        with patch.object(iso_group, "run") as run:
            self.assertEqual(iso_group.main(["--failed"]), 0)
            run.assert_not_called()
        with redirect_stdout(io.StringIO()) as out:
            self.assertEqual(iso_group.main(["--failed", str(before), "--list"]), 0)
        self.assertEqual(out.getvalue(), "7.8.2/fail\tModern\til\n")

    def test_named_cases_keep_suite_and_route_through_comparison_and_retry(self):
        rows = [ROWS[0], ("review#xor_value", "Modern", "il"), ("review#xor_value", "Modern", "vm")]
        before = self.save(["Pass"] * 3, rows)
        after = self.save(["Pass", "Fail", "Pass"], rows, before)
        self.assertEqual(history.main([str(before), str(after)]), 1)
        with redirect_stdout(io.StringIO()) as out:
            self.assertEqual(iso_group.main(["--failed", "--list"]), 0)
        self.assertEqual(out.getvalue(), "review#xor_value\tModern\til\n")
        with patch.object(iso_group, "run", return_value=0) as run:
            self.assertEqual(iso_group.main(["--failed"]), 0)
            run.assert_called_once_with([rows[1]], after)

    def test_retry_preserves_reader_path_mode_and_escaped_id_in_mixed_report(self):
        key = "reader#bad-term.%7C"
        rows = [ROWS[0], (key, "StrictIso", "source"), (key, "StrictIso", "stream"), (key, "Modern", "stream")]
        before = self.save(["Pass"] * 4, rows)
        after = self.save(["Pass", "Pass", "Fail", "Pass"], rows, before)
        self.assertEqual(history.main([str(before), str(after)]), 1)
        with patch.object(iso_group, "run", return_value=0) as run:
            self.assertEqual(iso_group.main(["--failed"]), 0)
            run.assert_called_once_with([rows[2]], after)
        fixed = self.save(["Pass"], [rows[2]], after)
        self.assertEqual(json.loads((fixed / "report.json").read_text())["changes"][0]["change"], "fixed")

    def test_reader_history_rejects_bad_routes_and_truncated_results(self):
        for key, route in (("reader#integer.0", "vm"), ("reader#integer.0", "il"), ("host#flush", "source"),
                           ("7.8.2/fail", "stream"), ("reader#bad-term.%7", "stream"), ("reader#bad-term.|", "source")):
            with self.subTest(key=key, route=route), self.assertRaises(ValueError):
                history.plan(history.start([(key, "Modern", route)]))
        key = "reader#negative.0b1" + "0" * 52 + "1"
        after = self.save(["Pass"], [(key, "StrictIso", "stream")])
        path = after / "xunit.xml"
        path.write_text(path.read_text().replace(key, key[:50]))
        with self.assertRaisesRegex(ValueError, "unexpected replay result"):
            history.load(after)

    def test_paired_results_keep_the_first_difference_and_retry_both_backends(self):
        pair = ("differential#alias", "Modern", "vm-il")
        before = self.save(["Pass", "Pass"], [ROWS[0], pair])
        after = self.save(["Pass", "Fail"], [ROWS[0], pair], before)
        self.assertEqual(history.main([str(before), str(after)]), 1)
        traces = (after / "traces.tsv").read_text().splitlines()
        self.assertEqual(traces[1:], ["differential#alias\tModern\t1\tX=a Y=a\tX=a Y=a\tend",
                                      "differential#alias\tModern\t2\tend\tend\t"])
        with patch.object(iso_group, "run", return_value=0) as run:
            self.assertEqual(iso_group.main(["--failed"]), 0)
            run.assert_called_once_with([pair], after)
        with self.assertRaises(ValueError):
            history.plan(history.start([(pair[0], pair[1], "vm")]))

    def test_missing_or_different_trace_cannot_pass_as_a_matched_pair(self):
        for bad in ("", "il end", "il X=b Y=a\nil end"):
            directory = self.save(["Pass"], [("differential#alias", "Modern", "vm-il")])
            path = directory / "xunit.xml"
            path.write_text(path.read_text().replace("il X=a Y=a\nil end", bad))
            with self.assertRaises(ValueError):
                history.load(directory)

    def test_matrix_has_a_distinct_baseline_and_retries_only_the_failed_route(self):
        pair = ("differential#alias", "Modern", "vm-il")
        matrix = (*pair[:2], "matrix")
        self.save(["Pass"], [pair])
        self.assertIsNone(history.previous([matrix]))
        before = self.save(["Pass", "Pass"], [pair, matrix])
        after = self.save(["Pass", "Fail"], [pair, matrix], before)
        self.assertEqual(history.main([str(before), str(after)]), 1)
        traces = (after / "traces.tsv").read_text().splitlines()
        self.assertEqual(traces[0], "case\tmode\troute\tevent\texpected\tvm\til\tcsharp\tnativeaot")
        self.assertEqual(len(traces), 5)
        self.assertIn("\t".join((*matrix, "1", *["X=a Y=a"] * 4, "end")), traces)
        self.assertIn("\t".join((*pair, "2", "end", "end", "end", "", "")), traces)
        with patch.object(iso_group, "run", return_value=0) as run:
            self.assertEqual(iso_group.main(["--failed"]), 0)
            run.assert_called_once_with([matrix], after)

    def test_invalid_matrix_output_cannot_be_published(self):
        row = ("differential#alias", "Modern", "matrix")
        for bad in ("", "nativeaot end", "nativeaot X=b Y=a\nnativeaot end",
                    "nativeaot X=a Y=a\nnativeaot end\nnativeaot end", "csharp end", "unknown end"):
            with self.subTest(bad=bad):
                directory = history.start([row])
                xml(directory, [(row, "Pass")])
                path = directory / "xunit.xml"
                path.write_text(path.read_text().replace("nativeaot X=a Y=a\nnativeaot end", bad))
                with self.assertRaises(ValueError):
                    history.finish(directory, [row], None, {}, 0)
                self.assertFalse((directory / "report.json").exists())

        # A failed publish produces no backend output. It cannot establish a regression baseline.
        directory = history.start([row])
        xml(directory, [(row, "Fail")])
        path = directory / "xunit.xml"
        tree = ET.parse(path)
        tree.find(".//output").text = ""
        tree.write(path)
        with self.assertRaises(ValueError):
            history.finish(directory, [row], None, {}, 2)
        self.assertFalse((directory / "report.json").exists())

    def test_history_separates_same_name_in_different_suites(self):
        rows = [(suite + "#probe", "Modern", "vm") for suite in ("review", "boundary")]
        before = self.save(["Fail", "Pass"], rows)
        after = self.save(["Pass", "Fail"], rows, before)
        changes = json.loads((after / "report.json").read_text())["changes"]
        self.assertEqual([(i["case"], i["change"]) for i in changes],
                         [("review#probe", "fixed"), ("boundary#probe", "regression")])
        for case in ("core#probe", "unknown#probe", "review#", "review#a#b", "profile#probe()", "host#../probe"):
            self.assertFalse(history.valid_id(case))

    def test_only_a_complete_identical_selection_becomes_the_automatic_baseline(self):
        before = self.save(["Pass"] * 4)
        other = self.save(["Pass"], ROWS[:1])
        history.start(ROWS)
        self.assertEqual(history.previous(ROWS[::-1]), before)
        self.assertEqual(history.previous(ROWS[:1]), other)
        self.assertIsNone(history.previous(ROWS[1:]))
        with self.assertRaises(ValueError):
            iso_group.retry("latest", False)
        with self.assertRaises(SystemExit):
            history.main([str(before), str(other)])
        with patch.object(iso_group.subprocess, "run") as process:
            with self.assertRaisesRegex(ValueError, "does not cover"):
                iso_group.run(ROWS, other)
            process.assert_not_called()

    def test_unknown_ids_and_incompatible_retry_options_never_expand_a_retry(self):
        with patch.object(iso_group, "run") as run:
            for args in (["--failed"], ["--case", "unknown"], ["--failed", "--mode", "Modern"],
                         ["--failed", "--groups"], ["--failed", "--suite", "review"],
                         ["--baseline", "some-run", "--list"]):
                with self.subTest(args=args), self.assertRaises(SystemExit):
                    iso_group.main(args)
            self.save(["Fail"], [("1.2/obsolete", "Modern", "vm")])
            with self.assertRaises(SystemExit):
                iso_group.main(["--failed"])
            run.assert_not_called()

    def test_partial_duplicate_unexpected_skipped_and_host_failures_do_not_publish(self):
        passed = [(row, "Pass") for row in ROWS]
        for observations, code, errors in [
            (passed[:-1], 0, "0"), (passed + passed[:1], 0, "0"),
            (passed + [(("7.8.1/succeed", "Modern", "vm"), "Pass")], 0, "0"),
            (passed[:-1] + [(ROWS[-1], "Skip")], 0, "0"),
            (passed, 0, "1"), (passed, 7, "0"), (passed[:-1] + [(ROWS[-1], "Fail")], 0, "0"),
        ]:
            with self.subTest(observations=observations, code=code, errors=errors):
                directory = history.start(ROWS)
                xml(directory, observations, errors)
                with self.assertRaises(ValueError):
                    history.finish(directory, ROWS, None, {}, code)
                self.assertFalse((directory / "report.json").exists())
        self.assertIsNone(history.previous(ROWS))

    def test_saved_plan_report_and_xml_must_agree(self):
        for file, bad in [("plan.tsv", ""), ("plan.tsv", "a\tb\tc\n"), ("xunit.xml", "<broken"),
                          ("report.json", "{}"), ("report.json", "{")]:
            with self.subTest(file=file, bad=bad):
                directory = self.save(["Pass"] * 4)
                (directory / file).write_text(bad, encoding="utf-8")
                with self.assertRaises(ValueError):
                    history.load(directory)
        directory = self.save(["Fail"] * 4)
        xml(directory, [(row, "Pass") for row in ROWS])
        with self.assertRaisesRegex(ValueError, "disagrees"):
            history.load(directory)

    def test_skip_promoted_to_failure_is_not_a_regression(self):
        directory = history.start(ROWS)
        xml(directory, [(row, "Fail") for row in ROWS])
        report = directory / "xunit.xml"
        report.write_text(report.read_text().replace("wrong outcome", "FAIL_SKIP : guard"))
        with self.assertRaisesRegex(ValueError, "Skipped"):
            history.finish(directory, ROWS, None, {}, 2)
        self.assertFalse((directory / "report.json").exists())


if __name__ == "__main__":
    unittest.main()
