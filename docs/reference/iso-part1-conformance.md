# ISO/IEC 13211-1 conformance

DotProlog aims to conform to ISO/IEC 13211-1:1995 and Technical Corrigenda
1:2007, 2:2012, and 3:2017. This ledger records tested behavior and remaining gaps; the goal is
not a declaration that Part 1 conformance is already complete. Parts 2 and 3 have separate evidence
ledgers.

This page is an original traceability summary. It deliberately paraphrases the requirements and
does not reproduce the licensed standard. The authoritative text remains the ISO publication.

## Evidence model

Rows below identify test paths and supporting documentation using these evidence codes.
Known deviations and coverage limits are recorded in the [conformance tracker](iso-conformance-tracker.md).

| Code | Evidence |
|---|---|
| `R` | Focused reader, compiler, runtime, or integration tests |
| `D` | 604 repository cases per mode with `double_quotes=codes` (see `ConformanceTests`) |
| `I` | 762 executable declarations from the pinned Logtalk 3.101.0 ISO corpus; one declaration is audit-only |
| `C` | The generated-C# runner |
| `CB` | Generated C# calling consulted bytecode |
| `BC` | Consulted bytecode calling generated C# |
| `A` | Published NativeAOT execution |
| `P` | Documentation in the runtime configuration and implementation characteristics reference |

`P` identifies supporting documentation, not an executable test or permission to choose a different
result. The reference distinguishes configuration, implementation-defined behavior, extensions, and
required ISO behavior.

