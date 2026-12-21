# Runtime architecture

DotProlog parses Prolog into an intermediate representation, compiles it to bytecode, and executes
that bytecode on a virtual machine written in C#. Runtime compilation never emits CLR IL, which
makes the same path available inside a NativeAOT executable.

## Component flow

```text
DotProlog.Syntax
    lexer, operator-precedence reader, diagnostics
        |
        v
DotProlog.Compiler
    clause lowering, module and DCG rewriting, engine entry point
        |
        v
DotProlog.Runtime
    cells, heap, trail, choice points, dispatch loop, builtins
```

The arrows show the flow of source through the engine. `DotProlog.Compiler` references
both `DotProlog.Syntax` and `DotProlog.Runtime`. The syntax project also references
the runtime for the operator table. The reader and writer use the active table,
including changes made by `op/3`.

The runtime does not reference the compiler. When a running program needs to compile a term for
`assertz/1`, `consult/1`, term input, or a meta-call, it uses `IRuntimeCompiler`, an interface
declared by the runtime and implemented by the compiler layer.

## Named query answers

The compiler reuses the first occurrence of each named variable to build the query's
binding holder. `PrologQuery` shares only the ordered names and their lookup data with
its answers. This data holds no reference to the syntax tree, query, machine or engine.

Lookup scans up to four names directly. For larger queries, a hash of the last four
UTF-16 code units selects up to four candidate positions. Each candidate must match
the entire name using ordinal equality. If any name fails to fit during construction,
the query uses an ordinal dictionary for all names.

`Solutions()` and `FirstOrDefault()` copy each value out of the machine before backtracking.
`PrologSolution` stores a single value directly and multiple values in an answer-owned
array. Accessing `Bindings` creates a read-only dictionary view on demand. Direct named
lookups need no view.

## Term representation

A term is a 64-bit `Cell` with a 4-bit tag and a 60-bit payload. Compound terms live on a heap of
cells. A fresh variable is a heap cell that refers to itself; binding changes that reference.

The heap starts empty. Before reserving cells, the machine checks that
the entire request fits within `MaxHeapCells`. Growth copies live cells
to the same indices so terms, trail entries and choice points keep
their addresses. If an occurs check has already used the visit table,
the machine allocates its replacement before publishing the new heap.
Source validation uses larger growth steps for temporary clause terms.

When a variable predates the newest choice point, binding it records the cell address on the trail.
Backtracking restores the heap and unwinds the trail to undo those bindings.

When checking whether a variable occurs in a compound term, the machine
walks the term iteratively. It allocates a traversal stack and a table of
visit marks on first use. Each traversal has its own epoch so it can stop
at cycles and revisit heap addresses reused after backtracking.

## Execution machine

The bytecode interpreter owns:

- argument registers;
- an environment stack for clause-local variables and continuations;
- a choice-point stack for alternatives;
- a trail for reversible bindings; and
- an explicit bytecode instruction pointer.

A Prolog call is a jump in one dispatch loop, not a recursive CLR method call. Tail calls can reuse
their environments, so deterministic tail recursion runs at constant CLR stack depth. Ordinary
failure is control state, not an exception.

Unification and callable validation allocate separate work stacks
on first use. Unification saves pairs of terms. Callable validation
saves each pending goal with the term to report on error and the
module in which to interpret it. The machine reserves room for a
whole entry before writing it. Each walk starts with an empty stack
and reuses the storage even after failure or an exception.

The machine allocates its environment stack on the first frame.
A tail call can lower the stack top while a choice point still
references the old frame. A new frame starts above both the current
top and the newest choice point's protected region. Stack growth
copies the protected cells so backtracking can restore the original
locals and continuation. The entire frame must fit within
`MaxStackCells` before the machine writes its header.

The machine allocates its trail on the first reversible change. Growth
preserves the order of variable bindings and the markers for updates
to terms, globals and frozen goals. Even after growth, a lower
`MaxTrailEntries` limit takes effect before the next write.

The first choice point allocates the stack for alternatives and catch
frames. Before each push, the machine checks `MaxChoicePoints` even
when it can reuse an existing slot. Growth preserves each frame's
stack and trail marks, clause cursor and generation so a suspended
dynamic call continues to see its original clauses.

