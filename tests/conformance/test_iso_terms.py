"""Independent examples for finite term inspection, sharing and standard order."""

import unittest

import iso_properties as properties
import iso_shrink


class TermTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        shared = ("node", ("pair", "B", "A"), "C", ("leaf", "A", "B"))
        self.assertEqual(properties.generate(0, "terms"), properties.Terms((
            ("keep", 78, -64), ("keep", -64, "v2"),
            ("keep", ("z", 78), ("a", -64, -64)), ("skip", "v2", "v2"),
            ("keep", ("f", 78, "v2"), ("g", -64, "v2")),
            ("keep", ("tree", ("leaf", 78), -64), ("tree", ("leaf", -64), 78)),
            ("keep", shared, shared))))

    def test_atomic_terms_have_no_slots_and_singleton_parts(self):
        for value in ("atom", -7):
            term = properties.Terms((("keep", value, value),))
            self.assertEqual(list(term.events()), [
                f"X=shape({value}) Y=info({value},0)", f"X=skeleton({value}) Y={value}",
                f'X=parts({value}) Y="."({value},"[]")', f"X=rebuilt({value}) Y={value}",
                f'X=variables({value}) Y="[]"', f"X=identical({value}) Y={value}",
                f"X=order({value},{value}) Y=equal", "X=ranks Y=ordered", "end"])

    def test_skeleton_positions_are_distinct_even_if_the_arguments_are_identical(self):
        pair = ("pair", "A", "A")
        term = properties.Terms((("keep", pair, pair),))
        self.assertEqual(list(term.events())[1:6], [
            "X=skeleton(pair($0,$0)) Y=pair($1,$2)",
            "X=argument(pair($0,$0),1) Y=$0", "X=argument(pair($0,$0),2) Y=$0",
            'X=parts(pair($0,$0)) Y="."(pair,"."($0,"."($0,"[]")))',
            "X=rebuilt(pair($0,$0)) Y=pair($0,$0)"])

    def test_variable_order_is_depth_first_and_copies_have_their_own_namespace(self):
        nested = ("t", ("p", "B", "A"), "C", ("q", "A", "B"))
        term = properties.Terms((("keep", nested, nested),))
        self.assertIn("keep, t(p(B,A),C,q(A,B)), t(p(B,A),C,q(A,B))", term.source("example"))
        self.assertEqual(list(term.events())[6:9], [
            "X=rebuilt(t(p($0,$1),$2,q($1,$0))) Y=t(p($0,$1),$2,q($1,$0))",
            'X=variables(t(p($0,$1),$2,q($1,$0))) Y="."($0,"."($1,"."($2,"[]")))',
            "X=fresh(t(p($0,$1),$2,q($1,$0))) Y=t(p($3,$4),$5,q($4,$3))"])

    def test_standard_order_uses_arity_before_name_then_nested_arguments(self):
        ordered = [-100, 2, "a", "z", ("z", 99), ("a", 0, 0), ("b", -1, -1),
                   ("t", ("p", 1, 9), "z"), ("t", ("p", 2, 0), "a")]
        self.assertEqual(sorted(reversed(ordered), key=properties.ground_order_key), ordered)
        program = properties.Terms((("keep", ordered[-1], ordered[-2]), ("keep", "z", ("z", 99))))
        self.assertEqual([e for e in program.events() if e.startswith("X=order")], [
            "X=order(t(p(2,0),a),t(p(1,9),z)) Y=greater", "X=order(z,z(99)) Y=less"])

    def test_seed_range_exercises_all_alias_patterns_and_only_reduces_the_filtered_fact(self):
        patterns = set()
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "terms")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, row in enumerate(program.facts, 1) if row[0] == "keep"))
            self.assertEqual(list(reduced.events()), list(program.events()))
            patterns.add(properties.term_text(reduced.facts[-1][1], {}))
        self.assertEqual(len(patterns), 5)
