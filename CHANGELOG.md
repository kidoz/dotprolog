# Changelog

DotProlog and the standalone Propack tool have independent release schedules.
Headings with a version number alone refer to DotProlog. Propack headings include the tool name.
The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- VS Code runs and debugs Prolog files and `.dplproj` projects. **DotProlog: Run File**
  and **Run Project** run in a task terminal; **Debug Project**, **Debug Current File**
  and the editor play menu start a debug session. Project launches evaluate MSBuild
  sources, flags and language mode; pressing F5 in a helper module starts its enclosing
  project, and the workspace remembers the chosen startup project. Build, rebuild, clean
  and restore tasks are available through **Tasks: Run Task**.

- The VS Code source debugger supports line, conditional, hit-count, logpoint, predicate
  and exception breakpoints. It shows call stacks, clause variables, inline values,
  expandable compound terms, live choice points and dynamic clauses. Step Into, Step Over,
  Step Out, Continue, Pause and the step-to-clause, solution, failure and backtracking
  commands stop at source points. **DotProlog: Trace Predicates** logs source calls, head
  matches, exits, cuts, failures, retries and uncaught exceptions. Program input can come
  from the Debug Console, an integrated terminal or a redirect file; `cwd`, `env` and
  `justMyCode` configure each launch. Source debugging covers the bundled bytecode engine;
  compiled SDK, direct IL and NativeAOT targets use the compiled debugger described below.

- The language server host adds `--run-file`, `--repl` and `--debug-adapter` modes.
  `SourceDebugger` instruments file-backed bytecode with source points, variable slots,
  clause exits and uncaught exception observation while ordinary runs and normal compiled
  builds keep their existing optimizations.

- Compiled SDK executables, directly emitted IL programs and NativeAOT applications can be
  debugged from VS Code. `-p:DotPrologDebug=true` for SDK builds and `plc --debug` for
  direct IL builds retain a versioned map of source points, return addresses, exits and
  initialized variable slots. Instrumented executables run normally and start the debug
  adapter only with `--debug-adapter`. Debug IL keeps one block per instruction; normal
  builds retain their existing block fusion and other optimizations. **Debug Compiled
  Project**, **Debug File as Direct IL**, **Debug NativeAOT** and the corresponding launch
  `target` settings build and launch these targets from the editor, using the bundled
  `plc` compiler where needed. **Debug Prolog and .NET** also attaches Microsoft's C#
  debugger before Prolog initialization; the Prolog and C# sessions share one process and
  each owns its stepping and variables. Managed attach requires the C# extension and is
  unavailable in NativeAOT. NativeAOT builds keep the embedded Prolog debugger. Debug
  builds retain absolute source paths and named variable slots, so distribute builds made
  without the debug option. The shared debug adapter now lives in `DotProlog.Compiler`,
  and VS Code 1.91 uses an inline adapter to avoid a late exit notification.

- VS Code opens a Prolog REPL with **DotProlog: Open REPL** and **Consult Current File**.
  Execute a selection with **Shift+Enter** or the goal under the cursor with **Ctrl+Enter**.
  The REPL enumerates solutions, recalls history, completes predicate names and accepts
  `:reload`, `:clear` and `:quit`. Consulting a file or project leaves its initialization
  goals pending until they are run.

- VS Code Test Explorer discovers zero-argument `test_*` predicates and runs, debugs or
  collects line coverage for each test from CodeLens or the Testing view. Each test starts
  in a fresh process. Failed goals, failed initialization, halts and exceptions fail the
  test, and run and coverage sessions time out after 60 seconds. The language server test
  runner checks initialization and the requested test arity and reports visited source
  lines for coverage.

### Fixed

- `plc --aot`, the language server and VS Code now look up `dotnet` only in absolute
  directories on `PATH`. Previously, the host could select a program in the project
  directory. Explicitly configured executable paths still work.

## [0.20.0] — 2026-12-20

### Added

- Generated ISO property tests cover 26 families of Prolog programs,
  including streams, positions, redirection, term files, operators,
  reader flags, atoms, numeric conversions, floats, bit operations,
  ordering, database updates, modules and DCG rules. The models predict
  answers in order and support shrinking and frozen regression replays.

- Resource recovery tests check `resource_error(memory)` handling for
  stack, heap, trail and choice-point limits in both language modes on
  bytecode, direct IL, generated C# and NativeAOT. Optimization tests
  compare indexed and unindexed lookup and fused or linear direct IL
  against the indexing model.

- `just iso-random` samples distinct 32-bit property seeds reproducibly
  and runs them in separately replayable batches. `just iso-audit` runs
  the complete local campaign, including the execution tests, randomized
  and SWI-Prolog comparisons, mutation campaigns and mapped coverage,
  then builds an offline dashboard. `just iso-audit --verify DIRECTORY`
  rechecks saved evidence without running the engines.

- Modern projects can select individual overloads with `PrologClrImport`.
  VS Code discovers methods in referenced assemblies, previews contract and
  project edits and opens verified local C#, F# and VB.NET implementations.
  New mappings cover signed and unsigned integers, `single`, exact `decimal`,
  GUIDs, dates, times, timestamps with offsets and durations.

- `dotnet prolog restore --offline` verifies an existing lock, local sources,
  cache and policy without fetching packages.

- Modern Prolog projects can call public static methods in referenced .NET
  libraries through `clr_import/4` in a `.dpli` contract. The SDK checks
  scalar, text, array, read-only list and record signatures at build time and
  generates direct calls. Compound terms can map to C# records, F# records and
  VB.NET classes. Modern typed exports accept and return these classes, including
  nested records and lists, and support string terms alongside atoms.
  Declare a mapping once with `clr_record/4` and reuse it as `record(Name)`
  in imports, exports and nested fields. A `.dplmap` file shares declarations
  across modules in one project. Use `dotnet prolog lint --mapping FILE` to
  check shared declarations alone or with contracts.

- Both CLI lint profiles and SDK façade generation now report `DPL3056` at
  incompatible inputs to imported CLR methods, including calls in other files
  and nested fields in shared records.
- VS Code suggests matching variables, record constructors and literals for
  imported CLR arguments, including nested fields and collection elements.
  Open an imported predicate's completion details to inspect the same record
  inputs and results as in its hover before inserting the call.
  Named record suggestions show the CLR type and the number of constructor
  uses across parsed Prolog clauses. In `.pl` files, variables, constructors,
  `[]` and discarded results preview the expected record or collection element
  with field order, Prolog and CLR types, and nested mappings.
  Signature help for a named record shows the constructor use count below
  the CLR type. The active field shows its mapped property, type and live
  reference count, including unsaved edits. Fields containing records also
  preview the nested layout, including elements of lists and arrays.
  Go to Definition on a constructor in a typed import or export opens its
  `clr_record` declaration in the corresponding `.dpli` or `.dplmap` file.
  On an argument, it selects the property name in `field/2`, including for
  inline records and records nested inside collections.
  Hovering over the constructor shows the CLR type and its properties in
  argument order, including for inline mappings.
  Inlay hints display the property name beside each argument without
  changing the Prolog source. Each label links to the property's declaration
  and shows the Prolog and CLR types and live reference count on hover.
  Find All References on a mapped property or any of its constructor arguments
  selects all arguments for that property across Prolog files. Hover over a
  constructor argument or the property declaration to see the qualified CLR
  name, Prolog and CLR types, and reference count. Both hovers and the
  inlay hint preview the same nested fields as signature help.
  Click the CodeLens count above the property to open those arguments.
- VS Code shows clickable Prolog call counts above resolved `clr_import`
  and `clr_export` declarations in the selected project. Hover over the
  declaration, clause head or call to see the same count with the CLR signature.
  The hover also shows the fields of record inputs and results, including
  nested records and collection elements.
- VS Code shows separate clickable counts above shared and local `clr_record`
  declarations for `record(Name)` references and Prolog constructor uses.
  Hover over the mapping name or functor in `clr_record`, a `record(Name)` use
  or a mapped Prolog constructor to see both counts, even with CodeLens disabled.
  Press **Shift+F12** on a constructor in Prolog source to find all constructors
  bound to the same named mapping.
- The editor, CLI lint and SDK builds suggest visible CLR signatures with
  `DPL3057` when a call has too few or too many arguments. Each signature
  includes the final argument for the method result. When only that argument
  is missing and the import is unambiguous, VS Code Quick Fixes can discard
  the value with `_` or capture it in a fresh variable such as `Result`.

- The `MultilingualShop` sample uses Prolog to check stock through F# and price
  orders through VB.NET. A C# console calls both rules using shared C# records.

- In project mode the language server checks `.dpli` contracts and shared
  `.dplmap` files, recognizes imported predicates and refreshes diagnostics
  in dependent files when a mapping changes. It also completes CLR directives
  and record names and provides definitions and references for mapped records.
  Record name suggestions in `.dpli` and `.dplmap` show separate counts for
  mapping references and Prolog constructor uses, including unsaved edits.
  Their documentation previews the record layout, field types and nested
  mappings before insertion.
  The Outline view groups CLR imports and exports by module and fields by record.
  Go to Definition follows exports to Prolog clauses and imported calls to
  `clr_import/4`. Find All References links both sides of each binding.
  Predicate hover shows the declared static method or generated facade signature,
  argument modes, CLR types, determinism and contract location.
  Completion shows each visible CLR import's static signature and Prolog call
  count, including unsaved edits. Editors with snippet support also offer
  argument placeholders.
  Signature help highlights the active Prolog argument, shows its CLR type
  and lists the Prolog call count for each matching overload.
  Record inputs and return values include a field layout preview, including
  nested records and records in lists and arrays.
  The language server reports `DPL3056` on incompatible CLR inputs, including
  out-of-range integers, malformed lists and nested record fields.
  Hover shows the declared CLR type, Prolog functor, fields, nested mappings
  and source location for shared and local records.
  Rename Symbol updates a shared record declaration and its uses together
  after checking for conflicts across the selected project.

### Changed

- Predicate calls read the entry address once. Indexed calls and
  retries skip the search for another match after selecting the
  last clause.

- Reloading a Prolog file allocates less memory when checking the
  replacement against existing predicates and module declarations.
  Validation scans the predicate table once and reuses the ranges of
  defined predicates to estimate shared names and copy signatures in
  order. It includes builtins registered anywhere in the symbol table.
  The first reload uses less temporary memory when many predicates
  have isolated IDs. As the range list grows, validation keeps earlier
  entries in place and allocates space only for new ranges.
  Validation reuses matching declaration properties until a predicate
  needs its own mutable metadata.
  Modules create their default reader settings only when needed.

- Loading Prolog source uses one fewer lookahead token per reader and
  skips character conversion when the mapping table is empty.

- Preparing the bundled libraries allocates about 100 KiB less on
  macOS Arm64 for the first engine in each language mode. The public
  reader continues to return complete rules with source spans.

- Engines reuse compiled bootstrap and standard library code within
  each language mode. Storing the bundled bytecode in 16-bit words
  saves about 54 KB per mode compared with a 32-bit cache copy.
  Later engines allocate about 47 KB less at startup on macOS Arm64
  and keep their own writable code and predicate definitions.

- New engines reserve 512 fewer bytecode words, saving 2 KiB at
  startup. Programs that peak between 32,257 and 32,768 words
  now grow their buffer one step earlier.

- Engines allocate the unification and callable validation stacks
  on first use, saving 4,144 bytes at startup on macOS Arm64. Each
  stack that grows past 48 cells allocates 528 extra bytes once.

- Engines allocate the term heap on first use, saving about 66 KB at
  startup on macOS Arm64. Growing past 3,072 cells in small steps can
  allocate about 30 KB more on the first run, or 45 KB with early
  occurs checks.

- Engines allocate the environment stack on the first frame, saving
  about 66 KB at startup on macOS Arm64. Growing past 1,024 cells
  in small steps can allocate about 10.6 KB more on the first run.

- Engines allocate the choice-point stack on first use, saving about
  49 KB at startup on macOS Arm64. Searches with more than 32 live
  choice points can allocate about 3.9 KB more on their first run.

- Engines allocate the trail on the first reversible change. This saves
  about 16 KB at startup on macOS Arm64. Searches that exceed 256 live
  trail entries can allocate about 1.3 KB more on their first run.
- Engines allocate space for saved arguments when backtracking first
  requires it. This saves about 33 KB at startup on macOS Arm64.
  Deep searches can allocate up to 2.6 KB more on their first run.

- Engines allocate the occurs-check buffers on the first check of a
  compound term. This saves about 35 KB at startup on macOS Arm64.

- Registering builtins allocates about 28 KB less per engine and
  validating a reload allocates about 30 KB less on macOS Arm64.

- The compiler uses a small local buffer to scan branch variables and
  tracks disjunction exits in the bytecode as it builds it. Warm engine
  construction allocates about 31 KB less on macOS Arm64.

- Resolving conjunctions, disjunctions and conditionals reuses unchanged
  goals without building a temporary list. Warm engine construction
  allocates about 34 KB less on macOS Arm64.

- The module catalog allocates clause lists only when needed and reserves
  space for declarations when checking a reload. Warm engine construction
  allocates about 10 KB less on macOS Arm64.

- The loader stores the first two clauses of each predicate together and
  avoids creating callbacks for dependency loading. Warm engine
  construction allocates about 97 KB less on macOS Arm64.

- The clause compiler reuses temporary storage when building nested
  arguments. Warm engine construction allocates about 48 KB less on
  macOS Arm64.

- New engines reserve space for builtin and library symbols, saving about
  57 KB per engine on macOS Arm64. Atom and functor IDs are unchanged.

- The loader reserves space for predicates and builds first-argument
  indexes directly in arrays. Together these changes save about 91 KB
  per engine on macOS Arm64.

- Engine startup and source loading allocate less memory by reusing the
  clause compiler within a source unit and keeping a single list of
  resolved clauses per predicate. Directives still see clauses in source
  order.

- New engines allocate about 803 KB less memory up front. The heap,
  environment stack and choice-point stack grow as needed. A deep query
  can allocate more on its first run, and the engine keeps the enlarged
  buffers for later calls. Configured memory limits still apply.

### Fixed

- Reader diagnostics at end of input now point to an empty range at the
  end of the source. Previously the range extended one character past it.
- Package restore compares shared dependencies by resolved source across
  manifests. It accepts different relative paths to the same package and
  rejects conflicting sources during resolution and locked restore.
- Bundled packages can declare their own modules. Git dependencies can
  select non-default branches by short name. Restore rejects a root
  manifest that excludes its default engine.

## [Propack 0.18.0] — 2026-12-19