Each choice point records the starting offset and count of its saved
arguments. The machine allocates their shared buffer on the first
nonempty save. Growth preserves all live offsets. Backtracking restores
the registers and resets the buffer position to the end of that choice
point's arguments.

Thrown balls use a detached `TermBuffer` copy so they survive heap restoration at `catch/3`.
Exception copies preserve cycles with buffer-relative back edges, which are relocated when
the ball is rebuilt on the restored heap. Other detached-copy consumers still reject cycles.

Control constructs compile inline in the containing clause. This preserves ISO cut scope. A
control term reached through `call/1` is lowered at run time with a meta-call barrier so the same
scope rules apply.

Deferred cleanup records retain the original cleanup argument before the guarded goal runs. Its
failure choice point protects that argument through backtracking, preserving caller variables and
frozen goals. A surrounding cut schedules the discarded cleanups through ordinary library calls,
inner first. Stream property enumeration keeps its immutable result snapshot in a heap list protected
by its retry choice points, so it follows normal heap restoration and query reset.

A goal frozen with `freeze/2` is kept in a table keyed by its variable's heap address and undone
through the trail like a backtrackable global variable. Binding that variable only records its
address, since a binding can happen while a structure is still being written. The next call,
return, builtin, cut, disjunction, or catch frame is a wake point: it saves its live argument
registers in a small frame, runs the recorded goals through the library's `'$wakeup'/1`, and
returns through a reserved instruction that runs the interrupted instruction again, on the bytecode
and the generated-C# paths alike.

The machine reads a predicate's current entry point once per call.
Only the undefined sentinel takes the unknown-procedure path.
Compiled targets also have negative addresses.

Static clause indexes retain source-ordered addresses and keys. Small tables use linear filtering.
During named reloads, they share fixed-size pages. Each table owns a permanent slice with its own
zero-based clause ordinals, so an old entry point or suspended retry still selects the original
clauses. Tables with at least 32 clauses use hash buckets. Bound entry and redo select the
earlier of the next matching and wildcard ordinals. Unbound calls advance directly.
Entry and retry skip the alternative lookup at the final ordinal of
the current table, even when more tables follow on the same page.

Large static tables count bucket sizes before allocating storage. With up to eight
entries per bucket, each bucket holds a clause ordinal and lookup checks the full
key for equality. A second array links collisions and repeats in source order.
For public registrations, this lookup takes a private snapshot of the keys so
later changes to the caller's array cannot affect dispatch.

Longer chains use a dictionary to bound the work on retry. A key with one clause
stores its ordinal directly. Repeated keys each have a sorted range in one shared
array. The runtime counts matches, then fills the ranges backwards from the last
clause. Both representations keep wildcard positions in a separate sorted array.
A table containing only wildcards needs no bucket heads or key snapshot.

For tables of 32 clauses or more, the loader can reuse immutable keys and matching
ordinals from the eight most recently used key sequences in the program. It checks
the entire sequence, including repeats and wildcard positions. Each distinct table
keeps its own address array and identifier. Replacing a lookup entry leaves earlier
tables intact. Public registrations stay outside this sharing mechanism.

Term comparison handles atomic terms directly. Compound comparison uses separate machine-owned
work and cycle-detection collections, cleared on every exit. It remains iterative for deep terms.

Dynamic clause records carry birth and death generations. A clause is visible from its
birth up to, but excluding, its death. Machines sharing a program register weakly. Each
running call protects the generations from its start through the current generation.
For a suspended call the interval ends at its last answer. A retry can enter newer code
and extend the interval while preserving the original lower bound. Reset, exhaustion
and disposal release it. Batched collection clears inactive cursors and unlinks dead
clauses whose lifetimes overlap none of the protected intervals.

The built-in compiler transfers private bytecode and constant ranges to asserted and runtime-loaded
dynamic clauses. Collection releases both ranges with the clause record. Address-ordered free lists
split and coalesce ranges and trim free tails. New, unpublished code can move into a hole after its
internal branch and constant operands are relocated; published code never moves. Each private clause
has an isolated constant-index cache. `BytecodeLayout` supplies operand metadata to relocation and
the portable compiler model; dispatch has no new indirection or per-instruction ownership checks.

