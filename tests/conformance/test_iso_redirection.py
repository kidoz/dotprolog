"""Independent examples for redirected I/O across close, redo and catch."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink


class RedirectionTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "redirection"), properties.Redirection((
            ("binary", "direct", 255, 0, 203, 80),
            ("binary", "redo", 255, 0, 204, 67),
            ("binary", "caught", 255, 0, 114, 66),
            ("text", "caught", 28450, 127995, 109, 69),
            ("text", "direct", 127987, 955, 110, 78),
            ("closed", "direct", 0, 0, 0, 0),
            ("text", "redo", 769, 127934, 110, 66))))

    def test_closing_the_current_writer_sends_the_marker_only_to_standard_output(self):
        program = properties.Redirection((("binary", "direct", 255, 0, 203, 80),))
        self.assertEqual(list(program.events()), [
            "out P", "bytes FF00CB",
            "X=redirected(binary,direct,direct(255),0,203) "
            "Y=checks(permission_error(open,source_sink,alias(channel)),"
            "permission_error(input,stream,channel),permission_error(output,stream,channel),expired)", "end"])

    def test_handlers_receive_the_first_scalar_and_continue_at_the_second(self):
        program = properties.Redirection((("text", "caught", 129680, 955, 97, 90),))
        marker, snapshot, answer, end = program.events()
        self.assertEqual((marker, snapshot, end), ("out Z", "bytes F09FAA90CEBB61", "end"))
        self.assertIn("redirected(text,caught(129680),caught(129680),955,97)", answer)

    def test_redo_undoes_the_first_binding_and_preserves_io_and_duplicate_answers(self):
        fact = ("binary", "redo", 0, 255, 17, 65)
        program = properties.Redirection((fact, ("closed", "direct", 0, 0, 0, 0), fact))
        events = list(program.events())
        self.assertEqual(events[:2], ["out A", "bytes 00FF11"])
        self.assertIn("redirected(binary,redo,redo,255,17)", events[2])
        self.assertEqual(events, events[:3] * 2 + ["end"])

    def test_every_seed_exercises_both_stream_types_and_all_control_paths(self):
        expected = set(product(("text", "binary"), ("direct", "redo", "caught")))
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "redirection")
            self.assertEqual({f[:2] for f in program.facts if f[0] != "closed"}, expected)
            self.assertEqual(len(list(program.events())), 19)
            for kind, _, a, b, c, marker in program.facts:
                if kind == "closed":
                    continue
                self.assertTrue(65 <= marker <= 90)
                self.assertEqual(len({a, b, c}), 3)
                if kind == "binary":
                    self.assertEqual({a, b}, {0, 255})
                else:
                    self.assertEqual(sum(v > 65535 for v in (a, b)), 1)

    def test_only_the_silent_probe_after_close_can_be_removed_without_changing_the_trace(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "redirection")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertIn(1, kept)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f[0] != "closed"))
            self.assertEqual(list(reduced.events()), list(program.events()))