Propack 0.18.0 keeps schema 1. Run `propack restore --locked` to verify an existing lock.
If two parents selected different sources for the same dependency, choose one source
in both manifests and run `propack update`.

The reader accepts project-relative local paths and the parent-relative paths written by
DotProlog 0.18.0 and 0.19.0. Those older consumers can reject newly written transitive paths
when the directories differ. Use a matching DotProlog toolchain for these graphs.

### Added

- `propack check` verifies the lock and applies local advisories and license rules from
  `propack.policy.json`. Advisories can match versions, ranges and tree hashes. Restore,
  update, tree and run apply the same rules. The standalone 0.17.2 tool ignored this file.
- `propack restore --offline` verifies a lock against the existing cache, local sources and
  policy without fetching packages, reading the catalog or writing a lock.

### Fixed

- Shared dependencies resolve to one source across all declaring directories. Different
  relative paths to the same source now work. Different sources with the same relative
  spelling produce a conflict, including during locked restore.
- A bundled child can export its own modules. Its source files remain covered by the
  parent snapshot and are checked against the child's manifest.
- Git dependencies can select non-default branches by short name. The lock pins the
  resolved commit until an explicit update.
- Restore rejects a root application that excludes its own default engine.

### Changed

- Git and ZIP packages can use relative path dependencies inside their verified snapshot.
  Imported dependencies cannot select arbitrary local sources.
- Pinned HTTPS archives can follow up to five HTTPS redirects. ZIP extraction limits actual
  extracted bytes and compression ratios. New caches on Linux and macOS are private to the owner.
- Tool lookup uses absolute PATH entries. Programs launched with `propack run` inherit
  the console streams.

## [0.19.0] — 2026-12-18

### Added

- Documented all 15 additional Modern operators, the `spacing/1` write
  option, callable `(^)/2`, `sumlist/2`, and the behavior of strings and
  rationals in stored clauses and arithmetic.

- `dotnet prolog lint --enable-rule DPL3055` warns about numeric goals in ordinary rules,
  grammar braces and explicit calls. It checks the first argument of predefined
  `call/1` through `call/8` and grammar `call//1`, plus the goals in `once/1` and `catch/3`.
  Both modes check grammar bodies in `phrase/2`, `phrase/3` and grammar `phrase//1`,
  including braced goals. Numeric terminals are data.
  It follows generator goals in `findall/3`, `bagof/3` and `setof/3`, including leading
  existential qualifiers in `bagof/3` and `setof/3`. Modern also checks `findall/4`,
  `call_cleanup/2`, `setup_call_cleanup/3` and the generators in `aggregate/3,4` and
  `aggregate_all/3,4`. Other Modern checks cover both goals in `forall/2`, the first
  argument of `call_nth/2`, `countall/2`, `ignore/1` and `not/1`, and the second
  argument of `with_output_to/2`, `freeze/2` and predefined `^/2`. Modern also flags numeric closures in
  `maplist/2` through `maplist/8`, `foldl/4` through `foldl/6`, `include/3`, `exclude/3`,
  `partition/4`, `predsort/3` and `map_assoc/2,3`. The warning is off by default.

- The managed direct IL conformance suite runs all 762 executable cases in the pinned
  Logtalk inventory. Linux CI compares its per-case results with consulted bytecode.

- `MachineLimits` (`MaxHeapCells`, `MaxStackCells`, `MaxTrailEntries`, `MaxChoicePoints`) on
  `Machine.Limits` and `PrologEngine.Limits` lets hosts bound per-call execution areas. Each bound
  is optional and defaults to `Array.MaxLength`; crossing one raises catchable ISO
  `resource_error(memory)`.

- `dotnet prolog lint --include-root DIR` widens the directory inside which `include/1` is
  followed. By default an include is followed only inside the directory that holds every named
  source, and the language server uses the directory of the project.

- `PrologEngine.SourcesRead` lists every file a consult read, directly or through `include/1`.

- A package policy advisory may give a `versions` range, such as `>=1.0.0 <1.4.2`, beside or
  instead of a single `version`. The policy schema stays 1. A policy that uses the range is
  rejected by propack versions released before it.

### Changed

- File consults now use a pooled decoding buffer for sources up to
  1 MiB. An engine can reuse a large source string after rereading the
  file and comparing its entire contents. Reloads still validate the
  program and run its directives. Use `--measure-reload-gc` in the
  benchmark project to compare fresh and reused engines.

- The reader reuses the empty stack that tracks full buffers across
  reads. This saves 176 bytes on repeated reads of 3,072 facts and
  608 bytes at 20,000 facts. Some first reads allocate slightly more.

- The reader now keeps up to 32 clauses in local storage and rents
  smaller blocks for medium-sized programs. This reduces first-read
  allocations for small files and the ISO conformance suite.

- The reader now collects clauses in reusable buffers and returns an
  array sized to the parsed program. This reduces allocations on
  repeated reads, especially for files with many clauses.

- The lexer now keeps two recently used spellings in each cache bucket.
  This reduces duplicate strings when names collide and keeps the
  per-read limit at 128 spellings.

- The reader now stores the argument of `f(a)` in the same read-only
  collection as a prefix operator's operand. This saves 8 bytes per
  one-argument compound on the measured 64-bit runtime.

- The reader now stores the arguments of `f(a,b)` in the same read-only
  pair as binary operators and list cells. This saves 8 bytes per
  two-argument compound on the measured 64-bit runtime. The compiler
  can copy these pairs without allocating an enumerator.

- The reader now saves 40 bytes per three-argument compound, 32 bytes
  for four arguments and 56 bytes for five or more on the measured
  64-bit runtime.

- The reader now reuses temporary storage when checking term depth.
  The nesting limit and the location reported for a depth error stay
  the same.

- The source reader now marks clauses that contain double-quoted
  literals. The loader can skip the search for literals and convert
  them using the settings in effect for each clause.

- Reloading a named source now reuses the quoted-text conversions made
  during validation when both passes share the same parse and reader
  settings. A later reload uses the settings then in force.

- Compiling ordinary source clauses and directives now skips a second
  scan for double-quoted text. Runtime compilation and multifile predicates
  still accept raw syntax from the host.

- First-argument indexing now reuses the normalized clause head from the
  compiler. This avoids scanning static and dynamic clauses again and
  converting quoted text twice in host-supplied multifile clauses.

- Scanning a term for double-quoted text now keeps up to eight pending
  compounds in a local buffer. Larger traversals still grow as needed.

- Reloading a named source now reuses the clauses parsed during validation
  when the live reader has no module or include state to rebuild. The
  engine still compiles against the live program and runs directives once.

- The first reload of a named source can now reuse unchanged indexed
  clauses from the initial load. A suspended call still sees the original
  alternatives when other clauses change.

- A new engine reserves bytecode space for the bundled libraries up front.
  Reloading a source file reuses a temporary buffer while checking the
  replacement. The running program keeps its own bytecode.

- Reading large programs allocates fewer strings for repeated token
  spellings. When compiling a clause head, the compiler now queues only
  the nested structures still waiting to be matched. A long list of atoms
  needs just one queue entry.

- Resolving source paths allocates less memory in large directories.
  The loader compares file names directly in the directory listing
  and skips unrelated entries without building their full paths.

- Source loading now resolves a file's canonical path once per request.
  Checking and publishing a replacement share that identity. Diagnostics
  and relative imports still use the name supplied by the caller.

- Checking a replacement source file now starts with a smaller private
  heap and allocates execution stacks only on demand. Large dynamic
  clauses can still grow the heap during validation.

- Loading and reloading Prolog source allocates less memory. The reader
  now saves one operator snapshot after installing defaults or copying a
  table. Individual `op/3` updates still preserve the definitions seen by
  an active `current_op/3` enumeration.

- Compiling a host query allocates less memory. The lexer builds a
  conversion buffer only for tokens that change. The reader stores
  binary operands together and checks long lists and goal sequences
  without stacking every earlier element. It also reuses temporary
  buffers for lists and operator chains. The compiler reuses the
  variable table when assigning slots.

- `PrologQuery.Solutions()` and `FirstOrDefault()` share the variable names
  of a compiled query across answers. Reading a named value no longer
  requires a separate dictionary for each solution. Query compilation
  reuses parsed variables, and wide queries use a compact lookup table
  when the names fit. Saved answers remain valid after backtracking and
  engine disposal.

- In both modes, runtime term input, `number_chars/2` and `number_codes/2` now raise
  `representation_error(max_float)` for positive float overflow and
  `representation_error(min_float)` for negative overflow. Modern's `atom_number/2`
  and `number_string/2` follow the same rule. Programs catching the former
  `syntax_error(float_overflow)` should update their handlers. Source diagnostics
  and arithmetic overflow errors are unchanged.

- Modern now starts with `char_conversion=on` and raises `domain_error(prolog_flag, Flag)`
  for unknown flag names, just like StrictIso. Programs that use `double_quotes=string`
  must opt in at startup with the Modern host, project or CLI override.
- ISO module exports require an import or a qualified call in both modes. The Modern
  `module/2` extension keeps its plain aliases. A .NET host can still bind a unique export.
- A declared infix or postfix operator such as `r3` takes precedence over Modern rational
  syntax in `1r3`. Standard term order places rationals after all integers. Arithmetic
  comparisons still compare numeric values.

- `StrictIso` now preserves the processor's implementation-defined characteristics instead of
  selecting a second dialect. Both modes start with `double_quotes=chars` and Unicode scalar
  characters. Code-list source should select `double_quotes=codes` explicitly.

- Strict extension predicate names follow ordinary ISO procedure semantics: an unreplaced name is
  undefined and follows `unknown`, while static, dynamic, asserted, module, and grammar definitions
  may use the name. Implementation-specific directives, controls, flags, options, and syntax remain
  rejected. Strict module exports no longer create unqualified user aliases; generated .NET façades
  bind uniquely exported module predicates explicitly.

- ISO conformance corrections cover unknown-procedure `retractall/1`, predicate-indicator errors,
  bound-term `=../2` list validation, fixed-flag permission errors, and negative non-terminal
  arities. All 71 recorded findings in the conformance tracker now have focused regressions. The
  compatibility documentation declares ISO conformance as an explicit product goal without claiming
  independent certification or correctness for every program.

- Module procedure keys no longer collide with ordinary colon-bearing atoms or leak through
  reflection and errors. Module database errors use source culprits, qualified meta-calls validate
  the whole goal before side effects, and direct exports reject imported or undefined procedures.
  StrictIso rejects reserved `$` implementation predicates while trusted module helpers continue to
  execute through an internal resolved-call path.

- Non-seekable binary inputs report `reposition(false)` and reject `reposition(true)`. Static grammar
  rules and runtime `phrase/2,3` now agree on qualified non-terminals: StrictIso uses the literal
  Part 3 expansion, while Modern retains qualification as a documented grammar extension.

- `.dplproj` builds treat the files the Prolog sources read as inputs: the targets of `include/1`,
  `ensure_loaded/1`, `use_module/1,2`, and library aliases. Editing an included file regenerates
  the program, and an unchanged build still skips generation.

- A source that another source of the project includes or loads is compiled once, in either item
  order and however the include spells its name: with or without `.pl`, in another directory of the
  project, in another letter case where the volume does not tell them apart, or through a directory
  that is a symbolic link. `include/1`,
  `use_module/1`, and `ensure_loaded/1` each used to define it twice, in either order. To order
  the sources, a build with more than one of them loads them once more into an engine of their own.

- `memberchk/2` follows SWI-Prolog. It is `member/2` committed to its first answer: an open tail
  is accepted and bound, and a search that runs off the end of an improper list raises
  `type_error(list, Tail)` where it used to fail silently.

- The reader's 512-level term-depth limit (`DPL0012`) now counts genuine nesting rather than spine
  length: lists, quoted text under `double_quotes`, goal sequences, disjunctions, if-then-else
  ladders, and indicator lists of any length are read, lowered, compiled, and linted iteratively. A
  term a running program asserts or meta-calls may nest control constructs at most 512 deep
  (raising `resource_error(stack)` past the limit), while conjunction and disjunction chains,
  if-then-else ladders, runtime-asserted grammar rules, and module-qualified clauses follow their
  spines iteratively instead of counting each link. Terms built at run time keep no depth limit as
  data. Very large single-clause literals or modules still grow the emitted method frame in the
  direct-IL and generated-C# backends, unlike the bytecode machine.

- A host enumeration that is abandoned without `Dispose` gives the engine up when the enumerator is
  collected, so a forgotten enumerator no longer keeps an engine unusable for good. Disposal still
  releases it at once.

- A file is loaded once per consult, also when it is reached again through its own import chain.
  An `initialization/1` goal calls the predicates of the module that declares it. Consulting a file
  again replaces the dynamic clauses its earlier load added. A `double_quotes` directive governs
  only its own file, also across the files that file loads. A file is one file to the loader
  however a program spells its name: in another letter case on a volume that does not tell them
  apart, such as a Windows drive or the usual macOS volume, or through a directory that is a
  symbolic link. `ensure_loaded/1`, a second `consult/1`, and the dynamic clauses a file added
  follow the file and not the spelling. Diagnostics keep showing the name as it was written.

- A file the process cannot load is a `PrologException` carrying `existence_error(source_sink,
  Path)`, `permission_error(open, source_sink, Culprit)`, or `system_error`. `:- dynamic` on a
  static or built-in procedure is load diagnostic DPL1005, and an empty module name is DPL1008.

- `plc --rid` accepts a letter followed by letters, digits, dots, and hyphens, at most 64
  characters. Anything else exits 64 without echoing the value. `plc --aot` passes
  `-noAutoResponse` to `dotnet publish`, so no `Directory.Build.rsp` is read from the output
  directory or above it.

- `.dpli` contracts report DPL2016 for an export whose emitted method name is one the generated
  facade class holds, and for an output that names a member every record has, such as `ToString`.
  These used to fail later as C# errors in the generated code. A namespace in `clr_namespace/1` or
  `RootNamespace` may contain C# keyword segments, which are emitted escaped; an invalid
  `RootNamespace` is DPL2012 reported against the project file.

- `propack run` inherits the console streams, so output appears as it is produced and input reaches
  the program. It used to buffer all output and write it at the end.

- `propack` finds `git`, `swipl`, and `dotnet-prolog` through `PATH` only. Empty and relative
  entries and the current directory are not searched. On Windows every `PATHEXT` extension is tried.
  One that no absolute entry has is reported as not found. Its bare name used to be handed on, and
  the operating system's own search would then run a program of that name from the current directory.

- Package archive extraction validates every entry path, kind, and declared size before writing,
  then streams entries through a bounded copy instead of `ExtractToFile`, enforcing the 128 MiB
  limit on actual extracted bytes, checking each extracted entry against its header size, and
  rejecting compression ratios above 200:1 past 1 MiB.

