# Compatibility

## The claim

DotProlog aims to conform to ISO/IEC 13211-1:1995 with Technical Corrigenda
1:2007, 2:2012, and 3:2017, ISO/IEC 13211-2:2000 modules, and ISO/IEC TS 13211-3:2025 definite
clause grammars. This is an explicit product goal, not a claim that conformance is already complete:
known deviations and unverified requirements remain.
The [Part 1 ledger](docs/reference/iso-part1-conformance.md),
[Parts 2 and 3 ledger](docs/reference/iso-parts2-3-conformance.md), and
[conformance tracker](docs/reference/iso-conformance-tracker.md) describe the evidence and gaps.
The tracker includes historical observations that require revalidation against current code.
The [SWI compatibility ledger](docs/reference/swi-compatibility.md) separately records the default
`Modern` mode's supported surface.

## What has been measured

The pinned Logtalk 3.101.0 ISO Prolog inventory contains **763 applicable declarations**.
The runners execute 762 cases and record one audit-only case separately. The
[excluded case](docs/reference/iso-part1-conformance.md#why-iso_open_4_03-is-audit-only)
opens the file successfully, then tries to read `foo.` at EOF without the required layout or `%`.
Of 802 declarations in total, 29 are disabled upstream, five are non-applicable alternative
branches, and five require bounded integers.

| Execution path | Independent corpus coverage |
|---|---|
| Managed consulted bytecode | 762 executable cases; one audit-only |
| Managed generated C# | The same 762 cases |
| Generated C# calling consulted bytecode | The same 762 cases |
| Consulted bytecode calling generated C# | The same 762 cases |
| NativeAOT generated-C# matrix | The same 762 cases on each of the three matrix paths |
| Standalone consulted NativeAOT corpus | The same 762 executable cases; the report separately records one audit-only case |
| Managed direct IL | The same 762 cases with emitted assertions and support predicates |
| NativeAOT from direct IL | Focused compiler and publication tests |

These are the executable gate inventories, not a claim that every optional gate ran in every build.
The [managed direct IL and consulted runners](docs/reference/iso-part1-conformance.md#managed-direct-il)
and the standalone consulted NativeAOT runner report individual results and counts for passed, failed, audit-only,
unsupported, disabled, and non-applicable declarations. The [generated C# reports](docs/reference/iso-part1-conformance.md#generated-c-reports)
record each executable case on three routes per deployment. Linux CI joins these results
with consulted bytecode and direct IL in an eight-column execution matrix. Opt-in gates
and their results must be checked for the exact build being assessed.
The [shared behavior fixtures](docs/reference/iso-part1-conformance.md#shared-behavior-fixtures)
check ordered answers and malformed source in both language modes, separately from the Logtalk totals.
The [coverage report](docs/reference/iso-part1-conformance.md#requirement-and-execution-coverage)
lists tracker rows without a case link and planned executions without a passing result.
[Generated programs](docs/reference/iso-part1-conformance.md#generated-indexing-checks)
check clause order and variable sharing with first-argument indexing enabled and disabled
on bytecode and direct IL. Generated C# runs the same programs with indexing enabled.

Parts 2 and 3 have focused managed, generated-C#, and NativeAOT tests.
[Independent comparisons](docs/reference/iso-parts2-3-conformance.md#independent-comparisons)
cover selected module and grammar behavior with 108 matches, 10 differences and 8 exclusions.
The SWI-Prolog comparison checks ordered answers for 96 queries, 24 each on
[modules](docs/reference/iso-parts2-3-conformance.md#module-comparisons-with-swi-prolog),
[grammars](docs/reference/iso-parts2-3-conformance.md#grammar-comparisons-with-swi-prolog),
[grammar calls across modules](docs/reference/iso-parts2-3-conformance.md#grammar-calls-across-modules)
and [dynamic grammar updates](docs/reference/iso-parts2-3-conformance.md#dynamic-grammar-updates).
Six queries check StrictIso's distinct treatment of qualification inside grammar bodies.
The update comparison explicitly translates grammar rules before assertion on SWI-Prolog.

The repository also carries conformance cases encoded from ISO/IEC 13211-1 and its published
corrigenda. The 604 cases run in both modes with an explicit `double_quotes=codes` override.
Both modes default to `chars`. Passing this fixture alone cannot establish ISO conformance. They live in
[`tests/conformance/iso_conformance.pl`](tests/conformance/iso_conformance.pl) as ordinary Prolog —
a goal and its recorded expected outcome — and run as part of the test suite.

Clause 7 cases cover reading terms from text: number syntax including character, hexadecimal,
octal, and binary literals; operator priority and associativity; list and curly notation; and what
`writeq/1` produces, down to the exact codes for a quoted atom. Clause 8 cases cover unification,
type testing, term comparison, term construction and decomposition, arithmetic and its comparisons,
the clause and database predicates, all-solutions predicates, text and binary streams, character
and byte I/O, term input and output, `op/3`, logic and control, and atomic term processing — with
an emphasis throughout on the error terms, which is where implementations diverge most. Sorting
is included too, though it sits outside clause 8.

The repository cases are our own encoding and are not independent verification. The Logtalk suite
is independently maintained and Apache-2.0 licensed; DotProlog mechanically adapts its test wrapper
without changing expected outcomes and runs it from a pinned checkout.

Writing them was worth it immediately: they found these real defects.

- `assertz(4)` raised an exception `catch/3` could not catch, aborting the run. Several standard
  errors were raw messages rather than Prolog terms.
- `functor(F, foo(a), 1)` gave `type_error(atom, …)` where the standard says `type_error(atomic, …)`.
- `X =.. [_, a]` gave a type error where the standard says `instantiation_error`.
- `call((fail, 4))` failed instead of raising `type_error(callable, (fail,4))`; a meta-called goal
  is now checked whole before any of it runs.
- Atomic term predicates accepted numbers where ISO requires atoms, omitted several bound-argument
  checks, and treated negative sub-atom positions as ordinary failure. They now enforce atom,
  number, integer, character, list, and non-negative domains with ISO error terms; number
  conversion also distinguishes permitted leading layout from invalid trailing layout.
- `findall/3`, `bagof/3`, and `setof/3` treated malformed result arguments as ordinary unification
  failure. They now validate callable goals and require a proper or partial result list before
  enumeration, while valid pre-instantiated lists retain normal success or failure.
- `call((!, fail ; true))` succeeded because the cut could not prune the meta-called disjunction.
  Meta-called control now goes through the same bytecode lowering and cut barriers as source-level
  control.
- Exact integer quotients from `/2` were returned as integers rather than floats, float zero
  divisors leaked IEEE infinities, and bounded integer overflow could wrap before it reached a term.
  Arithmetic now preserves the ISO result kinds and raises catchable evaluation errors.
- Several ISO evaluable functors were absent, and float-only functions accepted integers. The
  conformance corpus now covers the mathematical, rounding, float-decomposition, and bitwise
  functors together with their operand signatures and exceptional results.
- `unify_with_occurs_check/2` was absent. It now rejects only cycle-creating bindings, restores
  tentative bindings after failure, and terminates while inspecting an existing rational tree.
- `current_predicate/1` was absent. It now enumerates user procedures on backtracking, distinguishes
  built-ins and bundled libraries from user definitions, includes declared-empty procedures, and
  stops reporting an abolished procedure without invalidating calls that already started.
- Prolog flags were accepted as inert declarations. The fixed and mutable ISO flags are now
  enumerable and validated; `double_quotes` controls source and runtime term reading, while
  `unknown` consistently controls direct, meta-called, and host calls.
- Character streams had only atom-valued input and output. `get_code/1,2`, `peek_code/1,2`, and
  `put_code/1,2` now implement code-valued input, lookahead, EOF, and ISO argument errors.
- `read_term/2,3` omitted `singletons/1`, and `variables/1` omitted anonymous variables. All three
  ISO variable-reporting options now preserve first-occurrence order and share with the read term.
- `stream_property/2` now enumerates explicit stream metadata and live `not`, `at`, and `past` EOF
  states; `current_stream/1` enumerates open handles without reflection.
- `current_input/1` and `current_output/1` now reject bound aliases, malformed handles, and stale
  handles with the exact ISO `domain_error(stream, Culprit)` instead of silently failing.
- `open/4` accepted only text streams. Its `type(text|binary)` option now selects encoded text or
  raw-byte storage, and the byte predicates enforce ISO byte domains, stream types, lookahead, and
  EOF behavior.
- Disk streams now expose opaque positions and are repositionable by default.
  `set_stream_position/2` restores logical text positions across parser lookahead and newline
  normalization as well as raw binary offsets; `reposition(false)` is enforced explicitly.
- `char_conversion/2` and `current_char_conversion/2` now maintain program-owned mappings with
  snapshot-stable enumeration. The `char_conversion` flag starts at `on` in both modes and gates conversion before unquoted lexical
  classification, while quoted delimiters and text, escapes, character-code literal payloads, and
  primitive character input remain unchanged.
- `close/2` now validates `force(true|false)` and makes forced cleanup best-effort. Input streams
  own their selected `eof_action(error|eof_code|reset)`, report it as a property, and apply it
  consistently to term, character, code, and byte input after the first EOF marker.
- `open/3,4` now raises `uninstantiation_error/1` for a bound stream output and rejects an alias
  already owned by an open stream. Both checks happen before opening or truncating the source/sink,
  so error handling cannot leak a stream or replace an alias.
- A non-variable value outside the ISO `source_sink` domain now raises
  `domain_error(source_sink, Culprit)` from `open/3,4` instead of treating every source/sink as an
  atom-typed argument.
- Source/sink atoms that cannot denote a host pathname, including embedded null characters, now
  remain catchable as `domain_error(source_sink, Culprit)` instead of leaking a .NET exception.
- Stream permission errors now retain the caller's actual alias or handle as their culprit instead
  of manufacturing a predicate indicator. Malformed negative and oversized stream handles are
  rejected as domain errors rather than wrapping to another live identifier.
- `get_char/1,2` and `peek_char/1,2` now validate bound inputs as the ISO `in_character` type before
  consuming anything. One-character atoms and `end_of_file` are accepted; other terms raise the
  exact `type_error(in_character, Culprit)`.
- Character, code, and byte I/O now apply ISO error priority when more than one argument is invalid:
  explicit stream variables win first, value type checks precede stream lookup, and character-code
  representation checks follow stream permissions.
- `open/4`, `close/2`, `read_term/3`, `write_term/3`, and `set_stream_position/2` now separate
  option-list shape, argument domains, option semantics, stream lookup, and permissions so
  simultaneous errors are raised in ISO priority order without performing I/O.
- Host reader and writer failures now become catchable ISO `system_error` terms throughout stream
  input, output, EOF inspection, positioning, formatting, flushing, and closing. Implicit-current
  output predicates also enforce the same text/binary permissions as explicit-stream calls.
  Closing a disposed host stream follows the same rule, while `force(true)` suppresses the failure.
- `write_term/3` now writes to an explicit stream. The ISO `quoted/1`, `ignore_ops/1`, and
  `numbervars/1` options are strict booleans with rightmost precedence, and Corrigendum 3's
  `variable_names/1` writes the leftmost applicable name without binding option terms. Numbered
  variables use the portable `A` through `Z`, `A1`, `B1`, and later naming sequence.
- The licensed Corrigenda audit also exposed two older edge cases: `sort/2` and `keysort/2` now
  validate their result lists and pair elements before unification, and `op/3` rejects every
  prefix or postfix declaration of `|` rather than only declarations below priority 1001.
- StrictIso starts with 43 operator definitions. Modern has 15 more, including
  `xor`, `*->`, `module`, `use_module` and `meta_predicate`. The
  [initial operator table](docs/reference/iso-processor-characteristics.md#initial-operator-table)
  lists their priorities and shows how they affect parsing. Both modes allow
  user declarations through `op/3`.
- `read_term/2,3` now validates its complete option list before asking the stream for input.
  Unknown options, variable elements, and partial lists therefore raise their ISO errors without
  consuming the next term.
- Runtime term input validated the bounded tagged-integer range with catchable
  `representation_error(max_integer|min_integer)` while integers were bounded; now
  literals of any length read to their exact unbounded value.
- The `max_integer` and `min_integer` flags kept reporting the tagged-integer thresholds after
  integers became unbounded, though `bounded` was `false`. With no integer limits they now have
  no value: `current_prolog_flag/2` fails for them, as in SWI-Prolog, so the prologue's
  `current_prolog_flag(max_integer, MI), succ(MI, S)` answers false.
- Runtime term input enforces the advertised `max_arity` of 255. Reading a compound with 256 or
  more arguments raises catchable `representation_error(max_arity)`, including when the compound
  is nested, without discarding the following stream term.
- Runtime term input and numeric conversions follow [draft items 73 and 74](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/stc#73)
  for float overflow. Both modes raise `representation_error(max_float)` for a positive
  literal and `representation_error(min_float)` for a negative literal. The published
  core leaves these limits unnamed. Inputs too small to round to a nonzero float read
  as `0.0`. A rejected stream term leaves the following term available.
- `halt/1` accepts any integer in both modes. The host receives its low 32 bits as a signed
  status. A variable raises `instantiation_error` and any non-integer status raises
  `type_error(integer, Culprit)` before termination is requested.
- `compare/3` validates a bound order before comparing its terms. A non-atom raises
  `type_error(atom, Culprit)`, while an atom outside `<`, `=`, and `>` raises
  `domain_error(order, Culprit)` instead of ordinary failure.
- `current_op/3` validates bound filters before enumeration. Invalid priorities and specifiers raise
  their ISO domain errors, and a non-atom operator name raises `type_error(atom, Culprit)` rather
  than being treated as a query with no solutions.
- `current_op/3` now captures an immutable operator-table version when enumeration begins. Later
  `op/3` calls neither remove old definitions from that goal nor add new definitions to it, and
  bound filters scan the entire captured version rather than stopping at the first non-match.
- `clause/2` now protects static and built-in predicates as private procedures and validates a
  bound body as callable. `retract/1` and `retractall/1` consistently reject static procedures
  with a modification permission error instead of silently failing.
- `arg/3` now raises `instantiation_error` when its compound term is a variable and
  `domain_error(not_less_than_zero, Index)` for a negative index. Zero and indexes above the
  compound's arity retain their specified ordinary failure behavior.
- `=../2` now distinguishes partial lists from non-list and improper-list inputs, and validates
  that a one-element construction list contains an atomic term. Both `=../2` and `functor/3`
  accept arity 255 and raise `representation_error(max_arity)` at 256.
- `repeat/0` now supplies the ISO infinite sequence of retry points. Focused and NativeAOT tests
  use persistent database state to prove that failure after the first success really re-enters it
  until a cut commits the loop.
- A literal non-callable clause body is now accepted as a Prolog term and raises its catchable
  `type_error(callable, Culprit)` if execution reaches it. It no longer becomes a consultation
  diagnostic, and an unreachable body after `fail` does not raise.
- The control audit now covers goal modes for `once/1`, `call/1..8`, and `catch/3`, including
  recovery-goal validation and errors caught by the active catcher itself. A `call/8` result at
  arity 255 executes, while arity 256 raises `representation_error(max_arity)`.
- The flag audit covers all nine Part 1 flags and the Part 2 `colon_sets_calling_context` flag,
  each fixed flag's modification permission, and every mutable value domain. Seven Part 1 flags
  have values. Both modes enumerate those seven and the Part 2 flag. Modern also enumerates
  `occurs_check` in user and module code.
- Quoted atom spelling no longer suppresses the atom's operator definition. ISO prefix, infix, and
  postfix interpretation therefore applies equally to quoted default and dynamically declared
  operator names in compiled source and runtime term input.
- ISO-delimited `\x...\` hexadecimal and `\101\` octal character escapes now work in quoted
  atoms, double-quoted text, and character-code literals, with malformed and out-of-range forms
  retained as reader errors.
- Back-quoted text in `Modern` denotes atoms and supports doubled delimiters and the same escapes
  as the other quoted forms. Raw control and non-space layout characters are rejected inside quoted
  input.
- ISO floats require a decimal point with digits on both sides before an exponent. Exponent-only
  spellings are rejected consistently by term input and number conversion, and single-term input
  no longer accepts an otherwise valid prefix while ignoring trailing tokens.
- Extended source classification is explicit: ASCII digits start numbers, Unicode uppercase
  letters and underscore start variables, other Unicode letters start atoms, and unsupported
  unquoted starts become catchable reader errors rather than host exceptions.
- The standard order of terms keeps every float before every integer, the strict reading of
  7.2.1 that the pinned independent corpus also encodes (`iso_sort_2_02`). Ordering numbers by
  value across kinds is SWI-Prolog's documented deviation, not ISO, so DotProlog deliberately
  does not follow it.
- Integer `0/0` raised `evaluation_error(undefined)`. An integer zero divisor now always raises
  `evaluation_error(zero_divisor)`; only the float `0.0/0.0`, whose IEEE result is NaN, stays
  `undefined`. `/2` on two integers returns a float in both language modes, as ISO requires,
  including exact quotients (`1/1` evaluates to `1.0`). This behavior is not configurable.
- `atom_chars/2` and `atom_codes/2` parsed the list even when the first argument was bound, so
  `atom_chars(abc, [X, Y, Z])` raised `instantiation_error`. A bound first argument now decides
  the direction: it is converted and the result unified with the list, filling unbound elements
  and failing on a wrong-length list. The complete list and its bound elements are validated
  first, including with a bound atom: malformed tails, non-characters, and invalid character
  codes raise the errors required by Technical Corrigendum 2 rather than merely failing.
- With `double_quotes=atom`, double-quoted names were normalized after parsing and could not
  be used as operators or functors. They now use quoted-atom grammar while the term is read,
  in both source preparation and runtime term input, as Technical Corrigendum 1 requires.
- `number_chars/2` and `number_codes/2` wrote a bound number out and compared the text, so
  `number_chars(1.0e9, "1.0E9")` failed, and they read the list with a smaller number syntax of
  their own. A list holding the whole text now decides: it is read with the term reader's number
  syntax — leading layout and comments, an optional `-` name token (quoted or separated from the
  digits in either mode), then one number token and nothing after it — and the result
  unified with the first argument, with the table's
  `syntax_error`, `type_error(character, C)`, and `type_error(list, L)` answers for a bound first
  argument too. Only a partial list, or one with a variable in it, lets a bound number decide.
  For [case 82](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/number_chars_cont#82),
  `number_chars(N, "9.9e999")` raises `representation_error(max_float)` in both modes.
  Cyclic lists now raise `type_error(list, Culprit)` with the cyclic culprit preserved through
  `catch/3`; previously, copying the exception replaced it with `representation_error(cyclic_term)`.
  Explicit thrown balls also preserve cycles. Detached copies for `copy_term/2`, `findall/3`,
  and stored clauses still reject cyclic terms.
- Modern's `atom_number/2` and `number_string/2` use the same float limits as the reader.
  Integer conversions of any length retain their exact unbounded value, including radix literals.
- A raw control or layout character after `0'`, such as a newline, is a syntax error, as it is
  between quotes; `0'\n` is the escape to write instead. `0'` followed by a line continuation,
  which denotes no character, is no character code: `number_chars/2` rejects it rather than
  answering 0, and source text reads it as `0` followed by a quoted atom.
- `format/3` accepted only the `user_output` and `user_error` aliases and routed both through the
  current output, so `with_output_to/2` captured error text. Stream arguments now resolve through
  the same handle and alias path as `write/2` — real `'$stream'(N)` handles and user aliases
  work, direction and existence are checked, and `user_error` reaches the error stream.
  `format/2,3` also reject leftover arguments, and `tab/1` rejects a float count.
- `phrase/2,3` treated a run-time `(C -> T ; E)` as a plain disjunction and offered the else
  branch as an extra solution. If-then-else and the soft-cut `*->` forms are now single
  constructs, mirroring the DCG translation of `->`.
- `writeq/1` left carriage returns and most other control characters raw between quotes, which
  the reader rejects. The named ISO escapes `\a \b \f \n \r \t \v` and delimited `\x...\` hex
  escapes for the rest now round-trip every control character.
- The [ISO tracker](docs/reference/iso-conformance-tracker.md#scope-and-method) records the historical
  comparison with Ulrich Neumerkel's syntax table. `writeq/1` follows Corrigendum 3 in both modes: operator atoms stand bare
  as arguments and list elements (`[:-,-]`) and bracketed as operands (`(-)-(-)`), a prefix `-`
  brackets `- (1)` and `- (1^2)`, and `(fy 1)yf` keeps the brackets it needs to read back. The
  reader reads `+1` as `+(1)`, `0''1` as `0 '' 1`, and `[ ](X)` as a
  compound, and rejects the `\d` and `\o` escapes. Both modes read spaced, commented, and quoted
  minus forms as negative numbers. Modern also supports bare operator atoms as operands,
  infix `xor`, and the `\e` and `\u` escapes. Quoted output follows the active operator
  table and mode's lexical rules. For example, StrictIso quotes `'😀'` where Modern writes `😀`.
- Both modes finish a control escape at its letter. For example, `'\n\''` contains
  a newline followed by an apostrophe. Octal and hexadecimal escapes require a closing
  backslash. The [reader corpus](docs/reference/iso-conformance-tracker.md#reader-corpus)
  checks 572 input configurations in each mode.
- `memberchk/2` follows SWI-Prolog: it is `member/2` committed to its first answer, an open tail is
  accepted, and a search that runs off the end of an improper list raises `type_error(list, Tail)`.
  It used to fail silently there. `length/2` keeps the result the conformity table lists for the
  standard where SWI-Prolog raises a type error.
- Loading a source is once per consult, also when a file is reached again through its own import
  chain. An `initialization/1` goal calls the predicates of the module that declares it, so a
  program in module form starts. Consulting a file again replaces the dynamic clauses its earlier
  load added, and a `double_quotes` directive governs only its own file, also across the files
  that file loads. A file is one file to the loader however its name is spelled: in another
  letter case on a volume that does not tell them apart, such as a Windows drive or the usual macOS
  volume, or through a directory that is a symbolic link. A build compiles a file that another of
  its sources includes once, whichever the build lists first and however the include spells it. A file the
  process cannot read is a catchable `existence_error`, `permission_error`, or `system_error`, and
  `:- dynamic` on a static or built-in procedure is load diagnostic DPL1005.
- The reader bounds genuine nesting at 512 levels (`DPL0012`) rather than spine length: lists,
  quoted text, goal sequences, disjunctions, if-then-else ladders, and predicate-indicator
  declarations of any length are read, lowered, compiled, and linted iteratively. Terms a program
  builds at run time keep no depth limit as data, and long lists, arguments, conjunction and
  disjunction chains, ladders, runtime-asserted grammar rules, and module-qualified clauses are
  lowered and written without per-link recursion. Control nesting past 512 in a term compiled by
  `asserta/1`, `assertz/1`, or `call/1` raises `resource_error(stack)`, which `catch/3` sees. Very
  large single-clause literals or modules remain subject to JIT stack and compile-time growth in
  the compiled backends, unlike the bytecode machine.
- An enumeration a host abandons without disposing it no longer keeps the engine unusable: the
  call is released when the enumerator is collected.

Beyond the conformance cases, the engine and toolchain are covered by more than 1,400 tests run
through `dotnet test`, plus opt-in integration gates that build and run the C#, F#, and Visual Basic
samples and exercise NativeAOT.

## Implemented

| Area | Status |
|---|---|
| Terms, occurs-check unification, backtracking, cut | Implemented |
| Control constructs, `call/1..8` | Implemented |
| Exceptions, ISO `error/2` terms | Implemented |
| Arithmetic, standard order, `compare/3` | Implemented |
| `findall/3`, `bagof/3`, `setof/3`, `forall/2` | Implemented |
| Database predicates, predicate enumeration, logical update view | Implemented |
| Text, list, sorting, and higher-order library | Implemented |
| `op/3`, `current_op/3`, operator-aware writing | Implemented |
| DCGs, `phrase/2,3` | Grammar rules and ordinary clauses share the expanded predicate in source order. Asserted grammar rules are inspectable and retractable by their expanded heads. Modern applies module qualification to complete grammar bodies in rules and in `phrase/2,3` |
| Repositionable text and binary streams; close options; configurable EOF actions; term, character, code, and byte I/O | Implemented |
| ISO Part 2 interfaces, bodies, visibility, context, reflection, and database operations | Implemented |
| ISO Prolog flags and state-dependent reading/calls | Implemented |
| Character conversion and state-dependent lexical reading | Implemented |
| Opt-in strict ISO predefined-feature boundary | Implemented across source, generated code, runtime meta-call, host binding, SDK, CLI, and NativeAOT |

## ISO family coverage

| Feature | Current state |
|---|---|
| Part 1 core | Partial support; traceability and 762 executable independent cases plus one audit-only declaration |
| Part 2 modules | Partial support with independent checks of imports, meta-arguments, qualified control, clause inspection and updates, plus SWI comparisons of visibility, re-exports and reflection |
| Part 3 grammars | Partial support with independent checks of rule preparation, controls, pushback, steadfastness and errors |

## Non-ISO features absent deliberately

| Feature | Why |
|---|---|
| Constraint solving, tabling, attributed variables | Later roadmap phases; `freeze/2` is supported — see the [SWI compatibility ledger](docs/reference/swi-compatibility.md). |

## Known differences

The [SWI compatibility ledger](docs/reference/swi-compatibility.md#version-dependent-results)
records 16 cases where Modern retains SWI 10.0.2 behavior and SWI 11.0.2 differs.
They cover Unicode column widths and quoting, character and text errors, and diagnostic
messages. The comparison suite checks both engines' expected results separately for these cases.

| Behaviour | DotProlog | Elsewhere |
|---|---|---|
| `\+ 4` | `type_error(callable, 4)` — the inner goal | Same |
| Negative numeric terms and operator atoms | Both modes read `- 1`, `'-'1`, and `- /* c */ 1` as −1, as ISO does. `Modern` accepts a bare operator atom as an operand, as SWI does; `StrictIso` requires `X = (-)` | SWI reads `- 1` as `-(1)` and rejects `'-'1` |
| `writeq(-(1))` | `- (1)`, and `- (1^2)` for `-(1^2)`, as Corrigendum 3 writes them | SWI writes `- 1` and `- 1^2`, which ISO reads as −1 and `(-1)^2` |
| Character model | Both modes use Unicode scalar values: a character outside the Basic Multilingual Plane is one character with one code, and `atom_length/2` counts it as one. UTF-16 remains storage and source-coordinate representation | SWI counts code points |
| Character-code numeric lists | `number_chars/2` and `number_codes/2` reject `0''`; use ISO `0'''` or `0'\'`. ISO `0'\0\` denotes zero | SWI 10.0.2 accepts `0''` and rejects the terminated octal-zero form in numeric lists |
| `clause(user:42, _)` | Both modes report `type_error(callable, user:42)` with the full head (ISO Part 2 §7.3.1.3) | SWI-Prolog 11.0.2 reports `type_error(callable, 42)` |
| `assertz((p :- \+ 4))` | Both modes store the rule. Calling `p` raises `type_error(callable, 4)` | SWI-Prolog 11.0.2 rejects the assertion with `type_error(callable, \+ 4)` |
| Two modules exporting the same name | ISO exports require qualification or import in both modes. With Modern `module/2` the first available alias wins | SWI reports a conflict |
| Clause selection | First-argument indexed in the bytecode VM and direct IL; linear in build-time generated C# | Indexed |
| Arithmetic extensions | Modern includes `integer/1` and `e/0`. Evaluating `inf` or `infinite` raises `evaluation_error(float_overflow)`. Evaluating `nan` raises `evaluation_error(undefined)`. StrictIso rejects these extensions with `type_error(evaluable, Name/Arity)` | Both modes use finite floats |
| Initial `double_quotes` | ISO leaves it implementation defined. Both modes start at `chars`; either may be seeded with another ISO value through the `DotPrologFlags` project property or `dotnet prolog --flag`, and `double_quotes=codes` keeps a program written for code lists unchanged | Scryer, Trealla, ichiban, Flowlog, and Trilog default to `chars`; GNU Prolog and SICStus to `codes`; SWI to its own string type |
| `[]` as text | `[]` is an atom, and `""` is `[]` under `chars`. Where a string predicate reads lists as text, `[]` is empty text, so `string_length('[]', N)` gives 0; where it does not, `[]` is the text `"[]"`; the term parsers read it as the atom and parse the empty list | SWI 7 makes `[]` a distinct constant that is not an atom: empty text where lists are text, `type_error(atom, [])` elsewhere |
| Back-quoted text and `\s` | Modern reads back-quoted text as an atom. StrictIso rejects it. Both reject `\s` | SWI-Prolog 11.0.3 defaults to a code list for back-quoted text and accepts `\s` as a space |
| `double_quotes` scope | An `ensure_loaded/1` dependency starts with the parent's entering value. Included text shares the local value | SWI and Scryer also scope it per file |
| `length/2` on an argument that is no list | `false`, the result the conformity table lists for the standard, also for an improper list such as `[_|2]` | SWI raises `type_error(list, Culprit)` |

## Platforms

Packages target .NET 10 and can be consumed by .NET 10 and .NET 11 projects. CI covers
building with SDK 10 and SDK 11, and packed .NET 11 templates including NativeAOT. Managed tools
and standalone `plc` output retain their .NET 10 runtime requirement. NativeAOT publishing is
exercised on the host platform of whatever machine runs the acceptance test; the packages
themselves are platform-neutral.

Portable source packages can supply explicit `use_module(library(Name))` aliases in Modern mode.
See [the package guide](docs/how-to/manage-packages.md) for restoration and engine compatibility limits.
