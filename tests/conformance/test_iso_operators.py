"""Examples for runtime operator changes, buffered terms and table snapshots."""

import unittest
from itertools import permutations

import iso_properties as properties
import iso_shrink
from iso_properties import OperatorCase, Operators


class OperatorTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "operators"), Operators((
            OperatorCase("join563", "link577", 947, 49, "yfx", "xfy", "fx"),
            OperatorCase("join563", "link577", 321, 515, "yfx", "xfx", "yf"),
            OperatorCase("join563", "link577", 797, 123, "xfy", "yfx", "xf"),
            OperatorCase("join563", "link577", 584, 460, "xfy", "xfx", "fx"),
            OperatorCase("join563", "link577", 173, 908, "xfx", "yfx", "fy"),
            OperatorCase("join563", "link577", 87, 845, "xfx", "xfy", "yf"),
            OperatorCase("join563", "link577", 350, 0, "invalid", "none", "none"))))

    def test_swapping_priority_and_associativity_changes_both_trees(self):
        case = OperatorCase("foo", "via", 700, 300, "yfx", "xfy", "fx")
        self.assertEqual(case.expressions(), (
            "a foo b via c. a foo b foo c. a foo b via c. a foo b foo c. "
            "a foo b. foo(a,b). foo foo a. foo (foo a)."))
        self.assertEqual(list(Operators((case,)).events()), [
            'X=initial("."(def(700,yfx),"[]"),foo(a,via(b,c)),foo(foo(a,b),c)) '
            'Y=changed("."(def(300,xfy,foo),"."(def(700,xfx,via),"[]")),'
            'via(foo(a,b),c),foo(a,foo(b,c)),syntax,foo(a,b),unary(fx,syntax,foo(foo(a))))', "end"])

    def test_nonassociative_chain_fails_before_or_after_redefinition(self):
        for initial, changed in [("xfx", "yfx"), ("yfx", "xfx")]:
            case = OperatorCase("foo", "via", 1, 999, initial, changed, "yf")
            answer, end = Operators((case,)).events()
            old = "syntax" if initial == "xfx" else "foo(foo(a,b),c)"
            new = "syntax" if changed == "xfx" else "foo(foo(a,b),c)"
            self.assertIn(f"via(foo(a,b),c),{old}) Y=", answer)
            self.assertIn(f"foo(a,via(b,c)),{new},syntax,foo(a,b)", answer)
            self.assertEqual(end, "end")

    def test_snapshot_retains_both_removed_definitions_in_name_order(self):
        case = OperatorCase("via", "foo", 600, 400, "yfx", "xfy", "fy")
        self.assertIn('Y=changed("."(def(600,xfx,foo),"."(def(400,xfy,via),"[]")),',
                      next(Operators((case,)).events()))

    def test_unary_equal_priority_requires_y_or_explicit_grouping(self):
        for spec, expected in [("fx", "syntax"), ("fy", "foo(foo(a))"),
                               ("xf", "syntax"), ("yf", "foo(foo(a))")]:
            case = OperatorCase("foo", "via", 400, 600, "xfy", "xfx", spec)
            suffix = "foo foo a. foo (foo a)." if spec.startswith("f") else "a foo foo. (a foo) foo."
            self.assertTrue(case.expressions().endswith(suffix))
            self.assertIn(f"unary({spec},{expected},foo(foo(a)))", next(Operators((case,)).events()))

    def test_each_seed_covers_all_infix_transitions_and_unary_specifiers(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "operators")
            cases = [f for f in program.facts if f.initial != "invalid"]
            self.assertEqual({(f.initial, f.changed) for f in cases}, set(permutations(("yfx", "xfy", "xfx"), 2)))
            self.assertEqual({f.unary for f in cases}, {"fx", "fy", "xf", "yf"})
            self.assertEqual(len(list(program.events())), 7)
            for case in cases:
                self.assertLess(case.name, case.other)
                self.assertTrue(1 <= min(case.priority, case.alternate) < max(case.priority, case.alternate) <= 999)

    def test_only_the_rejected_declaration_is_silent(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "operators")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f.initial != "invalid"))
            self.assertEqual(list(reduced.events()), list(program.events()))