- Package archives over HTTPS follow at most five redirects, each of which must stay on HTTPS. A
  redirect used to end the download as an error. The two-minute timeout covers the whole download.

- A cache directory that `propack` creates is readable by its owner only on Linux and macOS.

- GitHub Actions checkouts no longer keep the token in the checkout's git configuration. The
  release workflow verifies the downloaded packages against the package job's checksums and file
  list before it publishes.

### Fixed

- If a directive redirects a symbolic link during consultation, the
  loader finishes recording the original file. A later `ensure_loaded/1`
  can load the new target. This also applies to dependencies read while
  checking a replacement.

- Repeated reloads release temporary clause terms and immediately executed
  directive code. Replaying a file's versions reuses published static
  definitions and queued goals even beyond 1,024 entries. Indexed static
  predicates reuse unchanged clauses when other clauses change or move,
  preserving duplicate answers and their order. The loader also groups
  lookup records by file and block size to reduce memory use when every
  clause changes. Larger lookup tables grow in smaller increments to
  reduce spare capacity. Reloaded static facts with only constant arguments
  use three fewer bytecode words each. Static replacements and queued
  goals can share constants even when their instructions differ.
  Small static indexes share storage across reloads. Large indexes reuse
  first-argument keys and lookup buckets when the key order stays the same.
  When keys change, large reload indexes can store clause positions
  and look up the original keys without copying them into a dictionary.
  Large public indexes can use the same lookup. Indexes with many repeated
  keys now store matching clause positions in one array.
  Suspended readers keep their answers while the engine reclaims
  intermediate dynamic clauses that no call could have seen.

- Closed streams leave the open stream table. Enumerating streams across
  a close and reopen still follows handle order.

- Reloading a source file now removes clauses it no longer supplies, including
  grammar rules reached through imports and re-exports. Active calls and
  `clause/2` enumerations keep their original answers. Runtime assertions
  and contributions from other files survive the reload.
  If a replacement has a syntax or compilation error, the previous
  definitions and operators stay in effect. The rejected source runs
  no directives.

- If a directive throws or halts during a reload, the next successful
  reload can remove clauses published before the interruption. A halt in
  a dependency or module body stops the enclosing load and preserves the
  exit code. An uncaught exception in a queued goal now discards the
  remaining goals so they cannot run on retry.

- StrictIso now ends a control escape at its letter. In `'\n\''` the second
  backslash escapes the apostrophe. Octal and hexadecimal escapes still
  require a closing backslash.

- Multiline tokens and unterminated quotes or comments now report the line
  and column of their opening character.

- `halt/1` now accepts arbitrarily large integers in both modes. The host
  receives the low 32 bits as a signed exit status.

- StrictIso now quotes Unicode names that its reader requires to be quoted,
  including emoji and names containing combining marks. This applies to
  `writeq/1,2`, `write_canonical/1,2` and `write_term/2,3` with `quoted(true)`.

- `atan2/2` now preserves the angle when large integers exceed the float range
  in either mode, or when Modern rationals are too small to represent. An
  expression that rounds to zero gives the same angle whether used directly
  or bound to a variable first.

- Modern now reports an operator priority clash for `X = \+ ;(a,b)`. Previously
  it silently read a disjunction. Use `X = (\+ ;(a,b))` to bind `X` to the
  negated term.

- A user-defined `'*->'/2` now behaves as an ordinary predicate on the left of
  a disjunction in both modes. Modern also honors a replacement loaded after
  the caller was compiled. Qualified calls pass data arguments unchanged.

- Modern accepts bundled Prolog library names in ISO module definitions, exports
  and grammar rules. Both modes allow `user` to import these names when there is
  no conflicting source definition. Calls in earlier module bodies see the
  later local definition or import.

- When `phrase/2,3` expands a grammar into an invalid goal, both modes now
  report the expansion before adding the caller's module. The error preserves
  explicit qualifiers and the order of the list arguments in grammar negation.
- StrictIso accepts asserted clauses in named modules that call public predicates
  such as `phrase/3` or `current_prolog_flag/2`. This also fixes asserted grammar
  rules with variable bodies, nested `phrase//1` or negation. Direct calls to
  reserved implementation predicates remain unavailable.
- In Modern, `phrase/2,3` now expands the whole body of a qualified grammar
  call. For example, `phrase(m:([pre], token), Input)` matches the prefix
  and runs `token//0` in `m`, just as a source rule does.
- A malformed `dynamic/1`, `multifile/1` or `discontiguous/1` selection no longer
  installs the valid entries from the same directive. A grammar indicator
  reserves two arguments for the input and remainder.
- Grammar preparation now rejects heads that expand into control constructs
  and leaves rejected names available for later imports. StrictIso accepts
  `(:)//2` inside modules. Modern reserves it for qualified grammar calls.
- `asserta/1` and `assertz/1` store the expanded grammar clause. Calls through
  `phrase/2,3`, inspection with `clause/2` and removal with `retract/1` now
  use the same procedure, including in a named module.

- A failed `asserta/1` or `assertz/1` no longer reserves a local predicate
  name and blocks a later import. Callable errors for invalid rule heads
  retain the head's module qualifiers.
- Stored clauses preserve the argument of `\+/1`. A rule with `\+ 4` now
  raises a callable error only when execution reaches the negation.
  `clause/2` and `retract/1` preserve variables shared with the head.

- A quoted predicate name that matches an internal module key now stays distinct
  from the module procedure in calls, database updates and reflection. In Modern
  compatibility modules, a retrieved rule body uses ordinary module qualification
  for local calls.
- `clause/2` now reports the complete qualified head in a callable type error.
  Cyclic module qualifiers in database queries raise `representation_error(cyclic_term)`.

- `current_module/1` and `predicate_property/2` now keep their original
  answers on backtracking. New interfaces, additional imports and predicate
  abolition affect subsequent calls.

- `predicate_property/2` now raises `instantiation_error` for a qualified
  unbound prototype. Invalid module names and modes in a property pattern
  raise `domain_error(predicate_property, Property)` with the complete pattern.
- A rejected `metapredicate/1` directive no longer exports any of its entries
  or changes how their arguments are qualified.

- Plain host calls and `user:` calls now share operators, character conversions
  and flags. This also keeps term input and output consistent when a program
  declares a `user` interface. Modern unification observes that interface’s
  `occurs_check` setting.
- Generated C# and direct IL now preserve the language mode when reading terms
  in a module. Modern accepts digit separators and StrictIso rejects rational
  literals, as in consulted code.

- A discontiguous procedure now keeps its clause order across module bodies.
  Calls and `clause/2` agree on which clauses belong to the procedure.
- Adding clauses to a compiled multifile procedure keeps its original answers
  and cuts. Reconsulting a file replaces its runtime contribution.
- Module declarations cannot shadow built-ins or control constructs.
  Rejected heads no longer appear in the module's predicate list.
- Calls in an earlier module body now see imports added by a later body, even
  across separate consultations. A later source cannot replace an ISO import
  with a local definition or supply a direct export through an import.
- Module bodies keep their operators, character conversions and flags across
  consultations. StrictIso accepts these directives in bodies.
- Duplicate or late module interfaces leave the existing interface intact.
  Invalid module selections and misplaced interface directives now produce
  source diagnostics.
- A metapredicate now preserves an explicit module qualifier when a variable
  supplies the goal. Forwarding a goal adds the calling module only when needed.
  Queries in `user` also honor local metapredicate declarations.
- `predicate_property/2` now reports the argument modes of all eleven ISO
  built-in metapredicates, including `findall/3` and `once/1`.
- A module that declares a metapredicate and supplies a body must define the
  procedure locally, just as for an explicit export.
- An undefined procedure now follows the lookup module's `unknown` flag. Warnings
  show the module and predicate name. Plain calls and `user:` calls share the
  same setting.
- Explicit ISO imports in `user` now take precedence over Modern export aliases
  in queries, meta-calls and .NET host bindings. After `abolish/1`, new calls
  through an import report the missing procedure in the importing module.
  Calls already in progress retain their remaining answers.
- A cut in a module-qualified goal passed to `call/1` or either goal of
  `catch/3` now discards the remaining alternatives inside that goal.
  Nested module qualifiers no longer hide invalid goals until after side effects.
  Cyclic qualified controls raise `representation_error(cyclic_term)`.
- ISO module clauses now preserve the module of a variable goal through
  `clause/2` and `retract/1`. A cut in `M:(Goal, !)` commits the enclosing
  rule even when the caller supplies `M` at execution time.
- `abolish/1` now reports `representation_error(max_arity)` for arbitrarily large
  positive arities and a domain error for negative ones.
- `asserta/1`, `assertz/1` and module-qualified `retract/1` now check goals inside
  qualified rule bodies before changing the database. Callable errors retain
  the source qualification.
- Database updates in a module now reject attempts to change built-ins and
  control constructs with `permission_error(modify, static_procedure, Name/Arity)`.
  Rejected assertions leave the module's definitions unchanged.
- Backtracking through `clause/2` and `retract/1` now returns the remaining original
  matches after `abolish/1`. A running `clause/2` call also excludes static multifile
  clauses loaded between answers.
- Host queries using `current_predicate/1` now see ISO imports in `user` and accept
  qualified indicators. Nested qualifiers select the innermost module.
- Inspecting a private built-in through a module with `clause/2` now raises the
  same permission error as inspecting it directly.
- The default `user` module now rejects implicit database updates through ISO
  imports, including in later source files. `retractall/1` and Modern `assert/1`
  honor the caller's module. After `abolish/1`, a later body can import the
  former local predicate's name and arity.
- Generated C# and direct IL preserve ISO import permissions in `user`. Rebuild
  existing compiled programs to include this information. The IL host still
  reads installation images from versions 1 and 2.
- Imports and reexports that reach the same procedure through different modules
  now share one callable definition. `imported_from/1` reports each distinct
  immediate source. The `exported` property now checks the queried module's own
  interface. Lint accepts shared paths and still reports competing definitions.
- ISO module interfaces can reexport predicates from later interfaces in the same
  source text. Failed selections no longer publish missing predicates. Consulted
  code also respects imports installed by generated code.
- Lint follows module lists, comma sequences and ISO metapredicate exports through
  reexports. When a missing source could supply a replacement, lint skips checks
  that depend on the built-in meaning of that call.
- Qualified and runtime-built calls now honor local and imported replacements for
  `phrase/2,3` and module-sensitive built-ins such as `clause/2` and `assertz/1`.
  Lint follows the replacement's declared goals, counts grammar imports correctly
  and skips built-in option checks on data. `DPL3031` shows the source grammar arity.
- Ordinary `^/2` calls now use local or imported definitions, including calls built
  at runtime. Lint counts those references and leaves data arguments alone.
  Leading carets in predefined `bagof/3`, `setof/3` and `aggregate/3,4` still bind
  existential variables.
- An unresolved selective import no longer hides unrelated `DPL3055` numeric-goal
  warnings. Lint follows possible replacements through reexports.
- The portable package sample restores with `--locked` again. Its lock file now
  matches the two local package manifests updated for DotProlog 0.18.0.
- Lint recognizes `call/1` and follows grammar bodies in `phrase/2,3`. Undefined-call
  warnings now point to missing targets inside sequences and braced goals. Single-file
  lint also accepts `call/1` without an incorrect `DPL3016` arity warning.
- The SWI-Prolog comparison suite now checks release-specific results for Unicode formatting,
  quoting, errors and diagnostics. DotProlog's Modern behavior is unchanged.
- `current_predicate/1` validates malformed indicators as a whole and preserves the original
  matches on backtracking. Module-qualified conditionals keep their commit behavior.
- `predicate_property/2` reports clause access independently of export. Dynamic procedures
  are public, while built-ins and control constructs are private.
- `bagof/3` and `setof/3` raise `instantiation_error` for unbound existential goals.
  Module qualification preserves existential grouping.
- Both forms of `phrase` check their input sequence and preserve grammar semantics across
  module boundaries. Grammar negation defers its nested call until execution.

- Backing-array growth in `Machine`, `TermBuffer`, and `BytecodeProgram` now uses overflow-safe
  64-bit capacity arithmetic capped at `Array.MaxLength`, validates growth before mutating live
  bindings or undo state, translates allocation failures during machine growth to catchable
  `resource_error(memory)`, and constructs `PrologErrors.Resource` balls directly in a detached
  buffer without touching a full heap.

- Reading, loading, compiling, linting, contract-checking, and serving editor navigation for
  ordinary long lists, quoted text, goal sequences, disjunctions, and if-then-else ladders no
  longer rejects them with `DPL0012`, overflows the stack per link, or re-walks disjunction tails
  quadratically.

- Asserting or meta-calling a term with a long list, deep nesting, or a long chain of conjunctions
  or disjunctions, and rendering a long detached list or compound, no longer recurse once per
  level. On a host thread with a small stack these overflowed and ended the process.

- `string_code/3` with an index beyond a 32-bit integer fails instead of answering with a character
  addressed by the low bits of the index.

- `atom_to_term/3` and `read_term_from_atom/3` read text that ends in a line comment or a block
  comment.

- `current_op/3` and `current_char_conversion/2` end when a consult replaces the table during the
  enumeration. The enumeration used to read whatever took the old version's index.

- `format/1,2,3` report a count larger than 2^26 as an error `catch/3` sees. A count given as an
  argument is a type error on it, and one written in the format string is
  `domain_error(format_string, Format)`. Both used to escape as an unhandled exception.

- `rationalize/1` of a float below about 5.6e-309 returns a convergent that reads back as the same
  float. Its reciprocal lies outside double range.

- The internal `$` helpers of the standard library, called by a program on their own, raise
  `system_error` or a type error instead of reading engine state that is not there.

- A program written in module form could not start: its `initialization/1` goal was looked up in
  `user`, so one naming a predicate of its own module did not exist. The published 0.18.0 tool
  behaves the same way.

- `dotnet prolog lint` and the language server stop following `include/1` outside the analysis
  directory, through a symbolic link (also when a directory of the path is one, which used to lead
  out of the directory while the names stayed inside it), or past 1,000 inclusions or 16 MiB of
  included text. An include there is a warning and is not read.

- A host call that ends, or is abandoned and later collected, puts the engine's cancellation token
  back before it gives the engine up, and discards the call's state before that. A call entering in
  between could have its own token overwritten, or start on a machine still being reset.

- Package errors print control characters and the Unicode line separators as escapes. Package
  input reaches diagnostics from names, paths, and tool output.

