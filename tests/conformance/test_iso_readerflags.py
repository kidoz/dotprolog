"""Examples for runtime reader settings, lexical conversion and mode-specific escapes."""

import unittest
from itertools import permutations

import iso_properties as properties
import iso_regressions
import iso_shrink
from iso_properties import ReaderCase, ReaderFlags


class ReaderFlagTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "readerflags"), ReaderFlags((
            ReaderCase("chars", "codes", "z", "a", "h", r"\t", 9, 127973),
            ReaderCase("chars", "atom", "v", "c", "g", r'\"', 34, 127919),
            ReaderCase("codes", "chars", "z", "c", "g", "\\101\\", 65, 127825),
            ReaderCase("invalid", "none", "j", "a", "f", "", 0, 0),
            ReaderCase("codes", "atom", "j", "a", "f", r"\n", 10, 127908),
            ReaderCase("atom", "chars", "v", "a", "f", "\\x3BB\\", 955, 127944),
            ReaderCase("atom", "codes", "q", "c", "h", r"\\", 92, 127774))))

    def test_only_the_bare_atom_changes_and_the_quote_form_follows_the_flag(self):
        case = ReaderCase("atom", "chars", "z", "a", "g", r"\n", 10, 129680)
        row = """row(z,'z',0'z,"z\\n🪐")."""
        self.assertEqual(case.expressions(), row + " " + row + r' z. "\d". z.')
        self.assertEqual(next(ReaderFlags((case,)).events()), (
            'X=enabled(a,z,122,atom,"."(122,"."(10,"."(129680,"[]")))) '
            'Y=disabled(z,z,122,chars,"."(122,"."(10,"."(129680,"[]"))),mapping(a,g,syntax,z))'))

    def test_source_defers_escape_decoding_until_runtime(self):
        case = ReaderCase("chars", "codes", "q", "b", "h", "\\x3BB\\", 955, 129680)
        program = ReaderFlags((case,))
        self.assertIn(r"""row(q,''q'',0''q,"q\\x3BB\\🪐").""", program.source("probe"))
        self.assertEqual(next(program.events()).count('"."(113,"."(955,"."(129680,"[]")))'), 2)

    def test_mode_selection_preserves_the_shared_prefix_and_the_final_end(self):
        model = list(properties.generate(0, "readerflags").events())
        self.assertEqual(len(model), 9)
        for mode, expected in [("StrictIso", "syntax,syntax,syntax"), ("Modern", "27,955,129680")]:
            self.assertEqual(properties.mode_events(model, mode),
                             model[:6] + [f"X=escapes Y=extensions({expected})", "end"])

    def test_promoted_fixture_requires_both_escape_results_in_order(self):
        case = "property#readerflags_v1_0"
        model = list(properties.from_case(case).events())
        self.assertTrue(iso_regressions.valid_events(case, model))
        shared, strict, modern = model[:-3], model[-3], model[-2]
        for tags in [[], [strict], [modern], [modern, strict], [strict, strict], [strict, modern + "x"]]:
            self.assertFalse(iso_regressions.valid_events(case, shared + tags + ["end"]))
        self.assertFalse(iso_regressions.valid_events(case, [strict, modern, *shared, "end"]))

    def test_every_seed_covers_all_transitions_and_portable_escapes(self):
        expected = set(permutations(("chars", "codes", "atom"), 2))
        for seed in (*range(16), properties.MAX_SEED):
            facts = properties.generate(seed, "readerflags").facts
            cases = [f for f in facts if f.initial != "invalid"]
            self.assertEqual({(f.initial, f.changed) for f in cases}, expected)
            self.assertEqual({f.escape: f.value for f in cases}, {
                r"\n": 10, r"\t": 9, r"\\": 92, r'\"': 34, "\\101\\": 65, "\\x3BB\\": 955})
            for f in cases:
                self.assertEqual(len({f.source, f.target, f.replacement}), 3)
                self.assertNotIn(f.source, "row")
                self.assertGreater(f.scalar, 65535)

    def test_only_the_rejected_flag_update_is_silent(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "readerflags")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f.initial != "invalid"))
            self.assertEqual(list(reduced.events()), list(program.events()))
