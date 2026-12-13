# Language modes and text

Modern and StrictIso share the same ISO core and implementation-defined defaults.
Modern adds [documented extensions](../reference/modern-mode-tracker.md#extensions).
StrictIso rejects implementation-specific features. Conformance remains partial.
The [compatibility ledger](../reference/swi-compatibility.md) describes how individual
Modern predicates compare with SWI-Prolog.

## Grammar controls

Modern interprets `m:token` in a grammar body as a qualified grammar call and
`*->` as soft cut. StrictIso expands those terms as calls to `(:)/4` and
`(*->)/4`. The same distinction applies to rule heads. For example, StrictIso
accepts `':'(a,b) --> [x].` as a rule for `(:)//2`. Modern rejects that head.

In Modern, a qualifier can cover a sequence. In `phrase(m:([a], token), Input)`,
`[a]` matches the first terminal and `token//0` runs in `m`. StrictIso passes
`m`, the sequence, the input and the remainder to `(:)/4`.

## Text representation is a separate choice

Modern starts `double_quotes` at `chars`, so `"abc"` is a list of one-character atoms:
`[a,b,c]`. StrictIso starts with the same implementation-defined value: selecting the strictly
conforming profile rejects implementation-specific features, but does not select another processor
characteristic. A program that prefers code lists can explicitly select `codes` in either mode,
producing `[97,98,99]`.

Both modes also accept `atom`. Reading double quotes as strings requires starting Modern
with `--flag double_quotes=string` or an equivalent host or project override. A directive
alone cannot enable this non-ISO setting. Modern string predicates work with the default
reading too. Strings are interned for the program's lifetime,
so a long-running host that creates unbounded distinct strings must account for their storage.

Both modes count Unicode code points, so an emoji is one character wherever text is measured,
split, read, or sorted. .NET storage and diagnostic source coordinates remain UTF-16; they do not
change the Prolog character model.

## Character conversion and rational literals

Both modes start with `char_conversion=on`. For example, after `:- char_conversion(x, y).`,
the fact `p(x).` defines `p(y)`. Use `set_prolog_flag(char_conversion, off)` to disable conversion.

Modern reads `1r3` as one third unless the name following the integer is a declared infix or
postfix operator. After `:- op(200, xf, r3).`, both modes read `1r3` as `r3(1)`. In Modern,
`1r2 < 1` succeeds by arithmetic value, while `1 @< 1r2` succeeds by term type.

## Some text reads differently

Negative numbers follow ISO in both modes: `- 1`, `'-'1`, and `- /* comment */ 1` are the integer
−1. `number_chars/2` and `number_codes/2` use the same rule, so `number_chars(N, "- 1")` gives −1
in either mode.

A few other spellings mean one thing in ISO and another in SWI-Prolog. StrictIso reads them as the
standard does, and Modern as SWI-Prolog does, so that SWI-style programs load unchanged:

- An atom that is an operator needs brackets to be the operand of another operator in StrictIso:
  `X = -` is a syntax error there and `X = (-)` is not. As an argument or a list element it
  stands bare in both modes, as in `f(-)` and `[:-, -]`.
- `\e` is an escape only in Modern, as are `\uXXXX` and `\UXXXXXXXX`. A back-quoted `` `text` `` is
  a syntax error in StrictIso and an atom in Modern.
- `1_000_000` reads as one integer in Modern — an underscore and following layout text separate
  digit groups of integer, radix, and rational literals — while StrictIso keeps ISO's tokens, so
  the underscore starts a variable there.

Writing does not depend on the mode. `writeq/1` brackets wherever the two readings could differ, so
`-(1)` is written `- (1)` and `(-)=(-)` keeps its brackets, and both modes read the output back as
the same term.

## Defaults and local directives have different scopes

A host override chooses the starting value for every source file without changing the mode's
supported features. A `set_prolog_flag/2` directive changes the remainder of its load unit; the
initial setting is restored when that unit ends. This allows a code-list program to keep its
text representation while using Modern features.

Generated code records its mode and initial `double_quotes` value. Requiring the same settings
in the destination engine keeps build-time parsing and later runtime consultation consistent.

For accepted values and errors, see the [language reference](../language-guide.md#language-modes).
For commands and project settings, see [configure language modes and flags](../how-to/configure-language.md).
