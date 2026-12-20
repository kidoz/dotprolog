"""Independent traces for nested exceptions, redo and cut scope."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink


class ExceptionTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "exceptions"), properties.Exceptions((
            ("inner", "v563", True), ("failed", "v764", True), ("closed", "v102", True),
            ("cut", "v835", True), ("relay", "v749", False), ("bypass", "v494", True),
            ("inner", "v563", True)), cut_goal=False, cut_handler=False))

    def test_rethrow_on_handler_redo_keeps_the_snapshot_and_fresh_variables(self):
        program = properties.Exceptions((("relay", "red", False), ("relay", "blue", True)), False, False)
        self.assertEqual(list(program.events()), [
            "X=before(relay) Y=red", "X=handler(red) Y=ready",
            "X=outer(relay,pair($0,$1)) Y=recovered(saved(red),pair($2,$3),hit)",
            "X=before(relay) Y=blue", "X=handler(blue) Y=ready",
            "X=outer(relay,pair($0,$0)) Y=recovered(saved(blue),pair($1,$1),hit)", "end"])

    def test_mismatch_failure_and_expired_catch_leave_the_caller_active(self):
        facts = (("bypass", "red", True), ("failed", "lost", False), ("closed", "late", False))
        program = properties.Exceptions(facts, True, True)
        self.assertEqual(list(program.events()), [
            "X=before(bypass) Y=red",
            "X=outer(bypass,pair($0,$0)) Y=recovered(saved(red),pair($1,$1),pass)",
            "X=closed(late) Y=outside", "end"])

    def test_the_two_cuts_are_independent_and_keep_choices_to_their_right(self):
        facts = (("cut", "red", False), ("inner", "blue", True), ("closed", "done", True))
        goal = ["X=goal(red,left) Y=one", "X=goal(red,left) Y=two",
                "X=goal(red,right) Y=one", "X=goal(red,right) Y=two"]
        recovery = [
            "X=inner(saved(blue),pair($0,$0),left) Y=recovered(pair($1,$1),one)",
            "X=inner(saved(blue),pair($0,$0),left) Y=recovered(pair($1,$1),two)",
            "X=inner(saved(blue),pair($0,$0),right) Y=recovered(pair($1,$1),one)",
            "X=inner(saved(blue),pair($0,$0),right) Y=recovered(pair($1,$1),two)"]
        for cut_goal, cut_handler in product((False, True), repeat=2):
            program = properties.Exceptions(facts, cut_goal, cut_handler)
            self.assertEqual(list(program.events()), [
                *(goal[:2] if cut_goal else goal), "X=before(inner) Y=blue",
                *(recovery[:2] if cut_handler else recovery), "X=closed(done) Y=outside", "end"])

    def test_unmatched_throw_prevents_subsequent_answers_and_preserves_sharing(self):
        for shared, pair in [(True, "pair($0,$0)"), (False, "pair($0,$1)")]:
            facts = (("closed", "a", False), ("escape", "b", shared), ("closed", "c", False))
            self.assertEqual(list(properties.Exceptions(facts, False, False).events()), [
                "X=closed(a) Y=outside", f"throw escaped(b,{pair})", "end"])

    def test_default_range_covers_all_switches_and_both_variable_patterns(self):
        programs = [properties.generate(seed, "exceptions") for seed in range(16)]
        self.assertEqual({(p.cut_goal, p.cut_handler, p.facts[-1][0]) for p in programs[:8]},
                         set(product((False, True), (False, True), ("escape", "inner"))))
        for kind in ("inner", "bypass", "relay", "escape"):
            self.assertEqual({shared for p in programs for k, _, shared in p.facts if k == kind}, {False, True})
        for program in programs:
            if program.facts[-1][0] == "inner":
                self.assertEqual(program.facts.count(program.facts[-1]), 2)

    def test_only_the_silent_recovery_can_be_omitted_from_the_model(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "exceptions")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f[0] != "failed"))
            self.assertEqual(list(reduced.events()), list(program.events()))
