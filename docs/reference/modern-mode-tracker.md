# Modern mode tracker

This page records how DotProlog's default language mode, `Modern`, relates to ISO/IEC 13211,
requirement by requirement. It is the companion of the
[ISO conformance tracker](iso-conformance-tracker.md), which covers `StrictIso` and its known gaps.
Both modes aim to preserve the same ISO behavior. Modern adds extensions.
This page tracks known differences and corrections. Conformance remains partial.

The original results come from DotProlog at commit `797eac5`. The focused recheck on 2026-09-29
used `41fd728`, whose runtime behavior is unchanged; the intervening commits changed documentation,
a code comment, and a test string. Requirements are paraphrased. The ISO publications remain
authoritative, and clause numbers refer to them.

## Scope and method

The documents are the same as for the ISO tracker: ISO/IEC 13211-1:1995 with Technical Corrigenda
1, 2, and 3, ISO/IEC 13211-2:2000 (modules), and ISO/IEC TS 13211-3:2025 (grammar rules).

The original local review reports record the following historical aggregates. Their complete
harnesses, source snapshots, and per-case verdicts are not retained in the repository, so these
figures are not independently reproducible from this page:

- 443 probe files were run in both modes, 886 runs in all. 326 had identical output, diagnostics,
  and exit status, and 117 differed. These are file comparisons, not counts of passing conformance
  cases; they include support files, load-only cases, and expected failures.