An internal compiler interface transfers ownership without changing the public `IRuntimeCompiler`
contract. Public compilation, static code, host goals and custom compiler output remain pinned.
Build-time model extraction disables reuse to retain its linear code map and preparation snapshots;
generated dynamic blocks have no reclaimable bytecode allocation. Trampolines are cached by real
predicate functor across abolish/redeclare. See [engine lifetime](../dotnet-integration.md#engine-lifetime-and-memory)
for the remaining pinned-code and intern-table limits.

During runtime reconsultation, immediate directives use the private allocator and release
their instructions after execution. For static predicates and queued directives,
`ReloadCodeCache` groups blocks by source file and instruction length. Each slot
stores the definition identifier, fingerprint and published address. Ordered indexes
have a separate group. The loader checks the definition and compares every instruction,
relative branch target and constant value before reuse. A failed search leaves the
insertion cursor on an empty slot. If the insertion would exceed 75% occupancy,
the loader rehashes every entry, including collisions, without moving published code.
Groups double up to 64 slots and grow by half thereafter to limit spare capacity.
Generated program extraction and predicates extending installed compiled entries bypass
this comparison.

For a static fact eligible for reload reuse, the compiler omits the environment frame
if the normalized head has only constant arguments. Each `GetConstant` checks an
argument register and leaves the continuation intact. `Proceed` still runs pending
wakes after the whole head matches. A failed match uses ordinary backtracking.
Rules and heads with variables or compound arguments keep their frames.

Static replacements and queued goals can share constant slots across definitions
in the same program. The reload cache keeps two recent slot indices in each of
127 buckets and checks cell equality on a hit. It records new indices only after
accepting a new block. A discarded tail can become private dynamic storage, so
even a matching value there would be unsafe to share. Evicting a lookup entry
leaves every published operand valid. Dynamic clauses and immediate directives
keep their own constant pools.

An indexed static replacement can share individual clauses with earlier versions
of the same predicate. Each clause includes its head checks and resolved body.
When the loader discards a duplicate, it also removes the discarded constant slots
from the compiler's lookup before emitting the next clause. The loader then compares
the ordered clause addresses and first-argument keys to find a reusable entry point.
Repeated addresses retain separate positions, so duplicate answers and their order
survive. Inline try/retry chains still use whole-definition comparison.

The loader uses temporary heap cells to build each detached clause term. A static
`clause/2` retry keeps a reference to its original clause list and a fixed end position.
Reconsultation replaces the list, so an older reader can finish without keeping later
versions alive.

## Loading and rewriting

The reader consumes a name before checking whether an adjacent `(`
starts its argument list. Only ambiguous operator operands such as
`- mod(a,b)` need one extra token of lookahead. At each token the
lexer checks whether character conversion is enabled and the table
has mappings. An empty table lets it reuse source text directly.
A `char_conversion/2` directive takes effect before the next clause.

`ProgramLoader` first establishes the unit's module, imports, exports, and defined predicates. A
second pass rewrites and emits clauses. Language-level rewrites happen in the loader:

- A DCG rule using `-->/2` becomes an ordinary clause that threads a difference list.
- A predicate defined inside module `m` receives the qualified name `m:p`, and internal calls are
  resolved against module definitions and imports.
- An `op/3` directive is applied while the file is read, allowing later terms in that file to use
  the new operator.

The clause compiler and virtual machine receive ordinary resolved clauses after these rewrites.

Before replacing a source file, the validator copies visible predicate
signatures into private symbol tables. It estimates the space needed
from distinct builtins and defined entry points. Only the undefined
sentinel marks a gap, so compiled predicates count too. The estimate
can count a builtin with a definition twice. The live functor and atom
counts cap the respective estimates before applying the language mode's
minimum reservation.

The validator scans the entry table once, up to the number of interned
functors. It records consecutive runs of defined IDs as half-open ranges
and adds their lengths to get the exact definition count. An isolated
definition takes one integer, its functor ID. A longer run takes two,
the bitwise complement of its first ID and its exclusive end. The
negative first word distinguishes a run from an isolated ID.

The validator keeps the first 144 words on the stack, enough for
144 isolated IDs or 72 longer runs. When a range does not fit, the
validator rents a block of 16 words and doubles the block size for
each subsequent rental. It keeps earlier blocks in place.

Only the last block needs an explicit length. Every preceding block
is full or has one unused word because a two-word run moved to the
next block. A bit mask marks those short blocks. The validator keeps
the block references, mask and final length on the stack.
Both walks read the stack buffer first, then the blocks in order.
The validator returns all blocks after copying the signatures.

The validator reuses these ranges to estimate shared names when the
atom reservation exceeds 768 and the replacement text is shorter than
that reservation. It includes builtin names in the estimate.

A 1 KiB stack buffer tracks blocks of 32 atom IDs during name estimation.
Reusing a slot can count a name twice but cannot merge names or change
the exact definition count. The validator allows one additional atom
per source character, up to the original estimate. Both tables can grow
for new names and included sources. A rejected replacement discards them.

The validator merges distinct builtin functor IDs with defined predicate
IDs in live ID order. It sorts a private copy of the builtin IDs only
when needed. Up to 512 IDs fit in a stack buffer. Larger registries use
a rented array that the validator returns after the copy. The validator
walks the recorded ranges in order and includes builtins in gaps and
beyond the entry table. When a functor has both a builtin and
a definition, the validator installs both under the same private ID.

Within one validation module, consecutive predicates with the same
declaration properties share a private copy of those properties.
Each predicate keeps its own name and arity as the dictionary key.
Lookup gives the predicate a separate object before exposing it,
and enumeration does the same for all remaining entries in declaration
order. Import resolution can therefore compare predicate identity.
No validation entry shares mutable metadata with the live module.

A module creates its default operators, character conversions and flags
on first use. A module seeded from enclosing text can install those
settings directly. Validation copies any existing reader settings into
an independent module and leaves untouched defaults unallocated.
Prepared bodies and retained clauses stay with the live module.

## Standard library

The standard library is split by what requires direct machine access. Term sorting is native
because it depends on the runtime's standard-order comparison; list relations such as `append/3`
are Prolog because their declarative definitions are clearer.

The compiler embeds the bootstrap and standard library Prolog sources.
The first engine in each language mode reads them with the default
Modern reader, normalizes quoted text as character codes and compiles
the clauses in source order. Before applying extension visibility, it
saves the compiled library for later engines in that mode. Engines
starting concurrently wait for the first successful compilation.
The cache keeps no engine, machine or parsed clause tree.

While reading the fixed libraries, the reader passes the head and
body of a top-level infix rule directly to the compiler. The depth
check still counts the outer `:-/2` term. Nested rules keep their
syntax and the public reader still returns complete clauses. If a
directive, grammar rule, invalid head or reader diagnostic interrupts
this pass, the loader discards the collected clauses and reads the
whole source again with the ordinary program reader.

The cache stores the instruction stream in signed 16-bit words when
every opcode and operand fits. A single word outside that range keeps
the entire stream in 32-bit form. Each engine executes its own writable
32-bit copy, with the original word offsets and operand values.

After registering core builtins, each later engine checks the existing
atom and functor IDs against the cache in order. It interns the remaining
symbols, copies the constants and installs entry points and module
definitions locally. Engines share the immutable first-argument indexes.
Each engine keeps its own list for later additions, applies its mode's
extension visibility and restores the host's reader settings.

This reuse applies only to the fixed libraries during engine construction.
A library loaded into an existing program resolves that program's imports,
dynamic declarations and multifile predicates. Directives and grammar
rules require the ordinary first pass and disable caching. Deployed
NativeAOT applications need no separate standard-library files.

Each engine owns a writable bytecode array for its libraries and
user code. The initial allocation leaves room for small programs.
The first resize returns to power-of-two capacities. Growth copies
instructions at the same offsets, so existing calls and suspended
alternatives keep their addresses. A replacement validator borrows
a separate array and returns it before publication.

## SDK and generated facades

`DotProlog.Sdk` is additive to the .NET SDK. A `.dplproj` build parses and lowers Prolog source,
then reads a `.dpli` contract to generate a typed C# facade. The result is an ordinary assembly
consumable by C#, F#, and Visual Basic.

Build-time predicates become direct-threaded generated C# blocks and then CLR IL. Runtime-loaded
source continues to become DotProlog bytecode. Both target the same explicit heap, trail,
environment, choice-point, and continuation state, so either path can call the other. Both also
share one front end — the reader, the loader, and the clause compiler — and there is no separate
intermediate representation: the generated C# is translated from the clause compiler's bytecode
instructions, including the VM's first-argument index dispatch.

```text
SDK build  : reader -> loader -> bytecode -> generated C# -> Roslyn -> IL
plc build  : reader -> loader -> bytecode -> direct IL emission
Runtime    : reader -> loader -> bytecode -> DotProlog VM
```

Generated applications, facades, and Prolog test hosts do not embed or consult their build-time
source. Runtime `consult/1`, `ensure_loaded/1`, and database updates remain available and are never
converted into new CLR IL inside the process.

## Direct IL compiler

`DotProlog.Compiler.Cli` provides `plc`, which uses `DotProlog.CodeGen.IL` to serialize a managed
PE assembly with `System.Reflection.Metadata`. It emits no C# source. Both build-time backends
use the portable compilation model in `DotProlog.Compiler/CodeGeneration`.
Repeated method references share a metadata row within each emitted assembly, keyed by declaring
type, name, and full signature so overloads and calling conventions remain distinct.
Encoded signatures are also reused within an emission, with cache-owned parameter sequences
to preserve identity when callers reuse or mutate their arrays.

Direct IL preserves the loader's first-argument indexes for multi-clause static predicates.
Installation relocates clause targets and term keys into the receiving engine before running
directives. Selection and redo reuse the VM's index machinery: candidate clauses retain source
order, variables match every key, and a single candidate creates no choice point. Generated C#
uses the same relocated tables. The versioned installation reader also accepts older
images without index tables.

Fused IL uses an alternate clause chain when the first argument is unbound. The index-entry
primitive captures the first alternative and dispatches directly to the existing first clause.
Fallback targets are resolved from local block indexes only for unbound calls; bound calls go
directly to table selection without reading those targets.
Small generated retry/trust entries share the existing safe head blocks through static calls with inlining
requested; they do not duplicate the head IL. Wake-capable operations remain separately dispatched,
so resuming a wake cannot replay a clause-selection header. Bound arguments still use the index.

Each IL block statically calls the same `Machine.CompiledExecution` operations as the corresponding
C# blocks. The IL backend groups straight-line term, environment, and clause-selection operations
into one method, returning immediately on failure. Calls, wake-up checks, and other control-flow
operations remain separate blocks so resumption cannot replay a partially executed prefix. Branches,
continuations, and installed predicate entries retain explicit targets. Static delegates register
these blocks with the explicit machine. The installation
image holds only portable symbols, constants, module metadata, and registration/initialization
order; predicate instructions are IL methods, not serialized bytecode interpreted at startup.
Runtime consult/assert and the existing standard-library initialization retain their bytecode path.

The managed [independent ISO test](../reference/iso-part1-conformance.md#managed-direct-il)
loads one emitted assembly per source group in a collectible load context. Each group has
its own engine. The test host calls the assembly's `Install` method and runs its initializers
before checking each assertion. Only the managed test supplies this loader to the corpus runner.

The generated SDK publishing project replaces `CoreCompile` with a copy of the emitted assembly.
NativeAOT and the system linker produce the final target-specific executable. This project opts
out of surrounding `Directory.Build.props` and targets so an unrelated parent build cannot change
its input assembly. The compiler stages outputs in a sibling directory and publishes the complete
managed artifact set with a directory move, rejecting existing destinations.

See the [standalone compiler commands](../how-to/publish-nativeaot.md#compile-a-standalone-prolog-file).

## NativeAOT constraints

No NativeAOT-reachable path uses:

- `Reflection.Emit`;
- runtime Roslyn compilation;
- dynamic assembly loading; or
- reflection-based predicate discovery.

Builtins use explicit registration. A builtin ID indexes its implementation,
retry handler and functor ID in the program's registry. The compiler and
linter read the name and arity through the symbol table. Replacing a
registration changes future lookups while existing bytecode retains its
original builtin ID. Runtime consultation appends bytecode to the existing
program, so a native executable can load and execute a `.pl` file it did not
see during publish.

## Code map

| Concern | Source |
|---|---|
| Term representation | [`src/DotProlog.Runtime/Cell.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Runtime/Cell.cs) |
| Dispatch loop | [`src/DotProlog.Runtime/Machine.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Runtime/Machine.cs) |
| Instruction set | [`src/DotProlog.Runtime/OpCode.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Runtime/OpCode.cs) |
| Builtin registration | [`src/DotProlog.Runtime/CoreBuiltins.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Runtime/CoreBuiltins.cs) |
| Clause lowering | [`src/DotProlog.Compiler/ClauseCompiler.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Compiler/ClauseCompiler.cs) |
| Loading, modules, and DCGs | [`src/DotProlog.Compiler/ProgramLoader.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Compiler/ProgramLoader.cs) |
| Engine entry point | [`src/DotProlog.Compiler/PrologEngine.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Compiler/PrologEngine.cs) |
| Facade generation | [`src/DotProlog.CodeGen.CSharp/FacadeGenerator.cs`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.CodeGen.CSharp/FacadeGenerator.cs) |
| SDK targets | [`src/DotProlog.Sdk/Sdk/Sdk.targets`](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.Sdk/Sdk/Sdk.targets) |

## Editor tooling

The [language server plan](language-server.md) describes the stdio server, workspace and project
analysis, navigation, CLR bindings and the VS Code extension.

### Prolog source debugging

VS Code starts a dedicated process for each debug session. The bundled host selects the
Debug Adapter Protocol with `--debug-adapter`. Its default language server process continues to
analyze documents independently. Both protocols use length-prefixed UTF-8 messages. The adapter
routes program output to DAP events. The extension forwards program I/O to an optional
integrated terminal. Project launches evaluate MSBuild and use its source items, flags and mode.
The separate `--repl` process owns its engine and can enumerate solutions without entering a paused VM.

`SourceDebugger` instruments file-backed bytecode as it is compiled. A jump to the next instruction
marks each matched head, goal and successful clause return. The debugger records initialized variable slots and maps return
addresses to caller locations. On a stop, the execution thread walks the current VM environment links
and records dereferenced cells. The request thread expands terms under the session lock while
the worker waits. Resuming invalidates these references. A scratch heap renders detached dynamic
clauses. Coverage unions visited lines across fresh per-test sessions. Backtracking restores those links and bindings through
the ordinary VM machinery. Debug sessions keep tail callers and disable private code reuse to keep
source addresses stable. Ordinary runs, generated C# and emitted IL retain their normal optimizations.

### Compiled and mixed debugging

An SDK executable built with `-p:DotPrologDebug=true` or a direct IL program
built with `plc --debug` contains a separate versioned map of source points,
return addresses, exits and initialized variable slots. The builder translates
bytecode offsets to instruction indices. During installation the engine relocates
these indices through the actual registered block targets before preparation runs.
Debug IL uses one block per instruction so all these targets remain addressable.
Normal builds retain their existing block fusion, tail calls and image format.
The portable PDB remains independent of the Prolog variable map.

The generated entry point recognizes `--debug-adapter` only in instrumented builds.
It starts the shared DAP implementation in the application process. Standard input
and output carry framed messages. Console and engine I/O use the adapter's readers
and writers. The same statically referenced entry point survives NativeAOT publishing.
A runtime consult adds ordinary bytecode source points to the same engine.

For managed attach, VS Code starts a child `coreclr` session for the process it
spawned. The Prolog worker waits until that adapter confirms breakpoint configuration.
Each debugger owns its own frames and stepping. A .NET breakpoint suspends the whole
process, including the Prolog request loop. Continue the .NET session before issuing
more Prolog requests. NativeAOT supports the embedded Prolog debugger alone.