- `propack` keeps at most 1 MiB of each stream of a child process's output and discards the rest.
  It used to hold all of it in memory.

- Dependency resolution walks its requests with an explicit stack. A deep graph used to recurse
  once per request.

- Renaming one of two duplicate `[PrologPredicate]` registrations keeps the other registered. The
  source generator used to drop it from the next run in an IDE.

- Every error and warning the facade task logs is one build line. A message that contains a line
  break used to add a line of its own.

- The NativeAOT acceptance sample writes its scratch files in a temporary directory of its own and
  removes it afterwards. It used to write fixed names into the current directory.

- The security policy no longer names `absolute_file_name/3`, which DotProlog does not provide, and
  describes what `dotnet prolog lint` and the language server read.

## [0.18.0] — 2026-11-18

### Added

- .NET 11 projects can use the SDK and all three templates with `--Framework net11.0`.
  .NET 10 remains the default target and package baseline; repository SDK selection also accepts
  a later stable SDK when .NET 10 SDK is unavailable. CI covers SDK 11 and packed .NET 11 consumers.

- A stable VS Code extension provides DotProlog highlighting, snippets and language server
  integration for diagnostics, hover, Outline, completion, definitions, references and predicate
  rename. It supports explicit project selection, server restart and local VSIX packaging, with
  language services enabled in trusted workspaces. The extension version is independent of the
  .NET packages; its 1.0.0 changelog records the stable release.

- The language server now prepares and returns versioned predicate rename edits for source heads,
  resolved calls and declaration/import/export indicators, including DCGs. Rename requires a
  complete, unambiguous static snapshot and rejects collisions, indirect or reflective calls,
  unsupported directives and stale project settings; the editor applies the returned edits.

- The language server now finds references to source predicates across analyzed project files,
  includes and unsaved buffers, with optional definition locations. Results respect module and
  arity resolution, DCGs and meta-calls, and exclude ambiguous include locations and unrelated
  loose programs with the same predicate names.

- The language server now navigates predicate calls and heads to their source clauses, including
  imports, reexports, DCGs and multifile definitions. Navigation preserves unsaved target buffers,
  physical include locations and UTF-16 ranges, with definition links for supporting clients.

- The language server now completes visible predicate names and clause-local variables in unsaved,
  unfinished code, with arity labels, builtin help, module-aware candidates and UTF-16 replacement
  edits. Completion honors project mode, includes, cancellation and superseded document versions.

- A development language server prototype provides file-local parser and lint diagnostics for
  unsaved documents over LSP stdio, with UTF-16 ranges and Modern or StrictIso mode selection.
  Standalone server release packaging remains planned.
- Language server file diagnostics now expand includes using unsaved buffers before disk,
  reanalyze dependent files when buffers change or close, and clear findings when their last
  including document closes. Included files retain their own diagnostic ranges and reader context.
- Language server disk-change notifications now refresh include diagnostics for file creation,
  edits and deletion while preserving open buffers. Clients supporting dynamic registration receive
  a file-watch request after initialization.
- The language server accepts `--project` and `--configuration`, evaluates MSBuild source items,
  mode and flags without running build targets, and analyzes project files together with unsaved
  buffer overrides. File-notification batches now reevaluate project settings and membership;
  failed reevaluations retain the last valid settings, and unsaved buffers survive successful reloads.
- Language server analysis now runs in a background worker with a 150 ms edit debounce,
  cooperative cancellation and suppression of superseded results. Shutdown remains responsive
  during project reevaluation and cancels the evaluator process tree.
- The language server now provides predicate outlines through document-symbol requests, with
  module and arity identities, individual clause entries, DCG source arities and precise name ranges.
  Outlines honor unsaved buffers, includes and project settings, and pending requests can be cancelled.
- The language server now shows builtin hover signatures, short descriptions and StrictIso
  availability notes. Hover respects module and arity resolution, excludes ordinary data terms,
  and supports unsaved buffers, cancellation and retries after text changes.

- Source linting now validates literal format calls, predicate options and arithmetic expressions;
  reports possible built-in arity mismatches and predetermined goals; checks all-solutions variable
  usage; and detects discontiguous, duplicate, directly left-recursive, undefined-declaration, and
  semantic-singleton patterns without executing source.
- `dotnet prolog lint` analyzes named files as one program, resolving modules, imports and includes
  without execution. It reports undefined calls, missing exported or declared definitions, and
  predicate/nonterminal confusion while leaving unavailable imports and dynamic targets unknown.
- Ground-call linting reports when no supplied clause head matches, with repeated-variable
  consistency and conservative suppression for dynamic, multifile, variable, meta-call, and
  representation-dependent cases. Clause bodies are never evaluated.
- Advisory reachability linting reports possibly unreferenced ordinary predicates with `DPL3034`.
  Exports, scripts, initialization goals, discovered tests, and dynamic or multifile predicates are
  entry points; incomplete or runtime-dependent call information suppresses the rule.
- Unused-import linting reports possibly unused predicate and nonterminal bindings with `DPL3035`.
  Selective imports produce per-binding findings, whole-module imports are reported only when no
  binding is used, and reexports or sources with reader and initialization effects are excluded.
- Grammar reachability linting reports possibly unreferenced nonterminals with `DPL3036`, including
  `Name//Arity` source identities, DCG and `phrase` references, and conservative handling of mixed
  ordinary and grammar definitions that share a lowered predicate identity.
- Opt-in non-steadfast linting reports shared variables across distinct head arguments combined with
  a same-scope cut using `DPL3037`. Enable it explicitly with `--enable-rule DPL3037`; default lint
  profiles remain unchanged.
- Opt-in recursion linting reports direct self-calls outside compiler tail positions with `DPL3038`.
  Enable it with `--enable-rule DPL3038`; ordinary predicates and DCGs follow branch-specific tail
  positions while indirect and meta-called recursion are excluded.
- Opt-in multifile-cut linting reports same-scope cuts that may discard alternatives contributed by
  other source units with `DPL3039`. Enable it with `--enable-rule DPL3039`; declarations resolve
  within one file, across named files, and through includes.
- Opt-in repeat-loop linting reports direct `repeat/0` goals without a same-scope cut using
  `DPL3040`. Enable it with `--enable-rule DPL3040`; ordinary clauses and DCGs are covered without
  claiming non-termination or executing source.
- Opt-in final-cut linting reports same-scope cuts in final positions of last supplied static clauses
  with `DPL3041`. Enable it with `--enable-rule DPL3041`; source order spans named files and includes,
  while dynamic and multifile procedures are excluded.
- Opt-in catch-all linting reports direct `catch/3` goals with variable catchers using `DPL3042`.
  Enable it with `--enable-rule DPL3042`; nested goal and recovery arguments are inspected without
  assuming that a named catcher is unbound or executing source.
- Opt-in missing-else linting reports direct hard and soft conditionals without an explicit else
  branch using `DPL3043`. Enable it with `--enable-rule DPL3043`; nested conditionals and DCG ordinary
  goals are reviewed without executing source or requiring an else branch.
- Opt-in naming linting reports user-defined predicate and nonterminal names outside lower
  `snake_case` using `DPL3044`. Enable it with `--enable-rule DPL3044`; first supplied definitions are
  checked across modules and includes without executing or renaming source.
- Opt-in excessive-arity linting reports predicate and nonterminal definitions above a source-arity
  limit using `DPL3045`. Enable it with `--enable-rule DPL3045`; the default maximum is 4 and
  `--max-predicate-arity N` supplies a positive override without executing source.
- Opt-in subgoal-count linting reports rules above a direct-subgoal limit using `DPL3046`. Enable it
  with `--enable-rule DPL3046`; the default maximum is 8 and `--max-clause-subgoals N` supplies a
  positive override while transparent control flow and opaque goals are counted without execution.
- Default conflicting-import linting reports later import bindings rejected because a different
  module already supplied the same lowered identity using `DPL3047`. Selective and whole imports,
  reexports, DCG identities, includes, and unknown-source handling are covered without execution.
- Opt-in local-import shadowing linting reports resolved imports hidden by local static, dynamic, or
  multifile procedures using `DPL3048`. Enable it with `--enable-rule DPL3048`; findings use the
  first local clause or declaration and cover DCG identities, reexports, and includes without execution.
- Opt-in predefined-identity linting reports local procedures sharing native or bundled-library
  identities using `DPL3049`. Enable it with `--enable-rule DPL3049`; source-owned findings cover
  declarations, DCGs, modules, and includes without claiming that local definitions always win.
- Default meta-predicate consistency linting reports conflicting Modern and ISO argument-mode
  declarations using `DPL3050`. Findings cover named files and includes while preserving goal,
  closure, and module-sensitive distinctions without executing source or changing template selection.
- Default missing-export linting reports selective import and reexport bindings absent from a known
  source module's exports using `DPL3051`. Findings retain DCG source notation and precise indicator
  spans, deduplicate repeated requests, and remain conservative for unknown or incomplete surfaces.
- Default contract output linting reports provably incompatible ground outputs in leading static facts
  using `DPL3052`. Repeatable `--contract FILE` pairs `.dpli` files with named CLI sources, and SDK
  façade generation reports the same positioned warning through MSBuild. Compatibility covers numeric
  coercions, nested lists, both language modes, and conservative unknown handling.
- Default later-fact contract output linting reports reachable incompatibilities in fully ground static
  fact tables using `DPL3053`. Ground input unification and declared determinism control reachability
  without executing source, and SDK façade generation reports the same positioned warning through MSBuild.
- Default ground-rule contract output linting reports incompatible rule-head outputs using `DPL3054`
  when complete static tables contain only ground heads, `true/0`, and conjunctions of ground `=/2`
  goals. Determinism-aware reachability accounts for failing earlier guards without executing source,
  and SDK façade generation reports the same positioned warning through MSBuild.

- `propack.policy.json` supplies a vulnerability list and a license allow list. When the file is
  present, restore, update, check, and compilation reject a matching advisory or a declared
  `UPSTREAM.json` license outside the allow list. The lock is left unchanged.
- Stable `propack` release 0.17.0 provides a .NET tool package and native ZIPs for Linux x64,
  Windows x64, and macOS ARM64, with checksums and a software bill of materials. The dedicated
  release workflow validates clean installation and the pinned upstream `heaps` library under
  both engines before publication. The schema 1 format and editor schemas define the contract.
- An experimental standalone `propack` tool restores pure Prolog source packages from local
  directories, Git revisions, ZIP archives, and local version catalogs. Lockfiles pin the graph
  and content hashes; conflicting requirements, duplicate module names, and changed cached
  content produce errors.
- DotProlog's CLI and SDK consume the same package lock without downloading during compilation.
  Modern `use_module(library(Name))` resolves explicit host-supplied aliases. The portable package
  sample runs a transitive dependency under SWI-Prolog, DotProlog, and a compiled SDK application.
- `plc --packages DIR` compiles standalone applications against the same verified package workspaces.
  Package sources are embedded in the direct IL output, so the resulting application runs without the
  workspace or cache.
- Direct IL compilation emits a deterministic Portable PDB with Prolog source documents and sequence
  points preserved through block fusion, including nested source includes. `plc` stages
  `PrologProgram.pdb` beside the managed assembly and preserves it through publication so NativeAOT
  can emit source debugging information.
- `DotProlog.Compiler.Cli` is published as a .NET tool, making the standalone `plc` compiler available
  from NuGet.org alongside the existing DotProlog packages.

### Changed

- Standard-order comparison handles atomic terms directly and reuses machine-owned scratch for
  compound terms, reducing allocation during comparison and sorting.
- Generated C# uses first-argument clause indexes. Large static tables use keyed lookup while
  preserving source order and variable-headed fallback.
- Retracted dynamic clauses release their records and privately owned bytecode and constant-pool
  ranges when no retained call generation can see them. The built-in compiler reuses these ranges
  without moving live code or host-compiled goals. Repeated abolish/redeclare reuses each predicate's
  trampoline. Static code, custom compiler output, and interned values retain their existing lifetime.
- Synchronous typed host calls accept span inputs without argument-array allocation. Symbol-table
  counts expose retained text and numeric values for hosts managing engine lifetimes, and
  `BytecodeProgram.ConstantCount` exposes the constant-pool append position.

### Fixed

- The standalone consulted NativeAOT conformance gate runs the 759 executable independent ISO
  cases again and reports the four audit-only declarations separately instead of claiming 763 passes.

- Nested host calls now fail with `InvalidOperationException` while a query or generated streaming
  facade enumeration is active, preserving its remaining answers and cancellation token.
- SDK regeneration and cleaning delete only outputs recorded by the previous generation. Other
  generators' files survive, and the project directory cannot be used as the generated-output root.
  Cleaning does not load the generator assembly, allowing full MSBuild to rebuild it on Windows.
- Explicit facade aliases reject the reserved C# identifiers `__arglist`, `__makeref`, `__reftype`,
  and `__refvalue` with a contract diagnostic instead of producing invalid C#.
- Git and archive packages cannot introduce local dependencies outside their verified snapshots,
  including through catalog entries or existing locks. Package sources reject UNC and device paths before acquisition.
- The security policy clarifies that file predicates use process permissions and that redirecting
  standard streams does not confine filesystem access.

- Foreign predicate registration preserves escaped C# method names, including keywords such as
  `@event`.

- Runtime term construction and atomic closures enforce the maximum arity of 255 before dispatch.
  Escaping exceptions and cancellation discard suspended queries and restore temporary output
  capture or stream redirection. One-shot host calls and disposed query enumerators release their
  remaining alternatives, and host calls reject predicate handles bound to another machine.

- Malformed language-server frames end the session with a protocol error instead of an unhandled
  exception. Incoming headers are limited to 8 KiB and message bodies to 8 MiB.

- Manual release recovery validates version inputs before downloading assets or acquiring publishing
  credentials, and passes them through environment variables rather than inserting them into shell code.

- Compatibility documentation distinguishes partial ISO support, executable independent tests,
  audit-only declarations, and skipped or uncovered execution paths.

- Deferred cleanup on a surrounding cut preserves caller variables, subsequent bindings, and frozen
  goals across bytecode and compiled calls. Stream property enumeration releases its snapshot with
  the machine call state. Text streams skip an initial UTF-8 byte-order mark, including after
  repositioning, and arithmetic `min/2` and `max/2` compare integer and rational operands exactly.

- Reachability and unused-import linting conservatively suppress analysis for module-qualified clause
  heads instead of reporting their local helpers as unreferenced.

- The language server resolves Windows file URIs with an escaped drive colon, as sent by VS Code.
  Includes and project file-change notifications now use the same paths as disk analysis, avoiding
  invalid duplicated drive prefixes and stale diagnostics.
