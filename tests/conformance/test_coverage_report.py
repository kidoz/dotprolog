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
from unittest.mock import patch

import coverage_report as coverage


class CoverageTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.rows, cls.plan = coverage.inventory()

    def test_inventory_matches_named_fixtures(self):
        names = {(suite, case) for suite, case, _, _ in self.plan}
        counts = Counter(suite.partition("/")[0] for suite, _ in names)
        self.assertEqual(counts, {
            "logtalk": 762, "core": 604, "review": 125, "behavior": 113, "effects": 6, "index": 6,
            "boundary": 30, "host": 12, "reader": 600, "profile": 11,
            "profiles": 9, "extensions": 9,
            "loading": 8, "sourceReject": 13,
            "modules": 19, "moduleReject": 10, "moduleExamples": 16,
            "grammars": 4, "grammarReject": 11, "grammarRules": 59, "grammarExamples": 43,
            "mixedSwiModules": 24, "mixedSwiGrammars": 48, "mixedGrammarUpdates": 30,
        })
        for suite, filename, pattern in [
            ("review", "strict_iso_review.pl", r"^iso_review_case\((\w+),"),
            ("boundary", "iso_builtin_boundaries.pl", r"^boundary_case\((\w+),"),
            ("host", "../DotProlog.Compiler.Tests/BuiltinBoundaryTests.cs", r'^\s*Check\("(\w+)",'),
            ("profiles", "../Integration/ModuleRunner.cs", r'^\s*\("profiles", "(iso_profile_\w+)",'),
            ("extensions", "../Integration/ModuleRunner.cs", r'^\s*\("extensions", "(iso_ext_\w+)",'),
            ("extensions", "../Integration/ModuleConformanceTests.cs", r'^\s*\("(iso_ext_\w+)",'),
            ("loading", "../Integration/ModuleRunner.cs", r'^\s*\("loading", "(iso_load_\w+)",'),
            ("sourceReject", "../Integration/ModuleConformanceTests.cs", r'^\s*Reject\(\s*"(\w+)",'),
            ("modules", "../Integration/ModuleRunner.cs", r'^\s*\("modules", "(iso_\w+)",'),
            ("grammars", "../Integration/ModuleRunner.cs", r'^\s*\("grammars", "(iso_\w+)",'),
            ("grammarReject", "../Integration/ModuleConformanceTests.cs", r'^\s*Grammar\(\s*"(\w+)",'),
            ("moduleReject", "../Integration/ModuleConformanceTests.cs", r'^\s*Check\("(\w+)",'),
        ]:
            text = (coverage.HERE / filename).read_text(encoding="utf-8")
            self.assertCountEqual(re.findall(pattern, text, re.M), [case for s, case in names if suite == s])
        self.assertEqual(len(self.rows), 2 * 511)
        self.assertEqual(len(self.plan), 17849)

    def test_core_ids_are_unique_and_mapped_including_multiline_cases(self):
        source = (coverage.HERE / "iso_conformance.pl").read_text(encoding="utf-8")
        # A declaration can put the first argument on the next line.
        ids = re.findall(r"^iso_case\(\s*'([^']+)'\s*,", source, re.M)
        self.assertEqual(len(ids), len(re.findall(r"^iso_case\(", source, re.M)))
        self.assertEqual(len(ids), len(set(ids)))
        for case in ids:
            self.assertRegex(case, r"^\d+(?:\.\d+)+/[a-z][a-z0-9_]*$")
        self.assertCountEqual(ids, {case for suite, case, _, _ in self.plan if suite == "core"})

    def test_core_cases_map_to_the_predicate_exercised(self):
        # Some historical group labels covered other predicates or reversed a pair.
        examples = {
            "8.9.1/prepend_fact": "asserta/1",
            "8.9.2/append_fact": "assertz/1",
            "8.11.1/current_stream": "current_input/1",
            "8.11.2/current_stream": "current_output/1",
            "8.11.8/input_mode": "stream_property/2",
            "8.11.9/not_repositionable": "set_stream_position/2",
            "8.12.2/peek_code_eof": "peek_code/1,2",
            "8.14.2/numbervars_27": "write_term/2,3",
            "8.17.1/unbound_value": "set_prolog_flag/2",
            "8.17.4/noninteger_status": "halt/1",
        }
        for case, predicate in examples.items():
            modes = {r[0] for r in self.rows if r[1].startswith("Part 1 clause 8:") and r[3] == f"`{predicate}`"
                     and f"core#{case}" in r[6].split()}
            self.assertEqual(modes, set(coverage.MODES), case)

    def test_every_required_row_has_two_distinct_named_cases_per_mode(self):
        results = coverage.requirement_results(self.rows, coverage.reconcile(self.plan, []))
        thin = [(r["mode"], r["area"], r["ref"], r["requirement"]) for r in results
                if r["kind"] == "executable" and len({(suite, case) for suite, case, *_ in r["checks"]}) < 2]
        self.assertEqual(thin, [])

    def test_every_required_row_has_two_distinct_routes_per_mode(self):
        results = coverage.requirement_results(self.rows, coverage.reconcile(self.plan, []))
        thin = [(r["mode"], r["area"], r["ref"], r["requirement"]) for r in results
                if r["kind"] == "executable" and r["routes"] < 2]
        self.assertEqual(thin, [])

    def test_every_planned_case_has_multiple_routes_in_its_mode(self):
        counts = Counter((suite, case, mode) for suite, case, mode, _ in set(self.plan))
        self.assertEqual([key for key, count in counts.items() if count < 2], [])

    def test_local_fixtures_pair_the_same_cases_on_bytecode_and_direct_il(self):
        for suite, count, suffix in [("core", 604, "-codes"), ("review", 125, ""), ("boundary", 30, ""),
                                     ("host", 12, ""), ("profile", 11, "")]:
            cases = {case for s, case, _, _ in self.plan if s == suite}
            self.assertEqual(len(cases), count)
            expected = {(suite, case, mode, backend + suffix) for case in cases
                        for mode in coverage.MODES for backend in ("managed-vm", "managed-il")}
            if suite == "profile":
                expected.remove(("profile", "goal_directive", "StrictIso", "managed-il"))
                expected.add(("profile", "goal_directive", "StrictIso", "reject-il"))
            self.assertEqual({key for key in self.plan if key[0] == suite}, expected)

    def test_proper_sublists_and_corrigenda_keep_their_specific_controls_in_each_mode(self):
        expected = {
            "7.1.6.4": {"behavior#sublist_bag", "behavior#sublist_set"},
            "Cor.2 6.4, 6.4.8, 6.5.3": {"behavior#bar_forms", "loading#iso_load_layout", "reader#bad-term.%7C"},
            "Cor.3 6.2.1": {"loading#iso_load_layout", "reader#layout.after", "reader#layout.comment"},
            "Cor.3 7.12.2": {"behavior#float_type", "behavior#code_errors"},
            "Cor.3 8.5.1.4": {"core#8.5.1/max_arity", "behavior#arity_limit"},
            "Cor.3 8.10.3.4": {"behavior#qualified_set", "behavior#unqualified_set"},
            "Cor.3 8.17.1.4": {"boundary#flag_domain", "behavior#date_flag"},
        }
        for mode in coverage.MODES:
            for ref, cases in expected.items():
                area = "Part 1 clause 7:" if ref == "7.1.6.4" else "Corrigenda "
                row, = [r for r in self.rows if r[0] == mode and r[1].startswith(area) and r[2] == ref]
                self.assertTrue(cases <= set(row[6].split()), (mode, ref))

    def test_behavior_queries_match_runner_and_cover_each_execution_path(self):
        source = (coverage.HERE / "../Integration/BehaviorRunner.cs").read_text(encoding="utf-8")
        queries = re.findall(r'^\s*\("(\w+)", "\w+", \d+, \[', source, re.M)
        self.assertEqual(len(queries), 112)
        self.assertEqual(len(set(queries)), len(queries))
        observed = {(case, mode, route) for suite, case, mode, route in self.plan if suite == "behavior"}
        self.assertEqual({case for case, _, _ in observed}, set(queries) | {"malformed"})
        for mode in coverage.MODES:
            paths = {path for case, m, path in observed if case == "direct_cut" and m == mode}
            self.assertEqual(len(paths), 13)
            for name in queries:
                self.assertEqual({p for c, m, p in observed if c == name and m == mode}, paths, (mode, name))
            self.assertEqual({p for c, m, p in observed if c == "malformed" and m == mode},
                             {"reject-consult", "reject-csharp", "reject-il", "reject-plc"})

    def test_machine_limits_and_io_faults_require_hosts_and_halt_also_requires_processes(self):
        source = (coverage.HERE / "../Integration/BehaviorRunner.cs").read_text(encoding="utf-8")
        effects = {"heap_bound", "choice_bound", "input_fault", "output_fault"}
        stops = {"stop_zero", "stop_status"}
        self.assertCountEqual(re.findall(r'\("(\w+)", (?:new MachineLimits|MachineLimits.None)', source), effects)
        self.assertCountEqual(re.findall(r'\("(stop_\w+)", \d+\)', source), stops)
        for mode in coverage.MODES:
            hosts = {r for s, c, m, r in self.plan if s == "behavior" and m == mode
                     and c == "bad_status" and r != "nativeaot-il"}
            self.assertEqual(len(hosts), 12)
            for name in effects | stops:
                paths = {r for s, c, m, r in self.plan if s == "effects" and m == mode and c == name}
                extra = {"managed-plc", "nativeaot-plc"} if name in stops else set()
                self.assertEqual(paths, hosts | extra, (mode, name))

    def test_error_and_termination_requirements_keep_independent_cases(self):
        expected = {
            "7.12.2 h": {"host#memory_limit", "effects#heap_bound", "effects#choice_bound"},
            "7.12.2 i": {"host#syntax_error", "behavior#malformed_term", "behavior#incomplete_term", "behavior#bad_number"},
            "7.12.2 j": {"host#flush", "effects#input_fault", "effects#output_fault"},
            "8.17.3": {"host#halt_zero", "effects#stop_zero"},
            "8.17.4": {"host#halt_status", "behavior#bad_status", "effects#stop_status"},
        }
        for mode in coverage.MODES:
            for ref, cases in expected.items():
                row, = [r for r in self.rows if r[0] == mode and r[1].startswith("Part 1 ") and r[2] == ref]
                self.assertTrue(cases <= set(row[6].split()), (mode, ref))

    def test_database_and_control_requirements_have_cross_route_cases(self):
        sections = {
            "Part 1 clause 7:": {"7.5", "7.5.2", "7.5.3", "7.5.4", "7.6.1", "7.6.2", "7.6.3, 7.6.4",
                                 "7.8", "7.8.3", "7.8.4", "7.8.5", "7.8.7", "7.8.8", "7.11.2.4"},
            "Part 1 clause 8:": {"8.8.1", "8.8.2", "8.9.1", "8.9.2", "8.9.3", "8.9.4", "Cor.2 8.9.5", "8.15.3"},
            "Corrigenda ": {"Cor.1 7.8.8.4", "Cor.2 7.8.3.4", "Cor.3 7.8.3.4", "Cor.2 8.9.3.3"},
            "Part 2:": {"6.2.2", "6.6.4", "6.7.1", "7.3.1", "7.3.2"},
        }
        for mode in coverage.MODES:
            for area, refs in sections.items():
                rows = [r for r in self.rows if r[0] == mode and r[1].startswith(area) and r[2] in refs]
                self.assertEqual({r[2] for r in rows}, refs)
                for row in rows:
                    cases = row[6].split()
                    self.assertGreater(len(cases), 1, (mode, area, row[2]))
                    self.assertTrue(any(c.startswith("behavior#") for c in cases), (mode, area, row[2]))

    def test_arithmetic_has_more_than_one_named_case_in_each_mode(self):
        results = coverage.requirement_results(self.rows, coverage.reconcile(self.plan, []))
        arithmetic = [row for row in results
                      if row["area"].startswith("Part 1 clause 9:") and row["kind"] == "executable"]
        self.assertEqual({row["mode"] for row in arithmetic}, set(coverage.MODES))
        for row in arithmetic:
            self.assertGreater(row["cases"], 1, (row["mode"], row["ref"], row["requirement"]))

    def test_term_order_copying_cycles_and_atom_operations_have_cross_route_evidence(self):
        refs = {"6.6", "7.2", "7.2.1", "7.2.2, 7.2.3", "7.2.4", "7.2.5", "8.2.2",
                "Cor.2 8.3.11", "8.4.1", "Cor.2 8.4.2", "Cor.2 8.4.3", "Cor.2 8.4.4",
                "8.5.4", "Cor.2 8.5.5", "8.16.1", "8.16.2", "8.16.3",
                "Cor.1, Cor.2 8.16.4", "Cor.1, Cor.2 8.16.5", "8.16.6"}
        for mode in coverage.MODES:
            rows = [r for r in self.rows if r[0] == mode and r[1].startswith("Part 1 ")
                    and r[2] in refs and r[5] == "executable"]
            self.assertEqual({r[2] for r in rows}, refs)
            for _, _, ref, title, _, _, mapped, _ in rows:
                cases = mapped.split()
                self.assertGreater(len(cases), 1, (mode, ref, title))
                self.assertTrue(any(c.startswith("behavior#") for c in cases), (mode, ref, title))

    def test_stream_and_io_requirements_have_multiple_named_cases_in_both_modes(self):
        results = list(coverage.requirement_results(self.rows, coverage.reconcile(self.plan, [])))
        for prefix in ("7.10.", "8.11.", "8.12.", "8.13.", "8.14."):
            rows = [r for r in results if r["kind"] == "executable" and r["ref"].startswith(prefix)]
            self.assertEqual({r["mode"] for r in rows}, set(coverage.MODES), prefix)
            for row in rows:
                self.assertGreater(row["cases"], 1, (row["mode"], row["ref"], row["requirement"]))

    def test_all_three_parts_and_corrections_have_evidence(self):
        areas = [f"Part 1 clause {i}:" for i in range(5, 10)] + ["Corrigenda ", "Part 2:", "Part 3:"]
        for mode in coverage.MODES:
            for area in areas:
                with self.subTest(mode=mode, area=area):
                    required = [row for row in self.rows if row[0] == mode and row[1].startswith(area)
                                and row[5] == "executable"]
                    self.assertTrue(required)
                    self.assertEqual([(r[2], r[3]) for r in required if not r[6]], [])

    def test_language_profiles_pair_rejections_with_executions_of_the_same_file(self):
        programs = {"consulted", "direct-il", "generated-csharp", "nativeaot"}
        rejections = {"reject-consult", "reject-csharp", "reject-il"}
        expected = set()
        for file in (coverage.HERE / "profiles").glob("*.pl"):
            suite = "extensions" if file.stem.startswith("iso_ext_") else "profiles"
            for mode in coverage.MODES:
                routes = rejections if suite == "extensions" and mode == "StrictIso" else programs
                expected.update((suite, file.stem, mode, route) for route in routes)
        self.assertEqual({key for key in self.plan if key[0] in ("profiles", "extensions")}, expected)

    def test_every_extension_requirement_has_multiple_cases_in_both_modes(self):
        refs = {f"5.5.{i}" for i in range(1, 12)} | {"5.5.1 note", "Cor.3 5.5.12"}
        for mode in coverage.MODES:
            rows = [r for r in self.rows if r[0] == mode and r[1].startswith("Part 1 clause 5:") and r[2] in refs]
            self.assertEqual({r[2] for r in rows}, refs)
            for row in rows:
                cases = row[6].split()
                self.assertGreater(len(cases), 1, (mode, row[2]))
                self.assertTrue(any(c.startswith(("profiles#", "extensions#")) for c in cases), (mode, row[2]))

    def test_source_loading_covers_all_directives_and_reports_each_route(self):
        programs = {path.stem for path in (coverage.HERE / "loading").glob("*.pl")}
        invalid = {case for suite, case, _, _ in self.plan if suite == "sourceReject"}
        refs = {f"7.4.2.{i}" for i in range(1, 10)} | {"7.4.1", "7.4.2", "7.4.3"}
        for mode in coverage.MODES:
            for suite, names, routes in [
                ("loading", programs, {"consulted", "direct-il", "generated-csharp", "nativeaot"}),
                ("sourceReject", invalid, {"consult", "csharp", "il"}),
            ]:
                actual = {(case, route) for s, case, m, route in self.plan if m == mode and s == suite}
                self.assertEqual(actual, {(case, route) for case in names for route in routes}, (mode, suite))
            mapped = {r[2] for r in self.rows if r[0] == mode and r[1].startswith("Part 1 clause 7:")
                      and "loading#" in r[6] and len(r[6].split()) > 1}
            self.assertFalse(refs - mapped, (mode, refs - mapped))

    def test_module_declarations_cover_both_valid_and_rejected_programs(self):
        refs = {"6.2.1", "6.2.4.1", "6.2.4.2", "6.2.4.9", "6.2.5.1", "6.2.5.2", "6.2.5.4"}
        for mode in coverage.MODES:
            for ref in refs:
                row, = [r for r in self.rows if r[0] == mode and r[1].startswith("Part 2:") and r[2] == ref]
                suites = {name.partition("#")[0] for name in row[6].split()}
                self.assertTrue({"modules", "moduleReject"} <= suites, (mode, ref))

    def test_module_routes_match_the_two_profiles(self):
        counts = Counter((s, m) for s, _, m, _ in self.plan if s.startswith("module"))
        self.assertEqual(counts, {
            ("modules", "StrictIso"): 76, ("modules", "Modern"): 76,
            ("moduleReject", "StrictIso"): 30, ("moduleReject", "Modern"): 21,
            ("moduleExamples", "StrictIso"): 160, ("moduleExamples", "Modern"): 100,
        })
        self.assertNotIn(("moduleReject", "compat_module", "Modern", "consult"), self.plan)
        self.assertIn(("moduleReject", "compat_module", "StrictIso", "consult"), self.plan)

    def test_grammar_routes_match_the_two_profiles(self):
        counts = Counter((s, m) for s, _, m, _ in self.plan if s.startswith("grammar"))
        self.assertEqual(counts, {
            ("grammars", "StrictIso"): 16, ("grammars", "Modern"): 16,
            ("grammarReject", "StrictIso"): 33, ("grammarReject", "Modern"): 33,
            ("grammarRules", "StrictIso"): 177, ("grammarRules", "Modern"): 6,
            ("grammarExamples", "StrictIso"): 430, ("grammarExamples", "Modern"): 286,
        })
        self.assertEqual({case for suite, case, mode, _ in self.plan
                          if suite == "grammarRules" and mode == "Modern"},
                         {"logtalk/dcgs_graphic_02", "logtalk/dcgs_bypass_02"})

    def test_grammar_preparation_cannot_substitute_a_different_diagnostic(self):
        row = dict(part=3, id="logtalk/dcgs_graphic_02", path="nativeaot-preparation",
                   status="different", difference="predefined predicate", failure=None, exclusion=None)
        key = ("grammarRules", row["id"], "StrictIso", row["path"])
        self.assertIn(key, self.plan)
        for change, expected in [({}, "expected-difference"), (dict(difference="accepted at preparation"), "failed"),
                                 (dict(exclusion="blocked"), "failed"), (dict(part=2), "failed")]:
            actual, = coverage.independent_results({"results": [dict(row, **change)]})
            self.assertEqual(actual, (key, expected))

    def test_mixed_grammar_difference_requires_the_exact_expansion(self):
        expansion = ("subsumes_term(threw(error(type_error(callable,_),_)), Result), "
                     "Result = threw(error(type_error(callable,Expansion),_)), "
                     "term_variables(Expansion,[Input,Rest]), Expansion == (1,Input=Rest)")
        row = dict(part=3, id="logtalk/phrase_3_06", path="direct-il/consulted-to-generated",
                   status="different", difference=expansion, failure=None, exclusion=None)
        key = ("grammarExamples", row["id"], "Modern", row["path"])
        self.assertIn(key, self.plan)
        for change, expected in [({}, "expected-difference"), (dict(status="passed", difference=None), "failed"),
                                 (dict(difference=expansion.replace("Input=Rest", "Input=Input")), "failed")]:
            data = {"mixedGrammars": {"modern": [dict(row, **change)]}}
            actual, = coverage.independent_results(data)
            self.assertEqual(actual, (key, expected))
        self.assertEqual(list(coverage.independent_results({"modernRecheck": [row]})), [(key, "failed")])

    def test_only_the_documented_module_difference_is_accepted(self):
        row = dict(part=2, id="swi/meta_predicate/qualify/118", path="nativeaot", status="different",
                   difference="Result == success, X == m2:m1:x", failure=None, exclusion=None)
        key = ("moduleExamples", "swi/meta_predicate/qualify/118", "Modern", "nativeaot")
        self.assertIn(key, self.plan)

        def result(**overrides):
            data = {"modernRecheck": [dict(row, **overrides)]}
            actual, = coverage.reconcile({key}, coverage.independent_results(data))
            return actual

        self.assertEqual(result(), (*key, "expected-difference"))
        self.assertTrue(coverage.matches_expectation(result()))
        for change in (dict(failure="timeout"), dict(difference="X == m1:x"),
                       dict(status="passed", difference=None), dict(status="skipped")):
            self.assertFalse(coverage.matches_expectation(result(**change)))
        self.assertFalse(coverage.matches_expectation((*key, "passed")))
        other = dict(row, id="swi/module/qcontrol")
        (_, status), = coverage.independent_results({"results": [other]})
        self.assertEqual(status, "failed")

    def test_module_example_cannot_replace_a_missing_mixed_route(self):
        case = "logtalk/use_module_2_01"
        row = dict(part=2, id=case, path="direct-il/generated-to-consulted",
                   status="passed", failure=None, difference=None, exclusion=None)
        key = ("moduleExamples", case, "StrictIso", row["path"])
        self.assertIn(key, self.plan)
        self.assertEqual(list(coverage.independent_results({"results": [row]})), [(key, "failed")])
        mixed = {"mixedModules": {"strictIso": [row]}}
        self.assertEqual(list(coverage.independent_results(mixed)), [(key, "passed")])

    def test_reader_requires_both_routes_and_preserves_escaped_ids(self):
        case = "bad-term.f%20%28a%29"
        plan = {key for key in self.plan if key[:2] == ("reader", case)}
        self.assertEqual(plan, {("reader", case, mode, route)
                                for mode in coverage.MODES for route in ("source", "stream")})
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            (directory / "evidence").mkdir()
            source = directory / "evidence/reader-Modern-source.txt"
            source.write_text(case + "\n", encoding="utf-8")
            results = coverage.reconcile(plan, coverage.observed(directory))
        self.assertIn(("reader", case, "Modern", "source", "passed"), results)
        self.assertIn(("reader", case, "Modern", "stream", "missing"), results)
        self.assertEqual(Counter(row[-1] for row in results), {"passed": 1, "missing": 3})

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
        self.assertEqual(row("Modern", "Part 1", "5.1 e", "")[6], "")
        self.assertIn("profile#reserved_name", row("StrictIso", "Part 1", "5.1 e", "")[6])
        self.assertIn("profile#reserved_name", row("Modern", "Part 1", "5.5.11", "")[6])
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

    def test_unmapped_grammar_requirement_fails_even_when_all_planned_cases_pass(self):
        requirement = next(row for row in self.rows if row[0] == "Modern" and row[1].startswith("Part 3:")
                           and row[2] == "8.18.1.4")
        unmapped = (*requirement[:6], "", requirement[7])
        key = ("grammars", "iso_grammar_controls", "Modern", "consulted")
        with tempfile.TemporaryDirectory() as tmp, patch.object(coverage, "inventory", return_value=([unmapped], {key})):
            directory = Path(tmp)
            (directory / "evidence").mkdir()
            (directory / "evidence/grammars-Modern-consulted.txt").write_text(key[1] + "\n", encoding="utf-8")
            with redirect_stdout(io.StringIO()), self.assertRaisesRegex(SystemExit, "Missing evidence for 1 required"):
                coverage.report(directory)
            with (directory / "coverage/unmapped.csv").open(encoding="utf-8") as file:
                row, = csv.DictReader(file)
            self.assertEqual((row["mode"], row["ref"]), ("Modern", "8.18.1.4"))

    def test_duplicate_cannot_replace_missing_route(self):
        key = ("behavior", "snapshot", "StrictIso", "managed-il-to-vm")
        reverse = (*key[:3], "managed-vm-to-il")
        unknown = (*key[:3], "other")
        results = [(key, "passed"), (key, "passed"), (unknown, "passed")]
        rows = coverage.reconcile({key, reverse}, results)
        self.assertCountEqual(rows, [(*key, "duplicate"), (*reverse, "missing"), (*unknown, "unexpected")])

    def test_requirements_keep_profiles_repeated_clauses_and_shared_cases_separate(self):
        observed = [(key, coverage.expected_status(*key[:2])) for key in self.plan]
        checks = list(coverage.requirement_results(self.rows, coverage.reconcile(self.plan, observed)))
        self.assertEqual(len(checks), 1022)
        self.assertEqual(Counter(r["mode"] for r in checks if r["kind"] == "executable"
                                 and r["result"] in ("passed", "expected-difference")),
                         {"StrictIso": 464, "Modern": 462})
        self.assertEqual({(s, c, r["mode"], p) for r in checks for s, c, p, _, _ in r["checks"]}, self.plan)
        self.assertGreater(sum(r["planned"] for r in checks), len(self.plan))
        self.assertEqual(sum(r["result"] == "not-planned" for r in checks), 92)
        affected = ("logtalk/functions/abs_1", "iso_abs_1_01", "StrictIso", "managed/direct-il")
        incomplete = coverage.reconcile(self.plan, [(k, s) for k, s in observed if k != affected])
        gaps = [r for r in coverage.requirement_results(self.rows, incomplete) if r["gaps"]]
        self.assertEqual([(r["mode"], r["ref"], r["requirement"], r["gaps"]) for r in gaps],
                         [("StrictIso", "9.1.1", "`abs/1`", 1)])

    def test_expected_difference_requires_the_right_status_on_every_path(self):
        suite, case = "grammarRules", "logtalk/dcgs_graphic_02"
        row = ("Modern", "Part 3", "7.4.4", "Heads", "Done", "executable", f"{suite}#{case}", "")
        checks = [(suite, case, "Modern", path, "expected-difference") for path in coverage.RULE_ROUTES]
        result, = coverage.requirement_results([row], checks)
        self.assertEqual((result["result"], result["passed"], result["differences"]), ("expected-difference", 0, 3))
        self.assertEqual((result["cases"], result["routes"], result["planned"]), (1, 3, 3))
        for status in ("passed", "duplicate", "missing", "failed", "skipped"):
            result, = coverage.requirement_results([row], [*checks[:-1], (*checks[-1][:4], status)])
            self.assertEqual((result["result"], result["gaps"], result["differences"]), ("gap", 1, 2))

    def test_report_counts_shared_execution_once_and_does_not_embed_executable_input(self):
        note = "</script><script>window.bad = true</script>"
        rows = [("Modern", "Part 1", "9.1.1", title, "Done", "executable", "boundary#integer_product", note)
                for title in ("Addition", "Multiplication")]
        results = [("boundary", "integer_product", "Modern", "managed-vm", "passed"),
                   ("boundary", "integer_product", "Modern", "unknown", "unexpected")]
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp)
            coverage.write_report(out, rows, results, "Unexpected route")
            with (out / "requirement-executions.csv").open(encoding="utf-8") as file:
                links = list(csv.DictReader(file))
            self.assertEqual([link["requirement"] for link in links], ["Addition", "Multiplication"])
            self.assertEqual({link["route"] for link in links}, {"managed-vm"})
            summary = json.loads((out / "summary.json").read_text(encoding="utf-8"))
            self.assertEqual(summary["executions"], {"passed": 1, "expected-difference": 0, "gaps": 1})
            self.assertEqual(summary["required"]["Modern"], {"passed": 2})
            self.assertEqual(summary["unexpected"], [list(results[1])])
            html = (out / "index.html").read_text(encoding="utf-8")
            self.assertNotIn(note, html)
            payload = json.loads(html.split('id="data">', 1)[1].split("</script>", 1)[0])
            self.assertEqual(payload["requirements"][0]["tracker_notes"], note)

    def test_rejected_matrix_never_gets_a_green_report(self):
        key = ("review", "sqrt_zero", "Modern", "managed-vm")
        row = ("Modern", "Part 1", "9.3.7", "sqrt/1", "Done", "executable", "review#sqrt_zero", "")
        with tempfile.TemporaryDirectory() as tmp, patch.object(coverage, "inventory", return_value=([row], {key})):
            directory = Path(tmp)
            (directory / "evidence").mkdir()
            (directory / "evidence/review-Modern-managed-vm.txt").write_text("sqrt_zero\n", encoding="utf-8")
            with patch.object(coverage.logtalk_matrix, "matrix", side_effect=ValueError("different revision")):
                with redirect_stdout(io.StringIO()), self.assertRaisesRegex(SystemExit, "different revision"):
                    coverage.report(directory)
            summary = json.loads((directory / "coverage/summary.json").read_text(encoding="utf-8"))
            self.assertIn("different revision", summary["problem"])
            self.assertEqual(summary["executions"]["passed"], 1)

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
