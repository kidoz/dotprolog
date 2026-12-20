"""Known spellings, parsed shapes and independent namespaces for read-write-read."""

import unittest

import iso_properties as properties
import iso_shrink


class RoundTripTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "roundtrip"), properties.RoundTrip((
            ("'Name 563''s'", "Name 563's", False),
            ("'e\u0301🪐'", "e\u0301🪐", True),
            (r"'a\tb'", "a\tb", False),
            ("unused", None, False),
            ("(a - b) * c", ('"*"', ('"-"', "a", "b"), "c"), False),
            ("a - (b - c)", ('"-"', "a", ('"-"', "b", "c")), True),
            ("node(A,pair(B,A),C)", ("node", "A", ("pair", "B", "A"), "C"), False))))

    def test_input_spelling_is_distinct_from_the_decoded_atom(self):
        program = properties.RoundTrip((("'a''b'", "a'b", False), (r"'a\nb'", "a\nb", True)))
        source = program.source("example")
        self.assertIn("sample_example(atom, [39,97,39,39,98,39], false).", source)
        self.assertIn("sample_example(atom, [39,97,92,110,98,39], true).", source)
        self.assertEqual(list(program.events()), [
            'X="."(97,"."(39,"."(98,"[]"))) Y="."(97,"."(39,"."(98,"[]")))',
            'X="."(97,"."(10,"."(98,"[]"))) Y="."(97,"."(10,"."(98,"[]")))', "end"])

    def test_unicode_uses_scalar_values_and_preserves_combining_marks(self):
        program = properties.RoundTrip((("'é🪐'", "é🪐", True), ("'e\u0301🪐'", "e\u0301🪐", True)))
        self.assertEqual(list(program.events()), [
            'X="."(233,"."(129680,"[]")) Y="."(233,"."(129680,"[]"))',
            'X="."(101,"."(769,"."(129680,"[]"))) Y="."(101,"."(769,"."(129680,"[]")))', "end"])

    def test_precedence_and_association_in_both_writer_modes(self):
        trees = {
            "a - b * c": '"-"(a,"*"(b,c))', "(a - b) * c": '"*"("-"(a,b),c)',
            "a - b - c": '"-"("-"(a,b),c)', "a - (b - c)": '"-"(a,"-"(b,c))',
        }
        seen = set()
        for seed in range(16):
            for fact in properties.generate(seed, "roundtrip").facts:
                source, _, canonical = fact
                if source in trees:
                    tree = trees[source]
                    self.assertEqual(list(properties.RoundTrip((fact,)).events()), [f"X={tree} Y={tree}", "end"])
                    seen.add((source, canonical))
        self.assertEqual(seen, {(source, mode) for source in trees for mode in (False, True)})

    def test_shared_slots_are_fresh_on_the_second_read(self):
        answers = [list(properties.generate(seed, "roundtrip").events())[-2] for seed in range(5)]
        self.assertEqual(answers, [
            "X=node($0,pair($1,$0),$2) Y=node($3,pair($4,$3),$5)",
            "X=node($0,pair($1,$0),$0) Y=node($2,pair($3,$2),$2)",
            "X=node($0,pair($1,$0),$1) Y=node($2,pair($3,$2),$3)",
            "X=node($0,pair($0,$0),$1) Y=node($2,pair($2,$2),$3)",
            "X=node($0,pair($0,$0),$0) Y=node($1,pair($1,$1),$1)"])

    def test_reduction_preserves_every_observable_input_and_its_order(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "roundtrip")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, row in enumerate(program.facts, 1) if row[1] is not None))
            self.assertEqual(len(reduced.facts), 6)
            self.assertEqual(list(reduced.events()), list(program.events()))