- The local snapshot contained 366 entries of Ulrich Neumerkel's
  [ISO conformity testing table](https://www.complang.tuwien.ac.at/ulrich/iso-prolog/conformity_testing)
  and was run in `Modern`. The report classified 335 as matching its ISO column, and the other
  31 as 8 modifications (CHG-01), 22 extensions (EXT-01 to EXT-05), and the float zero gap
  (GAP-67). The live link does not pin that snapshot or replace the normative publications.
- The Modern surface was enumerated from the source: native built-in predicates, the bundled
  library, the operator table, flags, evaluable functors, syntax, directives, and options. The
  items were compared with the documentation and local probes. This inventory does not establish
  complete behavioral coverage of every listed predicate or requirement.

The [repository reader corpus](iso-conformance-tracker.md#reader-corpus) checks 580 inputs per mode.
Modern reads 434 as terms. Stream input raises 145 syntax errors and one
[float representation error](iso-processor-characteristics.md#float-input-limits).

The separate historical 365-case reader report recorded 303 automatic matches to the ISO baseline, 51
differences, and 11 manual cases in Modern, versus 337/17/11 in StrictIso. These raw differences
include permitted extensions and deliberate modifications as well as gaps. They are not a Modern
conformance-failure total, and the StrictIso tracker's 344/365 total must not be reused for Modern.

The [recheck evidence](#recheck-evidence) provides repository probes, stable case IDs, commands,
and expected and observed outcomes for the corrected findings. Those focused probes do not
reconstruct the historical corpora or validate their aggregate results.

Only the formal part of `error(Formal, Context)` is compared. Requirement rows whose Modern status
and cause match `StrictIso` are not repeated here; see
[requirements that differ from StrictIso](#requirements-that-differ-from-strictiso).

## Classes and status values

Part 1 5.5 lets a conforming processor add implementation specific features only for constructs
the standard leaves undefined, plus the additions that 5.5.1–5.5.12 name. Every Modern difference
from ISO is one of these classes:

| Class | Meaning |
|---|---|
| Conforms | Modern gives the result ISO requires |
| Extension | A permitted addition: a construct ISO leaves undefined, extra syntax that leaves the reading of conforming text unchanged (5.5.1), extra predefined operators (5.5.2), an extra type that meets 5.5.4, extra directives, side effects, control constructs, flags, built-in predicates and their error terms, evaluable functors, reserved atoms, or options (5.5.5–5.5.12). 5.4 requires each one to be documented |
| Modification | Modern changes the result ISO defines for conforming text or a conforming goal, and no 5.5 clause permits it. Such a difference must be corrected in the default processor |
| Gap | An unintended deviation |

Requirement rows use these status values:

| Status | Meaning |
|---|---|
| Done | No deviation found in the reviewed Modern cases; subject to the coverage limits above |
| Extension | Conforms, and the extensions in this area are permitted and documented |
| Modified | A modification applies (CHG-NN) |
| Partial | A gap applies, including an undocumented extension |
| Missing, Unverified, Optional | As in the ISO tracker |
| N/A | The requirement concerns the strictly conforming mode only |

When several apply, a row shows the first of Modified, Partial, and Extension. Gap severities
follow the ISO tracker.

## Summary

The [current checklist totals](iso-conformance-tracker.md#current-checklist) apply the
mode-specific rows below to the shared requirements. The table here preserves the
historical comparison updated for CHG-02 through CHG-07 only.
The [ISO tracker](iso-conformance-tracker.md#implementation-recheck) records later shared fixes.
These counts do not represent a new run of the original review.


| Area | Requirements | Done | Extension | Modified | Partial | Unverified | Optional | N/A |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Part 1 clause 5, compliance | 21 | 2 | 3 | 0 | 14 | 1 | 0 | 1 |
| Part 1 clause 6, syntax | 46 | 31 | 6 | 0 | 9 | 0 | 0 | 0 |
| Part 1 clause 7, concepts and semantics | 109 | 85 | 0 | 0 | 23 | 1 | 0 | 0 |
| Part 1 clause 8, built-in predicates | 87 | 60 | 2 | 0 | 25 | 0 | 0 | 0 |
| Part 1 clause 9, evaluable functors | 54 | 32 | 0 | 0 | 22 | 0 | 0 | 0 |
| Corrigenda 1, 2, and 3 | 70 | 64 | 0 | 0 | 6 | 0 | 0 | 0 |
| Implementation defined documentation | 32 | 18 | 0 | 0 | 14 | 0 | 0 | 0 |
| Part 2, modules | 63 | 25 | 0 | 0 | 33 | 0 | 4 | 1 |
| Part 3, grammar rules | 29 | 19 | 0 | 0 | 8 | 0 | 2 | 0 |
| **Total** | **511** | **336** | **11** | **0** | **154** | **2** | **6** | **2** |

- All six remaining [modifications](#modifications) from the review have been corrected in the default configuration.
- All seven Modern-specific findings have recorded fixes. Shared requirements and the historical coverage limits still apply.
- The extension inventory includes the string and rational types. An explicit host override
  that enables `double_quotes=string` is outside the ISO conformance target.

## Modifications

The original review identified seven changes to ISO behavior. CHG-01 was fixed earlier.
The following corrections are in the unreleased version. The tests cover these cases only.

| ID | Ref | Behavior after correction | Regression coverage |
|---|---|---|---|
| CHG-02 | 6.4, 5.5.1 | Declared postfix and infix operators take precedence over rational literals. After `:- op(200, xf, r3).`, `1r3` denotes `r3(1)` in both modes. Removing the operator restores the Modern literal. | `ModernModeTests` |
| CHG-03 | 5.5.4 b | Rationals have a distinct standard-order rank after integers. Arithmetic comparison still uses numeric value. | `RationalTests` |
| CHG-04 | 7.11.2.5, 8.17.1.3 | In both default engines, `set_prolog_flag(double_quotes, string)` raises `domain_error(flag_value, double_quotes+string)`. Only an explicit Modern startup override enables this non-ISO setting. | `StringTypeTests` |
| CHG-05 | 7.11.2.1 | Both modes enable character conversion at startup. The directive `:- char_conversion(x, y).` makes the next fact `p(x).` define `p(y)`. | `StrictIsoReviewTests`, `GeneratedFacadeTests` |
| CHG-06 | 8.17.2.3 | Looking up an unknown flag atom raises `domain_error(prolog_flag, Flag)` in both modes. The known integer limits remain valueless. | `PrologFlagTests` |
| CHG-07 | Part 2 6.3.1, 6.6.3, 6.6.4 | In both modes ISO exports require an import or qualification. Plain aliases remain available with Modern's `module/2` extension. | `ModuleTests`, `GeneratedFacadeTests`, `IlAssemblyEmitterTests` |

## Modern gaps

| ID | Severity | Ref | Gap | Status |
|---|---|---|---|---|
| MGAP-01 | Medium | 6.3.3, 6.3.4.2 | Both modes already read `X = - '->'(a,b)` as `X = -('->'(a,b))`. Modern still misread `X = \+ ;(a,b)` as a disjunction. The prefix has priority 900 and exceeds the right operand limit of 699. Both modes now reject it with DPL0004 and accept `X = (\+ ;(a,b))` | Fixed (unreleased) |
| MGAP-02 | Medium | 7.1.3, 5.5.10, 7.10.5 | Modern raises `evaluation_error(float_overflow)` for `inf` and `infinite`, and `evaluation_error(undefined)` for `nan`, including in `nan =:= nan`. No non-finite value reaches `writeq/1`. StrictIso rejects each name with `type_error(evaluable, Name/0)` | Fixed in 0.18.0 |
| MGAP-03 | Medium | 5.4, 7.4.3 | Rechecking all 41 native extensions confirmed that plain user definitions already took precedence in direct and constructed calls. The remaining cases involved `'*->'/2` in disjunctions, qualified calls and earlier compiled callers. `NativePredicateShadowingTests` checks the inventory and the fixes. Generated C# and direct IL tests load a replacement after installation | Fixed (unreleased) |
| MGAP-04 | Low | Part 2 6.2.6, Part 3 7.4.4 | Modern rejected module definitions and exports of `length/2` and `reverse/2` (DPL1019) and grammar rules defining `member//0` (DPL1007). `iso_library_names.pl` checks local and imported definitions, earlier calls and library visibility in unrelated modules. See also GAP-97 | Fixed (unreleased) |
| MGAP-05 | Medium | 5.4 | The [processor reference](iso-processor-characteristics.md#text-and-syntax) now covers the extra operators and their readings, double-quoted minus, the final full stop, Unicode layout, `spacing/1`, strings and rationals. The [language guide](../language-guide.md#arithmetic-extensions) covers arithmetic names, callable `(^)/2` and `sumlist/2` | Fixed (unreleased) |
| MGAP-06 | Low | 5.4 | Corrected the [writing and loading rules](../explanation/language-modes.md#reading-written-terms), flag inventory and [SWI comparisons](swi-compatibility.md#syntax-and-data-types). Modern displays unquoted text with `print/1,2` and enumerates `occurs_check`. A new `ensure_loaded/1` dependency already used the parent's entering quote convention. The recheck also found a separate StrictIso writer defect (GAP-100) | Fixed (unreleased) |
| MGAP-07 | Medium | Part 3 5.5.13, 7.13.5, EXT-14 | Modern expanded `m:([a], token)` correctly in a rule but `phrase/2,3` tried to call `m:(',')/4`. The shared grammar fixture checks qualification, binding time, answer order and cut scope | Fixed (unreleased) |

## ISO tracker gaps in Modern

The original comparison recorded 55 shared findings. Corrections now apply in both modes where
Modern has no recorded extension. The remaining special Modern classifications are:

| Gap | Modern | Notes |
|---|---|---|
| GAP-01 | Extension (5.5.2) | All 15 extra definitions are Modern-only (EXT-06, EXT-07) |
| GAP-03 | Closed | MGAP-01 covers the remaining Modern priority clash |
| GAP-05 | Extension (5.5.1) | With `double_quotes=atom`, Modern reads `"-"1` as the compound `-(1)` |
| GAP-06 | Extension (5.5.1) | Modern accepts a terminating full stop immediately before end of input |
| GAP-07 | Extension (5.5.1) | Modern accepts Unicode whitespace as layout and non-ASCII decimal digits in identifier continuations |
| GAP-09 | Closed | MGAP-03 covers native extension names and user-defined `'*->'/2` |
| GAP-10 | Conforms | No process stops |
| GAP-11 | Extension (5.5.9) | Modern provides extra predicates. User definitions take precedence for the names covered by MGAP-03 and MGAP-04 |
| GAP-12 | Extension (5.5.5) | Goal directives, documented |
| GAP-13 | Extension (Cor.3 5.5.12) | Modern accepts `spacing/1` in `write_term/2,3` (EXT-20) |
| GAP-15 | Conforms | Every existential example passes, including Cor.3 `setof/3` example 20. A `^` below the top of the goal runs the `(^)/2` extension predicate |
| GAP-30 | Closed | Both modes accept integer exit statuses beyond the tagged range and pass the low 32 bits to the host |
| GAP-35 | Closed | As in the ISO tracker |
| GAP-40 | Closed | MGAP-04 covers bundled Prolog library names in module text |
| GAP-41 | Closed | Both modes require qualification or import for ISO exports (CHG-07) |
| GAP-69 | Closed | MGAP-04 covers grammar rules defining bundled Prolog library names |
| GAP-94 | Conforms | The assertion failure affected StrictIso only. Both modes run the same module grammar regressions |
| GAP-100 | Conforms | The quoting defect affected StrictIso only. Modern accepts bare symbols and extended identifiers in its own output |
| GAP-101 | Conforms | Modern already ended symbolic control escapes at the letter. Both modes now preserve a following escaped quote |

## Extensions

Modern also supports exact rational terms. The literal `1r3` is available when it does not
conflict with an infix or postfix operator. Standard term order puts rationals after integers
and before strings. Arithmetic comparisons use numeric values. See [strings and rationals](iso-processor-characteristics.md#strings-and-rationals-in-modern) for clause conversion, evaluation and writing.


| ID | Clause | Extension | Documented |
|---|---|---|---|
| EXT-01 | 5.5.1 | The `\e` escape (code 27), also in `0'\e` | Yes |
| EXT-02 | 5.5.1 | The `\uXXXX` and `\UXXXXXXXX` escapes; a surrogate escape is a syntax error | Yes |
| EXT-03 | 5.5.1 | Back-quoted text denotes an atom | [SWI defaults to character codes](swi-compatibility.md#syntax-and-data-types) (MGAP-06 fixed) |
| EXT-04 | 5.5.1 | Unicode letters and letter numbers start atoms, combining marks and additional digits continue them, non-ASCII symbols can be solo characters and Unicode whitespace separates tokens | [Text and syntax](iso-processor-characteristics.md#text-and-syntax) |
| EXT-05 | 5.5.1 | An operator atom may stand as an operand (`X = -`, `- = -`). This affects only text that ISO rejects | Yes |
| EXT-06 | 5.5.2 | Modern adds prefix `dynamic`, `discontiguous`, `ensure_loaded`, `include`, `initialization`, `multifile` and `$`, and infix `:=`, `rdiv` and `.` | [Priorities, specifiers and readings](iso-processor-characteristics.md#initial-operator-table) |
| EXT-07 | 5.5.2 | Modern also adds `xor`, `*->`, `module`, `use_module` and `meta_predicate`. StrictIso omits all five (GAP-01 fixed) | [Initial operator table](iso-processor-characteristics.md#initial-operator-table) |
| EXT-08 | 5.5.4 | Strings follow numbers and precede atoms. Rationals follow integers. Both types survive conversion to and from clauses as data | [Strings and rationals](iso-processor-characteristics.md#strings-and-rationals-in-modern) |
| EXT-09 | 5.5.5 | The directives `module/2`, `use_module/1,2`, and `meta_predicate/1`. `use_module/1,2` accepts filenames and explicit host-configured `library(Name)` aliases; missing aliases produce DPL1009 and malformed specifications produce DPL1008 | Yes |
| EXT-10 | 5.5.5 | `initialization/2` with `now`, `after_load`, or `main` | Yes |
| EXT-11 | 5.5.5 | Any callable term as a directive; GAP-12 in `StrictIso` | Yes |
| EXT-12 | 5.5.6 | Side effects of extension predicates: `writeln/1` output, global variables, `freeze/2` wakeups, `print_message/2` output with the `message_hook/3` hook, process exit from `initialization(_, main)`, and the `format/3` and `with_output_to/2` sinks | Yes |
| EXT-13 | 5.5.7 | The soft cut `*->/2` | Yes. An ordinary definition of `'*->'/2` takes precedence (MGAP-03 fixed) |
| EXT-14 | Part 3 5.5.13 | Soft cut and qualification of complete grammar bodies. Source rules and `phrase/2,3` agree on both controls (MGAP-07). StrictIso expands literal non-terminals | Yes |
| EXT-15 | 5.5.8 | The flag `occurs_check`, with values `false` (initial), `true`, and `error` | Yes |
| EXT-16 | 5.5.9 | 163 extension predicates, [listed below](#extension-predicates) | The guide now covers [callable `(^)/2`](../language-guide.md#solutions-and-the-database) and [`sumlist/2`](../language-guide.md#streams-and-text) |
| EXT-17 | 5.5.9 | Extra error terms from extension predicates, such as `existence_error(variable, K)`, `domain_error(non_empty_atom, A)`, `type_error(rational, X)`, `type_error(text, X)`, `resource_error(finite_memory)`, and the formal `format_argument_type(D, Culprit)` | In part |
| EXT-18 | 5.5.10 | 12 evaluable functors: `e/0`, `inf/0`, `infinite/0`, `nan/0`, `max_tagged_integer/0`, `min_tagged_integer/0`, `integer/1`, `numerator/1`, `denominator/1`, `rational/1`, `rationalize/1`, and `rdiv/2`. No ISO expression yields a value of an extra type; `2^(-1)` raises `type_error(float, 2)` as Cor.3 requires. The three non-finite names raise [evaluation errors](iso-processor-characteristics.md#representation-limits) (MGAP-02 fixed) | Yes |
| EXT-19 | 5.5.11 | Reserved internal `$` names. StrictIso rejects user definitions, calls, meta-calls, declarations, and database access to them | Yes |
| EXT-20 | Cor.3 5.5.12 | Modern supports `spacing(standard)` and `spacing(next_argument)`. StrictIso rejects both with a write option domain error | [Text and syntax](iso-processor-characteristics.md#text-and-syntax) |
| EXT-21 | 5.5.1 | Digit separators: an underscore and following layout text — white space and comments — between digit groups of an integer, radix, or rational literal, so `1_000_000`, `0xFF_FF`, and `1_0r3` read as one number in source and in `number_chars/2`, `number_codes/2`, and `atom_number/2` (issue #14). Floats take no separators, and SWI-Prolog's single-space separator is not read | Yes |

### Extension predicates

The 163 extension predicates, grouped by area. † marks the 41 natively implemented predicates.
A static definition in plain user source replaces either kind of extension. Modern protects
native names in ISO module text and grammar rule heads. ISO modules may define or import
the other 122 predicates written in Prolog, including through grammar rules.

- **Arithmetic helpers (4):** `between/3`†, `succ/2`†, `plus/3`†, `rational/1`†
- **Associations (18):** `empty_assoc/1`, `is_assoc/1`, `put_assoc/4`, `get_assoc/3,5`,
  `gen_assoc/3`, `list_to_assoc/2`, `ord_list_to_assoc/2`, `assoc_to_list/2`, `assoc_to_keys/2`,
  `assoc_to_values/2`, `min_assoc/3`, `max_assoc/3`, `map_assoc/2,3`, `del_assoc/4`,
  `del_min_assoc/4`, `del_max_assoc/4`
- **Control (7):** `(^)/2`, `ignore/1`, `not/1`, `setup_call_cleanup/3`, `call_cleanup/2`,
  `freeze/2`, `frozen/2`
- **Database (1):** `assert/1`†
- **Errors and validation (11):** `must_be/2`, `is_of_type/2`, `instantiation_error/1`,
  `uninstantiation_error/1`, `type_error/2`, `domain_error/2`, `existence_error/2`,
  `permission_error/3`, `representation_error/1`, `resource_error/1`, `syntax_error/1`
- **Global variables (5):** `nb_setval/2`†, `nb_getval/2`†, `b_setval/2`†, `b_getval/2`†,
  `nb_current/2`†
- **Higher order (13):** `maplist/2..8`, `foldl/4..6`, `include/3`, `exclude/3`, `partition/4`
- **Input and output (15):** `format/1,2,3`, `print/1,2`†, `writeln/1`†, `tab/1`†, `tab/2`,
  `print_message/2`, `portray_clause/1,2`, `with_output_to/2`, `current_stream/1`†,
  `read_term_from_atom/3`, `term_to_atom/2`
- **Lists (27):** `append/3`, `member/2`, `memberchk/2`, `length/2`, `reverse/2`, `nth0/3,4`,
  `nth1/3,4`, `last/2`, `select/3`, `selectchk/3`, `subtract/3`, `intersection/3`, `union/3`,
  `delete/3`, `list_to_set/2`, `permutation/2`, `flatten/2`, `numlist/3`, `sum_list/2`,
  `sumlist/2`, `max_list/2`, `min_list/2`, `max_member/2`, `min_member/2`, `is_list/1`†
- **Loading (3):** `consult/1`†, `ensure_loaded/1`† as a predicate, `initialization/2`
- **Ordered sets (14):** `list_to_ord_set/2`, `ord_empty/1`, `ord_memberchk/2`, `ord_subset/2`,
  `ord_disjoint/2`, `ord_seteq/2`, `ord_union/2,3`, `ord_intersection/2,3`, `ord_subtract/3`,
  `ord_symdiff/3`, `ord_add_element/3`, `ord_del_element/3`
- **Pairs (4):** `pairs_keys_values/3`, `pairs_keys/2`, `pairs_values/2`, `transpose_pairs/2`
- **Solutions (8):** `findall/4`, `forall/2`, `aggregate_all/3,4`, `aggregate/3,4`, `call_nth/2`,
  `countall/2`
- **Sorting (3):** `msort/2`†, `sort/4`†, `predsort/3`
- **Strings (15):** `string/1`†, `string_length/2`†, `string_chars/2`†, `string_codes/2`†,
  `string_to_atom/2`†, `string_lower/2`†, `string_upper/2`†, `number_string/2`†,
  `split_string/4`†, `text_to_string/2`†, `string_concat/3`, `sub_string/5`, `string_code/3`,
  `term_string/2,3`
- **Terms (6):** `?=/2`, `variant/2`, `numbervars/3`, `setarg/3`†, `nb_setarg/3`†,
  `term_size/2`†
- **Text (9):** `atom_number/2`†, `atom_string/2`†, `atomic_list_concat/2,3`†, `upcase_atom/2`†,
  `downcase_atom/2`†, `char_type/2`†, `code_type/2`†, `atom_to_term/3`

Both modes preserve `bagof/3` and `setof/3` grouping when a program defines
its own `member/2`, `reverse/2` or `append/3` (GAP-66 fixed in 0.18.0).

## Requirements that differ from StrictIso

These rows of the ISO tracker have a different status, cause, or reviewed outcome in Modern.
Every other row inherits its status, subject to the coverage limits above; numerical probe counts
and mode-specific observations in the StrictIso notes are not inherited. Where a row cites a gap, the table in
[ISO tracker gaps in Modern](#iso-tracker-gaps-in-modern) gives the gap's Modern form.

**Part 1 clause 5: compliance**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 5.1 a | Prepare all conforming text for execution | Done | Done | The reader and user definitions cover GAP-02, GAP-04, MGAP-01 and MGAP-03 |
| 5.1 b | Execute conforming goals correctly | Done | Done | Both modes cover the database, all-solutions and arithmetic regressions (GAP-16 to GAP-21, GAP-66, GAP-99, MGAP-02) |
| 5.1 c | Reject text and read-terms whose syntax does not conform | Done | Extension | Modern accepts documented extensions. The original 303 automatic matches, 51 differences and 11 manual cases remain historical |
| 5.1 e | Offer a strictly conforming mode that rejects implementation specific features in text and during execution | Done | N/A | A requirement on the strictly conforming mode |
| 5.2 | Conforming and strictly conforming Prolog text | Done | Done | The operator priority and syntax corrections also apply to Modern (MGAP-01) |
| 5.3 | Conforming and strictly conforming goals | Done | Done | Ordinary goals use the shared ISO rules. Modern also runs extension goals (5.5.9) |
| 5.4 | Document implementation-defined and implementation-specific features | Done | Done | MGAP-05 and MGAP-06 fixed. Coverage is limited to the reviewed documentation |
| 5.5.1 | Extra syntax must not change the meaning of conforming text | Done | Done | CHG-02, GAP-02 and MGAP-01 corrected |
| 5.5.2 | Extra predefined operators | Done | Extension | EXT-06 and EXT-07 are documented with examples (MGAP-05 fixed) |
| 5.5.4 | Extra types | Done | Extension | EXT-08 covers strings and rational numbers (CHG-03 and MGAP-05 fixed) |
| 5.5.5 | Extra directives | Done | Extension | EXT-09 to EXT-11 |
| 5.5.6 | Extra side effects | Done | Extension | EXT-12. Direct and meta-called `writeln/1` each write one line in Modern |
| 5.5.7 | Extra control constructs | Done | Extension | EXT-13 |
| 5.5.8 | Extra flags | Done | Extension | EXT-15 |
| 5.5.9 | Extra built-in predicates | Done | Extension | EXT-16, EXT-17. MGAP-03 and GAP-66 fixed |
| 5.5.10 | Extra evaluable functors | Done | Extension | EXT-18. MGAP-02 fixed |
| Cor.3 5.5.12 | Extra options and errors for invalid options | Done | Extension | EXT-20. Invalid values raise instantiation or domain errors |

**Part 1 clause 6: syntax**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 6.3.1.2 | `-` followed by a numeric literal is a negative number, including after layout, a comment, or with `-` quoted | Done | Done | Both modes read `- 1`, `'-'1`, and `- /**/ 1` as `-1`; numeric conversions use the same rule |
| 6.3.1.3 | An operator atom as an operand has priority 1201 | Done | Extension | EXT-05 |
| 6.3.3 | Functional notation needs `(` immediately after the name | Done | Done | Both modes recognize adjacent argument lists after operator names (GAP-03, GAP-04, MGAP-01 fixed) |
| 6.3.4.2 | Prefix, infix, and postfix operators | Done | Done | The prefix priority limit applies to operator functors (MGAP-01 fixed) |
| 6.3.4.4, table 7 | Initial operator table | Done | Extension | StrictIso has 43 definitions. Modern has 58 (EXT-06, EXT-07) |
| Cor.1 6.3.7 | Double-quoted atoms | Done | Extension | Modern accepts `"-"1` under `double_quotes=atom` (GAP-05) |
| 6.4.2 | Name tokens | Done | Extension | `a.b` reads through the `.` operator (EXT-06), text that ISO rejects |
| 6.4.2.1 | Quoted characters and escapes; octal and hex escapes need a closing `\` | Done | Extension | EXT-01, EXT-02. Both modes agree on the control escape boundary (GAP-101) |
| 6.4.4 | Integer tokens, including `0'` character codes | Done | Extension | Declared operators take precedence over rational syntax. `0'\e` is EXT-01 |
| 6.4.5 | Float tokens | Done | Extension | `1.e2` reads as `'.'(1, e2)` through the `.` operator, text that ISO rejects |
| 6.4.7 | Back-quoted strings have no standard token or term | Done | Extension | EXT-03 |
| 6.4.8 | Other tokens and the end char | Done | Extension | Modern accepts `a.` at end of input (GAP-06) |
| 6.5 | Processor character set and character classes | Done | Extension | EXT-04 includes non-ASCII layout (GAP-07) |

**Part 1 clause 7: language concepts and semantics**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 7.1.1.1–7.1.1.4 | Variable sets, existential variables, free variables | Done | Done | GAP-15 does not occur |
| 7.1.3 | Floats | Done | Done | Finite binary64 with a single zero (GAP-67, GAP-99 and MGAP-02 fixed) |
| 7.1.6.3 | Iterated-goal term; Cor.3 applies it only to a term of the form `^(_, G)` | Done | Done | GAP-15 does not occur |
| 7.4.2 | Directives | Done | Extension | Declaration-only procedures are available (GAP-18). Modern also accepts goal directives (EXT-11) |
| 7.4.2.1 | `dynamic/1` | Done | Done | In Modern, `dynamic(length/2)` in plain user text reports DPL1005 for the static library procedure. A named module can declare its own dynamic `length/2` |
| 7.4.2.5 | `char_conversion/2` directive | Done | Done | Conversion applies from the directive onward |
| 7.4.2.8 | `ensure_loaded/1` | Done | Done | Calls see native extension names defined in the loaded unit. The dependency starts with the parent’s entering `double_quotes` value (MGAP-03 and MGAP-06 fixed) |
| 7.7.7 | Clause selection; the `unknown` flag | Done | Done | Undefined procedure handling follows the active flag |
| 7.8.3 | `call/1` | Done | Done | Callable errors name the whole source goal without internal helper names or partial side effects (GAP-70 fixed) |
| 7.8.9 | `catch/3` | Done | Done | GAP-10 does not occur |
| 7.10.4 | Write options, including the Cor.3 `variable_names/1` | Done | Extension | EXT-20 adds `spacing/1` |
| 7.10.5 a–e | Writing variables, numbers, atoms, and `'$VAR'(N)`; Cor.3 a1 writes a named variable unquoted | Done | Done | Quoted floats read back unchanged. The writer uses the active mode’s atom syntax (GAP-67, GAP-100 and MGAP-02 fixed) |
| 7.11.2.1 | `char_conversion` | Done | Done | Both modes start at `on` |
| 7.11.2.5 | `double_quotes` | Done | Done | Both modes start at `chars` and accept the three ISO values by default |
| 7.12.2 e | `permission_error` | Done | Done | User definitions of native extension names follow the ordinary procedure rules (MGAP-03) |

**Part 1 clause 8: built-in predicates**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 8.10.1 | `findall/3` | Done | Done | GAP-10 does not occur |
| 8.10.2 | `bagof/3` | Done | Extension | Both groups survive the `member/2` replacement (GAP-66 fixed). Example 9 in the original review uses Modern's nested callable `(^)/2`. All six error cases matched |
| 8.10.3 | `setof/3` | Done | Extension | Both groups survive the `member/2` replacement (GAP-66 fixed). Example 11 in the original review uses Modern's nested callable `(^)/2`. All six error cases matched |
| 8.10.2, 8.10.3 | `^` makes variables existential | Done | Done | Both modes support leading quantifiers (GAP-15 fixed) |
| 8.14.2 | `write_term/2,3` | Done | Extension | EXT-20 affects argument and list separators |
| Cor.1 8.14.4 | `current_op/3` | Done | Extension | Enumerates the extra operators (EXT-06, EXT-07) |
| 8.14.5 | `char_conversion/2` | Done | Done | Conversion starts enabled |
| 8.17.1 | `set_prolog_flag/2` | Done | Done | Both modes check read-only flags (GAP-31). The default engine rejects `double_quotes=string` |
| 8.17.2 | `current_prolog_flag/2` | Done | Extension | Unknown flag names raise a domain error. Modern also enumerates `occurs_check` (EXT-15) |

**Corrigenda 1, 2, and 3**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| Cor.3 7.1.6.3 a | Iterated-goal term only for `^(_, G)` | Done | Done | GAP-15 does not occur |
| Cor.3 8.10.3.4 | `setof/3` example 20 restores the 1995 list and must succeed with the existential qualifier retained | Done | Done | Example 20 succeeds |

**Implementation defined documentation**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 7.1.3 | Float parameters | Done | Done | Both modes use finite binary64 (MGAP-02 fixed) |

**Part 2: modules**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 4.1 a–c, 4.2, 4.3 | Prepare and execute conforming module text and goals | Done | Done | Both modes require imports or qualification for ISO exports |
| 4.1 e | The strictly conforming mode rejects implementation specific features | Done | N/A | A requirement on the strictly conforming mode |
| 4.4.2 | The module `user` | Done | Done | No plain aliases from ISO exports |
| 6.2.4.7 | Interface `char_conversion/2` | Done | Done | Conversion starts enabled |
| 6.2.6 | Clauses in bodies | Done | Done | Both modes accept local definitions of bundled Prolog library names (MGAP-04 fixed) |
| 6.2.6.1 | Examples | Done | Done | Both modes accept the original `length/2` and `reverse/2` indicators (MGAP-04 fixed) |
| 6.3.1, 6.3.2 | Visible database | Done | Done | The same visibility tests cover qualified and imported procedures (CHG-07, GAP-41) |

**Part 3: grammar rules**

| Ref | Requirement | StrictIso | Modern | Notes |
|---|---|---|---|---|
| 5.5.13 | Extra grammar controls are non-terminals in the strictly conforming mode | Done | Extension | EXT-14. Static and runtime paths agree in each mode (GAP-71 fixed) |
| 7.4.4 | Restrictions on grammar rule heads | Done | Done | Both modes check the grammar control and the expanded predicate (GAP-92). Both accept `member//0` (MGAP-04 fixed) |

## Recheck evidence

For MGAP-01, `TermReaderTests` checks the prefix priority boundary with
user-defined `fx` and `fy` operators, layout, error spans and recovery.
`IsoReadingTests` checks source and stream input. The C# and direct IL
emitters reject the invalid clause before producing output.
`SwiDifferentialTests` compares the valid minus expression and the
priority error with SWI-Prolog.

For MGAP-02, `ArithmeticTests` checks `is/2`, arithmetic comparisons and
`writeq/1` in both modes. The largest finite float, the negative minimum
subnormal, zero and the three unevaluated atoms read back as identical terms.
`SymbolTableTests` checks that the public input and numeric constructors
and the term table reject non-finite values. The separate `atan2/2` correction
applies to both modes (GAP-99).

For MGAP-05, `OperatorDeclarationTests` compares the initial tables and checks
the canonical readings of each extra priority. `TermReaderTests`, `LexerTests`
and `StrictIsoReviewTests` cover the quoted minus, layout and end of input.
`ModernModeTests` checks conversion of strings and rationals to and from clauses,
writing, evaluation and error terms. `WriteTermOptionTests` and `StrictIsoTests`
cover spacing and its errors. `BagofTests` and `StandardLibraryTests` check
callable caret and the list sum alias.

For MGAP-06, `TermWritingTests` checks display output and reads quoted
atoms, functors and operators back in the writing mode. `PrologFlagTests`
and `OccursCheckFlagTests` check flag visibility. `QuotedTokenTests` and
`IsoReadingTests` cover backquotes and the rejected `\s` escape.
`SourceLoadingTests` checks a child loaded under a host override with
different local settings in the parent and child. SWI-Prolog 11.0.3
with its default flags read back-quoted text as character codes, accepted
`\s` as a space and printed quotes around the atom `'two words'`.

The original probes in
[`tests/conformance/modern_tracker/`](https://github.com/kidoz/dotprolog/tree/main/tests/conformance/modern_tracker)
cover the corrected findings. Run each entry point in a fresh process from the repository root,
with Modern's default flags:

```sh
dotnet run --project src/DotProlog.Tool -- run --mode modern tests/conformance/modern_tracker/core.pl
dotnet run --project src/DotProlog.Tool -- run --mode modern tests/conformance/modern_tracker/module_call.pl
dotnet run --project src/DotProlog.Tool -- run --mode modern tests/conformance/modern_tracker/overridden_member.pl
```

The helper prints `observation(Id, Result)`, where `Result` is the complete `solutions(List)` or
`error(Formal)`. Compare the observations with the expectations below, since the
exit status alone says only whether the probe ran. The probes use the shared
helper `report.pl` and are separate from the pinned regression corpus.

The following results were reproduced at `41fd728` on 2026-09-29:

| Case ID | Expected outcome and basis | Observed in Modern |
|---|---|---|
| `default_double_quotes` | Documented Modern default: `solutions([chars])` | Matches |
| `rational_quoted_codes` | With that default, `error(type_error(integer,'1'))` | Matches; the quoted text is a list of characters, not codes |
| `rational_explicit_codes` | Modern rational syntax: `solutions([1r3])` | Matches; StrictIso instead reports `error(syntax_error(illegal_number))` |
| `bagof_existential` | 8.10.2: `solutions([[beta,alpha]])` | Matches; GAP-15 does not occur |
| `setof_existential` | 8.10.3: `solutions([[alpha,beta]])` | Matches; GAP-15 does not occur |
| `bagof_nested_caret` | Callable `(^)/2` extension: `solutions([[beta,alpha]])` | Matches; this is distinct from stripping a leading existential qualifier |
| `setof_nested_caret` | Callable `(^)/2` extension: `solutions([[alpha,beta]])` | Matches |
| `bagof_variable`, `bagof_nested_variable`, `setof_variable`, `setof_quantified_variable` | 8.10.2/3: `error(instantiation_error)` | All four match |
| `bagof_quantified_noncallable`, `setof_noncallable`, `setof_quantified_noncallable` | 8.10.2/3: `error(type_error(callable,23))` | All three match |
| `bagof_output_atom`, `setof_output_atom` | 8.10.2/3: `error(type_error(list,invalid))` | Both match |
| `bagof_output_tail`, `bagof_empty_bad_output`, `setof_output_tail` | 8.10.2/3: <code>error(type_error(list,[kept&#124;invalid]))</code> | All three match; six error cases per predicate are covered |
| `module_call_culprit` | 7.8.3.3: `error(type_error(callable,(write(marker),23)))`, without output from `write/1` | Historical observation: no side effect, but an internal `$write` culprit. Fixed in 0.18.0; `ModuleTests` is the current regression |
| `bagof_overridden_member`, `setof_overridden_member` | Public-library redefinition must preserve both answer groups, in either group order: `a-[10,30]` and `b-[20]` | The historical run returned only `solutions([a-[10,30]])`. Fixed in 0.18.0 (GAP-66) |

On 2026-12-15 all 22 Modern observations matched the expected outcomes above.
The module error named `(write(marker),23)` and emitted no marker.
The `overridden_member.pl` recheck returned `solutions([a-[10,30],b-[20]])`
for both predicates in both modes. `BagofTests` also covers replacements of
`reverse/2` and `append/3`. The nested-caret observations exercise a Modern extension.

## Command-line validation

The CLI rejects `--mode strict-iso --flag double_quotes=string` with an invalid-override
diagnostic. `ToolCommandTests` covers the earlier unhandled exception.

## Keeping this page current

1. Record each change to ISO behavior as a defect and document its correction with a regression test.
2. When a gap is fixed, set its status to `Fixed in <version>` here and in the ISO tracker if it
   is shared, and add a regression case that runs in both modes.
3. When the ISO tracker gains or closes a gap, run its probes in both modes and update
   [ISO tracker gaps in Modern](#iso-tracker-gaps-in-modern) and the summary counts.
4. Document every new extension when it is added, under the 5.5 category that permits it.