- HTTPS package archives require an explicit SHA-256 digest and reject redirects. The download
  timeout covers the response body as well as headers. Local ZIP checksums remain optional.
- Package input reads reject FIFOs, devices and symbolic-link replacements before reading from
  opened handles, and enforce the byte limit during hashing and copying.
- Dependency resolution tries older catalog candidates after transport failures, while explicit
  sources and integrity failures still fail immediately. Failed solves report unavailable candidates
  and preserve the existing lock.
- Package module headers are checked by a linear scan of the first 64 KiB, bounding work on large
  comment-only inputs.
- All package transports cache only the files covered by the tree hash. Cache reads reject
  excluded paths and unexpected empty directories, and module declarations cannot point into
  excluded paths. ZIP and Git snapshots can no longer preserve unhashed executable sources.
- Git package acquisition ignores inherited Git configuration and checkout filters, disables
  local-clone optimization, recursive submodules and symbolic-link checkout, and uses an empty
  hooks directory on every platform. Resolved commit IDs and source control characters are checked
  before checkout or acquisition.
- Package restoration rejects a cache directory equal to or inside the project, including
  normalized paths and case variants on Windows and macOS. This prevents package snapshots
  from becoming inputs when the project is consumed as a local package.

## [Propack 0.17.2] — 2026-10-31

### Fixed

- HTTPS package archives require an explicit SHA-256 digest and reject redirects, including
  same-host redirects. The two-minute download timeout covers the response body as well as the
  response headers. Checksums for local ZIP archives remain optional.
- Package input reads reject FIFOs, devices and symbolic-link replacements before reading from the
  opened handle, and the 128 MiB limit counts bytes actually read during hashing and copying.
- Dependency resolution tries older catalog candidates after a transport failure and reports the
  unavailable candidates when no solution remains. Explicit source failures and integrity failures
  still stop the solve immediately and preserve the existing lock.
- Package module headers are validated by a linear scan of the first 64 KiB, bounding the work
  required by large comment-only inputs.
- Every package transport publishes only the files covered by the tree hash into the cache. Cache
  validation rejects excluded paths and unexpected empty directories, module declarations cannot
  point into excluded paths, and ZIP and Git snapshots can no longer retain unhashed executable
  sources.
- Git package acquisition ignores system, global and inherited Git configuration and checkout
  filters, disables local-clone optimization, recursive submodules and symbolic-link checkout, and
  uses an empty hooks directory on every platform. Resolved revisions must be hexadecimal commit
  IDs, and source locations and revisions cannot contain control characters.

## [Propack 0.17.1] — 2026-10-31

### Fixed

- Package restoration rejects cache directories equal to or inside the project after path
  normalization, including case variants on Windows and macOS. Previously, an equal cache path
  or a case variant could place package snapshots inside the source tree, making those snapshots
  inputs when the project was consumed as a local package.
- The cache check handles trailing directory separators and filesystem roots while allowing
  caches in parent directories, sibling directories, and other filesystem roots.
- Regression tests cover equality, descendants, normalized paths, platform case rules, valid
  siblings, and CLI rejection before any cache or lock files are created.

## [Propack 0.17.0] — 2026-10-31

### Added

- The standalone `propack` tool restores pure Prolog source packages from local directories,
  Git revisions, and ZIP archives, with dependency resolution through stable version requirements
  and local catalogs.
- Lockfiles pin package versions, Git commits, and content hashes. Locked restore verifies the
  existing dependency graph; changed manifests and local packages require an explicit update.
  Conflicting dependencies, duplicate module names, and changed cached content produce errors.
- SWI-Prolog and DotProlog adapters execute the same restored package graph. DotProlog SDK projects
  consume the lock without downloading during compilation. DotProlog execution requires a
  source-built engine with package support; the published `DotProlog.Tool` 0.16.1 predates it.
- `DotProlog.Packages.Cli` installs as a .NET 10 tool. Native ZIPs for Linux x64, Windows x64, and
  macOS ARM64 restore packages without a .NET installation. Release assets include SHA-256
  checksums and a software bill of materials.
