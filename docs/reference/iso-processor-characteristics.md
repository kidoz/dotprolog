# Runtime configuration and implementation characteristics

This page documents DotProlog's language modes, flags, representation limits, and behavior.
These are different categories:

- **Runtime configuration** means the language mode and supported flag settings selected for a
  DotProlog program. A **language mode** selects a predefined feature set and initial flag values;
  a **flag** controls a particular setting. These configure DotProlog, not the .NET runtime or CPU.
- **Implementation-defined behavior** means an aspect that ISO explicitly leaves to the
  implementation to specify. It can be fixed; it need not have a user-selectable flag. For example,
  ISO leaves the initial `double_quotes` value implementation defined.
- **Required ISO behavior** follows the standard and is not a configurable alternative. For
  example, `/2` applied to two integers produces a float, even for an exact quotient.
- **Extensions** add features that the standard leaves undefined or explicitly permits (Part 1
  5.5), such as Modern's string type, soft cut, and extra built-in predicates. They are identified
  separately from ISO requirements.
- **Modifications** change a result that the standard defines for conforming text or goals. The
  [Modern mode tracker](modern-mode-tracker.md#modifications) records the corrections to the
  default processor. An explicit string-literal override remains outside the ISO target.

See [language modes and text](../explanation/language-modes.md) for configuration guidance.
Requirement and execution-path evidence is recorded separately in the
[Part 1](iso-part1-conformance.md) and [Parts 2 and 3](iso-parts2-3-conformance.md) ledgers;
the [conformance tracker](iso-conformance-tracker.md) records known gaps. A characteristic listed
here is not, by itself, a claim that ISO permits alternatives or that a setting exists to change it.

## Strict ISO language mode

`PrologLanguageMode.StrictIso` is an immutable, program-owned language mode. It admits the
explicitly inventoried predefined surface from ISO/IEC 13211 Parts 1, 2, and 3 and rejects
implementation-specific syntax, directives, flags, options, and control constructs. Where source
preparation can name the feature it reports `DPL1018`; runtime rejection is a catchable Prolog
error.

An extension predicate name is not reserved. With no user definition it names an undefined strict
procedure and follows the `unknown` flag; a static or dynamic user definition replaces the Modern
predefined meaning. The bundled implementation library is trusted below this boundary so it may
use private helpers to implement standardized predicates. Names beginning with `$` are reserved for
those implementation-specific helpers and are not a supported user surface. StrictIso rejects
user definitions, declarations, calls, meta-calls, and database operations on these predicates;
resolver-generated calls remain trusted implementation code. This distinction
also applies to clauses asserted into named modules. A public call such as
`phrase(local,S,T)` retains that form when retrieved with `clause/2`. The
default mode is `Modern`, which adds the documented extensions.

In plain Modern source, a static definition of a native extension such as
`msort/2` replaces its built-in meaning for direct calls and meta-calls, even
in previously compiled callers. An ordinary definition of `'*->'/2` also
preserves the other alternatives in a disjunction. Modern still protects
native built-ins and control constructs in ISO module declarations and
grammar heads. The rules for database updates are unchanged.

## Source depth

The reader accepts at most 512 nested parser calls and a resulting term nesting depth of 512 in both
language modes. Term depth counts genuine nesting — parentheses, nested compound arguments, nested
lists, prefix operators, and operator chains — and does not count list tails, the right-hand
continuation spine of `,/2` or `;/2`, or quoted text read under `double_quotes`. Lists, quoted
text, goal sequences, disjunctions, if-then-else ladders, and indicator lists of any length are
read, lowered, compiled, and linted iteratively. Excessive nesting produces the positioned
diagnostic `DPL0012`; the program reader recovers at the next clause terminator. Runtime term input
reports the same rejection through its syntax-error channel. A thread with insufficient remaining
stack may report the diagnostic sooner.

Terms built by a running Prolog program have no depth limit as data: a list or structure of any
length is unified, asserted, and written. A limit applies when such a term is compiled by
`asserta/1`, `assertz/1`, or `call/1`: nested control constructs — `->/2`, `*->/2`, `\+/1`, the
goal of `^/2`, and a `,/2`, `;/2`, or `|/2` outside the continuation spine being walked — may be at
most 512 deep, while chains of `,/2`, `;/2`, or `|/2`, ladders of `->/2` or `*->/2`, module-qualified
clauses, and runtime-asserted grammar rules follow their spines iteratively without counting each
link. Past the limit the goal raises `resource_error(stack)`, which `catch/3` sees, before any code
is compiled.

Compiled code keeps a practical size limit of its own: the direct-IL backend emits a straight-line
run in one method and the generated-C# backend installs a module from one method, so very large
single-clause literals or modules need proportionally more JIT stack and compile time than the
bytecode machine.

One acyclic source dependency chain may contain at most 64 edges across `include/1`,
`use_module/1,2`, and `ensure_loaded/1`; the root source has depth zero. Crossing that limit produces
positioned diagnostic `DPL1020` at the dependency directive. The same budget applies during ordinary
consultation and generated compilation. It limits chain depth, not the total number of files in the
source graph, and existing cycle detection remains separate.

## Representation limits

| Characteristic | DotProlog value or behavior |
|---|---|
| Integer model | Unbounded, promoted from 60-bit tagged fixnums |
| `min_integer` | No value; `current_prolog_flag/2` fails |
| `max_integer` | No value; `current_prolog_flag/2` fails |
| `bounded` | `false` |
| Maximum predicate and compound arity | 255 |
| Float model | Finite IEEE 754 binary64 |
| Integer division rounding | Toward zero |
| Execution-area bounds | Unlimited up to `Array.MaxLength` by default; optional host `MachineLimits` (`MaxHeapCells`, `MaxStackCells`, `MaxTrailEntries`, `MaxChoicePoints`) raising `resource_error(memory)` |

Integer arithmetic is unbounded: results outside the tagged fixnum range promote to an interned
big-integer representation, results that re-enter the range normalize back, and source literals of
any length read to their exact value. With no largest or smallest integer, the `max_integer` and
`min_integer` flags have no value: `current_prolog_flag/2` fails for them in both modes, as it does
in SWI-Prolog, and `set_prolog_flag/2` raises `domain_error(flag_value, Flag+Value)` for any
value. The `max_tagged_integer` and `min_tagged_integer` evaluables name the fixnum promotion
thresholds, 576460752303423487 and −576460752303423488. Interned big integers live for the
program's lifetime, an embedding consideration beside atom growth. Converting a big integer to a
float that overflows binary64 raises `evaluation_error(float_overflow)`; a shift count or exponent
whose estimated result payload would exceed 64 MiB raises `resource_error(memory)` before the CLR
attempts the allocation. The budget applies independently to each integer power or left-shift result,
including rational numerators and denominators; it is not a cumulative expression-memory limit.

Both modes store only finite floats. In Modern, evaluating `inf` or `infinite` raises
`evaluation_error(float_overflow)`. Evaluating `nan` raises `evaluation_error(undefined)`,
including in `nan =:= nan`. StrictIso raises `type_error(evaluable, Name/0)` for all three.
Outside arithmetic the names are atoms. For example, Modern accepts `inf` and `infinite`
as unbounded upper limits in `between/3`.

Integer-to-float conversion uses round-to-nearest, ties-to-even, with sign symmetry and consistent
scaling. Basic binary64 arithmetic uses the host IEEE operation with one final rounding; this is
DotProlog's documented approximate-addition choice. Underflow in the basic arithmetic operations
returns the rounded value. A literal or intermediate result that rounds to zero has the
same value as `0.0`. Thus `atan2(-1.0 * 0, -1)` gives π. For extreme exact operands,
`atan2/2` scales both coordinates by the same power of two before rounding them.
The mathematical functions whose ISO error lists
include underflow instead raise `evaluation_error(underflow)` for a nonzero mathematical result
too small to represent.

### Float input limits

Part 1 with Corrigenda 1–3 defines the syntax of decimal floats but lists no float
limit in 7.12.2 f. Both modes follow the proposed rules for
[term input](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/stc#73) and
[numeric conversion](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/stc#74).
These proposals are still drafts.

| Operation | Result |
|---|---|
| `number_chars(N, "9.9e999")` | `representation_error(max_float)` |
| `number_chars(N, "-9.9e999")` | `representation_error(min_float)` |
| `number_chars(N, "9.9e")` | `syntax_error(illegal_number)` |
| `number_chars(N, "0.1e-999")` | `N = 0.0` |
| `N is 9.9*10**999` | `evaluation_error(float_overflow)` |

The same input limits apply to `number_codes/2`, `read/1,2` and `read_term/2,3`,
and to Modern's `atom_number/2`, `number_string/2` and term input from atoms.
`min_float` identifies overflow below the most negative finite value. Both limit
names are error arguments only. An oversized literal in source still produces
`DPL0010` at the literal's span.

## Required division result

ISO/IEC 13211-1 9.1.1 and 9.1.5 require `/2` on two integer operands to produce a float.
DotProlog follows this rule in both `StrictIso` and `Modern`, including exact quotients:

```prolog
?- X is 1/1.
X = 1.0.
```

There is no flag that selects an integer or rational result for division of two integers.
Modern's extension functor `rdiv/2` provides exact rational division, and `/2` with a rational
operand follows Modern's rational arithmetic.

## Bitwise arithmetic

Bitwise functions use two’s-complement signed integer semantics. In particular, DotProlog fixes the
implementation-defined examples as follows:

| Expression | Result |
|---|---:|
| `\ 10` | −11 |
| `-10 \/ 12` | −2 |
| `-10 /\ 12` | 4 |
| `xor(-10, 12)` | −6 |
| `-16 << 2` | −64 |
| `-16 >> 2` | −4 |

Right shift is sign-extending. A left shift promotes past the tagged range instead of
overflowing. A negative shift count reverses the direction: `16 >> -2` gives 64 and `16 << -2`
gives 4.

## Text and syntax

Atoms and source text use .NET Unicode strings. In both modes, a character is a Unicode scalar
value: a code point in U+0000–U+10FFFF outside the surrogate range U+D800–U+DFFF. A character
outside the Basic Multilingual Plane is therefore one character with one code, although .NET stores
it as two UTF-16 code units. An unpaired surrogate arriving in a host string is read as U+FFFD.
Character predicates require a one-character atom, and a code outside that range raises
`representation_error(character_code)`. Diagnostic source spans and editor coordinates continue to
use UTF-16 units.

The reader accepts Unicode source characters and ISO's numeric escapes; `\x…\` reaches 0x10FFFF
in both modes, with surrogate values rejected. `Modern` also reads SWI-Prolog's `\e`, `\uXXXX`,
and `\UXXXXXXXX` escapes, and a surrogate escape is a syntax error there. Both modes reject
`\d`, `\o` and `\s`. Use `\101\` for octal and a literal space inside quotes for a space.
The control escapes have their usual ASCII collating integers: `\a` 7, `\b` 8, `\t` 9,
`\n` 10, `\v` 11, `\f` 12, and `\r` 13. Space, tab, line feed, vertical tab, form feed, and
carriage return are layout in StrictIso. Modern also accepts Unicode whitespace as layout
outside quotes, including U+0085, U+00A0, U+2003 and U+2028. For example, a nonbreaking
space between `a` and `b` separates two tokens in Modern. StrictIso rejects it there.
In both modes a symbolic control escape ends at its letter. For example, `'\n'`
is a newline and `'\n\''` contains a newline followed by an apostrophe. A character
code such as `0'\n` ends at the same point. Octal and hexadecimal escapes require
a closing backslash, as in `'\12\'` and `'\xA\'`.

In both modes, a `-` name token before a numeric literal is a negative number across layout or a
comment and when quoted: `- 1`, `'-'1`, and `- /* c */ 1` are the integer −1. An atom that is
an operator has priority 1201 as an operand (6.3.1.3), so `X = -` and `- = -` are syntax errors in
`StrictIso`, while `X = (-)`, `f(-)`, and `[:-, -]` read in both modes. Part 1 defines no token or term
for a back-quoted string, so `` `abc` `` is a syntax error in `StrictIso` and an atom in `Modern`.
SWI-Prolog defaults to the character codes `[97,98,99]` for the same text. In both
modes `+` is never part of a number (Corrigendum 2), so `+1` is `+(1)`; and `0` followed by a
quote or a radix letter that begins no valid literal ends there, so `0''1` reads as `0 '' 1` and
`0xor 2` into the tokens `0`, `xor`, `2`. Only Modern initially defines infix `xor`.

With `double_quotes=atom`, Modern reads `"-"1` as the compound `-(1)`. The
double-quoted text supplies the prefix operator. StrictIso reports a syntax
error. The single-quoted spelling `'-'1` gives the integer −1 in both modes.

In source files and stream input, a terminating full stop normally needs
following layout or a `%` comment. Modern also accepts a full stop immediately
before end of input. For example, a stream ending in `a.` gives `a` in Modern
and `syntax_error(unexpected_end_of_file)` in StrictIso. End the line after
the full stop for portable input. The host's single-term `TermReader.ReadTerm`
also accepts a final full stop in either mode.

Functional notation gives the compound priority zero even when its functor
is also an infix or postfix operator. In `X = - '->'(a,b)` the prefix minus
has priority 200 and fits the right operand of `=`. In `X = \+ ;(a,b)` the
prefix `\+` exceeds that limit. Both modes report `DPL0004` at the prefix
and accept `X = (\+ ;(a,b))`. A space or comment between the functor and
`(` prevents the functional reading.

`writeq/1,2` and `write_term/2,3` with `quoted(true)` follow the active
reader's atom rules. For example, StrictIso quotes `'😀'` and `'a١'` while
Modern can write `😀` and `a١` bare. Both can write `中文` and `𝑎bc` bare.
This also applies to functor names and to `write_canonical/1,2`.
Modern's `print/1,2` uses unquoted output and leaves `numbervars` off.

The active operator table determines whether `writeq(xor(1,2))` produces
`1 xor 2` (Modern by default) or `xor(1,2)` (StrictIso by default).
Under Corrigendum 3 7.10.5 an operator atom is bracketed as an operand and bare as an
argument or list element (`(-)=(-)`, `[:-,-]`); a prefix `-` brackets a non-negative number and an
infix or postfix operand (`- (1)`, `- (1^2)`); and a left operand is bracketed where its operator
would take the next operator as its own operand (`(fy 1)yf`).

The required portable characters have their Unicode/ASCII ordinal values. Extended characters are
classified before tokenization: Unicode uppercase letters and underscore begin variables, other
Unicode letters begin unquoted atoms, ASCII digits begin numbers, and other supported punctuation
is classified by the explicit graphic, solo, layout, and meta-character tables. `Modern` extends
the classes along Unicode's identifier properties: letter numbers also begin atoms, combining marks
and superscript digits continue them, and a symbol or punctuation character outside ASCII, other
than a bracket or quotation mark, is a solo character. `StrictIso` keeps the standard lexical classes alone
and rejects the additional Modern classes outside ASCII. Atom and character
collation is by Unicode code point in both modes.
The byte sequence associated with a character is its UTF-8 encoding for a text
file; binary streams do not perform character conversion.

ISO/IEC 13211-1 leaves the initial `double_quotes` value implementation defined (7.11.2.5), and
this page is where DotProlog defines it: `chars` in both language modes. Selecting StrictIso does
not change this processor characteristic. A host may move the initial value to any of the three
ISO values in either mode — through the `DotPrologFlags` project property, `dotnet prolog --flag`,
or the engine constructor's flag overrides — and the chosen value then plays the role the default
otherwise would. A `set_prolog_flag(double_quotes, _)` directive governs the rest
of the load unit. A new dependency loaded by `ensure_loaded/1` or Modern's
`use_module/1,2` starts with the parent's entering value. On return the parent
resumes its local setting. `include/1` shares the current setting and any
subsequent changes with the including text.

In both modes the default engine rejects `set_prolog_flag(double_quotes, string)` with
`domain_error(flag_value, double_quotes+string)`. A Modern host can explicitly opt into this
non-ISO setting by starting with `double_quotes=string`. In that configuration a program
can change the flag and restore `string`. StrictIso rejects the override.

The standard order of terms places strings between numbers and atoms:
`Var < Float < Integer < Rational < String < Atom < Compound`. The string slot is SWI-Prolog 10's probed
behavior; ISO leaves no slot for an additional type, and it depends only on the type, as Part 1
5.5.4 requires. Every float precedes every integer, as Part 1 7.2 requires; SWI-Prolog instead
orders numbers by value.

The initial `char_conversion` flag is `on` in both modes (Part 1 7.11.2.1).
Character conversion applies to unquoted lexical input while quoted text, escapes, character-code
literal payloads, and primitive character input remain unchanged.

The Part 2 `colon_sets_calling_context` flag is fixed at `true`. Setting it to
either `true` or `false` raises `permission_error(modify, flag, colon_sets_calling_context)`.
A value outside that domain raises `domain_error(flag_value, colon_sets_calling_context+Value)`.

`current_prolog_flag/2` enumerates the seven valued Part 1 flags and Part 2's
`colon_sets_calling_context` in both modes. The unbounded integer limits
`max_integer` and `min_integer` have no value. Modern also enumerates
`occurs_check`, initially `false`, including in modules. StrictIso omits it
and raises `domain_error(prolog_flag, occurs_check)` on direct lookup.
Enumeration preserves its starting values even if a later goal changes a flag
before redo. An unsupported flag atom raises `domain_error(prolog_flag, Flag)`.

`write_term/2,3` implements the Corrigendum 3 `variable_names/1` option. Its value is a list of
`Atom=Term` entries; the leftmost entry whose term is the variable being written supplies the
output name. Inspecting the list neither unifies nor otherwise binds its terms.

Modern adds `spacing/1` to `write_term/2,3`. The default `spacing(standard)` writes
`f(a,[b,c],(d,e))`. With `spacing(next_argument)` the same term prints as
`f(a, [b, c], (d,e))`. Spaces follow commas separating compound arguments
and list elements. A conjunction written in operator notation keeps its usual
spacing. The rightmost setting wins. An unbound value raises `instantiation_error`
and any other invalid value raises `domain_error(write_option, spacing(Value))`.
StrictIso raises that domain error for every `spacing/1` option.

Variables are ordered by their stable heap identity. The relative order of distinct variables is
therefore implementation-dependent, but it remains constant for the lifetime of a sorting or
solution-collection operation. Atoms use ordinal name order. Every float precedes every integer,
including numerically equal cross-kind values.

### Initial operator table

Both modes start with 43 definitions from Part 1 table 7 as corrected by
Corrigendum 2, Part 2 `op(600, xfy, ':')` and Part 3 `op(1105, xfy, '|')`.
Modern adds the following 15 definitions for a total of 58. A smaller
priority binds more tightly. In the specifier, `f` marks the operator,
`x` requires a tighter operand and `y` also allows equal priority.

| Priority | Specifier | Modern names | Example | Canonical term |
|---:|---|---|---|---|
| 1150 | `fx` | `dynamic`, `discontiguous`, `multifile`, `ensure_loaded`, `include`, `initialization`, `module`, `use_module`, `meta_predicate` | `dynamic p/1` | `dynamic(/(p,1))` |
| 1050 | `xfy` | `*->` | `a *-> b ; c` | `;(*->(a,b),c)` |
| 990 | `xfx` | `:=` | `a := b = c` | `:=(a,=(b,c))` |
| 500 | `yfx` | `xor` | `a xor b + c` | `+(xor(a,b),c)` |
| 400 | `yfx` | `rdiv` | `a rdiv b * c` | `*(rdiv(a,b),c)` |
| 100 | `yfx` | `.` | `a.b.c` | `'.'('.'(a,b),c)` |
| 1 | `fx` | `$` | `$x.y` | `'.'($(x),y)` |

These are reading and writing rules. For example, both modes evaluate
`xor(1,2)`, while only Modern initially reads `1 xor 2`. A prefix name
can also change the reading of a subtraction. At top level `module - 1`
reads as `module(-1)` in Modern and `-(module,1)` in StrictIso. Write
`(module) - 1` to get subtraction syntax in either mode. A prefix of
priority 1150 needs parentheses inside an argument, as in `f((dynamic p/1))`.

`op/3` can change the initial definitions. `current_op/3` enumerates a captured
table version in ordinal operator-name order and then operator-specifier order.
Later changes leave that enumeration intact.

### Strings and rationals in Modern

A string is an atomic sequence of Unicode characters. For example,
`atom_string('a b', S)` creates a string under the default flags. Only
the explicit `double_quotes=string` configuration reads `"a b"` as that
string. `write/1` writes its contents directly. `writeq/1` and
`write_canonical/1` enclose the contents in double quotes and escape
special characters. Reading that output with the default `chars` setting
produces a list of characters. Evaluating a string `S` in an arithmetic
expression raises `type_error(evaluable, S)`, even if it contains digits.

A rational literal joins a decimal numerator and a positive decimal
denominator with `r`. The value is an exact fraction in lowest terms.
For example, `X is -2r6` binds `X` to `-1r3`. All three writers above
print `-1r3`. A reduced denominator of 1 gives an integer. A declared
infix or postfix operator matching the suffix can take precedence over
the [literal syntax](../explanation/language-modes.md#character-conversion-and-rational-literals).

Both types retain their values as arguments in facts and rules. For example,
after `assertz((copy(1r3) :- kept(1r3)))`, `clause(copy(X), Body)` gives
`X = 1r3` and `Body = kept(1r3)`. A stored fact has body `true`.
Neither type is callable. For a value `T` of either type, `call(T)`,
`assertz(T)`, `assertz((T :- true))` and `assertz((p :- T))` raise
`type_error(callable, T)`. A clause with such a head in source receives
diagnostic `DPL1001`.

## Occurs-check and cyclic terms

The extension flag `occurs_check` (`false`, `true`, `error`) exists in `Modern` only and starts at
`false`. With `error`, a unification that would create a cycle raises
`error(representation_error(term), occurs_check(Var, Term))`. This is DotProlog's extension
behavior: neither the flag nor the representation flag `term` is defined by ISO.

`StrictIso` rejects attempts to read or set `occurs_check` with `domain_error(prolog_flag, occurs_check)`.
In both modes, ISO `unify_with_occurs_check/2` fails when unification would create a cycle;
Modern's flag does not change that predicate. ISO leaves ordinary cycle-producing unification
undefined (Part 1 7.3.4), so the new error is not an ISO requirement.

The error term follows other implementations. The comparison made for
[issue 6](https://github.com/kidoz/dotprolog/issues/6) found:

| Implementation | Error when its occurs-check flag is `error` | Evidence |
|---|---|---|
| SWI-Prolog | `error(occurs_check(Var, Term), Context)` | [Flag documentation](https://www.swi-prolog.org/pldoc/man?section=flags); confirmed locally with SWI-Prolog 10.0.2 |
| Scryer Prolog | `representation_error(term)` as the formal error | [Unifier source](https://github.com/mthom/scryer-prolog/blob/97b85690fbf58e9a794af04a0a8096b7fbe3e216/src/machine/unify.rs#L567-L575) |
| Trealla Prolog | `representation_error(term)` as the formal error | [Unifier source](https://github.com/trealla-prolog/trealla/blob/58bb70e879072f38a1e57731a9691b2cf61ed486/src/unify.c#L810-L813) |

DotProlog retains the new Modern error: it follows an existing representation-error convention
and preserves the rejected pair in the context. It does not claim identical contexts across
these systems. Matching SWI's formal error would instead preserve existing SWI handlers; a
single exception cannot match both shapes. No additional compatibility flag is introduced.

The distinction between an ISO error class and a standardized error instance matters here.
Part 1 7.12.2(f) lists neither `term` nor `cyclic_term` as representation flags, and the
[error-class reference linked from the issue](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/error_k#error_classes)
lists the same set. The issue's proposed classification is useful extension guidance, not a
specified result for ordinary cycle-producing unification. Part 1 8.2.2 separately requires
`unify_with_occurs_check/2` to fail when no finite-term unifier exists.

Existing `representation_error(cyclic_term)` errors are retained for operations that cannot
handle an already cyclic value. Renaming them would break more handlers without adding cycle
support. These paths include copying, collecting answers, asserting clauses, measuring detached
term size, and compiling cyclic control goals. SWI itself uses that error for cyclic clauses;
its [rational-tree support](https://www.swi-prolog.org/pldoc/man?section=cyclic) also shows that
copying cycles and rejecting their creation are separate capabilities.

The flag still has a documented gap: write-mode head unification can create a cycle without
passing through its check. Changing the error class does not close that gap; see the
[SWI compatibility ledger](swi-compatibility.md). Tests cover the mode boundary, all three Modern
flag values, generated and consulted calls in both directions, and the new error in NativeAOT.

## Source preparation and goal delivery

Hosts prepare text with `PrologEngine.ConsultText` or `ConsultFile`; applications use a `.dplproj`,
and the command-line surface uses `dotnet prolog run`. A host delivers a goal through
`PrologEngine.Query`, `RunGoal`, or a bound `PrologHost` predicate. Success and failure are returned
as host results, while bindings are exposed as solution values.

`include/1` inserts text at the directive position, resolves relative names from the containing
file, and shares the containing reader's operator, flag, and character-conversion state.
Modern permits arbitrary goals as preparation-time directives. Their database changes take effect
at that source position: later clauses are prepared against the resulting database, while clauses
already prepared retain their logical-update view. StrictIso rejects such additional directives.
`ensure_loaded/1` also acts at its directive position, but canonical file identity ensures that a
source unit is prepared only once. Initialization goals execute in source order after successful
preparation. A failing ordinary directive prints a warning and preparation continues; an error it
raises and does not catch stops preparation and reaches the host, and `dotnet prolog run` reports
it with exit status 70. `initialization/1` remains deferred.

Operator and character-conversion directives affect the rest of their load unit and later runtime
term reading by the same program. Their program-owned tables remain in force for subsequently
loaded units. `set_prolog_flag/2` directives likewise change program state, except that
`double_quotes` is load-unit scoped: its entering value is restored when that unit finishes.

## Procedures, errors, and streams

The initial `unknown` flag is `error`, so calling an undefined procedure raises
`existence_error(procedure, Name/Arity)`. In unbracketed `user` text DotProlog retains this
unqualified Part 1 culprit; a procedure called from an ISO module body uses the qualified Part 2
form. This records the processor's choice where the two publications' examples conflict. Dynamic
predicates use the logical update view.

The lookup module supplies the `unknown` action. With `warning`, a missing call
such as `m:absent(X)` writes `Warning: undefined procedure m:absent/1` to
`user_error` and fails. With `fail`, it fails silently. Plain calls and calls
qualified by `user` share a setting. An explicit `user` interface can supply
its initial value.

After a successful import lookup, the procedure body runs in its defining
module. If that module abolishes the procedure, an active call retains its
original alternatives. A new call through the import uses the importing
module's setting until a definition becomes visible again.

The `debug` flag starts as `off`. Setting it to `on` records the requested state but does not alter
goal execution. The VS Code source debugger is enabled independently at launch. The error context in
`error(Formal, Context)` is a fresh variable. If multiple error conditions apply, the explicitly
tested argument and option validation order of the affected predicate determines which error is
reported.

For `abolish/1`, DotProlog checks target module qualifiers from left to right, then
the indicator's shape, arity, name and update permissions. For example,
`abolish(4/bad)` reports `type_error(integer, bad)`. A negative integer arity raises
`domain_error(not_less_than_zero, Arity)`. An integer above `max_arity` raises
`representation_error(max_arity)`. Both rules apply to integers of any size.

Assertions and module-aware retractions check the head and its import permissions
before validating the body, then check whether the procedure is static. A bad goal
inside a qualified body such as `user:(true, 4)` retains that qualification in
`type_error(callable, Body)`. Part 2 body checks apply when the operation, rule
or head is module-qualified and in ISO module bodies. Plain Part 1 `retract/1`
matches the body as a pattern.

In `assertz((store:42 :- true))`, the invalid head is `store:42`. In
`assertz(store:(42 :- true))`, the qualifier applies to the whole clause,
so the invalid head is `42`. The same distinction applies to `asserta/1`.
For `retract((store:42 :- true))`, the search first separates the module
from the head and reports `42`. A rejected assertion leaves the name
available for a later import, even if compilation reached the nesting limit.

Clause conversion preserves the argument of `\+/1`. If a rule asserted in
`client` has the head `store:p(X)` and the body `\+ blocked(X)`, both
`clause/2` and `retract/1` return the body `client:(\+ blocked(X))`.
This retains the calling module and the variable shared with the head.

`halt/0` requests process status zero. `halt/1` accepts any integer and interprets its low
32 bits as a signed host status. For example, `halt(-18446744073709551658)` gives the embedding
host `RunResult.Halted` with `Machine.ExitCode` equal to `-42`. The command-line host returns
the signed value to the operating system. Unix-like systems expose the low eight bits, so
the same example gives process status 214. The engine leaves process termination to the host.

Text streams use the host .NET text readers and writers; binary streams use raw bytes. File-system
names, invalid paths, permissions, seekability, and durable I/O failures follow the host operating
system, translated to the documented Prolog `source_sink`, permission, and `system_error` terms.
The permanent `user_input`, `user_output`, and `user_error` streams are text streams and are not
repositionable.

A source/sink is an atom interpreted as a host file-system path. A program-created stream is named
by the opaque ground term `'$stream'(N)`; identifiers are monotonically allocated and never reused.
Closing a current stream restores the corresponding permanent standard stream. The standard
streams have the aliases `user_input`, `user_output`, and `user_error`.

Text files are read incrementally as UTF-8; an initial UTF-8 byte-order mark is skipped, while a
U+FEFF elsewhere is an ordinary character. Malformed UTF-8 raises `representation_error(character)`;
UTF-16 and UTF-32 byte-order marks do not select another encoding. Text output is UTF-8 without a
byte-order mark. DotProlog does not append a newline when a text sink is closed, does not treat text files as
record-based streams, and outputs control characters unchanged. Binary output writes exactly the
requested bytes and appends no padding bytes.

Disk streams are repositionable by default. An explicit `reposition(false)` prevents
`set_stream_position/2` even when the host file is seekable. Text positions are opaque logical
character positions and binary positions are byte offsets. A position captured at or past EOF stays
a ground opaque value and can be reused while that stream remains open; positions have no numeric
or cross-stream meaning. Non-seekable inputs such as pipes report `reposition(false)`, expose no
position property, and reject an explicit `reposition(true)` open option. The permanent standard
streams and in-memory capture streams are not repositionable.

The default EOF action is `eof_code`. The default stream type is `text`, and the default close
option is `force(false)`. A text file stream reports its original file-system atom as `file_name/1`.
On a seekable disk file, `stream_property/2` can still report a position with `reposition(false)`.
Attempting to restore it raises `permission_error(reposition,stream,Stream)`.

## Modules

DotProlog implements the Part 2 interface/body representation. An interface is bracketed by
`module/1` and `end_module/1`; a body is bracketed by `body/1` and `end_body/1`. Interfaces may
export, re-export, declare metapredicates, and establish module-local reader state. Bodies may
import selectively or wholesale, and multiple bodies accumulate state in preparation order.
Unbracketed module text belongs to `user`, including a file containing just an import.
An explicit interface for `user` must precede its first body or unbracketed text, even
across consultations. Another body may be embedded in the body of `user`. Rejecting
a duplicate interface preserves the original exports and reader state.

An import becomes visible throughout the importing module when its body loads.
A call compiled before the binding exists looks it up at execution, including when
a later consultation supplies the import. Preparation directives still execute in
source order. A later local definition cannot replace an ISO import. Body directives
for operators, character conversion and flags accumulate in the module across
consultations without changing the reader for surrounding text.

Plain host calls and calls qualified with `user:` use the same reader and writer
state. An explicit `user` interface supplies its initial settings. A Modern
preparation directive that calls `user:Goal` from another module uses the
user settings even while that module's body is being prepared. Each term read
from a stream uses the calling module's settings, including when a previous
read buffered more than one term. Generated C# and direct IL retain the
engine's lexical rules for digit separators and rational literals.

Within one module text, clauses of a discontiguous procedure accumulate in body
order. The defining module, name and arity identify the procedure. Two imports of
the same definition do not duplicate its answers. A declaration of `dynamic/1`,
`multifile/1` or `discontiguous/1` cannot give a built-in or control construct
a new local definition.

Public extension predicates written in Prolog, such as `length/2` and
`reverse/2`, are available as defaults in Modern. A module can define,
export or import a procedure with the same indicator. This also applies
to a grammar rule such as `member --> [local].`, which defines `member/2`.
The bundled library does not count as a local definition in `user`.

Use `multifile/1` in each text that contributes clauses to one procedure.
Additional source clauses follow any installed generated C# or direct IL clauses.
The whole procedure shares one cut scope. When a consulted file supplies a new
definition of a static procedure, fresh calls and `clause/2` see the replacement.
For a multifile procedure, reconsulting a file replaces its runtime contribution.
Other files' clauses keep their relative order and the reloaded clauses follow
them. The installed clauses stay in place until the program is rebuilt. An
enumeration already in progress keeps its original answers.

On a successful reload, the loader also checks for procedures the file no
longer supplies. If a static rule disappears, imports stop finding it until
the provider defines it again. A more recent definition from another file
stays in place. A procedure still declared with `discontiguous/1` but left
without clauses fails normally. For a dynamic procedure, the loader retires
only that file's old clauses. Runtime assertions and other files' clauses
survive. A suspended `clause/2` enumeration keeps its original range.
The host can also reconsult text by passing the same source name to
`ConsultText` on each load.

When a named source has loaded successfully before, DotProlog first reads
and compiles the replacement in isolation. An unterminated quote or an
invalid rule in a later module body leaves the previous definitions,
imports, operators and pending goals intact. The check runs no executable
directives. On success the loader prepares the replacement in the running
program, using the same dependency text. Ordinary directives run once at
their source positions and initialization goals follow the usual schedule.

Once a host-side load starts executing Modern directives, an ordinary
failure warns and continues. An uncaught exception or a halt stops the
load, including later module bodies and the parent of an interrupted
dependency. A host receives the exception from consultation. For a halt,
`RunPendingGoals()` returns `Halted` and `Machine.ExitCode` holds the
requested status. The host should check that result before running another
goal.

There is no rollback of output, assertions or clauses already published
before the interruption. The loader keeps definitions it has yet to
replace. For example, if the file replaces `p/1` and then throws before
reaching `q/1`, callers see the new `p/1` and the previous `q/1`. The next
complete reload can remove either definition if the file omits it.

In both modes, `initialization/1` runs after preparation. A file consulted
by a running goal also queues its executable directives until the machine
returns. If a queued goal halts or raises an uncaught Prolog exception,
`RunPendingGoals()` discards the rest of the pending queue, including any
main goal. The prepared definitions stay installed. A retry starts with
fresh goals.

Within one source text, DotProlog collects direct exports and `metapredicate/1` declarations
before resolving re-exports. An interface can therefore re-export a procedure from an
interface that appears later in the same text. A cycle of selective re-exports passes along
only names that originate in an export. Across separate consultations the source interface
must already be available.

Several imports or re-exports can make one procedure visible through different modules.
DotProlog follows the paths to the defining module and keeps a single route for calls.
`predicate_property/2` enumerates each distinct immediate supplier with `imported_from/1`
and reports the defining module once with `defined_in/1`. The `exported` property describes
the queried module's interface. It holds for a direct export or re-export and fails for
an import used only inside that module.

`current_module/1` enumerates `user` and prepared interfaces in declaration
order, including interfaces without bodies. It fixes the matching names at
entry. `predicate_property/2` likewise fixes the matching properties at
entry, including the immediate suppliers in import order. Each nested call
uses the database visible when it starts. Loading a new interface, importing
another supplier or abolishing the procedure leaves any earlier enumeration's
remaining answers intact.

Selected imports and re-exports must name exported procedures. Source preparation rejects
malformed selections, duplicate interfaces, local definitions of imported predicates and
distinct definitions competing for the same visible name and arity. List selections
must be proper lists. Direct exports and implicit exports from `metapredicate/1`
reserve names for local definitions. Neither an import nor a reexport can supply them.

When one text contains an interface and bodies for that module, DotProlog checks
for missing definitions at the end of the text. An interface loaded on its own
can receive definitions over several later consultations. There is no final
consultation marker, so missing definitions in that case remain unresolved.

Compiled module procedure keys are distinct from source atom text. A reversible private encoding
keeps a module's `h/1` separate from a user procedure whose atom is literally `'m:h'`, including
when names contain the private marker or escape character. Reflection, test discovery, and error
terms decode these keys and expose source names; ordinary Prolog terms never interpret a colon in
an atom as implicit module qualification.

`colon_sets_calling_context` is fixed to `true`. Explicit qualification therefore sets the context
of the Part 2 metapredicates, controls, reflection, database operations, operator and flag access,
and term I/O. DotProlog provides no optional mechanism for hiding a module procedure from explicit
qualification, so procedures in ISO modules report `public`; export remains a separate property.

A metapredicate receives an unqualified `:` argument with the calling module
attached when the call starts. If the argument is already a `:/2` term,
the metapredicate receives that term unchanged, including any nested qualifiers.
An unbound argument becomes `M:Variable` and retains its original variable.
Arguments marked `*` pass through unchanged. In a `metapredicate/1` directive
each argument position needs one of these two modes. A bare predicate
indicator such as `run/1` omits this information. An invalid entry produces
`DPL1019` and leaves the entire selection unapplied. Earlier directives retain
their effect.

`predicate_property/2` reports `metapredicate(Template)` for declared
metapredicates and the eleven built-ins in Part 2 section 6.4.1.
The database predicates, `once/1` and `\+/1` mark their first argument.
`findall/3`, `bagof/3` and `setof/3` mark their second argument.

A qualified prototype such as `user:Goal` with `Goal` unbound raises
`instantiation_error` in `predicate_property/2`. A property pattern may leave
the module, the whole template or individual modes unbound. Bound module
names must be atoms and bound modes must be `:` or `*`. A malformed pattern
raises `domain_error(predicate_property, Property)` with the full property term.

In an ISO module clause, `M:G` with a variable goal becomes `call(M:G)`.
The module can itself be a variable. An ordinary call to a local predicate
drops a redundant module qualifier. A variable goal retains its calling
module inside `call/1` so that the body can be retrieved and run elsewhere.
Plain Part 1 variable goals keep the form `call(G)`. An explicit `user`
context gives `call(user:G)`.

Qualification distributes over conjunction, disjunction and if-then. For
example, `M:(G, !)` becomes `(call(M:G), !)`. The cut commits the enclosing
rule. Both `clause/2` and `retract/1` expose the converted body and preserve
the variables shared with the head.

The same conversion applies inside a meta-call. A cut in `call(M:(G, !))`
commits the alternatives of `G` within that call. A non-callable branch in
`call(M:(write(x), N:4))` raises a callable type error naming the whole
argument before any output. In `M:catch(G, C, R)`, the protected goal and
recovery each have their own cut scope and default to module `M`.
The catcher is data. Recovery runs only after a match.

Predicate names are source atoms even when they contain the characters used
in a compiled module key. Calls, `PrologHost.Bind`, `clause/2`, and
`current_predicate/1` distinguish such a name in `user` from the corresponding
module procedure. A Modern compatibility rule returned by `clause/2` uses
`Module:Goal` for a local call, so the returned body can be passed to `call/1`.

For a non-callable head, `clause/2` includes the full head in its type error,
including nested module qualifiers. DotProlog rejects a cycle in the chain
of database qualifiers with `representation_error(cyclic_term)`. This check
follows only the right argument of each `:/2` in the chain.

An ISO import or re-export permits calls. Using that binding for `clause/2` raises
`permission_error(access, implicit, Name/Arity)`. For `asserta/1`, `assertz/1`, `retract/1`
and `abolish/1` the operation in the error is `modify`. DotProlog applies the same update
check to `retractall/1` and to Modern `assert/1`. The default `user` module retains these
rules for each ISO import even without an explicit interface. A Modern `use_module`
alias alone keeps its compatibility behavior.

Updates to predefined procedures and control constructs raise
`permission_error(modify, static_procedure, Name/Arity)` even when the update or
its target is module-qualified. The error identifies the source name and arity.
The selected mode determines which predicates are predefined. For example,
StrictIso allows an assertion to create `length/2` in an empty module.
In Modern the same assertion targets a static library procedure and raises
the permission error. A named module can declare its own dynamic `length/2`
in source before making the assertion.

`M:current_predicate(PI)` enumerates each visible user procedure once, including imports.
DotProlog also accepts `current_predicate(M:PI)`. Each qualifier must name an existing
module. The innermost qualifier selects the module to inspect. Backtracking preserves
the original indicators. Similarly, `clause/2` and `retract/1` keep their original matches
after `abolish/1`. A running `clause/2` call excludes static multifile clauses added by
a later `consult/1` in Modern.

Removing the last clause by retraction leaves a dynamic procedure in place.
Abolishing it removes the local definition so a later body can import that name and
arity. An existing interface can still supply an export when the owner defines it again.

In both modes, an ISO export requires qualification or an import. Modern's `module/2`
extension publishes a plain alias for a free name. An explicit ISO import in `user` takes
precedence. A .NET host can bind a unique export with `PrologHost.Bind` in either mode
without making an unqualified Prolog call valid. Loading source and its relationship to files are DotProlog
extensions rather than claims about the Part 2 filesystem model.

Modern mode additionally accepts the Quintus-family `module/2`, `use_module/1,2`, and
`meta_predicate/1` declarations. They are compatibility extensions and are rejected in StrictIso.

## Definite clause grammars

Grammar alternative `|` is predefined as `xfy` at priority 1105. DotProlog supports terminal
semicontexts, `Name//Arity` in `dynamic/1`, `multifile/1`, and `discontiguous/1`, and the standard
grammar control constructs. The indicator `Name//N` selects `Name/(N+2)`, so
`N` ranges from 0 to 253. The loader validates each indicator and the list tail
before registering the selection. Modern reserves `(:)//2` and `(*->)//2` for
qualified calls and soft cut. StrictIso permits both as ordinary non-terminals.

If an ordinary `Name/(Arity+2)` clause and `Name//Arity` grammar rule coexist, DotProlog combines
their expanded clauses into one procedure in source order. Grammar-rule heads that are themselves
grammar control constructs or that expand to a predefined procedure are rejected.

DotProlog also expands a grammar rule passed to `asserta/1` or `assertz/1`
before selecting the dynamic procedure. For example, `assertz(m:(word(X) --> [X]))`
adds a clause to `m:word/3`. Its body unifies the input with `[X|Rest]`, sharing
`X` and `Rest` with the head. Use the expanded clause for `clause/2` and `retract/1`.
This runtime behavior is a DotProlog choice beyond Part 3 source preparation.

With `unknown=error`, a missing `Name//N` raises
`existence_error(procedure, Name/Arity)` with `Arity` equal to `N + 2`.
A call in a named module includes the lookup module in the indicator.
With `unknown=fail`, the call fails.

Both `phrase/2` and `phrase/3` check for an unbound body first, then validate the
input before expanding the body. Improper and cyclic inputs raise
`type_error(list, Input)` (8.18.1.3 g). The third argument has no separate list
check (8.18.1.3 h). The grammar runs with a fresh remainder that is unified with
this argument after each success.

An invalid element that prevents expansion is the culprit of a callable type
error. If expansion succeeds but the resulting goal is invalid, the culprit
is the expanded goal before implicit module lookup. Explicit qualifiers and
variable sharing are preserved. Both optional controls are available, so the
missing-control error in 8.18.1.3 f does not arise.

A partial terminal list inside the grammar body raises
`instantiation_error`; an improper terminal list raises `type_error(list, Culprit)`. An invalid
semicontext produces DPL1007 in source. Asserting such a rule raises
`type_error(callable, Rule)` before installing the clause. Barred alternatives are recognized as part of a
complete if-then-else body, including a body built at run time, rather than being split by the
condition. Negation and standalone if-then are provided as the optional grammar controls.
