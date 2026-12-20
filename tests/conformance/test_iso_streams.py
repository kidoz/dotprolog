"""Independent examples for file bytes, stream permissions and EOF recovery."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink


class StreamTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "streams"), properties.Streams((
            ("binary", "error", 252, 0, 69, 95),
            ("binary", "eof_code", 247, 0, 18, 180),
            ("binary", "reset", 254, 0, 28, 157),
            ("text", "reset", 28450, 127995, 109, 128550),
            ("text", "error", 127987, 955, 110, 128549),
            ("closed", "error", 0, 0, 0, 0),
            ("text", "eof_code", 769, 127934, 110, 128549))))

    def test_text_peeks_return_whole_scalars_and_the_host_checks_utf8(self):
        program = properties.Streams((("text", "reset", 129680, 233, 97, 955),))
        self.assertEqual(list(program.events()), [
            "bytes F09FAA90C3A961CEBB",
            "X=io(text,reset,values(129680,129680,233,233,97),eof(-1,at,-1,past,955,at)) "
            "Y=checks(permission_error(input,stream,probe_out),permission_error(output,text_stream,probe_out),"
            "permission_error(output,stream,probe_in),permission_error(input,text_stream,probe_in),valid)", "end"])

    def test_invalid_text_can_be_reopened_as_binary_and_zero_is_data(self):
        program = properties.Streams((("binary", "error", 255, 0, 128, 99),))
        self.assertEqual(list(program.events()), [
            "bytes FF0080",
            "X=io(binary,error,values(255,255,0,0,128),eof(-1,at,-1,past,"
            "permission_error(input,past_end_of_stream,probe_in),past)) "
            "Y=checks(permission_error(input,stream,probe_out),permission_error(output,binary_stream,probe_out),"
            "permission_error(output,stream,probe_in),permission_error(input,binary_stream,probe_in),"
            "representation_error(character))", "end"])

    def test_only_reset_appends_and_exposes_a_new_unit_after_eof(self):
        for kind, a, b, raw in [("binary", 254, 0, "FE001C"), ("text", 955, 97, "CEBB611C")]:
            for action, suffix, last in [
                ("eof_code", "", "-1,past"),
                ("error", "", "permission_error(input,past_end_of_stream,probe_in),past"),
                ("reset", "00", "0,at"),
            ]:
                program = properties.Streams(((kind, action, a, b, 28, 0),))
                snapshot, answer, end = program.events()
                self.assertEqual(snapshot, "bytes " + raw + suffix)
                self.assertIn(f"eof(-1,at,-1,past,{last}))", answer)
                self.assertEqual(end, "end")

    def test_every_seed_crosses_kind_and_policy_and_exercises_invalid_utf8(self):
        expected = set(product(("text", "binary"), ("error", "eof_code", "reset")))
        positions = set()
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "streams")
            self.assertEqual({f[:2] for f in program.facts if f[0] != "closed"}, expected)
            self.assertEqual(len(list(program.events())), 13)
            for kind, _, a, b, c, _ in program.facts:
                if kind == "text":
                    self.assertEqual(sum(v > 65535 for v in (a, b)), 1)
                    positions.add(a > 65535)
                elif kind == "binary":
                    with self.assertRaises(UnicodeDecodeError):
                        bytes([a, b, c]).decode("utf-8")
        self.assertEqual(positions, {True, False})

    def test_closed_alias_is_the_only_silent_input_and_follows_a_close(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "streams")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertIn(1, kept)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f[0] != "closed"))
            self.assertEqual(list(reduced.events()), list(program.events()))
