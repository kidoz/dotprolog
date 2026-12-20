# ISO conformance tracker

This page lists what the ISO/IEC 13211 documents require of a conforming processor, requirement by
requirement, and records whether DotProlog's ISO-oriented mode (`StrictIso`,
`--mode strict-iso`) meets each one. Every deviation found has a gap ID, so it can be fixed and
closed individually.

The [implementation recheck](#implementation-recheck) records current findings. The original
results came from probing DotProlog at `797eac5` with examples and error cases derived
from the standards. The source interpretations were rechecked against the local publications,
including the final Cor.3 PDF, on 2026-09-28, and every gap was then reproduced again and re-read
against the text in an adversarial review. Where this page disagrees with the
[Part 1 ledger](iso-part1-conformance.md), the
[Parts 2 and 3 ledger](iso-parts2-3-conformance.md), or the
[runtime configuration and implementation characteristics](iso-processor-characteristics.md), this page records the observed
behavior. Terminology and the `/2` classification have been corrected; other differences remain
tracked below.

Requirements are paraphrased. The ISO publications remain authoritative, and clause numbers refer
to them.

## Scope and method

| Document | Reviewed |
|---|---|
| ISO/IEC 13211-1:1995, General core | Clauses 5–9 (Annex A, which is informative, was not used) |
| Technical Corrigendum 1:2007 | Every item |
| Technical Corrigendum 2:2012 | Every item |
| Technical Corrigendum 3:2017 | Every item |
| ISO/IEC 13211-2:2000, Modules | Every normative subclause |
| ISO/IEC TS 13211-3:2025, Definite clause grammar rules | Every normative subclause |

The table records the scope of the source review, not exhaustive executable coverage. Behavioral
evidence comes from goals run in `StrictIso`; documentation and editorial requirements were
reviewed directly. The original probe reports are local review records, not a complete checked-in
suite. Their example and error counts below are historical results unless a reproducible case is
linked. They do not establish that every example or error condition has been tested correctly.

The [repository reader suite](#reader-corpus) provides current, reproducible coverage.
The original reader review ran 365 cases through `read_term/3`; selected cases were also checked as
consulted source text. It recorded 337 automatic matches, 17 deviations, and 11 manually reviewed
cases (7 conforming, 4 deviating): 344 conforming cases and 21 deviations in total. Only the formal
part of `error(Formal, Context)` is compared, because the context is implementation defined.

As an independent check of the original Done rows, all 366 entries of Ulrich Neumerkel's public
[ISO conformity testing table](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/conformity_testing)
were run in `StrictIso`. The original run matched 365 entries. Entry #364,
`writeq(-0.0)`, was subsequently fixed (GAP-67). The table mostly covers reading and writing, so it supports the clause 6
and 7.10.5 rows but says little about modules, streams, or the database.

The [recheck evidence](#recheck-evidence) supplies stable case IDs, required outcomes, observed
results, and a repository probe for the corrected Cor.3 and arithmetic findings. It does not
reconstruct the entire original review corpus.

This tracker focuses on StrictIso. Both modes share the ISO conformance goal.
The [Modern mode tracker](modern-mode-tracker.md) records the default mode's extensions,
corrections and outstanding gaps.

The terms *implementation defined*, *implementation dependent*, *implementation specific*, and
*undefined* have their Part 1 clause 3 meanings. *Extension* is used only in the sense of Part 1
5.5.

## Status values

| Status | Meaning |
|---|---|
| Done | No deviation found in the reviewed cases in `StrictIso`; subject to the coverage limits above. For an implementation defined feature, the choice is also documented |
| Partial | Present, but at least one required example, error case, or documentation item deviates. The notes name the gap |
| Missing | Not provided in `StrictIso` |
| Unverified | Present in the code but not demonstrated by a probe or a specific test |
| Optional | Permitted but not required. The notes say whether DotProlog provides it |

Gap severity:

- **High**: a strictly conforming program loads wrongly, gets wrong solutions, or stops.
- **Medium**: a wrong result or error term in a specified but less common case, or an undocumented
  implementation defined feature.
- **Low**: an edge case, a wrong error term where the text allows more than one reading, or a point
  where the standard's text is ambiguous.

Severity also weighs how often a construct occurs in real programs. A load failure on a rarely
written term, such as GAP-03 or GAP-04, is rated below one that ordinary programs meet.

## Summary

### Current checklist

On 2026-12-15 the review reconciled the 511 [requirement rows](#requirement-checklists)
with the [regression index](#current-regression-index). The register has 101 resolutions,
including 57 released fixes, 43 unreleased fixes and one finding closed by the Cor.3
interpretation (GAP-35). The recheck reopened and fixed GAP-30 for large integer exit statuses.

| Mode | Rows | Done | Extension | Modified | Partial | Missing | Unverified | Optional | N/A |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| StrictIso | 511 | 505 | 0 | 0 | 0 | 0 | 0 | 6 | 0 |
| Modern | 511 | 475 | 28 | 0 | 0 | 0 | 0 | 6 | 2 |

These are classifications of reviewed requirements. One regression can support several
rows. Modern inherits shared statuses with the [listed differences](modern-mode-tracker.md#requirements-that-differ-from-strictiso).
Done covers the reviewed cases only. The original 365 reader cases cannot be replayed in
full. The [latest run](#checklist-verification) records executable coverage separately.

### Original audit

The original counts below are preserved for comparison.

| Area | Requirements | Done | Partial | Missing | Unverified | Optional |
|---|---:|---:|---:|---:|---:|---:|
| Part 1 clause 5, compliance | 21 | 5 | 15 | 0 | 1 | 0 |
| Part 1 clause 6, syntax | 46 | 37 | 9 | 0 | 0 | 0 |
| Part 1 clause 7, concepts and semantics | 109 | 79 | 29 | 0 | 1 | 0 |
| Part 1 clause 8, built-in predicates | 87 | 61 | 25 | 1 | 0 | 0 |
| Part 1 clause 9, evaluable functors | 54 | 32 | 22 | 0 | 0 | 0 |
| Corrigenda 1, 2, and 3 | 70 | 62 | 8 | 0 | 0 | 0 |
| Implementation defined documentation | 32 | 19 | 13 | 0 | 0 | 0 |
| Part 2, modules | 63 | 23 | 36 | 0 | 0 | 4 |
| Part 3, grammar rules | 29 | 19 | 8 | 0 | 0 | 2 |
| **Total** | **511** | **337** | **165** | **1** | **2** | **6** |

The 0.18.0 review marked 71 findings resolved. The [implementation recheck](#implementation-recheck)
reopened GAP-20, GAP-55 and GAP-63 and added GAP-72 through GAP-75. All seven have
[unreleased fixes](#verification-after-fixes). Later module checks reopened GAP-43, GAP-46,
GAP-47, GAP-51, GAP-53, GAP-57, GAP-58, GAP-59 and GAP-61 and supplied regressions for all nine.
The module clause review added GAP-76 through GAP-78. The context-sensitive built-in
review added GAP-79 and GAP-80. The module flag and error review added GAP-81 through
GAP-83. The module reflection review added GAP-84 and GAP-85. The retrieval review added GAP-86
and GAP-87. The database update review added GAP-88 through GAP-90.
The grammar preparation review added GAP-91 through GAP-93. The grammar control
review added GAP-94 for assertions in named modules. The `phrase/2,3` review
added GAP-95 and GAP-96 for expanded error terms. The library name review
added GAP-97 for imports into `user`. The native extension review added GAP-98
for a user-defined `'*->'/2` in a disjunction. The float review added GAP-99
for `atan2/2` with extreme operands and intermediate zero. The writer review added GAP-100
for Unicode names that StrictIso wrote without required quotes. The new reader
suite exposed GAP-101 for a control escape followed by another backslash.

## Gap register

Each row retains its original finding for history. `Fixed in <version>` rows name their regression
in the current regression index and matching checklist rows.

### Syntax and the reader

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-01 | High | 5.5.2, 6.3.4.4 | `StrictIso` predefines five operators that appear in none of the three parts: `op(500, yfx, xor)`, `op(1050, xfy, *->)`, and `op(1150, fx, …)` for `module`, `use_module`, and `meta_predicate`. This changes the meaning of conforming text: `X = xor.` is a syntax error, and `module - 1` reads as `module(-1)`. Cor.2 adds only `div` and prefix `+` to table 7 | Fixed in 0.18.0 |
| GAP-02 | Medium | Cor.2 6.3.4.3 | After <code>op(1100, xfy, '&#124;')</code>, <code>(a&#124;b)</code> reads as `;(a, b)` instead of <code>'&#124;'(a, b)</code>. Priorities 1001 and 1105 are read correctly | Fixed in 0.18.0 |
| GAP-03 | Medium | 6.3.3, 6.3.4.2 | A prefix operator followed, in functional notation, by an atom that is an infix or postfix operator but not also a prefix operator is rejected: `X = - '->'(a, b).` is a syntax error, where ISO reads `X = -('->'(a, b))`. `f(- ;(a, b))`, `- mod(a, b)`, `\+ =(a, b)`, and `- ','(a, b)` are rejected too, and such a term makes a source file fail to load. Prefix-operator atoms (`- '-'(a)`, `- :-(a)`) and the same terms after an infix operator (`a - mod(a, b)`) are read correctly | Fixed in 0.18.0 |
| GAP-04 | Low | 6.3.3 | `{ }(a)` is rejected. `{ }` is the atom `{}`, so ISO reads `'{}'(a)`. `[ ](a)` and `{}(a)` are read correctly | Fixed in 0.18.0 |
| GAP-05 | Low | Cor.1 6.3.7 | With `double_quotes` set to `atom`, `"-"1` reads as `-(1)`. ISO requires a syntax error | Fixed in 0.18.0 |
| GAP-06 | Low | 6.4.8 | An end char at the very end of the input (`a.` with nothing after it) is accepted as an end token. ISO requires layout or `%` after it | Fixed in 0.18.0 |
| GAP-07 | Low | 6.5, 5.4 | Non-ASCII whitespace (U+00A0, U+2003, U+0085) counts as layout and non-ASCII decimal digits count as alphanumeric. Both contradict the documented `StrictIso` character classes | Fixed in 0.18.0 |
| GAP-08 | Low | 7.12.2 f, 8.14.1, 8.16.7, 8.16.8 | Numeric conversions and runtime term input disagreed on `1.0e400`. Version 0.16.0 aligned both on a syntax error. The unreleased version follows [draft items 73 and 74](iso-processor-characteristics.md#float-input-limits) in both modes. Positive overflow raises `representation_error(max_float)` and negative overflow raises `representation_error(min_float)`. The published core leaves the float limits unnamed. | Fixed in 0.16.0, updated in Unreleased |
| GAP-101 | Medium | Part 1 6.4.2.1, 6.4.4, 6.4.6 | StrictIso sometimes consumed a backslash after a control letter. It rejected a valid escaped quote after a newline escape, accepted an unterminated atom and swallowed a separate token after a character code | Fixed (unreleased) |

### Strict mode and extensions

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-09 | High | 5.1 b, 5.1 e, 5.2 | A user definition that shares its indicator with a natively implemented DotProlog extension is never used. A compiled call runs the extension instead, and a meta-call raises `permission_error(access, implementation_specific_feature, PI)`. A definition in another text unit is not seen at all, and the calling file is rejected with DPL1018. Affected names include `between/3`, `succ/2`, `msort/2`, `plus/3`, `print/1`, `writeln/1`, `tab/1`, `assert/1`, `atomic_list_concat/3`, and `is_list/1`. A text that defines and calls `'*->'/2` is rejected with DPL1018, and meta-calling it stops the process. Part 1 does not reserve these names. User definitions do replace library predicates written in Prolog, such as `length/2`, `append/3`, `member/2`, `forall/2`, and `format/2`, but see GAP-66. The characteristics page says user-defined names are unrestricted | Fixed in 0.18.0 |
| GAP-10 | High | 5.1 e, 7.8.3 | Meta-calling a control construct that contains an extension stops the process with exit status 70 instead of raising a catchable error, even when the extension is never reached: `catch(call((fail, msort([b,a], _))), E, true)`. `G =.. ['*->', true, true], catch(call(G), E, true)` stops the same way. A plain `call(msort([b,a], _))` raises a catchable error. The same happens when the extension is inside the goal of `catch/3`, `findall/3`, `bagof/3`, `setof/3`, or `\+`, and for library names such as `length/2`: `catch(call((fail, length(_, _))), E, true)` stops the process too | Fixed in 0.18.0 |
| GAP-11 | High | 5.1 a, 5.2, 7.4.2.1, 7.5.2, 7.7.7 b, 7.11.2.4, 7.12.2 e | A strictly conforming program that uses an extension name as an ordinary, undefined procedure is not treated as one. A clause that calls it (`p :- length([a], _).`) makes the whole file fail to load with DPL1018, so no initialization goal runs. A meta-call raises `permission_error(access, implementation_specific_feature, PI)` whatever the `unknown` flag says, and that permission type is not in 7.12.2 e. `:- dynamic(length/2).` stops the process with a permission error. `assertz(length(a, b))`, `clause(length(_, _), B)`, `abolish(length/2)`, `retract/1`, and `retractall/1` raise permission errors. For such a program these names are undefined procedures: a call must raise `existence_error(procedure, length/2)` or follow `unknown`, `dynamic/1` and `assertz/1` must create a dynamic procedure, `clause/2` and `retract/1` must fail, and `abolish/1` and `retractall/1` must succeed | Fixed in 0.18.0 |
| GAP-12 | Low | 5.1 e, 5.5.5, 7.4.2 | `StrictIso` executes any goal as a directive, for example `:- write(x).`. Directives beyond 7.4.2.1–7.4.2.9 are implementation specific, and the strictly conforming mode must reject them | Fixed in 0.18.0 |
| GAP-13 | Low | 5.1 e, Cor.3 5.5.12, 7.10.4 | `write_term/2,3` accepts the undocumented write option `spacing(next_argument)` in `StrictIso`. Cor.3 5.5.12 allows extra options only as an implementation specific feature, so the strictly conforming mode must reject it with `domain_error(write_option, spacing(next_argument))`. `max_depth/1` and `portray/1` are rejected | Fixed in 0.18.0 |
| GAP-14 | Low | 5.1 e, 5.5.11, 5.4 | Internal `$` names (`'$write'/2`, `'$clause'/3`, `'$op'/4`, and others) are reserved processor helpers but remain reachable in some StrictIso paths: a user definition of `'$write'/2` can replace one, and calling `'$op'/4` can run an internal built-in. The characteristics page now reserves the prefix explicitly; StrictIso must still reject these implementation-specific features consistently | Fixed in 0.18.0 |

### Control, database, and all-solutions

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-15 | High | 7.1.6.3, 8.10.2, 8.10.3 | `bagof/3` and `setof/3` never strip `^`: every `V^Goal` raises `permission_error(access, implementation_specific_feature, (^)/2)`. As a result 3 of 14 `bagof/3` examples and 4 of 24 `setof/3` examples fail. The bundled implementation passes the whole goal to `findall/3`, which calls `^/2` as a predicate. Modern is correct | Fixed in 0.18.0 |
| GAP-16 | Medium | 7.5.2, 7.5.3, 8.8.1, 8.9 | `call/1`, `(',')/2`, `(;)/2`, `(->)/2`, and `(\+)/1` are neither static nor private. `asserta((call(_) :- true))`, `abolish(call/1)`, and `retractall((_;_))` succeed, and `clause(call(_), B)` fails instead of raising `permission_error(access, private_procedure, call/1)`. The other control constructs and built-ins are protected | Fixed in 0.18.0 |
| GAP-17 | Medium | 7.6.2, 8.9.1, 8.9.2 | A clause body that cannot be converted is accepted when the non-callable part is nested: `assertz((foo :- (true, 4)))` succeeds, where ISO requires `type_error(callable, (true, 4))`. `assertz((foo :- 4))` is handled correctly | Fixed in 0.18.0 |
| GAP-18 | Medium | 7.4.2.2, 7.4.2.3, 7.4.3 | A procedure declared only with `discontiguous/1` or `multifile/1` does not exist: calling it raises `existence_error` instead of failing. `dynamic/1` is correct. `current_predicate/1` does not find such a procedure either, and `assertz/1` adds clauses to it instead of raising `permission_error(modify, static_procedure, PI)` | Fixed in 0.18.0 |
| GAP-19 | Low | Cor.2 8.9.5 | `retractall(mammal(_))` on an unknown procedure creates a dynamic `mammal/1`, so a later call fails instead of raising `existence_error`. Neither the Cor.2 description nor its reference definition in NOTE 2 creates a procedure, and Cor.3 leaves 8.9.5 unchanged. `current_predicate(mammal/1)` succeeds afterwards. SWI-Prolog creates the procedure as documented behavior | Fixed in 0.18.0 |
| GAP-20 | Low | 7.1.6.6, 8.8.2.3, Part 2 7.3.2 | A malformed indicator must give `type_error(predicate_indicator, PI)`. A negative arity fails silently in plain text. With a module interface, malformed components get component errors and a valid arity above `max_arity` raises a representation error instead of failing | Fixed (unreleased) |
| GAP-21 | Low | 8.5.3.3 b, d, e | `=..` checks its list only when the term is unbound. <code>foo(a) =.. [foo&#124;bar]</code> fails instead of raising `type_error(list, …)`. `foo(a) =.. [1, a]` and `foo =.. [f(a)]` fail instead of raising `type_error(atom, 1)` and `type_error(atomic, f(a))`. `foo(a) =.. 4` fails instead of raising `type_error(list, 4)` | Fixed in 0.18.0 |
| GAP-66 | High | 5.1 b, 8.10.2, 8.10.3 | A program that defines its own `member/2`, `reverse/2`, or `append/3` changes the results of `bagof/3` and `setof/3`, because the bundled implementation calls those public names. With the common deterministic <code>member(X, [X&#124;_]) :- !.</code>, `findall(K-L, bagof(V, p(K, V), L), R)` loses every group but the first (`[a-[1,3]]` instead of `[a-[1,3], b-[2]]`). Part 1 reserves none of these names, so the program is strictly conforming. Built-in predicates written in Prolog must call only internal helpers | Fixed in 0.18.0 |
| GAP-98 | Medium | Part 1 5.1 b, 7.8.6 | StrictIso rejected a disjunction with a user-defined `'*->'/2` on the left as an extension control. Modern executed its arguments as goals and could discard the following alternative | Fixed (unreleased) |

### Streams and input/output

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-22 | Medium | 7.10.2.3, table 40 | The standard streams report properties that differ from table 40. `user_input` reports `eof_action(eof_code)` where the table has `reset`. `user_output` reports `mode(write)` where the table has `append`, and has no `eof_action(reset)`. Both report `file_name/1` although neither is connected to a file. `tests/conformance/iso_conformance.pl` asserts the `eof_code` value. No output stream reports `eof_action/1`, even one opened with `eof_action(error)` | Fixed in 0.18.0 |
| GAP-23 | Medium | 8.11.8 | `stream_property/2` does not enumerate the set of pairs fixed at call time. If the first argument is bound to a stream that is then closed, re-execution raises `existence_error(stream, S)`: `open(F, read, S), stream_property(S, P), close(S), fail`. A call with a closed stream-term also raises `existence_error` instead of failing, and 8.11.8.3 lists no existence error. With an unbound first argument the enumeration reads the live stream table: a loop that closes every stream works, but streams opened during the enumeration are returned and streams closed during it are skipped | Fixed in 0.18.0 |
| GAP-24 | Low | 8.11.8.3 | `stream_property/2` accepts an alias as its first argument. A non-stream atom raises `existence_error(stream, foo)` instead of `domain_error(stream, foo)`. A malformed property such as `file_name(1)` or `alias(1)` raises `type_error(atom, 1)` instead of `domain_error(stream_property, file_name(1))` | Fixed in 0.18.0 |
| GAP-25 | Medium | 8.12.1.3, 8.12.2.3 | Input bytes that are not valid UTF-8 are returned as U+FFFD instead of raising `representation_error(character)`. The replacement is undocumented. Text input also detects byte-order marks: a file that starts with FF FE is decoded as UTF-16LE, and a UTF-8 byte-order mark is dropped, contrary to the documented UTF-8 mapping | Fixed in 0.18.0 |
| GAP-26 | Low | 8.11.5.3 | Opening a file for `write` or `append` in a missing directory raises `existence_error(source_sink, F)`. The note in 8.11.5.3 gives `permission_error(open, source_sink, F)` | Fixed in 0.18.0 |
| GAP-27 | Low | 8.11.5.3 m | `reposition(true)` is accepted for a binary pipe that cannot be repositioned, and `stream_property(S, position(_))` then fails. Without the option, such a pipe also reports `reposition(true)` | Fixed in 0.18.0 |
| GAP-28 | Low | 8.11.8.3, 8.11.8.5 | `at_end_of_stream(user_output)` raises `permission_error(input, stream, user_output)`, an error 8.11.8.3 does not list | Fixed in 0.18.0 |
| GAP-29 | Low | 8.16.6.3 c, d | When the character is bound, `char_code(a, 1.0)`, `char_code(a, foo)`, and `char_code(a, -1)` fail. ISO requires the type error or representation error | Fixed in 0.18.0 |
| GAP-30 | Low | 8.17.4 | `halt/1` raises `type_error(integer, N)` for integers outside the tagged range. How the argument maps to the exit status (truncated to 32 bits, then modulo 256) is undocumented | Reopened and fixed (unreleased) |
| GAP-100 | Medium | Part 1 6.4.2, 7.10.5 d, 8.14.2 | StrictIso wrote some atoms, functors and operators bare even though its own reader required quotes. For example, `writeq('😀')` emitted a bare emoji and `read/1` rejected it. Quoted output now follows the active mode's character classes. Both modes still count Unicode code points | Fixed (unreleased) |

### Flags

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-31 | Low | 7.11.1, 8.17.1.3, Part 2 6.9.1 | Setting a fixed flag to one of its other permitted values raises a domain error instead of `permission_error(modify, flag, F)`: `set_prolog_flag(bounded, true)`, `set_prolog_flag(integer_rounding_function, down)`, and `set_prolog_flag(colon_sets_calling_context, false)` | Fixed in 0.18.0 |

### Arithmetic

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-32 | Medium | 9.1.4 | `0.0/0`, `0/0.0`, and `0.0/0.0` raise `evaluation_error(undefined)`. Float division by zero is `zero_divisor`. `0/0` and `1/0.0` are correct | Fixed in 0.18.0 |
| GAP-33 | Medium | 9.3.1.3, Cor.2 9.3.10.3 d | `0^(-1)`, `0.0^(-1)`, and `0 ** -1` raise `zero_divisor`. ISO requires `undefined`. Cor.3's new error e excludes a zero base, so error d still applies | Fixed in 0.18.0 |
| GAP-34 | Medium | 9.3.6 | `log(0)` and `log(0.0)` raise `zero_divisor`. ISO requires `undefined`, and `log(0.0)` is one of the standard's examples | Fixed in 0.18.0 |
| GAP-35 | — | Cor.3 9.3.10 | `2^(-1)` raises `type_error(float, 2)`. Cor.2 required `evaluation_error(undefined)`, but Cor.3 replaces error e and the example: a negative integer exponent with a base other than 1, 0, or −1 is `type_error(float, VX)`. DotProlog conforms, and `(-1)^(-2)` gives `1` as required | Closed: conforms to Cor.3 |
| GAP-36 | Medium | 9.3.1.3, 9.3.5.3, Cor.2 9.3.10.3 g | Float underflow is never signaled. The 9.3 functions whose error lists include underflow return `0.0` for a nonzero result too small to represent: `exp(-1000)` and `exp(-(10^400))` (9.3.5.3 d); `10.0 ** -400`, `10 ** -400`, `0.5 ** (10^400)`, and `(10^400) ** -1` (9.3.1.3 f); `2.0^(-10000)` and `0.5^(10^400)` (Cor.2 9.3.10.3 g). These require `evaluation_error(underflow)`. For the basic operations (9.1.4, 9.1.5), 9.1.4.2 lets the processor return the rounded value instead (`1.0e-300*1.0e-300` gives `0.0`), but that implementation defined choice is undocumented (GAP-64) | Fixed in 0.18.0 |
| GAP-37 | Medium | 8.7.1, 9.1.5, 9.1.6 | Integer-to-float conversion overflow is not detected in mixed-mode arithmetic or comparisons. An integer outside the float range is widened to ±∞, and the result is computed from that value: `1/(10^400)`, `2/(10^400)`, and `1.0/(10^400)` give `0.0`; `0.0*(10^400)` and `(10^400)/(10^400)` raise `evaluation_error(undefined)`; `(10^400)/0.0` raises `zero_divisor`. Every mixed comparison answers as if the integer were infinite: `10^400 =:= 1.0` fails and `1.0 < 10^400` succeeds. 9.1.5 and the 8.7.1 axioms require `evaluation_error(float_overflow)` in each case, and `float(10^400)`, `1.0+10^400`, and `(10^400)/2` already raise it. The rule covers only the 9.1 operations and the 8.7.1 comparisons. The 9.3 functions have no conversion step: `atan(10^400)` correctly gives π/2, `exp(-(10^400))` is an underflow case (GAP-36), and the errors that other 9.3 functions raise for such integers are GAP-68. The characteristics page's statement that conversion overflow always raises `float_overflow` is inaccurate. See [recheck evidence](#recheck-evidence) | Fixed in 0.18.0 |
| GAP-38 | Medium | 8.7.1, 9.1.4.1, 9.1.6 | Integers outside the tagged range (magnitude 2^59 or more) are converted to float by truncation, while smaller integers round to nearest. As a result `float(2*(2^58+33))` differs from `2.0*float(2^58+33)`, and `2^59+96 =:= 2.0^59` succeeds. The rounding function must be one function, and it must be sign-symmetric and scale-invariant | Fixed in 0.18.0 |
| GAP-39 | Medium | 9.1.6.1 | `round/1` computes the floating-point value `floor(X + 0.5)`. So `round(0.49999999999999994)` gives `1` (ISO: `0`), and `round(4503599627370497.0)` gives `4503599627370498` | Fixed in 0.18.0 |
| GAP-67 | Medium | 7.1.3, 7.10.5 c | `writeq(-0.0)` writes `-0.0`, where ISO writes `0.0`: the float set of 7.1.3 has one zero, and a `-` is written only before a negative value (entry #364 of the conformity table). Floats are interned by value with `0.0` and `-0.0` sharing one entry, so the sign of every later zero depends on which was created first: after `X is -1.0*0`, `Y is 1.0*0, writeq(Y)` writes `-0.0` | Fixed in 0.18.0 |
| GAP-68 | Medium | 9.3.1, 9.3.2, 9.3.3, 9.3.6, 9.3.7, Cor.2 9.3.10, Cor.2 9.3.14 | 9.3 functions of an integer outside the float range raise spurious errors or return wrong values, because the integer is widened to ±∞. `sin(10^400)`, `cos(10^400)`, and `tan(10^400)` raise `evaluation_error(undefined)`, although their error lists allow no error. `sqrt(10^400)`, `log(10^400)`, and `(10^400)**0.5` raise `float_overflow`, although the results (about `1.0e200`, `921.03`, `1.0e200`) are representable. `(-1)**(10^400+1)` and `(-1.0)^(10^400+1)` give `1.0`; the required value is `-1.0`. `atan(10^400)` and `exp(10^400)` are correct | Fixed in 0.18.0 |
| GAP-99 | Medium | Part 1 7.1.3, Cor.2 9.3.13 | In both modes `atan2(10^400, 2 * 10^400)` lost the ratio when both arguments overflowed binary64. It returned π/4 instead of approximately 0.463648. Also, `atan2(-1.0 * 0, -1)` returned −π while binding the first argument to a variable before the call gave π | Fixed (unreleased) |

### Modules (Part 2)

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-40 | High | 6.2.4.2, 6.2.6 | Module text cannot define or export names that DotProlog provides as non-ISO predicates, whether written in Prolog (`length/2`, `reverse/2`) or native (`between/3`, `msort/2`, `writeln/1`). The standard's own 6.2.6.1 `utilities` example is rejected with DPL1019 and DPL1018. User text can redefine the names written in Prolog; for the native ones see GAP-09. The same classification rejects grammar rules (GAP-69) | Fixed in 0.18.0 |
| GAP-41 | High | 4.4.2, 6.2.2, 6.3.1, 6.6.3.1 d, 6.6.4 b, 7.3.2.1 | Exported procedures are visible from `user` without an import. If module `m` exports `e/1`, then `e(X)` in user text succeeds, `current_predicate(e/1)` succeeds, and `predicate_property(e(_), defined_in(D))` gives `D = user`. It changes the meaning of conforming text and stays active in `StrictIso`; the characteristics page now documents it as this gap rather than as an extension | Fixed in 0.18.0 |
| GAP-42 | High | 4.4.2, 6.3, 7.3.2, Part 1 7.7.7 b | Module procedures share a name space with user atoms of the form `'M:Name'`. A user clause for `'m:h'/1` and module `m`'s `h/1` replace each other, and `current_predicate/1` in `user` lists internal names such as `'m:e'/1`. User atoms that contain `:` are split into a module and a name even in text without modules: `predicate_property('a:b'(_), P)` raises `existence_error(module, a)`, an asserted `'foo:bar'/1` reports `defined_in(foo)`, and an undefined `'foo:bar'(1)` raises `existence_error(procedure, foo:bar/1)` | Fixed in 0.18.0 |
| GAP-43 | High | 6.6.3, 6.6.4 | At run time, a qualified goal `M:G` does not search `M`'s visible database. If `c` imports `q/1` from `m2`, `c:q(X)` returns the `q/1` of a different module, `m1`. `k:a1` succeeds although `k` imports nothing. Calls written literally in body text are resolved correctly, but goals known only at run time are not, including `call(G)` inside the importing module's own body. When `user` defines the same name, `c:q(X)` runs `user`'s `q/1`. A later recheck found that host queries could miss explicit imports in `user` or select a competing Modern alias. Earlier bodies also missed imports added by later bodies | Reopened and fixed (unreleased) |
| GAP-44 | High | 6.2, 6.5.2.2 b 3, 6.7.1 | `M:call(G)` raises `existence_error(procedure, M:call/1)` | Fixed in 0.18.0 |
| GAP-45 | High | 6.4, 6.4.3, 6.6.7 | Qualified built-in metapredicates run their goal in `user`, whatever the calling context: `c:once(G)`, `c:findall(T, G, L)`, `c:bagof/3`, `c:setof/3`, and `c:catch/3` (goal and recovery) look `G` up in `user` instead of `c`, including when they are called from another module's body. Qualified control constructs and context-sensitive built-ins are correct | Fixed in 0.18.0 |
| GAP-46 | High | 6.4.3, 6.4.4.1 | The meta-arguments of user metapredicates are not passed as `M:X`. They arrive as internal atoms such as `'s:sp'(X)`, or unqualified. A later recheck found a second qualifier on forwarded goals and missing qualification in direct queries of `user` metapredicates | Reopened and fixed (unreleased) |
| GAP-47 | High | 6.5.2, 7.4.1.4 | An asserted clause body loses the asserting context. In the standard's 7.4.1.4 example b, the stored clause is `horns(X) :- moose(X)`, and calling it raises `existence_error(procedure, animals:moose/1)` | Reopened and fixed (unreleased) |
| GAP-48 | Medium | 6.4.1, 7.3, 7.4 | From `user`, database built-ins whose qualified argument is only known at run time raise errors about `(:)/2`. For example, `G = clause(m:s(X), B), call(G)` raises `permission_error(access, private_procedure, (:)/2)`, and `G = abolish(m:foo/a), call(G)` raises `type_error(predicate_indicator, m:foo/a)`. The same goals written literally work, even inside `findall/3` or `call/1` | Fixed in 0.18.0 |
| GAP-49 | Medium | 6.2.2, 7.3.1.3 g, 7.4.1.3 g–7.4.4.3 k | Modifying an imported procedure through a `DM:` qualification is not rejected. `asserta(imp:e(zed))` creates a local `imp:e/1` that shadows the import, `abolish(imp:f/0)` succeeds, and `retract(imp:e(orig))` fails silently. ISO requires `permission_error(modify, implicit, PI)`. `clause(imp:e(X), B)` fails instead of raising `permission_error(access, implicit, e/1)`. For `retract/1`, error g takes precedence over the conflicting 7.4.3.4 example | Fixed in 0.18.0 |
| GAP-50 | Medium | 6.1.1.3, 7.4.1.1 | `asserta(m:(dm:h :- B))` stores a `(:-)/2` fact in `m`, instead of adding the clause `h :- B` to `dm` | Fixed in 0.18.0 |
| GAP-51 | Low | Part 1 7.4.2.4, 5.2.1, 6.2.5.4 | An `op/3` directive in a module body affects how the body is read, which conforms, but not the module's operator table at run time: `a:current_op(P, T, ~~>)` fails, and `writeq/1` ignores the operator. Part 1 7.4.2.4 makes the run-time effect implementation defined, and the characteristics page says directive operators affect later run-time reading. Interface and user-text `op/3` follow that choice; module bodies do not. A later check found that StrictIso rejected body reader directives and later consultations could lose flags and character conversions | Reopened and fixed (unreleased) |
| GAP-52 | Low | 7.3.1.3 a, c, 7.4.1.3 a, 7.4.3.3 a | In a module context, a variable head raises `type_error(callable, _)` instead of `instantiation_error`. Examples: `clause(_, true)`, `asserta((_ :- true))` | Fixed in 0.18.0 |
| GAP-53 | Medium | 7.3.1.3 f, 7.4.1.3 f, 7.4.2.3 f, 7.4.3.3 f, 7.4.4.3 j | In a module context, built-ins and control constructs are treated as undefined user procedures. `clause(atom_length(_, _), B)` fails instead of raising `permission_error(access, private_procedure, atom_length/2)`, and `asserta(atom_length(a, 1))`, `retract/1`, and `abolish(atom_length/2)` succeed instead of raising `permission_error(modify, static_procedure, atom_length/2)`. The asserted clause creates a module-local `atom_length/2` that shadows the built-in in that module | Reopened and fixed (unreleased) |
| GAP-54 | Low | 7.4.1.3 f–7.4.4.3 j | Culprits in permission errors are internal names: `permission_error(modify, static_procedure, 'mammals:legs'/1)` instead of `legs/1` | Fixed in 0.18.0 |
| GAP-55 | Low | Part 2 6.8 and 7.2.2, Part 1 7.5.2–3 | With an unrelated module interface, a dynamic procedure in `user` reports `private`. The built-in `var/1` and the control construct `true/0` report `public`. These properties are reversed | Fixed (unreleased) |
| GAP-56 | Low | 6.8 | `exported` is reported for a procedure that the module only imports | Fixed in 0.18.0 |
| GAP-57 | Low | 6.4.1, 6.8 | The built-in metapredicates, such as `findall/3`, `clause/2`, `asserta/1`, `once/1`, `\+/1`, `bagof/3`, and `setof/3`, have no `metapredicate(MI)` property | Reopened and fixed (unreleased) |
| GAP-58 | Low | 6.2.4.2, 6.2.4.5 | Exporting an imported procedure is accepted without a diagnostic. The standard's own 7.2 example text does the same. Exporting a procedure that no body defines is also accepted silently. The recheck found both omissions for implicit exports through `metapredicate/1`. An import or reexport could also supply a direct export when the interface was loaded alone | Reopened and fixed (unreleased) |
| GAP-59 | Low | 6.7.1.1 f, 6.7.1.3 b, d | `call(m:3)` raises `type_error(callable, 3)` instead of `type_error(callable, m:3)`. `call(m:(write(x), 3))` writes `x` before raising `type_error(callable, 3)`: 6.7.1.1 f converts the whole goal first, so the error must be `type_error(callable, m:(write(x), 3))` with no output. `call(m:X:foo)` raises `instantiation_error`, which conforms to 6.7.1.3 b and matches the parallel examples in 7.2.2.4, 7.3.1.4, and 7.4.4.4; the 6.7.1.4 example, which gives a type error, is inconsistent with them. A later check found the same premature output for `call(m:(write(x), n:3))` | Reopened and fixed (unreleased) |
| GAP-60 | Low | 6.6.4 | An undefined procedure called from `user` raises the unqualified Part 1 form, `existence_error(procedure, foo/0)`, while Part 2 gives `user:foo/0`. The two parts conflict, so record the choice | Fixed in 0.18.0 |
| GAP-61 | Low | 6.5.2.1–6.5.2.3, 6.5.3 | Stored clause bodies are not simplified as 6.5.2.1–6.5.2.3 require: `n:(X -> throw(B))` is kept instead of `(call(n:X) -> throw(B))`, and a redundant qualification by the defining module is kept (`asserta((m:h :- m:q))` stores `m:q`, where ISO stores `q`). 6.5.2.4 permits additional conversions only, so documentation does not resolve this | Reopened and fixed (unreleased) |
| GAP-70 | Low | Part 1 7.8.3.3 | In a file that also contains Part 2 module text, the culprit of a meta-call error shows internal names: `catch(call((write(side_effect), 3)), E, true)` in `user` gives `type_error(callable, ('$write'(user, side_effect), 3))`. Without module text in the file, the culprit is the goal as given | Fixed in 0.18.0 |
| GAP-97 | Medium | Part 2 6.2.5.2, 6.2.5.3 | In both modes, the loader counted bundled Prolog extensions as local definitions in `user`. This blocked imports of procedures such as `reverse/2` even when StrictIso had removed the library entry point | Fixed (unreleased) |

### Grammar rules (Part 3)

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-62 | Low | 7.13.3, 7.4.2, Part 2 6.2.4.2 | A negative non-terminal arity is accepted whenever `N + 2 >= 0`: `dynamic(foo//(-1))` makes `foo/1` dynamic, `multifile(bar//(-2))` affects `bar/0`, and the Part 2 `export(h//(-1))` exports `h/1`. `foo/(-1)` and `foo//(-3)` are rejected | Fixed in 0.18.0 |
| GAP-63 | Low | 8.18.1.3 g, 8.18.1.5 | `phrase([a], foo)` raises `type_error(list, foo)` while `phrase([a], foo, [])` fails. The input check is optional, but the definition of the two-argument form delegates to the three-argument form. The selected check should agree | Fixed (unreleased) |
| GAP-69 | Medium | 7.4.4, 7.13.4 | In `StrictIso`, grammar rules whose `NT/(N+2)` is a non-ISO DotProlog predicate are rejected with DPL1007: `member --> [a].`, `succ --> [a].`, `between(X) --> [X].`. 7.4.4 forbids only built-in predicates and control constructs, and in the strictly conforming mode these names are neither. The equivalent plain clause `member(_, x).` is accepted | Fixed in 0.18.0 |
| GAP-71 | Low | 5.5.13, 7.13.5, 8.18.1.1 | `phrase(m:b, [x])` treats `m:b` as a module-qualified non-terminal and succeeds, while the rule `a --> m:b.` expands `m:b` as the non-terminal `(:)//2`, so `phrase(a, [x])` raises `existence_error(procedure, (:)/4)`. The two paths must agree; the TS defines no `:` grammar control, so the rule translation is the literal reading. Contestable, because the TS cites Part 2 | Fixed in 0.18.0 |
| GAP-91 | Medium | Part 3 7.4.2, 7.13.3 | A declaration could treat an improper tail as an additional indicator or install valid entries from a malformed selection | Fixed (unreleased) |
| GAP-92 | High | Part 3 5.5.13, 7.4.4 | Rules could expand to control constructs. The module prepass rejected literal colon heads in StrictIso and could reserve names for rules that failed translation | Fixed (unreleased) |
| GAP-93 | Medium | Part 3 7.5.1, runtime extension | An asserted grammar rule could execute under the expanded name while its stored term still used `-->/2`. Module qualification could also prevent expansion | Fixed (unreleased) |
| GAP-94 | High | Part 2 7.4.1–7.4.2, Part 3 7.14.7, 7.14.9, 7.14.11 | StrictIso rejected asserted module clauses that called public module-sensitive predicates. The compiler treated generated helper calls as explicit private calls. This affected ordinary clauses and the grammar assertion extension | Fixed (unreleased) |
| GAP-95 | Medium | Part 3 8.18.1.3 e | The culprit for an invalid expanded goal included implicit module qualifiers. Even an unrelated module interface changed the error term in `user` | Fixed (unreleased) |
| GAP-96 | Low | Part 3 7.13.5, 7.14.11, 8.18.1.3 e | Runtime grammar negation reversed the input and remainder in its unification. The reversal was visible in the error term when another part of the expanded goal was invalid | Fixed (unreleased) |

### Additional findings from the implementation recheck

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-72 | High | Part 1 7.1.6.3 as corrected by Cor.3, 8.10.2.3 a, 8.10.3.3 a | An unbound goal after an existential qualifier must raise `instantiation_error`. Both `bagof(X,_^_,_)` and `setof(X,_^_,_)` exceeded the probe timeout | Fixed (unreleased) |
| GAP-73 | High | Part 1 8.8.2.1, Part 2 7.3.2.1 | A `current_predicate/1` enumeration must exhaust the initial matching set once. Adding an arity after the first answer can introduce the new arity and duplicate answers on retry | Fixed (unreleased) |
| GAP-74 | High | Part 2 4.4, Part 3 7.13.5, 7.14.2, 8.18.1 | Preparing an unrelated empty module interface breaks calls in `user`. In StrictIso, both `phrase([a],[a])` and `phrase(token,[a],[])` with `token --> [a].` raise `existence_error(procedure,(:)/4)` instead of succeeding | Fixed (unreleased) |
| GAP-75 | Medium | Part 3 7.13.5, 7.14.11 | Runtime grammar negation validates a partial terminal tail before the preceding goal can bind it or fail. The nested `phrase/3` belongs inside negation | Fixed (unreleased) |
| GAP-76 | High | Part 2 6.2.6, 6.3, 7.3.1 | Calls to a discontiguous procedure kept only the last body, while `clause/2` returned every clause. After a static replacement, inspection still included the old clauses | Fixed (unreleased) |
| GAP-77 | High | Part 1 7.4.2.2, Part 2 6.2.6, 6.3.1 | Extending an installed multifile procedure lost the generated clauses and their cuts. Reloading a contributing source file duplicated static clauses or left stale answers when the file dropped its last clause | Fixed (unreleased) |
| GAP-78 | Medium | Part 1 7.4.2.1–7.4.2.3, Part 2 6.2.6, 6.3 | A module could declare a built-in or control construct as a local procedure. A diagnosed clause head could still enter the visible database | Fixed (unreleased) |
| GAP-79 | High | Part 2 6.4.2 | Plain calls and explicit `user:` calls could see different operators, character conversions and flags. This also affected term input and output | Fixed (unreleased) |
| GAP-80 | Medium | Part 2 6.4.2 | Generated C# and direct IL installed module readers without the language mode's lexical settings. Modern digit separators could fail and StrictIso could accept rational literals | Fixed (unreleased) |
| GAP-81 | Medium | Part 2 6.1.1.3, 7.2.2.3 | `predicate_property/2` raised a callable type error when a qualified prototype ended in a variable | Fixed (unreleased) |
| GAP-82 | Medium | Part 2 6.8, 6.10.1, 7.2.2.3 | Invalid module names and malformed mode templates inside property patterns failed silently | Fixed (unreleased) |
| GAP-83 | Medium | Part 2 6.1.1.4, 6.2.4.5, 6.9.1 | A rejected `metapredicate/1` selection could publish the argument modes and exports of its valid entries | Fixed (unreleased) |
| GAP-84 | Medium | Part 2 7.2.1 | `current_module/1` could return a module whose interface was loaded after enumeration began | Fixed (unreleased) |
| GAP-85 | Medium | Part 2 7.2.2 | `predicate_property/2` recomputed properties on backtracking. Abolition could remove remaining answers and a later import could add a supplier | Fixed (unreleased) |
| GAP-86 | High | Part 2 6.3, 7.3.1, 7.3.2 | A user atom matching a compiled module key could merge two procedures. Calls and `clause/2` could reach the other procedure and `current_predicate/1` could omit the user indicator | Fixed (unreleased) |
| GAP-87 | Medium | Part 2 7.3.1.3 d, e | `clause(M:42, _)` reported only `42` as the culprit, dropping the qualification from the invalid head | Fixed (unreleased) |
| GAP-88 | Medium | Part 2 7.4.1.3 d, 7.4.2.3 d | Assertions dropped the qualifiers of an invalid rule head from the callable type error | Fixed (unreleased) |
| GAP-89 | Medium | Part 1 7.6.2, 8.9.1–3, Part 2 6.5.2, 7.4.1–3 | Clause conversion rewrote the argument of `\+/1`, broke matching against the original body and rejected a numeric argument before execution | Fixed (unreleased) |
| GAP-90 | High | Part 2 6.3, 7.4.1, 7.4.2 | A failed runtime compilation could leave a local definition in the module catalog and prevent a later import | Fixed (unreleased) |

### Documentation

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| GAP-64 | Medium | Part 1 5.4, Part 2 4.1 d, Part 3 5.1 | These implementation defined features are not documented on the characteristics page: the collating integers of the control escapes (`\a` 7, `\b` 8, `\f` 12, `\n` 10, `\r` 13, `\t` 9, `\v` 11), and FF, VT, and CR as layout; the float rounding function, approximate addition, and underflow of arithmetic results (9.1.4.1–9.1.4.3); negative shift counts (`16 >> -2` gives 64 and `16 << -2` gives 4); position terms at and past end of stream (7.10.2.9); the effect of directives that add or remove clauses while text is prepared (7.4.3); invalid semicontexts, <code>'&#124;'</code> inside if-then-else, and whether `(\+)//1` and `(->)//2` are provided (Part 3 7.13.1, 7.14.6, 7.14.11, 7.14.12). Also GAP-14, GAP-25, and GAP-30 | Fixed in 0.18.0 |
| GAP-65 | Medium | Part 1 clause 3, 5.4 | Issue #13 terminology and arithmetic classification corrected: the characteristics reference and ledgers distinguish configuration, implementation-defined behavior, extensions, and required behavior. COMPATIBILITY.md and the SWI ledger identify float `/` on two integers as required by 9.1.1 and 9.1.5 (`1/1` is `1.0`). Evidence labels now distinguish documentation from tests. Broader conformance claims still need reconciliation with the behavioral gaps in this tracker | Fixed in 0.18.0 |

## Current regression index

The original resolutions cite the focused suites or documentation listed here. This index
separates their evidence from the historical gap descriptions above.

| Gap IDs | Current evidence |
|---|---|
| GAP-01 to GAP-07 | `TermReaderTests` and `LexerTests`, in both modes where applicable |
| GAP-08 | `NumberCharsConformityTests`, `FloatRepresentationTests`, `AtomicTermProcessingTests`, `NumberReaderParityTests` |
| GAP-101 | `IsoReaderCorpusTests` checks all seven control letters. `LexerTests` checks token boundaries, `NumberReaderParityTests` checks numeric conversion and `iso_reader_escapes.pl` exercises generated and consulted code |
| GAP-09 to GAP-11 | `NativePredicateShadowingTests` and `StrictIsoTests`: same/later-unit replacement, undefined names, dynamic declarations, assertions, grammar heads, and catchable control compilation |
| GAP-12, GAP-13 | `StrictIsoTests`: implementation-specific directives and write options |
| GAP-14 | `StrictIsoTests`: source, runtime meta-call, and database rejection of reserved `$` predicates |
| GAP-15, GAP-66 | `BagofTests`: existential goals and replacement of public list/all-solutions predicates |
| GAP-16, GAP-17 | `DynamicPredicateTests` |
| GAP-18 | `SourceDirectiveTests.DeclarationOnlyStaticProceduresExistButFail` |
| GAP-19 | `DynamicPredicateTests` and `PredicateInformationTests` |
| GAP-20, GAP-73 | `PredicateInformationTests`, ISO fixture 8.8.2 and `IsoRecheckTests` cover malformed indicators, large arities and stable enumeration across updates |
| GAP-55 | `IsoRecheckTests.InspectionAndExportAreIndependent` covers dynamic user procedures, built-ins and control constructs |
| GAP-72 | `IsoRecheckTests` covers unbound and callable quantified goals. The independent suite executes `iso_bagof_3_09`, `iso_bagof_3_13` and `iso_setof_3_11` |
| GAP-21 | `TermBuiltinTests.UnivReportsIsoListAndHeadErrors` |
| GAP-22 to GAP-24 | `StreamPropertyTests` |
| GAP-25 | `StreamTests`: malformed UTF-8 and byte-order-mark handling |
| GAP-26 | `StreamOpenErrorTests` |
| GAP-27 | `BinaryStreamTests`: FIFO reposition properties and explicit `reposition(true)` rejection |
| GAP-28 | `StreamTests.AtEndOfStreamFailsForAnOutputStream` |
| GAP-29 | `AtomicTermProcessingTests` |
| GAP-30 | `ExecutionTests.HaltUsesTheLowSigned32BitsOfAnyInteger` and `HaltRejectsInvalidExitStatus`, the StrictIso NativeAOT smoke test and the exit-status mapping in the characteristics reference |
| GAP-60, GAP-64 | Runtime configuration and implementation characteristics reference |
| GAP-31 | `PrologFlagTests` |
| GAP-32 to GAP-39, GAP-67, GAP-68 | `ArithmeticTests` in both modes |
| GAP-76 | `iso_module_clauses.pl` checks clause order and visibility on consulted bytecode, generated C# and direct IL. `IsoModuleClausesKeepActiveEnumerationAcrossReplacement` checks old and new inspections |
| GAP-77 | `IsoModuleClausesExtendInstalledMultifileProcedures` exercises both compiled backends and consultation. `IsoModuleClausesReplaceTheSameFileAndKeepOtherContributions` checks source identity. [Grammar reconsultation](iso-parts2-3-conformance.md#reconsulting-grammar-rules) checks removal, active calls and re-exports |
| GAP-78 | `IsoModuleClausesRejectPredefinedDeclarationsWithoutShadowingThem` checks diagnostics and the catalog in both modes |
| GAP-79 | `IsoModuleContextSharesUserStateAcrossQualification` checks both directions with and without a user interface. `IsoModuleContextKeepsUserStateDuringNamedPreparation` checks Modern directives |
| GAP-80 | `iso_module_context.pl` and `IsoModuleContextFollowsTheCallingModule` exercise consulted, generated C# and direct IL readers in both modes. The published StrictIso test checks the generated reader |
| GAP-81, GAP-82 | `iso_module_errors.pl` checks nested qualifiers, the complete property culprit, valid partial templates and ordinary failure for mismatches |
| GAP-83 | `IsoModuleMetaRejectsTheWholeInvalidDeclaration` checks both list and sequence forms, diagnostic locations and preservation of earlier declarations |
| GAP-84 | `IsoModuleReflectionKeepsTheInterfacesPresentAtEntry` loads another interface between answers and repeats the query in both modes |
| GAP-85 | `iso_module_visibility.pl` checks filtered and complete property lists across abolition. `IsoModuleReflectionKeepsPlainPropertiesAcrossAbolition` and `IsoModuleReflectionExcludesLaterImportPathsUntilTheNextCall` check plain and qualified host queries |
| GAP-86 | `iso_module_retrieval.pl` checks distinct zero- and one-argument names, updates, enumeration and clause access. `IsoModuleRetrievalAgreesWithCallsAndHostBindings` checks plain queries, constructed goals and host calls |
| GAP-87 | `iso_module_retrieval.pl` checks direct and constructed goals, nested qualification, unbound heads, invalid bodies and implicit access errors |
| GAP-88 | `iso_module_errors.pl` distinguishes qualification of the rule, the asserted head and the head used for a retraction search |
| GAP-89 | `AssertedNegationRetainsItsArgumentUntilExecution` and `iso_module_updates.pl` check variable sharing, cross-module qualification, retraction, earlier failure and delayed errors |
| GAP-90 | `IsoDatabaseUpdatesLeaveTheNameFreeAfterCompilationFails` imports the same indicator after a nesting error. `iso_module_updates.pl` checks a recursive first clause |
| GAP-91 | `GrammarPreparationRejectsInvalidDeclarationsAsAWhole` checks diagnostic positions, improper lists, protected procedures, mixed selections and arities 253 and 254 |
| GAP-92 | `GrammarPreparationRejectsControlsBeforePublishingNames` and `GrammarPreparationUsesTheSelectedControlSet` check both modes, expanded controls, oversized heads and import after a rejected rule |
| GAP-93 | `GrammarPreparationStoresTheExpandedAssertion` checks shared variables. `iso_grammar_preparation.pl` checks source order, imports, assertions at both ends, retrieval and removal. [Dynamic grammar updates](iso-parts2-3-conformance.md#dynamic-grammar-updates) check active and fresh calls across re-exports |
| GAP-94 | `GrammarPreparationKeepsPublicGoalsInAssertedModuleClauses` checks call, inspection and retraction. `GrammarPreparationRejectsExplicitPrivateCallsInStrictAssertions` checks the reserved-name boundary. `iso_grammar_preparation.pl` exercises variable bodies, nested grammars, braced goals and negation |
| GAP-95 | `PhraseDistinguishesFailedExpansionFromAnInvalidExpandedGoal` checks the same goal with and without a module interface. `iso_grammar_preparation.pl` checks a named module, including prevention of side effects |
| GAP-96 | `PhraseReportsTheLogicalExpansionBeforeModuleLookup` checks the direction of unification, shared variables, fresh remainder and explicit qualification |
| GAP-97 | `LibraryNamesRespectLocalDefinitionsAndImports` checks a selective import into `user`, an import of all exports in a named module, calls and predicate ownership in both modes across bytecode, generated C# and direct IL |
| GAP-98 | `UserSoftCutLeavesDisjunctionAlternativesIntact` checks direct and constructed disjunctions with two user answers and a final alternative in both modes |
| GAP-99 | `ArithmeticTests.Atan2PreservesScaleAndQuadrantInBothModes` covers large integers, mixed operands, axes and expressions that round to zero. `RationalTests` also covers tiny and huge exact fractions in Modern |
| GAP-100 | `TermWritingTests` checks the text and stream round trip of Unicode atoms, functors and declared operators in both modes. The StrictIso generated C# acceptance test combines `quoted(true)` with `variable_names/1` |
| GAP-40, GAP-69 | `StrictIsoTests`: standard module exports and grammar rules using extension names |
| GAP-41 | `StrictIsoTests` and `GeneratedFacadeTests`: no Prolog-visible alias, with explicit host export binding |
| GAP-42, GAP-52, GAP-54, GAP-58, GAP-59, GAP-70 | `ModuleTests`: disjoint procedure keys, source error culprits, export validation, and side-effect-free qualified-call validation |
| GAP-44, GAP-45, GAP-59 | `iso_module_controls.pl` exercises qualified control and exception paths on consulted bytecode, generated C# and direct IL. `IsoModuleControlsValidateNestedGoalsBeforeAnyEffects` checks the culprit and output |
| GAP-47, GAP-61 | `AssertedRuleBodyContextFollowsTheClauseQualifier` runs the same fixture in both modes on consulted bytecode, generated C# and direct IL. Trealla independently checks the retracted body in GAP-47. `IsoModuleConversionPreservesDelayedGoalsAndCuts` also covers variable qualifiers and shared control terms |
| GAP-53 | `iso_module_visibility.pl` and `iso_module_updates.pl` cover built-ins and controls through consulted code, generated C# and direct IL. `IsoDatabaseUpdatesRespectPredefinedNamesInTheSelectedMode` checks mode differences and the module catalog after rejected assertions |
| GAP-43, GAP-60 | `IsoModuleExecutionUsesVisibleProceduresAndModuleFlags` covers direct calls, runtime-built goals, imports and reexports on consulted bytecode, generated C# and direct IL. `ModuleTests` checks warning text and `user` flag changes |
| GAP-43, GAP-51, GAP-58 | `iso_module_execution.pl` checks earlier calls and reader directives on all three backends. `ModuleTests` checks separate consultations, rejected definitions, and imports that conflict with direct exports |
| GAP-46, GAP-57, GAP-58 | `iso_module_meta.pl` runs on consulted bytecode, generated C# and direct IL. `ModuleTests` checks direct queries in `user` and local definitions for implicit exports |
| GAP-43 to GAP-45, GAP-48 to GAP-51, GAP-56 | `ModuleTests`, including runtime-built goals and qualified metapredicates |
| GAP-62 | `SourceDirectiveTests` and `ModuleTests` negative non-terminal arity cases |
| GAP-63, GAP-74, GAP-75 | `GrammarTests` and `IsoRecheckTests` cover both phrase forms, module-local calls, terminal lists and delayed negation |
| GAP-71 | `GrammarTests`: static and runtime colon expansion in StrictIso, with consistent Modern qualified non-terminals |
| GAP-65 | The explicit conformance goal and claim limits in `COMPATIBILITY.md` and the ISO ledgers |

## Requirement checklists

Gap IDs in the notes link a reviewed outcome to the original finding and its
[current evidence](#current-regression-index). Example and error fractions are historical
unless a later run is identified.

### Part 1 clause 5: compliance

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 5.1 a | Prepare all conforming text for execution | Done | Reader and extension-name regressions cover the original load failures (GAP-01 to GAP-04, GAP-09, GAP-11) |
| 5.1 b | Execute conforming goals correctly | Done | Control, database and all-solutions regressions cover GAP-09 to GAP-11, GAP-15 to GAP-21, GAP-66 and GAP-98 |
| 5.1 c | Reject text and read-terms whose syntax does not conform | Done | The [reader corpus](#reader-corpus) checks invalid input in source and streams (GAP-01, GAP-05 to GAP-07, GAP-101) |
| 5.1 d | Specify every permitted variation in the way the standard prescribes | Done | The characteristics reference and ledgers distinguish required behavior from documented choices (GAP-64, GAP-65) |
| 5.1 e | Offer a strictly conforming mode that rejects implementation specific features in text and during execution | Done | Extension syntax, directives, flags, values, evaluables, options, and controls are rejected. Extension predicate names follow ordinary ISO undefined/user-procedure semantics, and reserved `$` predicates are rejected in source and at runtime (GAP-09 to GAP-11 and GAP-14 fixed) |
| 5.2 | Conforming and strictly conforming Prolog text | Done | Operator terms, library names and user definitions of extension names (GAP-01, GAP-03, GAP-09, GAP-11, GAP-97) |
| 5.3 | Conforming and strictly conforming goals | Done | Direct and meta-called extension names follow ordinary procedure lookup (GAP-09 to GAP-11) |
| 5.4 | Document every implementation defined and implementation specific feature | Done | See [implementation defined documentation](#implementation-defined-documentation). GAP-64 |
| 5.5.1 | Extra syntax must not change the meaning of conforming text | Done | The initial operator table excludes Modern additions and declared bar operators retain their names (GAP-01, GAP-02) |
| 5.5.1 note | An infix and a postfix operator with the same name only as an extension | Done | `op(200, xf, +)` gives `permission_error(create, operator, +)` |
| 5.5.2 | Extra predefined operators | Done | StrictIso omits all 15 Modern additions (GAP-01 fixed) |
| 5.5.3 | Another initial character-conversion mapping | Done | The initial mapping is the identity, and `char_conversion` starts `on` |
| 5.5.4 | Extra types | Done | `1r3` is a syntax error, `double_quotes = string` is refused, and back-quoted text denotes no term |
| 5.5.5 | Extra directives | Done | StrictIso rejects goal directives such as `:- write(x).` before execution (GAP-12) |
| 5.5.6 | Extra side effects | Done | `ExtensionOutputRequiresAnAvailableProcedure` checks that direct and meta-called `writeln/1` raise an existence error without writing |
| 5.5.7 | Extra control constructs | Done | StrictIso treats a user-defined `'*->'/2` as a predicate and keeps both disjunction branches (GAP-01, GAP-09, GAP-10, GAP-98) |
| 5.5.8 | Extra flags | Done | Only the Part 1 flags and Part 2 `colon_sets_calling_context` exist. `occurs_check` gives `domain_error(prolog_flag, occurs_check)` |
| 5.5.9 | Extra built-in predicates | Done | Native extension names can denote user procedures (GAP-09, GAP-11) |
| 5.5.10 | Extra evaluable functors | Done | `cot/1`, `rdiv/2`, `e/0`, `gcd/2`, and 9 others raise `type_error(evaluable, F/N)` |
| 5.5.11 | Reserved atoms | Done | Strict source and runtime paths reject reserved `$` predicates; trusted implementation helpers remain below that boundary (GAP-14 fixed) |
| Cor.3 5.5.12 | Extra options and errors for invalid options | Done | StrictIso rejects `spacing/1` with a write option domain error (GAP-13 fixed) |

### Part 1 clause 6: syntax

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 6.1.2 a | Same-named variables in a read-term are one variable, and each `_` is distinct | Done | 3/3 |
| 6.1.2 b | Atom names, including `[]` and `{}` with or without inner layout | Done | 5/5 |
| 6.1.2 c | Integer value of decimal, binary, octal, hex, and character code constants | Done | 37/37 |
| 6.1.2 d | Float value by rounding | Done | 19/19 |
| 6.1.2 e | Compound terms: functor, arity, arguments | Done | 25/25 |
| 6.2, 6.2.1 | Prolog text is a sequence of directives and clauses | Done | `:- op/3` takes effect for the rest of the text |
| 6.2.1.1, 6.2.1.2 | Directives and clauses | Done | |
| Cor.3 6.2.1 | Prolog text may end with layout text | Done | Trailing spaces, a line comment, or a bracketed comment after the last clause |
| 6.2.2 | A data read-term ends with an end token and may have priority 1201 | Done | |
| 6.3.1.1 | Number tokens are terms of priority 0 | Done | |
| 6.3.1.2 | `-` followed by a numeric literal is a negative number, including after layout, a comment, or with `-` quoted | Done | 28/28. `- 1` gives `-1`, and `- (1)` gives `-(1)` (issue #12) |
| 6.3.1.3 | An operator atom as an operand has priority 1201 | Done | 24/24 |
| 6.3.2 | Variables are terms of priority 0 | Done | |
| 6.3.3 | Functional notation needs `(` immediately after the name | Done | Both modes accept operator functors and `{ }(a)` (GAP-03, GAP-04) |
| 6.3.3.1 | Arguments have priority 999 or less, and a comma is not an atom | Done | 11/11 |
| 6.3.4, tables 5 and 6 | Operator notation, associativity, and brackets | Done | 13/13 |
| 6.3.4.1 | Operand priorities; `op (` versus `op(` | Done | 18/18 |
| 6.3.4.2 | Prefix, infix, and postfix operators | Done | 25/25 cases from the text. `TermReaderTests` and `IsoReadingTests` also check operator functors and priority clashes (GAP-03 fixed) |
| 6.3.4.3 | Operators are atoms; one per class and name; no infix and postfix pair; `','` cannot be changed | Done | |
| Cor.2 6.3.4.3 | The bar token stands for <code>'&#124;'</code> when it is an operator | Done | The declared operator constructs a bar term (GAP-02) |
| Cor.2 6.3.4.3 | `[]` and `{}` cannot be operators | Done | `permission_error(create, operator, _)` |
| Cor.2 6.3.4.3 | <code>'&#124;'</code> can only be an infix operator of priority 1001 or more, and the bar is not an atom | Done | |
| 6.3.4.4, table 7 | Initial operator table | Done | 41 Part 1 and Cor.2 definitions plus Part 2 `:` and Part 3 <code>'&#124;'</code> (GAP-01 fixed) |
| 6.3.5, 6.3.5.1 | List notation | Done | 11/11 |
| 6.3.6 | Curly bracketed terms | Done | 6/6 |
| 6.3.7 | Double-quoted lists under `codes`, `chars`, and `atom` | Done | Through the reader and consulted text |
| Cor.1 6.3.7 | Under `atom`, the atom keeps its operator priority | Done | StrictIso rejects `"-"1` (GAP-05 fixed) |
| 6.4 | Layout before tokens; longest match | Done | |
| 6.4.1 | Layout text and comments; `/* */` does not nest | Done | 10/10 |
| 6.4.2 | Name tokens | Done | 18/18 |
| 6.4.2.1 | Quoted characters and escapes; octal and hex escapes need a closing `\` | Done | Control escapes end at the letter. A following backslash starts another escape (GAP-101). StrictIso rejects `\e`, `\s`, `\z`, `\d`, `\N`, `\u0041` and `\^@` |
| 6.4.3 | Variable tokens | Done | |
| 6.4.4 | Integer tokens, including `0'` character codes | Done | A doubled apostrophe after the character-code prefix yields 39. The next token remains separate after a control escape (GAP-101) |
| 6.4.5 | Float tokens | Done | 19/19. `1.e2`, `1e10`, and `.5` are errors |
| 6.4.6 | Double-quoted list tokens | Done | Escaped delimiters after control letters and malformed escapes (GAP-101) |
| 6.4.7 | Back-quoted strings have no standard token or term | Done | A syntax error in `StrictIso` |
| 6.4.8 | Other tokens and the end char | Done | Source and stream input require layout or a comment after a terminating full stop (GAP-06 fixed) |
| Cor.2 6.4, 6.4.8 | Bar token | Done | |
| 6.5 | Processor character set and character classes | Done | StrictIso rejects the extra layout and digit classes (GAP-07 fixed) |
| 6.5.1 | Graphic characters | Done | |
| 6.5.2 | Alphanumeric characters | Done | |
| 6.5.3 | Solo characters, including the Cor.2 bar | Done | |
| 6.5.4 | Layout characters | Done | The documented layout set includes form feed, vertical tab and carriage return (GAP-64) |
| 6.5.4 | Collating integers of quoted characters | Done | The characteristics page lists the control escape codes (GAP-64) |
| 6.5.5 | Meta characters | Done | |
| 6.6 | Collating sequence | Done | The characteristics reference specifies Unicode code-point order |

### Part 1 clause 7: language concepts and semantics

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 7.1 | Every term has exactly one type | Done | |
| 7.1.1 | Variables | Done | |
| 7.1.1.1–7.1.1.4 | Variable sets, existential variables, free variables | Done | Existential qualifiers remove variables from the grouping key (GAP-15) |
| Cor.2 7.1.1.5 | Witness variable list | Done | |
| 7.1.2 | Integers | Done | Unbounded |
| 7.1.2.1 | Bytes | Done | |
| 7.1.2.2 | Character codes and their byte mapping | Done | UTF-8 text, raw binary |
| 7.1.3 | Floats | Done | Finite binary64 with a single zero in terms and intermediate expressions (GAP-67 and GAP-99 fixed) |
| 7.1.4, 7.1.4.1 | Atoms and the character set | Done | |
| 7.1.4.2 | Boolean option values | Done | |
| 7.1.5 | Compound terms | Done | |
| 7.1.6.1 | Variants | Done | |
| 7.1.6.2 | Renamed copies | Done | |
| 7.1.6.3 | Iterated-goal term; Cor.3 applies it only to a term of the form `^(_, G)` | Done | GAP-72 |
| 7.1.6.4 | Proper sublists | Done | |
| 7.1.6.5 | Sorted lists | Done | |
| 7.1.6.6–7.1.6.8 | Predicate indicators and their sequences and lists | Done | |
| Cor.2 7.1.6.9 | List prefix | Done | |
| 7.2 | Term order: variable, float, integer, atom, compound | Done | |
| 7.2.1 | Variable order is implementation dependent and stable while sorting | Done | |
| 7.2.2, 7.2.3 | Floats and integers by value | Done | |
| 7.2.4 | Atoms by collating sequence | Done | |
| 7.2.5 | Compounds by arity, name, then arguments | Done | |
| 7.3.1, 7.3.2 | Most general unifier; the Herbrand algorithm | Done | 8/8 |
| 7.3.3, 7.3.4 | STO and NSTO; `unify_with_occurs_check/2` | Done | |
| 7.4.1 | Undefined features of Prolog text | Done | Observed behavior recorded; the standard leaves it undefined |
| 7.4.2 | Directives | Done | Tests cover all nine directives, declarations without clauses and rejection of goal directives (GAP-11, GAP-12, GAP-18) |
| 7.4.2.1 | `dynamic/1` | Done | Extension names accept dynamic declarations (GAP-11) |
| 7.4.2.2 | `multifile/1` | Done | Declaration-only procedures and later contributions across units (GAP-18, GAP-77, GAP-78) |
| 7.4.2.3 | `discontiguous/1` | Done | Non-contiguous definitions retain clause order (GAP-18, GAP-76, GAP-78) |
| 7.4.2.4 | `op/3` directive | Done | |
| 7.4.2.5 | `char_conversion/2` directive | Done | |
| 7.4.2.6 | `initialization/1` | Done | Source order, after preparation |
| 7.4.2.7 | `include/1` | Done | |
| 7.4.2.8 | `ensure_loaded/1` | Done | Native extension names defined in a loaded unit are visible to the caller (GAP-09, GAP-11 fixed) |
| 7.4.2.9 | `set_prolog_flag/2` directive | Done | |
| 7.4.3 | Clauses; declared procedures without clauses exist | Done | A declared empty procedure fails when called (GAP-18) |
| 7.5 | The database | Done | |
| 7.5.1 | Preparation gives the initial database | Done | |
| 7.5.2 | Built-ins and control constructs are static | Done | Updates distinguish predefined controls from available user names (GAP-11, GAP-16) |
| 7.5.3 | Private and public procedures | Done | Private controls reject clause inspection (GAP-16) |
| 7.5.4 | Logical update view | Done | 5/5 |
| 7.6.1 | Converting a term to a clause head | Done | |
| 7.6.2 | Converting a term to a clause body | Done | Assertions validate nested controls and defer negated arguments (GAP-17, GAP-89) |
| 7.6.3, 7.6.4 | Converting a clause back to a term | Done | |
| 7.7.1–7.7.3 | Execution model, answers, goal delivery | Done | |
| 7.7.4–7.7.6 | Success, failure, re-execution | Done | |
| 7.7.7 | Clause selection; the `unknown` flag | Done | Undefined extension names respect the active flag (GAP-11) |
| 7.7.8, 7.7.9 | Backtracking; side effects survive it | Done | |
| 7.7.10–7.7.12 | User-defined procedures and built-in execution | Done | |
| 7.8.1 | `true/0` | Done | 1/1 example |
| 7.8.2 | `fail/0` | Done | 1/1 example |
| 7.8.3 | `call/1` | Done | Meta-call errors are catchable and report the original goal before output, including in files with modules (GAP-10, GAP-70) |
| 7.8.4 | `!/0` | Done | 12/12 examples |
| 7.8.5 | `(',')/2` | Done | 3/3 examples |
| 7.8.6 | `(;)/2` | Done | 5/5 examples. A user-defined `'*->'/2` preserves the following alternative (GAP-98) |
| 7.8.7 | `(->)/2` | Done | 6/6 examples |
| 7.8.8 | if-then-else | Done | 9/9 examples, including the Cor.1 correction |
| 7.8.9 | `catch/3` | Done | Errors during meta-call compilation reach the catcher (GAP-10) |
| 7.8.10 | `throw/1` | Done | |
| 7.8 | Control constructs are static | Done | Database updates reject static controls (GAP-16) |
| 7.9.1 | Evaluating an expression | Done | |
| 7.9.2 a, b | Instantiation errors | Done | |
| 7.9.2 c | `type_error(evaluable, F/N)` | Done | |
| 7.9.2 d | `float_overflow` | Done | Conversion and large integer arguments (GAP-37, GAP-68) |
| 7.9.2 e | `int_overflow` | Done | Unreachable, because `bounded` is `false` |
| 7.9.2 f | `underflow` | Done | Tests cover `exp/1` and powers that round to zero (GAP-36) |
| 7.9.2 g, h | `zero_divisor` and `undefined` | Done | Division, negative powers of zero and logarithms distinguish the two errors (GAP-32 to GAP-34, GAP-68) |
| Cor.2 7.9.2 i | `type_error(integer, C)` and `type_error(float, C)` | Done | |
| 7.10.1, 7.10.1.1 | Sources, sinks, and I/O modes | Done | |
| 7.10.2.1 | Stream-terms | Done | |
| 7.10.2.2 | Stream aliases | Done | |
| 7.10.2.3 | Standard streams (table 40) | Done | `StreamPropertyTests` checks the standard stream properties (GAP-22) |
| 7.10.2.4 | Current streams | Done | |
| 7.10.2.5 | Target streams | Done | |
| 7.10.2.6 | Text streams | Done | |
| 7.10.2.7 | Binary streams | Done | |
| 7.10.2.8 | Stream positions | Done | |
| 7.10.2.9 | End of stream | Done | The characteristics page describes position terms at and past end of stream (GAP-64) |
| 7.10.2.10 | Flushing | Done | |
| 7.10.2.11 | Open options | Done | Non-seekable streams reject explicit repositioning (GAP-27 fixed) |
| 7.10.2.12 | Close options | Done | |
| 7.10.2.13 | Stream properties | Done | Standard, snapshotted, and non-seekable stream properties are covered (GAP-22, GAP-24, and GAP-27 fixed) |
| 7.10.3 | Read options; Cor.3 fixes left-to-right order | Done | `f(B, A, _C, B, _, _D, A)` gives the variables `[B, A, _C, _, _D]`, the names `['B'=B, 'A'=A, '_C'=_C, '_D'=_D]`, and the singletons `['_C'=_C, '_D'=_D]` |
| 7.10.4 | Write options, including the Cor.3 `variable_names/1` | Done | `variable_names/1` 10/10. StrictIso rejects the Modern spacing option (GAP-13 fixed) |
| 7.10.5 a–e | Writing variables, numbers, atoms, and `'$VAR'(N)`; Cor.3 a1 writes a named variable unquoted | Done | Quoted finite limits read back unchanged and zero prints as `0.0`. Unicode names are quoted when required (GAP-67 and GAP-100 fixed) |
| 7.10.5 f, g, Cor.3 e2, e3 | Functional notation; list and curly notation only with `ignore_ops(false)` | Done | `{x}`, `{}(x)` with `ignore_ops(true)`, <code>[a&#124;(b:-c)]</code>, and `'.'(1,'.'(2,'.'(3,[])))` from `write_canonical/1` |
| 7.10.5 h | Operator form, brackets, and spacing, with the Cor.3 bracket rules | Done | 37 cases re-read as identical, including `- (1)`, `1- -1`, and `a=(\+)` (issue #8). Cor.3: `- (a^2)`, `- (-)`, and `\+ (-)` |
| 7.11 | Flag values and changeability | Done | |
| 7.11.1.1 | `bounded` | Done | `false`. GAP-31 |
| 7.11.1.2, 7.11.1.3 | `max_integer` and `min_integer` | Done | No value, as required when unbounded |
| 7.11.1.4 | `integer_rounding_function` | Done | `toward_zero`. GAP-31 |
| 7.11.2.1 | `char_conversion` | Done | Starts `on` |
| 7.11.2.2 | `debug` | Done | |
| 7.11.2.3 | `max_arity` | Done | 255 |
| 7.11.2.4 | `unknown` | Done | |
| 7.11.2.5 | `double_quotes` | Done | `chars`, shared by both modes; explicit ISO-valued overrides remain available |
| 7.12, 7.12.1 | Errors and their effect | Done | The context is a fresh variable |
| 7.12.2 a | `instantiation_error` | Done | |
| 7.12.2 b | `type_error` for each valid type, with the Cor.2 changes and the Cor.3 `float` type | Done | 14/14 |
| 7.12.2 c | `domain_error`, including Cor.2 `order`; Cor.3 removes `character_code_list` | Done | No source raises the removed domain |
| 7.12.2 d | `existence_error` | Done | |
| 7.12.2 e | `permission_error` | Done | Ordinary undefined extension names follow the procedure rules (GAP-11) |
| 7.12.2 f | `representation_error` | Done | The additional float limits follow a draft proposal (GAP-08) |
| 7.12.2 g | `evaluation_error` | Done | Arithmetic regressions distinguish division, undefined operations, underflow and overflow (GAP-32 to GAP-37, GAP-68) |
| 7.12.2 h | `resource_error` | Done | |
| 7.12.2 i | `syntax_error` | Done | |
| 7.12.2 j | `system_error` | Done | `StandardStreamFailuresRequireACaughtSystemError` injects host read and write failures and requires recovery in both modes |
| Cor.2 7.12.2 k | `uninstantiation_error` | Done | |

### Part 1 clause 8: built-in predicates

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 8.2.1 | `(=)/2` | Done | 11/11 examples |
| 8.2.2 | `unify_with_occurs_check/2` | Done | 16/16 examples |
| 8.2.3 | `(\=)/2` | Done | 10/10 examples |
| Cor.2 8.2.4 | `subsumes_term/2` | Done | 6/6 examples |
| 8.3.1 | `var/1` | Done | 4/4 examples |
| 8.3.2 | `atom/1` | Done | 7/7 examples |
| 8.3.3 | `integer/1` | Done | 5/5 examples |
| 8.3.4 | `float/1` | Done | 5/5 examples |
| 8.3.5 | `atomic/1` | Done | 5/5 examples |
| 8.3.6 | `compound/1` | Done | 8/8 examples |
| 8.3.7 | `nonvar/1` | Done | 6/6 examples |
| 8.3.8 | `number/1` | Done | 5/5 examples |
| Cor.2 8.3.9 | `callable/1` | Done | 4/4 examples |
| Cor.2 8.3.10 | `ground/1` | Done | 2/2 examples |
| Cor.2 8.3.11 | `acyclic_term/1` | Done | 1/1 example |
| 8.4.1 | `(==)/2`, `(\==)/2` | Done | 5/5 examples |
| 8.4.1 | `(@<)/2`, `(@=<)/2`, `(@>)/2`, `(@>=)/2` | Done | 10/10 examples, 17 order checks |
| Cor.2 8.4.2 | `compare/3` | Done | 6/6 examples, 3/3 errors |
| Cor.2 8.4.3 | `sort/2` | Done | 5/5 examples, 8/8 errors |
| Cor.2 8.4.4 | `keysort/2` | Done | 3/3 examples, 14/14 errors |
| 8.5.1 | `functor/3` | Done | 18/18 examples, 6/6 errors |
| 8.5.2 | `arg/3` | Done | 11/11 examples, 4/4 errors |
| 8.5.3 | `(=..)/2` | Done | A bound term still requires a valid list and head (GAP-21) |
| 8.5.4 | `copy_term/2` | Done | 8/8 examples |
| Cor.2 8.5.5 | `term_variables/2` | Done | 6/6 examples, 2/2 errors |
| 8.6.1 | `is/2` | Done | 6/6 examples, 2/2 errors |
| 8.7.1 | `(=:=)/2`, `(=\=)/2`, `(<)/2`, `(=<)/2`, `(>)/2`, `(>=)/2` | Done | Mixed comparisons check overflow and rounding of large integers (GAP-37, GAP-38) |
| 8.8.1 | `clause/2` | Done | Inspection distinguishes private controls and user procedures (GAP-11, GAP-16) |
| 8.8.2 | `current_predicate/1` | Done | Whole-indicator errors and enumeration during updates (GAP-20, GAP-73) |
| 8.9.1 | `asserta/1` | Done | Tests cover static procedures, empty declarations and nested clause bodies (GAP-11, GAP-16 to GAP-18, GAP-89) |
| 8.9.2 | `assertz/1` | Done | Tests cover static procedures, empty declarations and nested clause bodies (GAP-11, GAP-16 to GAP-18, GAP-89) |
| 8.9.3 | `retract/1` | Done | Tests cover permissions and negated patterns (GAP-11, GAP-16, GAP-89) |
| 8.9.4 | `abolish/1` | Done | Static controls reject abolition (GAP-11, GAP-16) |
| Cor.2 8.9.5 | `retractall/1` | Done | An unknown name remains undefined after retraction (GAP-11, GAP-16, GAP-19) |
| 8.10.1 | `findall/3` | Done | Errors in the collected goal are catchable (GAP-10) |
| 8.10.2 | `bagof/3` | Done | An unbound quantified goal raises `instantiation_error` (GAP-72) |
| 8.10.3 | `setof/3` | Done | An unbound quantified goal raises `instantiation_error` (GAP-72) |
| 8.10.2, 8.10.3 | `^` makes variables existential | Done | GAP-15 resolved for callable goals. GAP-72 |
| 8.11.1 | `current_input/1` | Done | 3/3 errors |
| 8.11.2 | `current_output/1` | Done | 2/2 errors |
| 8.11.3 | `set_input/1` | Done | 6/6 errors |
| 8.11.4 | `set_output/1` | Done | 5/5 errors |
| 8.11.5 | `open/4` | Done | Examples, option errors, missing-directory permissions, and non-seekable repositioning have focused regressions (GAP-26 and GAP-27 fixed) |
| 8.11.5.5 | `open/3` | Done | Missing parent directories have focused error cases (GAP-26) |
| 8.11.6 | `close/2`, `close/1` | Done | 11/11 errors, 5/5 Cor.3 option errors |
| 8.11.7 | `flush_output/1`, `flush_output/0` | Done | 5/5 errors |
| 8.11.8 | `stream_property/2` | Done | Enumeration uses the initial property set. Malformed properties raise a domain error with the full property (GAP-22 to GAP-24) |
| 8.11.8.5 | `at_end_of_stream/0` | Done | |
| 8.11.8.5 | `at_end_of_stream/1` | Done | An output stream fails the test (GAP-28) |
| 8.11.9 | `set_stream_position/2` | Done | 9/9 errors |
| 8.12.1 | `get_char/1,2` | Done | Invalid UTF-8 raises `representation_error(character)` (GAP-25) |
| 8.12.1 | `get_code/1,2` | Done | Invalid UTF-8 raises `representation_error(character)` (GAP-25) |
| 8.12.2 | `peek_char/1,2` | Done | Invalid UTF-8 raises `representation_error(character)` (GAP-25) |
| 8.12.2 | `peek_code/1,2` | Done | Invalid UTF-8 raises `representation_error(character)` (GAP-25) |
| 8.12.3 | `put_char/1,2` | Done | 4/4 examples, 9/9 errors |
| 8.12.3 | `put_code/1,2` | Done | 4/4 examples, 9/9 errors |
| 8.12.3 | `nl/0,1` | Done | 4/4 examples, 3/3 errors |
| 8.13.1 | `get_byte/1,2` | Done | 5/5 examples, 12/12 errors |
| 8.13.2 | `peek_byte/1,2` | Done | 5/5 examples, 8/8 errors |
| Cor.1 8.13.3 | `put_byte/1,2` | Done | 4/4 examples, 10/10 errors |
| 8.14.1 | `read_term/2,3` | Done | 1/1 example, 9/9 errors, 4/4 Cor.3 option errors |
| Cor.1 8.14.1 | `read/1,2` | Done | 5/5 examples, 10/10 errors |
| 8.14.2 | `write_term/2,3` | Done | 4/4 examples, 4/4 Cor.3 examples, 12/12 errors, 4/4 Cor.3 option errors. GAP-13 fixed |
| 8.14.2.5 | `write/1,2` | Done | 3/3 errors |
| 8.14.2.5 | `writeq/1,2` | Done | 2/2 examples, 2/2 errors |
| 8.14.2.5 | `write_canonical/1,2` | Done | 1/1 example, 2/2 errors |
| Cor.2 8.14.3 | `op/3` | Done | 17/17 examples, 14/14 errors |
| Cor.1 8.14.4 | `current_op/3` | Done | 1/1 example, 6/6 errors. No Modern additions in the initial table (GAP-01 fixed) |
| 8.14.5 | `char_conversion/2` | Done | 4/4 examples, 6/6 errors |
| 8.14.6 | `current_char_conversion/2` | Done | 1/1 example, 4/4 errors |
| 8.15.1 | `(\+)/1` | Done | 7/7 examples |
| 8.15.2 | `once/1` | Done | 4/4 examples, 2/2 errors |
| 8.15.3 | `repeat/0` | Done | 2/2 examples |
| Cor.2 8.15.4 | `call/2..8` | Done | 8/8 examples, 11/11 errors |
| Cor.2 8.15.5 | `false/0` | Done | 1/1 example |
| 8.16.1 | `atom_length/2` | Done | 7/7 examples, 4/4 errors |
| 8.16.2 | `atom_concat/3` | Done | 5/5 examples, 7/7 errors |
| 8.16.3 | `sub_atom/5` | Done | 7/7 examples, 10/10 errors |
| Cor.1, Cor.2 8.16.4 | `atom_chars/2` | Done | 8/8 examples, 15/15 errors |
| Cor.1, Cor.2 8.16.5 | `atom_codes/2` | Done | 8/8 examples, 12/12 errors |
| 8.16.6 | `char_code/2` | Done | A bound character still requires a valid code (GAP-29) |
| Cor.2 8.16.7 | `number_chars/2` | Done | 12/12 examples, 17/17 errors, 71 extra cases (issues #2, #7, #10, #12). GAP-08 (`OversizedFloatsReportTheBreachedLimit`) |
| Cor.2 8.16.8 | `number_codes/2` | Done | 10/10 examples, 11/11 errors. GAP-08 (`OversizedFloatsReportTheBreachedLimit`) |
| 8.17.1 | `set_prolog_flag/2` | Done | A permitted alternative value for a fixed flag raises a permission error (GAP-31) |
| 8.17.2 | `current_prolog_flag/2` | Done | 3/3 examples, 2/2 errors |
| 8.17.3 | `halt/0` | Done | Exit status 0 |
| 8.17.4 | `halt/1` | Done | Both integer representations request termination. Variables and non-integers raise their respective errors (GAP-30) |

### Part 1 clause 9: evaluable functors

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 9.1.1, Cor.2 7.9.2 i | The operation is chosen by operand types, and a wrong type gives `type_error(Type, Culprit)` | Done | 14/14 |
| 9.1.2 | Exceptional values surface as `evaluation_error(E)` | Done | The arithmetic suites cover exceptional values and mixed operands (GAP-32 to GAP-37, GAP-68) |
| 9.1.3 | Integer operations and axioms | Done | `int_overflow` cannot arise |
| 9.1.3.1 | Integer division rounding | Done | `toward_zero`, documented |
| 9.1.4 | Float operations; division by zero is `zero_divisor` | Done | Includes zero divided by zero with float operands (GAP-32) |
| 9.1.4.1 | Float rounding function | Done | Integer conversion rounds to nearest with ties to even (GAP-38, GAP-64) |
| 9.1.4.2 | Float result function and underflow | Done | The characteristics page documents rounding to zero and the operations that signal underflow (GAP-36, GAP-64) |
| 9.1.4.3 | Approximate addition | Done | The host binary64 operation rounds once (GAP-64) |
| 9.1.5 | Mixed-mode operations; conversion overflow | Done | Conversion checks include overflow and rounding of large integers (GAP-37, GAP-38) |
| 9.1.6 | Type conversion functions | Done | Tests cover large magnitudes and neighboring binary64 values (GAP-38, GAP-39) |
| 9.1.6.1 | Rounding axioms | Done | Tests distinguish the predecessor of 0.5 from the tie (GAP-39) |
| 9.1.7 | Examples of simple arithmetic | Done | 55/55 applicable examples, including the Cor.1 corrections. Examples 56–60 need `max_integer` |
| 9.1.1 | `(+)/2` | Done | 5/5 examples |
| 9.1.1 | `(-)/2` | Done | 5/5 examples |
| 9.1.1 | `(*)/2` | Done | 5/5 examples. GAP-37 |
| 9.1.1 | `(//)/2` | Done | |
| 9.1.1, 9.1.5 | `(/)/2`: two integers give a float | Done | `1/1` gives `1.0`, as required (issue #13). GAP-32, GAP-37 |
| 9.1.1 | `rem/2` | Done | 7/7 |
| 9.1.1 | `mod/2` | Done | 7/7 examples |
| 9.1.1 | `(-)/1` | Done | |
| Cor.2 9.1.1 | `(+)/1` | Done | 5/5 |
| Cor.2 9.1.1 | `(div)/2` | Done | 9/9 |
| 9.1.1 | `abs/1` | Done | 5/5 examples |
| 9.1.1 | `sign/1` | Done | 8/8 |
| 9.1.1 | `float_integer_part/1` | Done | 4/4 |
| 9.1.1 | `float_fractional_part/1` | Done | 4/4 |
| 9.1.1 | `float/1` | Done | 5/5 examples. GAP-38 |
| 9.1.1 | `floor/1` | Done | |
| 9.1.1 | `truncate/1` | Done | |
| 9.1.1 | `round/1` | Done | 4/4 examples. GAP-39 |
| 9.1.1 | `ceiling/1` | Done | |
| 9.2 | Result types follow the templates | Done | Results compared with `==` |
| 9.3.1 | `(**)/2`: the result is always a float | Done | Negative powers of zero, underflow and large integer inputs (GAP-33, GAP-36, GAP-68) |
| 9.3.2 | `sin/1` | Done | 5/5 examples. GAP-68 |
| 9.3.3 | `cos/1` | Done | 5/5 examples. GAP-68 |
| 9.3.4 | `atan/1` | Done | 5/5 examples |
| 9.3.5 | `exp/1` | Done | `exp_underflow` verifies the formal error (GAP-36) |
| 9.3.6 | `log/1` | Done | Zero gives `evaluation_error(undefined)` for both numeric types (GAP-34, GAP-68) |
| 9.3.7 | `sqrt/1` | Done | 6/6 examples. GAP-68 |
| Cor.2 9.3.8 | `max/2` | Done | 4/4 examples. With mixed types, an integer is returned on equality (implementation dependent) |
| Cor.2 9.3.9 | `min/2` | Done | 4/4 examples |
| Cor.2, Cor.3 9.3.10 | `(^)/2` | Done | Tests distinguish zero bases, negative exponents, underflow and large operands (GAP-33, GAP-35, GAP-36, GAP-68) |
| Cor.2 9.3.11 | `asin/1` | Done | 3/3 examples |
| Cor.2 9.3.12 | `acos/1` | Done | 3/3 examples |
| Cor.2 9.3.13 | `atan2/2` | Done | 3/3 examples. Common scaling preserves the ratio of extreme operands (GAP-99 fixed) |
| Cor.2 9.3.14 | `tan/1` | Done | 1/1 example. GAP-68 |
| Cor.2 9.3.15 | `pi/0` | Done | 1/1 example |
| 9.4 | Bitwise functors on integers; negative operands | Done | Two's complement, documented |
| 9.4.1 | `(>>)/2` | Done | 5/5 examples. GAP-64 |
| 9.4.2 | `(<<)/2` | Done | 5/5 examples. GAP-64 |
| 9.4.3 | `(/\)/2` | Done | 6/6 examples |
| 9.4.4 | `(\/)/2` | Done | 6/6 examples |
| 9.4.5 | `(\)/1` | Done | 5/5 examples |
| Cor.2 9.4.6 | `xor/2` | Done | 3/3 examples. Its operator definition is GAP-01 |

### Corrigenda 1, 2, and 3

Editorial items have no observable effect and are counted as Done. They are Cor.1 3.106, 3.108,
3.125, 3.148, 7.2.5 wording, 7.8.5.4, table 35, 7.12.2 i, 8.9.4.1, and 9.1.4.1; Cor.2 notes
to 6.3.4.3, 8.1.3 note 5, and the 8.4 paragraph move; and Cor.3 8.1.2.1 option types, 8.9.2.1 e,
8.14.1.1 k, 9.3.1.3 c, and the 7.12.2 e comma.

| Ref | Change | Status | Evidence / notes |
|---|---|---|---|
| Cor.1 editorial items | Wording, typography, and notes | Done | No behavior to check |
| Cor.1 4.1.3.5 | Square root is defined for zero | Done | `sqrt(0)` gives `0.0` |
| Cor.1 6.3.7 | Double-quoted atoms and operator priority | Done | GAP-05 fixed |
| Cor.1 7.8.8.4 | Corrected if-then-else example | Done | |
| Cor.1 7.9.2 | `type_error(integer, C)` and `type_error(float, C)` | Done | Later replaced by Cor.2 7.9.2 i |
| Cor.1 8.8.1.1 | `clause/2` unifies with `clause(H, B)` | Done | |
| Cor.1 8.10.3.4 | Changed `setof/3` example 20 | Done | Superseded by Cor.3 |
| Cor.1 8.13.3.4 | Corrected `put_byte` examples | Done | |
| Cor.1 8.14.1.4 | Read examples; stream state after an incomplete term is undefined | Done | |
| Cor.1 8.14.4.1 | `current_op/3` unifies all three arguments | Done | |
| Cor.1 8.16.4.1, 8.16.5.1 | `atom_chars/2` and `atom_codes/2` with a partial list | Done | |
| Cor.1 9.1.7 | Corrected examples 21, 23, 24, 48 | Done | |
| Cor.1 9.3.5.4, 9.3.6.4 | Corrected `exp` and `log` examples | Done | |
| Cor.1 9.4.1.4–9.4.4.4 | Bitwise examples give `type_error(evaluable, foo/0)` | Done | |
| Cor.2 editorial items | Notes and moved paragraphs | Done | No behavior to check |
| Cor.2 6.3.4.3 | The bar as an operator, and restrictions on `[]`, `{}`, and <code>'&#124;'</code> | Done | Operator declarations preserve the bar functor (GAP-02) |
| Cor.2 6.3.4.4 | `div` and prefix `+` added to table 7 | Done | Extra operators: GAP-01 |
| Cor.2 6.4, 6.4.8, 6.5.3 | The bar token and bar char | Done | |
| Cor.2 7.1.1.5 | Witness variable list | Done | |
| Cor.2 7.1.6.9 | List prefix | Done | |
| Cor.2 7.8.3.4 | `call/1` example 6 | Done | |
| Cor.2 7.8.9 | `catch/3` template | Done | |
| Cor.2 7.9.1 | Error when no operation applies | Done | |
| Cor.2 7.9.2 i | Type error names the expected type | Done | |
| Cor.2 7.12.2 b | `pair` added and `variable` removed as types | Done | |
| Cor.2 7.12.2 c | `order` domain | Done | |
| Cor.2 7.12.2 k | `uninstantiation_error` | Done | |
| Cor.2 8.2.4 | `subsumes_term/2` | Done | |
| Cor.2 8.3.9–8.3.11 | `callable/1`, `ground/1`, `acyclic_term/1` | Done | |
| Cor.2 8.4.2–8.4.4 | `compare/3`, `sort/2`, `keysort/2` | Done | |
| Cor.2 8.5.5 | `term_variables/2` | Done | |
| Cor.2 8.9.3.3 | `retract/1` on a static procedure is a `modify` error | Done | |
| Cor.2 8.9.5 | `retractall/1` | Done | Retraction respects static procedures and leaves unknown names undefined (GAP-16, GAP-19) |
| Cor.2 8.11.5.3 f | `open/4` with a bound stream argument | Done | |
| Cor.2 8.14.3 | `op/3` errors l and m, and seven new examples | Done | |
| Cor.2 8.15.4 | `call/2..8` | Done | |
| Cor.2 8.15.5 | `false/0` | Done | |
| Cor.2 8.16.4.3 | `atom_chars/2` errors | Done | |
| Cor.2 8.16.5.3 | `atom_codes/2` errors | Done | |
| Cor.2 8.16.7.3 | `number_chars/2` errors | Done | |
| Cor.2 8.16.8.3 | `number_codes/2` errors | Done | |
| Cor.2 9.1.1, 9.1.3, 9.1.4 | `(div)/2` and `(+)/1` | Done | |
| Cor.2 9.3.8 | `max/2` | Done | |
| Cor.2 9.3.9 | `min/2` | Done | |
| Cor.2 9.3.10 | `(^)/2` | Done | Negative exponents and underflow are covered by the arithmetic regressions (GAP-33, GAP-35, GAP-36, GAP-68) |
| Cor.2 9.3.11 | `asin/1` | Done | |
| Cor.2 9.3.12 | `acos/1` | Done | |
| Cor.2 9.3.13 | `atan2/2` | Done | GAP-99 fixed |
| Cor.2 9.3.14 | `tan/1` | Done | Large integer operands have focused regressions (GAP-68) |
| Cor.2 9.3.15 | `pi/0` | Done | |
| Cor.2 9.4.6 | `xor/2` | Done | |
| Cor.3 editorial items | Types, references, and wording | Done | No behavior to check |
| Cor.3 5.5.12 | Extra options and errors for invalid options | Done | GAP-13 fixed |
| Cor.3 6.2.1 | Prolog text may end with layout text | Done | |
| Cor.3 7.1.6.3 a | Iterated-goal term only for `^(_, G)` | Done | GAP-72 |
| Cor.3 7.8.3.4 | `call/1` examples use term-to-body conversion | Done | |
| Cor.3 7.10.3 | Left-to-right order for `variables/1`, `variable_names/1`, `singletons/1` | Done | |
| Cor.3 3.206, 7.10.4 | Write option `variable_names/1`; the leftmost element applies | Done | 10/10, including option errors |
| Cor.3 7.10.5 a1, a2 | Writing a variable named in `variable_names/1` unquoted | Done | |
| Cor.3 7.10.5 e1–e3 | `'$VAR'(N)` uses variable notation with `numbervars(true)`, independently of `ignore_ops`; list and curly notation require `ignore_ops(false)` | Done | `writer_numbervars_ignore_ops` in [recheck evidence](#recheck-evidence) |
| Cor.3 7.10.5 f, h | Brackets for operator atoms, after prefix `-`, and around infix arguments of prefix `-`; `','` and <code>'&#124;'</code> written as punctuation | Done | |
| Cor.3 7.12.2 | `float` type added; `character_code_list` domain removed | Done | |
| Cor.3 8.1.3 note 7 | Errors for options lists | Done | |
| Cor.3 8.11.5.3, 8.11.6.3, 8.14.1.3, 8.14.2.3 | Instantiation and domain errors for option elements | Done | 23/23 across the four predicates |
| Cor.3 8.5.1.4 | `functor/3` beyond `max_arity` | Done | `representation_error(max_arity)` |
| Cor.3 8.10.3.4 | `setof/3` example 20 restores the 1995 list and must succeed with the existential qualifier retained | Done | `setof_existential` succeeds and `setof_unquantified` fails in both modes (GAP-15) |
| Cor.3 8.11.4.1 b | `set_output/1` succeeds | Done | |
| Cor.3 8.14.2.4 | New `write_canonical/1` and `write_term/2` examples | Done | 4/4 |
| Cor.3 8.17.1.4 | `set_prolog_flag(date, 'July 1988')` gives `domain_error(prolog_flag, date)` | Done | |
| Cor.3 9.3.10.3 e, 9.3.10.4 | `(^)/2` with integers and a negative exponent gives `type_error(float, VX)` unless the base is 1, 0, or −1 | Done | `power_negative_integer` confirms the amended error. A zero base with a negative exponent instead raises `evaluation_error(undefined)` under error d (GAP-33, GAP-35) |

### Implementation defined documentation

Part 1 5.4 requires the documentation to complete the definition of every implementation defined
feature. A row is Done when [the characteristics page](iso-processor-characteristics.md) states
the choice and the probes confirm it.

| Ref | Feature | Status | Evidence / notes |
|---|---|---|---|
| 6.5 | Processor character set | Done | Unicode scalar values in both modes; UTF-16 code units only for diagnostic spans and editor coordinates |
| 6.5 | Classes of extended characters | Done | [Text and syntax](iso-processor-characteristics.md#text-and-syntax) describes both modes (GAP-07 fixed) |
| 6.5.4 | Collating integers of control escapes; extra layout characters | Done | The control codes and layout set are listed in the characteristics reference (GAP-64) |
| 6.6, 7.2.4 | Collating sequence | Done | |
| 6.4.4, 6.4.5 | Range of integer and float literals | Done | |
| 5.5.2, 6.3.4.4 | Initial operator table | Done | The [operator reference](iso-processor-characteristics.md#initial-operator-table) separates the 43 shared definitions from the 15 Modern additions (GAP-01 fixed) |
| 7.1.2.2 | Character code to byte mapping | Done | Binary files preserve bytes. Text input skips an initial UTF-8 byte-order mark and never switches to UTF-16 or UTF-32 (GAP-25) |
| 7.1.3 | Float parameters | Done | binary64 |
| 7.4.2.4, 7.4.2.5, 7.4.2.9 | Effect of directives on other text and at run time | Done | |
| 7.4.2.6 | Order of initialization goals | Done | |
| 7.4.2.7, 7.4.2.8 | Text-unit designation and the position of `ensure_loaded/1` | Done | |
| 7.4.3 | How text is prepared | Done | |
| 7.4.3 | Clauses added or removed by directives during preparation | Done | The characteristics reference documents preparation-time updates (GAP-64) |
| 7.7.1, 7.7.3 | Form of answers; goal delivery | Done | |
| 7.10.1 | Source/sink representation | Done | |
| 7.10.2.6 | Record-based streams, line ends, final newline, control characters | Done | The page does not say explicitly that line ends are unchanged |
| 7.10.2.7 | Trailing zero bytes on binary input | Done | |
| 7.10.2.8 | Which streams can be repositioned | Done | Seekable disk streams are repositionable by default; FIFOs report `reposition(false)` and reject `reposition(true)` (GAP-27 fixed) |
| 7.10.2.9 | Position terms at and past end of stream | Done | The characteristics reference describes both end states (GAP-64) |
| 7.10.2.11 | Effect of `reposition(false)`; default `eof_action` | Done | Table 40: GAP-22 |
| 7.10.2.13 | The `file_name/1` term | Done | The standard streams report their alias as `file_name/1`: GAP-22 |
| 7.11 | Flag values | Done | |
| 7.11.2.2 | Effect of `debug` = `on` | Done | |
| 7.12.1 | Error context term | Done | |
| 8.12.1 | Undecodable input | Done | Invalid UTF-8 raises `representation_error(character)` (GAP-25) |
| 8.17.3 | Other effects of `halt/0` | Done | Exit status 0 |
| 9.4.3–9.4.5 | Bitwise values for negative operands | Done | Two's complement |
| 8.17.4 | `halt/1` exit status | Done | Signed low 32 bits for the host, with the low eight observable on Unix (GAP-30) |
| 9.1.4.1–9.1.4.3 | Float rounding, result function, approximate addition | Done | The binary64 rounding and underflow rules are documented (GAP-64) |
| 9.4.1, 9.4.2 | Negative shift counts | Done | Negative counts reverse the shift direction (GAP-64) |
| 5.5.11 | Reserved atoms | Done | The characteristics page reserves `$` helpers and StrictIso rejects user access (GAP-14 fixed) |
| Clause 3 terms | The page uses the standard's terms | Done | The ledgers and characteristics page distinguish required behavior from implementation-defined behavior (GAP-65) |

### Part 2: modules

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 4.1 a–c, 4.2, 4.3 | Prepare and execute conforming module text and goals | Done | Module fixtures exercise exports, imports, calling context and clause conversion (GAP-40 to GAP-47, GAP-76 to GAP-90, GAP-97) |
| 4.1 d, 4.5 | Document implementation defined and implementation specific features | Done | The characteristics reference covers module operators and the default `user` culprit (GAP-51, GAP-60, GAP-64) |
| 4.1 e | The strictly conforming mode rejects implementation specific features | Done | Compatibility module directives are rejected; standard module text may define and export arbitrary procedure names |
| 4.4.1 | Text without modules is the body of `user` | Done | Ordinary atom names remain distinct from compiled module procedure keys (GAP-42 fixed) |
| 4.4.2 | The module `user` | Done | User procedures preserve arbitrary atom names; StrictIso publishes no unqualified export aliases (GAP-41 and GAP-42 fixed) |
| 4.5.1 | Dynamic modules | Optional | Not provided |
| 4.5.2 | Inaccessible procedures | Optional | Not provided: every procedure is reachable by qualification |
| 5.1 | Module text | Done | |
| 5.2.1 | `:` is `op(600, xfy)`; per-module operator tables | Done | Module reader and runtime operator tables agree (GAP-51) |
| 6.1.1.1–6.1.1.3 | Qualified terms and the qualifying module | Done | |
| 6.1.1.4 | Metapredicate mode indicators | Done | |
| 6.2 | Interfaces and bodies | Done | |
| 6.2 | Qualified `call/1`, `catch/3`, and built-in metapredicates set the context | Done | `iso_module_controls.pl` checks qualification through control constructs (GAP-44, GAP-45) |
| 6.2.1 | Module `user` and its interface | Done | `IsoUserInterfaceMustPrecedeAllUserText` checks explicit and implicit bodies |
| 6.2.2 | Accessibility and unique visible procedures | Done | Tests cover explicit imports and update permissions (GAP-43, GAP-49) |
| 6.2.3 | Module interface | Done | |
| 6.2.4.1 | `module/1` | Done | Duplicate interfaces preserve the existing exports and operator table |
| 6.2.4.2 | `export/1` | Done | Exports name locally defined, non-predefined procedures; imported procedures require reexport (GAP-40 and GAP-58 fixed) |
| 6.2.4.3 | `reexport/2` | Done | |
| 6.2.4.4 | `reexport/1` | Done | |
| 6.2.4.5 | `metapredicate/1` | Done | List and sequence templates, rejected selections, local definition checks and reexports (GAP-58, GAP-83) |
| 6.2.4.6 | Interface `op/3` | Done | |
| 6.2.4.7 | Interface `char_conversion/2` | Done | |
| 6.2.4.8 | Interface `set_prolog_flag/2` | Done | |
| 6.2.4.9 | `end_module/1` | Done | |
| 6.2.5 | Module bodies | Done | |
| 6.2.5.1 | `body/1` | Done | |
| 6.2.5.2 | `import/2` | Done | Selective imports across consultations, library names in `user` and invalid sources or list tails (GAP-43, GAP-97) |
| 6.2.5.3 | `import/1` | Done | Earlier bodies see later imports and conflicting definitions leave imports intact (GAP-43) |
| 6.2.5.4 | `end_body/1` and reader state across bodies | Done | Operator, conversion and flag changes persist across bodies and consultations (GAP-51) |
| 6.2.6 | Clauses in bodies | Done | Clause order, grammar indicators, multifile contributions and rejected heads (GAP-40, GAP-76 to GAP-78) |
| 6.2.6.1 | Examples | Done | The original review renamed non-ISO names in four examples. `iso_library_names.pl` now checks `length/2` and `reverse/2` without renaming (GAP-40, GAP-97) |
| 6.3 | The complete database | Done | Module procedure keys are injective and separate from user atom text (GAP-42 fixed) |
| 6.3.1, 6.3.2 | Visible database | Done | Repeated imports expose a single ordered definition (GAP-41, GAP-76 to GAP-78) |
| 6.4 | `:` sets the calling context | Done | Qualified control and meta-calls use the selected module (GAP-44, GAP-45) |
| 6.4.1 | Built-in metapredicates | Done | All eleven argument templates checked through `predicate_property/2` (GAP-45, GAP-48, GAP-57) |
| 6.4.2 | Context-sensitive built-ins | Done | The 13 predicates listed in this clause are exercised by `iso_module_context.pl`. User context and installed reader settings covered by GAP-79 and GAP-80 |
| 6.4.3 | Meta-arguments are qualified | Done | Direct, forwarded and runtime-built calls preserve explicit qualifiers and shared variables (GAP-46) |
| 6.4.4.1 | Trace metapredicate example | Done | An independent trace case observes the caller and each answer on redo (GAP-46) |
| 6.4.4.2 | Example for the flag set to `false` | Optional | The flag is fixed to `true` |
| 6.5.1 | Converting a term to a clause head | Done | |
| 6.5.2 | Converting a term to a clause body | Done | Variable modules, delayed goals and transparent cuts have focused regressions (GAP-47, GAP-50, GAP-61) |
| 6.5.2.4 | Further conversions | Optional | Permits additional conversions only; none is observable through `clause/2` |
| 6.5.3 | Converting a clause body back to a term | Done | `iso_module_conversion.pl` checks inspection and retraction with shared variables (GAP-61) |
| 6.6.1–6.6.3 | Execution with a context module and import search | Done | Explicit imports through reexports take priority over conflicting aliases in host queries and meta-calls (GAP-43) |
| 6.6.2 | Goal delivery and the initial context | Done | |
| 6.6.4 | Clause selection and unknown procedures | Done | Module-local error, warning and silent failure, including changes at runtime. The default `user` culprit retains the Part 1 form (GAP-60) |
| 6.6.5, 6.6.6 | Backtracking and defining-module execution | Done | `iso_module_execution.pl` checks local helper selection, answer order and active calls across abolition and redefinition (GAP-43) |
| 6.6.7 | Built-ins reach the calling context | Done | Context-sensitive built-ins preserve caller state (GAP-45, GAP-48, GAP-79, GAP-80) |
| 6.7.1 | `call/1` | Done | Qualified controls preserve the meta-call cut scope and report the full goal for invalid nested branches before side effects (GAP-44, GAP-59) |
| 6.7.2 | `catch/3` | Done | Protected and recovery goals keep separate cut scopes. Tests cover explicit context overrides, delayed recovery and throws on redo (GAP-45) |
| 6.7.3 | `throw/1` | Done | `iso_module_controls.pl` checks copied variables, binding rollback, unmatched catchers and rethrows |
| 6.8 | Predicate properties | Done | Inspection and export are independent. An import alone does not confer export (GAP-55, GAP-56) |
| 6.9.1 | `colon_sets_calling_context` | Done | `iso_module_meta.pl` checks enumeration, read-only errors and qualification after rejected changes (GAP-31, GAP-83) |
| 6.10.1 | Additional error types, domains, and permissions | Done | `iso_module_errors.pl` checks property domains, missing modules and implicit access and modification. The loader diagnoses invalid mode declarations (GAP-82, GAP-83) |
| 7.2.1 | `current_module/1` | Done | 2/2 examples. Prepared interfaces without bodies and stable enumeration across consultation (GAP-84) |
| 7.2.2 | `predicate_property/2` | Done | Clause access and export are independent. Qualified prototypes and patterns are validated. Active enumerations keep their properties across abolition and additional imports (GAP-55, GAP-81, GAP-82, GAP-85) |
| 7.3.1 | `clause/2` | Done | Tests cover abolition during backtracking, multifile additions, visibility, permissions, variable heads, distinct source names and complete qualified culprits (GAP-48, GAP-49, GAP-52, GAP-53, GAP-86, GAP-87) |
| 7.3.2 | `current_predicate/1` | Done | `iso_module_visibility.pl`, `iso_module_retrieval.pl` and host queries cover shared imports, qualifiers, distinct source names and stable enumeration (GAP-20, GAP-73, GAP-86) |
| 7.4.1 | `asserta/1` | Done | Calling context, imported/static permissions, variable heads, and source culprits are covered (GAP-47, GAP-49, and GAP-52 to GAP-54). Qualified rule heads, delayed negation and recovery after failed compilation (GAP-88 to GAP-90). Module-sensitive calls in asserted clauses (GAP-94) |
| 7.4.2 | `assertz/1` | Done | Imported/static permissions and source culprits are covered (GAP-49, GAP-53 and GAP-54). Qualified rule heads, delayed negation and recovery after failed compilation (GAP-88 to GAP-90). Module-sensitive calls in asserted clauses (GAP-94) |
| 7.4.3 | `retract/1` | Done | Tests cover qualified rule bodies, permissions, variable heads and source culprits (GAP-49 and GAP-52 to GAP-54). Tests also cover negated patterns and duplicate matches across abolition (GAP-89) |
| 7.4.4 | `abolish/1` | Done | `iso_module_errors.pl` covers malformed qualifiers, indicator components and large arities alongside the permission tests (GAP-49, GAP-53 and GAP-54). Repeating abolition succeeds and an older retraction leaves a new definition intact |

### Part 3: grammar rules

| Ref | Requirement | Status | Evidence / notes |
|---|---|---|---|
| 5.1 | Part 1 conformance applies to grammar rules | Done | The characteristics reference records grammar controls and invalid semicontexts (GAP-64) |
| 5.5.13 | Extra grammar controls are non-terminals in the strictly conforming mode | Done | Soft cut and `:` follow literal non-terminal expansion in StrictIso on static and runtime paths; Modern reserves both forms in rule heads (GAP-71, GAP-92) |
| 6.1.2, 6.2.1.1 | Prolog text may contain grammar rules | Done | |
| 6.2.1.2, 6.2.1.3 | Grammar rule terms | Done | `--> a.` is a syntax error |
| 6.3.4.3 | <code>op(1105, xfy, '&#124;')</code> is predefined | Done | |
| 7.4.2 | Declarations accept `Name//N` | Done | Expanded arity and whole-selection validation (GAP-62, GAP-91) |
| 7.4.4 | Restrictions on grammar rule heads | Done | Mode-specific controls and predefined predicates (GAP-69, GAP-92) |
| 7.5.1 | Rules for `NT//N` combined with clauses for `NT/(N+2)` | Done | `iso_grammar_preparation.pl` checks mixed definitions and runtime additions (GAP-93) |
| 7.13.1 | Grammar rule format; invalid semicontexts | Done | `GrammarPreparationRejectsInvalidSemicontexts` checks source diagnostics and assertion errors (GAP-64) |
| 7.13.2 | Terminals, non-terminals, and pushback | Done | 7/7. `iso_grammar_preparation.pl` also checks two-token look-ahead in both directions and asserted pushback |
| 7.13.3 | Non-terminal indicators | Done | `Name//N` selects `Name/(N+2)` for declarations and imports (GAP-62, GAP-91) |
| 7.13.4 | Undefined non-terminals | Done | `GrammarPreparationUsesTheExpandedIndicatorForMissingCalls` checks `unknown=error` and `unknown=fail` for source, asserted and runtime calls |
| 7.13.5 | Logical expansion | Done | `iso_grammar_preparation.pl` checks literal colon expansion in StrictIso. See also GAP-74 and GAP-75 |
| 7.14.1 | `[]//0` | Done | `iso_grammar_preparation.pl` checks generation with an empty prefix, duplicate alternatives and a shared suffix |
| 7.14.2 | `'.'//2` | Done | |
| 7.14.3 | `(',')//2` | Done | |
| 7.14.4 | `(;)//2` | Done | |
| 7.14.5 | if-then-else | Done | 5/5 examples. A failed condition restores the original input before the else branch |
| 7.14.6 | <code>'&#124;'//2</code> | Done | The barred conditional commits to the first successful condition even when the then branch fails (GAP-64) |
| 7.14.7 | `{}//1` | Done | Transparent cuts and module flag lookup inside an asserted rule (GAP-94) |
| 7.14.8 | `call//1` | Done | 5/5. `call(scoped)` uses the local non-terminal in source, asserted and runtime bodies |
| 7.14.9 | `phrase//1` | Done | Nested grammar calls retain their module and cut scope (GAP-94) |
| 7.14.10 | `!//0` | Done | A nested `phrase(!)` preserves outer alternatives |
| 7.14.11 | `(\+)//1` | Optional | Nested grammar expansion waits for execution and retains its module (GAP-75, GAP-94) |
| 7.14.12 | `(->)//2` outside if-then-else | Optional | The first condition solution commits. See GAP-64 |
| 8.18.1.1 | `phrase/2,3` | Done | `iso_grammar_preparation.pl` checks answer order, a fixed remainder on redo, cuts and partial inputs (GAP-74) |
| 8.18.1.3 | `phrase` errors a–h | Done | Input checking is enabled and remainder checking is omitted. Both optional controls are present. Tests cover validation order, incomplete and cyclic lists, and the exact expanded culprit (GAP-63, GAP-75, GAP-95, GAP-96) |
| 8.18.1.4 | Examples | Done | 6/6 |
| 8.18.1.5 | `phrase/2` is `phrase(G, S0, [])` | Done | Both forms enumerate the same answers with an empty remainder (GAP-63) |

## Implementation recheck

On 2026-12-12 at `0decb9f`, the local review verified the six publications against the source
inventory and checked selected clauses against the implementation on macOS arm64 with SDK
10.0.405. This review focused on corrections, error
terms, backtracking and interactions between modules and grammars.

After `dotnet build DotProlog.slnx`, run the audit from the repository root.

```sh
python3 tests/conformance/iso_recheck.py
python3 tests/conformance/iso_recheck.py --backend il
python3 tests/conformance/iso_recheck.py --mode modern
python3 tests/conformance/iso_recheck.py --mode modern --backend il
```

The audit uses a fresh process for each case. It compares Prolog terms, ignores error contexts,
and exits 1 on differences. The one-second process budget includes startup. The audit reports
a timeout only if the process printed its marker before entering the goal. It does not prove nontermination. The paired cases differ
only by an unrelated empty module interface before the same user text. The three property
cases run with that interface and a dynamic declaration in `user`.

### Baseline at `0decb9f`

| Mode | Consulted bytecode differences | Direct IL differences |
|---|---:|---:|
| StrictIso | 16 of 23 | 15 of 23 |
| Modern | 15 of 23 | 14 of 23 |

The default solution suite passed 5,674 tests with 328 skips. Five opt-in integration tests
also passed when run separately. Managed and standalone NativeAOT each passed the 759
executable independent cases. The generated C# matrix and its NativeAOT counterpart each
passed 2,277 checks. The strict acceptance sample passed 250 checks in both its managed
preflight and native run. Four independent cases remained audit-only. The new probes did
not run on those generated or native paths.

The cases deliberately target suspected defects. Several exercise the same gap.

| Cases | Observations and implementation paths |
|---|---|
| `indicator_name`, `indicator_negative`, `indicator_large` | `DatabaseBuiltins` rejects `4/1` correctly and fails for `p/300`, but also fails for `p/(-1)`. The `ModuleBuiltins` path gives `type_error(atom,4)`, `domain_error(not_less_than_zero,-1)` and `representation_error(max_arity)` for the respective invalid name, negative arity and large arity. |
| `indicator_snapshot` | Starting from arities 1 and 2, the probe adds 3 during enumeration. Plain bytecode returned `[1,2,3]`, plain IL returned only the original set, and both module paths returned `[1,2,2,3,3]`. Both retry implementations revisit live predicate data. Module qualification also separates the conditional from its else branch, producing extra answers on backtracking. Order is unrestricted. |
| `dynamic_public`, `builtin_private`, `control_private` | `predicate_property/2` fails all three required lookups. `ModuleBuiltins.Properties` bases public visibility on export, built-in status and prepared interfaces. A dynamic procedure must be public, while built-ins and controls must be private. |
| `phrase_list`, `phrase_rule` | Both succeed in plain text. With an interface, StrictIso fails both as in GAP-74. Modern loses the terminal list to a call of `'.'/4` but the named rule succeeds. Check `ModuleTable` meta-arguments and the literal colon branch of `StandardLibrary`. |
| `phrase_two`, `phrase_three` | Only `phrase/2` calls the sequence validator. GAP-63 is about consistency between forms. Either uniform input policy would address this probe. |
| `negation_delayed`, `negation_unreached`, `negation_reached` | The runtime grammar builder throws `instantiation_error` in all three. A preceding binding makes the first goal succeed under the specified expansion. A preceding failure should make the second fail. Only the third reaches an unbound tail. |
| `bagof_control`, `bagof_variable`, `setof_variable` | A callable quantified goal works. The variable cases time out in both modes and backends. In `StandardLibrary`, the recursive head of `$strip_quantifiers` can bind a variable to a fresh caret term repeatedly. The independent inventory excludes `iso_bagof_3_13` from execution. |

### Verification after fixes

The same 23 probes passed in each mode on consulted bytecode and direct IL, for 92
successful comparisons. The normal compiler suite also runs 16 cases in `IsoRecheckTests`
with a bounded heap. These cover removal during enumeration, existential grouping under
module qualification, module-local grammar calls and the error raised when negation
reaches an unbound terminal tail. The generated StrictIso smoke test exercises grammar
calls, reflection, conditionals and existential grouping inside a module.

On macOS arm64, `just check` passed 5,690 tests with 328 skips. Five opt-in integration
tests passed separately. Managed and standalone NativeAOT runners each passed 762 of
the 763 applicable independent declarations. The [remaining case](iso-part1-conformance.md#why-iso_open_4_03-is-audit-only)
is audit-only because its added read uses a dot immediately followed by EOF. The managed and
NativeAOT generated matrices each passed 2,286 checks across three paths. The independent
suite and the focused probes cover different cases.

The subsequent [managed direct IL run](iso-part1-conformance.md#managed-direct-il)
passed the same 762 cases across 99 source groups on macOS arm64. The Release reports
matched consulted bytecode for all 802 declarations, including exclusions.

The [Part 2 and Part 3 comparisons](iso-parts2-3-conformance.md#independent-comparisons)
cover 126 upstream cases. Consulted bytecode, direct IL, generated C# and NativeAOT
agreed on all 59 runtime cases. The test host and the managed and native builds of
the generated runner agreed on all 59 grammar preparation cases. Eight cases remain
excluded.

The 2026-12-16 rerun on macOS arm64 confirmed that all 708 mixed checks of upstream cases agreed
with the consulted baseline. Direct IL, generated C# and NativeAOT each ran 236
checks across both call directions and both language modes.

| Area | Cases | Upstream matches per run | Known differences per run | Mixed checks |
|---|---:|---:|---:|---:|
| [Modules](iso-parts2-3-conformance.md#mixed-module-calls) | 16 | 15 | 1 | 192 |
| [Grammars](iso-parts2-3-conformance.md#mixed-grammar-calls) | 43 | 36 | 7 | 516 |

Each run uses one backend, direction and mode. The 59 preparation cases remain separate.

The repository also defines [24 module queries](iso-parts2-3-conformance.md#module-comparisons-with-swi-prolog),
[24 grammar queries](iso-parts2-3-conformance.md#grammar-comparisons-with-swi-prolog)
and [24 grammar queries across modules](iso-parts2-3-conformance.md#grammar-calls-across-modules)
separately from the upstream cases. SWI-Prolog 11.0.3 confirmed the ordered
answers on macOS arm64. Six queries use qualification inside grammar bodies.
Modern matched SWI-Prolog and StrictIso reported the expected missing
`dp_client:(':')/4` procedure. All 864 mixed checks for these three suites met their mode's expectations.
Direct IL, generated C# and NativeAOT each ran 288 checks across both call
directions and both language modes.

The [dynamic grammar update suite](iso-parts2-3-conformance.md#dynamic-grammar-updates)
adds 24 comparisons with SWI-Prolog 11.0.3, five DotProlog permission checks
and one [reconsultation scenario](iso-parts2-3-conformance.md#reconsulting-grammar-rules).
On 2026-12-16 all 360 mixed checks passed on macOS arm64, 120 per backend.
An active call retained its original answers through abolition and replacement.
A fresh call saw only the replacement. Each rejected update through an import
left the original answers intact. A malformed provider replacement and an
invalid grammar rule in a later body left the old rules available to fresh
calls. The suspended call also survived the late error.
Reloading the corrected provider removed old rules
from fresh calls, preserved the runtime assertion and kept the original
duplicate answers available to the suspended call.
In both modes a deferred initialization exception left the new rules
callable and the retry produced no stale output. The Modern check also
verified that a corrected reload removed a predicate published before
an ordinary directive threw.

The 2026-12-15 StrictIso rerun confirmed **93 matches, nine differences and two
exclusions** for Part 3. All 18 selected SWI-Prolog grammar cases matched.
The nine Logtalk differences cover two rule preparation choices, four expanded
error terms, two optional remainder checks and the meaning of empty braces.
Modern reproduced those nine results and the Part 2 nested qualification result.
Checking errors without binding variables in the observed exception preserved all
126 classifications. The [review of the ten differences](iso-parts2-3-conformance.md#differences-from-upstream)
identified no new processor gap.

The Trealla fixture reproduced GAP-47 on both paths. A rule asserted with only its head
qualified lost its calling module on execution and retraction. The related GAP-61 probe
showed that inspection retained redundant qualifiers and omitted the conversion of
qualified controls. Both fixes use the same normalized rule for execution and inspection.

### Reader corpus

[`IsoReaderCorpus`](https://github.com/kidoz/dotprolog/blob/main/tests/DotProlog.Compiler.Tests/IsoReaderCorpus.cs)
contains 600 input configurations derived from Part 1 clause 6 and the three
corrigenda. The original 365 inputs are unavailable. The new corpus uses the examples
recorded in the tracker where possible. Its IDs identify
the family and example, such as `control.escaped-quote.n` or `declared.xfy`. Each
case fixes the source text, terminator, quote flag and any operator declarations.
The ordinary tests and [selective replay](iso-part1-conformance.md#replay-a-case-by-id)
share the same corpus and expected terms. Use `just iso-group --suite reader`
to record both input routes for regression comparisons.

| Mode | Expected terms | Syntax errors | Representation errors | Total |
|---|---:|---:|---:|---:|
| StrictIso | 420 | 179 | 1 | 600 |
| Modern | 452 | 147 | 1 | 600 |

For GAP-01, `operand.xor` and `operand.module` check how initial operator declarations
affect parsing. For GAP-02, `bar.1001`, `bar.1100` and `bar.1105` check the functor
after an explicit declaration. The prefix examples and `infix.mod` replay GAP-03.
The `functor` cases for braces and lists check which spaces matter in GAP-04.
The `postfix.r3` case from [issue 16](https://github.com/kidoz/dotprolog/issues/16)
checks that declaring `r3` as a postfix operator makes `1r3` read as `r3(1)`.

Run the suite from the repository root with the .NET SDK. The cases require no ISO
PDFs, network access or external Prolog installation.

```sh
dotnet test --project tests/DotProlog.Compiler.Tests/DotProlog.Compiler.Tests.csproj -- --filter-class DotProlog.Compiler.Tests.IsoReaderCorpusTests
```

Two independent tests read the exact input as source and through `read_term/3`. Rejections require
a source diagnostic and a caught syntax error, except for `1.0e400`, which requires
`representation_error(max_float)` on stream input. For accepted input the tests check a single
term, the subsequent end of stream and the value obtained by consulting the term
as data inside a fact. The expected trees are built directly in C# and check numeric
types, functors, argument order, variable sharing and distinct anonymous variables.
The inventory test checks for duplicate inputs and pins both modes' rejection counts.

Coverage includes numeric bases, rounding and signs, character codes, Unicode boundaries,
quoted text in all three ISO quote modes, names, lists, braces, operator priorities and
all seven operator specifiers, comments, layout and end tokens. Priority 1 operators
test number and variable operands at priority 0. Paired inputs test the argument
priority limit at 999 and 1000 and distinguish `pre(a,b)` from `pre (a,b)`.
The set includes explicit
Modern extension outcomes. The smaller [escape fixture](https://github.com/kidoz/dotprolog/blob/main/tests/conformance/iso_reader_escapes.pl)
also runs in the StrictIso NativeAOT test with generated C# and consulted bytecode.

### Checklist verification

On 2026-12-15 all six local publication hashes matched the review inventory. The
working tree on macOS arm64 with SDK 10.0.405 produced the following results.

| Check | Result |
|---|---|
| `IsoReaderCorpusTests` | All 1,144 mode and input combinations passed, plus the inventory check |
| `iso_recheck.py` | 23 matches in each mode on consulted bytecode and direct IL, 92 comparisons |
| `iso_tracker_recheck.pl` | All 13 solution or error observations and the writer matched in each mode on both paths, including the four mode-specific expectations |
| `ConformanceTests` and `StrictIsoReviewTests` | 604 cases with `double_quotes=codes` and 125 review cases with default flags in each mode |
| Part 1 independent suite | 762 executable declarations passed on consulted bytecode, direct IL and standalone NativeAOT. One applicable declaration remains audit-only |
| Generated C# and calls across the compiled and consulted paths | 2,286 of 2,286 checks passed in each of the managed and NativeAOT runs |
| [Independent Parts 2 and 3 cases](iso-parts2-3-conformance.md#independent-comparisons) | 108 matches, 10 classified differences and eight exclusions across 126 distinct cases |

GAP-30 was marked fixed in 0.18.0, but both modes still rejected integers outside
the tagged range. The host now receives 42 and −42 for the two signs of
`18446744073709551658`. The CLI and direct IL programs returned 42 and 214 on macOS.
The StrictIso NativeAOT smoke test also checks −42 in generated and consulted code.

Two previously unverified rows have focused probes. The output test for 5.5.6 compares
direct and meta-called extension output with the StrictIso error path. The stream
test for 7.12.2 j requires the handler to catch a host I/O failure in each mode.

## Recheck evidence

The repository probe
[`iso_tracker_recheck.pl`](https://github.com/kidoz/dotprolog/blob/main/tests/conformance/iso_tracker_recheck.pl)
contains original cases for the source corrections above. Run it from the repository root:

```sh
dotnet run --project src/DotProlog.Tool -- run --mode strict-iso tests/conformance/iso_tracker_recheck.pl
dotnet run --project src/DotProlog.Tool -- run --mode modern tests/conformance/iso_tracker_recheck.pl
```

Each `result(Id, Required, Observed)` line records the expected formal error or complete answer
list separately from the observed outcome. The writer case prints its expected and actual
characters. This is an audit report: process success is not a conformance pass, and known
deviations are not asserted as correct behavior. It is separate from the passing
`strict_iso_review.pl` regression corpus and does not change that corpus's count.

On 2026-12-12 all eight original solution/error cases and the writer matched in both modes.
Three backquoted inputs and the quoted `dynamic` prefix require different outcomes by mode.
StrictIso rejects them and Modern accepts them. Part 1 6.4.7 supplies no backquoted term,
and `dynamic` is absent from the strict initial operator table. The quoted minus prefix control
works in both modes. The `modes/2` entries record both expectations.

The following observations were reproduced at `797eac5` on 2026-09-28:

| Case ID | Source / required outcome | Observed in StrictIso |
|---|---|---|
| `setof_existential` | 8.10.3.4 with Cor.3: succeeds; the existential qualifier must be preserved | Permission error on `(^)/2`; Modern succeeds. GAP-15 |
| `setof_unquantified` | 8.10.3.4: the otherwise similar unquantified goal fails | Fails; this cannot establish that the quantified example conforms |
| `writer_numbervars_ignore_ops` | Cor.3 7.10.5 e1: `numbervars(true)` remains effective with `ignore_ops(true)` | Prints `A`, as required |
| `power_negative_integer` | Cor.3 9.3.10.3 e: `type_error(float,2)` | Correct; GAP-35 remains closed |
| `mixed_division` | 9.1.5: `evaluation_error(float_overflow)` | Returns `0.0`. GAP-37 |
| `mixed_multiplication` | 9.1.5: `evaluation_error(float_overflow)` | Raises `evaluation_error(undefined)`. GAP-37 |
| `mixed_comparison` | 8.7.1: `evaluation_error(float_overflow)` | Fails. GAP-37 |
| `atan_large_integer` | 9.3.4: principal arc tangent; the probe uses a coarse interval around π/2 | Succeeds within that interval; not evidence of a required conversion-overflow error |
| `exp_underflow` | 9.3.5.3 d: `evaluation_error(underflow)` | Returns `0.0`. GAP-36 |

The reader total remains a historical aggregate from the original review report: 337 automatic
matches + 7 manual confirmations = 344, and 17 automatic deviations + 4 manual deviations = 21.
The full 365-case reader corpus is not retained in the repository; this recheck does not claim to
reproduce that aggregate or coverage of every case through consulted source.

## Keeping this page current

When a gap is fixed:

1. Add a regression case to `tests/conformance/strict_iso_review.pl`, or to the focused test suite
   for the component.
2. Set the gap's status to `Fixed in <version>`, and update the checklist rows that cite it.
3. Update the current counts and the Modern comparison. Leave the original audit intact.
   `just docs` runs `tests/conformance/iso_tracker_check.py` to check IDs, references and totals.
4. Correct the ledger or characteristics page that the gap contradicts.

New conformance behavior should get a row here before it is claimed on the ledgers.
