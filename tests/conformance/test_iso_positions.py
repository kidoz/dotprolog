"""Examples for opaque stream positions, overwrites and repeated reads."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink


class PositionTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "positions"), properties.Positions((
            ("binary", "last", 0, 208, 62, 255),
            ("binary", "middle", 0, 166, 54, 255),
            ("text", "last", 127825, 233, 97, 234),
            ("binary", "start", 0, 165, 76, 255),
            ("text", "middle", 127839, 28450, 98, 28451),
            ("text", "start", 955, 127987, 110, 127988),
            ("fixed", "start", 0, 0, 0, 0))))

    def test_middle_position_after_peek_recovers_a_complete_supplementary_character(self):
        program = properties.Positions((("text", "middle", 955, 129679, 97, 129680),))
        self.assertEqual(list(program.events()), [
            "bytes CEBBF09FAA9061",
            "X=file(text,middle,values(955,129680,129680,97)) "
            "Y=restored(129680,955,129680,eof(-1,past,not,-1,-1))", "end"])

    def test_binary_overwrite_keeps_the_suffix_and_zero_is_distinct_from_eof(self):
        program = properties.Positions((("binary", "middle", 255, 128, 65, 0),))
        self.assertEqual(list(program.events()), [
            "bytes FF0041",
            "X=file(binary,middle,values(255,0,0,65)) "
            "Y=restored(0,255,0,eof(-1,past,not,-1,-1))", "end"])

    def test_each_saved_position_survives_eof_and_pending_lookahead(self):
        for slot, selected in [("start", 129680), ("middle", 955), ("last", 97)]:
            program = properties.Positions((("text", slot, 129680, 954, 97, 955),))
            snapshot, answer, end = program.events()
            self.assertEqual(snapshot, "bytes F09FAA90CEBB61")
            self.assertIn(f"restored({selected},129680,{selected},eof(-1,past,not,-1,-1))", answer)
            self.assertEqual(end, "end")

    def test_each_seed_covers_all_slots_and_replaces_exactly_one_unit(self):
        expected = set(product(("text", "binary"), ("start", "middle", "last")))
        widths = set()
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "positions")
            self.assertEqual({f[:2] for f in program.facts if f[0] != "fixed"}, expected)
            self.assertEqual(len(list(program.events())), 13)
            for kind, _, a, b, c, d in program.facts:
                if kind == "fixed":
                    continue
                self.assertEqual(len({a, b, c, d}), 4)
                if kind == "text":
                    width = len(chr(b).encode("utf-8"))
                    self.assertEqual(len(chr(d).encode("utf-8")), width)
                    self.assertEqual(sum(v > 65535 for v in (a, d)), 1)
                    widths.add(width)
                else:
                    self.assertEqual({a, d}, {0, 255})
        self.assertEqual(widths, {2, 3, 4})

    def test_only_the_reposition_permission_probe_is_silent(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "positions")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f[0] != "fixed"))
            self.assertEqual(list(reduced.events()), list(program.events()))