- The schema 1 manifest and lock contract, with editor schemas, defines the package format.
  The [package guide](https://github.com/kidoz/dotprolog/blob/main/docs/how-to/manage-packages.md)
  documents installation, supported sources, and engine compatibility limits.
- Release validation installs the tool package and extracted native executable on all three
  platforms, exercises locked restore and update, and runs all twelve exported operations of
  the unchanged, pinned SWI-Prolog `heaps` library under both engines.

## [0.16.1] — 2026-10-31

### Fixed

- Excessive source nesting produces positioned `DPL0012` diagnostics across linting, consultation,
  generated C#, and direct IL instead of overflowing the process stack.
- Marshalling cyclic answers to .NET raises `representation_error(cyclic_term)` instead of growing
  an unbounded traversal. Shared finite terms remain supported.
- Prolog test timeouts cover loading and initialization. Cooperative cancellation stops bytecode
  and compiled loops, and the worker closes its streams after execution ends.
- The SDK reports `.pl` compilation diagnostics through MSBuild with file names and positions
  instead of failing the generation task with an argument exception.
- `PrologEngine` and `Machine` support deterministic disposal of program-owned streams while
  leaving host-owned standard streams open.
- CI and release actions are pinned to full commit hashes. Release write permissions are scoped
  to the GitHub release job.

## [0.16.0] — 2026-10-31

### Added

- Digit separators in Modern source and numeric conversions: an underscore followed by optional
  layout text — white space and comments — separates digit groups of integer, radix, and rational
  literals, so `X = 1_000_000.` and `number_codes(N, "1_000")` read one number, as SWI-Prolog
  does. Floats take no separators, SWI's single-space separator is not read, and strict ISO mode
  is unchanged.

### Fixed

- `number_chars/2` and `number_codes/2` raise the reader's `syntax_error(float_overflow)` for a
  float literal beyond the binary64 range, such as `9.9e999`, in both modes — the same answer
  SWI-Prolog gives — instead of `representation_error(max_float)`, which names no representation
  flag the standard defines.
- Modern reads negative numbers as ISO does: `- 1`, `'-'1`, and `- /* comment */ 1` are the integer
  `-1` in source and runtime term input rather than `-(1)` or a syntax error. `number_chars/2`,
  `number_codes/2`, `atom_number/2`, and `number_string/2` accept the same negative-number forms,
  so their syntax agrees with the reader. Strict ISO behavior is unchanged.
- The reference and conformance ledgers distinguish runtime configuration, language modes, flags,
  and implementation-defined behavior. Division of two integers by `/2` is documented as returning
  a float as ISO requires, including `1/1` producing `1.0`; it was incorrectly described as a choice.
- The documentation and the `dotnet prolog` mode help separate Modern's modifications of ISO
  results, such as the `double_quotes=string` setting and the plain-name export alias, from its
  extensions. These were described as extensions.

## [0.15.0] — 2026-09-27

### Fixed

- GreymereAdventure reports malformed command input and prompts again instead of exiting
  with an uncaught syntax error, preserving inventory and quest progress.
- `writeq/1` and `print/1` bracket as Corrigendum 3 requires, so their output reads back in either
  mode. An atom that is an operator stands bare as an argument or list element (`[:-,-]`,
  `[',']`) and is bracketed as an operand (`(-)-(-)`, `(*)=(*)`). A prefix `-` brackets a
  non-negative number or an infix or postfix operand: `- (1)` and `- (1^2)`, which were written
  `- 1` and `- 1^2`. A left operand is bracketed where its operator would take the next one as its
  operand (`(fy 1)yf`), `,` and `|` are bare as operators, `'/*'` is quoted, and adjacent quoted
  names and a `0` before a quoted name are spaced apart (`' op' '1'`, `0 'f '`).
- The reader reads `0''1` as `0 '' 1`, and `0'` before a line continuation as `0` followed by a
  quoted atom, since no character code follows; `0xor 2`, `0bop 2`, and `0o8` as `0` followed by a
  name; and `[ ](X)` as a compound whose functor is `[]`. These were syntax errors.
- The `\d` and `\o` escapes are syntax errors in both modes, as in ISO and SWI-Prolog; before,
  `number_chars(N, "0'\\o0\\")` answered 0. Octal is written `\101\`.

### Changed

- GreymereAdventure now explores seventeen rooms with a bell puzzle, an optional prisoner
  rescue, herbal crafting, a peaceful knight encounter, and a charged boss attack with guarding.
  A quest journal, exploration map, new illustrations, and two scripted winning routes accompany
  the expanded story and its choice-dependent endings.
- Fused direct IL uses clause chains for unbound first arguments, avoiding indexed retry overhead.
  The alternate entries share existing head blocks; bound calls retain first-argument indexing.
- Direct IL predicates use first-argument clause indexing, preserving solution order while
  skipping incompatible heads and avoiding a choice point when only one clause can match.
  Installation remains compatible with earlier IL images.
- The direct IL compiler groups straight-line operations into fewer methods, reducing dispatch
  overhead and generated assembly size. Calls, wake-up checks, and control-flow targets preserve
  their existing resumption behavior.
- `+1` reads as `+(1)` in both modes, as Corrigendum 2 specifies and SWI-Prolog reads it, rather
  than as the integer 1.
- `StrictIso` reads as the standard does where it and SWI-Prolog disagree: `- 1`, `'-'1`, and
  `- /* c */ 1` are the integer −1; an atom that is an operator needs brackets to be an operand, so
  `X = -` is a syntax error there; and a back quoted string is a syntax error. `\e` is an escape
  only in `Modern`, which keeps SWI-Prolog's reading of all of these.

## [0.14.2] — 2026-09-25

### Fixed

- `number_chars/2` and `number_codes/2` reject `0''` and an unterminated octal
  escape such as `0'\0` with `syntax_error(illegal_number)` in both modes, including
  when the number argument is bound. Source reading applies the same rules: a quote
  after `0'` must be doubled or escaped, and zero-prefixed octal escapes require their
  closing backslash in character-code literals and quoted text. Valid `0'''`, `0'\'`,
  and `0'\0\` spellings remain accepted.

## [0.14.1] — 2026-09-25

### Changed

- The `max_integer` and `min_integer` flags have no value, because integers are unbounded:
  `current_prolog_flag/2` fails for them in both modes, as in SWI-Prolog, and flag enumeration
  omits them. They used to report the tagged-integer promotion thresholds, which larger integers
  exceed. `set_prolog_flag/2` raises `domain_error(flag_value, Flag+Value)` for them instead of
  `permission_error(modify, flag, Flag)`. The `max_tagged_integer` and `min_tagged_integer`
  evaluables still name the thresholds.

## [0.14.0] — 2026-09-25

### Changed

- In Modern, setting `occurs_check=error` makes a cycle-creating unification raise
  `error(representation_error(term), occurs_check(Var, Term))` instead of
  `error(occurs_check(Var, Term), _)`. This is a DotProlog extension choice: ISO defines neither
  the flag nor `term` as a representation flag. The rejected pair remains in the error's second
  argument, and the printed message is unchanged. Handlers for SWI-Prolog's form need updating.
  StrictIso rejects the extension flag. In both modes, ISO `unify_with_occurs_check/2` fails
  when unification would create a cycle, including when Modern has `occurs_check=error`.

## [0.13.0] — 2026-09-25

### Added

- `call_nth/2` and `countall/2`, the last two predicates of the Prolog prologue.
  `call_nth(Goal, Nth)` counts the solutions of `Goal` and, with `Nth` bound, stops at that
  solution without leaving a choice point; `call_nth(Goal, 0)` fails without calling `Goal`.
  `countall(Goal, N)` counts every solution without collecting them. Both raise
  `type_error(integer, N)` and `domain_error(not_less_than_zero, N)` for a bad count, and
  `countall/2` the instantiation and callable errors for its goal first.
- `maplist/6..8`, `nth0/4`, and `nth1/4`, which the prologue also lists; the `/4` forms give the
  list without the element.

### Fixed

- `succ/2` raises `domain_error(not_less_than_zero, N)` for a negative argument, rather than
  `type_error(not_less_than_zero, N)`, and checks both arguments in the prologue's order, so
  `succ(1, 1+1)` is `type_error(integer, 1+1)`.
- `nth0/3` and `nth1/3` raise `type_error(integer, I)` for an index that is not an integer, which
  used to enumerate the list without end on a partial one, and `domain_error(not_less_than_zero, I)`
  for a negative index, which used to fail.

## [0.12.1] — 2026-09-25

### Fixed

- StrictIso starts with `char_conversion=on` and reports unsupported flags with the ISO
  `domain_error(prolog_flag, Flag)`. Flag enumeration preserves its initial values across redo.
- ISO module interface reader directives prepare body state without changing the parsing of
  later interface directives.
- Runtime grammar variables are called when execution reaches them, including alternatives,
  conditions, and unreachable branches; conditional recognition does not bind variable alternatives.
- Generated constant construction runs in a separate method, avoiding floating-constant
  corruption observed in a large NativeAOT installation on macOS Arm64.
- Exceptions preserve cyclic terms while unwinding to `catch/3`, so `number_chars/2` and
  `number_codes/2` report `type_error(list, Culprit)` for cyclic lists with the original
  cyclic structure intact, instead of replacing the error with `representation_error(cyclic_term)`.
  Explicit `throw/1` balls also retain cycles.

### Added

- 29 further standard-only review cases covering grammar controls, exception scope, variable
  sharing, and flag snapshots. The 125-case fixture runs through managed, generated, cross-path,
  and NativeAOT execution, with additional regressions for flags and module reader state.

## [0.12.0] — 2026-09-25

### Fixed

- `atom_chars/2` and `atom_codes/2` validate lists and bound elements even when the atom is
  already bound, as required by ISO Technical Corrigendum 2. Invalid list tails, characters,
  and codes raise their ISO errors instead of failing; valid partial lists still unify.
- With `double_quotes=atom`, double-quoted names participate in operator and functional
  notation during parsing, as required by ISO Technical Corrigendum 1. This applies to
  prepared source and runtime term input.

### Added

- 96 standard-only review cases for StrictIso and Modern, with generated C#, bidirectional
  generated/consulted calls, and NativeAOT coverage, plus reader and side-effect regressions.
- `freeze/2` and `frozen/2` in `Modern`. A goal frozen on a variable runs as soon as the variable
  is bound — at the next call, return, builtin, cut, disjunction, or catch frame, the points where
  SWI-Prolog runs it — so `( freeze(X, fail), X = 1 -> A ; B )` takes `B`, and a woken goal can
  fail, throw, or leave choice points to backtrack into. Unifying a frozen variable with an unbound
  one moves its goal there without running it, goals frozen on one variable run in the order they
  were frozen, freezing is undone on backtracking, and `copy_term/2` freezes copies of the goals on
  the copy's variables. It works the same in consulted code and in generated C#. `StrictIso`
  rejects both predicates as extensions.

### Changed

- `length/2` enumerates an open list whose tail has a goal frozen on it instead of raising
  `resource_error(finite_memory)` for `length(L, L)`, and counts what a woken goal bound, so the
  `freeze/2` cases of the ISO conformity table for `length/2` fail as the table expects.

## [0.11.2] — 2026-09-25

### Fixed

- `length/2` no longer loops on a partial list with too many elements for a bound length, such as
  `length([_|L], 0)`, or with a length that is not a non-negative integer: it fails, or raises
  `type_error(integer, N)` or `domain_error(not_less_than_zero, N)`, checking the length before
  the list, as the ISO conformity table for `length/2` has it. A cyclic list fails rather than
  looping, and `length(L, L)`, which has no finite answer, raises `resource_error(finite_memory)`.
  A closed list or a bound length still answers without leaving a choice point.

## [0.11.1] — 2026-09-25

### Fixed

- `number_chars/2` and `number_codes/2` read a list that holds the whole text the way the term
  reader reads a number and unify the result with the first argument, so
  `number_chars(1.0e9, "1.0E9")` holds, as ISO requires; before, a bound number was written out and
  compared as text. The list may start with layout and comments and a `-` name token, quoted or
  not, so `" 1"`, `"- 1"`, `"'-'1"`, and `"/**/1"` read as numbers, while `"1 "`, `"+1"`, and
  `"0X1"` are syntax errors. With a bound first argument, an element that is not a character or a
  list that is not one raises the ISO error instead of failing. A float beyond the finite range is
  `representation_error(max_float)`. Every case of the ISO conformity table for `number_chars/2`
  now gives an allowed answer, and a program runs them the same with or without a compiler attached.
- A raw control or layout character after `0'`, such as a newline or a tab, is a syntax error, as
  it is between quotes, in both modes; write `0'\n` or `0'\t` instead. So is `0'` followed by a
  line continuation, which denotes no character and was read as 0.

## [0.11.0] — 2026-09-25

### Added

- SWI-Prolog's `initialization(Goal, When)` directive in `Modern`: `now` runs Goal where the
  directive stands, `after_load` is `initialization/1`, and `main` runs Goal after every other
  initialization goal and ends the program with SWI's status — 0 when Goal succeeds, 1 when it fails,
  and 2 when it raises an error, with SWI's message — so SWI scripts that start with
  `:- initialization(main, main).` run unchanged. Another When is a
  `domain_error(initialization_type, When)`. `StrictIso` rejects the directive as an extension.

### Fixed

- `dotnet prolog run` reports an error a directive raises while its file loads, and exits with status
  70, rather than crashing with an unhandled .NET exception.
- Consulting a file that has directives or initialization goals from a running goal no longer
  crashes `RunPendingGoals`, and so `dotnet prolog run`: the file's goals run as soon as the
  consulting goal ends, ahead of the goals still waiting.

## [0.10.0] — 2026-09-25

### Added

- `\uXXXX` and `\UXXXXXXXX` escapes in quoted text in `Modern`, with exactly four and eight
  hexadecimal digits, as SWI-Prolog reads them. A surrogate escape is a syntax error rather than half
  of a pair, and `StrictIso` rejects both forms, which ISO does not have.
- In `Modern`, a symbol or punctuation character outside ASCII reads as a one-character atom, as
  SWI-Prolog reads it: `f(😀)` is `f('😀')`, `[€, ∀]` is a list of two atoms, and `writeq/1` writes
  such an atom bare. Like SWI-Prolog 10.1, it never joins its neighbours, so `😀😀` is a syntax error
  and `- 😀` is the prefix operator applied to `😀`. Brackets and quotation marks outside ASCII, such
  as `«`, stay syntax errors. Unquoted names follow Unicode's identifier properties: any letter or
  letter number that is not uppercase starts an atom, as in `中文` and `Ⅰ`, and combining marks and
  superscript digits continue one, as in `x́` and `x²`.

### Changed

- In `Modern`, a character is a Unicode code point rather than a UTF-16 code unit, so a character
  outside the Basic Multilingual Plane is one character with one code: `atom_length('😀', N)` gives
  1, `atom_codes('😀', L)` gives `[128512]`, `char_code(C, 128512)` succeeds, and `"😀é"` reads as a
  two-element list. The atom and string predicates count, slice, and enumerate by code point —
  `atom_length/2`, `sub_atom/5`, `atom_concat/3`, `atom_chars/2`, `atom_codes/2`, `char_code/2`,
  `number_codes/2`, `atom_number/2`'s `0'c`, `string_length/2`, `sub_string/5`, `string_code/3`,
  `split_string/4` — and `char_type/2` and `code_type/2` classify supplementary characters. A
  surrogate code is not a character code; a host string's unpaired surrogate reads as U+FFFD. The
  ISO predicates keep ISO's `representation_error(character_code)`. `StrictIso` is unchanged: its
  characters remain UTF-16 code units.
- In `Modern`, the reader and writer work in code points too. `0'😀` is 128512, `\x…\` escapes reach
  U+10FFFF, and a supplementary letter reads and writes like any other letter — `𝑎bc` is an atom,
  `𐐀x` a variable, and `writeq/1` leaves `𝑎bc` unquoted. The layout linter's line-length limit
  counts code points.
- In `Modern`, streams and `format` work in code points as well. `get_char/1,2`, `peek_char/1,2`,
  `get_code/1,2`, and `peek_code/1,2` read a supplementary character as one character, a peek
  included, and `put_char/1,2` and `put_code/1,2` write one. `format/2,3` counts columns in code
  points, so `~t` padding lines up around a supplementary character, and a supplementary fill
  character works. `char_conversion/2` maps any character.
- In `Modern`, the standard order compares atoms, strings, and functor names by code point, as
  SWI-Prolog does. UTF-16 order had put a supplementary character before U+E000–U+FFFF, so
  `msort(['😀', '\xFFFD\'], L)` now gives `['\xFFFD\', '😀']`; text within the Basic Multilingual
  Plane sorts as before. `StrictIso` keeps code-unit order.
- `CharacterConversionTable` takes and returns character codes as `int` rather than `char`, so it
  can hold a supplementary character: `Convert(int)`, `Set(int, int)`, and `All()` returning
  `(int Input, int Output)` pairs. Hosts that call it directly need recompiling.
- `char_type/2` and `code_type/2` classify characters outside ASCII from the Unicode data, the way
  SWI-Prolog does since 10.1, rather than by rules that put unassigned code points in `graph`,
  `print`, and `punct`. Now an unassigned code point has no type, a format character such as U+200B
  is `cntrl`, and `alpha`, `upper`, and `lower` follow Unicode's Alphabetic, Uppercase, and Lowercase
  properties, so `ª` is `lower`, `Ⅰ` is `upper`, and the Devanagari vowel signs are `alpha`. A number
  such as `²` is `alnum` rather than `punct`. ASCII characters keep their types.
- `writeq/1` leaves a `Modern` atom bare when it starts with any letter that is not uppercase, so
  `中文` and `x́` are no longer quoted.

### Fixed

- `format`'s `~c` no longer truncates a code silently: a negative code raises
  `format_argument_type(c, Code)`, and a code past Unicode or in the surrogate range raises
  `representation_error(code_point)`, as SWI-Prolog does.
- `code_type/2`'s `end_of_line` holds for vertical tab and form feed, as in SWI-Prolog, and for
  U+0085, U+2028, and U+2029.
- A quoted atom or string holding a layout character other than the space, such as U+00A0 or U+2028,
  is written with a `\xHEX\` escape, because the reader rejects the raw character between quotes;
  such an atom now reads back.

## [0.9.0] — 2026-09-24

### Added

- Lint diagnostics for double-quoted text read one way and used another, judged under the
  `double_quotes` value in force where the text appears — the mode's or override's initial value,
  moved by `set_prolog_flag(double_quotes, _)` directives in the file. `DPL3011` reports a literal
  passed to a conversion that needs another list kind, such as `number_codes(N, "42")` while text
  reads as characters. `DPL3012` reports text read as characters that reaches, through `phrase/2,3`
  or a grammar-rule terminal, a grammar in the same file that compares character codes — the case
  that fails silently rather than raising an error. Both help move code-list programs to the
  `chars` default.
- The SWI-aligned string predicates read text the way SWI-Prolog does, predicate by predicate,
  through one shared reader. Character and code lists are text for `string_length/2`,
  `split_string/4`, `string_code/3`, `atom_string/2`, `string_to_atom/2`, `string_chars/2` and
  `string_codes/2`, `number_string/2`, the term converters, the `format` template, and `~s` — so
  `split_string("a,b", ",", "", P)` and `term_string(T, "f(a)")` work on double-quoted text under
  the `chars` default — while `string_concat/3`, `sub_string/5`, the case mappings, and
  `atomic_list_concat/2,3` reject lists as SWI's do. Rejected text raises SWI's errors:
  `type_error(text, X)`, `type_error(list, X)`, `type_error(character, E)`,
  `type_error(character_code, E)`, `format_argument_type(Directive, X)`, and `instantiation_error`
  for a partial list. A bound output is compared by text, so `atom_string(abc, [a,b,c])` succeeds.
  The ISO atom predicates are unchanged, and none of this reaches `StrictIso`, which has no string
  library.
- `text_to_string/2` and `term_string/3`, and the `codes/2` and `chars/2` output sinks for
  `with_output_to/2` and `format/3`, which also accept a stream or alias.

### Changed

- `term_to_atom/2` and `term_string/2` write the term with `quoted(true)`, as SWI does, rather than
  in canonical form: `term_to_atom(1+2, A)` gives `'1+2'`.
- `with_output_to/2` and `format/3` check their sink before running the goal or the format, with
  SWI's errors — `instantiation_error`, `type_error(output, Sink)`, `existence_error(stream, Sink)` —
  instead of `domain_error(output_sink, Sink)`, and an unbound sink is no longer bound after the goal.
- `number_string/2` reads only strings and character or code lists as its text, and fails rather
  than trimming when the number is surrounded by layout, as SWI does; `string_code/3` raises
  `type_error(integer, I)` and `domain_error(not_less_than_zero, I)` for a bad index.
- Numbers are no longer text where SWI does not take them as text: `split_string/4`,
  `string_code/3`, and the `format` template reject them with `type_error(text, N)`, and `~a`
  with `format_argument_type(a, N)`.
- `must_be(text, X)` raises `instantiation_error` for a partial or non-ground list.
- Under the `chars` default, `""` is `[]`, and where lists are text `[]` is empty text:
  `string_length("", N)` gives 0 and `format("", [])` prints nothing. The term converters read `[]`
  as the atom, so `read_term_from_atom('[]', T, [])` still gives `[]`.

### Fixed

- `atomic_list_concat/2,3`, `upcase_atom/2`, `downcase_atom/2`, and `format`'s `~a` accept strings;
  they rejected them with a self-contradictory `type_error(atomic, "…")`.
- `with_output_to(string(S), write([]))` gives `"[]"`; the captured text no longer passes through an
  atom that could be taken for the empty list.
- `string_concat/3` raises `type_error(atomic, Culprit)` for a bound argument that is not atomic —
  a character list, say — checking left to right as SWI-Prolog does. It raised
  `instantiation_error`, as if the argument were unbound.

## [0.8.0] — 2026-09-24

### Changed

- `Modern` is the default language mode everywhere: `new PrologEngine()`, `new BytecodeProgram()`,
  `dotnet prolog run` and `lint`, the `DotPrologLanguageMode` project default, and generated entry
  points, test hosts, and facades. Double-quoted text therefore reads as a list of one-character
  atoms unless a project says otherwise — `"abc" = [L|Ls]` gives `L = a, Ls = [b,c]`. ISO/IEC
  13211-1 leaves the initial value implementation defined, so `chars` is a conforming default,
  and it is the one Scryer, Trealla, ichiban, Flowlog, and Trilog use. `StrictIso` still starts
  at `codes`.
- The ISO conformance case for the initial `double_quotes` value now checks that it lies in the
  flag's ISO domain rather than pinning `codes`, since the standard leaves the value to the
  processor.

### Removed

- The `Extended` language mode. It differed from `Modern` only in starting `double_quotes` at
  `codes`, which the `double_quotes=codes` flag override already expresses. `--mode extended` and
  `<DotPrologLanguageMode>extended` are now rejected as unknown mode names, and
  `PrologLanguageMode.Extended` no longer exists; `PrologLanguageMode.Modern` is now the enum's
  first value. `dotnet prolog` and `dotnet prolog lint` list `modern|strict-iso`.

### Compatibility

- A program that relied on the unstated `codes` default reads double-quoted text differently.
  Mixing the two conventions can fail silently in grammars — a terminal written as `"abc"` no
  longer matches code input — or raise type errors, as in `number_codes(N, "42")`. Restore the
  old reading for a whole project with `<DotPrologFlags>double_quotes=codes</DotPrologFlags>` or
  `dotnet prolog run --flag double_quotes=codes`, for one file with
  `:- set_prolog_flag(double_quotes, codes).`, or for an embedding host with
  `new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes }`. A project or host that
  named `extended` replaces it with that override.

## [0.7.0] — 2026-08-13

### Added

- Rational numbers: `1r3` literals in the `Extended` and `Modern` modes (strict ISO lexing is
  unchanged), `rdiv/2` as a 400 `yfx` operator, exact arithmetic mixing integers and rationals
  with float contagion, rounding functions over rationals, the `numerator/1`, `denominator/1`,
  `rational/1`, and `rationalize/1` evaluables, the `rational/1` type test, `must_be(rational, X)`,
  number conversion of the `NrM` spelling, standard-order ranking beside integers, and canonical
  demotion so a denominator of 1 is always an integer. Rationals reach both execution paths and
  the embedding API (`PrologRational`, `PrologInput.Rational`), and are verified against
  SWI-Prolog by the differential corpus.

- Unbounded integers: arithmetic promotes past the 60-bit tagged range to interned big
  integers and normalizes back when results fit, literals of any length read to their exact value
  in source text and runtime term input, and number conversion, formatting (`~d`, `~D`, `~r`,
  `~R`), ordering, first-argument indexing, the dynamic database, generated C#, and the embedding
  API (`PrologBigInteger`, `PrologInput.Big`, `PrologMarshal.ToBigInteger`) all carry the new
  representation. The `bounded` flag is now `false`; `max_integer` and `min_integer` keep
  reporting the fixnum promotion threshold. `evaluation_error(int_overflow)` and
  `representation_error(max_integer|min_integer)` no longer occur; a shift count or exponent
  whose result would exceed the representation raises `resource_error(memory)`. Verified against
  SWI-Prolog by the differential corpus; the pinned independent ISO corpus now counts 763
  applicable declarations, with five bounded-arithmetic cases correctly gated out by their
  upstream `condition(current_prolog_flag(bounded, true))` option.

- `print_message/2` with SWI's message system sized to this machine: the message term is
  translated to `Format-Args` lines, a user-defined `message_hook/3` may intercept them, and what
  remains is written to `user_error` behind SWI's kind prefixes (`ERROR: `, `Warning: `, `% `).
  The `error(Formal, Context)` translations follow SWI 10's wording — including the culprit
  classification of type errors and the special-cased permission and existence messages — and are
  verified against SWI-Prolog by the differential corpus. `silent` and `debug(_)` messages are
  not printed; SWI's source-location and thread decorations are not reproduced.

- A string term type: `"..."` reads as a distinct interned string under
  `set_prolog_flag(double_quotes, string)` — an extension value available in the `Extended` and
  `Modern` modes and gated out of `StrictIso`; no mode defaults to it. `string/1` is true of a
  string, `atom/1` false, `atomic/1` true; unification is identity; `write/1` emits the bare text
  and `writeq/1` the `"..."` spelling with ISO escapes; the standard order places strings between
  numbers and atoms, as SWI-Prolog 10 sorts them. Strings survive `assertz/1`, `findall/3`,
  `copy_term/2`, `nb_setval/2`, build-time compiled code, and the embedding API (`PrologString`),
  and the `DotPrologFlags`/`--flag` override surface accepts `double_quotes=string`.
- The string library: `string_length/2`, `string_concat/3` with split enumeration,
  `atom_string/2`, `string_to_atom/2`, `string_chars/2`, `string_codes/2`, `number_string/2`,
  `term_string/2`, `sub_string/5`, `split_string/4`, `string_code/3`, `string_lower/2`,
  `string_upper/2`; `string(S)` sinks for `format/3` and `with_output_to/2`; `~s` and format
  text accepting strings; and `must_be(string, X)` with `text` admitting strings. Verified
  against SWI-Prolog by the differential corpus. The atom predicates deliberately keep ISO's
  `type_error(atom, …)` for strings.
- The SWI-aligned library surface: `library(error)` (`must_be/2`, `is_of_type/2`, and the
  error-raising helpers), `library(assoc)` as AVL trees, `library(ordsets)`, `foldl/6`,
  `findall/4`, `numbervars/3`, `atom_to_term/3`, and `tab/2` — available in the `Extended` and
  `Modern` modes, rejected by `StrictIso`.
- A [SWI compatibility ledger](docs/reference/swi-compatibility.md) recording, feature by feature,
  which parts of the SWI-Prolog surface the extended modes implement, which are later roadmap
  phases, and which are out of charter.
- More SWI-aligned predicates: `del_assoc/4`, `transpose_pairs/2`, `ord_union/2`,
  `ord_intersection/2`, `aggregate/3,4` and `aggregate_all/4` for the simple specs, `variant/2`,
  `?=/2`, `char_type/2` and `code_type/2` for bound characters, `between/3` with an `inf` upper
  bound, and the `~r`/`~R` radix format directives.
- An opt-in differential suite that runs a shared goal corpus against a locally installed
  SWI-Prolog and asserts the outputs agree (`DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1`); the corpus
  also runs unconditionally against DotProlog alone.
- Engine-scoped global variables: `nb_setval/2` and `nb_getval/2` store and read a detached copy
  that survives backtracking, while `b_setval/2` and `b_getval/2` hold the live term and the
  assignment is undone when execution backtracks past it, including through `catch/3` and at the
  end of the top-level goal.
- `setup_call_cleanup/3` and `call_cleanup/2`: the cleanup runs exactly once on deterministic
  exit (including the redo that exhausts the alternatives), failure, or a thrown ball, with SWI's
  ball precedence. A surrounding cut that discards pending alternatives does not fire the
  deferred cleanup; `once(Goal)` gives commit semantics.
- `setarg/3` and `nb_setarg/3`: destructive argument assignment, undone on backtracking for the
  first form through a value-undo stack interleaved with trail unwinding. `nb_setarg/3` accepts
  atomic replacement values only, which the counter idiom needs and heap truncation allows.
- The `occurs_check` flag (`false`, `true`, `error`) in the `Extended` and `Modern` modes,
  guarding general unification with SWI's `occurs_check(Var, Term)` error term. Write-mode head
  unification is a documented unchecked window; `StrictIso` keeps the ISO flag set unchanged.
- A natural-language processing sample in `Modern` mode (`samples/NaturalLanguage`), and the
  DotProlog logo on the project landing pages.
- `nb_current/2`, which fails for an unset name and enumerates the set variables when the name
  is unbound; `ord_seteq/2` and `ord_symdiff/3`, completing `library(ordsets)`; and the witnessed
  `max/2` and `min/2` aggregation specs across `aggregate/3,4` and `aggregate_all/3,4`, which
  compare arithmetically, keep the first solution on a tie, and answer `max(Value, Witness)` /
  `min(Value, Witness)`. All verified against SWI-Prolog by the differential corpus.
- The rest of SWI's `library(assoc)` surface: `is_assoc/1`, `gen_assoc/3`, `get_assoc/5`,
  `map_assoc/2,3`, `del_min_assoc/4`, and `del_max_assoc/4`.
- Compound aggregation templates: `aggregate_all(r(sum(X), count), Goal, r(Sum, Count))` and the
  same shape in `aggregate/3,4` and `aggregate_all/4`, each template argument a spec, with SWI's
  instantiation, type, and domain errors for invalid templates.
- The `~@` and `~W` format directives: `~@` runs a goal once and inserts its output in place —
  a failing or throwing goal still emits the text before it, as SWI's streaming does — and `~W`
  writes a term under a `write_term/2` option list. `write_term` itself gains SWI's
  `spacing(standard|next_argument)` option.
- `portray_clause/1,2` with SWI's listing layout — one goal per line, bracketed disjunction,
  if-then-else, and soft-cut blocks, `A`, `B`, ... variable names, `_` singletons — byte-identical
  to SWI-Prolog 10 for the covered constructs, pinned by the differential corpus.
- `char_type/2` and `code_type/2` enumerate an unbound character over a bound type in code
  order; characters are UTF-16 code units, so Unicode-wide classes cover the BMP.
- `term_size/2`: the cells of a detached copy of a term, counting shared subterms once per
  occurrence and raising `representation_error(cyclic_term)` for a cyclic one.
- Project-level initial flag overrides: the `DotPrologFlags` property in a `.dplproj` (and the
  repeatable `--flag` option on `dotnet prolog run` and `lint`) layers an initial flag value over
  the language mode, e.g. `double_quotes=chars` while staying in `extended` mode. The mode remains
  the curated profile; `double_quotes` (`codes`, `chars`, `atom`) is the first overridable flag.
  Generated code records the initial `double_quotes` value and refuses to install into an engine
  that starts elsewhere, the same way it already guards the language mode.

### Fixed

- Meta-called control goals now operate on the caller's live terms: the runtime lowering compiles
  only the control skeleton and passes every leaf-goal argument through a register instead of
  rebuilding bound terms, which destructive assignment made observable.
- A compiled predicate that lowered a meta-called control goal could crash the dispatch loop with
  an index error when appending the lowered bytecode grew the program's code array; the loop now
  refreshes its cached arrays after compiled execution returns.
- A build-time-compiled source containing `:- set_prolog_flag(double_quotes, ...)` no longer leaks
  that value into the host engine when its generated `Install` replays the directive: the flag is
  restored to its entering value afterwards, matching what consulting the same file leaves behind.

### Changed

- An aggregation template that is unknown (`aggregate_all(foo, ...)`), a variable, or a compound
  mixing specs with other terms now raises the error SWI raises instead of failing silently.
- `char_type/2` and `code_type/2` with an unbound character now enumerate instead of raising an
  instantiation error; the error remains when the type is unbound.
- `Modern` mode is chartered as the SWI-aligned dialect: an ISO-conforming core, `double_quotes`
  seeded at `chars`, and SWI-Prolog as the documented reference for extension behavior.
- Documentation no longer states that ISO/IEC 13211-1 fixes the initial `double_quotes` value at
  `codes`; the standard leaves it implementation defined (7.11.2.5), and `codes` is DotProlog's
  documented choice for the `Extended` and `StrictIso` modes.

## [0.5.0] — 2026-08-03

A conformance release. `StrictIso` now implements the ISO Prolog family rather than its core alone:
ISO/IEC 13211-1:1995 with Technical Corrigenda 1:2007, 2:2012, and 3:2017, the ISO/IEC 13211-2:2000
module system, and the ISO/IEC TS 13211-3:2025 definite clause grammars. Two traceability ledgers
publish the licensed-text audit, one row per normative area with the executable evidence that
covers it, and the audit is what found the defects fixed below.

Modules moved to the standard interface-and-body representation. `Extended` and `Modern` keep the
Quintus-family declarations they already accepted, so existing programs are unaffected; strict mode
takes the standard spelling only.

### Added

- ISO/IEC 13211-2 module interfaces and bodies, including export, import, re-export,
  metapredicates, module-local reader state, visible-database reflection, context-sensitive I/O and
  database operations, static clause inspection, and the fixed `colon_sets_calling_context` flag.
- Generated-C# and NativeAOT preservation of Part 2 module metadata and retained static clauses.
- The Corrigendum 3 `variable_names/1` write option. It writes the leftmost applicable name for a
  variable and does not bind the option's terms.
- Traceability ledgers for [Part 1](docs/reference/iso-part1-conformance.md) and
  [Parts 2 and 3](docs/reference/iso-parts2-3-conformance.md). Each maps a normative area to the
  focused, corpus, generated-C#, cross-path, and NativeAOT evidence that covers it, and paraphrases
  rather than reproduces the licensed publications. The processor-characteristics reference records
  the choices they point at.
- A pinned Part 1 inventory of the predefined predicates and evaluable functors, so adding or
  removing one has to be a deliberate change rather than a silent drift.
- Corrigenda cases in the repository conformance corpus, which now stands at 608 and continues to
  run on every execution path.

### Changed

- StrictIso accepts the Part 2 `module/1` interface and `body/1` representation and rejects the
  Quintus-family `module/2`, `use_module/1,2`, and `meta_predicate/1` compatibility declarations.

### Fixed

- Runtime-built DCG bodies are expanded into one goal before execution, so `|` alternatives and
  grammar or embedded cuts have the same behavior as statically translated grammar rules.
- `phrase/3` is steadfast in its third argument, and strict mode treats a runtime-built soft cut as
  an ordinary nonterminal just as it does in static grammar rules.
- `phrase/2` reports the Part 3 `list` type for an invalid input sequence.
- Strict mode no longer inherits the extended predefined operators `:=`, infix `.`, and `$`. The
  strict initial table omits them; `Extended` and `Modern` keep them, and a strict program can
  still declare its own permitted operators with `op/3`.
- `op/3` rejects every prefix or postfix declaration of `|`, not only those below priority 1001.
- `sort/2`, `sort/4`, `msort/2`, and `keysort/2` validate the result argument before unifying with
  it, and `keysort/2` checks the pairs on both sides, so an improper result raises its ISO error
  instead of failing.
- `open/4`, `close/2`, and `write_term/2,3` reject an unknown option name with the domain error for
  that option type, before the option's value is inspected.

### Compatibility

- Part 2 module text is interfaces and bodies. Source that uses `module/2`, `use_module/1,2`, or
  `meta_predicate/1` still loads in `Extended` and `Modern`, and must move to the standard
  declarations to load under `StrictIso`.
- Removing `:=`, infix `.`, and `$` from the strict initial operator table changes how strict
  source that used them reads. Such source was outside Part 1 to begin with; `Extended` is
  unchanged.
- `current_prolog_flag/2` enumerates ten flags: the nine from Part 1 and the Part 2
  `colon_sets_calling_context`. A program that counted the flag set has to count ten.
- The complete applicable independent Part 1 corpus passes on every execution path. Parts 2 and 3
  rest on licensed traceability plus focused managed, generated-C#, and NativeAOT evidence, not on
  an independent suite. None of this is a claim of SWI-Prolog compatibility.

## [0.4.0] — 2026-08-02

A linting release. `dotnet prolog lint` reads source and reports on it without consulting it or
running a directive, so a file can be checked without being trusted. It ships with the semantic
rules on by default and an opt-in `covington` profile carrying the layout guidelines that are
automatically checkable, with every threshold configurable per project.

### Added

- A non-executing `dotnet prolog lint` command with stable `DPL3xxx` diagnostics for singleton
  variables and repeated underscore-prefixed singleton markers. It accepts multiple files and the
  shared language modes; warnings remain advisory unless `--warnings-as-errors` is selected.
- A reusable `PrologLinter` API in `DotProlog.Compiler`, package-consumer coverage for the installed
  tool, and source-linting documentation.
- An opt-in `covington` lint profile for spaces, indentation, line and clause length, comma spacing,
  clause and subgoal layout, and trailing whitespace. Numeric layout limits are configurable while
  the default profile remains semantic-only.

### Changed

- The codebase uses implicit types and the current language forms — pattern matching, switch
  expressions, collection expressions, and range and index operators. `.editorconfig` now states
  those preferences, so the style is expressed where tooling can apply it rather than by convention
  alone. No observable behaviour changes, and the engine benchmarks are unmoved.

## [0.3.0] — 2026-08-01

A language-mode release. A mode now carries the initial ISO flag values that go with its predefined
surface, not just the surface itself, and the new opt-in `Modern` mode starts `double_quotes` at
`chars` — so a double-quoted token reads as a list of one-character atoms, which is the convention
the newer Prolog systems settled on and what makes DCGs over text readable. `Extended` remains the
default and keeps the ISO initial value `codes`, so existing programs are unaffected.

Selecting a mode is now done by name everywhere, which replaces the 0.2.0 strict-ISO booleans.

### Added

- A `Modern` language mode: the extended predefined surface with `double_quotes` seeded at `chars`.
  It is available from the embedding constructor, `dotnet prolog`, generated code, and `.dplproj`
  builds, and generated source still refuses to install into an engine created in a different mode.
- `dotnet prolog run --mode extended|strict-iso|modern`, and the `DotPrologLanguageMode` property
  for `.dplproj` projects. Mode names parse case-insensitively from one shared table, so the command
  line and MSBuild cannot drift apart.
- `BytecodeProgram.InitialDoubleQuotes`, recording the value the flag was seeded with before any
  source was read.
- A `TextGrammar` sample: a `.dplproj` application in `Modern` mode that decomposes a string, sums a
  run of numbers, and splits a sentence into words with DCGs written against characters.
- NativeAOT acceptance coverage for `Modern` mode, exercising build-time compiled clauses, the
  reader running inside the published binary, a consulted grammar, load-unit flag scope, and the
  mode-mismatch guard.
- Benchmarks comparing engine construction and consulting across language modes.

### Changed

- `double_quotes` is scoped to the load unit. A `set_prolog_flag(double_quotes, _)` directive still
  governs the rest of the file that issued it, and the value in force when that file began is
  restored when it finishes, including when a directive throws. A library that declares its own
  convention can no longer change how whatever is consulted next is read. Deferred
  `initialization/1` goals observe the restored value.
- The bundled bootstrap and standard libraries are read under `codes` in every mode; they are
  processor implementation, so a host's choice of dialect does not reinterpret them.
- A program's language mode is validated against an explicit allowlist, so a mode cannot be accepted
  before it has been given its initial flag values.

### Removed

- `dotnet prolog run --strict-iso`, replaced by `--mode strict-iso`.
- The `DotPrologStrictIso` MSBuild property, replaced by `DotPrologLanguageMode`. A project setting
  the old property now fails the build rather than silently ignoring it.

### Compatibility

- The initial `double_quotes` value stays `codes` in `Extended` and `StrictIso`, as ISO/IEC 13211-1
  requires. `Modern` is an extension and sits outside the conformance claim.
- Scoping `double_quotes` to the load unit changes an observable behavior that no previous release
  pinned. Source that relied on a directive outliving its file must set the flag in each file that
  needs it.

## [0.2.0] — 2026-08-01

The second release of **DotProlog**, and the first with independent conformance evidence: all 768
applicable declarations of the pinned Logtalk 3.101.0 ISO Prolog corpus pass — as consulted
bytecode, as generated C#, across both compiled↔bytecode boundaries, and from a published
NativeAOT executable. The engine gained first-argument clause indexing, the language gained an
opt-in strict ISO mode, and `dotnet test` now drives Prolog test projects directly.

A changelog section dated 0.1.1 (2026-07-30) was never shipped — no tag, no GitHub release, and
nothing on NuGet.org — so its content is folded in here and this release is 0.2.0.

### Added

- First-argument clause indexing in the bytecode VM. Static multi-clause predicates dispatch
  through a clause table keyed on the first argument, and dynamic predicates skip clauses whose
  first argument could never unify — under the unchanged logical update view. A call with a bound
  first argument that can only reach one clause creates no choice point. Solutions and their order
  are unchanged; build-time generated C# keeps its existing in-order clause chains.
- The pinned 768-case independent ISO corpus now runs exhaustively through generated C#,
  compiled-to-bytecode, bytecode-to-compiled, and NativeAOT paths in CI.
- Part 3 DCG semicontexts and `Name//Arity` declarations for `dynamic/1`, `multifile/1`, and
  `discontiguous/1`.
