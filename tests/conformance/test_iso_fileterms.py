"""Examples for term boundaries, metadata and recovery on real text files."""

import unittest
from itertools import product

import iso_properties as properties
import iso_shrink
from iso_properties import FileTerm, FileTerms


class FileTermTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "fileterms"), FileTerms((
            FileTerm("argument", "inline", "漢. \U0001f329", "ABB"),
            FileTerm("argument", "lines", "漢. \U0001f3e5", "BAB"),
            FileTerm("tail", "inline", "é. \U0001f35f", "BAA"),
            FileTerm("invalid", "", "", ""),
            FileTerm("tail", "lines", "漢. \U0001f333", "BBA"),
            FileTerm("priority", "inline", "e\u0301. \U0001f3f6", "ABA"),
            FileTerm("priority", "lines", "é. \U0001f3fb", "AAB"))))

    def test_multiline_file_preserves_unicode_names_and_fresh_reads(self):
        program = FileTerms((FileTerm("priority", "lines", "λ. 🪐", "BAA"),))
        snapshot, answer, end = program.events()
        self.assertEqual(bytes.fromhex(snapshot.removeprefix("bytes ")), (
            b"row('\xce\xbb. \xf0\x9f\xaa\x90',triple(Right,Left,Left)). % ignored.\n"
            b"X = \\+ ;(a,b). % ignored.\ntail(Right,Left,Right).\n"))
        self.assertEqual(answer, (
            'X=row("."(955,"."(46,"."(32,"."(129680,"[]")))),triple($0,$1,$1),'
            'names("Right",$0,"Left",$1),vars($0,$1),single("Right",$0)) '
            'Y=recovery(priority,rejected("DPL0004"),tail($2,$3,$2),end_of_file,tail($4,$5,$4))'))
        self.assertEqual(end, "end")

    def test_inline_comments_and_quoted_stops_are_inside_the_buffer(self):
        for kind, bad in [("argument", "bad(a b)"), ("tail", "bad([a|])")]:
            program = FileTerms((FileTerm(kind, "inline", "e\u0301. 🪐", "ABA"),))
            snapshot, answer, _ = program.events()
            self.assertEqual(bytes.fromhex(snapshot[6:]).decode(), (
                "row('e\u0301. 🪐',triple(Left,Right,Left)). /* . */ "
                f"{bad}. /* . */ tail(Right,Left,Right).\n"))
            self.assertIn('single("Right",$1)', answer)
            self.assertIn(f'recovery({kind},rejected("DPL0003"),tail($2,$3,$2)', answer)

    def test_singleton_identity_depends_on_occurrences_and_first_seen_order(self):
        for pattern, name, label in [
            ("AAB", "Right", "$1"), ("ABA", "Right", "$1"), ("ABB", "Left", "$0"),
            ("BAA", "Right", "$0"), ("BAB", "Left", "$1"), ("BBA", "Left", "$1"),
        ]:
            program = FileTerms((FileTerm("argument", "inline", "λ. 🪐", pattern),))
            self.assertIn(f'single("{name}",{label})', list(program.events())[1])

    def test_every_seed_crosses_error_and_layout_and_uses_each_sharing_pattern(self):
        expected = set(product(("argument", "tail", "priority"), ("inline", "lines")))
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "fileterms")
            rows = [f for f in program.facts if f.kind != "invalid"]
            self.assertEqual({(f.kind, f.layout) for f in rows}, expected)
            self.assertEqual({f.pattern for f in rows}, {"AAB", "ABA", "ABB", "BAA", "BAB", "BBA"})
            self.assertTrue(all(". " in f.label and ord(f.label[-1]) > 65535 for f in rows))
            self.assertEqual(len(list(program.events())), 13)

    def test_only_the_invalid_option_probe_is_silent(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "fileterms")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f.kind != "invalid"))
            self.assertEqual(list(reduced.events()), list(program.events()))
