# Linting reference {#source-linting}

`dotnet prolog lint` analyzes Prolog source without consulting it or executing directives. It uses
the same reader, operator table, language modes, source spans, and diagnostic format as the compiler.
For a procedure, see [lint source locally and in CI](how-to/lint-source.md).

## Invocation and options

[Install the CLI](index.md#run-a-single-file) before using `dotnet prolog lint`.

```text
dotnet prolog lint [options] <file.pl> [more.pl ...]
dotnet prolog lint --mapping FILE [--mapping FILE ...]
```

| Option | Contract |
|---|---|
| `--warnings-as-errors` | Return `1` if warnings are reported; warnings are advisory by default |
| `--profile semantic` | Default profile: source-local and whole-program semantic checks |
| `--profile covington` | Add automatically checkable Covington layout guidelines 2.1–2.7 |
| `--enable-rule DPL3037` | Enable the opt-in non-steadfast clause heuristic; repeatable |
| `--enable-rule DPL3038` | Enable the opt-in non-tail-recursion heuristic; repeatable |
| `--enable-rule DPL3039` | Enable the opt-in multifile-cut heuristic; repeatable |
| `--enable-rule DPL3040` | Enable the opt-in repeat-loop heuristic; repeatable |
| `--enable-rule DPL3041` | Enable the opt-in final-cut heuristic; repeatable |
| `--enable-rule DPL3042` | Enable the opt-in catch-all heuristic; repeatable |
| `--enable-rule DPL3043` | Enable the opt-in missing-else heuristic; repeatable |
| `--enable-rule DPL3044` | Enable the opt-in predicate naming heuristic; repeatable |
| `--enable-rule DPL3045` | Enable the opt-in excessive-arity heuristic; repeatable |
| `--enable-rule DPL3046` | Enable the opt-in excessive-subgoal-count heuristic; repeatable |
| `--enable-rule DPL3048` | Enable the opt-in local-import shadowing heuristic; repeatable |
| `--enable-rule DPL3049` | Enable the opt-in predefined-identity collision heuristic; repeatable |
| `--enable-rule DPL3052` | Accepted for compatibility; leading-fact contract output checking already runs by default |
| `--enable-rule DPL3053` | Accepted for compatibility; reachable later-fact contract output checking already runs by default |
| `--enable-rule DPL3054` | Accepted for compatibility; reachable ground-guarded rule contract output checking already runs by default |
| `--enable-rule DPL3055` | Warn about numeric goals and numeric closures in explicit calls |
| `--enable-rule DPL3056` | Accepted for compatibility. CLR import input checking already runs by default |
| `--enable-rule DPL3057` | Accepted explicitly. CLR import arity checking runs by default |
| `--include-root DIR` | Set the directory that must contain the named sources and any files read by `include/1`. |
| `--contract FILE` | Pair a `.dpli` contract with exactly one named `.pl` base name; repeatable |
| `--mapping FILE` | Supply a shared `.dplmap` file to all named contracts. Repeat this option for multiple files. |
| `--mode modern` or `--mode strict-iso` | Seed the reader's language mode; default `modern` |
| `--flag name=value` | Override a curated initial flag; repeatable |
| `--indent-size N` | Positive indentation unit; Covington default `4` |
| `--max-line-length N` | Positive line limit; Covington default `80` |
| `--max-clause-lines N` | Positive clause limit; Covington default `24` |
| `--max-predicate-arity N` | Positive source-arity limit used by `DPL3045`; default `4`, last value wins, inert without the rule |
| `--max-clause-subgoals N` | Positive direct-subgoal limit used by `DPL3046`; default `8`, last value wins, inert without the rule |

Profile names are case-insensitive. Options may appear in any order. Language settings are defined
in the [language reference](language-guide.md#language-modes). Strict-mode linting seeds the reader;
it does not replace compiling or running a project to enforce the strict language surface.

## Exit codes

| Code | Meaning |
|---:|---|
| `0` | Every named file was read; warnings may have been reported |
| `1` | Warnings were found with `--warnings-as-errors` |
| `64` | The command line is invalid |
| `65` | A file is missing or unreadable, or the reader reported an error |

## Semantic diagnostics

These rules run in every profile:

| Diagnostic | Meaning |
|---|---|
| `DPL3001` | An ordinary named variable occurs once in its clause |
| `DPL3002` | An underscore-prefixed singleton marker occurs more than once in its clause |
| `DPL3011` | Double-quoted text is passed to a conversion that needs a different list kind |
| `DPL3012` | Double-quoted text read as characters is parsed by a grammar that compares character codes |
| `DPL3013` | A literal format string, argument count, or argument type is invalid |
| `DPL3014` | A literal predicate option or option value is invalid |
| `DPL3015` | An arithmetic expression contains a statically invalid function or operand |
| `DPL3016` | A call has no matching built-in or file-local predicate signature |
| `DPL3017` | A goal succeeds without changing bindings or producing another observable effect |
| `DPL3018` | A goal always fails when execution reaches it |
| `DPL3019` | An existentially qualified variable does not occur in its goal |
| `DPL3020` | An all-solutions template and goal share no named variables |
| `DPL3021` | A variable occurs only once inside a `bagof/3` or `setof/3` goal |
| `DPL3022` | A `findall/3` call is followed directly by failure |
| `DPL3023` | Clauses of one predicate are separated without a `discontiguous/1` declaration |
| `DPL3024` | A clause or grammar rule duplicates an earlier one up to variable renaming |
| `DPL3025` | A predicate declaration is duplicated |
| `DPL3026` | A clause or grammar rule starts with a variant of its own head |
| `DPL3027` | A `discontiguous/1` or `meta_predicate/1` declaration has no file-local definition |
| `DPL3028` | A variable occurs once in every alternative branch and nowhere outside them |
| `DPL3029` | A statically resolved predicate or nonterminal call has no definition in the supplied program |
| `DPL3030` | An exported or declared predicate has no definition in the supplied program |
| `DPL3031` | A predicate is called as a nonterminal, or a nonterminal as a predicate |
| `DPL3032` | An include cannot be read, forms a cycle, or exceeds the expansion limit |
| `DPL3033` | No supplied clause head matches a statically resolved ground call |
| `DPL3034` | No recognized entry point reaches an ordinary predicate through static calls |
| `DPL3035` | An imported predicate or nonterminal has no static reference in its importing module |
| `DPL3036` | No recognized entry point reaches a grammar nonterminal through static calls |
| `DPL3037` | Opt-in: distinct head arguments share variables and the clause contains a same-scope cut |
| `DPL3038` | Opt-in: a direct self-call is outside a compiler tail position |
| `DPL3039` | Opt-in: a same-scope cut occurs in a clause declared multifile |
| `DPL3040` | Opt-in: a direct `repeat/0` goal occurs without a same-scope cut |
| `DPL3041` | Opt-in: a same-scope cut is final in the last supplied static clause |
| `DPL3042` | Opt-in: a direct `catch/3` goal has a variable catcher |
| `DPL3043` | Opt-in: a direct hard or soft conditional has no explicit else branch |
| `DPL3044` | Opt-in: a user-defined predicate or nonterminal name is outside lower `snake_case` |
| `DPL3045` | Opt-in: a user-defined predicate or nonterminal exceeds the configured source-arity limit |
| `DPL3046` | Opt-in: a rule exceeds the configured direct-subgoal limit |
| `DPL3047` | A later import supplies a different definition for an already imported name and arity |
| `DPL3048` | Opt-in: a local procedure shadows an import of the same lowered identity |
| `DPL3049` | Opt-in: a local procedure shares a native or bundled-library predicate identity |
| `DPL3050` | Meta-predicate declarations for one module and predicate have conflicting argument modes |
| `DPL3051` | A selective import requests an identity its statically known source module does not export |
| `DPL3052` | A leading static fact has a ground output incompatible with its `.dpli` declaration |
| `DPL3053` | A reachable later static fact has a ground output incompatible with its `.dpli` declaration |
| `DPL3054` | A reachable ground-guarded rule has a ground output incompatible with its `.dpli` declaration |
| `DPL3055` | A numeric literal is used as a goal or as the closure of a predefined call (opt-in) |
| `DPL3056` | An input to a resolved CLR import cannot be converted to its declared type |
| `DPL3057` | An unresolved goal has the same name as a visible CLR import with a different argument count |

An underscore-prefixed name marks an intentionally unused variable:

```prolog
head(_Ignored) :-
    true.
```

The anonymous variable `_` is always exempt because every occurrence denotes a fresh variable.
`DPL3028` additionally recognizes semantic singletons. In `(first(X) ; second(X))`, `X` occurs twice
syntactically but communicates no binding between alternatives. Variables used outside the branches,
variables repeated within one branch, and variables occurring in an if-then-else condition are not
reported by this rule.

### Literal calls and predetermined goals

`DPL3013` checks literal `format/1,2,3` strings and proper argument lists, including `~*`, `~W`, and
`~@` argument consumption. It skips dynamic format strings and argument lists. `DPL3014` checks
literal options for `open/4`, `close/2`, `read_term/2,3`, and `write_term/2,3`, including options
nested in `~W`. `DPL3015` checks arithmetic used by `is/2` and arithmetic comparisons for unknown
functions, non-evaluable operands, and literal zero divisors.

Literal and all-solutions checks skip calls that resolve to user definitions.
For example, a replacement for `write_term/2` can accept an atom as its second
argument without triggering `DPL3014`. Lint still visits arguments declared as goals.

`DPL3016` is the file-local form of possible arity analysis used by the reusable single-file API.
The command-line whole-program path suppresses it in favor of `DPL3029` when it can resolve calls.

`DPL3017` reports goals such as `X = X` or `atom(foo)` that succeed without a useful effect.
`DPL3018` reports statically predetermined failures such as `a = b`, two fresh variables compared by
`==/2`, or `atom(42)`. Goal-shaped terms nested in ordinary data are not treated as executable goals.

### All-solutions predicates

`DPL3019` checks leading `^/2` existential quantifiers in `bagof/3` and `setof/3`.
`DPL3020` checks that template and goal share a
variable, and `DPL3021` reports goal-local singletons that also occur elsewhere in the clause so the
finding does not duplicate the ordinary singleton warning. `DPL3022` recognizes a `findall/3` call
whose collected result is discarded by immediate failure; a clearer failure-driven loop may be more
appropriate when collection was not intended.

### Clauses and declarations

`DPL3023` checks clause grouping and honors `discontiguous/1`. `DPL3024` compares clauses and grammar
rules up to variable renaming, while `DPL3025` compares declarations exactly; different
`meta_predicate/1` templates are not exact duplicates. `DPL3026` is limited to a leftmost goal that is
a variant of the head, not every recursive call. `DPL3027` applies only to `discontiguous/1` and
`meta_predicate/1`; a dynamic predicate may intentionally start with no clauses.

### Whole-program call analysis

Every named file joins one analysis unit. Modern `module/2` exports and `use_module/1,2` imports
resolve among those files; ISO `module/1`, `export/1`, `import/1,2`, and `reexport/1,2` declarations
are also modeled. Local definitions take priority over imports, visible `user` predicates, and
built-ins. Explicit `Module:Goal` calls resolve only when the module is known.

Lint follows ISO `metapredicate/1` exports through reexports, including when a client
file comes first. The one-argument forms `import/1` and `reexport/1` accept a module
atom, a list or a comma sequence. For example, `import([a, b])` processes `a` before
`b` and points a conflict with `a` at the atom `b`.

If a missing module could replace a built-in, lint skips checks that depend on that
built-in's argument modes or options. For example, if a bridge reexports only
`once/1` from an unavailable source, a client importing the bridge can still get a
warning for `call(missing)`. Lint leaves the argument of `once(data)` alone.

`include/1` expands relative to the including file with a depth limit and cycle detection. Included
clauses retain their physical file names and source spans. `DPL3032` reports an unreadable include,
a cycle, or an exceeded limit. Layout checks apply to explicitly named source text; semantic checks
also cover expanded clauses.

Predicate identity includes module, name, and arity. DCG nonterminals additionally retain their
`Name//Arity` identity and the two added predicate arguments. Built-in and declared meta-predicate
templates guide goal traversal and closure arity. Variable goals, runtime-constructed calls,
unavailable imports, unknown modules, and dynamic declarations remain unknown rather than producing
`DPL3029`. `DPL3030` covers exports and declarations without definitions, while `DPL3031` covers
ordinary-predicate/nonterminal confusion.

For `call/1`, lint checks a statically visible target. For example, `call(missing)`
reports `missing/0` when it is undefined. The first argument of predefined `phrase/2,3` is a
grammar body. In `phrase(([a], token, {check}), Input)` the calls are `token//0`
and `check/0`. The list contains terminals. Empty braces `{}` still name a
nonterminal, unlike the braced goal `{check}`.

The call graph resolves `phrase//1` and `call//1` with the two list arguments
added by the grammar translator. A replacement for `phrase/3` or `call/3`
uses its own meta-predicate declaration. A grammar definition at that arity
counts as a nonterminal reference for reachability and unused-import checks.

The call graph, reachability and unused-import checks follow ordinary `^/2` calls
to their local or imported definition. For example, if a module defines
`'^'(tag, payload).`, then `findall(ok, tag^payload, Xs)` references `^/2` and
passes `payload` as data. StrictIso follows the argument modes of a declared
`metapredicate/1` and skips the templates of unavailable Modern predicates. In `bagof(ok, tag^payload, Xs)`, the predefined collector
consumes the leading qualifier and calls `payload/0`. The same rule applies to
`setof/3` and Modern's `aggregate/3,4`. A caret inside a conjunction such as
`(true, tag^payload)` remains an ordinary call.

`DPL3033` checks direct ground calls against every supplied clause head of the resolved static
predicate. Atoms, numbers, concrete strings, compounds, and lists are compared without running any
code. Head variables may match ground arguments, and repeated named variables must bind consistently.
Dynamic and multifile predicates, variable-containing calls, reader-dependent double-quoted terms,
built-ins, meta-closures, and unknown resolutions are skipped. A matching rule head counts even when
its body would fail or throw, because bodies are never evaluated.

### Advisory reachability

`DPL3034` reports an ordinary predicate when no recognized entry point reaches it through static
calls. It emits at most one warning per `module:name/arity`, at the first supplied clause head.
Exports, predicates outside named modules, initialization goals, zero-arity `test_*` predicates, and
dynamic or multifile predicates are entry roots. Reachability follows resolved imports, control
constructs, module-qualified calls, DCGs, `phrase/2,3`, and declared meta-predicate closures.
Recursive and mutually recursive predicates are reported when no root reaches their cycle.

The `DPL3034` finding says that a predicate may be unreferenced; it is not proof that deleting it is
safe. Unused imports are outside this rule.

`DPL3036` applies the same analysis to grammar nonterminals. It emits at most one warning per
`module:Name//Arity`, at the first grammar-rule head. Exported, non-module, dynamic, and multifile
nonterminals are roots. Grammar bodies, `phrase/2,3`, and DCG `call/1` contribute edges. Test
discovery does not root a nonterminal. Reachability uses the lowered predicate identity with two
added arguments, so a resolved call reaches that identity even when `DPL3031` also reports
source-kind confusion. When ordinary clauses and grammar rules share one lowered identity, the
nonterminal finding is suppressed and only the ordinary definitions remain eligible for `DPL3034`.

Reachability requires a complete static call graph. Unresolved includes or imports, unknown calls or
modules, variable goals, unsupported meta-closures, module-qualified clause heads, runtime database
mutation or source loading, conditional compilation, source expansion, and unavailable source suppress
`DPL3034` and `DPL3036` for the entire analysis unit. Other diagnostics still run. As with every lint rule, no clause,
directive, initialization goal, or expansion is executed.

### Possibly unused imports

`DPL3035` reports imported predicates and nonterminals without statically resolved references in
their importing module. Selective `use_module/2` and `import/2` declarations produce one finding per
unused indicator, located at that indicator. Whole-module `use_module/1` and `import/1` declarations
produce one finding at the source or module argument only when none of their bindings is used; the
rule does not enumerate the remaining unused bindings when another binding is referenced. Empty
selective lists and all `reexport/1,2` declarations are excluded.

References can occur in any supplied clause or initialization goal, including code that `DPL3034`
reports as unreachable. Direct calls, DCGs, `phrase/2,3`, and declared meta-closures count when they
resolve through the import. Calls resolved locally, to another module, to `user`, or to a built-in
do not count. Explicitly qualified calls and usage by other modules do not count for the import
site. Predicate/nonterminal mismatches do not count as usage.

An import whose supplied source has operator, character-conversion, flag, initialization, or other
executable effects is excluded, including effects propagated through nested imports. The same
whole-unit incomplete-analysis conditions as reachability suppress `DPL3035` without suppressing
other diagnostics. A finding is an advisory hint, not proof that removing the import preserves
behavior.

### Conflicting imports

`DPL3047` runs in the default semantic profile. It reports a later import when the same
lowered name and arity would refer to two different defining modules. The message
identifies the importer, earlier and later source modules, and rejected identity, and states that the
later binding is not resolved. No call to the rejected binding is required.

Selective `use_module/2`, `import/2`, and `reexport/2` findings occur at the rejected indicator.
Whole-module findings occur at the module or file argument, one per conflicting export. Source order
within a module determines the earlier accepted binding. Successful reexports participate in the same
model; rejected reexport bindings produce findings and are not exported.

Repeated imports from the same source module are idempotent. Paths through several reexports
also agree when they reach one procedure. An unqualified reference to that procedure counts
as usage of each equivalent import for `DPL3035`. Local definitions override imports and
`user` fallback is not another import source, so neither produces this conflict. Dynamic and multifile
declarations do not merge definitions from different modules. A DCG nonterminal uses its
lowered arity for the same comparison.

Unknown modules, unresolved file imports, unknown exports, and selective bindings not exported by
their source remain unknown and produce no `DPL3047`; they do not suppress independently resolved
conflicts. Existing first-accepted-binding behavior and unused-import suppression remain unchanged.
No source is executed, and imports are never reordered or rewritten.

### Missing exports

`DPL3051` runs in the default semantic profile. It reports a selective `use_module/2`, `import/2`, or
`reexport/2` binding whose lowered `name/arity` identity is absent from the exports of its resolved,
statically known source module. The message identifies the importer, source module, and requested
identity, and states that the binding is not exported and is not resolved. No call is required.

Each finding is located at the first missing selective indicator and deduplicated by importing module,
source module, and lowered identity. Different identities and source modules remain separate. DCG
requests preserve `Name//Arity` notation while their comparison identity includes the two added
arguments. An ordinary export with the same lowered identity is not missing; predicate/nonterminal
confusion remains `DPL3031`. Whole `use_module/1`, `import/1`, and `reexport/1` forms enumerate known
exports and therefore produce no missing-selective-binding findings.

Unknown modules, unresolved file imports, malformed selective items, and malformed or incomplete
export surfaces do not prove absence and produce no corresponding `DPL3051`. They do not suppress
independently resolved missing bindings. Dynamic or multifile definitions alone do not imply export,
while explicitly exported dynamic and multifile declarations are eligible normally. A definitively
missing reexport is reported and not exported; a downstream selective import can independently report
the same absent identity. Unresolved or malformed reexports instead make the affected downstream
surface incomplete.

Missing bindings do not also produce `DPL3047` or `DPL3048`, because no import was accepted to
conflict with another import or local definition. Existing import resolution and unknown-call handling
remain unchanged. The rule runs only in whole-program analysis; the reusable single-file entry point
does not invent source-module export knowledge. No source is executed, consulted, or rewritten.

### Opt-in local import shadowing

`DPL3048` is disabled by default in every profile because local specialization of an imported binding
is often intentional. Enable it with `--enable-rule DPL3048`; duplicate options do not duplicate
findings. Compiler API callers can select the same rule through `PrologLintOptions.EnabledRules`.

The rule reports a resolved import that attempts to introduce an identity already defined or declared
in the importing module. The message names the local procedure, importing and imported source modules,
and states that the imported binding is not resolved. Static, dynamic, and multifile local procedures
are eligible regardless of whether they occur before or after the import. No call is required.

Each finding is located at the first supplied local clause's predicate or nonterminal name token. If
there is no clause, the first eligible dynamic or multifile declaration indicator is used. Included
clauses and declarations retain their physical source ownership. One finding is emitted per imported
source module and lowered identity; repeated directives from that source do not duplicate it, while
different sources remain separate. Ordinary predicates and DCG nonterminals sharing a lowered
identity shadow one another. Selective `//` imports retain their source nonterminal form, and whole
imports use the hidden export's known kind.

Selective and whole `use_module`, `import`, and `reexport` directives are covered, including rejected
reexports. Unknown modules, unresolved file imports, unknown exports, and unexported selective
bindings produce no `DPL3048` and do not suppress independent findings. `user` fallback, built-ins,
and explicitly qualified calls are outside the rule. Local rejection does not also produce `DPL3047`.
No source is executed, and imports and local definitions are never removed, renamed, or reordered.

### Opt-in predefined identity collisions

`DPL3049` is disabled by default in every profile because intentional replacement of a bundled
library predicate can be valid. Enable it with `--enable-rule DPL3049`; duplicate options do not
duplicate findings. Compiler API callers can select the same rule through
`PrologLintOptions.EnabledRules` in either the single-file or whole-program entry point.

The rule reports a locally supplied static, dynamic, or multifile procedure whose lowered identity
matches an entry in the predefined catalog derived from native registrations and bundled Prolog
library source. It emits one finding per module and identity, regardless of clause or call count.
Different arities do not collide. Ordinary predicates and DCG nonterminals use the two-argument DCG
adjustment, and the message includes both the local source-form indicator and predefined lowered
predicate identity.

Findings occur at the first local clause name, or at the first eligible declaration indicator when no
clause exists. Included definitions retain physical source ownership, and ordinary and grammar
definitions sharing a lowered identity produce one finding. Named modules and `user` are covered.
Imports and reexports do not repeat a source definition's finding in each importing module. Export,
discontiguous, and meta-predicate declarations without definitions are excluded, and unresolved calls
or imports do not suppress the rule.

The warning reports an identity collision, not a guarantee that the local definition takes priority.
Native redefinitions can be ignored, and module or grammar redefinitions can be rejected under
existing language rules. Both language modes use the same implementation-defined catalog; the warning
does not classify a name as an ISO built-in or change compiler validation, execution, or the recorded
compatibility gaps. No source is executed, resolved differently, renamed, or removed.

### Inconsistent meta-predicate declarations

`DPL3050` runs in every profile in both language modes. It compares supplied declarations for one
module and `name/arity` and reports the first later declaration whose normalized argument modes differ
from the first. Distinct modules and arities have independent declaration histories. One finding per
identity is located at the first differing later template, and the message identifies the earlier and
later templates without claiming that either is selected.

Modern `meta_predicate/1` and ISO `metapredicate/1` are covered across named files and includes.
Comparison uses argument meaning rather than source spelling. Ordinary Modern argument markers are
equivalent to one another. Goal-zero, positive closure counts, and module-sensitive arguments remain
distinct; Modern `:` is not folded into `0`, and ISO `:` and `*` remain distinct. Malformed templates
remain reader or compiler concerns rather than consistency findings.

Declarations are compared only within their owning module. Imports and reexports do not merge
histories, and a single local declaration differing from an imported or predefined template is outside
this rule. Exact duplicates remain `DPL3025`. Dynamic or multifile procedures and unrelated unresolved
calls do not suppress explicit conflicts. Whole-program analysis suppresses duplicate file-local
copies, retains physical source ownership, and never executes or rewrites declarations.

### Contract output compatibility

`DPL3052` runs in every profile. Supply each `.dpli` explicitly using repeatable `--contract FILE`.
The `--enable-rule DPL3052` option remains accepted for compatibility and does not duplicate findings.
A contract must have the same base name as exactly one named `.pl` source; missing or ambiguous
pairing returns `64`, while contract reader diagnostics retain their `DPL2xxx` identities and return
`65`. There is no ambient sibling discovery. SDK façade generation runs the same analyzer and reports
findings as positioned MSBuild warnings.

The rule examines only the first supplied static clause for a contract export. It must be an ordinary
fact with no earlier ordinary or grammar clause of the same identity. Every declared input must be a
ground term compatible with the value constructed by its typed façade input. A finding is emitted for
each fully ground output that the runtime marshaller definitely cannot convert to its declared type.
The warning is located at that output and names the module-qualified predicate, output name, expected
type, actual runtime shape, and contract file.

Output compatibility follows the runtime marshaller. The `atom` type accepts only atoms and Modern
`string` accepts only string terms. The `integer` type accepts signed 64-bit integers,
`float` accepts every numeric representation, `term` accepts every ground
term, and `list(T)` requires a proper list with recursively compatible elements. Input compatibility
follows façade construction instead, so input `float` requires a float and does not inherit the output
numeric coercions. Source integers are classified after fixnum widening.

The contract reader resolves `record(Name)` from local `clr_record/4` declarations
and [shared mapping files](dotnet-integration.md#share-record-mappings-across-modules)
supplied with `--mapping`. It checks declarations even when unused. Lint reads only
the mapping files supplied on the command line. Supply them alone to check the shared
set, or together with `--contract` and the matching sources to check all uses.
Duplicate or malformed declarations produce `DPL2020`. Unknown names, cycles and
expansion limit errors produce `DPL2021`. A shared file containing other directives
or facts, or a shared file used in StrictIso, produces `DPL2022`.

For Modern record exports, the linter checks the compound name, arity and every field.
An `int32` field must fit its signed range, a `boolean` field requires `true` or `false`,
and both arrays and read-only lists require proper lists. The SDK build checks the
referenced CLR class, properties and constructor.

Later facts, leading rules, variable or partially ground inputs and outputs, open lists,
reader-dependent quoted text, incompatible inputs, mixed predicate/nonterminal definitions,
imported-only definitions, dynamic or multifile targets, ambiguous export modules, and effectful
modules are not established and remain silent. A consistent leading output says nothing about later
clauses, determinism, or whole-predicate correctness. Both language modes use the same rules, included
facts retain physical spans, and no source is consulted, executed, or rewritten.

### Later-fact contract output compatibility

`DPL3053` runs in every profile and during SDK façade generation. The `--enable-rule DPL3053` option
remains accepted for compatibility and does not duplicate findings. CLI analysis uses the same explicit
`--contract FILE` pairing as `DPL3052`. The rule analyzes only the second and subsequent clauses of a
fully ground, reader-independent static fact table, leaving first-fact analysis to `DPL3052` without
duplicating findings.

Every argument in the table must be ground and every declared input must be compatible with façade
construction. For `det` and `semidet`, a later candidate is reachable only when no earlier input head
unifies with its invocation. For `multi` and `nondet`, complete enumeration reaches every unifiable
later fact. Ground input comparison uses ordinary Prolog term unification, not arithmetic equality.
Findings use the same marshaller compatibility and exact output spans as `DPL3052`.

Rules, cuts, mixed grammar definitions, variables, open or reader-dependent terms, incompatible inputs,
dynamic or multifile targets, imported-only or ambiguous definitions, and effectful modules reject the
whole table and remain silent. Included facts retain physical locations, both language modes use the
same rules, and no source is executed. Silence does not prove whole-predicate correctness.

### Ground-guarded rule contract output compatibility

`DPL3054` runs in every profile and during SDK façade generation. The `--enable-rule DPL3054` option
and explicit inclusion in `PrologLintOptions.EnabledRules` remain accepted for compatibility and do
not duplicate findings. CLI analysis uses the same explicit `--contract FILE` pairing as the fact rules.

The rule analyzes ordinary rule heads in complete static tables where every head argument is ground
and reader-independent and every declared input is compatible with façade construction. Every rule
body must be `true/0` or a conjunction of ground `=/2` goals. Ground operands are compared using
ordinary runtime unification with fresh call state for each comparison. A failing body makes its rule
unreachable; no source goal is executed.

For `det` and `semidet`, a succeeding candidate is reachable only when no earlier clause has both a
runtime-unifiable input head and a succeeding body. For `multi` and `nondet`, complete enumeration
reaches every succeeding candidate. Findings use the existing marshaller compatibility and exact
rule-head output spans.

Variables, arbitrary calls, cuts, disjunction, negation, conditionals, all-solutions goals, arithmetic,
reader-dependent terms, incompatible inputs, grammar definitions, dynamic or multifile targets,
imported-only or ambiguous definitions, and effectful modules reject the whole table. Facts remain
covered by `DPL3052` and `DPL3053`, while `DPL3054` reports only rule heads. Included rules retain
physical locations and both language modes use the same rules. Silence does not prove whole-predicate
correctness, general mode correctness, or determinism.

### CLR import input compatibility

Both lint profiles, SDK façade generation and the language server report `DPL3056`
when a call supplies an incompatible input to a resolved `clr_import/4`. For example,
the third input to `calculate_price/4` in MultilingualShop requires `int32`.
In `calculate_price(Item, Quantity, 2147483648, Quote)`, the value exceeds the
signed 32-bit limit. The warning points to the number. A percentage such as `10`
fits the declared type.

The check covers signed integer ranges, finite floats, the atoms `true` and `false`,
atoms, strings, proper lists, arrays and mapped records. It respects `double_quotes`
and reports the first offending subterm in each input. Variables, open tails and the
final result argument remain unchecked. A goal can receive a warning even when the
program catches the conversion error or never reaches the call.

Pass the relevant sources, paired `--contract FILE` options and any shared
`--mapping FILE` options together. Imports have project scope. Duplicate declarations,
shadowed goals and ambiguous include contexts suppress the affected warning.
Explicitly enabling `DPL3056` does not duplicate findings. API callers can pass
all validated imports to `PrologContractLinter.AnalyzeImports` in one call.

### CLR import argument count

Both CLI profiles, SDK façade generation and the editor report `DPL3057` when a
complete ordinary goal has the wrong number of arguments for a visible CLR import.
For example, if the contract declares `units/2` with `[in(atom), out(integer)]`,
`units(book)` omits the result. Write `units(book, N)` to capture it or
`units(book, _)` to discard it. An imported method with no inputs still needs
one result argument.

The warning points to the predicate name. It lists up to four visible signatures
in ascending arity order. Signatures with more than eight inputs show the first
eight and the final output. The type labels describe the contract. Supply Prolog
values or variables in the actual call.

A valid local, imported Prolog or builtin call takes precedence. The check skips
ambiguous declarations, implicit DCG arguments and closures with extra arguments.
For a shared include, the suggested import must be visible in every context.
The CLI and editor replace `DPL3029` only for the affected goal. Exact matches
still receive the ordinary input checks.

### Opt-in numeric goals

`DPL3055` is off in both profiles. Enable it with `--enable-rule DPL3055` or add
`LintDiagnosticIds.NumericGoal` to `PrologLintOptions.EnabledRules` for `AnalyzeSource` or
`AnalyzeProgram`. Each warning points to the number in its original file, even when that
file is both included and named on the command line.

The rule checks ordinary rule bodies and braced goals in grammar rules. It follows
conjunctions, alternatives, conditions, both branches of a conditional, and negation.
It recognizes integers of any size, floats, and rational literals when the reader accepts them.

For an unqualified, predefined `call/1`, lint follows the goal through nested calls
and control constructs. For `call/2` through `call/8` and grammar `call//1`, it checks
only whether the first argument is itself a number. These forms append arguments to
the target, so lint leaves compound closures and extra arguments alone.

In both modes, lint reads the first argument of predefined `phrase/2` and
`phrase/3` as a grammar body. It follows grammar control constructs and checks
ordinary goals inside braces. It skips terminal lists, the input and remainder,
and arguments of ordinary nonterminals. Grammar `phrase//1` uses the same check
after accounting for its two list arguments.

Modern applies the same closure check to `maplist/2` through `maplist/8`,
`foldl/4` through `foldl/6`, `include/3`, `exclude/3`, `partition/4`, `predsort/3`,
`map_assoc/2` and `map_assoc/3`. Only a numeric literal in the first argument
triggers a warning. Lists, association trees and accumulators are data.
Lint checks the closure even when the collection is empty or `predsort/3`
has just one element to sort.

Both modes check the goal in `once(Goal)` and the protected and recovery goals in
`catch(Goal, Catcher, Recovery)`. The catcher is a pattern, even when it looks like a
goal. Modern also checks both arguments of `call_cleanup/2` and all three arguments
of `setup_call_cleanup/3`. StrictIso skips those calls because it has no predefined
cleanup predicates.

Modern checks the goal in `ignore(Goal)`, `not(Goal)` and
`with_output_to(Destination, Goal)`. The destination is data, even when it
looks like a call. Both modes follow `\+ Goal` independently of any local
definition of `not/1`.

Modern checks only the second argument of `freeze(Term, Goal)`. Lint follows
`Goal` whether it runs immediately or waits for a binding. It skips both
arguments of `frozen/2`, which reports suspended goals as data.

In both modes, lint checks the second argument of predefined `findall/3`, `bagof/3`
and `setof/3`. Modern also checks `findall/4`. Only this argument supplies the
generator goal. In `bagof/3` and `setof/3`, lint follows leading existential
qualifiers such as `X^Y^Goal` to reach `Goal`. It ignores the terms to the left of
each `^`, the template, the result and any list tail.

Modern checks the generator in `aggregate/3` and `aggregate_all/3` (second argument)
and in `aggregate/4` and `aggregate_all/4` (third argument). The template,
discriminator and result are data. Like `bagof/3`, both forms of `aggregate` strip
leading existential qualifiers.

In Modern, the predefined predicate `^/2` calls its right operand. Lint follows
that goal in ordinary calls, including the generators of `findall` and
`aggregate_all`. StrictIso has no predefined `^/2` predicate. In both modes,
lint skips arithmetic powers and treats leading existential qualifiers in
grouped collectors independently of any local definition of `^/2`.

Modern also checks both goals in `forall(Condition, Action)` and the first
argument of `call_nth(Goal, Index)` and `countall(Goal, Count)`. The index and
count are data. Lint checks the action even if the condition always fails.

The CLI uses `--mode`. In the compiler API, `PrologLintSourceLoader` records the mode
of each source for `AnalyzeProgram`. When passing parsed clauses to `AnalyzeSource`
or constructing a source manually, set `PrologLintOptions.DefaultLanguageMode` to
`PrologLanguageMode.StrictIso` for strict analysis. The default is Modern.

| Source | Result |
|---|---|
| `p :- call(call(42)).` | Warns at `42`. |
| `p :- call((fail, 42)).` | Warns at `42`. The runtime validates the entire conjunction before running it. |
| `p :- call(42, 7).` | Warns only at `42`. |
| `p :- call(integer, 42).` | No warning. The number is the argument to `integer/1`. |
| `p :- phrase(42, []).` | Warns at `42`, the grammar body. |
| `q :- phrase([42], [42]).` | No warning. Both numbers are terminals. |
| `r :- phrase(([1], {42}), [1, 2], [2]).` | Warns only at the braced goal `42`. |
| `p :- maplist(1, [2]), foldl(3, [4], 5, 6).` | Modern warns only at the closures `1` and `3`. |
| `p :- partition(42, [1, 2], _, _).` | Modern warns only at `42`, the test applied to each element. |
| `p :- predsort(42, [3, 1], _).` | Modern warns only at `42`, the comparison predicate. |
| `q(A, B) :- map_assoc(plus(1), A, B).` | No warning. The closure `plus(1)` adds one to each value. |
| `p :- catch(once(1), 2, 3).` | Warns at `1` and `3`. The catcher `2` is data. |
| `p :- setup_call_cleanup(true, write(1), 2).` | Modern warns at the cleanup goal `2`. |
| `p :- with_output_to(atom(_), ignore(not(42))).` | Modern follows the nested calls and warns at `42`. |
| `p(X) :- freeze(X, 42).` | Modern warns at `42` even if `X` stays unbound. |
| `p :- bagof(1, _^42, _).` | Warns at `42` inside the quantified goal. |
| `p :- 1^42.` | Modern warns at `42` when `^/2` resolves to the predefined predicate. |
| `p :- aggregate_all(count, 5, 6, 7).` | Modern warns only at `6`. The discriminator is `5` and the result is `7`. |
| `p :- call_nth(42, 0).` | Modern warns at `42` even though index `0` makes the call fail before the goal runs. |
| `g --> call(42).` | Warns at the closure of `call/3` after accounting for the two list arguments. |

Lint skips calls resolved to user code. When an import source is unavailable,
`DPL3055` uses the selection to decide which predefined calls could be replaced.
For example, `use_module(library(portable_greeting), [greet/1])` leaves
`call(42)` visible to the rule. Selecting `call//1` affects `call/3` because
grammar expansion adds two list arguments. A whole-module import or an incomplete
selection leaves all predefined calls in that module uncertain. Reexports pass
this uncertainty on to clients only for the identities they can reexport.

The rule skips directives, variables, qualified calls, other meta-predicates,
ordinary data and terminal lists. A bare number in a static grammar rule such
as `g --> 42.` already produces `DPL1007` during preparation.

The check is syntactic. Both `p :- 42.` and `p :- fail, 42.` produce a warning.
Only the first reaches the number and raises `type_error(callable, 42)`. See
[when a numeric goal is diagnosed](reference/iso-parts2-3-conformance.md#when-a-numeric-goal-is-diagnosed).

### Opt-in non-steadfast clauses

`DPL3037` is disabled by default in every profile. Enable it with `--enable-rule DPL3037`; repeating
the option does not duplicate findings, and unsupported identifiers are usage errors. The reusable
`PrologLintOptions.EnabledRules` collection provides the same selection to compiler API callers.

The rule reports an ordinary clause or grammar rule when two distinct source head arguments share a
named variable and the body contains a cut in the clause's own scope. Nested terms are traversed, but
repetition within only one argument and anonymous variables do not count. DCG analysis ignores the
added difference-list arguments and semicontext. Each matching clause produces one warning at its
first eligible cut; multifile clauses are excluded, while dynamic clauses are eligible.

Conjunction, disjunction, and then/else branches can contain eligible cuts. If-then-else conditions
and negation have their own cut barriers. Cuts inside all-solutions goals, meta-calls, or ordinary
term data do not count. A bare soft-cut conditional is treated as the conjunction emitted by the
compiler. Unrelated unresolved calls do not suppress this file-local rule, and no source is executed.

This is a heuristic, not a proof of non-steadfastness or general mode/determinism analysis. Review
whether committing to the head unification is intentional before changing the clause.

### Opt-in non-tail recursion

`DPL3038` is disabled by default in every profile. Enable it with `--enable-rule DPL3038`, alone or
alongside other opt-in rules. It reports each direct self-call that is outside a tail position
understood by the clause compiler, located at the recursive call. The message identifies the ordinary
predicate or DCG nonterminal and states that remaining control flow prevents last-call optimization.

The last conjunction position is a tail position. Disjunction branches and then/else branches have
independent tail positions; if-then-else and soft-cut conditions are never tail positions. A bare
soft-cut conditional follows the compiler's conjunction behavior. Any later goal or cut makes a
self-call non-tail, even when that later operation looks redundant.

Self identity uses the current module, name, and arity, or the source `Name//Arity` plus two for a
nonterminal. Qualification by the same current module counts; another module, indirect or mutual
recursion, and runtime-constructed goals do not. Negation, all-solutions goals, cleanup goals,
`call/1` and `call/N`, and other meta-calls are not traversed. DCG `{}` goals are inspected as
ordinary goals, while DCG `call//1` is excluded. Static, dynamic, and multifile clauses are eligible,
and unrelated unresolved calls do not suppress this file-local rule.

This is an optimization hint, not a correctness fault, termination analysis, or proof that rewriting
recursion will improve a workload.

### Opt-in multifile cuts

`DPL3039` is disabled by default in every profile. Enable it with `--enable-rule DPL3039`, alone or
alongside other opt-in rules. It reports one warning per multifile clause at its first same-scope
cut. No head-variable aliasing is required. The message identifies the predicate or nonterminal and
states that the cut may discard alternatives contributed by other source units.

Declarations match the current module, name, and arity, or `Name//Arity` plus two for a nonterminal.
They are honored in the same physical file, in other explicitly named files, and through expanded
includes. Merely placing clauses in several files without a `multifile` declaration does not trigger
the rule. Dynamic multifile clauses are eligible.

The cut-scope traversal is shared with `DPL3037`: eligible control branches count, while
if-then-else conditions, negation, all-solutions goals, opaque goals, arbitrary meta-calls, and
ordinary term data do not create findings. A bare soft-cut conditional follows the compiler's
conjunction behavior, and DCG `{}` goals are inspected as ordinary goals. Unrelated unresolved calls
do not suppress this declaration-based rule.

This is a modularity review hint, not a correctness proof or a recommendation to remove the cut. The
linter does not evaluate which alternatives exist or classify the cut as red or green.

### Opt-in repeat loops

`DPL3040` is disabled by default in every profile. Enable it with `--enable-rule DPL3040`, alone or
alongside other opt-in rules. It reports at most one warning per ordinary clause or grammar rule at
the first direct `repeat/0` when no cut occurs in that clause's own cut scope. The message identifies
the predicate or nonterminal and asks for review of backtracking and loop-exit behavior.

Conjunction, disjunction, if-then-else conditions and branches, and soft-cut conditions and branches
are inspected for direct repeat goals. DCG `{}` goals are inspected as ordinary goals. Negation,
all-solutions goals, cleanup goals, opaque goals, arbitrary meta-calls, explicitly qualified goals,
and ordinary term data are not traversed. Static, dynamic, and multifile clauses are eligible.

The cut-scope traversal is shared with the other opt-in cut rules. A same-scope cut anywhere in the
written body suppresses the finding, without attempting to prove its reachability or its position
relative to the loop. Cuts behind cut barriers or inside opaque and meta-called goals do not count.

This is a control-flow review hint, not proof of non-termination, a claim that every repeat loop
requires a cut, or a recommendation that adding a cut is safe. No source is executed.

### Opt-in final cuts

`DPL3041` is disabled by default in every profile. Enable it with `--enable-rule DPL3041`, alone or
alongside other opt-in rules. It reports each same-scope cut in a final control-flow position of the
last supplied static clause for a predicate or nonterminal. Each finding is located at its cut and
asks whether committing the remaining choice points is intentional.

Procedure identity uses the module and lowered name/arity, with two added arguments for a grammar
rule. Ordinary and grammar definitions sharing that identity form one procedure; the last clause's
source kind determines the displayed identity. Whole-program order follows explicitly named files in
their supplied order and included clauses at their expansion positions. Single-file analysis uses
the supplied syntax list. A later fact or rule without a final cut suppresses an earlier finding.

Dynamic and multifile procedures are excluded because runtime-created or externally contributed
clauses can follow the supplied ones. Static discontiguous procedures remain eligible. Unrelated
unresolved calls do not suppress this source-order rule.

The rightmost conjunction position and independent disjunction and then/else branches have final
positions. If-then-else and soft-cut conditions are not final. Only direct control flow and DCG `{}`
goals are inspected; negation, all-solutions goals, cleanup goals, opaque goals, meta-calls, and
ordinary term data do not expose final cuts. Multiple final branch cuts receive separate findings.

This is a choice-point review hint, not proof that a cut is redundant or that removing it is safe.
No source is executed, and runtime clause prediction and automatic cut removal are out of scope.

### Opt-in catch-all handlers

`DPL3042` is disabled by default in every profile. Enable it with `--enable-rule DPL3042`, alone or
alongside other opt-in rules. It reports each direct `catch/3` goal whose catcher argument is a
variable, located at that variable. The message identifies the containing predicate or nonterminal
and states that the catcher may match every thrown term.

Anonymous, underscore-prefixed, ordinary named, and shared variables are eligible. The rule performs
no binding, alias, or data-flow analysis, so a named variable remains eligible even when earlier
source may bind it. Atoms and compound catcher patterns are excluded, including compounds containing
variables.

Conjunction, disjunction, if-then-else conditions and branches, and soft-cut conditions and branches
are inspected. DCG `{}` goals are inspected as ordinary goals. A direct `catch/3` also has its goal
and recovery arguments inspected for nested handlers, while its catcher remains term data. Negation,
all-solutions goals, cleanup goals, other opaque goals, arbitrary meta-calls, qualified calls, and
ordinary term data are excluded. Static, dynamic, and multifile clauses are eligible.

This is a broad-recovery review hint, not proof that the catcher is unbound, that an unexpected error
is swallowed, or that a rewrite is required. No source is executed.

### Opt-in missing else branches

`DPL3043` is disabled by default in every profile. Enable it with `--enable-rule DPL3043`, alone or
alongside other opt-in rules. It reports each direct `->/2` or `*->/2` conditional that is not the
left operand of its enclosing `;/2`, located at the conditional goal. The message identifies the
containing predicate or nonterminal and asks whether its condition-failure behavior is intentional.

`(Condition -> Then ; Else)` and `(Condition *-> Then ; Else)` suppress the outer finding. Any else
goal counts, including `true` or `fail`; the rule checks presence rather than judging usefulness.
Condition, then, and else goals are inspected independently for nested unpaired conditionals. A bare
soft conditional is included because it has no separate else path.

Conjunction, disjunction, conditional conditions and branches, and DCG `{}` ordinary goals are
traversed. Negation, all-solutions goals, cleanup goals, other opaque goals, arbitrary meta-calls,
`call/1` and `call/N`, DCG `call//1`, explicitly qualified calls, and ordinary term data are excluded.
Static, dynamic, and multifile clauses are eligible in both language modes. Unrelated unresolved calls
do not suppress this file-local rule.

This is a control-flow review hint, not a claim that every conditional requires an else branch or
that inserting `; true` preserves the intended behavior. No source is executed or rewritten.

### Opt-in predicate and nonterminal names

`DPL3044` is disabled by default in every profile. Enable it with `--enable-rule DPL3044`, alone or
alongside other opt-in rules. It reports a user-defined ordinary predicate or grammar nonterminal
whose decoded atom name does not match `^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$`. Names therefore start with
an ASCII lowercase letter and contain only lowercase letters, decimal digits, and single underscores
between nonempty segments. Source quoting does not change the decoded name being checked.

Facts, rules, and grammar rules with statically recognized heads are eligible, including static,
dynamic, and multifile definitions. At most one warning is emitted per module and lowered name/arity,
at the first supplied clause's name token. Ordinary and grammar definitions sharing a lowered
identity do not produce duplicates. Whole-program order spans named files and includes, with findings
retaining their physical source ownership.

Declarations, exports, imports, calls, and declaration-only procedures do not independently produce
findings. Symbolic names containing no alphanumeric character and `$`-prefixed implementation-private
names are excluded. Variable, module, file, and foreign-function names are outside the rule. Both
language modes use the same grammar, and unrelated unresolved calls do not affect it.

This is a naming-convention review hint, not an invalid-Prolog diagnostic or proof that renaming is
safe. Custom patterns, cross-project naming policy, and automatic renaming are out of scope. No source
is executed or rewritten.

### Opt-in excessive arity

`DPL3045` is disabled by default in every profile. Enable it with `--enable-rule DPL3045`, alone or
alongside other opt-in rules. It reports a user-defined ordinary predicate or grammar nonterminal
whose source arity is greater than the configured maximum. Arity equal to the maximum does not
produce a finding. The default maximum is `4`; `--max-predicate-arity N` and
`PrologLintOptions.MaxPredicateArity` select a positive override.

Ordinary definitions use their written head arity. DCGs use their written `Name//Arity`, excluding
the two difference-list arguments added by lowering. Facts, rules, and grammar rules are eligible,
including static, dynamic, and multifile definitions in modules and includes. At most one warning is
emitted per module and lowered name/arity at the first supplied clause's name token. A first
definition at or below the limit suppresses later findings for the same identity.

Declarations, exports, imports, calls, built-ins, and declaration-only procedures do not independently
produce findings. Both language modes use the same analysis, and unrelated unresolved calls do not
affect it. Reusable analysis rejects a nonpositive limit with `ArgumentOutOfRangeException` when the
rule is enabled. The CLI rejects nonpositive, malformed, overflowing, or missing values as usage
errors; repeating the option uses the last value, and supplying it without the rule has no effect.

This is an interface-review hint, not invalid-Prolog diagnostic or proof that arguments should be
regrouped. Call-site interface analysis and automatic refactoring are out of scope. No source is
executed or rewritten.

### Opt-in excessive subgoal counts

`DPL3046` is disabled by default in every profile. Enable it with `--enable-rule DPL3046`, alone or
alongside other opt-in rules. It reports each ordinary rule or grammar rule whose direct-subgoal
count exceeds the configured maximum. The default maximum is `8`; `--max-clause-subgoals N` and
`PrologLintOptions.MaxClauseSubgoals` select a positive override. Facts and declaration-only
procedures are not reported.

Conjunction, disjunction, hard and soft conditional nodes add no count themselves; their conditions
and branches are traversed. DCG `{}` wrappers likewise add no count. Every other direct body goal
counts once, including cuts, variable goals, terminals, negation, all-solutions and cleanup goals,
meta-calls, and qualified calls. Goal-shaped terms inside another goal's arguments are not traversed.
The count sums all transparent branches rather than estimating execution steps or a longest path.

Each statically recognized rule is assessed independently, including multiple and duplicate clauses
of one procedure and dynamic or multifile rules. Findings occur at the predicate or nonterminal name
token and retain physical ownership for includes. Both language modes use the same count. Reusable
analysis rejects a nonpositive limit when enabled; the CLI applies the same positive-integer
validation as the other rule limits, with last-value-wins and inert behavior without opt-in.

This is a written-body-size review hint, not an invalid-Prolog diagnostic, runtime-cost estimate, or
proof that decomposition is beneficial. Automatic predicate extraction is out of scope. No source is
executed or rewritten.

### Double-quoted text

`DPL3011` and `DPL3012` judge each double-quoted literal by the `double_quotes` value in force where
it appears. Both Modern and StrictIso start with `chars`. Use `--flag double_quotes=codes`
to start with code lists in either mode. A `:- set_prolog_flag(double_quotes, Value).`
directive changes how the following clauses are read. The linter tracks this setting
without executing the program.

`DPL3011` covers the second argument of the ISO conversions. `atom_codes/2` and `number_codes/2`
need character codes, `atom_chars/2` and `number_chars/2` need characters, and `string_codes/2` and
`string_chars/2` accept either list but not an atom or a string:

```prolog
answer(N) :-
    number_codes(N, "42").      % DPL3011 under double_quotes=chars; use number_chars/2
```

`DPL3012` catches the failure that produces no error at all: a grammar written for character codes
receiving text read as characters, where it simply stops matching. A literal is checked when it is
the list handed to `phrase/2,3`, or a terminal in a grammar rule body. The grammar is followed from
there through the nonterminals the same file defines, and a code comparison anywhere along the way
is reported: an integer in a list terminal such as `[0'a]`, or — inside `{}/1` — an arithmetic
comparison, `between/3`, or `code_type/2` applied to a variable that a list terminal matched.

```prolog
digit(D) --> [D], { D >= 0'0, D =< 0'9 }.

main :-
    phrase(digit(_), "7").      % DPL3012: the grammar compares codes at line 1
```

Either rewrite the grammar over characters — `{ char_type(D, digit(_)) }` and `number_chars/2` —
or keep the file on code lists with `:- set_prolog_flag(double_quotes, codes).` at its top.
Grammars in other files, and text reaching a grammar through a variable, are not followed.

## Covington layout diagnostics

`--profile covington` adds these source-text checks:

| Diagnostic | Meaning |
|---|---|
| `DPL3003` | A tab character is present; use spaces |
| `DPL3004` | A clause continuation is not indented by a positive multiple of the configured indent |
| `DPL3005` | A line exceeds the configured maximum length |
| `DPL3006` | A clause exceeds the configured maximum number of lines |
| `DPL3007` | A comma is not followed by whitespace |
| `DPL3008` | A clause does not start on its own line at column one, or a rule body shares its head's line |
| `DPL3009` | Consecutive conjunction subgoals share a line |
| `DPL3010` | A line ends in spaces or tabs |

The preset uses a four-space indentation unit, an 80-character line limit, and a 24-line clause
limit. `--indent-size`, `--max-line-length`, and `--max-clause-lines` accept positive integers.

A numeric option also enables that individual check when the profile is `semantic`. Options may
appear in any order. Comma analysis ignores quoted text and comments; all diagnostics retain exact
source locations, including in CRLF files.

The command does not perform ambient module lookup, restore packages, or resolve library aliases.
Name every module file whose definitions should participate in cross-file analysis. Included files
are read only through `include/1` expansion.

The layout profile reports warnings only. It does not rewrite source. Naming conventions, comment
quality rules, general mode, determinism, or termination inference, and automatic fixes are not
implemented. DotProlog does not yet retain the comments and exact whitespace needed for a lossless formatter.