- An opt-in strict ISO language mode for embedding, `dotnet prolog`, generated code, and
  `.dplproj` builds. It rejects known predefined extensions during source preparation and at
  runtime meta-call and host-binding boundaries.
- A `prolog-test` template whose `test_*` predicates are discovered and run by `dotnet test`.
- A clean local-feed consumer gate that installs the packed templates and .NET tool, then builds,
  runs, NativeAOT-publishes, and tests generated projects from a path containing spaces.
- A uv-managed MkDocs documentation site on Python 3.14 with getting-started, language, .NET
  integration, architecture, and contributing guides, plus strict link validation in CI.
- The ISO evaluable functors for trigonometry, logarithms, exponentials, rounding, float
  decomposition, and bitwise complement.
- ISO `unify_with_occurs_check/2` with transactional failure and cycle-safe rational-tree
  traversal.
- ISO `current_predicate/1` enumeration for static, dynamic, declared-empty, and runtime-created
  user procedures.

### Changed

- Module preparation now requires one leading `module/2` declaration and rejects malformed,
  unexported, or conflicting selected imports.
- DCG processing uses the Part 3 `|` operator priority, rejects reserved and predefined grammar
  heads, and applies the specified `phrase/2` and terminal-sequence validation.
- Extended DCGs lower soft cut consistently in static and runtime-loaded source; strict mode treats
  the additional control as an ordinary nonterminal.
