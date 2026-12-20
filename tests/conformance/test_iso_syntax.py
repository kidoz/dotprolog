"""Independent syntax examples for source diagnostics, stream rejection and recovery."""

import unittest
from dataclasses import replace

import iso_properties as properties
import iso_shrink


class SyntaxTests(unittest.TestCase):
    def test_seed_zero_spellings_stay_replayable(self):
        facts = properties.generate(0, "syntax").facts
        self.assertEqual([fact.text for fact in facts], [
            "\n    item563(a     b).\nnext_argument_947.\n",
            "unused.",
            "\n\n item563([a|\n  ]). % ignored.\nnext_tail_943.\n",
            " X = \n   \\+ ;(a,b). % ignored.\nnext_priority_84.\n",
            "\n\n   item563 \n\n extra. % ignored.\nnext_adjacent_308.\n",
            "\n\nitem563(a)", "\n\n  'item563"])

    def test_multiline_diagnostics_and_next_clauses(self):
        events = list(properties.generate(0, "syntax").events())
        self.assertEqual(events[:3], [
            'X=source([Error(DPL0003,syntax.pl,19,1,2,19)],[next_argument_947]) '
            'Y=stream(argument,rejected("DPL0003"),next_argument_947,end_of_file)',
            'X=source([Error(DPL0003,syntax.pl,17,1,4,3)],[next_tail_943]) '
            'Y=stream(tail,rejected("DPL0003"),next_tail_943,end_of_file)',
            'X=source([Error(DPL0004,syntax.pl,9,2,2,4)],[next_priority_84]) '
            'Y=stream(priority,rejected("DPL0004"),next_priority_84,end_of_file)'])

    def test_adjacent_terms_have_distinct_source_and_stream_errors(self):
        example = properties.Malformed("adjacent", "a ", "extra", ". next.", "DPL0005", "next")
        self.assertEqual(list(properties.Syntax((example,)).events()), [
            'X=source([Error(DPL0005,syntax.pl,2,5,1,3)],[next]) '
            'Y=stream(adjacent,rejected("DPL0003"),next,end_of_file)', "end"])

    def test_eof_has_zero_width_and_the_open_quote_has_its_own_diagnostic(self):
        events = list(properties.generate(0, "syntax").events())
        self.assertEqual(events[4:], [
            "X=source([Error(DPL0005,syntax.pl,12,0,3,11)],[]) "
            "Y=stream(missing,rejected(unexpected_end_of_file),end_of_file,end_of_file)",
            "X=source([Error(DPL0002,syntax.pl,4,8,3,3),Error(DPL0005,syntax.pl,12,0,3,11)],[]) "
            "Y=stream(quote,rejected(unexpected_end_of_file),end_of_file,end_of_file)", "end"])

    def test_expected_diagnostic_is_never_passed_to_the_program(self):
        fact = properties.Malformed("missing", "a", "", "", "DPL0005")
        original = properties.Syntax((fact,))
        changed = properties.Syntax((replace(fact, diagnostic="DPL0003"),))
        self.assertIn("sample_example(missing, [97]).", original.source("example"))
        self.assertEqual(original.source("example"), changed.source("example"))
        self.assertNotEqual(list(original.events()), list(changed.events()))

    def test_reduction_retains_all_error_kinds_and_covers_comment_boundaries(self):
        gaps = set()
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "syntax")
            (kept, reduced), = iso_shrink.candidates(program)
            self.assertEqual(kept, tuple(i for i, f in enumerate(program.facts, 1) if f.kind != "skip"))
            self.assertEqual(list(reduced.events()), list(program.events()))
            self.assertEqual([f.kind for f in reduced.facts],
                             ["argument", "tail", "priority", "adjacent", "missing", "quote"])
            for fact in reduced.facts[:4]:
                gaps.add(fact.after.partition(".")[2].split(fact.next_atom)[0])
        self.assertEqual(gaps, {" ", "\n", " /* . */ ", " % ignored.\n"})
