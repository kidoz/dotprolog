"""Independent examples for each property model and the shared replay lifecycle."""

import io
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_group
import iso_history as history
import iso_properties as properties
import iso_regressions
import iso_shrink


class FamilyTests(unittest.TestCase):
    def test_v1_seed_zero_inputs_stay_compatible_with_saved_replays(self):
        self.assertEqual(properties.generate(0, "unification"), properties.Unification((
            ("pair", "box(b)", "other", "0"), ("pair", "0", "box(b)", "box(b)"),
            ("wrong", "box(b)", "box(b)", "box(b)"), ("pair", "box(b)", "0", "0"),
            ("pair", "0", "box(b)", "box(b)"), ("pair", "0", "0", "0"),
            ("pair", "11", "box(box(b))", "box(box(b))")), single=0))
        self.assertEqual(properties.generate(0, "sharing"), properties.Sharing((
            ("keep", "AAA"), ("copy", "ABC"), ("skip", "ABA"),
            ("keep", "ABA"), ("copy", "AAB"), ("keep", "ABB"))))
        self.assertEqual(properties.generate(0, "backtracking"), properties.Backtracking((6, 0, -4, 2, 6)))
        self.assertEqual(properties.generate(0, "arithmetic"), properties.Arithmetic((
            (7517, 13), (-7517, 13), (7517, -13), (-7517, -13),
            (9444732965739290434909, -13), (7517, 0), (13, 13))))

    def test_nested_unification_checks_both_occurrences_and_the_functor(self):
        for single in range(3):
            values = ["box(a)", "box(a)"]
            values.insert(single, "0")
            good = ("pair", *values)
            program = properties.Unification((("pair", "a", "b", "c"), good, ("wrong", *values), good), single)
            self.assertEqual(list(program.events()), ["X=box(a) Y=0", "X=box(a) Y=0", "end"])

    def test_aliases_survive_copy_but_copies_are_fresh(self):
        program = properties.Sharing((("keep", "ABA"), ("skip", "AAA"), ("copy", "ABA"), ("copy", "ABC")))
        self.assertEqual(list(program.events()), [
            "X=node($0,pair($1,$0)) Y=view($0,$0,$1)",
            "X=node($0,pair($1,$0)) Y=view($2,$2,$3)",
            "X=node($0,pair($1,$2)) Y=view($3,$4,$5)", "end"])

    def test_redo_order_includes_the_final_branch_and_repeated_choices(self):
        program = properties.Backtracking((2, 0, -3, 2))
        left = ["X=pair(2,-3) Y=left", "X=pair(2,-3) Y=right", "X=done Y=2"]
        right = ["X=pair(-3,2) Y=left", "X=pair(-3,2) Y=right"]
        self.assertEqual(list(program.events()), left + right * 2 + ["X=done Y=-3"] + left + ["end"])
        self.assertEqual(list(properties.Backtracking((0,)).events()), ["end"])

    def test_integer_arithmetic_has_no_float_rounding_and_throw_stops_redo(self):
        program = properties.Arithmetic(((-7, 3), (7, -3), (-7, -3), (9007199254740995, 2), (1, 0), (1, 1)))
        self.assertEqual(list(program.events()), [
            "X=input(-7,3) Y=result(-2,-1,2)", "X=input(7,-3) Y=result(-2,1,-2)",
            "X=input(-7,-3) Y=result(2,-1,-1)",
            "X=input(9007199254740995,2) Y=result(4503599627370497,1,1)",
            "throw error(evaluation_error(zero_divisor),$0)", "end"])

    def test_default_range_and_upper_boundary_are_reproducible_in_every_family(self):
        for family in properties.FAMILIES:
            programs = [properties.generate(seed, family) for seed in range(16)]
            self.assertEqual(len(set(programs)), 16)
            for seed in (*range(16), properties.MAX_SEED):
                case = f"property#{family}_v1_{seed}"
                program = properties.from_case(case)
                self.assertEqual(program, properties.generate(seed, family))
                self.assertTrue(1 <= len(program.facts) <= 7)
                self.assertTrue(iso_regressions.valid_events(case, list(program.events())))
                self.assertEqual(properties.identity(case), (family, seed))
        rows = [(case, "Modern", "vm-il") for case in properties.selection(0, 32, "all")]
        self.assertEqual(len(list(properties.fixtures(rows))), 32 * len(properties.FAMILIES))
        with self.assertRaises(ValueError):
            list(properties.fixtures(rows + [("property#walk_v1_32", "Modern", "vm-il")]))

    def test_all_new_families_shrink_and_freeze_the_same_oracle(self):
        with tempfile.TemporaryDirectory() as tmp, redirect_stdout(io.StringIO()), \
                patch.object(iso_regressions, "ROOT", Path(tmp) / "iso-regressions"):
            for family in properties.FAMILIES[1:]:
                name = family + "_v1_0"
                original = properties.from_case("property#" + name)
                kept, smaller = next(iso_shrink.candidates(original))
                self.assertLess(len(kept), len(original.facts))
                self.assertEqual(smaller.facts, tuple(original.facts[i - 1] for i in kept))
                self.assertEqual(list(smaller.events()), list(original.events()))
                iso_regressions.save(("property#" + name, "Modern", "vm-il"), smaller)
                source = (iso_regressions.ROOT / (name + ".pl")).read_text()
                self.assertTrue(source.endswith(smaller.source(name)))
                self.assertEqual([s[9:] for s in source.splitlines() if s.startswith("% expect ")],
                                 list(original.events()))
            self.assertEqual(set(iso_regressions.inventory(Path(tmp))), {
                ("differential#unification_v1_0", "8.2.1", "="),
                ("differential#sharing_v1_0", "8.5.4", "copy_term"),
                ("differential#backtracking_v1_0", "7.8.6", ";"),
                ("differential#arithmetic_v1_0", "9.1.1", "//"),
                ("differential#database_v1_0", "8.9.3", "retract"),
                ("differential#control_v1_0", "7.8.4", "!"),
                ("differential#collection_v1_0", "8.10.2", "bagof"),
                ("differential#terms_v1_0", "8.5.1", "functor"),
                ("differential#roundtrip_v1_0", "8.14.1", "read_term"),
                ("differential#syntax_v1_0", "5.1", "read_term"),
                ("differential#exceptions_v1_0", "7.8.9", "catch"),
                ("differential#streams_v1_0", "8.11.5", "open"),
                ("differential#positions_v1_0", "8.11.9", "set_stream_position"),
                ("differential#redirection_v1_0", "8.11.4", "set_output"),
                ("differential#fileterms_v1_0", "8.14.1", "read_term"),
                ("differential#operators_v1_0", "8.14.3", "op"),
                ("differential#readerflags_v1_0", "8.17.1", "set_prolog_flag"),
                ("differential#atoms_v1_0", "8.16.3", "sub_atom"),
                ("differential#numbers_v1_0", "8.16.8", "number_codes"),
                ("differential#floats_v1_0", "9.3.7", "sqrt"),
                ("differential#bits_v1_0", "9.4.6", "xor"),
                ("differential#ordering_v1_0", "8.4.4", "keysort"),
                ("differential#updates_v1_0", "8.9.5", "retractall"),
                ("differential#modules_v1_0", "6.2.5.2", "import"),
                ("differential#dcg_v1_0", "8.18.1.1", "phrase")})

    def test_plan_and_replay_selection_distinguish_equal_seeds(self):
        with redirect_stdout(io.StringIO()) as output, patch.object(iso_group, "run") as run:
            self.assertEqual(iso_group.main(["--suite", "property", "--family", "all", "--list"]), 0)
            run.assert_not_called()
        self.assertEqual(output.getvalue().splitlines(), [
            f"property#{family}_v1_{seed}\t{mode}\tmatrix"
            for family in properties.FAMILIES for seed in range(16) for mode in history.MODES])
        with redirect_stdout(io.StringIO()), patch.object(iso_group, "run", return_value=0) as run:
            for args in (["--case", "property#sharing_v1_6"],
                         ["--suite", "property", "--family", "sharing", "--seed", "6"]):
                self.assertEqual(iso_group.main([*args, "--route", "vm-il", "--mode", "StrictIso"]), 0)
                self.assertEqual(run.call_args.args[0], [("property#sharing_v1_6", "StrictIso", "vm-il")])

    def test_invalid_families_never_reach_the_runner(self):
        for args in (["--suite", "all"], ["--suite", "property", "--case", "walk_v1_6"],
                     ["--failed"], ["--repro", "example"], ["--suite", "property", "--family", "typo"]):
            with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                iso_group.main(["--family", "sharing", *args])
        for case in ("property#sharing_v1_01", "property#arithmetic_v1_4294967296",
                     "property#unknown_v1_0", "property#unification_v2_1"):
            self.assertFalse(history.valid_id(case))