- The repository test suite now uses Microsoft.Testing.Platform v2 through the .NET 10
  `global.json` test-runner contract, so xUnit and Prolog test projects run together.
- Release checksums now cover packages, symbols, the SBOM, and all native binaries; the CycloneDX
  tool is pinned, and a missing NuGet API key fails rather than silently skipping publication.
- Child build processes close standard input, are killed with their process tree if they exceed the
  integration-test limit, and every CI and release job has an explicit timeout.
- `DotProlog.Sdk` now carries a real package title and description.
- Arithmetic now enforces ISO operand signatures, float division result types, bounded-overflow
  errors, and the distinct exceptional cases for zero division, undefined results, and float
  overflow.
- The repository's ISO-derived conformance corpus now contains 563 passing cases.
- Integration tests no longer tolerate the zero-tests-ran exit code, child-process output reads
  share the process deadline instead of waiting on a held pipe forever, and a failing release
  verify platform no longer cancels its siblings.

### Fixed

- The repository gates pass again on Windows and Linux: conformance and strict-ISO runner
  rebuilds now use isolated build outputs instead of overwriting the shared test assembly that a
  later no-build step executes, MSBuild worker nodes no longer outlive their step holding task
  assemblies locked, host paths interpolated into quoted atoms escape their backslashes, the
  Logtalk adapter emits the same line endings on every platform, and the packed-package consumer
  gate finds `nuget.config` on case-sensitive filesystems.
- The machine protected new environment frames only against the newest choice point, so a frame
  deallocated by last-call optimisation could be overwritten while an older choice point still
  referenced it. Solutions were silently dropped — `forall/2` with a compound action and
  `findall/3` over goals with in-clause disjunction or negation were the visible cases — and an
  uncaught exception could vanish while backtracking through `catch/3`. The protection watermark
  is now monotone up the choice-point stack.
- `retract/1` and `clause/2` re-read the database generation on every redo, letting clauses
  asserted after the goal started appear mid-enumeration. Both now keep the generation captured at
  the first solution and resume from a stable clause cursor, so `asserta/1` between solutions can
  no longer shift or repeat answers.
- Copying a cyclic term — through `copy_term/2`, `findall/3`, `assertz/1`, or `throw/1` — looped
  forever. It now raises catchable `representation_error(cyclic_term)`, and the term writer prints
  cycles as `...` instead of hanging.
- Every meta-call of a control term compiled a fresh clause into the append-only program. Compiled
  control goals are now cached by shape, so long-running loops no longer grow memory without bound.
- Integer division by zero always raises `evaluation_error(zero_divisor)`; only float `0.0/0.0`
  remains `undefined`.
- `atom_chars/2`, `atom_codes/2`, `number_chars/2`, and `number_codes/2` with a bound first
  argument now convert it and unify with the list instead of raising `instantiation_error`.
- Number conversion no longer lets oversized float literals become IEEE infinities or wraps
  oversized radix literals; out-of-range input raises the reader's `syntax_error(float_overflow)`
  and `representation_error(max_integer|min_integer)`.
- `format/3` accepts real stream handles and aliases, and `format(user_error, ...)` writes to the
  error stream instead of the current output.
- `phrase/2,3` treated a run-time if-then-else as a plain disjunction and offered the else branch
  as an extra solution.
- `writeq/1` emits the named ISO escapes and delimited hex escapes for control characters, so its
  output always reads back.
- The build task deletes generated facades whose contract was removed or renamed, `dotnet clean`
  removes the generated directory, and facade generation reruns when the project file or the set
  of source files changes — not only when a surviving file's timestamp moves.
- Contract mistakes that previously escaped into raw C# compiler errors — or crashed the build
  task — are reported as `DPL2011`–`DPL2014` diagnostics, and a `nondet` export with no outputs
  streams one unit value per solution as the facade contract promises.
- Prolog test projects honour run filters, capture `user_error` into failure reports, and fail a
  looping test after a configurable per-test timeout instead of hanging `dotnet test`.

### Compatibility

- Requires **.NET 10**. Packages are platform-neutral; NativeAOT publishing is exercised on Linux,
  Windows, and macOS in CI.
- **Independent evidence, but still no full ISO claim.** The 768 applicable declarations of the
  pinned Logtalk 3.101.0 corpus pass on every execution path, and the repository's own 563 cases
  encoded from ISO/IEC 13211-1 pass as well. Licensed-text traceability and the Part 2 module and
  Part 3 grammar completion gates remain open. See [COMPATIBILITY.md](COMPATIBILITY.md).
- The strict ISO mode is **opt-in**; the default profile is unchanged, so existing programs that
  use predefined extensions keep working.
- There is still no string type: an atom is the only text term, and the SWI-Prolog string
  predicates are absent rather than aliased to atoms.

### Known limitations

- `plc` and the foreign-predicate source generator are designed but not implemented.
- First-argument indexing applies to the bytecode VM; build-time generated C# still tries a
  predicate's clauses in order.
- A character is a UTF-16 code unit, so `atom_length/2` counts a character outside the Basic
  Multilingual Plane as two.

**Full Changelog**: https://github.com/kidoz/dotprolog/compare/v0.1.0...v0.2.0

## [0.1.0] — 2026-07-27

The first release of **DotProlog** — a Prolog implementation for .NET 10, built as a first-class
SDK language rather than an interpreter you embed. It compiles Prolog to bytecode and runs it on a
virtual machine written in C#, emits no CLR IL, and therefore works unchanged inside a NativeAOT
binary: a published executable can consult a `.pl` file it has never seen and run it.

### Added

- **The language.** Facts, rules, unification, backtracking, and the control constructs `,/2`,
  `;/2`, `->/2`, `*->/2`, `\+/1`, `!/0`, and `call/1..8`, with ISO cut scoping in clause bodies and
  in meta-called goals alike. Exceptions through `throw/1` and `catch/3`, with every engine error
  raised as a catchable `error(Formal, Context)` term.
- **All solutions.** `findall/3`, `bagof/3`, `setof/3`, `forall/2`, and `aggregate_all/3`.
- **The database.** `assertz/1`, `asserta/1`, `retract/1`, `retractall/1`, `clause/2`, `abolish/1`,
  and `:- dynamic`, with logical-update-view semantics.
- **A standard library.** Text conversion, the list library, sorting, higher-order predicates,
  `copy_term/2`, `term_variables/2`, `succ/2`, `plus/3`, and `format/1,2,3` with column stops.
- **Operators.** `op/3` and `current_op/3`, and a term writer that honours them — whatever
  `writeq/1` produces reads back as the same term.
- **Grammars.** `-->/2` translated at load time, with `phrase/2,3`, `{}/1`, pushback lists, and
  terminals written as lists or double-quoted strings.
- **Streams.** `open/3,4`, `close/1`, the current-stream predicates, `read/1,2`, `read_term/2,3`,
  character I/O, `with_output_to/2`, `term_to_atom/2`, and `read_term_from_atom/3`.
- **Modules.** `:- module/2` hides what its export list omits, with `use_module/1,2`, `Module:Goal`,
  and `:- meta_predicate/1`.
- **`.dplproj` projects** through `DotProlog.Sdk`, an additive MSBuild SDK. A `.dpli` contract turns
  a Prolog predicate into an idiomatic .NET method, consumable from C#, F#, and Visual Basic.
- **`dotnet new` templates**: `prolog-console` and `prolog-lib`.
- **`dotnet prolog run`**, a .NET tool.
- **Testing.** `DotProlog.Testing` runs a project's `test_*` predicates under
  Microsoft.Testing.Platform, each in a fresh engine.
- **Embedding.** `PrologEngine.Query/1` enumerates solutions lazily, marshalling each binding into a
  `PrologValue`; `PrologHost` binds a predicate once and calls it as `Prove`, `CallOnce`, or
  `CallAll`.

### Compatibility

- Requires **.NET 10**. Packages are platform-neutral; NativeAOT publishing is exercised on
  Linux, Windows, and macOS.
- **No independent conformance claim.** 244 cases encoded from ISO/IEC 13211-1 pass, but they are
  DotProlog's own reading of the standard rather than a third-party suite. Known differences are
  listed in [COMPATIBILITY.md](COMPATIBILITY.md).
- There is no string type: an atom is the only text term, and the SWI-Prolog string predicates are
  absent rather than aliased to atoms.

### Known limitations

- `dotnet test` cannot yet drive a `.dplproj` test project; run the test host directly.
- No binary streams and no stream repositioning.
- No first-argument clause indexing, so a predicate with many facts is scanned linearly.
- `plc` and the foreign-predicate source generator are designed but not implemented.

**Full Changelog**: https://github.com/kidoz/dotprolog/commits/v0.1.0

[Unreleased]: https://github.com/kidoz/dotprolog/compare/v0.20.0...HEAD
[0.20.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.20.0
[Propack 0.18.0]: https://github.com/kidoz/dotprolog/releases/tag/propack-v0.18.0
[Propack 0.17.2]: https://github.com/kidoz/dotprolog/releases/tag/propack-v0.17.2
[Propack 0.17.1]: https://github.com/kidoz/dotprolog/releases/tag/propack-v0.17.1
[Propack 0.17.0]: https://github.com/kidoz/dotprolog/releases/tag/propack-v0.17.0
[0.19.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.19.0
[0.18.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.18.0
[0.16.1]: https://github.com/kidoz/dotprolog/releases/tag/v0.16.1
[0.16.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.16.0
[0.15.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.15.0
[0.14.2]: https://github.com/kidoz/dotprolog/releases/tag/v0.14.2
[0.14.1]: https://github.com/kidoz/dotprolog/releases/tag/v0.14.1
[0.14.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.14.0
[0.13.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.13.0
[0.12.1]: https://github.com/kidoz/dotprolog/releases/tag/v0.12.1
[0.12.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.12.0
[0.11.2]: https://github.com/kidoz/dotprolog/releases/tag/v0.11.2
[0.11.1]: https://github.com/kidoz/dotprolog/releases/tag/v0.11.1
[0.11.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.11.0
[0.10.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.10.0
[0.9.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.9.0
[0.8.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.8.0
[0.7.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.7.0
[0.5.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.5.0
[0.4.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.4.0
[0.3.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.3.0
[0.2.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.2.0
[0.1.0]: https://github.com/kidoz/dotprolog/releases/tag/v0.1.0