The 762 executable independent cases run on managed consulted bytecode, managed direct IL,
the three generated C# paths and their NativeAOT variants, and standalone consulted NativeAOT.
The consulted and direct IL inventories record one [audit-only declaration](#why-iso_open_4_03-is-audit-only)
and its exclusion reason separately. Generated reports include only executable cases.
Evidence codes identify available tests, not exhaustive verification of a requirement or proof that an optional gate ran.
The inventory gate rejects count drift, unsupported executable declarations, and changed upstream
sources. `IsoPartOneInventoryTests` separately pins the predefined-predicate and evaluable-functor
inventory.

### Requirement and execution coverage

Open `index.html` in the `conformance-linux-x64` CI artifact or run
`just iso-coverage` locally. The report works offline. Filter by mode, section,
result or execution path, then open a requirement to see its cases and each
observed and expected result. For example, search for `abs/1` to distinguish
it from the other functions under 9.1.1. Filters select whole requirements.
Their counts always include every planned path. The **Review** menu isolates
required rows with just one planned check, one named case or one execution
path. For example, a single case on eight paths counts as eight checks.
These filters identify candidates for additional testing without changing
the pass criteria. For core, review, boundary, host, profile and reader checks,
[replay one scenario](#replay-a-case-by-id) or [select a group](#replay-a-group-of-cases).

The inventory covers all three parts and the corrigenda. Every required executable
row has at least one test link in its mode, covering 464 rows in StrictIso and
462 in Modern. An execution gap or an unmapped required row fails CI.

| File | What it shows |
|---|---|
| `requirement-results.csv` | One row per requirement and mode with planned checks, passes, expected differences and gaps |
| `requirement-executions.csv` | Each requirement linked to its suite, case, mode, path, observed status and expected status |
| `summary.json` | Distinct execution totals, required rows by result in each mode, unexpected routes and any coverage validation error |
| `unmapped.csv` | Required rows with no named case |
| `execution-gaps.csv` | Missing, duplicate, unexpected or unsuccessful executions |

A requirement with any missing or mismatched result has a gap. If all checks
meet their expectations, a row with a documented difference is labeled
`expected-difference`. Other fully passing rows are labeled `passed`.
`not-planned` identifies rows outside the required count with no scheduled
cases. An unexpected route appears in the execution gaps without supplying
evidence for a requirement. A rejected Logtalk matrix fails the overall check
even if the individual observations agree.

`requirements.csv` lists all 511 [tracker rows](iso-conformance-tracker.md) per mode,
including the [Modern changes](modern-mode-tracker.md). It keeps the tracker assessment
and review notes separate from test links. Documentation, editorial changes, superseded
text, unreachable integer overflow, optional features and inapplicable rows are outside
the required executable count. Optional cases with planned routes still run.

A row counts as mapped when at least one named case exercises part of it in that mode.
Several rows can cite the same case. A link does not establish that every argument mode,
error or combination has been checked. An unmapped row may already have regression tests
outside this inventory. The totals measure traceability and cannot certify ISO compliance.

`executions.csv` lists each distinct planned case, mode and route once. The plan comes
from `tests/conformance/evidence.tsv` and `coverage_report.py` before reading any results.

| Evidence | Profile | Planned executions |
|---|---|---:|
| 604 named core scenarios | Both modes on bytecode and direct IL with `double_quotes=codes` | 2,416 |
| 125 named review cases | Both modes on bytecode and direct IL | 500 |
| 30 built-in and arithmetic checks | Both modes on bytecode and direct IL | 120 |
| 12 host checks | Both modes on bytecode and direct IL | 48 |
| 600 [reader inputs](iso-conformance-tracker.md#reader-corpus) | Both modes as source and through `read_term/3` | 2,400 |
| 11 language profile checks | Both modes on bytecode and the IL compiler, including one StrictIso rejection | 44 |
| Nine [language mode programs](#language-mode-boundaries) | Both modes on four paths | 72 |
| Nine [Modern extensions](#language-mode-boundaries) | Three StrictIso rejection paths and four Modern execution paths | 63 |
| 112 [ordered queries](#shared-behavior-fixtures) and one malformed file | Both modes on 13 query routes and four rejection paths | 2,920 |
| Four [resource and I/O checks](#error-recovery-and-termination) | Both modes on 12 embedded routes | 96 |
| Two [termination checks](#error-recovery-and-termination) | Both modes on 12 embedded routes and two standalone processes | 56 |
| Eight [source loading programs](#source-loading-and-diagnostics) | Both modes on four paths | 64 |
| 13 [invalid sources](#source-loading-and-diagnostics) | Both modes on consultation and two emitters | 78 |
| 762 pinned Logtalk cases | StrictIso with `double_quotes=codes` on eight paths | 6,096 |
| 102 focused module, grammar and update queries | Both modes across six mixed paths | 1,224 |
| 19 [module programs](iso-parts2-3-conformance.md#module-execution-checks) | Both modes on four paths | 152 |
| Invalid module text | Ten StrictIso and seven Modern cases on three paths | 51 |
| 16 independent module examples | 68 single-backend and 192 mixed executions | 260 |
| Four [grammar programs](iso-parts2-3-conformance.md#grammar-execution-checks) | Both modes on four paths | 32 |
| 11 invalid grammar inputs | Both modes on three paths | 66 |
| 59 independent grammar rules | StrictIso and two Modern rechecks on three preparation paths | 183 |
| 43 independent grammar queries | 200 single-backend and 516 mixed executions | 716 |
| Six [generated programs](#generated-indexing-checks) | Both modes, two variable spellings and eight execution paths | 192 |
| Total | One platform | 17,849 |

The inventory tests require at least two distinct named cases and at least
two distinct execution routes for each executable requirement in each
applicable mode. Each suite and case pair counts once across routes.
Every individually planned case must also have at least two routes in its mode.
Routes can also distinguish input paths such as source and stream reading.
The two-route rule alone does not guarantee two compiler backends.

Ten independent examples have [documented differences from upstream](iso-parts2-3-conformance.md#differences-from-upstream).
The report labels 20 module executions, 12 grammar preparation checks and 140 grammar
queries `expected-difference`. These 172 results count separately from passes. A change
to the status or the expected result, including the variables shared by an expanded
goal, fails the gate.

`IsoReaderCorpusTests` checks each input independently on the `source` and
`stream` routes. A passing source check cannot hide a missing stream check.
The profile cases in `ProfileConformanceTests` and `NativePredicateShadowingTests`
check operator declarations, directives, flags, reserved names, extension
predicates and their effects. Clause 5.1 e applies only to StrictIso.

The IL profile tests use the same 41 user-defined replacements as the VM
tests. They compile direct and meta-call sites before the unit that defines
the replacements. Each call must throw the exception specific to its target.
For `goal_directive`, Modern must write `loaded` exactly once. StrictIso must
report a language violation and emit zero bytes. Its compiler route is
`reject-il`. The `reserved_name` case also checks a dynamically constructed
call from a compiled clause after checking the rejected definition.

`LocalIsoConformanceTests` emits the core, review and boundary fixtures as
direct IL. Before running each fixture, it checks that the case predicate and
runner dispatch to compiled targets. The fixtures still use `call/1` for their
goals, so these checks exercise compiled callers and runtime meta-calls.
The runners record all 604 core IDs after the entire fixture passes. An
expected failure or Prolog error counts as a pass only when the observed
outcome matches. Review and boundary cases must each yield one answer
followed by exhaustion. Three negative controls check a wrong expected
outcome, a missing answer and a duplicate answer.

`BuiltinBoundaryTests` runs each named goal in `iso_builtin_boundaries.pl` and
requires exactly one answer followed by exhaustion. For example, the `bagof/3`
checks collect all groups before comparing their contents and order. The host
checks use separate engines to observe exit status, stream contents, injected
I/O errors, memory limits and initialization order. The engines start with
`double_quotes=chars`. One fixture switches to `codes` in an included file and
checks that the new setting applies to the next clause.

`LocalIsoHostProfileTests.cs` adds these checks to `LocalIsoConformanceTests`.
The Prolog fixtures in `tests/conformance/host/` run in fresh engines with
compiled entry points. The host checks both output and exit status on halt,
compares binary file contents, counts flushes and injects a failing writer.
After a heap limit exception, the same engine must still accept a small goal.
Two negative controls change a halt status and remove a disjunction alternative
from the user-defined soft cut.

Some checks pin DotProlog choices, including how it combines source files
(7.4.1) and rounds halfway values when converting integers to floats. Other
implementations can make different choices.

The managed VM-only query runs in the test host and again inside the generated runner.
Each host has a separate route. Reader and profile tests record each successful
check individually. Other local tests record names after a group passes.
A crash or skipped test leaves unrecorded cases missing. Use the test log for the underlying
failure. The independent reports retain their individual statuses.

Run `just iso-coverage` with Bash, Python 3.10+, Git, network access, .NET 10
and a NativeAOT toolchain. It creates a fresh directory under `artifacts/`,
runs the mapped suites and writes the report in `coverage/` even when a test
fails. Check the test logs as well as the coverage result. The inventory
includes the cases listed above. The separate [seeded SWI comparisons](swi-compatibility.md#seeded-program-comparisons)
do not contribute to these totals.

To rebuild the report from an existing run, use `just iso-report path/to/run`
with the directory containing `evidence/` and the JSON reports. Do not mix
results from different runs. The following commands show how to collect the
evidence manually. Leave `DOTPROLOG_ISO_CASE_ID`, `DOTPROLOG_ISO_GROUP`,
`DOTPROLOG_LOGTALK_CASE_ID` and `DOTPROLOG_PROGRAM_SEED` unset.

```sh
reports=$(mktemp -d)
export DOTPROLOG_EVIDENCE_DIRECTORY="$reports/evidence"
export DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1
export DOTPROLOG_RUN_EXTERNAL_CONFORMANCE_TESTS=1 MSBUILDDISABLENODEREUSE=1
export DOTPROLOG_LOGTALK_REPORT_PATH="$reports/logtalk-iso-conformance.json"
export DOTPROLOG_LOGTALK_IL_REPORT_PATH="$reports/logtalk-iso-direct-il.json"
export DOTPROLOG_LOGTALK_GENERATED_REPORT_PATH="$reports/logtalk-iso-generated.json"
export DOTPROLOG_LOGTALK_GENERATED_AOT_REPORT_PATH="$reports/logtalk-iso-generated-aot.json"
export DOTPROLOG_PARTS_REPORT_PATH="$reports/iso-parts2-3.json"
dotnet test --project tests/DotProlog.Compiler.Tests/DotProlog.Compiler.Tests.csproj -c Release -- \
  --filter-class DotProlog.Compiler.Tests.ConformanceTests DotProlog.Compiler.Tests.StrictIsoReviewTests \
    DotProlog.Compiler.Tests.BuiltinBoundaryTests DotProlog.Compiler.Tests.IsoReaderCorpusTests \
    DotProlog.Compiler.Tests.ProfileConformanceTests DotProlog.Compiler.Tests.NativePredicateShadowingTests
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-class Integration.Tests.BehaviorConformanceTests Integration.Tests.IndexConformanceTests \
    Integration.Tests.ModuleConformanceTests Integration.Tests.LocalIsoConformanceTests
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*PinnedIsoCorpusIsCompleteAndDirectCasesExecute' '*PinnedIsoCorpusExecutesThroughDirectIl' \
  '*PinnedIsoCorpusExecutesThroughGeneratedCSharpAndBothBoundaries' \
  '*PinnedGeneratedCSharpMatrixExecutesUnderNativeAot' '*IndependentModuleAndGrammarExamples'
python3 tests/conformance/coverage_report.py "$reports"
```

To extend the map, copy the tracker area before the colon, the exact reference and
requirement, then add the suite and space-separated case IDs. Reader IDs use
`Uri.EscapeDataString` so spaces and punctuation stay inside one ID. For example,
`bad-term.f (a)` becomes `bad-term.f%20%28a%29`. Logtalk suite names
include the upstream fixture directory. Select cases by their assertions. A shared
clause number or topic alone can refer to several different predicates.

Give each `iso_case/3` a stable `clause/scenario` ID such as
`8.14.2/numbervars_27`. Describe the behavior in the suffix using lowercase
letters, digits and underscores. Keep the ID when moving a case. The inventory
test checks all declarations against the mapping, including declarations
that put the ID on a separate line. Update the inventory test and table when
the planned counts change.

### Run the complete local audit

Run `just iso-audit` from the repository root on Linux or macOS with the
.NET 10 SDK, NativeAOT build tools, Python 3.10+, SWI-Prolog, Bash, Git
and network access for the pinned external suites. This is a long-running
check. It compiles temporary programs, runs the three mutation campaigns
in disposable copies, and runs `just iso-coverage` with fresh evidence.
An incomplete stage stops the command and leaves its log for diagnosis.

Open `index.html` in the printed `artifacts/iso-audits/audit-*` directory.
The dashboard links to the requirement report, generated programs,
predictions, traces and replay commands. Keep the directory together.
Use `just iso-audit --verify DIRECTORY` to recheck the evidence with the
same source revision without running the engines. This rebuilds the
coverage report and dashboard. It checks the campaign plans, source,
predictions, xUnit results and traces, SWI comparisons, mutation symptoms
and mapped executions. A missing run, an unexpected duplicate, a skip or
a disagreement prevents successful verification.

The following groups are separate from the mapped execution count.
Several groups exercise the same language behavior. Adding their counts
together would overstate requirement coverage.

| Check | What the audit verifies |
|---|---|
| Resource recovery | Both language modes on bytecode, direct IL, generated C# and NativeAOT |
| Optimization equivalence | Four generated relations and twelve queries each on two bytecode configurations and five direct IL configurations per mode |
| Randomized differential tests | 128 seeds per family on bytecode and direct IL, with the first two seeds also checked on generated C# and NativeAOT |
| Independent comparison | 256 programs with 40 queries each compared with SWI-Prolog on bytecode and direct IL in both modes |
| Mutation effectiveness | Every planned fault must produce its exact symptom on each affected route, with the baseline, unaffected routes and recovery passing |

#### Resource recovery and optimization equivalence

A tail-recursive accumulator completes 20,000 calls with a 512-cell
stack limit. A non-tail recursion of depth 600 must exhaust that stack.
Other probes set the heap limit to 512 cells, the trail limit to 32
entries or the choice-point limit to 32. Each bounded workload first
succeeds without the limit. The test then requires a host-visible
`resource_error(memory)`, catches the same error in Prolog, checks
binding rollback and runs a small query on the same engine. The original
workload must succeed again after the limit is removed. These checks
exercise configured Prolog limits without exhausting the host.

The optimization test runs the [index model](#generated-indexing-checks)
on seeds 0, 1, 31337 and 4294967295. Both engines run with and without
first-argument indexing. Direct IL also runs with basic block fusion off
and on. With indexing and fusion enabled, it tests both implementations
of the unbound-key fallback. It checks dispatch and block layout before
comparing the ordered solutions, duplicate answers, variable sharing
and exhaustion against the model.

#### Random seed selection and replay

```sh
just iso-random
just iso-random --seed 42 --count 32
just iso-random --seed 42 --count 2 --route matrix
```

The campaign seed selects a reproducible sample of distinct 32-bit
property seeds. The default campaign seed is 20261220. Each seed is the
first four bytes of SHA-256 of the ASCII text
`dotprolog-v1/SEED/INDEX`, read as an unsigned big-endian integer.
The index starts at zero and repeated values are discarded. Increasing
the sample size keeps the previous prefix. A sample can contain 1 to
4,096 seeds. Both modes use the same sample across every family.

Each batch contains up to 16 seeds per family. A standalone campaign
uses a new directory under `artifacts/iso-random/` and leaves ordinary
replay history untouched. The runner stops at the first failing batch
and applies the usual reduction to its first reproducible mismatch.
Use the property seed in a case ID, not the campaign seed. For example,
the first default property seed is 2000332884.

```sh
just iso-properties --family dcg --seed 2000332884 --route vm-il
```

Use `just iso-group --failed RUN_DIRECTORY` to retry the failures from
a batch. Only a complete set of successful batches produces a campaign
summary.

### Replay a case by ID

In the offline report, expand a requirement and choose **Copy command** under
a supported case. If the browser blocks clipboard access, the command appears
inline. You can also use the ID from a failure. Core IDs keep their numeric
prefix. For the other suites, join the suite and case name with `#`.

```sh
just iso-case 8.14.2/numbervars_27
just iso-case 'review#xor_value'
just iso-case 'boundary#integer_product'
just iso-case 'host#flush'
just iso-case 'profile#goal_directive'
just iso-case 'reader#bad-term.%7C'
just iso-case 'differential#throw_late'
```

The six coverage suites produce four results per case. Each mode (StrictIso
and Modern) runs both applicable routes. Reader cases use `source` and
`stream`. The other five use bytecode (`vm`) and direct IL (`il`).
The [differential suite](#compare-bytecode-with-direct-il) produces two
results per case, one paired comparison per mode. A malformed, unknown or
duplicate ID fails the command.

- Reader cases use the escaped IDs from `executions.csv`. Keep the percent
  escapes intact. In the example, `%7C` represents the vertical bar. The
  `source` route checks the complete source including the terminator and
  diagnostics. The `stream` route calls `read_term/3` and checks the expected
  error or the resulting term followed by end of file. Both use the same
  expected trees and variable sharing as `IsoReaderCorpusTests`.
- Core cases use a fresh engine, private capture files and `double_quotes=codes`.
  The runner checks the selected goal with the same outcome comparison as
  the full run. A mismatch shows the goal, expected outcome and observed outcome.
- Review and boundary cases must yield exactly one answer and then stop.
  The runner loads the fixture and executes only the selected goal.
- Host and profile replays use the integration fixtures on both engines.
  They check effects such as exit status, stream contents and diagnostics.
  For `profile#goal_directive` on StrictIso, the expected result is rejection.
  The IL check requires the compiler to report the violation and emit no assembly.

The recipe uses Python 3.10+ and the .NET 10 SDK. The first example is
equivalent to `just iso-group --case 8.14.2/numbervars_27`. When running
xUnit directly, set `DOTPROLOG_ISO_CASE_ID` and target
`ReplayReaderCase` for reader IDs, `ReplayDifferentialCase` for comparisons
or `ReplayCoreCase` for the other suites. Without a selection they exercise
`reader#integer.rational`, all paired cases and `8.14.5/enable_disable`,
respectively. Use the recipes to [track replay results](#track-replay-regressions).
Use `just iso-coverage` for a complete coverage report.

Keep new core goals self-contained. If a case needs state left by an earlier goal,
recreate it in `prepare_replay/1` in `tests/conformance/iso_conformance.pl`.
For example, the conversion toggle starts with character conversion off.
Replay sets that flag directly so no other test goal needs to run.

### Compare bytecode with direct IL

Run `just iso-diff` for all fixed comparisons in both language modes. Each comparison
loads the same source into two fresh engines. The runner checks the entry
point of the selected predicate before calling it, then compares the two
event sequences with each other and with the expected events. The 26
handwritten examples use `tests/conformance/differential.tsv`. Each
[promoted regression](#promote-a-reduced-property) includes its expected
events in the Prolog file. This catches a wrong result even when the
backends agree.

```sh
just iso-diff --case throw_late --mode Modern
just iso-diff --predicate throw --list
just iso-group --suite all --route vm-il
```

Open `traces.tsv` in the printed replay directory to compare the expected,
VM and IL columns by event number. For example, `throw_late` first returns
`X=first Y=ok`, throws `late(42)` on redo and then reaches `end`.
The runner reports the first differing event. A retry of a failed
`vm-il` comparison runs both backends in the affected mode.

- Answers preserve order and duplicates. Each answer numbers unbound
  variables from `$0` in first-occurrence order across both bindings and
  their subterms. This preserves sharing across different heap layouts.
  Floats carry a `float:` prefix and atoms such as `"1"` stay distinct from numbers.
- `throw` records the full Prolog term caught around the query. A host
  exception, diagnostic or timeout fails the test. The query has a
  cooperative ten-second deadline per backend and an event count guard.
- `out` records the output accumulated before the next answer, exception
  or exhaustion. `end` marks exhaustion, including ordinary failure with
  no answers. Subsequent `db` events list surviving `journal/1` facts in order.

To add a case, define a two-argument predicate in
`tests/conformance/differential.pl`. Add one tab-separated row containing
its name, clause, predicate family and one field per expected event. The
fixtures use finite terms and controlled streams. These additional checks
do not increase the mapped ISO requirement counts.

### Compare all four execution paths

Run `just iso-matrix` on a machine with the .NET 10 SDK and the platform's
NativeAOT compiler and linker prerequisites. Previewing a selection with
`--list` only requires Python. With the first promoted regression the full
run compares 27 cases in StrictIso and Modern, giving 54 test results
across 216 executions. Each additional regression adds two comparisons.

```sh
just iso-matrix
just iso-matrix --case throw_late --mode Modern
just iso-group --suite differential --route matrix --predicate throw --list
```

Each comparison checks bytecode, direct IL, generated C# running under
.NET and a NativeAOT executable built from that same generated C#.
The runner emits the fixture once per selected mode and builds both
hosts once per test process. Each case starts with a fresh engine. The
query calls the installed predicate and verifies its dispatch path.

The `matrix` route adds `route`, `csharp` and `nativeaot` to `traces.tsv`.
If you also select `--route vm-il`, the two generated columns are empty
for those paired rows. A failed comparison identifies the first differing
event. `just iso-failed` retries all four paths for the affected case and
mode. A build failure or a missing host trace prevents publication of a
complete report.

The matrix requires explicit selection. Ordinary test runs, `just iso-diff`
and `just iso-group --suite all` keep their existing plans and baselines.

### Generate property tests

Run `just iso-properties --family all` for 26 families of generated
Prolog programs. With the default 16 seeds, this runs 416 programs in
StrictIso and Modern for 832 comparisons. The default `matrix` route
uses all four execution paths and requires NativeAOT build tools. Use
`--route vm-il` for a faster comparison on bytecode and direct IL.

The family registry lives in `tests/conformance/iso_properties.py`.
The seven families from `numbers` through `dcg` use the models in
`iso_numeric_properties.py` and `iso_language_properties.py` in the
same directory. The independent Python models predict every answer
in order, including duplicates, any exception,
exhaustion (`end`) and the surviving database facts (`db` events).
Neither generation nor replay requires SWI-Prolog.

| Family | What must hold |
|---|---|
| `walk` | Two- and three-edge walks follow fact order and sum the edge weights. The query may require a cycle, commit to the first edge or exclude a direct return. |
| `unification` | A nested term matches only with the right functor and equal values in the repeated variable's positions. A failed match must leave the following alternatives available. |
| `sharing` | Variable identity is preserved across nested bindings. A `copy_term/2` result has fresh variables and preserves aliases inside the copy. |
| `backtracking` | An initial failed branch restores both bindings. Each pair of opposite signs produces left and right answers, followed by a final branch for each nonzero outer choice. |
| `arithmetic` | Integer division truncates toward zero. `rem` follows the dividend and `mod` follows the divisor. Large integers retain exact precision. On even seeds, a zero divisor throws on redo and prevents later answers. |
| `database` | Each successful edit exposes the ordered facts, including duplicates. Active calls retain their original view. Database edits survive backtracking and exceptions. |
| `control` | Cuts prune only the choices in their scope. Negation restores bindings, `once/1` commits to one success, and exceptions transfer control to the matching handler. |
| `collection` | Collection preserves the required order, variable sharing and free-variable groups. Sorting respects duplicate policies and keeps equal keys in input order. |
| `terms` | Term construction and decomposition preserve structure and variable identity. Copies use fresh variables. Comparisons follow standard term order. |
| `roundtrip` | Reading, writing and reading again preserve quoted atoms, Unicode code points, operator grouping and variable sharing. Each read allocates fresh variables. |
| `syntax` | Malformed input produces the expected source diagnostics and catchable stream error. After a terminated bad clause, both readers retain exactly the following valid clause. |
| `exceptions` | Nested catchers restore the bindings in scope at entry. Thrown terms preserve sharing in a fresh copy. Cuts, failed handlers and rethrows leave exactly the permitted alternatives. |
| `streams` | Text and binary streams preserve data across peeks, permission errors and EOF. File bytes match the UTF-8 or binary input model. |
| `positions` | Restoring a saved position overwrites the intended unit, clears lookahead and recovers from EOF on text and binary streams. |
| `redirection` | Current input and output survive backtracking and exceptions. Closing a current stream restores the standard stream and releases its alias. |
| `fileterms` | Term I/O preserves Unicode and variable sharing. After a syntax error the reader can read the following term and return to it after EOF. |
| `operators` | Changing and removing operators affects buffered expressions. An active `current_op/3` enumeration retains its original definitions. |
| `readerflags` | Runtime flag changes affect buffered input. Character conversion preserves quoted text and character literals. Escape handling follows the language mode. |
| `atoms` | Atom conversion preserves Unicode scalar values. Splits and substrings retain their order, including empty results and overlapping matches. |
| `numbers` | Character and code lists agree on values, canonical spellings and conversion errors. |
| `floats` | Exact eighths exercise rounding and decomposition, mathematical functions and domain errors. |
| `bits` | Signed bit operations and shifts preserve integers beyond machine word sizes. |
| `ordering` | Term comparison, duplicate removal and stable ordering respect type and structure. |
| `updates` | Open clause and retract calls retain their entry view across changes. The final database matches the model. |
| `modules` | Selective imports and reexports preserve answer order, local definitions and visibility. |
| `dcg` | Grammar rules preserve prefix order, remainders, ambiguity and generated duplicates. |

For example, the sharing model labels variables by first occurrence.
When two bindings refer to the same variable they both show `$0`.
Copying a term can instead yield `X=node($0,pair($0,$1)) Y=view($2,$3,$3)`.
For arithmetic, dividing −7 by 3 gives the quotient −2, remainder −1
and modulo 2. Checking all three numbers distinguishes the two rounding rules.

The database model starts with `anchor` and `old` in a fresh `journal/1`.
Generated commands prepend or append a fact, remove the first matching
occurrence or attempt to remove an absent value. Each successful command
enumerates the journal. A failed removal produces no answers and leaves
the next command's input unchanged.

When an active call reaches `anchor`, the program removes `old` and appends
`new`. The active call still returns `old`. The next call sees `new`.
The program then writes `failed` before failure and `saved` before a
caught exception. The handler checks that the variable binding was undone
and reads both writes. The last phase depends on the seed.

- Even seeds append `raised` and throw `stop`. The final `db raised` after
  `end` proves that the write survived the exception.
- Odd seeds backtrack through one `retract/1` call. Each removal appends
  `redo(Value)`. These new facts must survive in the original removal
  order and must never become answers of that same call.

The control family uses four ordered choices, including a duplicate,
and two facts denying the same value. A direct cut keeps only the first
choice and discards the fallback branch and clause. The nested disjunction
after the cut still produces `left`, `right`, `left`. A cut inside
`call/1` leaves all four caller choices available. For each of them,
`once/1` selects the first different value and a later disjunction
can still produce a second answer. Negation filters the denied value
and checks that a failed alternative leaves no binding behind.

Seeds 0–7 cover all combinations of three variations.

- The argument of `call/1` is either a compound goal or a variable bound to it.
- After one answer, a throw on redo either bypasses a nonmatching inner
  handler or reaches the outer handler through a rethrow. The outer
  handler checks that both bindings were undone and returns two answers.
- After the caller resumes, the query either ends normally or throws
  `escaped(token)` through negation. In the latter case, the final
  alternative must never run.

The collection family interleaves two or three keys and repeats a
key-value pair. Seed 0 gives the values `[64,-78,64]` for key `b`.
`bagof/3` preserves this order and both copies of 64. `setof/3` returns
`[-78,64]`. With the key quantified by `^`, each operation produces
one list across all keys. For an absent key, `findall/3` returns
`[]` while `bagof/3` and `setof/3` fail. The template `copy(V,Z,Z)`
also checks that each collected copy has a fresh variable shared by
its last two arguments.

The sort cases use integers and lowercase ASCII atoms. `sort/2`
removes duplicates. `keysort/2` orders pairs by key and retains the
original order within each key. Modern's `msort/2` retains duplicates.
In StrictIso, the fixture maps only the expected
`existence_error(procedure, msort/2)` to `unavailable`. The two lines
before `end` in the collection oracle carry the `StrictIso` and
`Modern` prefixes. Replay selects the matching line, and reduction
and promotion preserve both expectations even for a single-mode failure.

The terms family checks finite atoms, integers and nested compounds with
up to three arguments. `functor/3` reads each name and arity, then builds
a new term with independent unbound slots. `arg/3` tries positions 0–4
on compounds. Only the valid one-based positions may yield answers.
`=../2` exposes the parts and rebuilds a term that must be identical
to the input under `==/2`.

Seed 0 includes `node(pair(B,A),C,leaf(A,B))`. The first occurrences
reported by `term_variables/2` must be `[B,A,C]`. In the answer trace
these variables are `$0`, `$1` and `$2`. The result of `copy_term/2` must
be `node(pair($3,$4),$5,leaf($4,$3))` in the same answer. The next four
seeds vary which of the three positions share a variable.

The order checks compare integers, atoms and ground compounds by arity,
name and then arguments recursively. They check `compare/3` against
`@</2`, `==/2` and `@>/2`. A separate comparison chain spans an unbound
variable, a float, an integer, an atom and a compound. No check depends
on which of two distinct variables was allocated first.

For `roundtrip`, each execution has a private in-memory stream. The host
feeds `user_output` back to `user_input`. Each fact supplies source text
as character codes. The program writes the text unquoted, parses it with
`read_term/3`, writes the parsed term with `write_term/3` and `quoted(true)`,
then reads that output. The writer uses the first read's variable names.
Both operator notation and `ignore_ops(true)` are exercised. The model
checks the meaning of both reads independently, allowing equivalent spellings.

The atom checks compare code points, including doubled quotes, escapes,
combining marks and characters outside the basic multilingual plane.
For example, the decomposed form of é retains codes 101 and 769.
The tree checks distinguish `a - b * c` from `(a - b) * c` and
`a - b - c` from `a - (b - c)`. In seed 1 the last answer must be
`X=node($0,pair($1,$0),$0) Y=node($2,pair($3,$2),$2)`.
The numbers show which positions share a variable within each read.

The `syntax` family supplies the same malformed text to the source reader
and to `read_term/3` through the private stream. Each seed varies layout,
line breaks, names and the separation between clauses. A full stop in a
comment must not consume the next clause. The generated inputs cover a
missing argument separator, an empty list tail after `|`, an operator
priority clash, adjacent terms, a missing full stop and an open quote at EOF.

In the trace, `X` records all diagnostics in order and the clauses the
source reader recovered. Each diagnostic gives severity, ID, file, zero-based
offset, length, one-based line and column. The model calculates the span
from the prefix and offending token. A missing terminator at EOF has an
empty range at the end of the source. An open quote also produces DPL0002
over the unfinished token.

`Y` records the stream result followed by two more reads. For example,
`a extra. next.` gives DPL0005 at `extra` in a source file. The stream
reader catches `error(syntax_error('DPL0003'), _)` because a single term
cannot contain the extra token. It must then return `next` and `end_of_file`.
For incomplete input the error reason is `unexpected_end_of_file` and both
subsequent reads must return `end_of_file`. Diagnostic IDs and spans are
DotProlog conventions.

The `exceptions` family varies the order of six scenarios, the values thrown
and whether a pair contains one variable twice or two different variables.
Seeds 0–7 cover both settings of each cut and both ways to finish the query.

| Scenario | Expected behavior |
|---|---|
| `inner` | The protected goal yields one answer and throws on redo. The inner handler sees the binding made between the two catches. Bindings made in the protected goal are undone. |
| `bypass` | The inner pattern matches the first two fields but rejects the final tag. The outer handler must see no bindings from the attempted match. |
| `relay` | The inner handler succeeds once, then throws the same packet on redo. Only the outer handler can catch it. |
| `failed` | The handler fails. Execution continues at the next input fact without retrying the protected goal or invoking the outer handler. |
| `closed` | The inner catch has returned when a later throw occurs. The outer handler receives it. |
| `cut` | A cut inside the protected goal drops its earlier choices. Later choices and the caller's remaining input facts survive. |

The `inner` recovery goal has its own optional cut. Each cut keeps only
`left` when enabled, and both `left` and `right` otherwise. Each surviving
choice still yields `one` and `two`. The last fact either repeats the
`inner` scenario or throws an uncaught `escaped/2` term.

For example, the relay in seed 0 first returns `X=before(relay) Y=v749`
and then `X=handler(v749) Y=ready`. On the next request the outer handler
returns `X=outer(relay,pair($0,$1)) Y=recovered(saved(v749),pair($2,$3),hit)`.
The original variables stay distinct from the copy. The value `saved(v749)`
survives even though the variable that held it is unbound after unwinding.

For `streams`, the host gives each execution a temporary file. The generated
program reads its path as character codes from `user_input`. The path stays
out of the saved fixture and the trace. Each seed exercises text and binary
files under all three EOF policies in shuffled order. A seventh input tries
a closed alias. Only the expected existence error makes that branch fail
silently and allow the remaining inputs to run.

Each successful answer has a preceding `bytes` event. The host reads the
closed file as raw bytes and reports them in hexadecimal. The model
encodes text as UTF-8 without a byte order mark. The text includes a
supplementary character and a two- or three-byte character. Each binary
file starts with an invalid UTF-8 lead byte followed by a zero byte.
Reading it as text must raise `representation_error(character)`. Reopening
it in binary mode must still return the original bytes.

`X` records the stream type, EOF policy, two peek/read pairs, a third
read and the EOF observations. `Y` records the wrong-direction and
wrong-type errors for both streams, including their aliases, and the
encoding check. The rejected operations must leave the data intact.

Peeking at EOF returns `-1` and leaves the stream at `at`. Consuming that
marker changes the state to `past`. The next read depends on `eof_action`.

| Policy | Next read | Final state |
|---|---|---|
| `error` | Raises `permission_error(input,past_end_of_stream,probe_in)` | `past` |
| `eof_code` | Returns `-1` again | `past` |
| `reset` | Reads the character or byte appended after EOF | `at` |

For example, the binary reset case in seed 0 writes `FE 00 1C`. A separate
writer then appends `9D`. The original reader must return 157 and the
host must report `bytes FE001C9D`.

The `positions` family uses the same temporary file protocol. Each seed
tests three positions on both text and binary files. The writer saves its
position after the first unit, writes two more units, seeks back and
overwrites the middle one. The replacement occupies the same number of
bytes. The host checks the entire file, including the untouched suffix.
For example, the first case in seed 0 writes `00 D0 3E`. Replacing
`D0` with `FF` must produce `bytes 00FF3E`.

The reader saves opaque positions at the start, after peeking at the
middle unit, before the last unit, and both at and past EOF. Each case
selects one of the first three positions and restores it twice. The
first seek must clear the past-EOF state. The second must discard a
pending peek at the start. In the example above, both reads must return
62 even though the pending byte was 0. Restoring either EOF position
must allow a fresh `-1` read under `eof_action(error)`. The model uses
Unicode characters and bytes without inspecting the position term.

A seventh input opens an output stream with `reposition(false)`. Only
`permission_error(reposition,stream,fixed)` makes this branch silent.
An accepted seek or a failed goal produces an unexpected answer.

The `redirection` family uses `channel` first as a writer alias and then as
a reader alias for the same file. Each seed runs all three paths below
on both text and binary streams. Each path selects the writer with
`set_output/1` and the reader with `set_input/1`. The first write and
first read take place inside the selected control path.

| Path | Selection and close | Expected continuation |
|---|---|---|
| `direct` | Select by handle, close by alias | Read all three units in order. |
| `redo` | Select by alias, close by handle | A failed branch undoes the first binding. The first write remains and the next read returns the second unit. |
| `caught` | Select by alias, close by handle | Both handlers recover the first unit from the exception. I/O continues at the second unit. |

The program checks the current handles after each transfer of control.
A duplicate open must leave the original writer usable. Attempts to
select a stream in the wrong direction must leave the other current
stream unchanged. Closing each current stream must restore its original
standard handle. Reusing the alias must leave the old writer handle
invalid. A seventh input checks that selecting the closed reader by
alias raises `existence_error(stream,channel)` and yields no answer.

For example, the first case in seed 0 writes the bytes `FF 00 CB`.
After closing the writer it emits `P` through the default output.
The host must observe `out P`, then `bytes FF00CB`, then an answer
with `X=redirected(binary,direct,direct(255),0,203)`. The `Y` binding
records the three permission errors and rejection of the old handle.

The `fileterms` family writes three terms to a UTF-8 file using
`write_term/3`. The middle term is intentionally malformed. Each seed
combines three errors (a missing comma, a missing list tail and an
operator priority error) with two layouts. One places all three terms
on the same line with block comments. The other uses line comments
and newlines. The host checks every byte, including the final newline
required for portable input after the full stop.

The first file in seed 0 contains this line.

```prolog
row('漢. 🌩',triple(Left,Right,Right)). /* . */ bad(a b). /* . */ tail(Right,Left,Right).
```

The full stops inside the quoted label and comments must leave the
term boundaries intact. The first `read_term/3` returns the label and
the triple. The trace compares `variable_names/1`, `variables/1` and
`singletons/1` with the variables in that triple. Here `Left` is the
singleton. The two occurrences of `Right` must share one variable.

After catching the syntax error, the program saves the reader position,
reads the last term and checks for `end_of_file` with empty variable
lists. Restoring the position must produce the same sharing pattern with
fresh variables. The example yields `tail($2,$3,$2)` and then
`tail($4,$5,$4)`. A seventh input checks that rejecting an invalid
read option leaves the first term available. It yields no answer when
both the error and the following read are correct.

The `operators` family stores eight expressions in a quoted atom and writes
them on one line. Each read uses the current operator table. Each
seed covers all six changes between `yfx`, `xfy` and `xfx`. The two
infix operators also exchange priorities. The smaller number binds more
tightly, so the two identical mixed expressions must yield different trees.

The first case in seed 0 changes `join563` from `op(947,yfx,join563)`
to `op(49,xfy,join563)`. The `xfx` operator `link577` moves from 49
to 947.

| Input | Before | After |
|---|---|---|
| `a join563 b link577 c` | `join563(a,link577(b,c))` | `link577(join563(a,b),c)` |
| `a join563 b join563 c` | `join563(join563(a,b),c)` | `join563(a,join563(b,c))` |

With `xfx`, the repeated infix expression must raise a syntax error.
While enumerating the changed definitions with `current_op/3`, the
program removes both operators on the first match. The enumeration
must still return both definitions in name order. Fresh lookups must
find neither. At this point `a join563 b` must raise a syntax error,
and `join563(a,b)` must still parse as a compound.

Finally the program reuses the name as a unary operator. Unparenthesized
repetition is valid for `fy` and `yf`. Explicit grouping works for all
four unary specifiers, including `fx` and `xf`. A seventh input tries to
declare a list containing a fresh name and the protected comma. It yields
no answer only if the expected permission error leaves the name absent.

The `readerflags` family tests all six changes between `chars`, `codes`
and `atom` for `double_quotes`. Each input line starts with two identical
terms. The program changes the quote setting and turns off character
conversion between reads. It checks the resulting representation as
well as the decoded code points. Each seed covers a newline, a tab,
a backslash, a double quote, an octal escape and a hexadecimal escape.
Every string also contains a supplementary Unicode character.

The first input in seed 0 starts with `row(z,'z',0'z,"z\t🏥")`. With
`char_conversion(z,a)` enabled, the bare atom becomes `a`. The quoted
atom stays `z`, the character literal stays 122 and the string is a
list of three characters. After switching to `codes` and disabling
conversion, the bare atom stays `z` and the string becomes
`[122,9,127973]`. The mapping is still available for inspection.

The program then changes the mapping, enables conversion again and
checks the next bare atom. It catches a syntax error for `"\d"`,
removes the mapping with an identity declaration and reads the
original atom. Each case restores the initial flags. A seventh input
checks that rejecting `double_quotes=strings` preserves the old value.

One final answer checks the extensions below. Replays and promoted
regressions retain both expectations, even for a single-mode retry.

| Quoted input | StrictIso | Modern code point |
|---|---|---:|
| `"\e"` | Syntax error | 27 |
| `"\u03BB"` | Syntax error | 955 |
| `"\U0001FA90"` | Syntax error | 129680 |

The `atoms` family builds atoms from integer lists with `atom_codes/2`.
It compares `atom_chars/2` with the one-character substrings, rebuilds
the atom and checks its length and codes. Inputs include a combining
mark, supplementary characters, NUL, both neighbors of the surrogate
range and U+10FFFF. A separate input checks that a negative code,
a surrogate or a code above U+10FFFF raises
`representation_error(character_code)`.

For each valid atom of length *n*, the model expects *n + 1* splits
from `atom_concat/3`. Each split must also work in the forward direction
and with either end bound. `sub_atom/5` enumerates substrings in order
of increasing start position, then increasing length. For example,
the pattern `aa` occurs at positions 0 and 1 in `aaa`. An empty pattern
also matches at the end. Shared arguments test equal halves and
substrings with equal margins. Each seed produces 111 answers and
one end marker in each mode.

The `numbers` family parses each spelling as both character codes and
characters. It checks the numeric type and value, canonical output and
a partially bound code list. Cases include negative integers wider than
64 bits, exact fractional values, exponents, leading layout, malformed
input and errors for an open list and a multi-character element.

The `floats` family uses integer multiples of one eighth. It checks
rounding to the nearest integer with ties toward positive infinity,
rounding down and up, truncation and the signed fractional part.
It takes the square root of the square and compares sines and cosines
rounded to millionths. This measures agreement at that precision.
The domain probes require `evaluation_error(undefined)` for the
square root of a negative number and the logarithm of zero.

The `bits` model uses unbounded signed integers. It predicts left shifts
by multiplication and right shifts by floor division. Negative counts
reverse direction. The inputs include a zero shift, negative operands
and shifts beyond the operand width.

The `ordering` family uses the standard term order. For example, the
float `2.0` precedes both `-1` and `2`. Integer and float keys stay
distinct. Equal keys have decreasing position tags, so comparing whole
pairs would give a different result from stable `keysort/2`. Compound
keys exercise arity, functor name and nested arguments.

The `updates` family changes the database after the first answer from
`clause/2`. The open call still returns removed clauses. A fresh call
sees the new first and last clauses. On redo, `retract/1` must remove
each original matching occurrence exactly once, even though each
removal immediately asserts a replacement. The trace includes the
surviving clauses after `end`, including duplicates, on replay and
in a saved regression.

The `modules` family defines a provider, a selective reexport and a
client. It compares a call through the import with a qualified call
through the reexport. A second name resolves locally until qualified
with the provider. The program checks the defining and importing
modules and confirms that private rows stay hidden from the client.

The `dcg` family recognizes one positive token or a pair of identical
positive tokens as one unit. A lookahead rule restores the first token.
The model lists every prefix and remainder for `phrase/3`, then all
complete parses for `phrase/2`. Generating two identical units produces
sentences of lengths 2, 3, 3 and 4 in that order. Both length-three
answers matter.

```sh
just iso-properties --family all --list
just iso-properties --family unification --seed 6 --mode Modern
just iso-properties --family sharing --seed 0 --route vm-il
just iso-properties --family backtracking --seed 100 --count 32
just iso-properties --family arithmetic --seed 0 --mode StrictIso
just iso-properties --family database --seed 0 --count 2 --route vm-il
just iso-properties --family control --seed 0 --count 8 --route vm-il
just iso-properties --family collection --seed 0 --route vm-il
just iso-properties --family terms --seed 0 --count 5 --route vm-il
just iso-properties --family roundtrip --seed 1 --route vm-il
just iso-properties --family syntax --seed 0 --count 4 --route vm-il
just iso-properties --family exceptions --seed 0 --count 8 --route vm-il
just iso-properties --family streams --seed 0 --count 8 --route vm-il
just iso-properties --family positions --seed 0 --count 8 --route vm-il
just iso-properties --family redirection --seed 0 --count 8 --route vm-il
just iso-properties --family fileterms --seed 0 --count 8 --route vm-il
just iso-properties --family operators --seed 0 --count 8 --route vm-il
just iso-properties --family readerflags --seed 0 --count 8 --route vm-il
just iso-properties --family atoms --seed 0 --count 8 --route vm-il
just iso-properties --family numbers --seed 0 --route vm-il
just iso-properties --family floats --seed 0 --route vm-il
just iso-properties --family bits --seed 0 --route vm-il
just iso-properties --family ordering --seed 0 --route vm-il
just iso-properties --family updates --seed 0 --route vm-il
just iso-properties --family modules --seed 0 --route vm-il
just iso-properties --family dcg --seed 0 --route vm-il
just iso-case 'property#sharing_v1_0'
just iso-failed --list
```

Omit `--family` for the original `walk` selection. The default seeds
are 0 through 15. With an explicit `--seed`, the default count is one.
Select 1 to 32 consecutive unsigned 32-bit seeds per family. With
`--family all`, each family uses the same range. A case ID already
specifies the family, generator version and seed, so use it on its own
with optional mode and route filters. For example, `property#walk_v1_6`
must produce four identical answers of `X=path(d,d,d,d) Y=3` followed
by `end`. Removing its cut allows more answers and changes event five.

Keep the generated `.pl` and `.events` files with the replay report.
History checks both files against the versioned generator and the
expected trace against the model before accepting a result. Retries
regenerate only the failing families, seeds, modes and routes. Use a new version
for changes that would alter an existing seed's fixture or expectations.

This suite runs separately from the seven fixed suites. It accepts
family, seed or case selection, mode and route filters. It leaves the
`--suite all` plan and mapped ISO coverage counts unchanged.

### Shrink a failing property

After a completed property run reports a mismatch, the runner tries to
reduce the **first failed property in plan order**. It first repeats
the original family, seed, mode and route in isolation. If the failure repeats,
it tries up to four smaller programs. A matrix attempt builds both the
managed and native executables. The original run keeps its failure exit
code, report and retry selection.

The reducer deletes input facts while preserving their order, including
duplicate occurrences. It keeps at least one fact and leaves the query,
remaining values and rule unchanged. It considers the fewest facts
first, discards candidates that change the Python model's answers, and
requires every backend's complete recorded trace to match the original.
A different failure at the same event cannot qualify. Build failures,
skipped tests and incomplete evidence stop the search.

Each search writes a new `shrink-*` directory inside the original
`run-*` directory. To select a different failure or increase the limit,
pass the original directory to `just iso-shrink`. To test a saved
example against the current build, pass the **reduction directory** to
`just iso-repro`. Substitute the paths printed by the runner below.

```sh
just iso-shrink "$run" --family sharing --seed 6 --mode Modern --route matrix --limit 12
just iso-repro "$reduction"
```

The limit counts smaller programs only. A limit of 126 covers all
nonempty proper subsets of seven facts. The reducer skips identical
programs. Read `reduction.json` for the one-based fact positions and
the outcome of each attempt.

| Status | Meaning |
|---|---|
| `minimal` | The saved program uses the fewest input facts that reproduce the exact traces under these rules. |
| `irreducible` | No smaller eligible program reproduced the failure. |
| `not-reproduced` | The isolated original passed or produced a different trace. |
| `limit-reached` | The search stopped before testing all eligible candidates. |

For a minimal example, keep the generated `.pl`, `.events`, `plan.tsv`,
`xunit.xml` and `traces.tsv` together. The replay command checks the
saved example against the seed, regenerates it and runs in a temporary
directory. It returns 0 if the example passes, 2 if the same failure
recurs, 1 for a different mismatch and 3 if the evidence or test run
cannot be verified. Neither reduction nor replay adds a baseline. Use `just iso-failed` to retry the original cases.

### Promote a reduced property

Use `just iso-promote` with a completed `shrink-*` directory. It verifies
the recorded search, source, model answers, xUnit failure and event
table, then runs the reduced case again on its original route. It saves
the regression if the same failure recurs or the example now passes
after a fix. A different failure or incomplete evidence blocks promotion.

```sh
just iso-promote "$reduction"
just iso-diff --case walk_v1_6
just iso-matrix --case walk_v1_6 --mode Modern
```

To save the first confirmed minimal example automatically during a
property run or a manual reduction, add `--promote`.

```sh
just iso-properties --family all --seed 100 --count 16 --promote
just iso-shrink "$run" --seed 6 --mode Modern --promote
```

Ordinary test runs leave the fixture directory untouched. A failing
property still fails when promotion succeeds. Review the new file under
`tests/conformance/iso-regressions/` and include it with the fix. Each
family, version and seed combination has one file. Repeated promotion preserves the first
recorded mode and route. A different program or set of expected answers
for that seed produces a conflict and leaves the existing file intact.

The file contains the reduced Prolog source and the Python model's
ordered events, including exhaustion. Database regressions preserve
the final ordered `db` events after `end`. The original property ID,
mode and route record where the mismatch occurred. The fixed case has
a separate ID such as `differential#walk_v1_6`. The two IDs retain
separate baselines. Both modes run on the VM and direct IL by default.
The existing matrix job also checks generated C# and NativeAOT.
No build artifacts, seed generator or SWI-Prolog installation are
required to replay the saved case.

The first fixture, `walk_v1_6.pl`, came from a deliberate missing-cut
test. It checks that a cut commits to the first edge while both later
edge calls retain their alternatives. Two identical facts produce four
identical answers. An extra answer on redo fails at event five.

### Replay a group of cases

Use `just iso-group` from the repository root with Python 3.10+ and the
.NET 10 SDK. Without filters it replays all 604 core cases individually
in both modes on both engines, for 2,416 executions. Each execution uses
the same isolated runner as `just iso-case`.

Use `--suite all` for the seven replayable suites. The 604 core, 125 review,
30 boundary, 12 host and 11 profile cases contribute 3,128 executions.
The 600 reader cases add 2,400 executions. The 26 handwritten differential
cases and the first promoted regression add 54 paired comparisons for
a total of 1,409 cases and 5,582 test results. Use `--list` for the
current plan as more regressions are added.
External corpus checks use separate runners.
Repeat `--suite` to combine suites. A qualified `--case` selects its own
suite by default. With one named suite, you can omit the prefix.

| Command | Selection |
|---|---|
| `just iso-group --suite all` | All seven suites on their default routes in both modes |
| `just iso-group --suite reader` | All 2,400 source and stream executions |
| `just iso-group --suite reader --mode StrictIso --route stream` | 600 StrictIso checks through `read_term/3` |
| `just iso-group --suite reader --case integer.rational --route source --list` | Preview both modes for a dialect-sensitive input |
| `just iso-group --suite review --case xor_value` | The same four executions as `just iso-case 'review#xor_value'` |
| `just iso-group --suite core --suite review --predicate xor --list` | Preview 16 executions across two suites |
| `just iso-group --suite host --suite profile --mode StrictIso --engine il` | 23 StrictIso compiler checks |
| `just iso-group --groups` | Browse clause and predicate names with case counts, without running tests |
| `just iso-group --clause 8.10` | All 24 core cases for `findall`, `bagof` and `setof`, for 96 executions |
| `just iso-group --predicate call --engine vm` | 12 cases across the `call` family on bytecode in both modes |
| `just iso-group --engine il --mode Modern` | All 604 core cases on direct IL in Modern |
| `just iso-group --clause 8.15 --predicate call --engine il --mode StrictIso --list` | Preview six executions without starting .NET |

Add `--list` to preview one tab-separated row per execution with the case ID,
mode and route. Remove it to run the selection. Use `--route` with `vm`,
`il`, `source`, `stream`, `vm-il` or `matrix`. The existing `--engine` option is an alias.
For example, `--suite all --route stream` selects only reader inputs.
Use `--mode StrictIso` or `--mode Modern` to narrow the modes.
Repeat a filter to include either value. Different filters must all match.
For example, `--predicate atom_chars --predicate atom_codes --engine vm`
runs both families on bytecode. Overlapping groups run each case once per
selected route. Unknown names and empty intersections fail before the build.

- **Clause** uses the numeric components of the stable core case ID. `8.14.2`
  includes `8.14.2.5`, while `7.8.1` excludes `7.8.10`. Secondary tracker
  references do not change a core case's ID. For named suites, the runner
  uses numeric references in `tests/conformance/evidence.tsv` or, for
  paired comparisons, `tests/conformance/differential.tsv` and promoted
  fixtures' `% group` headers, expanding ranges such as `9.4.1.4–9.4.4.4`.
- **Predicate** uses the bare name across arities. Groups come from the named
  control, predicate and arithmetic requirements in Part 1 clauses 7–9 of
  `tests/conformance/evidence.tsv`. A shared requirement gives each listed
  operator the same cases. A goal can also support several requirements.
  For example, `--predicate sin` selects `8.6.1/sin` through its arithmetic
  mapping. Differential cases use the predicate column of their own manifest
  or the predicate in the saved `% group` header.
  Quote shell operators, as in `--predicate '=..'`.

The command passes the execution plan to xUnit, reports each result and returns
a failing exit status for a mismatch or skipped test. It leaves coverage
evidence untouched. Use `python3 tests/conformance/iso_group.py` with the same
options to run without `just`.

### Track replay regressions

Each `just iso-case` or `just iso-group` run prints its directory under
`artifacts/iso-replays/`. Run the same selection again after a change. The
runner automatically compares it with the most recent complete run for that
set of case IDs, modes and routes. A smaller group cannot replace the
baseline for the full selection. Older reports remain valid. To repeat the
previous five-suite selection, use `--suite all --route vm --route il`.
To reproduce the six-suite plan, also add `--route source --route stream`.
The JSON field `engine` records the route, including `source`, `stream`, `vm-il` and `matrix`. Named
cases keep the suite prefix in saved plans, comparisons and retries, so
identical names from different suites remain distinct. Preview commands
leave history untouched.

| Result | Meaning |
|---|---|
| `regression` | A previously passing execution failed |
| `still-failing` | The same execution failed again |
| `fixed` | A previously failing execution passed |
| `uncompared-failure` | An execution failed on the first run for this selection |

Use the directory printed by the runner to repeat a specific comparison.
For example, set `before` and `after` to two saved directory paths, then run
`just iso-compare "$before" "$after"`. This compares identical selections
offline. The exit code is 1 for a new regression, 0 for no new regression
and 2 for invalid or incompatible reports. An actual test run still fails
for **any** failed execution, including a known failure.

To pin a baseline while running tests, add `--baseline "$before"` to
`just iso-group`. The baseline may be larger if it covers every selected
execution. For example, `just iso-group --predicate call --baseline "$before"`
can use a complete 2,416-execution run. Only selected executions are compared.

### Retry failed executions

```sh
just iso-failed --list
just iso-failed
```

The first command previews the failures from the latest run. The second runs
only those exact combinations of case, mode and route, and compares them
with their source run. For example, a failure confined to Modern direct IL
causes one retry. A clean run leaves nothing to retry and starts no tests.
Use `just iso-failed "$after"` to return to a particular run after other
tests have run. Append `--list` to preview it.

Each run saves `plan.tsv` and requests `xunit.xml`. The runner publishes
`report.json` only when every planned execution has one result and the
process exit agrees with the XML. Missing, duplicate, unexpected or skipped
results prevent publication. If the latest run is incomplete, a retry stops
and asks for a complete run. The automatic baseline search skips unfinished
runs. A retry never supplies full-suite coverage evidence.

Keep all three files together when moving a run. For differential comparisons,
keep the human-readable `traces.tsv` alongside them. Linux CI uploads the
filtered core group, all six named suites, both differential routes
and all 26 property families under `iso-replays-linux-x64`.
Download and extract two such artifacts to compare their run directories
offline. History is local to
each workspace. Removing old run directories removes those baselines.

### Mutation checks

Run the following checks separately from the repository root on Linux or macOS
with Python 3.10+ and the .NET 10 SDK.

| Command | Scope | Limit per build and test invocation |
|---|---|---|
| `just mutations` | Twenty-two checks on managed bytecode and direct IL | 180 seconds |
| `just mutations-generated` | Four checks on managed and NativeAOT builds of generated C#. Requires the platform NativeAOT toolchain. | 600 seconds |
| `just mutations-plc` | Five checks on standalone IL and NativeAOT programs built by `plc --aot`. Requires the platform NativeAOT toolchain. | 600 seconds |

All three commands copy the current working sources into a temporary directory,
including uncommitted changes. Each run writes a fresh directory
under `artifacts/mutations/` with `summary.json`, xUnit XML results and build logs.
The runner clears `DOTPROLOG_EVIDENCE_DIRECTORY` for its children so deliberate
failures stay separate from the [coverage report](#requirement-and-execution-coverage).

The runner changes one C# expression or statement at a time. Each group starts with
passing tests in StrictIso and Modern. After restoring the source, it repeats those
tests and checks that the affected assemblies match their original SHA-256 hashes.
For `plc`, this check uses the compiler executable assembly and its dependencies
in the CLI build directory.

#### Managed bytecode and direct IL

| Injected fault | Required observation |
|---|---|
| Reverse the `mod` sign adjustment for machine integers or big integers | `signed_division` fails. For example, `-(2^64) mod 5` must produce 4 and `2^64 mod -5` must produce −4. |
| Retain duplicates in `sort/2` | `existential_set` fails when `setof/3` retains a repeated value. |
| Resume `clause/2` at the current database generation | The second `clause_view` answer is `kept` instead of `removed` on all eight managed combinations. |
| Change the resource named in a memory error | `heap_bound` reports `unexpected` instead of `memory`. |
| Change the syntax error for an illegal number | `bad_number` loses its first answer, `chars`. |
| Translate a host I/O exception to another atom | `input_fault` reports `unexpected` instead of `system`. |
| Add one to the requested halt status | `stop_status` observes 38 instead of 37. |
| Report an oversized integer arity as an integer representation error | `arity_limit` loses its third answer, `large`. |
| Blame the value instead of the name of an unknown flag | `date_flag` loses its `rejected` answer. |
| Append clauses in `asserta/1` | `database_order` fails on the order of retracted clauses. |
| Compare UTF-16 code units directly | `atom_order` loses its `scalars` answer because U+10000 sorts before U+E000. |
| Reverse the original positions used to break ties in sorting | `witness_groups` returns `unexpected` for its first group. The standard library calls `keysort/2` inside `bagof/3` before the direct `key_order` check runs. |
| Save the binary file offset without accounting for a peeked byte | `binary_input` loses its `replayed` answer on all four caller and provider combinations in both modes. |
| Let `2.0 ** (-1100)` return zero on underflow | `float_limits` loses its second answer, `underflow`, on all four caller and provider combinations in both modes. |
| Ignore a cut in the interpreter | Consulted callers give a second `direct_cut` answer. Compiled callers reach the bytecode cut in the standard library's `once/1` and give `a` instead of `outside` on the third `once_scope` answer. |
| Ignore a cut in the compiled runtime | Only compiled callers give a second `direct_cut` answer. |
| Emit a soft cut for a hard conditional in the compiler or the IL emitter | `conditional` returns a duplicate instead of the fallback on the third answer. The IL-only fault leaves interpreted callers unaffected. |
| Swap which mode lists `occurs_check` | `iso_profile_flags` fails in both modes on consultation and direct IL. |
| Drop empty procedures declared only with `discontiguous/1` | `iso_load_declarations` fails on bytecode and direct IL in both modes. |
| Exchange the two list arguments when translating grammar pushback | `iso_grammar_preparation` fails on bytecode and direct IL. |

#### Generated C# and NativeAOT

The generated command enables both compiled and AOT test switches for its child
processes. It builds and runs a managed host and publishes and runs a native
executable. The native publish check rejects managed DLLs in the output and IL
warnings in the publish log. On both hosts, predicates loaded at runtime execute
as bytecode.

Each host checks StrictIso and Modern with all four combinations of consulted
and compiled callers and providers. The host reports each route in order, even
after an answer mismatch. The test checks the host identity and all eight routes
before recording a pass.

| Injected fault | Required observation on both language modes |
|---|---|
| Emit a jump in place of a cut | Compiled callers give a second `direct_cut` answer on both hosts. |
| Emit a soft cut for a hard conditional | Compiled callers return `a` instead of `fallback` on the third answer on both hosts. |
| Repeat the interpreter cut mutation | On both hosts, consulted callers fail at `direct_cut` and compiled callers fail at `once_scope`. |
| Incorrectly require dynamic code support for a compiled cut | Only compiled callers on NativeAOT give a second answer. Every managed route must pass. |

#### Standalone direct IL and NativeAOT

`just mutations-plc` runs the standalone compiler in both language modes. Each
invocation checks rejection of malformed input, then builds a valid program.
The test runs the emitted `PrologProgram.dll` with `dotnet` and runs the native
executable published from that same IL. Each must exit successfully before
the runner compares its answers. A compiler error, failed publish, IL warning
or missing trace terminator invalidates the run.

The 112 shared queries have the same expected answers in both modes. To detect a
lost `--mode` option, the program also checks whether `*->` is an initial operator
with priority 1050 and specifier `xfy`. Only Modern supplies that operator.

| Injected fault | Required observation |
|---|---|
| Always pass Modern to the IL emitter | Both StrictIso programs report the Modern profile. Both Modern controls pass. |
| Return zero when the engine halts | Both programs print the expected marker but exit with 0 instead of 37 in both modes. |
| Emit a jump instead of a cut | Both programs return `[a,a,b,other]` for `direct_cut` and `[a,again,outside]` for `then_cut` in each mode. |
| Emit a soft cut for a hard conditional | Both programs return `[a,then_again,a,then_again,b,then_again,fallback]` for `conditional` and `[unexpected_redo]` for `negated_probe` in each mode. |
| Require dynamic code support for a compiled cut | Only the native programs return extra answers for `direct_cut` and `then_cut`. Both managed IL runs pass. |

#### Interpreting mutation results

A mutation counts as `killed` only if the assembly changes and every selected test
produces the expected pass or exact failure message. A green run with the fault
present is a `survived` result. Skipped tests, unexpected failures, stale binaries,
build failures and timeouts invalidate the run. Any survivor or invalid result
fails the command.

CI checks the source targets and the result classifier offline. The three
mutation runs are opt-in. The 21 checks include faults repeated on different
execution paths. They measure detection of the selected faults only.

### Managed direct IL

Run the two managed backends from the repository root with Git and network access.
Each runner verifies the pinned Logtalk revision and writes a separate JSON report.

```sh
DOTPROLOG_RUN_EXTERNAL_CONFORMANCE_TESTS=1 \
DOTPROLOG_LOGTALK_REPORT_PATH="$PWD/artifacts/logtalk-iso-conformance.json" \
DOTPROLOG_LOGTALK_IL_REPORT_PATH="$PWD/artifacts/logtalk-iso-direct-il.json" \
dotnet test --project tests/Integration/Integration.Tests.csproj -- \
  --filter-class Integration.Tests.LogtalkConformanceTests
```

The IL runner compiles each source group's adapter, support clauses, directive fixtures and
assertions together in StrictIso with `double_quotes=codes`. It checks that each case has a
compiled entry point and checks deterministic success before discarding alternatives.
Linux CI compares the inventory, exclusions and case results against consulted bytecode.
The direct IL suite runs on the managed runtime. Publishing direct IL with NativeAOT
has separate focused tests.

### Generated C# reports

Run the following commands after the two managed reports above. The native run needs a
NativeAOT toolchain for the current host. Use a fresh report directory for each build.

```sh
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 \
DOTPROLOG_RUN_AOT_TESTS=1 \
DOTPROLOG_LOGTALK_GENERATED_REPORT_PATH="$PWD/artifacts/logtalk-iso-generated.json" \
DOTPROLOG_LOGTALK_GENERATED_AOT_REPORT_PATH="$PWD/artifacts/logtalk-iso-generated-aot.json" \
dotnet test --project tests/Integration/Integration.Tests.csproj -- \
  --filter-method '*PinnedIsoCorpusExecutesThroughGeneratedCSharpAndBothBoundaries' \
  '*PinnedGeneratedCSharpMatrixExecutesUnderNativeAot'
python3 tests/conformance/logtalk_matrix.py artifacts
```

Each generated runner checks 762 assertions on each of three routes. In `generated-csharp`,
both the assertions and their support predicates are compiled. In `generated-to-consulted`,
the runner consults the support code. In `consulted-to-generated`, it consults the assertions.
The runner records the source, upstream ID, expectation, route, status and any failure
detail. The test host checks each result against the selected declarations even when no
report path is set. Each full deployment also checks the total of 2,286 successful executions.

Linux CI runs the same comparison. The four JSON files produce `logtalk-iso-matrix.csv`
with one row per executable case and eight result columns. The CSV covers two managed
paths plus three generated routes each for managed execution and NativeAOT. The standalone
consulted NativeAOT gate runs separately. The Part 1 topic comes from the source fixture
in `tests/conformance/logtalk_topics.json`. Use it to find related cases. Several requirements
can share a reference, and passing a fixture does not establish full coverage of that section.

### Replay a case

Set `DOTPROLOG_LOGTALK_CASE_ID` to a unique bare name or the CSV's `source#id` key.
For example, two directive fixtures both use `ensure_loaded_1_02`. This command runs the
initialization example and its preceding setup cases on all three managed generated routes.

```sh
DOTPROLOG_LOGTALK_CASE_ID='directives/initialization_1/tests.lgt#ensure_loaded_1_02' \
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -- \
  --filter-method '*PinnedIsoCorpusExecutesThroughGeneratedCSharpAndBothBoundaries'
```

The same selector works with the native generated runner and the managed consulted and direct
IL runners. Omit report paths during replay. Ambiguous names, unknown cases and attempts to
write a full report from a selected run fail the test.

### Why iso_open_4_03 is audit-only

The Part 1 example in 8.11.5.4 opens a text file for reading and binds a stream.
DotProlog succeeds at that operation. The [pinned Logtalk case](https://github.com/LogtalkDotOrg/logtalk3/blob/11dfd24eb6673250be996012489e65c0f9370a7c/tests/prolog/predicates/open_4/tests.lgt#L45-L50)
also requires `read(S, foo)` followed by `at_end_of_stream(S)`. Its
[file helper](https://github.com/LogtalkDotOrg/logtalk3/blob/11dfd24eb6673250be996012489e65c0f9370a7c/tools/lgtunit/lgtunit.lgt#L3526-L3530)
writes exactly the four characters `foo.`.

Part 1 clause 6.4.8 requires a layout character or `%` after the terminating dot.
EOF cannot supply that character. In StrictIso the read therefore raises a syntax error.
Adding a space makes the term readable, but the space remains in the stream after the dot
(8.14.1.1). The immediate EOF check then fails. Modern accepts the original file and reaches
EOF after the read.

`LogtalkConformanceTests.OpenFixtureSeparatesOpeningReadingAndEndOfStream` checks the file
bytes and all three outcomes separately from the independent score. Keep the pinned input
and expectation intact. Revisit the exclusion if a future upstream revision changes the test.

### Shared behavior fixtures

The local programs in `tests/conformance/behavior/` run in StrictIso and Modern.
They have separate expectations from the pinned Logtalk corpus and do not change its totals.
`tests/Integration/BehaviorRunner.cs` specifies the ordered answers to 112 queries.
It checks each answer, including duplicates, then asks for one more to confirm exhaustion.

The queries cover direct cut and `call(!)`, recovery after backtracking, a non-callable
goal that can be reached or skipped, module lookup and repeated grammar parses.
They also check binding rollback after negation and failed unification. An if-then-else
must commit the condition while retaining the alternatives in the selected branch
and the next clause.
Two consecutive queries share a dynamic database. The running call must still return
`old` after replacement, while the next call must return `new`. Regression tests change
the source in memory and check that the runner identifies the first wrong, missing or
extra answer.

The arithmetic cases pass expressions to `value_of/2` in the provider module
and check the returned values in the caller. For example, dividing 23 by −5
gives −4 with `//` and −5 with `div`. The corresponding `rem` and `mod`
results are 3 and −2. Other queries check promotion to big integers, signed
shifts, adjacent integers above binary64 precision, halfway rounding and the
types of results. Comparisons with π, exponential and logarithmic results
allow small absolute errors. The cases pin DotProlog's documented choices
where the standard leaves behavior to the implementation.

The exception cases check the complete formal error, including the culprit
when applicable. In `division_redo` the first divisor succeeds, the second
raises a zero-divisor error and the third must never run. Recovery must
undo the quotient binding and preserve the caller's fallback clause.
`nested_unwind` checks that an unmatched inner handler propagates a term
with shared variables to the outer handler. Other cases check rollback
after `fail/0` and `false/0`, the scope of `once/1` and if-then, fresh
variables in `findall/3`, and the ordered groups from `bagof/3`.
`ticket_redo` retracts two identical facts and then a distinct fact.
The next query checks that these removals survived backtracking.

#### Failed unification and negation

`alias_difference` compares pairs with shared and independent variables across
a module call. It checks both outcomes of `\=/2` and verifies that the probe
leaves the variables unbound and distinct. `negated_probe` gives a goal one
answer followed by an exception. Negation must stop at the first answer.
When the first clause cannot match, the exception must reach the caller.

#### Proper sublists and corrigenda

The provider interleaves answers for two keys. In `sublist_bag`, the first
key selects positions 1, 3 and 5, preserving the duplicate in
`[red,blue,red]`. The other selects positions 2, 4 and 6. The companion
`sublist_set` requires each group to be sorted and free of duplicates.

`qualified_set` retains the compound existential qualifier in the corrected
`setof/3` example (Cor.3 8.10.3.4). The result must unify with
`[a,b,f(b),f(a)]` and the quantified variables must remain free.
`unqualified_set` removes the qualifier. That same output must now fail.
Collecting into fresh variables must succeed and preserve the correspondence
between each variable and its `f/1` term.

| Case | What the test observes |
|---|---|
| `bar_forms` | The stream reader distinguishes a list separator, a quoted bar and the character code 124, then reaches end of file. The [source fixture](#source-loading-and-diagnostics) checks the same distinctions during loading. |
| `float_type` | A computed integer and a large integer give `type_error(float, Culprit)` with the evaluated value. A float succeeds. |
| `code_errors` | A non-integer element, an improper list and an out-of-range code give the specific integer, list and character code errors. None uses the removed `character_code_list` domain. |
| `arity_limit` | At the reported maximum of 255 the first and last arguments are distinct fresh variables. One more argument and an arity of 2⁶⁴ both give `representation_error(max_arity)` and leave the result unbound. |
| `date_flag` | Setting `date` to `'July 1988'` gives `domain_error(prolog_flag,date)`. A lookup still reports an unknown flag and enumeration omits it. |

#### Error recovery and termination

The shared queries exercise malformed and incomplete terms through
`read_term/3` and `read/2`. Both require a caught syntax error and a successful
read on a fresh stream. The state of the damaged stream is unspecified.
`bad_number` checks the error term for malformed character and code lists
and then converts a valid number. `bad_status` checks the instantiation and
integer type errors from `halt/1` with a variable, an atom and a float.

The `effects` suite runs on the four caller and provider combinations for
each of direct IL, managed generated C# and NativeAOT generated C#. Each
combination includes a fully consulted control. The host repeats each
operation before, during and after a fault on the same engine, checking
the answer, rollback of the protected binding and exhaustion.

| Case | Fault and expected result |
|---|---|
| `heap_bound` | Two terms of arity 255 cross a 500-cell heap limit and raise `resource_error(memory)`. |
| `choice_bound` | A finite recursion of depth 24 leaves alternatives open and crosses a limit of eight choice points. It raises `resource_error(memory)`. |
| `input_fault`, `output_fault` | The standard reader or writer throws an `IOException`. The host verifies that the injection ran, Prolog caught `system_error` and the failed write left no output. |

`stop_zero` and `stop_status` print a marker and halt inside `catch/3`.
The embedded host requires `RunResult.Halted` with status 0 or 37.
The standalone host starts the same published application with each command
on standard input, once as managed IL and once as a native executable.
Each process has a 30-second deadline. Its output must contain only the
marker and its exit code must match. A handler, continuation or fallback
that runs after the halt leaves extra output and fails the check.

#### Database and control checks

The caller passes terms to database operations in `behavior_source`. The host
checks the execution path for both predicates before each query. Query order
matters because a later query can observe changes made during backtracking.

| Queries | Expected behavior |
|---|---|
| `db_order`, `rule_sharing`, `variable_rule` | Prepending and appending preserve repeated facts. Stored rules keep shared variables and resolve local goals in the provider. Each inspection returns fresh variables. A variable body becomes `call(behavior_source:X)`. |
| `bad_heads`, `bad_bodies` | A variable head raises an instantiation error. A numeric head and malformed control bodies give callable type errors with the original culprit. Invalid bodies leave no definition. |
| `clause_view`, `clause_after` | The active enumeration returns `[start,removed,kept]` even though the first answer triggers a deletion and insertion. The next enumeration returns `[start,kept,added]`. |
| `retract_view`, `retract_after` | After the first removal the predicate is abolished and recreated. Redo returns both original duplicate clauses, and the next call finds only the replacement. |
| `selective_clear`, `db_lifetime` | A repeated variable selects equal arguments without binding the pattern. Removing all clauses preserves the procedure. Abolishing it removes the indicator until a new assertion. |
| `procedure_scope`, `import_boundary` | Hidden procedures stay local. An imported predicate can be called, but implicit inspection and modification raise the corresponding permission errors. Explicit inspection returns all three facts. |
| `private_controls`, `static_controls`, `static_retract` | Inspecting private controls and changing static procedures raise distinct errors. A failed removal leaves the original answers intact. |
| `unknown_policy`, `call_validation` | The provider switches from error to failure and back for undefined calls without changing the caller's flag. A malformed meta-call reports the whole qualified goal before any output. |
| `condition_cut`, `then_cut`, `meta_choice` | A cut inside a condition or `call/1` leaves outer alternatives available. A cut in the selected branch discards the next clause and preserves choices made after the cut. |
| `repeat_steps` | Redo consumes two rows, then exhaustion raises an exception. The handler supplies one final answer and terminates the repetition. |

The focused managed checks also change the fixtures in memory to verify the
first mismatch reported for incorrect clause order, sharing, visibility on
redo, replacement, repeated variables, cut scope and repeated answers.

```sh
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*ConsultedAndDirectIlAnswers' '*FirstWrongAnswerIdentifiesTheRegression' \
  --fail-skips on
```

#### File and stream checks

The host prepares a private directory for each route. It replaces `__FILES__` in
`provider.pl` with that directory's path. The managed and native standalone
programs share a compiled path, so the host recreates the files between runs.
The host checks the output bytes before recording evidence. A separate test
changes a variable name in the term output and verifies that the byte comparison
catches the error even when every query returns its expected answers.

The 15 stream queries check UTF-8 input with a byte-order mark, malformed UTF-8,
raw bytes including trailing zero, and saved positions after peeking. For
example, `binary_input` peeks at 255, saves the position, consumes 255 and
peeks at 84. Returning to the saved position must discard that lookahead and
deliver 255 again. In `input_redo`, backtracking restores variable bindings
while the stream advances to the next byte.

Other queries check repeated end markers, a permission error past EOF and
reading newly appended text after `eof_action(reset)`. A second reader
checks flushed output while the writer is still open. The term cases check
variable order and sharing, character conversion, quoting and canonical list
syntax. Invalid operations must preserve the next input. A bound stream
argument or duplicate alias must leave an existing destination file intact.

#### Term order, copying and atoms

The 22 term and atom queries pass values between the caller and provider
modules. The order checks distinguish floats from integers, compare adjacent
integers 2⁶⁴ and 2⁶⁴ + 1 and check compound terms by arity, name and arguments from
left to right. Sorting two permutations of the same variables must give the
same identities in the same order. Either variable may come first. The
`keysort/2` case includes duplicate pairs and values in descending order
within a key, so dropping duplicates or sorting the values changes the answer.

The copy checks bind a variable in a copy and verify that the source and a
second copy remain independent. They also check sharing, variable traversal
order and rollback on redo. The `occurs_guard` query requires
`unify_with_occurs_check/2` to reject direct and indirect cycles and undo
earlier bindings. The tests for existing cycles record
[DotProlog behavior](iso-processor-characteristics.md#occurs-check-and-cyclic-terms).
Ordinary cycle creation is undefined by ISO. DotProlog rejects copying a cycle
with `representation_error(cyclic_term)` and preserves sharing in a thrown
cyclic term. The host receives only the answer labels.

The atom checks compare U+E000 and U+10000 by code point, enumerate the four
splits of `'a😀b'` in order and check empty and overlapping substrings.
Character and code lists must round-trip with partial tails. Invalid offsets,
surrogate codes and invalid list elements must give the expected formal error.

#### Malformed source and running the fixtures

Consultation and both emitters must reject `malformed.pl` with `DPL0003` at line 1,
column 8. The emitters must produce no code. The standalone compiler must report the
same error, exit with status 65 and leave the output directory absent.

Run the full group from the repository root with a NativeAOT toolchain installed.

```sh
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 \
DOTPROLOG_RUN_AOT_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-class Integration.Tests.BehaviorConformanceTests
```

Omit both environment variables for the fast tests. They exercise consulted bytecode,
managed direct IL and calls across that boundary in both directions. The full group
also checks generated C# and its calls to and from bytecode under managed execution
and NativeAOT. For direct IL published by `plc --aot`, the tests compare both
the managed and native output with the expected language profile, ordered answers
and an end marker for each query. The `nativeaot-il` route records success only
after both programs pass.

### Language mode boundaries

`ModuleConformanceTests` reads the programs in `tests/conformance/profiles/`.
Each program runs in a fresh engine. The host checks whether the entry point
is interpreted or compiled, requires exactly one answer followed by exhaustion,
and checks the complete output. It supplies the expected mode to `verify/1`
independently of the program's own flags.

The nine `iso_profile_*` programs run in both modes on consulted bytecode,
direct IL, generated C# and NativeAOT. The earlier `profile` cases still run
as separate host tests. Search for `profiles#` in the evidence map to find
the new runtime cases.

| Program suffix | Behavior under test |
|---|---|
| `arithmetic` | StrictIso raises an evaluable type error for direct and constructed `rdiv/2` expressions. Modern reduces equivalent fractions to the same value. |
| `control` | Calling a constructed soft cut in StrictIso raises a permission error before any output. Modern preserves duplicate solutions and suppresses the fallback. |
| `conversion` | Four identical input terms check the initial identity mapping, a conversion, disabling it and restoring identity. |
| `flags` | StrictIso excludes `occurs_check` from enumeration and rejects reads and changes. Modern enforces it, preserves it after an invalid update and allows switching it off. |
| `operators` | Both modes preserve standard operators and leave the table intact after a conflicting declaration. The initial extension operators and quoted output differ. |
| `options` | Both modes reject invalid spacing without printing the term. Only Modern accepts `spacing(next_argument)`. |
| `output` | Direct and constructed calls to `writeln/1` write two lines in Modern. StrictIso reports an unavailable procedure and the recovery goal still writes. |
| `reserved` | StrictIso distinguishes modification and access errors for a constructed reserved name. Modern can insert, read and remove the clause. |
| `shadow` | User definitions of `between/3` and `'*->'/2` keep their answers and alternatives through direct and meta-calls in both modes. |

The nine `iso_ext_*` files each use one Modern extension. The same bytes must
pass on all four Modern paths and fail in StrictIso during consultation, C#
generation and IL emission. Cases cover backquotes, Unicode escapes, grouped
digits, rational literals, infix `xor`, soft cut, a goal directive, a reserved
predicate definition and a reserved dynamic declaration. StrictIso must report
the expected diagnostic and source span without writing output. The emitters
must agree with consultation and leave no C# text or IL bytes. The report
records these successful rejections separately from executions under Modern.

Run the fast checks from the repository root with this command.

```sh
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method '*ConsultedAndDirectIlPrograms' '*StrictIsoRejectsModernExtensionsBeforeEmission' \
  --fail-skips on
```

The [full class command](#source-loading-and-diagnostics) also runs the generated
C# and NativeAOT cases. See [language modes](../explanation/language-modes.md)
for the differences between the profiles.

### Source loading and diagnostics

`ModuleConformanceTests` runs each program in `tests/conformance/loading/` in a fresh
engine in StrictIso and Modern. The consulted path reads an actual file. Direct IL,
generated C# and NativeAOT use the same source with its full path so nested relative
references resolve from the referring file. The runner checks the installed predicate
type and requires exactly one answer to `verify/0` followed by exhaustion.

| Program | What the test observes |
|---|---|
| `iso_load_declarations` | Empty dynamic, multifile and discontiguous procedures exist and fail on a call. Scattered clauses keep their order and the empty dynamic procedure accepts an assertion. |
| `iso_load_include` | Nested relative includes insert clauses in place. Including the same leaf again contributes another answer. |
| `iso_load_multifile` | Two files contribute ordered clauses. Loading the first file again through alternate relative paths adds no clauses and preserves duplicates from distinct files. |
| `iso_load_initialization` | Loading and installing are silent. The ensured unit initializes once before the parent. The included goal keeps its position among the parent's goals. An earlier goal calls a later definition. The exact output is `oncefirstinlinelast`. |
| `iso_load_layout` | The reader distinguishes three uses of the bar character. A block comment and a line comment after the last clause contain apparent clauses that must be ignored. |
| `iso_load_operators` | Changing associativity changes the next parse tree. Removing the operator clears its table entry. |
| `iso_load_reader` | Operator, quote and character conversion directives in included text affect the next parent clause. The earlier clause stays unchanged. |
| `iso_load_quotes` | Under DotProlog’s [load unit rules](../explanation/language-modes.md#defaults-and-local-directives-have-different-scopes), the ensured unit starts with `chars`, switches to `codes` and leaves the parent using `atom`. |

`InvalidSourceIsRejectedBeforeEmission` creates a temporary source tree for each mode.
It checks malformed declaration lists and indicators, invalid or missing file arguments,
an include cycle and syntax errors in both kinds of dependency. Each case must report
one error with the expected identifier, originating file, offset, length, line and column.
The C# and IL emitters must return the same diagnostic as consultation and produce no
source or assembly bytes. The exact diagnostic format and the order across separate
load units are DotProlog regression checks.

Run the consultation, direct IL and diagnostic checks with the following command.

```sh
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-method 'Integration.Tests.ModuleConformanceTests.ConsultedAndDirectIlPrograms' \
                  'Integration.Tests.ModuleConformanceTests.InvalidSourceIsRejectedBeforeEmission'
```

To include generated C# and NativeAOT, run the full class with both build options enabled.

```sh
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-class Integration.Tests.ModuleConformanceTests
```

### Generated indexing checks

`IndexConformanceTests` checks whether first-argument indexing or a consistent renaming
of variables changes a program's answers. Each seed generates a terminating program
with 31, 32 or 33 clauses around the 32-clause index threshold. The default seeds are
`0`, `1`, `2`, `31337`, `65536` and `20261218`.

Each program has duplicate clauses, disjunctions and both shared and distinct variables
in the result. Odd seeds add a wildcard head. The 12 queries cover ten ground keys,
an absent key and an unbound key. They distinguish `7` from `7.0` and `f(a)` from `f(b)`.
The C# model scans the generated clauses in source order. It predicts each tag and
whether the two output variables should be identical. Every route must match those
answers in order, including duplicates, and stop at the expected point.

| Backend | Index settings | How the test observes answers |
|---|---|---|
| Managed bytecode | On and off | Check the entry instruction, then enumerate solutions |
| Managed direct IL | On and off | Check index tables before emission and run installed predicates |
| NativeAOT direct IL | On and off | Publish a standalone IL program using the compiler's publishing project and compare the entire trace |
| Generated C# on .NET and NativeAOT | On | Build and run the generated predicates in both hosts |

This gives 192 program executions and 2,304 query checks. Each coverage record represents
one program with all 12 queries. The generated C# emitter always enables indexing.
The native IL tests publish eight executables, one for each mode, setting and renaming.

Replay a single unsigned 32-bit seed from the repository root. Omit the two opt-in
switches for just the managed bytecode and direct IL checks.

```sh
DOTPROLOG_PROGRAM_SEED=31337 \
DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1 \
dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- \
  --filter-class Integration.Tests.IndexConformanceTests
```

Keep replay output separate from a complete run. The predicate name contains the seed.
On an answer mismatch, use the failing goal and index setting to reproduce it. Remove
unrelated clauses while retaining the same discrepancy, then keep the reduced source
and explicit expected answers as a regression fixture.

### Focused strict-mode review

The September 2026 review of the local Part 1 publication and its 2007 and 2012 corrections
started with 96 original cases in `tests/conformance/strict_iso_review.pl`. This separate fixture
runs in both StrictIso and Modern. It supplements the existing
inventory; it is not a complete independent certification.

| Reviewed requirements | Implementation and new evidence |
|---|---|
| Cor.1 6.3.7, atom-valued double quotes | `TermReader` recognizes their atom grammar before parsing operators and functional notation; reader, source-loading, runtime `read/1`, and generated-code regressions |
| Cor.1 8.16.4–5 and Cor.2 8.16.4–8, text conversions | `TextBuiltins` validates bound output lists and their elements before unification; partial lists, mismatches, rollback, alternative number spellings, and error terms |
| Cor.2 8.2.4, 8.4, 8.5.5 | Non-binding subsumption, stable key sorting, output aliasing, and first-occurrence variable order |
| Cor.1 8.8.1 and 8.14.4 | Clause inspection preserves variable sharing and fresh variables; operator enumeration binds its outputs |
| Cor.2 7.8.3, 7.8.9, 8.15.4–5 | Meta-goal validation before side effects, caught goal errors, appended arguments, nested calls, full disjunction answer order, and condition commitment |
| Cor.2 8.9.3–5, 8.11.5, 8.14.3 | Static database permissions, retained empty dynamic procedures, bound stream rejection before truncation, and reserved operator restrictions |
| Cor.1 and Cor.2 clause 9 | Arithmetic result types, signed division, evaluated error culprits, trigonometric boundaries, and exceptional domains |

`StrictIsoReviewTests` runs the fixture as consulted bytecode and adds host-observable input,
output, and file-preservation checks. `GeneratedFacadeTests` runs it through generated C# and
both directions of generated/consulted calls. The strict NativeAOT runner executes all 125 cases
as generated code and again as runtime-consulted code, for 250 checks.

The initial review preceded the local availability of Corrigendum 3. The subsequent
[tracker recheck](iso-conformance-tracker.md#recheck-evidence) uses the final 2017 publication.
Part 2 modules and Part 3 grammars have a [separate evidence ledger](iso-parts2-3-conformance.md).

### ISO standards review

The original five-publication review covered Part 1:1995, Cor.1:2007, Cor.2:2012,
Part 2:2000, and TS Part 3:2025. Their requirements and Part 1's informative Annex A were
checked against the implementation and tests. Two invoice PDFs were excluded.

Five defects were fixed:

| Reference | Fix |
|---|---|
| Part 1 7.11.2.1 | Both modes start with `char_conversion=on` |
| Part 1 8.17.2.1, Annex A.5.17.2 | Flag enumeration keeps its starting values when later goals change flags |
| Part 1 8.17.2.3 | An unsupported flag raises `domain_error(prolog_flag, Flag)` in both modes |
| Part 2 6.2.4.6–8 | Interface reader directives affect module bodies without changing how later interface directives are parsed |
| Part 3 7.13.5, 8.18.1 | Grammar variables are called when execution reaches them; recognizing a conditional leaves variable alternatives unbound |

The shared fixture grew from 96 to **125 cases**: 22 new grammar cases and 7 cases for
exceptions, variable sharing, and flag enumeration. It runs in StrictIso and Modern,
through generated and consulted code, and through calls between them. Strict NativeAOT
runs all 125 cases on both paths, for **250 checks**. Separate tests cover reader errors,
flag defaults, and module declarations.

The larger native fixture also exposed corrupted floating constants on `osx-arm64` with
.NET 10.0.12. Building constants in a separate, non-inlined generated method fixes the
observed failure. The underlying compiler or linker cause remains unknown.

The tables below and the [Parts 2 and 3 ledger](iso-parts2-3-conformance.md) record the
remaining coverage. The final Corrigendum 3 supersedes the draft used during that review.
These results cover the tested programs and platforms.

## Clauses 5 and 6

| Requirement | Covered contract | Evidence |
|---|---|---|
| 5.1 processor preparation | Conforming source is prepared through the same reader and semantic loader in every execution path | R/I/C/CB/BC/A |
| 5.1 processor execution | Prepared goals preserve success, failure, bindings, solution order, errors, and side effects | R/D/I/C/CB/BC/A |
| 5.1 rejection | Invalid source and read terms produce source diagnostics or catchable syntax errors | R/D/I/A |
| 5.1 strict mode | `StrictIso` rejects implementation-specific syntax, directives, flags, options, controls, and reserved internal predicates; unreplaced extension predicate names follow `unknown`, while conforming user definitions remain valid | R/C/CB/BC/A |
| 5.2 conforming text | Standard syntax and documented implementation-defined features are accepted | R/D/I/C/A |
| 5.3 conforming goals | Standard controls and predicates execute under the Part 1 contract | R/D/I/C/CB/BC/A |
| 5.4 documentation | Numeric, text, stream, error, flag, and ordering behavior is documented in the characteristics reference | P |
| 5.5.1 syntax extensions | Extended syntax cannot change the meaning of a Part 1 term in `StrictIso` | R/I/C/A |
| 5.5.2 operator extensions | The ISO operator table and `op/3` restrictions take precedence over extended operators | R/D/I/A |
| 5.5.3 character conversion | Program-owned conversion is gated by the ISO flag and applied before unquoted lexical classification | R/D/I/C/A |
| 5.5.4 type extensions | The Part 1 term order contains only variables, floats, integers, atoms, and compounds | R/D/I/A |
| 5.5.5 directives | Standard directives retain their preparation-time meaning and validation | R/I/C/A |
| 5.5.6 side effects | Stream, flag, database, and process effects occur at the specified execution point | R/D/I/C/A |
| 5.5.7 control extensions | Part 1 controls retain their cut and backtracking semantics; soft cut is rejected as a Part 1 control in strict source | R/D/I/C/A |
| 5.5.8 flag extensions | Both modes enumerate seven valued Part 1 flags and Part 2's `colon_sets_calling_context`. The two integer limits have no value. Modern also enumerates `occurs_check` | R/D/I/A |
| 5.5.9 predicate extensions | User predicates may use arbitrary names, while predefined extensions are excluded by strict mode | R/C/A |
| 5.5.10 evaluable extensions | Only Part 1 evaluable functors are admitted by strict arithmetic evaluation | R/D/I/C/A |
| 5.5.11 reserved atoms | Error, option, mode, and flag atoms keep their standardized meanings; StrictIso rejects user access to reserved `$` implementation predicates | R/D/I/A |
| Cor.3 5.5.12 options | Option names, rightmost precedence, list validation, and unknown-option errors share one contract | R/D/C/A |
| 6.1 notation | Concrete tokens lower to the specified abstract term forms | R/D/I |
| 6.2 Prolog text | Directives, clauses, and ordinary data are distinguished before semantic preparation | R/I/C/A |
| 6.3.1 atomic terms | Atoms, integers, floats, and negative numeric terms have the required abstract forms; in `StrictIso` a quoted `-` or one before layout also forms a negative number, and an operator atom has priority 1201 as an operand | R/D/I/A |
| 6.3.2 variables | Anonymous and named variables have the required identity and occurrence behavior | R/D/I/C/A |
| 6.3.3 functional notation | Compound functors, arguments, empty argument rejection, and arity limits are enforced | R/D/I/A |
| 6.3.4 operator notation | Prefix, infix, postfix, associativity, priority, quoted names, and operator-as-functor cases parse correctly | R/D/I/C/A |
| Cor.2 bar restrictions | `|` may only be an infix operator at priority 1001 or greater; `[]` and `{}` cannot be operators | R/D/I/A |
| 6.3.5 list notation | Proper, partial, and improper lists preserve their `./2` abstract representation | R/D/I/C/A |
| 6.3.6 curly notation | Empty and non-empty curly forms lower to the required atoms and compounds | R/D/I |
| 6.3.7 double-quoted notation | `double_quotes` selects the character-code list, one-char atom list, or atom form | R/D/I/C/A |
| 6.4.1 layout | Spaces, newlines, line comments, bracketed comments, and token boundaries are recognized without changing terms | R/D/I |
| 6.4.2 names | Alphanumeric, graphic, quoted, semicolon, and cut tokens follow the required lexical categories | R/D/I/A |
| 6.4.2.1 quoted characters | The [reader corpus](iso-conformance-tracker.md#reader-corpus) checks doubled delimiters, control letters followed by escaped quotes, and delimited numeric escapes | R/D/I/C/A |
| 6.4.3 variable tokens | Uppercase and underscore starts, anonymous variables, and subsequent alphanumeric characters are distinguished | R/D/I |
| 6.4.4 integer tokens | Decimal, character-code, binary, octal, and hexadecimal forms enforce representation limits | R/D/I/A |
| 6.4.5 float tokens | Decimal point and exponent grammar and finite representation are enforced. [Float input limits](iso-processor-characteristics.md#float-input-limits) follow draft items 73 and 74 | R/D/I/A/P |
| 6.4.6 double-quoted tokens | Delimiters, escapes, continuations, and flag-dependent abstract values are covered | R/D/I/A |
| 6.4.7 back quoted strings | The standard defines back quoted strings without assigning a token or term, so `StrictIso` reports a syntax error; `Modern` reads it as an atom; delimiters, escapes, and continuations are covered | R/D/I/A/P |
| 6.4.8 other tokens | punctuation, end token, and Corrigendum 2 bar-token behavior are covered | R/D/I |
| 6.5 character set | Required characters and the documented Unicode extension classes are recognized explicitly | R/D/I/P |
| 6.6 collating sequence | Character codes and atom ordering use the shared Unicode code-point model in both modes | R/D/I/C/CB/BC/A/P |

## Clause 7 language concepts and semantics

| Requirement | Covered contract | Evidence |
|---|---|---|
| 7.1.1 variables | Variable sets, existential/free-variable discovery, witness order, and sharing are preserved | R/D/I/C/A |
| Cor.2 witness variable list | `term_variables/2` reports distinct variables in first-occurrence traversal order | R/D/I/A |
| 7.1.2 integers and bytes | Bounded integers and byte values enforce their documented ranges | R/D/I/A/P |
| 7.1.3 floats | Finite binary64 values, exceptional arithmetic results, and conversions follow the declared model | R/D/I/A/P |
| 7.1.4 atoms and Booleans | Atom identity, one-character atoms, and `true`/`false` option values are enforced | R/D/I/A |
| 7.1.5 compounds | Functor identity, arity, and recursive term structure are preserved | R/D/I/C/A |
| 7.1.6 related terms | Variants, renamed copies, iterated goals, list prefixes, sorted lists, and predicate indicators are covered | R/D/I/A |
| 7.2 standard order | Variables precede floats, floats precede integers, integers precede atoms, and atoms precede compounds | R/D/I/C/CB/BC/A/P |
| 7.2 variable stability | Variable ordering remains stable during a sorting operation | R/D/I/C/CB/BC/A |
| 7.3 unification | Iterative unification, rollback, aliasing, and ordinary failure follow the Herbrand behavior | R/D/I/C/CB/BC/A |
| 7.3 occurs check | `unify_with_occurs_check/2` rejects only cycle-creating bindings and terminates on existing rational trees | R/D/I/C/CB/BC/A |
| 7.4 undefined source features | Ill-formed and unsupported declarations are rejected without changing earlier program state | R/I/C/A |
| 7.4.2.1 `dynamic/1` | Indicators are validated before clauses and declare logical-update-view procedures | R/I/C/A |
| 7.4.2.2 `multifile/1` | Static and dynamic clauses aggregate across source units with declaration validation | R/I/C/A |
| 7.4.2.3 `discontiguous/1` | Declared scattered clauses retain their order and empty declared procedures exist | R/I/C/A |
| 7.4.2.4 `op/3` directive | Arguments and permission rules match `op/3`; the new table applies at the source position | R/I/C/A |
| 7.4.2.5 `char_conversion/2` directive | Arguments match the builtin and conversion applies at the source position | R/I/C/A |
| 7.4.2.6 `initialization/1` | Goals run after preparation in source order within a unit, with ensured dependencies initialized first | R/I/C/A/P |
| 7.4.2.7 `include/1` | Included text is spliced at the directive with shared lexical state, relative paths, and cycle detection | R/I/C/A/P |
| 7.4.2.8 `ensure_loaded/1` | Canonical source identity gives load-once semantics at the directive position | R/I/C/A/P |
| 7.4.2.9 `set_prolog_flag/2` | Validation matches the builtin and the load-unit value applies to following source | R/I/C/A/P |
| 7.4.3 clauses | Source clauses use the same callable and arity rules as database insertion without static-update rejection | R/I/C/A |
| 7.5 database | Static and dynamic procedures, private procedure protection, generations, and declared-empty procedures are covered | R/D/I/C/CB/BC/A |
| 7.5.4 logical update view | A call sees exactly the clauses visible at its starting generation | R/D/I/C/CB/BC/A |
| 7.6 term/clause conversion | Heads, bodies, controls, callable errors, and predicate indicators convert consistently | R/D/I/A |
| 7.7 goal execution | Initial calls, success, failure, re-execution, clause order, and side effects use explicit machine state | R/D/I/C/CB/BC/A |
| 7.7.7 clause selection | Source order is observable; first-argument indexing does not change solutions | R/I/C/A |
| 7.7.8 backtracking | Choice points restore bindings, environments, streams of solutions, and cut barriers | R/D/I/C/A |
| 7.7.10 user procedures | Facts and rules execute with the specified head unification and body continuation | R/D/I/C/CB/BC/A |
| 7.7.11 undefined procedures | `unknown` selects error, warning-and-failure, or failure consistently across call paths | R/D/I/C/A/P |
| 7.7.12 built-ins | Native and bundled built-ins use the same machine failure, binding, retry, and exception model | R/D/I/C/CB/BC/A |
| 7.8.1 `true/0` | Succeeds once without bindings | R/D/I/C/A |
| 7.8.2 `fail/0` | Fails immediately | R/D/I/C/A |
| 7.8.3 `call/1` | Callable validation, opacity of cut, bindings, and all solutions are preserved | R/D/I/C/A |
| 7.8.4 cut | Commits exactly the enclosing predicate or control barrier | R/D/I/C/A |
| 7.8.5 conjunction | Left-to-right execution and nested backtracking are preserved | R/D/I/C/A |
| 7.8.6 disjunction | Left branch solutions precede right branch solutions | R/D/I/C/A |
| 7.8.7 if-then | Only the first condition solution commits; failure and cut scopes are preserved | R/D/I/C/A |
| 7.8.8 if-then-else | Else runs only when the condition has no solution; condition choice points are committed | R/D/I/C/A |
| 7.8.9 `catch/3` | Goal, catcher, recovery, active-catcher lifetime, unification, and error modes are covered | R/D/I/C/A |
| 7.8.10 `throw/1` | Nonvariable balls unwind to the nearest matching catcher; a variable raises instantiation error | R/D/I/C/A |
| 7.9 expression evaluation | Recursive evaluation, signatures, exceptional values, and non-evaluable terms are covered | R/D/I/C/A |
| 7.10.1 sources, sinks and modes | Host paths support `read`, `write` and `append`. File errors remain catchable. | R/D/I/C/CB/BC/A/P |
| 7.10.2.1 stream terms | Open streams have distinct ground handles. Reopening a file gives a fresh handle. | R/D/I/C/CB/BC/A |
| 7.10.2.2 aliases | An alias names at most one live stream and is released by close | R/D/I/C/CB/BC/A |
| 7.10.2.3 standard streams | Permanent input, output, and error streams are open text streams | R/D/I/A/P |
| 7.10.2.4 current streams | Current input/output default and reset behavior is covered | R/D/I/C/CB/BC/A |
| 7.10.2.5 target streams | Implicit and explicit stream arguments resolve through the same validation path | R/D/I/C/CB/BC/A |
| 7.10.2.6 text streams | Encoding, newline, control-character, and repositioning choices are documented | R/D/I/C/CB/BC/A/P |
| 7.10.2.7 binary streams | Raw byte identity and byte-domain enforcement are covered | R/D/I/C/CB/BC/A/P |
| 7.10.2.8 positions | Opaque positions restore parser lookahead, newline normalization, and raw byte offsets | R/D/I/C/CB/BC/A/P |
| 7.10.2.9 end positions | `not`, `at`, and `past` EOF states and terminating values are covered | R/D/I/C/CB/BC/A |
| 7.10.2.10 flushing | Flushed data is visible to another reader before close. Host flush failures raise a Prolog error. | R/D/I/C/CB/BC/A |
| 7.10.2.11 open options | `type`, `reposition`, `alias`, and `eof_action` validate before opening | R/D/I/C/CB/BC/A |
| 7.10.2.12 close options | `force(false)` preserves errors and `force(true)` performs best-effort cleanup | R/D/I/C/CB/BC/A |
| 7.10.2.13 stream properties | Required properties enumerate from a stable live stream model | R/D/I/C/CB/BC/A |
| 7.10.3 read options | `variables`, `variable_names`, and `singletons` preserve identity and first-occurrence order | R/D/I/C/CB/BC/A |
| 7.10.4 write options | `quoted`, `ignore_ops`, `numbervars`, and Corrigendum 3 `variable_names` use the last option. The first matching name within the chosen list wins. | R/D/I/C/CB/BC/A |
| 7.10.5 term writing | Variables, atoms, numbers, compounds, operators, lists, quoting, and canonical form round-trip | R/D/I/C/CB/BC/A |
| 7.11 integer flags | `bounded`, rounding, and maximum arity expose the documented immutable values; the unbounded integer limits have none | R/D/I/A/P |
| 7.11 mutable flags | Character conversion, debug, double quotes, and unknown validate and take effect as documented | R/D/I/A/P |
| 7.12.1 error effect | Engine-raised errors are catchable `error(Formal, Context)` terms on every execution path | R/D/I/C/CB/BC/A/P |
| 7.12.2 error classes | Instantiation, type, domain, existence, permission, representation, evaluation, resource, syntax, and system errors are distinguished | R/D/I/C/A |
| 7.12 error priority | Predicate-specific validation order is tested when multiple arguments are invalid | R/D/I/A/P |

## Clause 8 predefined predicates

Each row covers the complete subclause contract: logical result, argument modes, bindings,
re-execution and solution order where applicable, errors and their priority, and bootstrapped
variants.

| Subclause | Predicates | Evidence |
|---|---|---|
| 8.2 | `=/2`, `unify_with_occurs_check/2`, `\=/2`, `subsumes_term/2` | R/D/I/C/CB/BC/A |
| 8.3 | `var/1`, `atom/1`, `integer/1`, `float/1`, `atomic/1`, `compound/1`, `nonvar/1`, `number/1`, `callable/1`, `ground/1`, `acyclic_term/1` | R/D/I/C/CB/BC/A |
| 8.4 | `==/2`, `\==/2`, `@</2`, `@=</2`, `@>/2`, `@>=/2`, `compare/3`, `sort/2`, `keysort/2` | R/D/I/C/CB/BC/A |
| 8.5 | `functor/3`, `arg/3`, `=../2`, `copy_term/2`, `term_variables/2` | R/D/I/C/CB/BC/A |
| 8.6 | `is/2` | R/D/I/C/A |
| 8.7 | `=:=/2`, `=\=/2`, `</2`, `=</2`, `>/2`, `>=/2` | R/D/I/C/A |
| 8.8 | `clause/2`, `current_predicate/1` with whole-indicator validation and stable answers on retry (GAP-20, GAP-73) | R/D/I/C/CB/BC/A |
| 8.9 | `asserta/1`, `assertz/1`, `retract/1`, `abolish/1`, `retractall/1`. Clause conversion preserves the argument of `\+/1` for execution (GAP-89) | R/D/I/C/CB/BC/A |
| 8.10 | `findall/3`, `bagof/3`, `setof/3` with instantiation errors for unbound quantified goals (GAP-72) | R/D/I/C/A |
| 8.11.1-4 | `current_input/1`, `current_output/1`, `set_input/1`, `set_output/1` | R/D/I/C/CB/BC/A |
| 8.11.5 | `open/3`, `open/4` | R/D/I/C/CB/BC/A |
| 8.11.6-7 | `close/1,2`, `flush_output/0,1` | R/D/I/C/CB/BC/A |
| 8.11.8-9 | `stream_property/2`, `at_end_of_stream/0,1`, `set_stream_position/2` | R/D/I/C/CB/BC/A |
| 8.12 | `get_char/1,2`, `get_code/1,2`, `peek_char/1,2`, `peek_code/1,2`, `put_char/1,2`, `put_code/1,2`, `nl/0,1` | R/D/I/C/CB/BC/A |
| 8.13 | `get_byte/1,2`, `peek_byte/1,2`, `put_byte/1,2` | R/D/I/C/CB/BC/A |
| 8.14.1 | `read_term/2,3`, `read/1,2` | R/D/I/C/CB/BC/A |
| 8.14.2 | `write_term/2,3`, `write/1,2`, `writeq/1,2`, `write_canonical/1,2` | R/D/I/C/CB/BC/A |
| 8.14.3-4 | `op/3`, `current_op/3` | R/D/I/C/A |
| 8.14.5-6 | `char_conversion/2`, `current_char_conversion/2` | R/D/I/C/CB/BC/A |
| 8.15 | `\+/1`, `once/1`, `repeat/0`, `call/2..8`, `false/0` | R/D/I/C/A |
| 8.16 | `atom_length/2`, `atom_concat/3`, `sub_atom/5`, `atom_chars/2`, `atom_codes/2`, `char_code/2`, `number_chars/2`, `number_codes/2` | R/D/I/C/CB/BC/A |
| 8.17 | `set_prolog_flag/2`, `current_prolog_flag/2`, `halt/0`, `halt/1` | R/D/I/A/P |

Character-code literals follow §6.4.2.1 and §6.4.4 in source input and in numeric
character/code lists: a quote must be doubled or escaped, and an octal escape,
including one beginning with zero, requires a terminating backslash. The issue #7
regressions reject `0''` and `0'\0`, preserve the valid `0'''`, `0'\'`, and `0'\0\`
forms, and check bound and unbound numbers in both modes. Tests cover reader
diagnostics, runtime parsing, generated/consulted calls in both directions, and the
Modern NativeAOT sample.

## Clause 9 evaluable functors

These rows map tests for operand evaluation, result kind, exceptional values, signatures, and errors.
The characteristics reference separates implementation-defined aspects from required behavior:
`/2` on two integers must produce a float (`1/1` evaluates to `1.0`) in both language modes.

| Subclause | Evaluable functors | Evidence |
|---|---|---|
| 9.1 integer arithmetic | unary `+`, unary `-`, `+`, `-`, `*`, `//`, `rem`, `mod`, Corrigendum 2 `div` | R/D/I/C/A/P |
| 9.1 floating and mixed arithmetic | `/`, `float/1`, `float_integer_part/1`, `float_fractional_part/1`, `floor/1`, `truncate/1`, `round/1`, `ceiling/1` | R/D/I/C/A/P |
| 9.3.1 | `**/2` | R/D/I/C/A |
| 9.3.2-7 | `sin/1`, `cos/1`, `atan/1`, `exp/1`, `log/1`, `sqrt/1` | R/D/I/C/A |
| Cor.2 9.3.8-10 | `max/2`, `min/2`, `^/2` | R/D/I/C/A |
| Cor.2 9.3.11-15 | `asin/1`, `acos/1`, `atan2/2`, `tan/1`, `pi/0` | R/D/I/C/A |
| 9.4 | `>>/2`, `<</2`, `/\\/2`, `\\//2`, `\\/1`, Corrigendum 2 `xor/2` | R/D/I/C/A/P |

## Corrigenda reconciliation

| Publication | Normative changes covered | Evidence |
|---|---|---|
| Corrigendum 1 | Double-quoted term grammar; control and arithmetic error corrections; clause, database, stream, term-input, operator-enumeration, atomic-conversion, and arithmetic-example corrections | R/D/I/A |
| Corrigendum 2 | Bar/operator restrictions; witness-variable and list-prefix definitions; `catch/3` and evaluation-error corrections; new term, type, comparison, sorting, variable, database, meta-call, atomic-conversion, and arithmetic features | R/D/I/C/A |
| Corrigendum 3 | Iterated goals (GAP-72), option validation, `variable_names/1` output naming, write-option behavior, error types and corrected power examples | R/D/I/C/A |

## Continuing gate

Part 1 compatibility needs continuing evidence. A release must report the results and limitations of
the following gates, including skips and coverage omissions:

1. The 604 repository cases in each mode with `double_quotes=codes`.
2. Matching consulted bytecode and direct IL reports for the 762 executable cases, with one audit-only declaration, failures, unsupported cases and skipped paths recorded separately.
3. The generated three-path matrix: 762 cases per path, or 2,286 checks.
4. The generated NativeAOT matrix, standalone consulted NativeAOT executable-subset gate, and focused NativeAOT tests for every release RID; the audit-only declaration remains separate from executed passes.
5. The focused parser, compiler, runtime, stream, database, arithmetic, flag, and strict-mode tests.
6. The 125-case strict review fixture, including its generated, cross-path, and NativeAOT checks.

Any new implementation-defined behavior must be added to the implementation characteristics reference and
covered by an executable test before release.
