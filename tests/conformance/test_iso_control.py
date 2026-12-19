"""Choice points, cut boundaries and exception paths of generated control goals."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink


class ControlTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "control"), properties.Control((
            ("pick", "v15"), ("deny", "v16"), ("pick", "v16"),
            ("pick", "v16"), ("pick", "v41"), ("deny", "v16")),
            variable_goal=False, relay=False, escape=False))

    def test_direct_and_meta_cuts_leave_different_choices(self):
        program = properties.Control((("pick", "a"), ("pick", "b"), ("pick", "a")),
                                     variable_goal=True, relay=True, escape=True)
        self.assertEqual(list(program.events())[:9], [
            "X=direct(a) Y=left", "X=direct(a) Y=right", "X=direct(a) Y=left",
            "X=meta(a,kept) Y=left", "X=meta(a,kept) Y=right",
            "X=meta(b,kept) Y=left", "X=meta(b,kept) Y=right",
            "X=meta(a,kept) Y=left", "X=meta(a,kept) Y=right"])

    def test_once_skips_equal_values_and_negation_preserves_allowed_duplicates(self):
        facts = (("pick", "a"), ("pick", "a"), ("deny", "b"), ("pick", "b"), ("pick", "c"))
        program = properties.Control(facts, variable_goal=False, relay=False, escape=False)
        events = [e for e in program.events() if e.startswith(("X=first", "X=allowed"))]
        self.assertEqual(events, [
            "X=first(a) Y=b", "X=first(a) Y=again", "X=first(a) Y=b", "X=first(a) Y=again",
            "X=first(b) Y=a", "X=first(b) Y=again", "X=first(c) Y=a", "X=first(c) Y=again",
            "X=allowed Y=a", "X=allowed Y=a", "X=allowed Y=c"])

    def test_reduced_inputs_can_fail_before_the_cut_or_inside_once(self):
        empty = properties.Control((("deny", "a"),), False, False, False)
        self.assertEqual(list(empty.events())[:3], [
            "X=direct(leaked) Y=branch", "X=direct(leaked) Y=clause", "X=before Y=ok"])
        same = properties.Control((("pick", "a"), ("pick", "a")), False, False, False)
        self.assertFalse(any(e.startswith("X=first") for e in same.events()))

    def test_default_seeds_cover_all_call_and_exception_paths(self):
        programs = [properties.generate(seed, "control") for seed in range(16)]
        self.assertEqual({(p.variable_goal, p.relay, p.escape) for p in programs},
                         set(product((False, True), repeat=3)))
        for seed, program in enumerate(programs):
            source = program.source(f"control_v1_{seed}")
            self.assertEqual("call(Goal)" in source, bool(seed & 1))
            self.assertEqual("throw(relay(T))" in source, bool(seed & 2))
            self.assertEqual("throw(escaped(token))" in source, bool(seed & 4))
            events = list(program.events())
            expected = ["X=before Y=ok", "X=recovered(token) Y=left",
                        "X=recovered(token) Y=right", "X=outside Y=ok"]
            if seed & 4:
                expected.append("throw escaped(token)")
            self.assertEqual(events[events.index("X=before Y=ok"):], expected + ["end"])

    def test_only_a_redundant_denial_can_be_removed(self):
        for seed in (*range(16), properties.MAX_SEED):
            original = properties.generate(seed, "control")
            candidates = list(iso_shrink.candidates(original))
            self.assertTrue(candidates)
            for kept, reduced in candidates:
                removed, = set(range(1, 7)) - set(kept)
                self.assertEqual(original.facts[removed - 1][0], "deny")
                self.assertEqual(list(reduced.events()), list(original.events()))
