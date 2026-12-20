"""Examples for scalar boundaries and the exact order of atom alternatives."""

import unittest

import iso_properties as properties
import iso_shrink
from iso_properties import AtomCase, Atoms


class AtomTests(unittest.TestCase):
    def test_seed_zero_replays_the_same_scalar_sequences_and_order(self):
        self.assertEqual(properties.from_case("property#atoms_v1_0"), Atoms((
            AtomCase("twice", (127987, 122, 127987, 122), (127987, 122)),
            AtomCase("edges", (0, 55295, 57344, 1114111)),
            AtomCase("invalid", (122, 57343)),
            AtomCase("empty", ()),
            AtomCase("accent", (101, 769, 127987), (769,)),
            AtomCase("overlap", (127987, 127987, 127987), (127987, 127987)),
            AtomCase("absent", (127987, 122), (122, 127987)))))

    def test_empty_atom_has_one_answer_for_each_operation(self):
        self.assertEqual(list(Atoms((AtomCase("empty", ()),)).events()), [
            'X=whole(empty,0) Y="[]"', 'X=split(empty,"[]") Y="[]"', 'X=half(empty) Y="[]"',
            'X=slice(empty,0,0,0) Y="[]"', 'X=match(empty) Y=at(0,0,0)',
            'X=center(empty,0,0) Y="[]"', "end"])

    def test_supplementary_character_occupies_one_position_in_every_split_and_slice(self):
        model = Atoms((AtomCase("p", (97, 128512), (97,)),))
        self.assertEqual(list(model.events()), [
            'X=whole(p,2) Y="."(97,"."(128512,"[]"))',
            'X=split(p,"[]") Y="."(97,"."(128512,"[]"))',
            'X=split(p,"."(97,"[]")) Y="."(128512,"[]")',
            'X=split(p,"."(97,"."(128512,"[]"))) Y="[]"',
            'X=slice(p,0,0,2) Y="[]"', 'X=slice(p,0,1,1) Y="."(97,"[]")',
            'X=slice(p,0,2,0) Y="."(97,"."(128512,"[]"))',
            'X=slice(p,1,0,1) Y="[]"', 'X=slice(p,1,1,0) Y="."(128512,"[]")',
            'X=slice(p,2,0,0) Y="[]"', 'X=match(p) Y=at(0,1,1)',
            'X=center(p,0,2) Y="."(97,"."(128512,"[]"))', 'X=center(p,1,0) Y="[]"', "end"])

    def test_overlapping_matches_and_empty_pattern_keep_every_offset(self):
        model = Atoms((AtomCase("repeat", (97, 97, 97), (97, 97)),
                       AtomCase("accent", (101, 769)), AtomCase("absent", (101, 769), (233,))))
        self.assertEqual([e for e in model.events() if e.startswith("X=match")], [
            "X=match(repeat) Y=at(0,2,1)", "X=match(repeat) Y=at(1,2,0)",
            "X=match(accent) Y=at(0,0,2)", "X=match(accent) Y=at(1,0,1)",
            "X=match(accent) Y=at(2,0,0)"])

    def test_shared_arguments_require_identical_halves_or_equal_margins(self):
        model = Atoms((AtomCase("even", (0, 97, 0, 97)), AtomCase("odd", (0, 97, 0))))
        self.assertEqual([e for e in model.events() if e.startswith("X=half")],
                         ['X=half(even) Y="."(0,"."(97,"[]"))'])
        self.assertEqual([e for e in model.events() if e.startswith("X=center(odd")], [
            'X=center(odd,0,3) Y="."(0,"."(97,"."(0,"[]")))', 'X=center(odd,1,1) Y="."(97,"[]")'])

    def test_default_range_exercises_each_invalid_scalar_without_embedding_it_in_source(self):
        bad = set()
        for seed in range(16):
            model = properties.generate(seed, "atoms")
            invalid, = (f for f in model.facts if f.kind == "invalid")
            bad.add(invalid.codes[-1])
            source = model.source("probe")
            self.assertTrue(source.isascii())
            self.assertIn(f"sample_probe(invalid, {list(invalid.codes)}, []).", source)
            self.assertIn("error(representation_error(character_code), _)", source)
            self.assertEqual(len(list(model.events())), 112)
        self.assertEqual(bad, {-1, 0xD800, 0xDFFF, 0x110000})

    def test_only_the_silent_error_case_can_be_removed_without_changing_answers(self):
        model = properties.generate(0, "atoms")
        (kept, reduced), = iso_shrink.candidates(model)
        self.assertEqual(kept, (1, 2, 4, 5, 6, 7))
        self.assertEqual(list(reduced.events()), list(model.events()))
        self.assertNotIn("sample_probe(invalid,", reduced.source("probe"))
