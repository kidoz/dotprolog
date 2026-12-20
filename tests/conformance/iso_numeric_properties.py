"""Seeded numeric conversions, binary64 calculations and unbounded integer operations."""

import math
from dataclasses import dataclass

from iso_property_model import FactProgram, list_term


@dataclass(frozen=True)
class Numbers(FactProgram):
    facts: tuple[tuple[str, str], ...]
    rule = "numbers"

    def arguments(self, fact):
        kind, text = fact
        return f"{kind}, {list(map(ord, text))}"

    def body(self, predicate):
        return f"""{predicate}(Kind, Codes), atom_codes(A, Codes), atom_chars(A, Chars),
    ( Kind == mismatch -> number_codes(0, Codes), X = unexpected, Y = A
    ; Kind == malformed ->
        catch(number_codes(_, Codes), error(syntax_error(illegal_number), _), C = syntax),
        catch(number_chars(_, Chars), error(syntax_error(illegal_number), _), H = syntax),
        catch(number_codes(_, [49|_]), error(instantiation_error, _), I = unbound),
        catch(number_chars(_, [ab]), error(type_error(character, ab), _), T = character),
        X = invalid, Y = errors(C, H, I, T)
    ; number_codes(N, Codes), number_chars(M, Chars), N == M,
      number_codes(N, Canonical), number_chars(M, Printed),
      atom_chars(Text, Printed), atom_codes(Text, Canonical),
      number_codes(N, [First|Tail]), Canonical == [First|Tail],
      X = parsed(Kind, N), Y = Canonical
    )"""

    def events(self):
        for kind, text in self.facts:
            if kind == "mismatch":
                continue
            if kind == "malformed":
                yield "X=invalid Y=errors(syntax,syntax,unbound,character)"
                continue
            # The generated fractions are exact quarters or halves of small integers.
            if kind in ("fraction", "exponent"):
                canonical = str(float(text))
                value = "float:" + canonical
            else:
                value = canonical = str(int(text))
            yield f"X=parsed({kind},{value}) Y={list_term(map(ord, canonical))}"
        yield "end"


def numbers(next_int):
    n = 1 + next_int(9999)
    big = (1 << (65 + next_int(64))) + n
    bad = ("x", ".5e+", ".0.1", " ")[next_int(4)]
    return Numbers((("decimal", str(n)), ("large", str(-big)), ("fraction", f"-{n}.25"),
                    ("malformed", f"{n}{bad}"), ("exponent", f"{n}.25e+1"),
                    ("mismatch", str(n)), ("layout", f"  {n}")))


@dataclass(frozen=True)
class Floats(FactProgram):
    facts: tuple[int, ...]
    rule = "floats"

    def arguments(self, fact):
        return str(fact)

    def body(self, predicate):
        return f"""{predicate}(K), V is K / 8.0,
    ( K =:= 0 ->
        catch((_ is sqrt(-1.0)), error(evaluation_error(undefined), _), S = undefined),
        catch((_ is log(V)), error(evaluation_error(undefined), _), L = undefined),
        X = domain, Y = errors(S, L)
    ; abs(K) > 1,
      ( F is floor(V), C is ceiling(V), T is truncate(V), R is round(V),
        X = rounding(K), Y = values(F, C, T, R)
      ; I is float_integer_part(V), P is float_fractional_part(V),
        float(I), float(P), V =:= I + P, E is truncate(P * 8),
        Total is truncate(I), X = parts(K), Y = eighths(Total, E)
      ; Root is sqrt(V * V), float(Root), A is round(Root * 8),
        B is round(sin(V) * 1000000), D is round(cos(V) * 1000000),
        X = functions(K), Y = values(A, B, D)
      )
    )"""

    def events(self):
        for k in self.facts:
            if k == 0:
                yield "X=domain Y=errors(undefined,undefined)"
            elif abs(k) > 1:
                v = k / 8
                integer = math.trunc(v)
                # ISO round/1 breaks ties toward positive infinity.
                yield f"X=rounding({k}) Y=values({k // 8},{-(-k // 8)},{integer},{(k + 4) // 8})"
                yield f"X=parts({k}) Y=eighths({integer},{k - 8 * integer})"
                sine = math.floor(math.sin(v) * 1_000_000 + 0.5)
                cosine = math.floor(math.cos(v) * 1_000_000 + 0.5)
                yield f"X=functions({k}) Y=values({abs(k)},{sine},{cosine})"
        yield "end"


def floats(next_int):
    half = 8 * (1 + next_int(128)) + 4
    return Floats((half, -half, 0, half - 1, -half - 1, 1, -8 * (1 + next_int(64))))


@dataclass(frozen=True)
class Bits(FactProgram):
    facts: tuple[tuple[int, int, int], ...]
    rule = "bits"

    def arguments(self, fact):
        return ", ".join(map(str, fact))

    def body(self, predicate):
        return rf"""{predicate}(A, B, Shift), A =\= B,
    And is A /\ B, Or is A \/ B, Diff is xor(A, B), Inverted is \ A,
    Left is A << Shift, Right is A >> Shift,
    X = operands(A, B, Shift), Y = bits(And, Or, Diff, Inverted, Left, Right)"""

    def events(self):
        for a, b, shift in self.facts:
            if a == b:
                continue
            # Negative counts reverse direction. Division rounds down for negative operands.
            factor = 2 ** abs(shift)
            left, right = a * factor, a // factor
            if shift < 0:
                left, right = right, left
            yield (f"X=operands({a},{b},{shift}) "
                   f"Y=bits({a & b},{a | b},{a ^ b},{-1 - a},{left},{right})")
        yield "end"


def bits(next_int):
    width = 65 + next_int(64)
    low = 2 * next_int(32768) + 1
    big = (1 << width) + low
    mask = (1 << (width - 1)) - 1
    return Bits(((big, mask, 0), (-big, mask, 1), (low, -big, width), (mask, mask, 1),
                 (-big, -low, -width), (big, -1, width + 1), (-low, 0, -3)))
