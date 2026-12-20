"""Ordering, logical update, module scope and DCG examples with explicit expected answers."""

import unittest

import iso_properties as properties
import iso_regressions
import iso_shrink
from iso_language_properties import Grammar, Modules, Ordering, Updates, prefixes


class LanguageTests(unittest.TestCase):
    def test_seed_zero_keeps_input_order_and_duplicates(self):
        pair = ("pair", "a", 960)
        box = ("box", 960)
        self.assertEqual(properties.generate(0, "ordering"), Ordering((
            (960.0, -960, 960, 960.0, -960), ("a", "a", "z", 960, "a"), (),
            (pair, box, ("a", 960, "a"), pair, ("box", -960)),
            (960, ("box", pair), ("box", box), "a", ("box", pair)))))
        self.assertEqual(properties.generate(0, "updates"), Updates((
            ("keep", 960), ("keep", 960), ("drop", 1038), ("drop", 960), ("expired", 1038), ("keep", 1038))))
        self.assertEqual(properties.generate(0, "modules"), Modules((
            ("public", 960), ("public", 960), ("public", 1038), ("remote", -960),
            ("remote", -1038), ("hidden", 1038))))
        self.assertEqual(properties.generate(0, "dcg"), Grammar((
            (528, 528, 613), (), (613, 613, 613), (528, 0, 613), (0,), (613, 613, 528, 528, 613))))

    def test_floats_precede_integers_even_when_numerically_larger_or_equal(self):
        self.assertEqual(list(Ordering(((2.0, -1, 2, 2.0),)).events()), [
            'X=unique Y="."(float:2,"."(-1,"."(2,"[]")))',
            'X=stable Y="."("-"(float:2,4),"."("-"(float:2,1),"."("-"(-1,3),"."("-"(2,2),"[]"))))',
            "X=compare(float:2,-1) Y=less", "end"])

    def test_arity_precedes_functor_name_and_equal_keys_keep_descending_positions(self):
        self.assertEqual(list(Ordering(((("z", 3), ("a", 2, 3), ("z", 3)),)).events()), [
            'X=unique Y="."(z(3),"."(a(2,3),"[]"))',
            'X=stable Y="."("-"(z(3),3),"."("-"(z(3),1),"."("-"(a(2,3),2),"[]")))',
            "X=compare(z(3),a(2,3)) Y=less", "end"])

    def test_snapshot_keeps_removed_rows_and_retraction_excludes_reinsertions(self):
        model = Updates((("keep", 1), ("drop", 2), ("keep", 1), ("expired", 3)))
        self.assertEqual(list(model.events()), [
            "X=snapshot Y=anchor", "X=snapshot Y=keep(1)", "X=snapshot Y=drop(2)", "X=snapshot Y=keep(1)",
            "X=fresh Y=front", "X=fresh Y=anchor", "X=fresh Y=keep(1)", "X=fresh Y=keep(1)", "X=fresh Y=last",
            "X=moved Y=1", "X=moved Y=1",
            "X=final Y=front", "X=final Y=anchor", "X=final Y=last", "X=final Y=keep(1)", "X=final Y=keep(1)",
            "end", "db front", "db anchor", "db last", "db keep(1)", "db keep(1)"])

    def test_update_regression_requires_post_query_state(self):
        case = "property#updates_v1_0"
        self.assertFalse(iso_regressions.valid_events(case, ["end"]))
        self.assertFalse(iso_regressions.valid_events(case, ["end", "answer"]))
        self.assertFalse(iso_regressions.valid_events("property#modules_v1_0", ["end", "db front"]))
        self.assertTrue(iso_regressions.valid_events(case, ["end", "db front"]))

    def test_import_and_reexport_preserve_duplicates_and_keep_local_names_separate(self):
        model = Modules((("public", 1), ("remote", 2), ("hidden", 3), ("public", 1)))
        self.assertEqual(list(model.events()), [
            "X=imported Y=1", "X=imported Y=1", "X=local Y=local", "X=qualified Y=2",
            "X=reexported Y=1", "X=reexported Y=1", "X=visibility Y=private", "end"])

    def test_ambiguous_pairs_preserve_both_parses_and_identical_generated_sentences(self):
        self.assertEqual(list(Grammar(((7, 7),)).events()), [
            'X=prefix("."(7,"."(7,"[]"))) Y="[]"', 'X=prefix("."(7,"[]")) Y="."(7,"[]")',
            'X=prefix("."(7,"[]")) Y="[]"', 'X=prefix("[]") Y="."(7,"."(7,"[]"))',
            'X=full Y="."(7,"."(7,"[]"))', 'X=full Y="."(7,"[]")',
            'X=generated Y="."(7,"."(7,"[]"))',
            'X=generated Y="."(7,"."(7,"."(7,"[]")))', 'X=generated Y="."(7,"."(7,"."(7,"[]")))',
            'X=generated Y="."(7,"."(7,"."(7,"."(7,"[]"))))', "end"])

    def test_guard_leaves_rejected_token_and_lookahead_rejects_empty_input(self):
        self.assertEqual(list(prefixes((7, 0, 9))), [((7,), (0, 9)), ((), (7, 0, 9))])
        self.assertEqual(list(Grammar(((), (0,))).events()), ['X=prefix("[]") Y="."(0,"[]")', "end"])

    def test_each_family_can_shrink_the_upper_seed_and_freeze_the_full_trace(self):
        for family in properties.GENERATORS:
            with self.subTest(family=family):
                model = properties.generate(properties.MAX_SEED, family)
                (_, smaller), = iso_shrink.candidates(model)
                self.assertEqual(len(smaller.facts), len(model.facts) - 1)
                self.assertEqual(list(smaller.events()), list(model.events()))
