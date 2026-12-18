# SWI-Prolog compatibility ledger

`Modern` adds [documented extensions](modern-mode-tracker.md#extensions) to the shared
ISO core. SWI-Prolog is the reference for individual extensions. This page is the ledger that keeps the alignment honest. A row says **supported**
only when repository tests cover it; DotProlog does not claim SWI-Prolog compatibility as a
whole. Deliberate behavioral divergences stay listed in [COMPATIBILITY.md on GitHub](https://github.com/kidoz/dotprolog/blob/main/COMPATIBILITY.md).

Unless a row says otherwise, a supported feature is available in `Modern` and rejected by
`StrictIso` as an implementation-specific extension.

## Version-dependent results

The differential suite compares output directly for 258 goals and ordered answers for
96 queries, 24 each on [modules](iso-parts2-3-conformance.md#module-comparisons-with-swi-prolog),
[grammars](iso-parts2-3-conformance.md#grammar-comparisons-with-swi-prolog),
[grammar calls across modules](iso-parts2-3-conformance.md#grammar-calls-across-modules)
and [dynamic grammar updates](iso-parts2-3-conformance.md#dynamic-grammar-updates).
For dynamic updates the SWI-Prolog tests call `dcg_translate_rule/2` before assertion.
DotProlog accepts the rule directly in both modes.
Modern and SWI-Prolog interpret `M:G` inside a grammar as qualification.
StrictIso expands it as a call to the ordinary predicate `(:)/4`.
One `msort/2` goal checks each engine's standard term order separately. DotProlog orders
all integers before rationals. SWI-Prolog orders integers and rationals by numeric value.

For another 17 goals, the tests check the exact output of each engine separately.
DotProlog keeps the results observed with SWI 10.0.2 for these goals. **16 of the 17
differ from SWI 11.0.2.** In SWI 11.0.3 the U+2028 case agrees again,
leaving 15 differences. The goal `writeq([€, ∀])` differs only in SWI 10.1.7.

| First SWI release with the change | DotProlog Modern | SWI-Prolog |
|---|---|---|
| [10.1.6](https://github.com/SWI-Prolog/swipl-devel/commit/a7d14b4a272a00a2000af58dae94814be8939049) | `format/3` counts 😀 as one code point at a column stop | Counts two display columns for 😀 |
| [10.1.7](https://github.com/SWI-Prolog/swipl-devel/commit/5fe122dc8e7f50f16476cc531d99fb30e9398347) | `writeq/1` leaves an x followed by U+0301 unquoted and escapes U+2028 | Quotes the combined atom and prints U+2028 literally through 11.0.2. Version 11.0.3 escapes U+2028 again |
| 10.1.7 and 10.1.8 | `writeq/1` writes `- 😀` and `[€,∀]` | 10.1.7 writes `-'😀'` and `['€','∀']`. From 10.1.8 the results are `-😀` and `[€,∀]` |
| [10.1.8](https://github.com/SWI-Prolog/swipl-devel/commit/ca03fd68e0c18593409d5e8471ee7aeea64b3c6d) | For 1114112, `code_type/2` raises `domain_error(character, …)` and `~c` raises `representation_error(code_point)` | Raises `type_error(character_code, …)` and `format_argument_type(c, …)` respectively |
| [10.1.11](https://github.com/SWI-Prolog/swipl-devel/commit/6d63fd1e751fe6337e88bc58c5c82bf93d58e618) | For the six invalid inputs tested, `type_error/2` names `atomic` for `string_concat/3`, `list` for `number_string/2`, and `text` for `string_length/2`, `split_string/4` and `read_term_from_atom/3` | Names `string` in all six errors |
| [10.1.14](https://github.com/SWI-Prolog/swipl-devel/commit/7502c5d58dc9d5f58d41cef7bd164883a8c550f6) | `print_message/2` uses `is/2` in arithmetic errors and quotes the static procedure name | Uses `(is)/2` and omits the quotes around `foo/2` |

CI runs the same suite with Ubuntu's `swi-prolog-nox` package and with SWI-Prolog 11.0.2
built from the [official source archive](https://www.swi-prolog.org/download/stable/src/).
The pinned job verifies the archive checksum and the installed version, and fails on
any skipped test.

To run the comparisons locally, put `swipl` on `PATH` and run this from the repository root.

```sh
DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj \
  -c Release -- --filter-class Integration.Tests.SwiDifferentialTests
```

Older installations skip the numeric `~a` argument error comparison before SWI 10.0
and U+200B classification before SWI 10.1. The DotProlog tests run without SWI,
including exact assertions for all 17 version-dependent goals.

## Seeded program comparisons

The SWI jobs also run `GeneratedProgramsMatchSwi` for seeds 0 through 15.
Each seed builds one finite Prolog program with 40 queries. SWI-Prolog supplies
the ordered answers. DotProlog executes the same source on consulted bytecode
and managed direct IL in StrictIso and Modern. The runner checks the installed
entry points and compares each complete sequence, including duplicate answers
and ordinary failure. The default run makes 2,560 comparisons.

The generator varies facts, repeated values, edges, grammar rules and signed
divisors. Twelve queries exercise cuts, joins, rollback, negation, arithmetic,
exception recovery on redo, parsing and sorting. Eight more combine goals in
trees of depth three.
Twelve more exercise nested compounds, proper and open lists, shared variables,
unification, rollback, term copying, collection and exception handling. Eight
database scenarios follow those 32 queries without changing their seed sequence.
The only recursive predicate walks a finite list. The runner limits each trace to
64 results per query and gives each DotProlog execution path a 30-second
cancellation deadline.

The two engines number variables independently by first occurrence within
each answer. SWI uses `numbervars/3` and `write_term/2`. The DotProlog runner
walks detached values directly. A shared pair prints as `pair(A,A)`, two
independent variables as `pair(A,B)`, and an open list as `[A,3|B]`.
The generated terms are shallow, acyclic and limited to small integers,
simple atoms, variables, lists and compounds.

A final `!` prefix marks a thrown Prolog term. For example, the following
seed 2 trace records one answer followed by an exception on redo.

```text
dp_raise before(-4) !problem(-4,[A,A])
```

An exception handled inside the program can yield ordinary answers.
The division-by-zero case catches `error(Formal,_)` and compares the formal
error without the implementation-specific context. Host failures, invalid
source and unexpected program output fail the test.

With `swipl` on `PATH`, run the defaults, replay one program or run a consecutive
range from the repository root.

```sh
just swi-generated
DOTPROLOG_SWI_SEED=2 just swi-generated
DOTPROLOG_SWI_SEED=0 DOTPROLOG_SWI_COUNT=256 \
  DOTPROLOG_SWI_REPORT_DIRECTORY="$PWD/artifacts/swi-sweep" just swi-generated
```

Seeds are unsigned 32-bit integers. Setting only the seed selects one program.
The count must be between 1 and 256 and the final seed must fit the same range
as the first. Use a fresh report directory for each run. Each seed produces a
`.pl` file, one SWI trace and four DotProlog traces. A line containing only the
query name means there were no answers. On a mismatch the test reports the
seed, mode, backend, query, both answer sequences and source. CI uploads the
available files on failure.

These comparisons sample the common language subset. They do not measure ISO
coverage. The [compiled seed tests](#running-seeds-with-generated-c-and-nativeaot)
also exercise generated C# on managed .NET and NativeAOT.

### Dynamic database scenarios

Run `just database-model` to check the eight database scenarios without
SWI-Prolog. It uses the same seed and count settings as `just swi-generated`.
Each scenario owns a dynamic predicate with ordered facts and duplicates.
The offline test models the visible facts with a C# list and compares the
complete answer stream on the VM and direct IL in both modes. The SWI run also
checks the model against SWI-Prolog.

| Query | What the test checks |
|---|---|
| `dp_db_snapshot` | A running call keeps its original clauses while a fresh call sees removal, prepending and appending. |
| `dp_db_retract` | On redo, `retract/1` skips a fact added after the first removal. Fresh reads see that fact. |
| `dp_db_clause` | A running `clause/2` enumeration survives abolition and replacement of its predicate. |
| `dp_db_abolish` | A running predicate call keeps its view. The predicate disappears from `current_predicate/1` before recreation. |
| `dp_db_failure` | Updates made in a failing branch remain visible in the next alternative. |
| `dp_db_once` | Committing to the first removal preserves later duplicates. A failed removal changes nothing. |
| `dp_db_throw` | The exception handler observes updates made before the throw. |
| `dp_db_steps` | Ten seeded operations expose the ordered state after each step, including an abolition and recreation. |

For example, seed 2 appends `back(-2)` during `dp_db_retract`. Its last
answer is `removed(-2,[back(-2)])`. A further answer of
`removed(back(-2),[])` would mean the active call had incorrectly picked
up the new clause.

### Reducing a failing program

On the first answer mismatch for a seed, the runner replays the failing query
alone. It tries removing unrelated predicates, individual clauses and parts
of control goals. It retains the dynamic declaration for a database scenario.
For each shorter program, it starts SWI-Prolog and a fresh
DotProlog engine in the original mode and backend. Both must repeat their
respective answer sequences exactly, including order and duplicates.
The test still fails and prints the smallest program it verified.

Set `DOTPROLOG_SWI_REPORT_DIRECTORY` to keep the original program and traces.
For example, a StrictIso direct IL mismatch on `dp_branch(X)` for seed 2
produces `seed-2-StrictIso-il-dp_branch.md` with both sequences and a command
to replay the seed. A shorter reproducer also gets a
`seed-2-StrictIso-il-dp_branch.reduced.pl` file. If the query needs earlier
queries to trigger the mismatch, the report keeps the original program.

The search is greedy and can miss smaller programs. It has a budget of 64
probes and 30 seconds, with a five-second timeout for each SWI probe.
Compilation errors, harness failures and truncated sequences (more than 64
answers) bypass reduction.

### Keeping a reduction as a regression test

Run `just swi-promote 2` with the failing seed in place of `2` while the
mismatch still reproduces. This runs the comparison with
`DOTPROLOG_SWI_PROMOTE=1`. A verified shorter program goes into
`tests/conformance/swi-regressions/`. The comparison still fails so the defect
stays visible. A passing seed or an unsuccessful reduction writes no fixture.

Ordinary comparisons leave the corpus alone. When reporting is enabled, the
runner also saves each ready-to-run fixture under `regressions/` in the report
directory. To keep a case from CI after the bug is fixed, review the file and
copy it into the corpus under its original name.

Each file records the seed and original route, followed by the SWI query name
and ordered trace in Prolog comments. An empty answer sequence means
ordinary failure. The query name and a hash of the source identify a case.
Promotion keeps the first file if another seed finds the same case and reports
conflicting answers without overwriting them.

Run `just swi-regressions` to replay the corpus offline. The normal .NET test
run also discovers each file and checks all answers on the VM and direct IL
in both StrictIso and Modern. The SWI jobs independently recheck the saved
answers. Neither replay depends on regenerating the seed.

The initial cases came from deliberate faults in temporary builds. One checks
that a conditional commits to the first successful condition even when two
facts are identical. The other checks that a cut discards both remaining facts
and a later clause of the caller. Two further cases check that an open list
keeps its tail distinct from its element and that a throw on redo reaches the
host after an earlier answer. The database fixtures cover incorrect insertion
order and the visibility of newly asserted facts during `retract/1` on redo.

### Replaying saved cases as generated C# programs

Run `just swi-regressions-compiled` with the .NET SDK and the platform's
NativeAOT build tools. Both hosts use the saved expectations and run without
SWI-Prolog. Each file now has eight checks across the two replay commands.

| Command | Execution | Language modes |
|---|---|---|
| `just swi-regressions` | Consulted VM and direct IL | StrictIso and Modern |
| `just swi-regressions-compiled` | Generated C# on managed .NET and NativeAOT | StrictIso and Modern |

The generated runner batches the corpus into one build per host. Each fixture
and mode gets its own engine and statically linked installer. The runner
checks that the query enters compiled code. The parent test compares the
complete ordered term and exception traces with the fixture headers.
Missing cases, extra solutions, changed duplicate counts and unexpected
Prolog output fail the test.

Set `DOTPROLOG_SWI_REPORT_DIRECTORY` to save `regressions-managed.txt` and
`regressions-nativeaot.txt`. A trace line names the host, mode, fixture and
query, followed by its answers. The main CI job enables both tests through
`DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1` and `DOTPROLOG_RUN_AOT_TESTS=1`.

### Running seeds with generated C# and NativeAOT

Run `just swi-seeds-compiled` with the .NET SDK and the platform's NativeAOT
build tools. It runs offline and uses the same two CI switches as the saved
regressions. Each seed contributes 40 program queries and
[93 arithmetic queries](#seeded-arithmetic-comparisons). The default 16 seeds
produce 4,256 query results per generated host across StrictIso and Modern.

```sh
just swi-seeds-compiled
DOTPROLOG_SWI_SEED=2 just swi-seeds-compiled
DOTPROLOG_SWI_SEED=0 DOTPROLOG_SWI_COUNT=17 \
  DOTPROLOG_SWI_REPORT_DIRECTORY="$PWD/artifacts/compiled-seeds" just swi-seeds-compiled
```

For general programs the parent test records the StrictIso VM answers and
requires the Modern VM and direct IL in both modes to agree. The database
queries also have an independent list model. The arithmetic model supplies
the expected answers for all four paths. Run `just swi-generated` and
`just swi-arithmetic` with the same seeds for an independent SWI-Prolog check
of the shared cases.

Each build contains at most 16 seeds. The parent generates a static installer
for each program and mode and keeps the expected answers outside the child
executable. The child checks that each query enters a compiled predicate and
runs all queries for one program in the same engine. The parent checks every
trace line in order, including empty results, duplicate answers and exceptions
on redo. The native publish must succeed without IL warnings or managed DLLs
in the output directory.

Reports are named `seeded-<first>-<last>-managed.txt` and
`seeded-<first>-<last>-nativeaot.txt`. A mismatch identifies the first
differing line, including the host, mode, source file and query. Use the seed
in that file name to replay the failing program.

## Seeded reader comparisons

Run `just reader-model` for offline checks in StrictIso and Modern. Run
`just swi-reader` to check the same inputs with SWI-Prolog as well. These
commands use the same seed and count settings as the seeded program tests.

```sh
just reader-model
DOTPROLOG_SWI_SEED=2 just swi-reader
DOTPROLOG_SWI_SEED=0 DOTPROLOG_SWI_COUNT=256 \
  DOTPROLOG_SWI_REPORT_DIRECTORY="$PWD/artifacts/reader-sweep" just swi-reader
```

Each seed produces 20 valid terms and eight malformed inputs. The generator
constructs the expected tree independently of the readers. The cases cover
arithmetic and control operators, custom left- and right-associative operators,
prefix and postfix chains, parentheses, comments, lists, shared variables,
quoted atoms and functors, and character, hexadecimal and octal escapes.
Four nested expressions use only the parentheses required by their grouping.

For valid input, the source parser and `read_term/3` must produce the expected
tree. The tests read the output of both `writeq/1` and `write_canonical/1`
back through the single-term parser and a fresh input stream. Comparisons
preserve atom code points, operator grouping and variable sharing while
allowing variable names and whitespace to change.

For malformed input, the source parser must issue an error diagnostic and
the stream reader must raise a catchable syntax error. Both must recover the
next term after a clause boundary. An unterminated quote has no such boundary,
so that case checks rejection alone.

The report directory contains `reader-<seed>-inputs.txt`, a trace for each
DotProlog mode and a SWI trace when enabled. Each labeled input is a separate
sample. The traces use `a` for atom codes, `i` for integers, `v` for variable
indices and `c` for compounds. These reader tests sample common syntax.
Dialect-specific acceptance rules remain in the fixed reader corpus.

## Seeded arithmetic comparisons

Run `just arithmetic-model` for offline checks on the bytecode VM and direct IL
in both StrictIso and Modern. Run `just swi-arithmetic` to check the shared
cases against SWI-Prolog too. Both commands run seeds 0 through 15 by default.
Use the seed printed in a failure to replay it.

```sh
DOTPROLOG_SWI_SEED=2 just swi-arithmetic
DOTPROLOG_SWI_SEED=0 DOTPROLOG_SWI_COUNT=256 \
  DOTPROLOG_SWI_REPORT_DIRECTORY="$PWD/artifacts/arithmetic-sweep" just swi-arithmetic
```

Each seed generates 93 queries. The model constructs dividends from a known
quotient and remainder to check `//`, `rem`, `div` and `mod` for all four sign
combinations. It includes large divisors, exact division and a negative
fraction whose quotient truncates to zero. Other cases cross the signed
60-bit integer limits, multiply beyond 64 bits, raise powers, shift integers
and check that a small result of big integer subtraction is identical to
the corresponding literal.

The six arithmetic comparisons exercise success and ordinary failure with
mixed numbers, adjacent binary64 values and adjacent large integers. Exact
halves and quarters need no tolerance. Nine queries catch and check the
formal error term for division by zero, floating-point overflow, an undefined
result, an invalid operand type or an unbound variable. A final addition
checks that the same engine can still answer a query.

SWI-Prolog checks 92 of the 93 queries per seed. The remaining query,
`dp_integral_float`, requires a float from `/` when two integers divide
evenly. SWI-Prolog can return an integer here. The DotProlog checks retain
the distinction between `2` and `2.0`.

The report directory contains `arithmetic-<seed>.pl`, a model trace,
four DotProlog traces and the optional SWI trace. A query name alone means
ordinary failure. A caught error appears as `caught(Formal)`. Each trace
checks every answer in order, including exhaustion.

## Syntax and data types

| SWI feature | DotProlog status |
|---|---|
| `double_quotes` values `codes`, `chars`, `atom`, `string` | Supported. ISO leaves the initial value implementation defined; both modes start at `chars`, and the initial value can be moved with the `DotPrologFlags` project property or `dotnet prolog --flag`. The `string` value requires an explicit Modern startup override. In either default engine, selecting it from Prolog raises a domain error |
| String type and `"..."` strings | Supported: a distinct interned term — `string/1` true, `atom/1` false, `atomic/1` true, unification by identity, `write/1` bare text, `writeq/1` as `"..."` with ISO escapes. Standard order follows SWI 10 **as probed** — strings sort after numbers and before atoms, although SWI's manual still documents the older `Atom < String` order. Interned strings live for the program's lifetime, an embedding consideration beside atom growth |
| Unbounded integers and rationals (GMP) | Integers are supported unbounded: 60-bit tagged fixnums promote to interned big integers on overflow, literals of any length read exactly, `bounded` is `false`, and `current_prolog_flag/2` fails for `max_integer` and `min_integer`, differential-verified against SWI for arithmetic, literals, ordering, indexing, and `format/2`. Interned big integers live for the program's lifetime, an embedding consideration beside atom growth. Divergences: an absurd shift count or exponent raises `resource_error(memory)` where SWI names its stack, and `^` with a negative integer exponent keeps ISO's `type_error(float, Base)` where SWI answers a float or rational. Rationals are supported: `1r3` literals (gated out of `StrictIso`, whose lexing is unchanged), `rdiv/2` as a 400 `yfx` operator, exact arithmetic mixing integers and rationals with float contagion, `floor`/`ceiling`/`round`/`truncate`/`integer` of rationals, the `numerator/1`, `denominator/1`, `rational/1`, and `rationalize/1` evaluables, the `rational/1` type test (true of integers, as SWI), `must_be(rational, X)`, number conversion of the `NrM` spelling, and canonical demotion so a denominator of 1 is always an integer — differential-verified. Divergences: SWI's `prefer_rationals` and `rational_syntax` flags are absent (`/` on two integers returns a float as ISO requires, including `1/1` evaluating to `1.0`; this behavior is not configurable), and rationals follow all integers in standard term order. Declared infix and postfix operators take precedence over rational syntax |
| Oversized decimal float input | For `9.9e999` and `-9.9e999`, SWI-Prolog 11.0.3 raises `syntax_error(float_overflow)` during numeric list conversion and stream input. DotProlog follows [draft items 73 and 74](iso-processor-characteristics.md#float-input-limits) in both modes, reporting `representation_error(max_float)` and `representation_error(min_float)` respectively. Both systems raise `evaluation_error(float_overflow)` for `X is 9.9*10**999`. |
| Non-finite arithmetic constants | SWI-Prolog 11.0.3 evaluates `inf` and `nan` to non-finite floats and rejects `infinite/0` as unevaluable. Modern raises `evaluation_error(float_overflow)` for `inf` and `infinite`, and `evaluation_error(undefined)` for `nan`. The unbounded upper limit in `between/3` is an atom. |
| `atan2/2` at numeric limits | In both DotProlog modes `atan2(10^400, 2 * 10^400)` gives the angle of `atan2(1, 2)` and `atan2(-1.0 * 0, -1)` gives π. SWI-Prolog 11.0.3 raises `evaluation_error(float_overflow)` for the first expression and returns −π for the second. |
| Dicts and version-7 syntax (`point{x:1}`, `[\|]`, block operators, zero-arity compounds) | Absent; a later roadmap phase |
| Unicode source text | Supported in `Modern`. A character is a Unicode code point in both modes, so a character outside the Basic Multilingual Plane counts as one in `atom_length/2`, is one element of a character or code list, reads and writes as one on a stream, takes one column in `format/2,3` (see [version differences](#version-dependent-results)), and sorts by code point in the standard order. A supplementary letter such as `𝑎` reads as a letter, `0'😀` is 128512, and ISO `\x…\` escapes reach U+10FFFF. StrictIso shares this character model but rejects Modern's `\uXXXX`, `\UXXXXXXXX`, and extended lexical-class additions. In Modern, a symbol or punctuation character outside ASCII reads as a one-character atom — `f(😀)`, `[€, ∀]` — and `writeq/1` writes it bare. SWI 10.0 joins such characters with their neighbours, so `😀😀` and `+😀` are single atoms there; DotProlog follows SWI 10.1, where each is an atom by itself, and writes `- 😀` with a space so both read it back. Unquoted Modern names follow Unicode's identifier properties, as in SWI: a letter or letter number that is not uppercase starts an atom, and combining marks and superscript digits continue one. Divergences: SWI 10.1's bracket and quotation-mark pairs outside ASCII, such as `«…»`, are syntax errors here, and a decimal digit outside ASCII does not start a number |
| Character-code number syntax | In both modes, source input and `number_chars/2` / `number_codes/2` follow ISO's quote and octal-escape grammar. `0'''` and `0'\'` denote 39; `0''` is no character code, so as a number it is rejected and in source text it reads as `0` followed by `''`, as `0'\` before a line continuation reads as `0` followed by a quoted atom. Likewise `0x`, `0o`, and `0b` begin a radix literal only before one of its digits, so `0xor 2` reads as `0 xor 2`. Octal escapes require a closing backslash, including `0'\0\` for zero. Divergence verified against SWI 10.0.2: SWI accepts `0''` as 39, rejects `0xor 2`, and rejects the ISO-terminated `0'\0\` through `number_codes/2`. Both reject the unterminated `0'\0` through numeric list conversion |
| Back-quoted text | Modern reads `` `abc` `` as the atom `abc`. StrictIso rejects it. SWI-Prolog 11.0.3 defaults to `back_quotes=codes` and returns `[97,98,99]`. |
| Escapes | Both DotProlog modes and SWI read `'\n\''` as codes `[10,39]`. Modern and SWI accept `\e`, `\uXXXX` and `\UXXXXXXXX`. StrictIso rejects them. SWI-Prolog 11.0.3 reads `'\s'` as a space (code 32). Both DotProlog modes reject that escape. Neither mode has a `\d` or `\o` escape, which SWI 10.0.2 rejects too |
| Signs before numbers | Both modes follow ISO: `- 1`, `'-'1`, and `- /* c */ 1` are the integer −1 in source, runtime term input, `number_chars/2`, and `number_codes/2`. Both read `+1` as `+(1)`, as SWI does. Divergence: SWI reads `- 1` as `-(1)` and rejects `'-'1` in source |
| Digit separators | In `Modern`, an underscore followed by optional layout text — white space and comments — separates digit groups of integer, radix, and rational literals: `1_000_000`, `0xFF_FF`, and `1_0r3` read as 1000000, 65535, and 10r3, in source and in `number_chars/2`, `number_codes/2`, and `atom_number/2` alike. `StrictIso` has no such token, and floats take no separators in either mode. Divergences verified against SWI 10.0.2: SWI also separates digit groups of a radix-10-or-lower literal with exactly one space (`1 000 000`, `0b1 01`), a form WG17 rejected in 2025, which DotProlog does not read; SWI's `number_codes/2` rejects comments after the underscore while its reader accepts them, and DotProlog allows them in both; SWI's `format/2` `~I` writes grouped integers, which DotProlog does not have |
| Operator atoms as operands | `Modern` reads `X = -` and `- = -`, as SWI does; `StrictIso` requires brackets, `X = (-)`, since ISO gives an operator atom priority 1201 as an operand |
| Operator functors after a prefix | Both modes and SWI-Prolog read `X = - '->'(a,b)` as `X = -('->'(a,b))` and reject `X = \+ ;(a,b)` with a syntax error. Outside functional notation, Modern accepts `X = - '->' (a,b)` with a space before the parenthesis and <code>X = \+ &#124;(a,b)</code> with an unquoted bar. SWI-Prolog 11.0.3 rejects both |
| Operator output | `writeq/1` follows Corrigendum 3 7.10.5 in both modes. Divergence verified against SWI 10.0.2: SWI writes `-(1)` as `- 1` and `-(1^2)` as `- 1^2`, which ISO reads as −1 and `(-1)^2`; DotProlog writes `- (1)` and `- (1^2)`, which SWI reads back as the same terms. With `op(9, fy, fy), op(9, yf, yf)`, SWI writes `yf(fy(1))` as `fy 1 yf`, which reads back as `fy(yf(1))`; DotProlog writes `(fy 1)yf`. Both write `[:-,-]`, `(-)-(-)`, and `f(;,'|',';;')` |
| Cyclic terms | Supported: cycle-safe unification, `acyclic_term/1`, and cyclic exception balls and error culprits through `throw/1` and `catch/3`. Cyclic lists passed to `number_chars/2` or `number_codes/2` raise `type_error(list, Culprit)`. Divergence: `copy_term/2` and `findall/3` still reject cyclic terms with `representation_error(cyclic_term)` |
| Quasi-quotations | Out of charter |

## Core language

| SWI feature | DotProlog status |
|---|---|
| ISO Part 1 core | Supported and independently verified — see [COMPATIBILITY.md on GitHub](https://github.com/kidoz/dotprolog/blob/main/COMPATIBILITY.md) for the claim, which is `StrictIso`'s, not SWI alignment |
| Module system (Quintus/SWI spellings `module/2`, `use_module/1,2`, `meta_predicate/1`) | Supported, alongside the ISO Part 2 forms; `library(Name)` imports use explicit host aliases, verified by `PackageTests.Library_imports_are_explicit_engine_scoped_and_remain_modern_only` |
| DCGs, `phrase/2,3`, pushback | Modern supports qualified grammar bodies and soft cut. A differential test checks a qualified sequence with alternatives and a cut. DotProlog expands `assertz((late(X) --> [X]))` into a clause for `late/3`. SWI-Prolog 11.0.2 leaves `late/3` undefined after the same assertion |
| Exceptions, `catch/3` | Supported |
| `print/1,2` | Modern displays `print('two words')` as `two words`. SWI-Prolog 11.0.3 prints `'two words'` with quotes under its default settings. |
| Callable `(^)/2` | Modern runs `Left^Goal` as `call(Goal)`. SWI-Prolog 11.0.3 reports `existence_error(procedure,(^)/2)` for `findall(X, fail^(X=a;X=b), L)`. Leading existential qualifiers in `bagof/3` and `setof/3` are a separate use. |
| `spacing(next_argument)` | Both Modern and SWI-Prolog 11.0.3 insert spaces after argument and list separators. For a nested conjunction Modern prints `f(a, [b, c], (d,e))` and SWI prints `f(a, [b, c], (d, e))`. |
| Soft cut `*->/2` | Supported |
| Last-call optimization | Supported |
| Clause indexing | First-argument indexing in the bytecode VM; SWI-style multi-argument JITI is not planned as such |
| `unify_with_occurs_check/2`, the `occurs_check` flag | The ISO predicate fails on cycle creation in both modes, regardless of the flag. The flag is Modern-only and supports `false`, `true`, and `error`, guarding general unification (`=/2`, builtins, read-mode head arguments). Divergences: `error` raises DotProlog's extension `error(representation_error(term), occurs_check(Var, Term))`, while SWI uses `error(occurs_check(Var, Term), _)`; the printed message is unchanged, but handlers for SWI's form must change. Write-mode head unification — an unbound call argument against a structure head embedding the same variable — is not checked and builds the rational tree |
| Tabling (`:- table`, SLG, WFS) | Absent; a later roadmap phase |
| `freeze/2`, `frozen/2` | Supported, differential-verified: a goal frozen on a variable runs when the variable is bound, at the next call, return, builtin, cut, disjunction, or catch frame — the points where SWI wakes it, so `( freeze(X, fail), X = 1 -> … ; … )` takes the else branch and a woken goal can be backtracked into or throw. Unifying a frozen variable with an unbound one moves the goal to it without running it, two frozen variables join their goals in freezing order, freezing is undone on backtracking, and `copy_term/2` freezes copies of the goals on the copy's variables. Works the same in consulted and generated C# code. Divergences: `findall/3`, `bagof/3`, and `setof/3` do not copy frozen goals; `\=/2` and the other unifiability tests do not run them; and `frozen/2` reports `freeze(V, Goal)` without SWI's `user:` qualifier |
| Attributed variables (`put_attr/3`, `get_attr/3`, `attr_unify_hook/2`), `dif/2`, `when/2` | Absent; a later roadmap phase |
| Constraint solvers CLP(FD), CLP(R,Q), CHR | Absent; follows attributed variables on the roadmap |
| Single-sided unification rules (`=>`) | Absent; a later roadmap phase |
| Delimited continuations | Absent; a later roadmap phase |
| Global variables | Supported: `nb_setval/2`, `nb_getval/2`, `b_setval/2`, `b_getval/2`, and `nb_current/2`, scoped to the engine as SWI scopes them to a thread. `nb_getval/2` and `nb_current/2` materialize a fresh copy per read, so term identity across reads differs from SWI while values agree. `nb_current/2` fails for an unset name — unlike `nb_getval/2`'s existence error — and enumerates every set variable when the name is unbound |
| `setup_call_cleanup/3`, `call_cleanup/2` | Supported for deterministic exit (including the redo that exhausts the alternatives), failure, exceptions, and surrounding cuts, with caller variable sharing and SWI's probed ball precedence. Abandoning a host enumeration without an explicit cut still discards its deferred cleanup |
| Threads, engines, coroutining interactors | Absent. One machine runs one goal at a time; concurrency belongs to the .NET host today |
| Garbage collection | Provided by the .NET runtime rather than a Prolog-specific collector |

## Library predicates

| Area | DotProlog status |
|---|---|
| `library(apply)`: `maplist/2..8`, `foldl/4..6`, `include/3`, `exclude/3`, `partition/4` | Supported. `maplist/6..8` go beyond SWI's `maplist/2..5`, as the Prolog prologue has them |
| `sumlist/2` | Modern accepts this alias of `sum_list/2`. Both Modern and SWI-Prolog 11.0.3 give `S = 7` for `sumlist([1+2,4], S)`. |
| `library(lists)`: `append/3`, `member/2`, `memberchk/2`, `length/2`, `reverse/2`, `nth0/3,4`, `nth1/3,4`, `last/2`, `select/3`, `selectchk/3`, `subtract/3`, `intersection/3`, `union/3`, `delete/3`, `list_to_set/2`, `permutation/2`, `flatten/2`, `numlist/3`, `sum_list/2`, `max_list/2`, `min_list/2`, `max_member/2`, `min_member/2` | Supported. `length/2` gives the answers of the ISO conformity table for it: a non-integer length is `type_error(integer, N)` and a negative one `domain_error(not_less_than_zero, N)`, even for a partial list; a cyclic list fails. Divergence: `length(L, L)` and `length([a|L], L)`, which have no finite answer, raise `resource_error(finite_memory)` as the table lists, where SWI fails, and a cyclic list, or one ending in something other than a list, such as `[a|2]`, fails where SWI raises `type_error(list, L)`. `nth0/3,4` and `nth1/3,4` raise `type_error(integer, I)` for an index that is not an integer and `domain_error(not_less_than_zero, I)` for a negative one, as the Prolog prologue has them, and `nth1/3,4` fail for index 0; SWI fails for a negative index and raises `type_error(nonneg, I)` from `nth0/4`. `memberchk/2` is `member/2` committed to its first answer, as in SWI: an open tail is accepted and bound, and a search that runs off the end of an improper list raises `type_error(list, Tail)`. |
| `library(pairs)` | Supported: `pairs_keys_values/3`, `pairs_keys/2`, `pairs_values/2`, `transpose_pairs/2` |
| Sorting: `msort/2`, `sort/4`, `predsort/3`, `keysort/2` | Supported |
| `library(error)`: `must_be/2`, `is_of_type/2`, `instantiation_error/1`, `uninstantiation_error/1`, `type_error/2`, `domain_error/2`, `existence_error/2`, `permission_error/3`, `representation_error/1`, `resource_error/1`, `syntax_error/1` | Supported. The error split follows SWI's `is_not/2`; the type table includes `string` and `text` admits strings. List-typed failures report the requested type name (`chars`) rather than SWI's parametric `list(char)` |
| `library(assoc)`: `empty_assoc/1`, `is_assoc/1`, `put_assoc/4`, `get_assoc/3`, `get_assoc/5`, `gen_assoc/3`, `list_to_assoc/2`, `ord_list_to_assoc/2`, `assoc_to_list/2`, `assoc_to_keys/2`, `assoc_to_values/2`, `min_assoc/3`, `max_assoc/3`, `map_assoc/2,3`, `del_assoc/4`, `del_min_assoc/4`, `del_max_assoc/4` | Supported, as AVL trees — the full exported surface of SWI's `library(assoc)` |
| `library(ordsets)`: `list_to_ord_set/2`, `ord_empty/1`, `ord_memberchk/2`, `ord_subset/2`, `ord_disjoint/2`, `ord_seteq/2`, `ord_union/3`, `ord_intersection/3`, `ord_subtract/3`, `ord_symdiff/3`, `ord_add_element/3`, `ord_del_element/3`, `ord_union/2`, `ord_intersection/2` | Supported |
| `call_nth/2`, `countall/2` | Supported as the Prolog prologue defines them. `call_nth(Goal, Nth)` counts `Goal`'s solutions and, with `Nth` bound, stops at that one and leaves no choice point; `countall(Goal, N)` counts all of them. A non-integer `Nth` or `N` is `type_error(integer, N)` and a negative one `domain_error(not_less_than_zero, N)`. Divergences: `call_nth(Goal, 0)` fails without calling `Goal`, where SWI's `library(solution_sequences)` raises `domain_error(not_less_than_one, 0)`, which it also raises for a negative `Nth`; SWI has no `countall/2` |
| All-solutions: `findall/3,4`, `bagof/3`, `setof/3`, `forall/2`, `aggregate_all/3,4`, `aggregate/3,4` | Supported for the simple specs `count`, `count/1`, `bag/1`, `set/1`, `sum/1`, `max/1`, `min/1` and the witnessed `max/2`, `min/2`, which compare arithmetically, keep the first solution on a tie, and answer `max(Value, Witness)` / `min(Value, Witness)`. Compound templates such as `r(sum(X), count)` aggregate each spec argument and keep the template's shape, with SWI's instantiation, type, and domain errors for invalid templates |
| Arithmetic helpers: `between/3`, `succ/2`, `plus/3` | Supported, including `between/3` with an `inf`/`infinite` upper bound. `succ/2` raises the Prolog prologue's errors in its order — both arguments unbound, then either one not an integer, then either one negative, `domain_error(not_less_than_zero, N)` as in SWI. Divergence: `succ(1, 1+1)` is `type_error(integer, 1+1)`, where SWI fails |
| Formatting: `format/1,2,3` with column stops, `tab/1,2` | Supported for the directive set in the language guide, including radix `~r`/`~R`, `~W` (write_term options), and `~@` (a goal whose output is inserted in place; its failure or ball still emits the preceding text, as SWI's streaming does). Divergence: every `~@` goal runs before the surrounding text is written, so interleaving with *other* streams can differ. `format/3` writes to `atom(A)`, `string(S)`, `codes(C)`, `codes(C, Tail)`, `chars(C)`, `chars(C, Tail)`, or a stream, checking the sink first. The template is an atom, a string, or a character or code list; `~s` takes the same text and `~a` an atom or string, with SWI's `format_argument_type(Directive, Culprit)` error otherwise |
| Term text: `term_to_atom/2`, `term_string/2,3`, `atom_to_term/3`, `read_term_from_atom/3`, `with_output_to/2` | Supported, differential-verified. Terms are parsed from any text SWI accepts — atoms, strings, numbers, and character or code lists — and written with `quoted(true)`. Sinks are `atom/1`, `string/1`, `codes/1,2`, `chars/1,2`, or a stream or alias, checked before the goal runs with SWI's errors. Divergence: the term parsers read `[]`, which is an atom in DotProlog, as the text `"[]"` and parse the empty list, where SWI raises a syntax error or reads `end_of_file` |
| Terms: `copy_term/2`, `term_variables/2`, `subsumes_term/2`, `numbervars/3`, `variant/2`, `?=/2`, `setarg/3`, `nb_setarg/3` | Supported. `nb_setarg/3` accepts atomic replacement values only — a compound copy would dangle once backtracking truncates the heap; the counter idiom works unchanged. `term_size/2` answers the cells of a detached copy — shared subterms count once per occurrence, a cyclic term raises `representation_error(cyclic_term)`, and the counts are representation-specific rather than SWI's. `term_string/2` is provided by the string library below |
| Atoms: `atom_length/2`, `atom_concat/3`, `sub_atom/5`, `atomic_list_concat/2,3`, `atom_number/2`, `upcase_atom/2`, `downcase_atom/2` | Supported |
| String library | Supported: `string/1`, `string_length/2`, `string_concat/3` (with split enumeration), `atom_string/2`, `string_to_atom/2`, `string_chars/2`, `string_codes/2`, `number_string/2`, `term_string/2,3`, `text_to_string/2`, `sub_string/5`, `split_string/4`, `string_code/3`, `string_lower/2`, `string_upper/2`, plus `string(S)` sinks for `format/3` and `with_output_to/2`. Which terms each predicate reads as text follows SWI predicate by predicate, differential-verified: character and code lists are text for `string_length/2`, `split_string/4`, `string_code/3`, `text_to_string/2`, `atom_string/2`, the `format` template, and `~s`, but not for `string_concat/3`, `sub_string/5`, the case mappings, or `atomic_list_concat/2,3`, with the [version-dependent errors](#version-dependent-results) listed above. Bound outputs compare by text. Divergences: `[]` is an atom in DotProlog, so where lists are text it is empty text — `string_length('[]', N)` gives 0, where SWI gives 2 — and elsewhere it is the text `"[]"`, where SWI raises `type_error(atom, [])`; an invalid code in a list, such as a surrogate or a code past U+10FFFF, is `type_error(character_code, C)` as in SWI. The ISO atom predicates (`atom_length/2`, `sub_atom/5`, and the rest) keep ISO's acceptance and errors in every mode |
| `char_type/2`, `code_type/2` | Supported for the common type set, including enumeration of an unbound character in code order (the type must be bound). Enumeration covers every code point up to U+10FFFF, skipping the surrogates, and a supplementary character classifies like any other. Characters outside ASCII are classified from the Unicode data, as SWI does since 10.1 — SWI 10.0 asks the C library, whose answers vary by platform: an unassigned code point has no type, format characters such as U+200B are `cntrl`, `alpha`, `upper`, and `lower` follow Unicode's Alphabetic, Uppercase, and Lowercase properties, numbers such as `²` are `alnum`, and marks, symbols such as `😀`, and private-use characters are `punct`. `end_of_line` holds for the seven Unicode line terminators; `white`, `period`, and `quote` keep their ASCII sets, as in SWI 10.0. ASCII characters classify as in both SWI lines. The counterintuitive SWI direction of `to_upper/1` and `to_lower/1` (a bound character answers its lowercase and uppercase respectively) is preserved, verified against SWI 10 |
| Edinburgh I/O (`see/1`, `tell/1`, …) | Absent; ISO streams are the supported model |
| `print_message/2`, `portray_clause/1,2` | `portray_clause/1,2` is supported with SWI's listing layout — facts, conjunction bodies, disjunction, if-then-else and soft-cut blocks, and negation, byte-identical to SWI 10 for the covered constructs, with `A`, `B`, ... variable names and `_` singletons. `print_message/2` is supported: the message becomes `Format-Args` lines, a user-defined `message_hook/3` may intercept them, and what remains goes to `user_error` behind SWI's kind prefixes (`ERROR: `, `Warning: `, `% ` for `informational`, none for `help` and unlisted kinds); `silent` and `debug(_)` print nothing, the latter matching SWI with no debug topic enabled. The `error(Formal, Context)` translations — type errors with SWI's culprit classification and article, domain, existence, permission with SWI's special cases, evaluation, representation, resource, syntax, uninstantiation, and occurs-check errors, with `context/2` callers before the text and its message after — are SWI 10's wording, differential-verified. Divergences: SWI's source-location, thread, and did-you-mean decorations are not reproduced, `informational` is always printed (there is no `verbose` flag), and the `message_context`, `message_property`, and `prolog:message//1` customization hooks are absent |
| Database: `assert/1`, `asserta/1`, `assertz/1`, `retract/1`, `retractall/1`, `abolish/1`, `clause/2`, `current_predicate/1`, `predicate_property/2` | Supported with the logical update view. Backtracking through `clause/2` and `retract/1` preserves the original answers across `abolish/1`. For `clause(user:42, _)`, DotProlog reports `type_error(callable, user:42)` as specified by ISO Part 2 §7.3.1.3. SWI-Prolog 11.0.2 reports `type_error(callable, 42)`. For `asserta((user:42 :- true))`, DotProlog retains `user:42` and SWI-Prolog 11.0.2 reports `42`. DotProlog accepts `assertz((p :- \+ 4))` and checks the negated argument at execution. SWI-Prolog 11.0.2 rejects the assertion. For `abolish(p/999999999999999999999)` DotProlog reports `representation_error(max_arity)`. SWI-Prolog 11.0.2 reports `representation_error(int(999999999999999999999))` |
| Loading: `consult/1`, `ensure_loaded/1`, `:- include/1`, `:- initialization/1`, `:- initialization/2` | Supported. `initialization(Goal, When)` takes `now`, which runs Goal where the directive stands, `after_load`, which is `initialization/1`, and `main`, which runs Goal after every other initialization goal and ends the program: status 0 when it succeeds, 1 with a `false` message when it fails, and 2 with the error's message when it raises one, as in SWI; the last `main` goal wins. Divergences: SWI's `program`, `restore`, `restore_state`, and `prepare_state` are a `domain_error(initialization_type, When)`, and a file consulted by a running goal runs its directives and initialization goals when that goal ends rather than inside the consult. A directive's uncaught error stops loading, where SWI prints it and loads on |

## Ecosystem — out of charter

The HTTP and semantic-web stacks, Pengines, sockets/TLS, Redis/STOMP/ROS2, JPL and Janus bridges,
the pack manager, PlDoc, PlUnit, SWISH, and the graphical tools are ecosystem rather than
language, and DotProlog does not plan them. Their DotProlog counterparts are the .NET platform
itself: NuGet packaging, `dotnet test` integration, C#/F# interop through generated facades, and
NativeAOT publishing.
