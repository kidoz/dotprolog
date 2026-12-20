"""Independent examples for the numerical property models."""

import unittest

import iso_properties as properties
from iso_numeric_properties import Bits, Floats, Numbers


class NumericTests(unittest.TestCase):
    def test_seed_zero_keeps_its_inputs(self):
        self.assertEqual(properties.generate(0, "numbers"), Numbers((
            ("decimal", "960"), ("large", "-81129638414606681695789005145024"),
            ("fraction", "-960.25"), ("malformed", "960.0.1"), ("exponent", "960.25e+1"),
            ("mismatch", "960"), ("layout", "  960"))))
        self.assertEqual(properties.generate(0, "floats"), Floats((932, -932, 0, 931, -933, 1, -336)))
        mask = 2**115 - 1
        big = 2**116 + 41043
        self.assertEqual(properties.generate(0, "bits"), Bits((
            (big, mask, 0), (-big, mask, 1), (41043, -big, 116), (mask, mask, 1),
            (-big, -41043, -116), (big, -1, 117), (-41043, 0, -3))))

    def test_number_representation_canonicalizes_exponents_and_layout_after_errors(self):
        model = Numbers((("fraction", "-1.25"), ("malformed", "1.5e+"),
                         ("exponent", "1.25e+1"), ("mismatch", "12"), ("layout", "  12")))
        self.assertEqual(list(model.events()), [
            'X=parsed(fraction,float:-1.25) Y="."(45,"."(49,"."(46,"."(50,"."(53,"[]")))))',
            'X=invalid Y=errors(syntax,syntax,unbound,character)',
            'X=parsed(exponent,float:12.5) Y="."(49,"."(50,"."(46,"."(53,"[]"))))',
            'X=parsed(layout,12) Y="."(49,"."(50,"[]"))', "end"])

    def test_default_seeds_cover_four_malformed_forms_and_large_integers(self):
        suffixes = set()
        for seed in range(16):
            facts = dict(properties.generate(seed, "numbers").facts)
            self.assertLess(int(facts["large"]), -(2**64))
            suffixes.add(facts["malformed"].removeprefix(facts["decimal"]))
        self.assertEqual(suffixes, {"x", ".5e+", ".0.1", " "})

    def test_rounding_ties_truncation_signed_fraction_and_functions(self):
        self.assertEqual(list(Floats((12, -12, 0)).events()), [
            "X=rounding(12) Y=values(1,2,1,2)", "X=parts(12) Y=eighths(1,4)",
            "X=functions(12) Y=values(12,997495,70737)",
            "X=rounding(-12) Y=values(-2,-1,-1,-1)", "X=parts(-12) Y=eighths(-1,-4)",
            "X=functions(-12) Y=values(12,-997495,70737)",
            "X=domain Y=errors(undefined,undefined)", "end"])

    def test_neighbors_of_half_do_not_round_as_ties(self):
        self.assertEqual([e for e in Floats((11, -13)).events() if e.startswith("X=rounding")],
                         ["X=rounding(11) Y=values(1,2,1,1)", "X=rounding(-13) Y=values(-2,-1,-1,-2)"])

    def test_negative_counts_reverse_arithmetic_shifts_without_losing_sign(self):
        self.assertEqual(list(Bits(((-11, 6, 2), (-11, 6, -2))).events()), [
            "X=operands(-11,6,2) Y=bits(4,-9,-13,10,-44,-3)",
            "X=operands(-11,6,-2) Y=bits(4,-9,-13,10,-3,-44)", "end"])

    def test_wide_operand_and_shift_do_not_wrap_at_a_machine_word(self):
        self.assertEqual(list(Bits(((2**64, -1, 64),)).events()), [
            "X=operands(18446744073709551616,-1,64) "
            "Y=bits(18446744073709551616,-1,-18446744073709551617,-18446744073709551617,"
            "340282366920938463463374607431768211456,1)", "end"])
