# ISO Parts 2 and 3 conformance

This ledger maps the normative areas of ISO/IEC 13211-2:2000 and ISO/IEC TS 13211-3:2025 to
executable DotProlog evidence. It records clause identifiers and implementation behavior without
reproducing the licensed publications. Support is partial. Each test covers the behavior identified below.

The ledger uses the following evidence codes.

- **M** — focused managed tests in `ModuleTests`
- **G** — focused grammar tests in `GrammarTests`
- **C** — generated-C# installation and execution
- **A** — published NativeAOT execution
- **I** — selected [independent comparisons](#independent-comparisons) within the listed area
- **S** — SWI-Prolog comparisons for [modules](#module-comparisons-with-swi-prolog), [grammars](#grammar-comparisons-with-swi-prolog), [grammar calls across modules](#grammar-calls-across-modules) and [dynamic grammar updates](#dynamic-grammar-updates)
- **P** — documentation in the [runtime configuration and implementation characteristics reference](iso-processor-characteristics.md)

`P` identifies supporting documentation, not an executable test or permission to choose a different
result. The reference distinguishes configuration, implementation-defined behavior, extensions, and
required ISO behavior. Known deviations are recorded in the [conformance tracker](iso-conformance-tracker.md).

## Part 2 modules

| Area | Implemented behavior | Evidence |
|---|---|---|
| 4.4, 6.2.1 module `user` | An explicit interface for `user` must precede both explicit and unbracketed bodies, including across consultations | M/P |
| 5.1, 6.2.3–6.2.5 module text | Interfaces and multiple bodies are bracketed, paired, ordered per module, non-contiguous, and nestable only through `user` | M/C/A |
| 5.2.1 module syntax | `:/2` is predefined at priority 600 and module-local operator tables govern reading and writing | M/P |
| 6.2.4 interface directives | `export/1` and `metapredicate/1` supply names for `reexport/1,2` in either interface order within a text. Direct exports reserve local names across consultations. A duplicate interface preserves the original reader and exports. `op/3`, `char_conversion/2` and `set_prolog_flag/2` prepare body state without changing subsequent interface parsing | M/C/A/S |
| 6.2.5 body directives | `iso_module_execution.pl` checks earlier calls through later imports and accumulated body reader state. Host tests also load providers after generated C# and direct IL installation | M/C/A/I/S/P |
| 6.2.5–6.2.6, Part 3 7.4.4 library names | `iso_library_names.pl` checks earlier calls, local definitions, imports into named modules and `user`, and grammar rules sharing library indicators. Both modes run the fixture in consulted bytecode, generated C# and direct IL | G/C/A/P |
| 6.2.6 clauses | `iso_module_clauses.pl` checks discontiguous clauses, repeated answers and cut scope across bodies. Module tests check rejected declarations and reconsultation. Generated C# and direct IL tests extend installed multifile definitions | M/C/A/P |
| 6.2.2, 6.3 visible database | Multiple paths to one procedure share a callable definition. Execution and `clause/2` preserve the same clause order. Different defining modules for the same visible indicator conflict. Encoded procedure keys do not collide with colon-bearing user atoms | M/C/A/S |
| 6.4 calling context | `iso_module_meta.pl` checks forwarded goals, explicit and delayed qualification, shared variables, trace results on backtracking and the templates of all eleven built-in metapredicates | M/C/A/I/P |
| 6.4.2 context-sensitive built-ins | `iso_module_context.pl` checks operator, conversion and flag changes, buffered input and the six output forms. Plain calls and `user:` share state. Generated C# and direct IL preserve the selected reading rules | M/C/A/P |
| 6.5 term/clause conversion | `iso_module_conversion.pl` checks delayed module and goal bindings, shared variables, cut scope and retrieval of converted bodies for source and asserted clauses | M/C/A/I/S |
| 6.6 execution | `iso_module_execution.pl` checks reexport lookup, defining-module helpers and backtracking through abolition and redefinition. Host tests check explicit imports, module-local `unknown` actions and warning text | M/C/A/S/P |
| 6.7 control constructs | `iso_module_controls.pl` checks cut scope, recovery context, throws on backtracking, rethrows and variable sharing in copied exceptions. Host queries check nested callable errors before output | M/C/A/P |
| 6.8 predicate properties | Static/dynamic, public/private, built-in, multifile, exported and metapredicate properties are accepted. Reflection distinguishes each immediate import source from the single defining module. Public and private describe clause access independently of export (GAP-55) | M/C/A/S |
| 6.9.1 flag | `iso_module_meta.pl` checks that `colon_sets_calling_context` enumerates once as `true`. Rejected changes preserve the caller for imported and explicitly qualified calls | M/C/A/P |
| 6.10.1 module errors | `iso_module_errors.pl` checks missing modules, implicit access and modification, unbound prototypes and malformed property patterns. Invalid mode declarations receive a source diagnostic before any entry in the directive is exported | M/C/A/P |
| 7.2 module predicates | `current_module/1` includes interfaces without bodies. `iso_module_visibility.pl` checks both predicates and verifies property answers across abolition. Host queries check interfaces and import paths added between answers (GAP-84, GAP-85) | M/C/A/S/P |
| 7.3 retrieval | `clause/2` preserves the initial matches across abolition and multifile additions. `current_predicate/1` validates indicators and enumerates each visible procedure once across updates and shared import paths (GAP-20, GAP-73). `iso_module_retrieval.pl` checks source atoms that resemble compiled keys and the complete culprit for invalid qualified heads (GAP-86, GAP-87) | M/C/A/I/S/P |
| 7.4 modification | `asserta/1`, `assertz/1`, `retract/1` and `abolish/1` reject implicit updates through imports and re-exports, including in the default `user` module. Explicit updates at the defining module are visible through each import path. Qualification preserves static protection for built-ins and controls (GAP-53). `iso_module_errors.pl` checks malformed indicators, competing errors and qualified heads (GAP-88). `iso_module_updates.pl` checks negation, recursive assertions and duplicate matches across abolition and redefinition. Host tests check imports after a rejected assertion (GAP-89, GAP-90) | M/C/A/I/S/P |

Part 2 permits optional inaccessible-procedure and dynamic-module extensions. DotProlog implements
neither: every ISO-module procedure is reachable by explicit qualification, and modules are created
by preparing interfaces rather than by a runtime module-creation predicate. Filesystem loading is an
extension. Both modes require an import or qualification to call an ISO export from another
module. Plain aliases are limited to the Modern `module/2` extension.

### Module execution checks

`ModuleConformanceTests` runs 19 module programs and four [grammar programs](#grammar-execution-checks)
in StrictIso and Modern.
Each program gets a fresh engine. The runner checks the entry point before calling
the verification goal on consulted bytecode, direct IL, generated C# and a NativeAOT
build of the generated C#. The programs collect ordered answers inside Prolog.
The host also compares the text produced by the module I/O fixture.

For example, `iso_module_boundaries.pl` gives one module a private operator,
character conversion and a different double-quote setting. A second module imports
one predicate. The checks distinguish the imported answers from the same name in
`user` and verify that the reader settings stay in the defining module.

Five other programs check module boundaries from different directions.

- `iso_module_user.pl` combines implicit and explicit clauses in `user` and
  retrieves a separate definition of the same predicate from another module.
- `iso_module_selection.pl` follows a selective reexport through a second,
  full reexport. Only the selected library predicate reaches the client.
- `iso_module_readers.pl` reads the same input under two sets of operators,
  character conversions and quote settings, then checks the client's settings.
- `iso_module_trace.pl` checks the calling context and variable sharing as
  a metapredicate returns successive answers.
- `iso_module_recovery.pl` checks which module handles a throw on backtracking,
  which bindings unwind and which variables stay shared in the caught term.
  It also checks that a rethrow reaches the outer handler.

Seven malformed inputs must produce matching diagnostics during consultation,
C# generation and IL emission in both modes. StrictIso also rejects three
compatibility directives. Neither compiler may emit code for rejected input.

Run the local checks with the .NET SDK and a NativeAOT toolchain. The two
environment switches enable the generated programs. Without them the managed
bytecode, direct IL and diagnostic checks still run.

```sh
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1 MSBUILDDISABLENODEREUSE=1 \
  dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
    --filter-class Integration.Tests.ModuleConformanceTests
```

The [coverage report](iso-part1-conformance.md#requirement-and-execution-coverage)
also tracks 16 independent examples. StrictIso runs all 16 on four single-backend
paths. Modern repeats the one documented qualification difference on those paths.
Both modes run all 16 examples on each of the six [mixed paths](#mixed-module-calls).

## Part 3 definite clause grammars

| Area | Implemented behavior | Evidence |
|---|---|---|
| 7.4.2, 7.13.3 indicators | `dynamic/1`, `multifile/1`, and `discontiguous/1` validate complete selections of `Name//Arity` indicators, including the two extra arguments and proper list tails (GAP-91) | G/C/A/P |
| 7.4.4 restrictions | Grammar heads cannot be grammar controls or expand over predefined procedures. StrictIso permits literal colon and soft-cut non-terminals inside modules (GAP-92) | G/I/P |
| 7.5.1 coexistence choice | `iso_grammar_preparation.pl` checks source order across module bodies for mixed ordinary clauses and grammar rules. [Dynamic grammar updates](#dynamic-grammar-updates) also check inspection and removal of asserted rules and the visibility of updates on backtracking (GAP-93) | G/C/A/S/P |
| 7.13.1–7.13.2 rules and semicontexts | Two-token look-ahead works for parsing and generation. Empty bodies and asserted rules can push terminals back. Invalid semicontexts are rejected | G/C/A/I/S |
| 7.13.4 missing nonterminal | Missing calls use the expanded predicate indicator, including the lookup module where applicable. With `unknown=fail` they fail | G/C/A/P |
| 7.13.5 logical expansion | Static, asserted, and runtime-built grammar bodies defer nested variables until execution; conditional recognition leaves variable alternatives unbound | G/C/A |
| 7.14.1–7.14.10 required controls | Empty and non-empty terminals, conjunction, alternatives, if-then-else, braces, `call//1`, `phrase//1`, and cut are implemented. Source, asserted and runtime bodies preserve module lookup. Braced cuts commit outer alternatives and nested grammar cuts stay local (GAP-74, GAP-94) | G/C/A/I/S |
| 7.14.11–7.14.12 optional controls | `\+//1` and standalone `->//2` are present. Negation defers the nested grammar until execution and isolates its cut. Standalone if-then commits to the first condition answer (GAP-75, GAP-94) | G/C/A/P |
| 8.18.1 `phrase/2,3` | Parsing/generation, re-execution, runtime expansion, error priority, and third-argument steadfastness are covered | G/C/A/I/S |
| 8.18.1.3 errors | Tests distinguish an invalid body element from an invalid expanded goal, preserve explicit qualification and shared variables, and cover partial, improper and cyclic lists (GAP-63, GAP-75, GAP-95, GAP-96) | G/C/A/I/P |

DotProlog checks the input sequence in both forms. The third argument of `phrase/3`
is unified with the remainder after the body succeeds, without a separate list check.
An invalid semicontext is rejected during source preparation. Modern mode additionally recognizes
soft cut and module qualification as grammar control extensions. In Modern,
`iso_grammar_preparation.pl` checks qualification of sequences, delayed calls,
cuts and terminals (MGAP-07). StrictIso treats both extensions as ordinary
non-terminals in source rules and in `phrase/2,3`.

The [ISO standards review](iso-part1-conformance.md#iso-standards-review) records the
interface-reader and runtime grammar defects found in the local PDFs and their regression paths.
The shared 125-case fixture includes 22 grammar cases, with complete solution sequences and
unreachable-variable branches checked through generated and consulted execution.

### Grammar execution checks

The [module test command](#module-execution-checks) also runs four grammar programs
on consulted bytecode, direct IL, generated C# and NativeAOT in both modes.

- `iso_grammar_preparation.pl` combines grammar rules with ordinary clauses and checks
  their order after insertion and removal. It also checks module lookup and error terms.
- `iso_grammar_controls.pl` checks repeated answers, partial lists, soft cut and
  undefined non-terminals with `unknown` set to `error` and then `fail`.
- `iso_grammar_sentences.pl` parses and generates sentences. The host independently
  combines six subjects with 14 verb phrases. It checks all 84 answers in order and
  verifies that both `phrase/2` and `phrase/3` with an empty remainder stop there.
- `iso_grammar_routes.pl` imports two non-terminals, checks their expanded
  arities, generates all four routes in order and verifies that parsing
  preserves the unconsumed list, including an open tail.

For each of these five module programs and the route grammar, a StrictIso test
changes one detail in memory and checks that the verification goal fails.

Eleven invalid inputs cover rule heads, bodies, pushback lists and declarations.
Consultation and both compilers must return identical diagnostics, and rejected
inputs must produce no C# or IL.

The [coverage report](iso-part1-conformance.md#requirement-and-execution-coverage)
also includes 59 independent rule preparation cases and 43 independent grammar
queries. Modern repeats the two preparation differences and seven query differences
on the single-backend paths. Both modes run all 43 queries on the six [mixed paths](#mixed-grammar-calls).

## Independent comparisons

The StrictIso Release rerun on macOS arm64 on 2026-12-15 compared 126 selected cases from
three upstream projects. **108 matched, 10 differed and 8 were excluded.** Each case
counts once. Consulted bytecode, direct IL, generated C# and the NativeAOT build
of that C# agreed on all 59 runtime cases. The test host, generated application
and native executable also agreed on whether to accept each of 59 grammar rules.

| Area | Matched upstream | Different | Excluded |
|---|---:|---:|---:|
| Part 2 imports, metapredicates and qualified control | 8 | 1 | 4 |
| Part 2 clause inspection and updates | 7 | 0 | 2 |
| Part 3 Logtalk grammar preparation | 57 | 2 | 0 |
| Part 3 Logtalk `phrase/2,3` | 18 | 7 | 2 |
| Part 3 SWI-Prolog grammar execution | 18 | 0 | 0 |

The **104 grammar cases** account for 93 matches, nine documented differences
and two exclusions for Logtalk object privacy. Of the 102 applicable cases,
43 run grammar queries and 59 check rule preparation.

The adapter checks exceptions with `subsumes_term/2`. A wildcard in the expected
error can match any culprit. A variable in the observed error cannot stand in for
a required culprit such as `foo/2`. For Logtalk `phrase_3_06` through `phrase_3_09`,
the adapter also compares the expanded goal by term identity after naming its
variables in order of first occurrence. This catches a bound remainder, a split
list tail or a token shared in the wrong position. The stricter checks preserved
every case classification.

The runner checks the SHA-256 of each file before reading any examples. The pinned sources are
Paulo Moura's Logtalk 3.101.0 [imports](https://github.com/LogtalkDotOrg/logtalk3/blob/11dfd24eb6673250be996012489e65c0f9370a7c/tests/logtalk/directives/use_module_2/tests.lgt),
[grammar translation](https://github.com/LogtalkDotOrg/logtalk3/blob/11dfd24eb6673250be996012489e65c0f9370a7c/tests/logtalk/dcgs/tests.lgt)
and [phrase methods](https://github.com/LogtalkDotOrg/logtalk3/blob/11dfd24eb6673250be996012489e65c0f9370a7c/tests/logtalk/methods/phrase_2_3/tests.lgt),
Jan Wielemaker's SWI-Prolog [metapredicate](https://github.com/SWI-Prolog/swipl-devel/blob/04a900ba3785a706092703f3572ebee53b064cae/tests/core_lang/test_meta_predicate.pl#L107-L125)
and [module control](https://github.com/SWI-Prolog/swipl-devel/blob/04a900ba3785a706092703f3572ebee53b064cae/tests/db/test_module.pl#L84-L85)
tests, and Ulrich Neumerkel's [grammar tests](https://github.com/SWI-Prolog/swipl-devel/blob/04a900ba3785a706092703f3572ebee53b064cae/tests/core_lang/test_dcg.pl).
Trealla supplies the [module database cases](https://github.com/trealla-prolog/trealla-prolog/blob/f42247432cc3217d7d302688efd2d087aac9cc1c/tests/sundry/clause_retract_module.pl)
and [expected answers](https://github.com/trealla-prolog/trealla-prolog/blob/f42247432cc3217d7d302688efd2d087aac9cc1c/tests/sundry/clause_retract_module.expected).
The files stay upstream under their respective licenses. The runner downloads them at test time.

The adapter reads all 92 declarations from the three Logtalk test files and 25 selected
SWI-Prolog declarations. It translates module scaffolding to ISO interfaces and bodies,
removes Logtalk object dispatch, and checks the original outcomes. Four import aliases or
argument templates and two object privacy checks have no direct counterpart here.
For Logtalk's `expand_term/2` cases the adapter submits the enclosed rule for preparation.
These cases check acceptance or rejection only. Runtime tests include cuts, exceptions,
steadfastness and ordered solutions with pushback. The bounded SWI-Prolog generator uses
local definitions of `between/3` and `length/2` for its input modes.

The adapter also reads nine Trealla answer rows. Each case starts with a fresh engine
and an explicitly declared module with empty dynamic predicates. The runner compares
the ordered answers, including the shared variable in a retracted rule. Two cases are
excluded because one needs `clause/3` references and the other assumes failure for
a missing module where Part 2 requires an exception.

Trealla's `t_retract_rule` exposed GAP-47 again. When an assertion qualifies only
the head, the body retains the caller's context. Qualifying the entire clause sets
the context for both head and body. A related check reproduced GAP-61. The shared
`iso_module_assertions.pl` fixture now checks both corrections in Modern and StrictIso
on consulted bytecode, generated C# and direct IL. It checks variable identity,
transparent cuts, nested control goals and redundant qualification.

### Mixed module calls

The runner splits each of the 16 applicable module cases into two parts. It
installs the generated predicates and their module interfaces in a fresh engine,
then loads the other predicates with `ConsultText`. That source runs as internal
bytecode, including inside the NativeAOT executable. Before running the query,
the runner checks that `check/0` and the predicate it depends on have entry points
of the expected kinds.

| Cases | Where execution crosses between generated code and bytecode |
|---|---|
| Two Logtalk imports | The caller invokes `p/1` or `bar/1`. The latter calls back into the client through `baz/1`. |
| Six SWI-Prolog metapredicate cases | The client calls the provider's `m/2`, `m/3` or `m2/3` with qualified or shared arguments. |
| One SWI-Prolog qualified control case | Two bodies of `test_module` separate the query from `t/1`. |
| Seven Trealla database cases | Each test calls `setup/0` before inspecting or updating the predicates in `crm`. |

Direct IL, generated C# and the NativeAOT build of that C# each run both call
directions. In `generated-to-consulted` the compiled caller invokes a bytecode
provider. In `consulted-to-generated` the bytecode caller invokes a compiled
provider. StrictIso and Modern use the same upstream expectations. These runs
repeat existing cases and leave the 126-case inventory unchanged.

An offline regression test also imports a metapredicate that calls back into
the client. Both modules define `item/1` with different answers. The test
checks the client's complete answer sequence, including a duplicate, in both
directions between direct IL and consulted bytecode.

### Mixed grammar calls

The runner repeats all 43 executable grammar cases in both directions for the
same three backends. It checks the entry points before running each query, then
compares the result with the original expectation or the documented difference.
The 59 preparation cases have no query to run.

| Cases | What crosses the boundary |
|---|---|
| Nine SWI-Prolog cases with named rules | The caller runs `phrase/2` or `phrase/3` against a nonterminal on the other side. The cases cover ordinary and braced cuts, exceptions under negation, and backtracking with pushback. The two generators compare all nine and eight answers respectively, in order and with duplicates. |
| 25 Logtalk and nine SWI-Prolog cases without named rules | The caller checks the result of a helper that runs the original goal. The helper passes each named variable once, keeping repeated occurrences shared and anonymous variables independent. The caller catches exceptions and checks their terms. |

The default integration tests also exercise both directions with direct IL
and consulted bytecode. Local examples check repeated answers, a cut that
removes a later solution and an exception raised on backtracking. These examples
are separate from the independent inventory.

### Differences from upstream

The review of the ten differences recommends keeping seven results, including the
rejection of a rule that would redefine unification. Two cases depend on one optional
list check. One concerns when to diagnose an invalid source rule. The gate checks
each observed result separately and flags changes for review.

Modern reproduced all ten StrictIso results below. The eight runtime cases agreed
across all four paths. The two preparation cases agreed across all three hosts.
Separate consulted and direct IL runs in both modes confirmed that installing
`(=) --> b, c.` raises `DPL1007` and that `p --> {3}.` loads before `phrase(p, [])`
raises `type_error(callable, 3)`.

| Upstream case | StrictIso result and ISO basis | Recommendation |
|---|---|---|
| SWI `qualify` at line 118 | SWI returns only the inner qualifier. Part 2 6.1.1.3 selects the inner module for lookup. The argument is already qualified, so 6.4.3 supplies no reason to rewrite its value. | Preserve both qualifiers as data. Calling the argument already selects the inner module. |
| Logtalk `dcgs_graphic_02` | Logtalk expands a term. The adapter tries to install a rule whose head would define the built-in `=/2`. Part 3 7.4.4 restricts such heads and 7.13.4 leaves processor handling of collisions implementation-defined. | Keep rejecting the rule. Successful expansion alone gives no evidence that the rule can be installed. |
| Logtalk `dcgs_bypass_02` | Logtalk rejects a number inside braces during expansion. Under Part 3 7.13.5 and 7.14.7 the enclosed term becomes a goal. A number cannot form a clause goal under Part 1 7.4.3 and 7.6.2. | Keep the [same error timing as ordinary clause bodies](#when-a-numeric-goal-is-diagnosed). |
| Logtalk `phrase_3_06` through `phrase_3_09` | Logtalk identifies the number inside braces. Expansion succeeds, then conversion to a goal fails. Part 3 8.18.1.3 e identifies the whole expanded goal as the culprit. Cases 08 and 09 repeat the same query. | Keep the expanded culprit. A bare number that prevents expansion falls under 8.18.1.3 b instead. |
| Logtalk `phrase_3_11` and `phrase_3_13` | Logtalk checks the remainder before calling the missing nonterminal. DotProlog reports the missing procedure. Part 3 8.18.1.3 h permits a separate list check on the remainder. | Either choice is permitted. Retain the documented behavior unless the compatibility cost below is accepted. |
| Logtalk `phrase_3_15` | Logtalk treats empty braces as an empty sequence. Part 3 7.13.2 and 7.14.7 distinguish the atom `{}` from the one-argument control `{Goal}`. An undefined `{}/2` raises a missing-procedure error. | Preserve user-defined `{} --> [mark].` as a rule that consumes a token. The empty sequence is `[]`. |

#### What the alternatives change

An isolated Release build applied the input list check to the remainder before
grammar expansion. Only `phrase_3_11` and `phrase_3_13` changed, on both managed
paths. A second build also rejected literal numbers in braced source goals during
grammar translation. This changed only `dcgs_bypass_02` in addition, bringing the
experimental result to **111 matches, 7 differences and 8 exclusions**. The shipped
behavior and comparison baseline remain unchanged.

Enabling 8.18.1.3 h would change all three calls below to raise `type_error(list, Rest)`
before running the grammar.
[DotProlog](iso-processor-characteristics.md#definite-clause-grammars) runs the grammar
with a fresh remainder and unifies it with the third argument after success.

| Query | Current result |
|---|---|
| `phrase([], [], bad)` | Fails |
| <code>phrase([], [token&#124;Tail], [token&#124;end])</code> | Succeeds with `Tail = end` |
| `phrase({throw(entered)}, [], bad)` | Throws `entered` |

`IsoRecheckTests` exercises these boundaries in both modes, including nested module
lookup, user-defined empty braces, and the two callable error forms. The upstream
comparison continues to count the original declarations once each.

#### When a numeric goal is diagnosed

The compiler translates a braced grammar goal into an ordinary clause goal. In both
language modes DotProlog lets the caller catch a callable error if execution reaches
that goal. Rejecting the source during preparation would also prevent unrelated clauses
in the file from loading. This timing is a DotProlog compatibility choice for invalid
source goals. The ISO clause conversion rules do not make a number callable.

| Source or operation | Result |
|---|---|
| `p :- 42.` or `p --> {42}.` | Loads. Calling `p` or running `phrase(p, [])` raises `type_error(callable, 42)`. |
| `p :- fail, 42.` or `p --> {fail}, {42}.` | Loads. The earlier failure prevents the error. |
| `p :- call((fail, 42)).` | Loads. Calling `p` checks the whole meta-call argument first and raises `type_error(callable, (fail, 42))`. |
| `p(G) :- G.` or `p(G) --> {G}.` | The runtime binding determines what gets called. `true` succeeds and `42` raises a callable error. |
| `p --> 42.` | Preparation rejects a number in nonterminal position with `DPL1007`. |
| `phrase({42}, [])` | Runtime conversion reports the expanded goal as the culprit under 8.18.1.3 e. |
| `assertz((p :- \+ 42))` | The rule is stored. Calling `p` raises `type_error(callable, 42)`. A preceding failure in the body prevents the error. |
| `assertz((p :- fail, 42))` | Assertion checks the whole body before changing the database and reports `type_error(callable, (fail, 42))`. |

`IsoRecheckTests.LiteralGoalsInClausesAndGrammarBracesRaiseOnlyWhenReached`
checks the source cases. The same goals gave identical results on consulted bytecode,
generated C# and direct IL. To find numeric goals without executing the source,
run `dotnet prolog lint --enable-rule DPL3055 program.pl`. The
[numeric goal warning](../linting.md#opt-in-numeric-goals) is opt-in because it also
flags intentional error probes such as the two in `iso_conformance.pl`.

### Reproduce the comparison

Run from the repository root with network access and a NativeAOT toolchain.
The report lists each identifier, execution path, status, difference or exclusion,
and unexpected failure.

```sh
DOTPROLOG_RUN_EXTERNAL_CONFORMANCE_TESTS=1 \
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 \
DOTPROLOG_RUN_AOT_TESTS=1 \
DOTPROLOG_PARTS_REPORT_PATH="$PWD/artifacts/iso-parts2-3.json" \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*IndependentModuleAndGrammarExamples'
```

The external switch alone runs consulted bytecode, direct IL and both mixed
directions between them. The managed test host emits and loads the IL assembly
for each fixture. The compiled switch adds generated C#. With both switches
enabled, the AOT switch also builds and runs a standalone native executable
from the same generated source. Each runtime case gets a fresh engine.
The preparation cases include invalid rules. Each host reads those rules at
runtime through `ConsultText`. Accepted rules compile to internal bytecode.

| Report array | Runtime observations | Preparation observations | Exclusions | Total rows |
|---|---:|---:|---:|---:|
| `results` (StrictIso) | 59 × 4 | 59 × 3 | 8 | 421 |
| `modernRecheck` (ten differences only) | 8 × 4 | 2 × 3 | 0 | 38 |
| `mixedModules.strictIso` | 16 × 2 directions × 3 backends | 0 | 0 | 96 |
| `mixedModules.modern` | 16 × 2 directions × 3 backends | 0 | 0 | 96 |
| `mixedGrammars.strictIso` | 43 × 2 directions × 3 backends | 0 | 0 | 258 |
| `mixedGrammars.modern` | 43 × 2 directions × 3 backends | 0 | 0 | 258 |
| `mixedSwiModules.strictIso` | 24 × 2 directions × 3 backends | 0 | 0 | 144 |
| `mixedSwiModules.modern` | 24 × 2 directions × 3 backends | 0 | 0 | 144 |
| `mixedSwiGrammars.strictIso` | 48 × 2 directions × 3 backends | 0 | 0 | 288 |
| `mixedSwiGrammars.modern` | 48 × 2 directions × 3 backends | 0 | 0 | 288 |
| `mixedGrammarUpdates.strictIso` | (24 + 5 + 1) × 2 directions × 3 backends | 0 | 0 | 180 |
| `mixedGrammarUpdates.modern` | (24 + 5 + 1) × 2 directions × 3 backends | 0 | 0 | 180 |

These counts assume all three switches. Count distinct IDs in `results` for the
upstream comparison. Both modes use `double_quotes=codes`. The ISO interface
syntax itself still relies on repository tests. The [Part 1 inventory](iso-part1-conformance.md)
is separate.

### Module comparisons with SWI-Prolog

A separate set of **24 repository queries** passed on SWI-Prolog 11.0.3 and on
StrictIso consulted bytecode and direct IL on macOS arm64. These queries are
outside the 126 upstream cases.
Each starts with a provider, a selective re-export, a full re-export and a consumer.
The two programs use their native module declarations with the same predicates and goals.
Each query compares all ordered solutions with a fixed answer, including duplicates and
empty results. The cases check visible and hidden names, explicit qualification,
direct imports, predicate properties, clause inspection, assertion order, retraction,
abolition and updates during enumeration.

The mixed tests split the provider and client between compiled predicates and
consulted bytecode. The client calls `dp_read(secret)` through both re-exports
before each query. This read-only call exercises the opposite backend even
when the query only inspects metadata. Each run starts with a fresh engine so
database changes cannot affect later queries.

The default tests cover the original StrictIso paths and both mixed direct IL
directions in StrictIso and Modern. The [full comparison](#reproduce-the-comparison)
also runs the mixed cases with generated C# and NativeAOT. The `mixedSwiModules`
report records the expected and actual answer lists for each path. The SWI-Prolog
test independently checks the same expectations using `swipl`.

To run the default module tests and verify the answers with `swipl` on PATH, run

```sh
DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*ModuleAnswers*' --fail-skips on
```

This comparison covers behavior shared by the two systems. ISO-specific rejection
of implicit database access and the distinction between `imported_from/1` and
`defined_in/1` across a re-export chain remain covered by focused repository tests.

### Grammar comparisons with SWI-Prolog

The first 24 repository grammar queries run in the default module.
SWI-Prolog and DotProlog run the same rules and collect every answer with
`findall/3`. Each test checks the complete ordered list against a fixed expectation.

| Area | Cases | What the tests check |
|---|---:|---|
| Backtracking | 6 | Duplicate answers, successive remainders, retry after a tail mismatch, generation, shared tokens and recursive prefixes |
| Cuts | 6 | Ordinary and braced cuts, failure before and after the cut, and alternatives belonging to the caller or an enclosing rule |
| Pushback | 6 | Lookahead, token order, insertion, reading a replacement token, retry and a mismatched remainder |
| Exceptions | 6 | Thrown token values, a throw on backtracking, a throw after a cut, undone bindings, an unreachable throw and a fresh grammar call during recovery |

For example, one rule succeeds with `first`, then throws when the caller asks
for another solution. The caller catches the exception outside `phrase/2`.
The expected list `[first,recovered]` checks both the earlier answer and the
recovery, and rules out a later alternative.

The default tests run consulted bytecode, direct IL and both mixed directions
in StrictIso and Modern. The [full comparison](#reproduce-the-comparison) adds
mixed generated C# and NativeAOT. Each mixed test places the query and the
grammar rule on opposite sides and records both answer lists in
`mixedSwiGrammars`.

To check the grammar queries locally with `swipl` on PATH, run

```sh
DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*DotPrologGrammarAnswers' '*SwiGrammarAnswers' --fail-skips on
```

### Grammar calls across modules

Another 24 queries exercise a client that imports one grammar rule directly
and others through a selective re-export followed by a full re-export.
The provider and client define private rules with the same name. The provider
returns `[a,b,a]` and the client returns `[local]` for the same input.
This makes the calling context observable when execution returns to the client.

| Cases | What the tests check |
|---:|---|
| 6 | Direct and re-exported calls, a delayed goal, the unconsumed input, failure and an omitted export |
| 6 | Private rules and braced goals, provider and caller cuts, pushback and recovery after a throw on backtracking |
| 6 | Qualification of `phrase/2,3` itself through the provider, bridge and facade, including a return to the client's rule |
| 6 | Qualification inside a grammar body, including a source rule, delayed call, cut and following unqualified call |

Both modes agree with SWI-Prolog on the first 18 queries. In the last six,
Modern and SWI-Prolog select the specified module. StrictIso instead calls
`(:)/4` in the client. The fixture leaves that predicate undefined and records
`[literal_colon]` only when the formal error is exactly
`existence_error(procedure,dp_client:(':')/4)`.

The `swi-module-grammar/` entries in `mixedSwiGrammars` run both call directions
on each backend. Before collecting answers, the client calls a re-exported rule
that commits to its first solution. This exercises the provider even for a
visibility check or a missing predicate.

To run the focused DotProlog and SWI-Prolog tests, use

```sh
DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*ModuleGrammarAnswers' --fail-skips on
```

### Dynamic grammar updates

The provider declares `dp_item//1` dynamic and exports it alongside a static
grammar rule that calls it. The client imports both through two re-exports.
Each query starts with three answers in order, `[a,b,a]`. In mixed runs the
client and the static rule run on opposite backends. The dynamic clauses
can change during execution.

The 24 `swi-dynamic-grammar/` cases compare the effects of updating the same
expanded procedure. DotProlog [expands asserted grammar rules](iso-processor-characteristics.md#definite-clause-grammars)
at runtime. The SWI-Prolog fixture calls `dcg_translate_rule/2` before
`asserta/1` or `assertz/1`. Both fixtures use the expanded predicate
`dp_source:dp_item/3` to inspect and retract clauses or abolish the procedure.

| Cases | What the tests check |
|---:|---|
| 6 | Insertion at either end, private rule lookup, shared variables, pushback and cut scope |
| 6 | Clause order, retraction on backtracking, selective removal, an empty dynamic definition and removal of a new clause |
| 6 | Abolition, recreation, calls through the static rule and re-export, insertion order and removal of a replacement |
| 6 | Appending, prepending, retracting, removing matching clauses, clearing and replacing a definition during enumeration |

In the last six cases the update occurs after the second answer. The active
call must still produce its final `a`. For example, abolishing the procedure
and adding a replacement gives `seen([a,b,a],[new])`. The first list comes
from the active call and the second from a fresh call through the import.

Five DotProlog-only `implicit-grammar/` cases attempt unqualified updates
through the import. Each checks the exact formal error
`permission_error(modify,implicit,dp_item/3)` and then verifies that the
grammar still returns `[a,b,a]`. Both groups appear in `mixedGrammarUpdates`
separately from the upstream inventory.

To run the focused comparisons and permission checks, use

```sh
DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*DynamicGrammarAnswers' '*ImplicitGrammarUpdates' --fail-skips on
```

### Reconsulting grammar rules

The `reconsult/grammar` case in `mixedGrammarUpdates` exercises both call
directions with a client, a re-export and a provider. The host first tries
an unterminated quote, then a replacement with an invalid grammar rule in
a later module body while a call is suspended. After rejection, both the
suspended call and fresh calls still see the old rules. The test checks
the dynamic, multifile and static answers and inspects the static clause
through `clause/2`.

The host then removes the provider's additional rules during another call.
The active call still returns both copies of the old answer. Fresh calls
see the base clauses and a runtime assertion. The removed static rule
disappears from the client's visible predicates.

In Modern, a directive throws after publishing an additional grammar rule
and a temporary predicate. A fresh call sees the rule that preceded the
throw. The next reload removes the temporary predicate.

The host loads the corrected replacement twice. The final answer list
`[base,asserted,new,base,extra,replaced]` combines the dynamic, multifile
and static rules in that order. It checks that each source contribution
appears once. After collecting these answers, the host exercises an
exception in a deferred initialization goal in both modes. The new rules
remain callable, a corrected reload succeeds and no abandoned goal adds
output.

The same test then suspends two readers on different versions of the
provider. The host cycles through three versions, checks the complete
answer list for each fresh call and verifies that bytecode and constant
counts stabilize. The readers resume in reverse order. Each returns its
own duplicate answers and then finishes. The machines share a program
and run one at a time.

The focused compiler tests also exercise files on disk, a suspended
`clause/2` enumeration, an empty declaration and a newer definition from
another file. To run them and the mixed direct IL tests, use

```sh
dotnet test --project tests/DotProlog.Compiler.Tests/DotProlog.Compiler.Tests.csproj -c Release -- \
  --filter-method '*Reconsult*' --fail-skips on
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*ReconsultGrammarAcrossMixedCalls' --fail-skips on
```

## Continuing gate

A release must keep the focused module and grammar suites green in both Modern and StrictIso,
preserve module metadata in generated C#, and execute the strict generated/consulted scenario in a
warning-free NativeAOT publication. Ubuntu CI also runs the pinned comparisons and records
the results in `iso-parts2-3.json`.
