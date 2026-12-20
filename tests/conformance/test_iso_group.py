"""Offline checks for ISO replay selection and the xUnit handoff."""

import io
import os
import tempfile
import unittest
from collections import Counter
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_group


class GroupTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ids, cls.clauses, cls.predicates = iso_group.inventory()

    def preview(self, *args):
        with patch.object(iso_group, "run") as run, redirect_stdout(io.StringIO()) as output:
            self.assertEqual(0, iso_group.main(args))
            run.assert_not_called()
        return [line.split("\t") for line in output.getvalue().splitlines()]

    def test_complete_plan_is_unique_in_declaration_order(self):
        plan = self.preview("--list")
        self.assertEqual(len(plan), 2416)
        self.assertEqual(len(set(map(tuple, plan))), len(plan))
        self.assertEqual([row[0] for row in plan[::4]], self.ids)
        self.assertEqual(plan[:4], [
            ["8.2.1/bind", "StrictIso", "vm"], ["8.2.1/bind", "StrictIso", "il"],
            ["8.2.1/bind", "Modern", "vm"], ["8.2.1/bind", "Modern", "il"],
        ])

    def test_all_preserves_core_and_runs_each_named_route_once(self):
        plan = self.preview("--suite", "all", "--suite", "review", "--list")
        self.assertEqual(plan[:2416], self.preview("--list"))
        regressions = list((iso_group.HERE / "iso-regressions").glob("*.pl"))
        self.assertIn("walk_v1_6.pl", [p.name for p in regressions])
        reader_end = 3128 + 600 * 4
        self.assertEqual(len(plan), reader_end + (26 + len(regressions)) * 2)
        self.assertEqual(len(set(map(tuple, plan))), len(plan))
        suites = Counter(case.split("#")[0] for case, _, _ in plan[2416:])
        self.assertEqual(suites, {"review": 125*4, "boundary": 30*4, "host": 12*4, "profile": 11*4,
                                  "reader": 600*4, "differential": (26 + len(regressions))*2})
        self.assertIn(["profile#goal_directive", "StrictIso", "il"], plan)
        self.assertEqual(plan[:3128], self.preview("--suite", "all", "--engine", "vm", "--engine", "il", "--list"))
        self.assertEqual(plan[3128:reader_end], self.preview("--suite", "reader", "--list"))
        self.assertEqual(plan[reader_end:], self.preview("--suite", "differential", "--list"))

    def test_comparisons_select_one_pair_per_mode(self):
        self.assertEqual(self.preview("--case", "differential#throw_late", "--list"), [
            ["differential#throw_late", "StrictIso", "vm-il"], ["differential#throw_late", "Modern", "vm-il"]])
        self.assertEqual(self.preview("--suite", "all", "--route", "vm-il", "--mode", "Modern",
                                      "--clause", "7.8.10", "--predicate", "throw", "--list"),
                         [[f"differential#{name}", "Modern", "vm-il"]
                          for name in ("throw_effect", "throw_first", "throw_late")])
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            (directory / "evidence.tsv").write_text("area\tref\trequirement\tsuite\tcases\n")
            header = "case\tclause\tpredicate\tevents\n"
            row = "none\t7.8.2\tfail\tend\n"
            for contents in (row * 2, row.replace("end", "missing"), row.replace("none", "bad/id")):
                (directory / "differential.tsv").write_text(header + contents)
                with self.assertRaises(ValueError):
                    iso_group.inventory(directory, ("differential",))

    def test_matrix_requires_an_explicit_route_and_keeps_filters(self):
        pairs = self.preview("--suite", "differential", "--list")
        self.assertEqual(self.preview("--suite", "all", "--route", "matrix", "--list"),
                         [[case, mode, "matrix"] for case, mode, _ in pairs])
        filters = ["--suite", "differential", "--case", "throw_late", "--mode", "Modern", "--list"]
        row = ["differential#throw_late", "Modern", "matrix"]
        self.assertEqual(self.preview(*filters, "--route", "matrix"), [row])
        self.assertEqual(self.preview(*filters, "--route", "matrix", "--route", "vm-il", "--route", "matrix"),
                         [[*row[:2], "vm-il"], row])

    def test_reader_preserves_encoded_ids_and_only_runs_applicable_routes(self):
        for case in ("bad-term.f%20%28a%29", "bad-term.%7C", "integer.rational", "quoted-name."):
            key = "reader#" + case
            expected = [[key, mode, route] for mode in ("StrictIso", "Modern") for route in ("source", "stream")]
            self.assertEqual(self.preview("--case", key, "--list"), expected)
            self.assertEqual(self.preview("--suite", "reader", "--case", case, "--mode", "Modern",
                                          "--route", "stream", "--route", "stream", "--list"), expected[-1:])
        source = self.preview("--suite", "all", "--route", "source", "--mode", "StrictIso", "--list")
        self.assertEqual(len(source), 600)
        self.assertTrue(all(key.startswith("reader#") and route == "source" for key, _, route in source))
        groups = self.preview("--suite", "all", "--route", "source", "--groups")
        self.assertEqual(groups, self.preview("--suite", "reader", "--groups"))
        self.assertIn(["clause", "6.4.4", "141"], groups)

    def test_mixed_selection_filters_each_case_by_its_own_routes(self):
        plan = self.preview("--suite", "reader", "--suite", "core", "--route", "stream", "--engine", "il",
                            "--mode", "StrictIso", "--list")
        self.assertEqual(len(plan), 604 + 600)
        for key, mode, route in plan:
            self.assertEqual(mode, "StrictIso")
            self.assertEqual(route, "stream" if key.startswith("reader#") else "il")

    def test_xunit_filter_includes_only_methods_with_selected_routes(self):
        reader = ("reader#integer.rational", "Modern", "stream")
        core = ("8.2.1/bind", "StrictIso", "il")
        pair = ("differential#alias", "StrictIso", "vm-il")
        matrix = (*pair[:2], "matrix")
        for rows, methods in (([reader], [iso_group.READER_REPLAY]),
                              ([pair], [iso_group.DIFFERENTIAL_REPLAY]),
                              ([matrix], [iso_group.DIFFERENTIAL_REPLAY]),
                              ([pair, matrix], [iso_group.DIFFERENTIAL_REPLAY]),
                              ([core, reader, pair], [iso_group.REPLAY, iso_group.READER_REPLAY, iso_group.DIFFERENTIAL_REPLAY]),
                              ([core, reader], [iso_group.REPLAY, iso_group.READER_REPLAY])):
            with self.subTest(rows=rows), tempfile.TemporaryDirectory() as tmp, \
                    patch.object(iso_group.history, "ROOT", Path(tmp)), patch.object(iso_group.history, "finish"), \
                    patch.object(iso_group.subprocess, "run") as process, redirect_stdout(io.StringIO()):
                iso_group.run(rows)
                command, = process.call_args.args
                self.assertEqual(command[command.index("--filter-method") + 1:command.index("--fail-skips")], methods)
                self.assertEqual(iso_group.history.plan(iso_group.history.runs()[0]), rows)

    def test_named_case_and_mixed_family_filters(self):
        self.assertEqual(self.preview("--case", "review#sqrt_zero", "--list"),
                         self.preview("--suite", "review", "--case", "sqrt_zero", "--clause", "9.3.7", "--list"))
        plan = self.preview("--suite", "review", "--suite", "core", "--suite", "review",
                            "--predicate", "xor", "--mode", "Modern", "--engine", "il", "--list")
        self.assertEqual(plan, [[case, "Modern", "il"] for case in (
            "9.4.6/integer_operands", "9.4.6/float_operand", "review#xor_value", "review#xor_float_error")])

    def test_clause_ranges_expand_only_the_varying_component(self):
        self.assertEqual(list(iso_group.references("Cor.1 9.4.1.4–9.4.4.4")),
                         ["9.4.1.4", "9.4.2.4", "9.4.3.4", "9.4.4.4"])
        for invalid in ("9.2–9.1", "9.1–9.2.1", "9.1.1–9.2.2"):
            with self.assertRaisesRegex(ValueError, "Unsupported clause range"):
                list(iso_group.references(invalid))

    def test_clause_boundaries_and_descendants(self):
        self.assertEqual(self.clauses["7.8.1"], {"7.8.1/succeed"})
        self.assertNotIn("8.1", self.clauses)
        self.assertEqual(len(self.clauses["8.14.2"]), 23)
        self.assertIn("8.14.2.5/write_unquoted", self.clauses["8.14.2"])
        self.assertIn("8.14.2/numbervars_27", self.clauses["8.14.2"])

    def test_families_use_requirement_links_across_arities_and_clauses(self):
        self.assertEqual(self.predicates["call"], self.clauses["7.8.3"] | self.clauses["8.15.4"])
        self.assertEqual(self.predicates["open"], self.clauses["8.11.5"])
        self.assertEqual(self.predicates["close"], self.clauses["8.11.6"])
        self.assertEqual(self.predicates["sin"], {"8.6.1/sin"})
        self.assertEqual(self.predicates["=.."], self.clauses["8.5.3"])
        self.assertEqual(self.predicates[","], self.clauses["7.8.5"])
        self.assertNotIn("variable_names", self.predicates)
        self.assertEqual(len(self.predicates["write_term"]), 18)

    def test_union_within_filters_and_intersection_between_filters(self):
        plan = self.preview("--clause", "8.15", "--clause", "8.15.4", "--predicate", "call",
                            "--predicate", "once", "--predicate", "call", "--engine", "il",
                            "--mode", "StrictIso", "--mode", "StrictIso", "--list")
        expected = self.clauses["8.15.4"] | self.clauses["8.15.2"]
        self.assertEqual(plan, [[case, "StrictIso", "il"] for case in self.ids if case in expected])

    def test_group_counts_refer_to_selected_cases(self):
        groups = self.preview("--clause", "7.8", "--predicate", "call", "--groups")
        self.assertIn(["predicate", "call", "6"], groups)
        self.assertIn(["clause", "7.8.3", "6"], groups)
        self.assertNotIn(["clause", "8.15.4", "6"], groups)

    def test_bad_selectors_fail_before_launch(self):
        for args in (["--clause", "8.1"], ["--predicate", "call", "--predicate", "cal"],
                     ["--predicate", "call", "--clause", "8.16"], ["--engine", "native"],
                     ["--mode", "unknown"], ["--pred", "open"], ["--predicate", ""],
                     ["--suite", "unknown"], ["--case", "unknown#xor_value"], ["--case", "review#missing_case"],
                     ["--suite", "reader", "--engine", "vm"], ["--route", "stream"], ["--case", "reader#bad-term.|"],
                     ["--case", "reader#bad-term.%257C"], ["--case", "reader#integer.rational", "--route", "il"],
                     ["--case", "differential#alias", "--route", "il"], ["--suite", "core", "--route", "vm-il"],
                     ["--suite", "reader", "--route", "matrix"],
                     ["--suite", "core", "--case", "review#xor_value"], ["--case", "review#xor_value),halt("]):
            with self.subTest(args=args), patch.object(iso_group, "run") as run, redirect_stderr(io.StringIO()):
                with self.assertRaises(SystemExit) as error:
                    iso_group.main(args)
                self.assertEqual(error.exception.code, 2)
                run.assert_not_called()

    def test_duplicate_and_unmapped_declarations_are_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            (directory / "evidence.tsv").write_text("area\tref\trequirement\tsuite\tcases\n", encoding="utf-8")
            fixture = directory / "iso_conformance.pl"
            case = "iso_case('8.2.1/bind', true, success).\n"
            fixture.write_text(case * 2, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "duplicate"):
                iso_group.inventory(directory)
            fixture.write_text(case, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "mapping differs"):
                iso_group.inventory(directory)

    def test_handoff_is_private_and_preserves_a_failed_test_exit(self):
        def check(command, *, cwd, env):
            self.assertEqual(command[command.index("--minimum-expected-tests") + 1], "2")
            self.assertIn(iso_group.REPLAY, command)
            self.assertNotIn("DOTPROLOG_ISO_CASE_ID", env)
            self.assertNotIn("DOTPROLOG_EVIDENCE_DIRECTORY", env)
            self.path = Path(env["DOTPROLOG_ISO_GROUP"])
            self.assertEqual(self.path.read_text(encoding="utf-8"), "7.8.1/succeed\tStrictIso\tvm\n7.8.1/succeed\tModern\tvm\n")
            return iso_group.subprocess.CompletedProcess(command, 7)

        with tempfile.TemporaryDirectory() as tmp, patch.object(iso_group.history, "ROOT", Path(tmp)), \
                patch.dict(os.environ, DOTPROLOG_ISO_CASE_ID="ignored", DOTPROLOG_EVIDENCE_DIRECTORY="unused"), \
                patch.object(iso_group.subprocess, "run", side_effect=check), \
                redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
            self.assertEqual(iso_group.main(["--clause", "7.8.1", "--engine", "vm"]), 7)
            self.assertFalse((self.path.parent / "report.json").exists())
        self.assertFalse(self.path.exists())


if __name__ == "__main__":
    unittest.main()
