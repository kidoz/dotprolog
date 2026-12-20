<img src="docs/assets/dotprolog-logo.png" alt="DotProlog logo" width="720">

DotProlog builds and runs Prolog programs on .NET 10 and .NET 11. Write a console application,
use Prolog rules from C#, F# or Visual Basic, or publish a self-contained native executable.
The implementation uses C# 14.

[Documentation](docs/index.md) · [Beginner book in English and Russian](docs/book/index.md) ·
[VS Code extension](src/DotProlog.VSCode/README.md) · [Changelog](CHANGELOG.md) ·
[Compatibility](COMPATIBILITY.md)

**DotProlog 0.20.0** is available on NuGet.org. ISO conformance is
[partial](docs/reference/iso-conformance-tracker.md). The default [Modern mode](#language-modes)
includes extensions.

## Starting a project

Use .NET SDK 10.0.404 or later in the 10.0 series, or SDK 11. Install the project
templates once, even if you already have the `dotnet prolog` tool.

```sh
dotnet new install DotProlog.Templates
```

In your projects directory, create and run a console application. The default project
requires the .NET 10 runtime. If you only have .NET 11, use the
[.NET 11 commands](#net-versions) instead.

```sh
dotnet new prolog-console -n HelloProlog
dotnet run --project HelloProlog
```

The program prints `Hello from Prolog on .NET!`. Edit `HelloProlog/main.pl` and run the
last command again. The generated `HelloProlog.dplproj` pins the versions of
`DotProlog.Sdk` and `DotProlog.Compiler`.

If `dotnet new` cannot find `prolog-console`, run `dotnet new list prolog`
in the same shell to check which templates are installed.

| Template | Creates |
|---|---|
| `prolog-console` | An executable with a Prolog entry point |
| `prolog-lib` | A [typed library](#prolog-as-a-referenced-project) for .NET callers |
| `prolog-test` | A [test project](#testing-prolog) for `dotnet test` |

To run a single `.pl` file, see [Hello, world](#hello-world). To add Prolog to an existing
application, see [Calling Prolog from C#](#calling-prolog-from-c).

## .NET versions

Templates default to `net10.0`. Keep the .NET 10 runtime installed for these applications,
the managed `plc` and `propack` tools, and the portable fallback for `dotnet prolog`.

To target .NET 11, use `DotProlog.Templates` 0.20.0 or later. Check that `dotnet --version`
reports `11.x` in the directory where you will build. This repository's
[global.json](global.json) can select SDK 10 even when SDK 11 is installed.
After [installing the templates](#starting-a-project), choose a project type.

```sh
dotnet new prolog-console -n HelloProlog11 --Framework net11.0
dotnet new prolog-lib -n Rules --Framework net11.0
dotnet new prolog-test -n Tests --Framework net11.0
```

Run the console example with `dotnet run --project HelloProlog11`.
In an existing `.dplproj`, set `<TargetFramework>net11.0</TargetFramework>`. The standalone
[`plc` compiler](#standalone-compiler-prolog--il--nativeaot) emits .NET 10 applications.

## Testing Prolog

After [installing the templates](#starting-a-project), create and run a test project.

```sh
dotnet new prolog-test -n PricingTests
cd PricingTests
dotnet test --project PricingTests.dplproj
cd ..
```

The template defines two tests in `tests.pl`. Each zero-arity predicate named `test_*`
passes if it can be proved. Here is one of the generated tests.

```prolog
test_addition :-
    2 + 2 =:= 4.
```

Each test runs in a fresh engine, so one cannot see clauses another asserted.

The .NET SDK selects Microsoft.Testing.Platform through `global.json`. The standalone
`prolog-test` template includes that setting. A solution containing Prolog tests should keep the
same `test.runner` setting in its solution-root `global.json`. See the
[repository configuration](global.json) for an example.

## Publishing a project

Install the [native build tools](docs/how-to/publish-nativeaot.md) for your platform.
From the directory containing `HelloProlog`, publish the default project.
This example targets Apple silicon. For x64 Linux or
Windows, run the command on that OS with `linux-x64` or `win-x64`, respectively.

```sh
dotnet publish HelloProlog/HelloProlog.dplproj -c Release -r osx-arm64 -p:PublishAot=true
./HelloProlog/bin/Release/net10.0/osx-arm64/publish/HelloProlog
```

The executable runs without a separately installed .NET runtime. It can still consult
Prolog source at run time through the [bytecode VM](#how-it-executes).

## Hello, world

Save this program as `hello.pl`. It matches the [repository sample](samples/HelloProlog/hello.pl).

```prolog
:- initialization(main).

main :-
    greeting(Greeting),
    write(Greeting),
    nl.

greeting('Hello! World!').
```

Install the CLI once and run the file. If you already installed the global tool, use
`dotnet tool update --global DotProlog.Tool` for the first command.

```sh
dotnet tool install --global DotProlog.Tool
dotnet prolog run hello.pl
dotnet prolog lint --warnings-as-errors hello.pl
```

The program prints `Hello! World!`. The linter succeeds without printing any warnings.
From the repository root, you can run the same sample directly from source.

```sh
dotnet run --project src/DotProlog.Tool -- run samples/HelloProlog/hello.pl
dotnet run --project src/DotProlog.Tool -- lint --warnings-as-errors samples/HelloProlog/hello.pl
```

The linter checks source without executing directives. It reports singleton variables,
text representation mismatches and other semantic issues. Use `--profile covington` for
layout checks or `--contract FILE` and `--mapping FILE` for .NET bindings. By default,
the common directory of the named sources limits `include/1` resolution. Set
`--include-root DIR` to change that boundary. See the [linting guide](docs/how-to/lint-source.md)
and [rules and exit codes](docs/linting.md).

## Calling Prolog from C#

Add the `DotProlog.Compiler` package to a C# console project.

```sh
dotnet new console -n PrologHostApp
cd PrologHostApp
dotnet package add DotProlog.Compiler
```

Replace `Program.cs` with the following code, then run `dotnet run` from that directory.

```csharp
using DotProlog.Compiler;
using DotProlog.Runtime;

using var engine = new PrologEngine();
var loaded = engine.ConsultText("""
    colour(red). colour(green). colour(blue).
    discount(Price, Percent, Result) :- Result is Price - Price * Percent / 100.
    """);
if (!loaded.Success)
{
    foreach (var diagnostic in loaded.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return;
}

foreach (PrologSolution solution in engine.Query("colour(C)").Solutions())
{
    Console.WriteLine(solution["C"]);  // red, green, blue on separate lines
}

bool ok = engine.Query("1 < 2").Prove();
```

`Solutions()` produces answers on demand. Each answer holds detached `PrologValue` objects
that stay valid after backtracking. Append this line to collect just the first four answers
from an open-ended range.

```csharp
var first = engine.Query("between(1, inf, X)").Solutions().Take(4).ToArray();
```

You can also bind a predicate once and call it with .NET values. Append this code to
the same program to call the `discount/3` rule loaded above.

```csharp
var host = new PrologHost(engine.Machine);
PrologPredicate discount = host.Bind("discount", 3);
PrologValue[]? result = host.CallOnce(
    discount, PrologInput.Float(100.0), PrologInput.Integer(10), PrologInput.Output);
Console.WriteLine(result?[0]);  // 90
```

One engine runs one goal at a time. Finish or dispose the current enumeration before
starting another goal. Use separate engines for concurrent callers. See the
[embedding guide](docs/how-to/embed-engine.md) for lifetimes and cancellation.

## Prolog as a referenced project

[PricingRules](samples/PricingRules) pairs Prolog rules with a `.dpli` contract declaring
their .NET surface. The [C# application](samples/PricingConsole) includes this reference
in an `ItemGroup`.

```xml
<ProjectReference Include="..\PricingRules\PricingRules.dplproj" />
```

```prolog
% Excerpt from samples/PricingRules/pricing.dpli
:- clr_module('Pricing').
:- clr_namespace('PricingRules').
:- clr_export(discount/3, det, [in(price, float), in(percent, integer), out(result, float)]).
:- clr_export(in_catalogue/1, semidet, [in(item, atom)]).
:- clr_export(bundle/2, nondet, [in(items, list(atom)), out(bundle, list(atom))]).
```

```csharp
using PricingRules;

using IPricingModule pricing = PricingModule.Create();

pricing.Discount(100.0, 15);          // 85
pricing.InCatalogue("widget");        // true
foreach (var b in pricing.Bundle(["widget", "gadget"])) { /* streamed */ }
```

The build generates the facade before the C# compiler runs. The same project reference
works from [F#](samples/PricingFSharp) and [Visual Basic](samples/PricingVisualBasic).
For the reverse direction, Modern projects can [call static .NET methods from Prolog](docs/dotnet-integration.md#call-a-static-net-method-from-prolog)
by declaring a `clr_import/4` binding or selecting an overload with `PrologClrImport`.
The [multilingual shop](docs/how-to/multilingual-shop.md) demonstrates both directions.

The generated facade follows Microsoft's [F# component design
guidelines](https://learn.microsoft.com/en-us/dotnet/fsharp/style-guide/component-design-guidelines)
for .NET libraries. A `semidet` predicate with outputs generates a `Try…` method.
Multiple outputs use a named record. Streaming methods accept a `CancellationToken`.
A fourth argument to `clr_export` lets you choose the .NET method name.

```prolog
:- clr_export(nrev/2, det, [in(l, list(atom)), out(r, list(atom))], 'NaiveReverse').
```

Run the complete sample from the repository root.

```console
$ dotnet run --project samples/PricingConsole
100 less 15% = 85
total 1200 is gold
total 700 is silver
total 100 is bronze
widget in catalogue: True
anvil in catalogue:  False
bundles of [widget, gadget]:
  [widget, gadget]
  [widget]
  [gadget]
  []
```

## Portable packages

The standalone `propack` tool restores pure Prolog packages for SWI-Prolog and DotProlog,
with explicit dependency resolution, a shared lockfile, local/Git/ZIP sources, and module
conflict checks. DotProlog's CLI and SDK consume the same restored graph. See the
[package guide](docs/how-to/manage-packages.md) and `samples/PortablePackages` for a runnable
transitive dependency example.

[Propack 0.18.0](CHANGELOG.md#propack-0180--2026-12-19) adds policy checks and offline
restore, and fixes shared dependency resolution. Propack has its own release schedule.

```sh
dotnet tool install --global DotProlog.Packages.Cli --version 0.18.0
propack --version
```

If you already installed the global tool, use `dotnet tool update` with the same options.
Version 0.17.2 ignores `propack.policy.json`.

## Standalone compiler: Prolog → IL → NativeAOT

The `plc` project emits an executable .NET assembly directly, without generating C# or invoking
Roslyn. Run these commands from the repository root with a supported SDK.

```sh
# Emit managed IL and an isolated publishing project.
dotnet run --project src/DotProlog.Compiler.Cli -- \
  samples/HelloProlog/hello.pl --output artifacts/hello-il

dotnet artifacts/hello-il/PrologProgram.dll

# Or compile and publish native code in one command (host platform by default).
dotnet run --project src/DotProlog.Compiler.Cli -- \
  samples/HelloProlog/hello.pl --output artifacts/hello-native --aot
```

To use the published compiler instead, run these commands from the repository root.

```sh
dotnet tool install DotProlog.Compiler.Cli \
  --tool-path artifacts/compiler-tools --version 0.20.0
./artifacts/compiler-tools/plc --version
./artifacts/compiler-tools/plc samples/HelloProlog/hello.pl --output artifacts/installed-hello --aot
```

For a global installation, replace `--tool-path artifacts/compiler-tools` with `--global`
and invoke `plc` from your tool path. For a local installation, create a tool manifest
with `dotnet new tool-manifest` and use `--local`. The compiler package includes the
DotProlog libraries needed by emitted programs.

The installed compiler needs .NET 10. Native publishing also requires the SDK and the
[platform's native build tools](docs/how-to/publish-nativeaot.md). Build on the target OS.
The executable is `native/PrologProgram` under the chosen output directory
(`native/PrologProgram.exe` on Windows). Run it without installing .NET or Prolog.

- Pass source files in load order. Applications start with their `:- initialization(...)` goals.
- `--mode modern|strict-iso` and `--flag double_quotes=codes|chars|atom|string` select source semantics.
  The `string` option requires Modern mode.
- `--packages DIR` resolves Modern `library(Name)` imports from a restored, verified propack workspace
  without fetching during compilation. The emitted application does not need the workspace at run time.
- `--rid <RID>` chooses the native target with `--aot`. The default is the host RID.
- `--version` prints the compiler package version, including any prerelease suffix.
- `--output` must name a new directory. Existing outputs are never overwritten.
- The managed output includes the required DotProlog DLLs, `PrologProgram.pdb`, and
  `PrologProgram.csproj`. The Portable PDB maps emitted IL back to Prolog source documents and spans.
  The project's overridden `CoreCompile` target supplies the already-emitted IL to the SDK. You can
  publish it later with `dotnet publish artifacts/hello-il/PrologProgram.csproj -c Release -r <RID>`.
- Compiled predicates are static IL methods sharing the existing machine. Runtime `consult/1`
  and assertions continue to use its bytecode path. The standard library initializes at run time.
- This compiler builds console applications from `.pl` files. `.dplproj`, `.dpli` facades, and
  Prolog test projects continue to use the existing SDK backend.

Compiler exit codes are 64 for usage errors, 65 for source or package errors, 70 for I/O or host errors,
and 130 for cancellation or publishing timeout. Native publishing failures propagate `dotnet`'s
exit code and retain the emitted managed artifacts. Generated applications return 0 on success,
1 when initialization fails, the requested `halt/1` code, or 70 for an uncaught Prolog exception.
Native publishing times out after 15 minutes. Ctrl+C terminates the child process tree.

## How it executes

The SDK and `plc` share a reader, loader and clause compiler. They use different
backends for the compiled predicates.

| Path | How predicates execute |
|---|---|
| `.dplproj` build | The SDK generates C# blocks. Roslyn compiles them to IL for JIT or NativeAOT. |
| Standalone `plc` | The compiler emits IL directly for JIT or NativeAOT. |
| Runtime consultation and assertions | The VM executes internal bytecode, including inside native applications. |

Compiled and consulted predicates can call each other and share the heap, trail and
choice points. Runtime consultation never generates CLR IL.

The [NativeAOT acceptance test](tests/Integration/NativeAotAcceptanceTests.cs) publishes
[samples/AotAcceptance](samples/AotAcceptance), checks for trimming and AOT warnings,
and runs the executable without managed assemblies beside it. The program consults an
external `.pl` file, enumerates solutions, asserts and retracts clauses, and catches an
ISO error. To run just this test from the repository root in a POSIX shell, install the
[native prerequisites](docs/how-to/publish-nativeaot.md) and run the following command.

```sh
DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration -- \
  --filter-method '*PublishedExecutableConsultsAndUpdatesAtRunTime' --fail-skips on
```

Dynamic predicates use the logical update view. Each call sees the clauses present
when that call started. In this example, a later call to `p/1` can see the new clauses.

```prolog
:- dynamic(p/1).
p(1).
p(2).

% L = [1,2]
?- findall(X, (p(X), assertz(p(9))), L).
```

The engine manages its own Prolog call stack and choice points. An iterative dispatch
loop handles ordinary calls, failure and backtracking. Last-call optimisation lets a
deterministic tail call reuse its caller's frame. Pending alternatives can still retain
choice points.

## Language modes

The engine selects its language mode at creation.

| Mode | Surface | `"abc"` reads as | A character is |
|---|---|---|---|
| `modern` (default) | ISO core with [documented extensions](docs/reference/modern-mode-tracker.md#extensions) | `[a,b,c]` | a Unicode code point |
| `strict-iso` | Same ISO core and defaults, with implementation-specific features rejected | `[a,b,c]` | a Unicode code point |

```prolog
?- "abc" = [L|Ls].
   L = a, Ls = [b,c].
```

Both modes start with `char_conversion=on`. [ISO conformance is partial](docs/reference/iso-conformance-tracker.md).
The [Modern mode tracker](docs/reference/modern-mode-tracker.md) records the remaining gaps.

Both modes default to `double_quotes=chars`. For code lists, set
`double_quotes=codes` in the `DotPrologFlags` project property or pass the flag on
the command line. A directive such as `:- set_prolog_flag(double_quotes, codes).`
affects subsequent text in that source file.

```sh
dotnet prolog run --mode strict-iso hello.pl
dotnet prolog run --flag double_quotes=codes hello.pl
```

A `.dplproj` selects its mode with `<DotPrologLanguageMode>`. See the
[language guide](docs/language-guide.md#language-modes) for details.

## What the language supports today

This overview covers Modern mode. See the [extension list](docs/reference/modern-mode-tracker.md#extension-predicates)
for predicates unavailable as built-ins in StrictIso. In the examples below, `?-` marks a
query. Pass the goal to `engine.Query` without the prompt or the final full stop.

| Area | Predicates |
|---|---|
| Terms | atoms, variables, unbounded integers, rationals, floats, strings, lists, double-quoted character lists, structures; `_` digit groups in integer literals |
| Control | `,/2`, `;/2`, `->/2`, `*->/2`, `\+/1`, `!/0`, `call/1..8`, `once/1`, `repeat/0`, `ignore/1`, `not/1`, `true/0`, `fail/0` |
| Exceptions | `throw/1`, `catch/3`, with catchable ISO `error/2` terms |
| All solutions | `findall/3,4`, `bagof/3`, `setof/3`, `forall/2`, `call_nth/2`, `countall/2`, `aggregate_all/3,4` and `aggregate/3,4` (`count`, `bag`, `set`, `sum`, `max`, `min`) |
| Database | `assertz/1`, `asserta/1`, `retract/1`, `clause/2`, `retractall/1`, `abolish/1`, `:- dynamic` |
| Ranges | `between/3`, with `inf` as an open upper bound |
| Loading | `consult/1`, `ensure_loaded/1` at run time |
| Unification | `=/2`, `\=/2` |
| Arithmetic | ISO-oriented evaluable functors over unbounded integers, rationals (`1r3`, `rdiv/2`), and floats; `is/2`, `=:=/2`, `=\=/2`, `</2`, `>/2`, `=</2`, `>=/2` |
| Standard order | `==/2`, `\==/2`, `@</2`, `@>/2`, `@=</2`, `@>=/2`, `compare/3` |
| Term inspection | `functor/3`, `arg/3`, `=../2`, `copy_term/2`, `term_variables/2`, `numbervars/3`, `variant/2`, `?=/2`, `setarg/3`, `nb_setarg/3` |
| Type tests | `var/1`, `nonvar/1`, `atom/1`, `number/1`, `integer/1`, `float/1`, `rational/1`, `string/1`, `atomic/1`, `compound/1`, `callable/1`, `is_list/1`, `ground/1` |
| Text | `atom_length/2`, `atom_chars/2`, `atom_codes/2`, `number_chars/2`, `number_codes/2`, `char_code/2`, `atom_number/2`, `atom_concat/3`, `sub_atom/5`, `atomic_list_concat/2,3`, `upcase_atom/2`, `downcase_atom/2`, `char_type/2`, `code_type/2` |
| Strings | `atom_string/2`, `string_chars/2`, `string_codes/2`, `string_concat/3`, `string_length/2`, `number_string/2`, `string_to_atom/2`, `term_string/2`, `sub_string/5`, `split_string/4`, `string_code/3`, `string_lower/2`, `string_upper/2` |
| Lists | `length/2`, `append/3`, `member/2`, `memberchk/2`, `nth0/3,4`, `nth1/3,4`, `last/2`, `reverse/2`, `select/3`, `selectchk/3`, `subtract/3`, `intersection/3`, `union/3`, `delete/3`, `list_to_set/2`, `permutation/2`, `flatten/2`, `numlist/3`, `sum_list/2`, `max_list/2`, `min_list/2`, `max_member/2`, `min_member/2`, `pairs_keys_values/3`, `pairs_keys/2`, `pairs_values/2`, `transpose_pairs/2` |
| Higher order | `maplist/2..8`, `foldl/4..6`, `include/3`, `exclude/3`, `partition/4` |
| Sorting | `sort/2`, `sort/4`, `msort/2`, `keysort/2`, `predsort/3` |
| Ordered sets | `list_to_ord_set/2`, `ord_empty/1`, `ord_memberchk/2`, `ord_subset/2`, `ord_disjoint/2`, `ord_union/2,3`, `ord_intersection/2,3`, `ord_subtract/3`, `ord_add_element/3`, `ord_del_element/3` |
| Assocs | AVL association lists: `empty_assoc/1`, `put_assoc/4`, `get_assoc/3`, `list_to_assoc/2`, `ord_list_to_assoc/2`, `assoc_to_list/2`, `assoc_to_keys/2`, `assoc_to_values/2`, `min_assoc/3`, `max_assoc/3`, `del_assoc/4` |
| Validation | `must_be/2`, `is_of_type/2`, and the `library(error)` raisers from `instantiation_error/1` to `syntax_error/1` |
| Global variables | `nb_setval/2`, `nb_getval/2`, `b_setval/2`, `b_getval/2`, engine-scoped |
| Coroutining | `freeze/2`, `frozen/2` |
| Cleanup | `setup_call_cleanup/3`, `call_cleanup/2` |
| Integers | `succ/2`, `plus/3` |
| Output | `write/1,2`, `writeq/1,2`, `print/1,2`, `writeln/1`, `write_canonical/1,2`, `write_term/2,3`, `nl/0,1`, `format/1,2,3`, `tab/1,2`, `print_message/2` with `message_hook/3` |
| Operators | `op/3`, `current_op/3` |
| Grammars | `-->/2` with `{}/1`, `!`, `\+//1`, `->//2`, `call//1`, `phrase//1`, semicontexts and pushback lists. Both modes support `phrase/2,3` and `Name//Arity` indicators. Modern adds soft cut and module qualification for whole grammar bodies |
| Streams | `open/3,4` text and binary streams, `close/1,2`, configurable EOF actions, `current_stream/1`, `stream_property/2`, `set_stream_position/2`, current-stream selection, EOF inspection, flushing |
| Reading | term, character, character-code, and byte input/output; `read_term_from_atom/3`, `term_to_atom/2`, `atom_to_term/3`; `char_conversion/2`, `current_char_conversion/2` |
| Modules | ISO interfaces and bodies with `module/1`, `body/1`, export/import/re-export, `metapredicate/1`, reflection, and `Module:Goal`; Quintus-style declarations and explicit `use_module(library(Name))` aliases in Modern mode |
| Directives | `:- Goal`, `:- initialization(Goal)`, `:- initialization(Goal, When)` in Modern mode |
| Termination | `halt/0`, `halt/1` |

### Control and errors

In an if-then-else, a cut in the condition stays local to the condition. A cut in a
branch can discard alternatives in the enclosing clause. A goal passed to `call/1`
has its own cut scope.

```prolog
sign(N, S) :- ( N < 0 -> S = negative ; N =:= 0 -> S = zero ; S = positive ).

safe_divide(X, Y, R) :-
    catch(R is X / Y, error(evaluation_error(zero_divisor), _), R = undefined).

item(1).
item(2).
item(3).

squares(L) :- findall(S, (item(N), S is N * N), L).   % L = [1,4,9]
```

Use `catch/3` to handle Prolog errors of the form `error(Formal, Context)`. For example,
`safe_divide/3` handles division by zero and lets other errors propagate.
See the [language guide](docs/language-guide.md#control-and-errors) for error handling
and the [Part 1 ledger](docs/reference/iso-part1-conformance.md) for individual predicate
behaviour and known limits.

### Text and operators

```prolog
report(Rows) :-
    forall(member(Name-Qty, Rows), format("~w~t~12|~t~d~4+~n", [Name, Qty])).

total(Rows, Total) :- aggregate_all(sum(Q), member(_-Q, Rows), Total).

initials(Name, Initial) :- sub_atom(Name, 0, 1, _, Initial).
```

The writer uses operator priorities and inserts spacing to keep tokens distinct.
`writeq/1` adds quoting where needed. Use `write_canonical/1` or the `ignore_ops(true)`
option of `write_term/2` to see the underlying structure.

```prolog
:- op(700, xfx, likes).

fact(alice likes bob).      % read with the operator declared just above

?- fact(F), write(F).       % alice likes bob
?- write_canonical(1+2*3).  % +(1,*(2,3))
```

An `:- op/3` directive takes effect while the file is still being read, so the file that declares an
operator can use it. Operator declarations are local to the engine and respect module scope.

### Library predicates and strings

Modern provides a standard library that includes predicates written in Prolog. A
definition of `member/2` in ordinary user source replaces the library definition.

Strings are distinct from atoms. The standard order places strings between numbers
and atoms. Text predicates such as `split_string("a,b", ",", "", Parts)` also accept the
default character lists. To read double-quoted literals as strings, start Modern with
`--flag double_quotes=string` or set `DotPrologFlags` to `double_quotes=string`.
Without this initial setting, `set_prolog_flag(double_quotes, string)` raises a domain
error. StrictIso rejects the string option.

### Collecting solutions

`bagof/3` and `setof/3` group their solutions by whichever of the goal's variables are free —
those the caller can still see — and offer one group per binding of them. A variable is made
existential with `^/2`, and one occurring only under `\+` is never free, since negation proves a
goal but cannot bind anything. Both fail when the goal has no solutions, where `findall/3` returns
`[]`.

```prolog
class(peter, a).  class(ann, b).  class(pat, a).

?- bagof(N, class(N, C), L).     % C = a, L = [peter,pat] ;  C = b, L = [ann]
?- bagof(N, C^class(N, C), L).   % L = [peter,ann,pat]
```

### Definite clause grammars

DotProlog expands grammar rules into ordinary clauses at load time and on assertion.
Each non-terminal gains two arguments for the input list and its remainder. `{Goal}` escapes to a plain goal, `!` is a cut, `\+` consumes nothing, and a pushback list
rewrites the input that the rules after it will see.

```prolog
digits([D|T]) --> digit(D), digits(T).
digits([D])   --> digit(D).
digit(D)      --> [D], { char_type(D, digit(_)) }.

number(N)     --> digits(Ds), { number_chars(N, Ds) }.

?- phrase(number(N), "427", Rest).   % N = 427, Rest = []
```

`phrase/2` and `phrase/3` walk the control constructs themselves, so a body assembled at run time
works as well as one written as a rule. A rule asserted with `assertz/1` is translated too.

### Streams

Text streams carry terms and characters. Binary streams carry bytes. On a console,
`read/1` can return as soon as it reads a complete term ending in a full stop. An
incomplete term at EOF raises `syntax_error(unexpected_end_of_file)`. An input stream's
`eof_action(error|eof_code|reset)` controls subsequent reads.

`read_term/2,3` validates options before reading. `write_term/2,3` supports `quoted`,
`ignore_ops`, `numbervars` and `variable_names`. The maximum compound arity is 255.
See the [processor characteristics](docs/reference/iso-processor-characteristics.md)
for [float input limits](docs/reference/iso-processor-characteristics.md#float-input-limits),
character conversion and other implementation details.

```prolog
main :-
    read_term(T, []),
    ( T == end_of_file -> true
    ; format("got ~q~n", [T]), main ).

?- with_output_to(atom(A), write(1+2)).      % A = '1+2'
?- setup_call_cleanup(open('data.pl', read, S), read(S, T), close(S)).
```

`Machine.Output` remains what an embedding host sets, and it is `user_output` specifically — a
program that redirects itself with `set_output/1` or `with_output_to/2` cannot detach the host from
the stream it handed in. `halt/0` flushes and closes whatever the program opened.

### Modules and meta-calls

A standard module has an interface followed by zero or more, possibly non-contiguous bodies. The
interface owns exports, re-exports, metapredicate declarations, and the initial operator,
character-conversion, and flag state for every body.

```prolog
:- module(shapes).
:- export(describe/1).
:- end_module(shapes).

:- body(shapes).
describe(N) :- helper(N).        % shapes' own helper/1
helper(N) :- write(area(N)).
:- end_body(shapes).
```

```prolog
:- module(drawing).
:- export(draw/1).
:- end_module(drawing).

:- body(drawing).
:- import(shapes, describe/1).
draw(N) :- describe(N).
:- end_body(drawing).

?- drawing:draw(4).              % area(4)
?- shapes:helper(9).             % area(9), explicit qualification
```

In either mode, call an ISO export by importing it or qualifying the goal. The Modern
`module/2` extension still gives its first export of a free name a plain alias.
A goal that is only known at run time carries its module and is resolved when called, so a
closure handed to a metapredicate finds the predicate it meant. `:- metapredicate(run(:))` both
declares and exports a Part 2 metapredicate. `current_module/1`, `current_predicate/1`, and
`predicate_property/2` inspect the calling module's visible database. Modern mode
also retains the compatibility declarations `module/2`, `use_module/1,2`, and `meta_predicate/1`.
StrictIso rejects those spellings in favor of the standard interface/body representation.

The loader resolves static calls. At run time, the engine uses module information
for dynamic calls, predicate lookup and Prolog reflection.

A control term assembled at run time and passed to `call/1` is lowered to VM bytecode through the
same control-construct compiler used for source clauses. Its cut is transparent within that
meta-called goal and opaque to the caller, as ISO specifies.
A non-callable term in a compiled clause body remains a catchable runtime error
if execution reaches it.
`call/2..8` checks the arity of the resulting goal. Arity 255 is supported and 256 raises the
catchable `representation_error(max_arity)`.

### ISO conformance

DotProlog aims to conform to ISO/IEC 13211-1:1995 with Technical Corrigenda 1–3,
ISO/IEC 13211-2:2000 modules, and ISO/IEC TS 13211-3:2025 definite clause grammars. `StrictIso`
is the opt-in conformance profile. Support remains partial.

The pinned independent Logtalk inventory has 762 executable cases and one audit-only declaration.
Managed bytecode, [direct IL](docs/reference/iso-part1-conformance.md#managed-direct-il),
generated C#, both generated/consulted call directions, the generated NativeAOT matrix
and the standalone consulted NativeAOT gate exercise the executable subset.
The repository's 604-case fixture runs in both modes with `double_quotes=codes`.
Parts 2 and 3 have focused coverage.
See [COMPATIBILITY.md](COMPATIBILITY.md), the
[Part 1](docs/reference/iso-part1-conformance.md) and
[Parts 2 and 3](docs/reference/iso-parts2-3-conformance.md) ledgers, and the
[conformance tracker](docs/reference/iso-conformance-tracker.md).

## Diagnostics

The diagnostic prefix identifies which component reported the issue.

| Prefix | Component |
|---|---|
| `DPL0xxx` | Lexer and reader |
| `DPL1xxx` | Compiler and loader |
| `DPL2xxx` | Contracts, shared mappings and code generation |
| `DPL3xxx` | Source linter |
| `DPL4xxx` | C# source generator for foreign predicates and CLR imports |

For example, the reader reports a missing full stop with a file, line and column.

```text
hello.pl(4,12): error DPL0005: Expected '.' to end the clause but found 'b'.
```

## Building from source

Install Git, [a supported .NET SDK](#starting-a-project) and the .NET 10 runtime.
Clone the repository, build the solution and run the default .NET tests.

```sh
git clone https://github.com/kidoz/dotprolog.git
cd dotprolog
dotnet build DotProlog.slnx
dotnet test --solution DotProlog.slnx --no-ansi
```

For formatting, Python checks, documentation, build and tests, install
[just and uv](#common-tasks) and run `just check`. The [NativeAOT integration tests](#how-it-executes)
are opt-in. See the [contributor guide](docs/contributing.md) for other checks.

## Repository layout

| Path | What it is |
|---|---|
| `src/DotProlog.Syntax` | Lexer, ISO operator table, operator-precedence reader, diagnostics |
| `src/DotProlog.Runtime` | Tagged terms, heap, trail, choice points, bytecode VM, builtins |
| `src/DotProlog.Compiler` | Clause analysis, source linting, bytecode lowering, consult and embedding API |
| `src/DotProlog.CodeGen.CSharp` | `.dpli` contract reader, facade and entry-point generators, and the Prolog-to-C# predicate emitter |
| `src/DotProlog.CodeGen.IL` | Direct managed PE/IL emission and static program installation |
| `src/DotProlog.Compiler.Cli` | Standalone `plc` compiler and NativeAOT publishing driver |
| `src/DotProlog.Build.Tasks` | MSBuild tasks for code generation and package validation |
| `src/DotProlog.Foreign.SourceGenerator` | Generates registrations for C# predicates and bindings for CLR imports |
| `src/DotProlog.Sdk` | The `DotProlog.Sdk` MSBuild SDK package |
| `src/DotProlog.Templates` | `dotnet new prolog-console`, `prolog-lib`, and `prolog-test` |
| `src/DotProlog.Testing` | Microsoft.Testing.Platform host for Prolog tests |
| `src/DotProlog.Tool` | The `dotnet prolog` command |
| `src/DotProlog.Packages` | Package resolution, lock files, cache and policy checks |
| `src/DotProlog.Packages.Cli` | The standalone `propack` tool |
| `src/DotProlog.LanguageServer` | Language server for editor integration |
| `src/DotProlog.VSCode` | VS Code extension |
| `tests/` | Unit tests per component, plus end-to-end execution tests |
| `benchmarks/` | BenchmarkDotNet suite for the reader, compiler, and engine |
| `docs/` | Diátaxis documentation, built with MkDocs |
| `samples/HelloProlog` | The Hello World sample |
| `samples/PricingRules` | A `.dplproj`: Prolog rules plus their `.dpli` contract |
| `samples/PricingConsole`, `samples/PricingFSharp`, `samples/PricingVisualBasic` | C#, F#, and VB apps referencing it |
| [`samples/MultilingualShop`](docs/how-to/multilingual-shop.md) | C# requests a quote from Prolog rules that call F# and VB.NET |
| `samples/GreetingApp` | A Prolog application built from a `.dplproj` |
| `samples/GreymereAdventure` | A complete fantasy text adventure written in Prolog |
| `samples/PricingTests` | Prolog tests in a `.dplproj`, run by `DotProlog.Testing` |
| `samples/TextGrammar` | A `.dplproj` whose DCGs walk double-quoted text as characters |
| `samples/NaturalLanguage` | Natural-language parsing and question answering over character lists |
| `samples/PortablePackages` | Transitive dependencies shared across Prolog engines |
| `samples/AotAcceptance` | The NativeAOT acceptance sample |

## Common tasks

Run these [just](https://just.systems/) recipes from the repository root.
For documentation and Python checks, install [uv](https://docs.astral.sh/uv/)
and run `uv sync --locked`. The repository pins Python 3.15 in `.python-version`
and locks the documentation and development dependencies in `uv.lock`.

```console
just build             # build DotProlog.slnx
just test              # run the default .NET solution tests
just hello             # run samples/HelloProlog/hello.pl
just format            # format all C# with CSharpier
just format-check      # fail if anything is unformatted
just lint-python       # lint Python tool scripts with Ruff
just typecheck-python  # type-check Python tool scripts with mypy
just docs              # build the MkDocs site with strict link validation
just docs-serve        # preview the documentation with live reload
just check             # format-check + Python checks + docs + build + test
just run FILE.pl       # consult and run a Prolog file
just bench '*'         # run the benchmark suite
```

See the [justfile](justfile) for the underlying `dotnet` and `uv` commands.

## Releasing

The [release inventory](tests/Integration/verify-release-assets.py) checks 12 NuGet packages
and six symbol packages for each main release.

| Purpose | Package IDs |
|---|---|
| Libraries and tests | `DotProlog.Runtime`, `DotProlog.Syntax`, `DotProlog.Compiler`, `DotProlog.Testing` |
| Build and templates | `DotProlog.Sdk`, `DotProlog.Templates` |
| Standalone compiler | `DotProlog.Compiler.Cli` |
| CLI pointer | `DotProlog.Tool` |
| Native CLI implementations | `DotProlog.Tool.linux-x64`, `DotProlog.Tool.osx-arm64`, `DotProlog.Tool.win-x64` |
| Portable CLI fallback | `DotProlog.Tool.any` |

For local packaging, `just pack` **deletes and recreates `artifacts/`** and writes
`SHA256SUMS`. The release workflow separately packs the platform-specific tools on
their target operating systems and the portable fallback. Propack and the VS Code
extension have independent release schedules.

Before tagging, check that [CI](.github/workflows/ci.yml) passed for the intended commit,
including the independent ISO comparisons on Linux. Match the `v<version>` tag to
`VersionPrefix` in [Directory.Build.props](Directory.Build.props) and add a dated heading
and link for that version in the [changelog](CHANGELOG.md).

Pushing the tag starts the [release workflow](.github/workflows/release.yml). It checks
the build and tests on Linux, Windows and macOS, verifies packaged .NET 10 and .NET 11
consumers, and attaches the binaries, packages, checksums and software bill of materials
to a GitHub release. The publication job uses the `release` environment and NuGet trusted
publishing with `NUGET_USER`. It pushes the CLI pointer last and checks installation from
NuGet.org.

If the GitHub release already exists but NuGet publication failed, run the workflow
manually with product `dotprolog` and the version number without the `v` prefix.
It verifies and publishes the existing assets.

## Licence

MIT — see [LICENSE](LICENSE).

Author: Aleksandr Pavlov &lt;ckidoz@gmail.com&gt;
