# Language server implementation plan

DotProlog's language server adds editor services by reusing the parser and static linter.
It runs in a separate process over LSP stdio; editor operations never consult Prolog or execute
initialization goals. The implementation is staged so that each stage has an observable acceptance
check. The implemented stages back the stable VS Code extension release; the server is not a complete
editor integration and the post-release work below remains.

## Stage 1: protocol and file diagnostics — implemented

- `DotProlog.LanguageServer` produces `dotprolog-lsp`, targeting .NET 10 with AOT analysis enabled.
  It is non-packable and is not added to release workflows.
- A bounded reader validates incoming Content-Length framing before retaining a message: headers
  are limited to 8 KiB and bodies to 8 MiB. Malformed, truncated, or oversized frames receive a
  parse-error response and end the session with exit code 1; invalid JSON in a valid frame remains
  recoverable. StreamJsonRpc 2.26.154 supplies serialized, flushed output framing. An explicit JSON DOM formatter and
  ordered dispatch avoid reflection-based serialization and handler registration.
- `initialize`, `initialized`, `shutdown`, `exit`, and full-text `didOpen`, `didChange`, `didClose`
  notifications are supported. Unknown requests receive method-not-found errors; unknown
  notifications are ignored. Exit without shutdown returns 1; orderly shutdown/exit returns 0.
- Open/change publish parser and file-local semantic lint diagnostics with original DPL codes,
  severity, source, ranges, URI and document version. Closing clears diagnostics. Changes for
  unopened documents or non-increasing versions are ignored.
- Positions use UTF-16 offsets and zero-based lines, independent of Prolog character semantics.
- Source is analyzed from the incoming buffer. Virtual documents remain file-local; file documents
  now use the include workspace described below. Modes are selected at startup with
  `--mode modern|strict-iso`; Modern is the default.

Acceptance: framed protocol tests, malformed input and incomplete source, stale versions,
Unicode and all common line endings, non-execution of directives, native publish without AOT
warnings, and the same process smoke test against managed and native executables.

## Stage 2: workspace and responsive analysis — includes, project reload and background scheduling implemented

Implemented:

- Immutable open-document snapshots and a source-provider overload on `PrologLintSourceLoader`.
  The existing overload continues reading disk for CLI callers. File URIs are mapped to absolute
  paths; spaces, escaped characters and dot segments resolve to the same include identity.
  Windows uses case-insensitive path keys; other systems use ordinal keys, matching the loader.
  Symlink aliases and case aliases on case-insensitive non-Windows volumes are not unified yet.
- File documents expand literal `include/1` targets, preferring unsaved buffers over disk. Virtual
  documents such as `untitled:` retain file-local analysis because they have no include base path.
- Each root caches transitive include dependencies, including failed reads. Opening, changing or
  closing an included buffer reanalyzes affected roots with fresh reader state. Disk reads within
  an update share a text cache. Missing files, cycles and include-depth limits use existing DPL
  diagnostics; source is never consulted or executed.
- Loose-file roots use the existing whole-program linter over their include closure. With an
  explicit project, evaluated source items are analyzed together, including unopened files.
  Unsaved buffers override disk in both paths. Imports are resolved among supplied sources;
  external imported modules are not automatically loaded.
- Diagnostics are published at each physical source URI using that source's text for ranges.
  Open included files use the including context rather than adding standalone syntax errors for
  inherited operators. Shared roots merge duplicate findings; multiple distinct parent contexts
  may contribute distinct findings. Cycles use a deterministic representative root.
- Closing an included buffer restores disk analysis while a parent remains open. Its diagnostics
  can remain, without a document version. Removing the last owning root clears its diagnostics.
  Unchanged diagnostics are not republished; open-buffer versions are retained on dependency updates.
- `workspace/didChangeWatchedFiles` batches refresh dependent roots for created, changed and
  deleted files. Duplicate paths are coalesced, shared disk reads are cached once per batch, and
  unrelated events do not publish diagnostics. Files with open buffers ignore disk events until
  close restores disk analysis. The full batch is validated before any state is changed.
- When the client advertises `workspace.didChangeWatchedFiles.dynamicRegistration`, the server
  requests one `client/registerCapability` registration after `initialized`. It watches `**/*`
  for create/change/delete, because includes are not restricted to `.pl`. Registration responses
  are handled as responses; rejection logs a warning and leaves buffer editing available.

File watching is performed by the client. Clients without dynamic registration can configure and
send these notifications themselves. There is no server-owned filesystem watcher. Watch coverage
and exclusions follow the client workspace; includes outside that coverage need client configuration
or an open/change/close event to refresh them. The current native smoke test simulates a client and
verifies the wire exchange; actual editor watcher delivery remains unverified.

Project configuration:

- Start with `--project /absolute/path/app.dplproj [--configuration Debug]`. The server invokes
  `dotnet msbuild` with `-getProperty`, `-getItem` and `DesignTimeBuild=true`, without a target or
  restore switch. MSBuild evaluates imports, conditions, globs, item removals and linked paths.
  No new SDK task or target is needed. Build-time item additions inside targets are not included.
- The evaluated configuration captures `DotPrologLanguageMode`, `DotPrologFlags`, `RootNamespace`,
  `PrologCompile`, `PrologContract` and `PrologMapping`. Mode and flags govern project sources and
  their includes. Unrelated open files retain the default Modern mode.
- The server resolves [shared record mappings](../dotnet-integration.md#share-record-mappings-across-modules)
  once per project analysis, including explicitly linked files. Each `.dpli` needs a matching
  `.pl` source at the same path and stem. The SDK readers check the project language mode,
  declarations and references. Valid contracts supply imported predicate names and arities for
  call analysis. The contract linter checks source outputs against the declared types.
  CLR type, property and method binding still require a build.
- Diagnostics point to the physical file that owns the error. A duplicate declaration, cycle
  or missing name can be reported in a `.dplmap` file or a contract. An unreadable project file
  receives `DPL3032`. When the shared set is incomplete or invalid, the server defers contract
  checks until it can resolve the set. Source lint continues with the available information.
  Project declarations stay outside the Prolog source index.
- Project clients can send full-text changes for contracts and mappings. An unsaved declaration
  takes precedence over disk until close, including when a dependent contract is closed.
  In a selected project, VS Code synchronizes file-backed `dotprolog-contract` buffers for both
  `.dpli` and `.dplmap`. Excluded declarations stay out of loose source analysis. The server
  retains their open text in case a project reload adds them. In loose-file sessions, the
  extension provides highlighting alone for these formats.
- Project diagnostics begin after `initialized` and remain available for closed project files.
  Buffer and disk edits refresh their contents using the existing watcher path. Closing a project
  source restores disk analysis rather than removing it from the selected project.
- Evaluation runs as a child process with a 30-second timeout, captured stdout/stderr, and a
  controlled startup error for missing projects, invalid modes/flags or evaluation failure.
  `--project` cannot be combined with `--mode`; project settings are authoritative. Debug is the
  default configuration. Multi-target projects without a single evaluated TargetFramework are
  rejected rather than selecting one implicitly.
- In project mode, each validated file-notification batch reevaluates the selected project once,
  using the startup `--configuration`. This intentionally covers imports with arbitrary extensions,
  file-existence conditions and glob membership. Empty/virtual-only batches and invalid batches
  do not evaluate. Unchanged evaluated settings use ordinary dependency-based source refresh.
- Changed mode, flags, namespace or project file membership replace the project analysis together. Unsaved buffers
  and their versions survive the replacement. Removed closed sources have their diagnostics
  cleared; removed open sources fall back to loose-file analysis. Added sources are analyzed.
- Failed evaluation retains the last valid settings and still refreshes changed source contents.
  A `window/logMessage` error reports the failure, repeated identical failures are suppressed,
  and successful recovery logs an informational message. A later file notification retries.
- Reevaluation uses saved project/import files, not unsaved XML buffers. The selected project and
  Debug/Release configuration remain fixed for the process lifetime. Changes outside client watcher
  coverage require a notification or restart. Project references and package resolution remain planned.
- Project mode requires an installed .NET SDK even with the native server. The selected project
  and imports are trusted build configuration: MSBuild evaluation can run property functions and
  resolve SDKs. No build targets or Prolog goals are executed by this integration.

Background analysis:

- The protocol loop accepts document snapshots and disk events while one background worker evaluates
  and analyzes. A 150 ms trailing debounce coalesces rapid changes; parsing still uses complete text.
- Each update cancels the previous generation. Analysis uses a fork of the last committed workspace;
  superseded diagnostics, configuration and reload logs are discarded. Pending disk events survive
  cancellation so the next generation still reevaluates settings and refreshes affected sources.
- Publication and input acceptance share a gate, so an accepted newer generation cannot be followed
  by an obsolete publication. The client must keep draining stdout; slow output can delay dispatch.
- Cancellation is checked at clause, include and source boundaries and around lint passes. Individual
  clause parsing, synchronous file reads and lint passes are not forcibly interrupted. One worker
  bounds concurrent analysis, but an unfinished pass can delay the next results. No hard typing or
  process-exit latency guarantee is claimed.
- Shutdown cancels pending work and responds without waiting for analysis. Exit waits for worker
  cleanup. Cancelling a project evaluation kills its process tree and observes its captured streams;
  the existing 30-second evaluation timeout remains. These are internal cancellation tokens, not an
  additional analysis request capability. Document-symbol requests separately support `$/cancelRequest`.

Post-release work:

1. Add import dependency resolution and verify client watcher coverage in an actual editor.
2. Add multi-project selection and project-reference handling.
3. Resolve restored package/library sources without downloading dependencies during editing.
4. Measure typing latency on a pinned corpus and consider incremental text synchronization before
   incremental parsing; complete-file parsing remains the baseline.

Acceptance already covered: loader/linter diagnostic parity for a file with includes, unsaved
include edits, close-to-disk transitions, inherited operators, nested missing includes, cycles,
source ownership and Unicode ranges, duplicate merging, diagnostic cleanup, watch registration,
disk create/change/delete, nested invalidation and open-buffer precedence. Project tests now cover
MSBuild imports, configuration conditions, source removals, cross-file resolution, mode and flags,
and failure handling without builds or restores. Live reload tests cover imported settings,
source glob additions/deletions, membership changes, failure retention, recovery and unsaved
buffer preservation. Scheduler tests cover edit bursts, close during pending work, discarded obsolete
results and responsive requests/shutdown during blocked reevaluation. A process test verifies that
cancellation terminates real MSBuild evaluation and its descendant. Establish performance
measurements on a pinned corpus before accepting a latency target; 250 ms after debounce on a
2,000-line file is a proposed initial target, not a measured claim.

## Stage 3: symbols and navigation — implemented with conservative predicate rename

The first navigation increment provides a predicate outline through LSP 3.17
`textDocument/documentSymbol`, with the following behavior:

- Advertise `documentSymbolProvider` and return hierarchical `DocumentSymbol`
  results when the client advertises support, otherwise flat `SymbolInformation` results.
- Identify definitions by module, source name, arity and ordinary/DCG identity.
  Group clauses of the same predicate in each physical file; hierarchical results expose individual
  clause children for predicates with multiple clauses. Directives and declarations are not definitions.
- Use zero-based UTF-16 ranges from the analyzed text, with selection ranges on
  the original name/operator token, including quoting. Definition ranges cover parsed terms, excluding
  their terminating full stops. Synthetic heads without a name token use the head range.
- Use unsaved buffers and the same project/include reader context as diagnostics.
  Return only definitions physically owned by the requested URI. Untracked documents return an empty
  list; unopened evaluated project sources and retained includes can have outlines.
- Requests arriving during analysis wait for a current committed snapshot without
  blocking protocol input. Edits supersede pending analysis; cancellation and shutdown complete pending
  requests with RequestCancelled. An analysis failure completes them with RequestFailed.
- Preserve definitions recovered around incomplete clauses without inventing
  definitions for malformed heads. Never execute source. Managed and NativeAOT wire behavior must agree.

Parser name-span tests, source-symbol tests, workspace ownership tests and framed protocol tests
verify these requirements; real-process managed/native smoke tests verify the combined contract.
The generic internal analysis-failure response is implemented but has no fault-injection check.

The compiler exposes `PrologSourceSymbol` records through `PrologSourceSymbols.Analyze` using the
existing lint model. Records retain module, original arity, DCG identity, file ownership and token
ranges. The server caches these records and source text with each analysis; LSP formatting stays
outside the compiler. Symbols are labeled `module:name/arity` (omitting `user:`) or `name//arity`
for DCGs. Hierarchical results group clauses; flat results navigate to the first clause.

### Contract and mapping outlines

The project worker collects document symbols from the same parsed directives used for
contract navigation. In `.dpli` files, a single explicit namespace and module group the
local records, imports and exports. Duplicate scope declarations leave the entries at the
top level. Each import or export keeps its predicate indicator and its own selection range,
including multiple exports of one predicate. Import details identify the CLR method.
Export details show determinism and any explicit method alias.

In `.dplmap` files, shared records appear at the top level. Record children follow field
order. Inline records expose their fields where they are written. A named record reference
does not copy fields from another declaration into the outline. StrictIso omits named
records and imports. Complete declarations remain visible during incomplete edits.

Hierarchical ranges enclose all children, even when the scope directive comes last.
Selections cover the original name token, including quotes. Flat clients receive a location
in the requested document and the immediate container name for each child.

### Builtin hover — implemented

- Advertise `hoverProvider` and implement LSP 3.17 `textDocument/hover` with
  a predicate indicator, concise help and the name-token range. Honor the client's preferred
  supported format (`markdown` or `plaintext`), defaulting to plaintext.
- Resolve only statically identifiable calls by module and arity. Source-defined,
  imported, dynamic and multifile predicates must not be mislabeled as builtins. Unknown modules,
  unresolved imports, data terms, variables, comments and whitespace return null.
- Use source name spans and zero-based UTF-16 positions, including quoted names,
  operators and CR/LF line endings. Negative/malformed positions are invalid parameters; positions
  beyond a line clamp to its end, and positions beyond the document return null.
- Read current analysis snapshots with unsaved buffers and physical include
  ownership. Pending requests remain cancellable and do not block protocol input. Hover requests
  invalidated by accepted text/workspace changes return ContentModified; clients can retry.
- Include ordinary goals in rules, initialization goals, statically known
  metapredicate arguments/closures and ordinary goals inside DCG braces. DCG nonterminal calls and
  arithmetic expression terms are not ordinary builtin calls.
- Derive signatures from actual registrations/bundled libraries plus explicit
  compiler control forms. Hide internal `$` predicates. State when a predefined predicate is a
  Modern extension unavailable in StrictIso; never execute user source to obtain hover information.

Help covers statically identified calls in recovered complete clauses. Signatures come from the
existing runtime/library catalog; compiler control forms have explicit entries. A separate static
help catalog supplies summaries; entries without a specific summary receive a generic predefined
predicate description. No user-predicate documentation or dynamic call inference is claimed.
Builtin signatures are shown as `name/arity`, not argument modes or determinism guarantees.
Conflicting builtin/user resolutions for a shared include suppress hover rather than choosing one.

Position mapping supports CR, LF and CRLF. Parsing retains the reader's existing behavior: a `%`
comment terminated only by bare CR currently continues until LF or EOF, so following text has no
hover targets. The new line-position tests use valid parsed source independently of that limitation.
Actual editor hover rendering remains unverified.

Predicate rename now follows the conservative contract below, refusing edits when static analysis
cannot establish a complete, unambiguous set of affected source locations in the analyzed workspace.

### Completion contract — implemented

This increment targets LSP 3.17 word completion in both language modes; it changes no
execution semantics, build targets or package distribution.

- Advertise `completionProvider` and accept `textDocument/completion`,
  returning function/variable items with plain name insertion and explicit UTF-16 text edits.
  Labels distinguish predicate arities. Invalid positions return InvalidParams; unknown documents
  and unsupported lexical positions return an empty list.
- Offer visible source predicates and actual registered/library builtins,
  resolving local definitions, imports and user-module fallback with the compiler model.
  Hide internal names and unavailable StrictIso builtins. Explicit atom module qualification
  uses that module's resolution context; unknown or variable modules yield no suggestions.
- Complete unquoted identifier prefixes, including the unfinished final clause,
  and replace the full identifier containing the cursor. Offer named variables only from the
  current lexical clause, excluding the anonymous variable. Suppress comments, quoted literals,
  numbers and symbolic-name completion. Ordinary word suggestions are lexical.
  Recognized CLR argument positions use the contract rules below.
- Use current unsaved analysis snapshots, project sources and include contexts.
  Shared include contexts expose only candidates agreed by every context. Pending completion
  requests support RequestCancelled and return ContentModified when superseded by an edit.
- Build lexical and predicate indexes in the background worker without executing
  source or parsing on the protocol input loop. Verify completion through managed and NativeAOT
  stdio, including incomplete edits, variable scope, module visibility and Unicode ranges.

Automatic imports, quoted/operator-name completion and DCG-specific filtering are deferred.

Completion tokenizes the raw buffer with default Unicode lexical rules; it does not replay
`char_conversion/2` or reader flag changes while scanning partial words. Parsed definitions and
module visibility still come from the configured project/include analysis. Predicate arities are
callable arities (DCGs include their two generated arguments), and only recovered definitions are
candidates. A missing import conservatively suppresses uncertain builtin candidates. Comment and
quoted-token suppression uses the existing lexer, including its bare-CR line-comment behavior.

### Imported predicate completion

In a Modern project, word completion includes unique imports from validated, paired
`.dpli` contracts. The compiler checks visibility by name and arity in every applicable
module context. Source definitions and builtins take precedence. An unresolved dependency
that makes the binding uncertain suppresses the suggestion. Each completion shows
the static method signature alongside the same Prolog call count as hover and
CodeLens. The reference index matches the resolved declaration and arity, so
overloads have separate counts. Unsaved edits affect the next completion request.
If declarations are incomplete or the project configuration is stale, the server
omits the count.

The project worker builds one description per import for completion and hover.
It lists argument mappings, then expands record inputs and results in argument
order, including records in lists and arrays. The description shares the
48-field and 4,096 UTF-16 code unit limits of predicate hover. A repeated
mapping expands once. The live call count stays in the completion detail so
editing a call site leaves the documentation and insertion text unchanged.

Clients advertising `textDocument.completion.completionItem.snippetSupport` receive a
call snippet with a tab stop for each input and the final output. Import modes declare
types without parameter names, so the defaults are `Arg1`, `Arg2` and so on, then
`Result`. A numeric suffix avoids capturing an existing clause variable. The final stop
is after the closing parenthesis. Clients without snippet support receive the plain
predicate name. An existing argument list or arity suffix also selects plain insertion.

`verify-language-server-completion.py` compares suggestions with declaration
hovers for the F# and VB.NET providers in MultilingualShop, with and without
snippet support. The VS Code tests check the preview before insertion and
move the selection through snippet placeholders.

### CLR argument completion

Project mode adds `(`, `,` and `[` as completion triggers. A punctuation trigger
outside a recognized argument returns an empty list. Manual completion remains
available. Signature help and completion share the same call lookup, including
visibility checks and the active argument in unfinished clauses. A typed suggestion
requires one applicable import. Nested record fields and list or array elements
follow the declared mapping.

The server ranks matching variables using direct positions in a paired export
head, earlier imported goals in a simple conjunction and earlier arguments of
the current call. It keeps variables without clear evidence and omits known
incompatible shapes. These hints do not prove that a variable is bound or that an
integer fits a particular width. Record snippets use the mapped functor and fresh
field placeholders. Clients without snippet support receive plain compound terms.
For a named record, the completion detail shows the CLR type and the number of
constructor uses in parsed Prolog clauses. The server looks up the resolved
declaration in the same reference index as constructor hover and CodeLens.
Unsaved edits affect the next completion request. Inline layouts, incomplete
declarations and stale project configurations omit the count.

For each argument, the server formats the expected record layout once and
shares it across matching suggestions. Variables and constructors preview
the same fields. For lists and arrays of records, `[]` also previews the element
layout. The return slot shows the layout on existing variables, a fresh
result variable and `_`. Scalar slots have no layout. The preview describes
the contract even when the variable's value is unknown.

The preview shows the mapped functor, field order, Prolog and CLR types,
and nested records. Named records include the same
declaration location as record name completion in contracts. Inline records
show their fields without a declaration location. The preview shares the hover
limits of 48 fields and 4,096 UTF-16 code units. Truncation affects only the
documentation. Both snippets and plain text insert all fields.

Literal suggestions include booleans, numeric zero, the empty atom and empty list.
The empty string requires a consistent string reading across the source units.
The result slot offers variables and `_`. No provider code runs during completion.

### Signature help for imported predicates

The server handles `textDocument/signatureHelp` on the same committed snapshots as
completion. Opening a call or typing a comma triggers help. The server also advertises
closing parentheses, brackets and braces as retriggers. Each signature uses the Prolog
argument order. The final `out` argument receives the static method's return value.
Parameter documentation gives the corresponding CLR type. Clients that support label
offsets receive UTF-16 pairs, so two arguments with identical types remain distinct.
Other clients receive string labels.

For record inputs and return values, the parameter documentation includes the
same field layout as constructor completion. Lists and arrays retain their full
type in the heading and show the layout of the record element below it.
The analysis worker prepares this documentation when it resolves the import.
Each record preview includes up to 48 fields and fits within 4,096 UTF-16 code
units including the heading. The preview leaves the label and its offsets intact.

Each method signature shows its Prolog call count below the CLR method name
and types. The count uses the same resolved declaration as completion and hover.
An unfinished call can show several overloads, each with its own count. Only
resolved calls in parsed clauses contribute, including those in unsaved files.
If the project configuration is stale or declarations are incomplete, the
method signature and parameter mappings remain available without counts.

Parsed calls use the resolved predicate identity, including statically known meta-goals.
For an unfinished direct goal, the worker uses the same visible imports as completion.
It lists compatible arities in ascending order and drops shorter signatures as the
argument count increases. A quoted predicate can receive hints without being offered
as an unquoted completion. The lexical scan counts commas only at the call's own depth.
Nested terms, lists, braces, strings and comments do not advance the active parameter.
Unfinished indirect calls need a resolved goal before the server offers hints.

When a single import applies, signature help and completion follow the same path
through record fields, lists and arrays. The innermost matching constructor shows
the field names and Prolog types in declaration order. For named records, the
signature shows the constructor use count below the CLR type. It uses the same
declaration as constructor completion and CodeLens. One call can contain several
uses of a constructor, for example in a list. Inline records omit this count.

The active field's documentation shows the qualified CLR property and its type.
If the field contains a record directly or through lists or arrays, the layout
appears below that heading. The final line gives the enclosing property's
reference count, even when the preview is truncated. For example, a single
`pack([row(a), row(b)])` contributes one reference to the `Rows` field of
`pack/1` and two uses of `row/1`. The server looks up each field by mapping
identity and declaration position, so identical layouts stay distinct.
Signature help can follow an unfinished call, but only parsed clauses contribute
references. If the project configuration is stale or declarations are incomplete,
the server omits counts. The constructor label preserves the functor as written
in the source, even if the mapping key differs. The signature
identifies an input or a return value according to the enclosing import.

Closing a constructor restores the enclosing record or method and its count.
A nested expression without a matching mapping keeps the surrounding signature active. With competing
overloads, the editor continues to show the method alternatives.

`verify-language-server-signatures.py` checks the F# and VB.NET providers, both label
formats and unsaved changes in MultilingualShop. The VS Code tests check parameter
selection while moving through an inserted snippet.

### Record constructor definitions

For a project with named mappings, definition analysis pairs parsed heads and
resolved calls with their compound terms. The server follows one matching
import or export signature through argument positions, collection elements
and record fields. It checks each functor and arity before descending. An
inline record can contain a named record with its own declaration.

The index uses the mapping reader's object identity to distinguish declarations
with identical layouts. It retains source ranges and resolved sites after
analysis releases the clause trees. All expansions of an included file must
agree on the enclosing predicate and the mapping. Unfinished clauses and
ambiguous exports have no constructor target.

Go to Definition selects the mapping key in `.dpli` or `.dplmap`. For clients
supporting definition links, the origin covers the functor token and the
target range covers the directive. Constructor names are independent of
mapping keys and stay unchanged during mapping rename.

On a constructor argument, Go to Definition selects the property token in
`field/2`, including any quotes. It uses the same resolved argument spans as
inlay hints, even when the client has disabled hints. This works for shared,
local and inline records. For nested terms, a named constructor's functor
keeps its mapping target. Otherwise the innermost enclosing argument determines
the property. A definition link covers the parsed argument at the origin and
the whole `field/2` term at the destination.

Find All References on a Prolog constructor uses the same lookup as Go to
Definition. It returns the same results as a request on the third argument
of `clr_record/4`, including the originating constructor. With
`includeDeclaration` enabled, the server also includes that third argument
in physical file order. The first argument has its own `record(Name)`
references. These queries work independently of CodeLens. A predicate call
with the same spelling and arity still resolves through the predicate index.

### Record field inlay hints

In project mode, the server advertises `inlayHintProvider` and answers
[`textDocument/inlayHint`](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_inlayHint)
on the same snapshot as hover and Go to Definition. Each resolved constructor
contributes a parameter hint at the start of each argument. The label is the
mapped property name followed by a colon, with right padding and no text edits.
This includes inline records and records inside lists and arrays.

For clients advertising `textDocument.inlayHint`, the server returns a label
part with a plain-text tooltip and a location. The tooltip shows the qualified
property, its Prolog type, its CLR type and the same reference count as
the argument hover and CodeLens. A record field also shows its nested layout,
including the element type of a list or array. If project reevaluation fails or
declarations are incomplete, available hints retain their type information
and any resolved layout and omit the count.
The location selects the property
token in `field/2`, including quotes. Definition requests at that token select
the same property within the field declaration. Other clients receive a string
label with a tooltip on the hint. Both formats are complete in the first response.

The mapping reader reports property spans in field order during editor analysis.
The index associates them with each resolved record by object identity, so two
identical inline layouts can point at separate declarations.

Analysis checks that all expansions of an included file agree on the mapping
and field positions. It sorts labels by source offset. The server searches
this list for the first visible field and stops at the exclusive end of the
requested UTF-16 range.

When a label, tooltip, target or hint position in an unchanged open file changes, the server
requests `workspace/inlayHint/refresh` from clients advertising refresh support.
This includes changes to a property's count when another Prolog file gains or
loses a constructor. Changing a value in that file without changing the count
leaves the original tooltip unchanged. The server stores the layout with the
label so that editing a nested field refreshes the tooltip even when the outer
argument is a variable. Closing an unsaved mapping restores the saved layout.
`verify-language-server-inlay-hints.py` checks both client modes with
MultilingualShop.

### Mapped property references

Run Find All References on a constructor argument in Prolog or on the property
token of `field/2` in a `.dpli` or `.dplmap` file. Both return the same locations,
including the argument where the request started. Go to Definition and Find
All References share the same lookup for nested fields and constructor names.
The reference index groups constructor arguments by the
mapping file and the exact property token range. This separates identically
named properties even in two inline layouts in the same directive.

Each result selects the argument's parsed term, including a complete list or
nested constructor. Arguments come from the same resolved positions as inlay
hints, including exported heads and calls. A variable in a field position is
a use. A variable representing a whole record supplies no field positions.
The server returns results in physical file and source order, adds the property
token when `includeDeclaration` is true and counts an agreed shared include once.
The query does not change record name references or rename behavior.

### Contract CodeLens

In project mode, clients opt into the commands they implement through
`initializationOptions`. VS Code enables all four options.

| Option | Client command |
| --- | --- |
| `recordReferenceCodeLens` | `dotprolog.showRecordReferences` |
| `constructorReferenceCodeLens` | `dotprolog.showConstructorReferences` |
| `fieldReferenceCodeLens` | `dotprolog.showFieldReferences` |
| `predicateReferenceCodeLens` | `dotprolog.showPredicateReferences` |

When any option is enabled, the server advertises `codeLensProvider`
and answers [`textDocument/codeLens`](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_codeLens)
for open project declarations. It omits counts while project reevaluation
has failed or the contract and mapping set is incomplete.

Each record lens covers the mapping name in `clr_record/4`, including quotes.
It counts the resolved `record(Name)` uses that Find All References returns
with `includeDeclaration` set to false. These include nested fields and
collection elements. Local mappings are scoped to one contract. A matching
CLR type or Prolog constructor name alone contributes no references.

The constructor lens covers the functor in the third argument of `clr_record/4`.
Its title includes the functor and arity. Find All References on this token
selects each Prolog functor resolved to that mapping in a typed call or
exported clause head, including constructors inside lists and nested records.
The index distinguishes local and shared mappings even when they have the
same functor, arity and CLR type. Whole-record variables and unrelated terms
contribute no uses. The count excludes the declaration.

Each property lens covers the property token. Its title includes the property
name so fields on the same line can be distinguished. The argument index
supplies the count and excludes the declaration.

Each predicate lens covers the name in a resolved `clr_import` or `clr_export`
indicator. Its title includes the arity and the number of Prolog calls.
The count uses the same predicate identity and filtering as Find All References
with `includeDeclaration` set to false. It excludes clause heads, declarations
and calls from .NET code. Export aliases share calls to the underlying predicate.
An ambiguous import or an export with no matching definition has no lens.

Each command carries the document URI, version and token start. The client checks the
open document version and requests current references on click, since edits
can move references without changing the count.

When counts change in an unchanged open mapping or contract, the server
requests `workspace/codeLens/refresh` if the client advertised
`workspace.codeLens.refreshSupport`. The client handles edits to the
declaration document itself.

### Argument diagnostics for imported predicates

Project analysis retains unresolved goals during the compiler's definition lookup.
The shared contract linter checks exact matches for incompatible inputs. When the
arity differs, `DPL3057` suggests imports visible in every calling context. It
highlights the predicate token and replaces the generic `DPL3029` on that goal.
Only an exact match can bind to a declaration for navigation. An unsaved overload
can therefore clear the warning and enable navigation in the same snapshot.

The server issues warning `DPL3056` for each input that cannot pass the declared
conversion. A shared include must resolve to the same import and yield the same
mismatch in every context. Each clause retains its own `double_quotes` setting.

The check walks list spines iteratively and follows the bounded mapping structure
for records and collection elements. It reports the first offending subterm in each
argument. A variable or open tail could still acquire a compatible value. The final
argument unifies with the provider result. The check skips these unknowns, implicit
arguments and ambiguous bindings. It never loads provider assemblies or runs goals.

### Quick Fixes for a missing CLR result

The server advertises `textDocument/codeAction` for clients supporting literal
`quickfix` actions and versioned `documentChanges`. On an open project source,
a cursor or selection overlapping a `DPL3057` name can request **Add missing CLR
result argument (_)**. The edit inserts `, _` before the parsed closing parenthesis
or appends `(_)` to a bare call of a method with no inputs. The anonymous variable
discards the return value.

**Capture CLR result in Result** inserts a fresh variable at the same position.
The title previews the first available name from `Result`, `Result2`, `Result3`
and so on. The server walks the parsed clause, including the head and later goals,
and caches the choice during analysis. Comments, quoted atoms and neighboring
clauses do not reserve names. Capture requires every expansion of a shared include
to agree on the name. The server withholds capture if the source declares a character
conversion that could rewrite the name or its numeric suffix.

The linter identifies candidates during analysis. A single import must accept all
supplied inputs in every source context, with only the result position missing.
Known input mismatches, overloads, operator notation, incomplete project analysis
and failed reevaluation suppress both actions. The server uses the current snapshot
and ignores stale client diagnostics. Each action edits one call in one version of
the open buffer. It does not participate in Fix All.

`verify-language-server-project.py` exercises both providers in MultilingualShop.
An unsaved field change in `models.dplmap` updates warnings in `inventory.pl`.
Reverting the mapping restores the original diagnostics.

### Contract completion and record navigation

The project worker parses each contract and mapping once per analysis and uses the same
recovered clauses for diagnostics and the record index. Requests use the committed snapshot,
including unsaved text. Only evaluated contract and mapping items participate.

- In Modern mode, collect `clr_record/4` declarations before resolving references. Shared
  declarations are project-wide. A local declaration belongs to one contract. Match names
  case-sensitively and suppress ambiguous matches, including local and shared collisions
  in the affected contract.
- Index `record(Name)` in import and export modes and field types, including lists, arrays
  and fields of inline records. The CLR type and compound functor in a declaration are
  separate from its record name. Definition links select the name inside the declaration.
  References respect `includeDeclaration` and return physical UTF-16 ranges in file order.
- Scan tokens for completion so an unfinished directive or type can still produce suggestions.
  Filter directives by file kind and language mode. Replace the whole unquoted identifier
  and quote the inserted atom when needed. Comments and quoted strings suppress suggestions.
- For each visible record name, show the scope, CLR type and the two counts from record
  hover. References count resolved `record(Name)` uses in contracts and mappings, excluding
  the declaration. Constructor uses count mapped Prolog terms in parsed clauses.
  Unsaved edits affect the next completion request. If declarations are incomplete or
  project settings are stale, keep the scope and type and omit both counts.
- Include a plain text layout in completion documentation when the record resolves
  to a validated mapping. A valid shared layout remains available while the user
  types an unfinished contract. A recovered name without a resolved layout has
  no preview. The preview uses the same formatter as hover, with counts kept in
  the suggestion detail. It expands each nested layout once and limits the
  preview to 48 fields and 4,096 UTF-16 code units.

### Contract predicate navigation

The project worker adds predicate names from successfully read, paired contracts to the
source navigation index. The selectable token is the name in `Name/Arity`. A CLR type,
method, alias or argument name has no predicate target.

- For `clr_export/3` and `clr_export/4`, match the callable arity and the defining module
  in the paired source unit, including its expanded clauses. Multiple matching modules in
  that unit are ambiguous. Each alias leads to the same set of physical clause heads.
- For `clr_import/4`, a unique project declaration supplies a target for a statically
  identified goal with no source or builtin definition. Unknown qualifiers, unresolved
  imports and duplicate CLR bindings cannot supply a target. Go to Definition opens
  the contract or the originating `PrologClrImport` item. The build verifies the binding.
- With `includeDeclaration`, references include contract names and clause heads. Otherwise
  they return resolved calls only. A source rename that would leave a known export
  behind is refused.
- For `use_module`, try the exact path and then the path with `.pl` appended within the
  analysis snapshot. This follows the loader's search order without extra filesystem reads.

`ContractPredicateTests` covers aliases, includes, duplicate bindings and overlays.
`verify-language-server-project.py` follows both the F# and VB.NET bindings in MultilingualShop.

### CLR discovery and implementation navigation

After resolving references the SDK writes `DotProlog.references.json` under
`$(IntermediateOutputPath)`. It records the project, configuration, framework,
input timestamps and globally visible compiler assets. The project worker watches
the manifest as a dependency and indexes public static signatures from PE metadata.
Editor requests neither invoke a provider nor start a restore or build.

In a selected Modern project, `dotprolog/clrMethods` searches the index for up to
100 overloads. Framework methods require an explicit opt-in. The server returns
mapping choices or an explanation for unavailable candidates. The VS Code client
uses `dotprolog/prepareClrImport` to preview a contract or project edit. It checks
the selection again after confirmation and applies a single workspace edit.
The SDK and server read saved selections through the same contract parser.

For `textDocument/implementation` the server resolves a unique import, matches
its signature again in the implementation assembly and opens the corresponding
portable PDB. The first visible sequence point must identify a local C#, F# or
VB.NET document under the provider or project directory with a matching SHA-256
checksum. The client suppresses targets with unsaved edits. Missing or stale
symbols yield no implementation location. Definition navigation remains available.
The [CLR protocol test](https://github.com/kidoz/dotprolog/blob/main/tests/Integration/verify-language-server-clr.py)
exercises all three provider languages, both import previews and stale source.

### Contract predicate hover

Hover uses the same resolved name tokens as predicate navigation. The project worker
builds the descriptions from validated contracts and resolved record mappings. The
server never loads a provider assembly or calls its methods to answer a hover request.

- An import displays the declared static method and its expected parameter and return
  types in C# notation. The final Prolog argument receives the return value.
- An export displays the generated module class and uses the facade generator's
  signature, including aliases, output records, `Try` methods and streaming results.
  The argument list follows Prolog order. Hovering over a contract name selects that
  declaration. A source head or call shows all exports of that predicate.
- After the signatures, the hover shows record layouts in argument order,
  including records inside lists and arrays. Each layout expands once across
  all displayed signatures and nested fields. Two declarations with identical
  CLR types and fields keep their own names and source locations.
- Each entry includes determinism and the contract's project-relative path and line.
  Plain text and fenced Markdown use the origin token's UTF-16 range. The whole
  preview is limited to 48 fields and 4,096 UTF-16 code units before Markdown
  formatting.
- The last line shows the number of resolved Prolog calls in the current snapshot,
  using the same reference index as CodeLens. A source hover with several export
  aliases shows this count once. The server reserves room for the count when it
  truncates a long preview. If project reevaluation fails or declarations are
  incomplete, available signatures remain visible without a count.

`verify-language-server-hover.py` checks both formats in MultilingualShop, including
unsaved changes to methods and call sites and restoration on close.

### Record hover

In a Modern project, `textDocument/hover` works on the mapping name and functor
in `clr_record/4`, a resolved `record/1` use or a mapped constructor. The first
and third arguments of `clr_record/4` share a preview. The server uses the
declared layout even if the functor matches another mapping's name. It returns
the hovered token's UTF-16 range, including quotes, and the client's preferred
Markdown or plain text. The popup identifies the CLR type, Prolog functor and
arity. Named records also show the scope, declaring
file and one-based line number. Field order matches the constructor.
The displayed C# types come from the mapping. CLR binding still happens at build time.

For a named record, the last two lines show the same counts as CodeLens,
even when the client has disabled it. The first counts resolved `record(Name)`
uses in contracts and mappings. The second counts explicit Prolog constructors
bound to that mapping. Both exclude the declaration. Only the record at the
hovered token gets counts, even when the preview expands nested records.
The server reserves space for both lines when truncating a preview. It omits
both for inline layouts, incomplete declarations and failed project reevaluations.

In parsed clauses, hover uses the same constructor lookup as Go to Definition.
The range covers the functor, including any quotes. Hovering over a nested
constructor starts the preview at that record. Inline mappings have a layout
even when the project has no named records. They show an inline label and
field types without a declaration link.

The index retains the validated layouts from the mapping reader. It matches nested
layouts by object identity so identical types under different names retain their own
declaration sites. An unresolved, ambiguous or cyclic layout has no hover. A repeated
layout expands once per request. The preview stops at 48 fields or 4,096 UTF-16 code
units of text and marks truncation with an ellipsis.

### Mapped property hover

Hovering over a Prolog constructor argument or the property name in `field/2`
shows the qualified CLR property, Prolog type, CLR type and reference count.
For a record or a collection of records, the hover includes the same bounded
layout as constructor signature help. The final count belongs to the enclosing
property, even after truncation. For example, `box([item(a), item(b)])` has
one reference to the list property and two uses of the `item/1` constructor.
In Prolog, the range covers the innermost mapped argument, including a complete
list or quoted literal. A nested constructor's functor retains its record hover.
In a `.dpli` or `.dplmap` file the range covers the property token, including
quotes. The server uses
the same type description as the constructor's inlay hint and the same
argument count as CodeLens, even if the client has disabled both features.

The mapping reader supplies the file and token span for each field in
shared, local and inline records. The hover index associates each span with
its own record layout and field position, including unused declarations.
A property with no matching arguments shows `0 references`. A failed project
reevaluation or an incomplete set of contracts and mappings suppresses
property hover until the declarations are valid again.

### Shared record rename

Use `textDocument/prepareRename` or `textDocument/rename` on a shared declaration or a
resolved use. Both requests require a current project evaluation and a complete set of
readable, valid mappings and paired contracts. Recovered clauses remain available for
navigation while a declaration is incomplete. Rename waits until the error is fixed.

Check the new identifier with the mapping reader and reject collisions with any shared
or local declaration, even in a contract with no existing uses. Return one versioned
`documentChanges` edit using the current open document versions and null for closed files.
Only the name tokens in `clr_record/4` and matching `record/1` uses change. The server
quotes atoms when necessary and leaves application to the client. A same-name request
returns an empty edit. Local records and declarations outside the project are excluded.

### Definition navigation contract — implemented

This increment adds LSP 3.17 source navigation in both language modes without executing source.

- Advertise `definitionProvider` and serve `textDocument/definition`.
  Return `LocationLink[]` when `textDocument.definition.linkSupport` is true, otherwise
  `Location[]`. Use UTF-16 origin/name/clause ranges and preserve physical include ownership.
- Resolve statically known calls by module and callable arity, following
  imports, reexports and user-module fallback. Return every matching source clause, including
  multifile definitions. Predicate heads navigate to the same definition set.
- Traverse ordinary rule/initialization goals, DCG nonterminals and escaped
  goals, and statically identifiable meta-goals/closures. Exclude ordinary data, comments,
  literals, builtins, variable call targets, intrinsic controls and unresolved targets.
  Dynamic declarations alone are not source implementations; available source clauses can be targets.
- Read committed analysis snapshots containing current unsaved buffers,
  project files and include expansions. Conflicting shared/repeated include resolutions return
  no destination. Unknown documents or unsupported positions return an empty array.
- Reject malformed positions with InvalidParams. Pending requests support
  RequestCancelled and ContentModified using the positional-request scheduler contract.
  No request-time parsing, source execution or arbitrary disk loading is permitted.

`SourceDefinitionTests` verifies source identity, arities, reexports in both source orders,
DCG/meta-goals, multifile clauses, quoted/operator names and unresolved calls.
`DefinitionTests` verifies link negotiation, URI/range conversion, edits, target overlays, project
membership and conflicting shared/repeated includes.
`AnalysisSchedulerTests` verifies invalidation, retry, cancellation and shutdown for definition
requests. `verify-language-server-definition.py` exercises the wire contract,
Unicode, DCGs, reexports and target-buffer/disk changes through managed and native executables.
Import dependencies are analyzed before clients, preserving declaration order inside each module.
Cyclic import graphs use a bounded conservative fallback; no fixed-point completeness is claimed.
Navigation covers recovered complete clauses. Import loading remains limited to evaluated project
sources and include closures; variable binding inference, declaration-indicator navigation,
rename and actual editor UI validation are outside this increment.

### Find references contract — implemented

This increment adds LSP 3.17 `textDocument/references` for source predicates in both language modes.

- Advertise `referencesProvider`; require a boolean `context.includeDeclaration` and return
  deterministic, deduplicated `Location[]` with UTF-16 name-token ranges.
- Resolve the selected head or call by module, callable arity and shared physical source
  definitions. Search the analyzed project/include/buffer workspace. Separate unrelated loose
  programs that happen to define the same module/name/arity.
- Report ordinary calls, DCG calls and statically known meta-goals/closures using the same model
  as definition navigation. Include parsed clause heads only when `includeDeclaration` is true.
  Predicate indicators in Prolog source directives, variables, data, builtin calls and unresolved
  targets are excluded. Paired CLR contracts follow the declaration rules above.
- Require agreement across shared/repeated include contexts both at the selected occurrence and
  at each returned location. Unsupported/ambiguous selections return an empty array; uncertain
  candidate locations are omitted rather than guessed. Results are static findings, not a claim
  that every runtime reference is known.
- Update the background reference index with unsaved edits, disk changes, project membership
  and document close. Validate malformed parameters with InvalidParams. Pending positional
  requests support RequestCancelled and ContentModified; no request-time parsing, source
  execution or arbitrary file loading is allowed.

`SourceDefinitionTests` verifies the explicit head/call metadata. `ReferenceTests` covers
protocol validation, optional heads, UTF-16 locations, module/arity resolution, DCGs/meta-goals,
multifile clauses, loose-program isolation, includes, overlays, disk changes and membership.
`AnalysisSchedulerTests` covers reference cancellation, invalidation/retry and shutdown during
blocked reevaluation. `verify-language-server-references.py` checks the combined managed/native
wire behavior with a real evaluated project and client-first reexports. Dynamic binding inference,
references to declarations without source bodies, rename and editor UI validation remain outside
this increment. Definition navigation shares the strengthened include/program identity check.

### Predicate rename contract — implemented

This increment implements LSP 3.17 `textDocument/prepareRename` and `textDocument/rename` in
Modern and StrictIso modes. It changes editor analysis only, with no new language semantics.

- Enable rename only for clients advertising `workspace.workspaceEdit.documentChanges`.
  Advertise `{ prepareProvider: true }` when the client also advertises `rename.prepareSupport`;
  otherwise advertise boolean rename support. Preparation returns the name-token range and
  semantic name, or null when the snapshot cannot support rename.
- Return a `WorkspaceEdit.documentChanges` array with deterministic, deduplicated UTF-16 edits.
  Open buffers carry their accepted version; unopened files carry `version: null` as specified by
  LSP. The server never applies edits. Disk content is the last analyzed snapshot: clients must
  deliver file-change notifications and handle external changes when applying edits.
- Rename all clauses and statically resolved calls of the selected module/callable-arity identity,
  including DCG and known meta-call targets. Also edit explicit module exports, `export`, selective
  imports/reexports, `multifile`, `discontiguous` and `meta_predicate` names. Preserve module names,
  arities, data terms and unrelated loose programs. Whole-module imports need no textual change.
- Accept plain ASCII names matching `[a-z][a-zA-Z0-9_]*`, excluding builtin names, default operators
  and expansion hooks. Quoted source tokens with an eligible semantic name can be replaced by a
  plain identifier. Reject invalid/reserved new names with InvalidParams. Reject an existing new
  name of the same callable arity anywhere in an affected analysis, conservatively including
  other modules, with RequestFailed. A valid unchanged name returns an empty edit.
- Require every retained interpretation of each edited physical token to agree on its identity,
  role and source definition. Refuse ambiguous includes, missing/invalid source content, unresolved
  or cyclic imports, declarations without source bodies, variable goals or module qualifiers,
  dynamic declarations, reader-changing and unsupported directives, and reflective/database calls.
  Builtin calls must belong to an audited allowlist. These checks apply to the whole affected
  project/include analysis; an unrelated unsupported construct in that analysis can disable rename.
  Custom meta-predicates whose bodies invoke variables and nested closures needing additional
  argument propagation are deliberately unsupported in this first implementation.
- Recheck eligibility and collisions on every rename, even after successful preparation. Failed
  project reevaluation disables rename until recovery. Pending requests support RequestCancelled
  and ContentModified; an expected rename refusal does not invalidate the workspace or other requests.
  No request performs parsing, source execution or filesystem reads.

Scope is the evaluated project, retained include closures and open buffers. Consumers outside that
snapshot, external APIs and runtime-created references are not inferred. General atom/operator
rename, variable rename, formatting and editor UI integration remain out of scope.

`RenameAnalysisTests` covers compiler eligibility and declaration tokens. `RenameTests` verifies
edit application, solution preservation in both modes, imports/reexports, DCGs, includes, overlays,
collisions and failure recovery. `AnalysisSchedulerTests` exercises cancellation, superseded edits
and shutdown during blocked reevaluation. `verify-language-server-rename.py` checks the combined
contract over managed and native stdio, including project reload failure and recovery.

## Stage 4: editor and distribution — VS Code release implemented

`src/DotProlog.VSCode` supplies a TypeScript client using `vscode-languageclient`, source/contract
language registration, TextMate highlighting, snippets and server launch. Project files retain XML
editing. The negotiated server capabilities provide diagnostics, hover, Outline, completion,
definitions, references and versioned predicate rename through VS Code.

One client owns the window's Prolog buffers with one explicitly selected project or loose-file
session. Setting changes restart the server and synchronize unsaved buffers again. The client
launches a DLL using `dotnet`, or an executable directly, without a shell, `dotnet run` or a
`--stdio` argument. Dynamic client watchers deliver disk notifications, including arbitrary include
extensions. Workspace watch coverage and exclusions still apply.

Language services require Workspace Trust; syntax contributions remain available in Restricted Mode.
The workspace Node host keeps server and source locations together for remote development.
Browser-only and virtual workspaces are unsupported. Opening source triggers no builds or restores.

Local packaging bundles a managed server requiring the .NET 10 runtime, or a NativeAOT server for
an explicit platform target. Project mode still requires the .NET SDK. Packaging writes local
artifacts; the `vscode-publish.yml` workflow validates the four stable packages and publishes them
to the Marketplace with the environment-scoped OIDC identity after manual approval. See the
[extension guide](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.VSCode/README.md)
for installation and settings.

`tests/DotProlog.VSCode.Tests` exercises real Extension Hosts and server processes with isolated
profiles and temporary workspaces. The managed and native package CI matrix runs integration and Restricted
Mode checks on both the manifest's minimum VS Code version and current stable for each OS.
`VSCODE_VERSION=minimum` derives the exact lower bound from the tested extension's manifest;
an exact version or `stable` can also be selected. The host reports its actual version and fails
if it differs from an exact/minimum selection, even with an executable override.
Native jobs build on matching Windows x64, Linux x64 and macOS arm64 hosts, install the VSIX
through VS Code's CLI, preserve installed executable permissions and run protocol smoke checks with
an empty executable search path and isolated `DOTNET_ROOT`. Project editor tests retain SDK access.
A second independent editor client, other native architectures and Rider integration remain future work.

Acceptance: clean installation, editor diagnostics from an unsaved file, server restart/recovery,
configuration, and native executable operation without a separately installed .NET runtime.

## Try the current server

Build once, then configure an LSP client to launch the DLL directly. Do not launch `dotnet run`
from the editor: build output can contaminate the protocol's stdout.

```sh
dotnet build src/DotProlog.LanguageServer
# Server command: dotnet
# Server arguments (use an absolute DLL path in the editor):
dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll --mode modern
```

For an explicit project (use an absolute DLL path in an editor):

```sh
dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll --project samples/TextGrammar/TextGrammar.dplproj --configuration Debug
```

The process expects LSP frames on stdin; it is not an interactive command prompt. It advertises
full-text synchronization only. Background analysis supports includes for file documents.
Document symbols provide predicate and contract outlines. Builtin hover provides signatures, short help and
language-mode notes; completion suggests predicate names and current-clause variables; definitions
navigate to source clauses across the analyzed workspace; references list known calls and
optionally clause heads; rename returns versioned edits when its conservative eligibility checks
pass and the client supports versioned workspace edits. The VS Code extension exposes these services.
Project mode analyzes all evaluated sources;
loose-file mode analyzes include closures. No performance or
cross-platform NativeAOT claim is made from the initial host check.

## Verification

```sh
dotnet test --project tests/DotProlog.LanguageServer.Tests
python3 tests/Integration/verify-language-server.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
dotnet publish src/DotProlog.LanguageServer -c Release -r osx-arm64 -p:PublishAot=true -p:IlcTreatWarningsAsErrors=true -o /tmp/dotprolog-lsp-native
python3 tests/Integration/verify-language-server.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-project.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-project.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-reload.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-reload.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-cancellation.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-cancellation.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-symbols.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-symbols.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-hover.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-hover.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-completion.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-completion.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-definition.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-definition.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-references.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-references.py /tmp/dotprolog-lsp-native/dotprolog-lsp
python3 tests/Integration/verify-language-server-rename.py dotnet src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll
python3 tests/Integration/verify-language-server-rename.py /tmp/dotprolog-lsp-native/dotprolog-lsp
```

Replace the RID and executable suffix for the host. The smoke test is repeatable and has a
40-second diagnostic deadline around the 30-second evaluation limit, a 5-second shutdown response
limit and a 10-second exit limit. Tests wait for specific diagnostic URI/version pairs; request replies
do not imply analysis completion. The POSIX cancellation fixture uses trusted MSBuild property functions
to stall evaluation and spawn a child, then checks request/shutdown responses within 2 seconds and
process-tree cleanup. It verifies wire output and exit status for either managed or native executables.

## Verification evidence

Installed-package validation at `8d8f3d4` on 2026-11-03 is tracked by
[the managed/native CI run](https://github.com/kidoz/dotprolog/actions/runs/41681224293).
All six managed jobs passed. Native results are:

| Native target | VS Code 1.91.0 | VS Code 1.144.1 |
| --- | --- | --- |
| Windows x64 (`win-x64`) | Passed | Passed |
| Linux x64 (`linux-x64`) | Passed | Passed |
| macOS arm64 (`osx-arm64`) | Passed | Queued for a hosted runner |

Each completed job passed six launch/grammar tests, installation through the selected editor's CLI,
eight editor integration tests and one Restricted Mode test. Native publish produced no trimming or
AOT warnings. Native jobs also exercised initialization, Unicode diagnostics, debounced edits,
include overlays, disk changes, shutdown and early exit with an empty `PATH` and isolated
`DOTNET_ROOT`, using the installed executable with its original permissions and no managed-server
DLL fallback. Project editor checks retained SDK access. Completed jobs uploaded their VSIX files;
native jobs also uploaded debug symbols. The macOS native stable job remains unverified in CI while
queued; the same installation, protocol and editor checks passed locally on macOS arm64 for both
versions. Its first runner request stayed unassigned for over fifteen minutes; only that job was
retried on the same commit, retaining the other eleven successful results. Other native architectures
and older Linux distribution baselines were not tested.

Cross-platform managed-package validation passed all six jobs on 2026-11-03 at `c23c5a6` in
[the VS Code CI run](https://github.com/kidoz/dotprolog/actions/runs/41678580961):

| Host | VS Code 1.91.0 | VS Code 1.144.1 |
| --- | --- | --- |
| Windows x64 | Passed | Passed |
| Linux x64 | Passed | Passed |
| macOS arm64 | Passed | Passed |

Each job passed formatting, TypeScript compilation, six launch/grammar tests,
managed VSIX packaging, eight editor integration tests against the extracted package and one
Restricted Mode test. Each uploaded its VSIX artifact. The minimum editor used Node 20.9.0;
stable used Node 24.22.1.

The preceding run exposed a Windows URI conversion defect: the `%3A` drive separator sent by
VS Code left an extra leading slash in the server's local path. Includes acquired duplicated
drive prefixes, and disk notifications did not match project source paths. Normalizing that
drive prefix fixed both failing editor cases. Regression coverage checks document identity,
include loading and disk updates, including filenames with spaces, `#` and literal `%3A`.
A clean-source local language-server run passed 133 tests and skipped two Windows-only cases.
Native packages were not exercised by this matrix.

Minimum/current-stable compatibility verified on macOS arm64 on 2026-11-03 using a freshly
packaged and extracted managed VSIX:

| VS Code | Embedded Node | Editor integration | Restricted Mode |
| --- | --- | --- | --- |
| 1.91.0 (declared minimum) | 20.9.0 | 8 passed | 1 passed |
| 1.144.1 (stable resolved for this run) | 24.22.1 | 8 passed | 1 passed |

The first minimum-version attempt failed before test execution because Node 20.9 could not
`require()` Mocha 12's ESM entrypoint. Bundling the serial test harness as CommonJS fixed the
failure; the extension's engine range and runtime dependencies did not need changes. The harness
remains outside the VSIX. A deliberate mismatch (requesting 1.91.1 with a 1.91.0 executable)
was rejected by the in-host version assertion. Six launch/grammar tests, TypeScript compilation
and Prettier also passed. The GitHub Actions matrix now covers minimum/stable on Windows, Linux
and macOS; remote CI execution and native packages were not rerun for this compatibility increment.

VS Code extension verified on macOS arm64 on 2026-11-03 with VS Code 1.130.0 and .NET SDK 10.0.403:

- Six launch/grammar checks passed, and the language server suite passed all 132 tests.
- The managed and native VSIX payloads passed eight real Extension Host tests each: unsaved
  diagnostic updates and cleanup, hover/Outline/completion/navigation/references/rename, arbitrary
  include-extension disk watching, restart and crash recovery with unsaved buffers, saved project
  import reloads, language identities and recovery after an invalid server override.
- A separate Restricted Mode Extension Host retained language registration and started no server.
  That runner deliberately avoids the test helper's default trust-disabling argument.
- Native publication for `osx-arm64` completed without warnings. Both VSIX packages include
  dependency notices and exclude source, tests, npm dependencies and debug symbols.
- TypeScript compilation, Prettier, the strict documentation build and `git diff --check` passed.

The Windows/Linux managed-package CI matrix is configured but was not executed locally. Native
packages for other targets remain unverified. Marketplace publication is a manual release step in
this repository; local verification prepares and checks the stable packages but does not publish them.

Verified on macOS arm64 on 2026-11-02:

- `DotProlog.LanguageServer.Tests`: 132 passed, zero failed or skipped, after a warning-free
  single-worker build (`dotnet build tests/DotProlog.LanguageServer.Tests --no-restore -m:1 -nr:false`).
- `DotProlog.Compiler.Tests`: 3,028 passed, zero failed or skipped, including rename analysis,
  source definitions, builtin hover and import-resolution regressions. After adding two further
  cases, the focused rename suite passed all 27 tests (cycles and nested static meta-goals included).
- The previous syntax baseline had 464 passing tests, including lexical completion and Unicode
  identifiers. Syntax code was unchanged and that suite was not rerun for predicate rename.
- The earlier CLI baseline had 53 passing tests; the CLI suite was not rerun for this increment.

Current rename, reference, definition, completion, hover, document-symbol and background-analysis checks:

- All ten smoke scripts passed against both managed and macOS arm64 native executables.
  The new rename script verifies versioned UTF-16 edits, unchanged source files before client
  application, DCGs, selective imports/reexports, current overlays, invalid names, collisions,
  unsupported/indirect calls, and failed project reevaluation followed by recovery. Unit tests
  also apply returned edits and preserve query solutions in Modern and StrictIso modes, check
  ambiguous/repeated includes, and isolate expected failures from other queued requests.

- The reference smoke test passed against managed and native executables: optional heads,
  exact UTF-16 call locations, DCG/meta-calls,
  unrelated loose-program isolation, real-project reexports, unsaved overlays, disk updates,
  project source removal and close cleanup. Unit tests additionally verify that ambiguous
  shared/repeated include positions are omitted both as origins and candidate results.
  Actual editor reference UI remains unverified.

- The definition smoke test passed against managed and native executables: links and plain
  locations, UTF-16 origin/target ranges,
  multiple clauses, DCGs, reexports with clients first in evaluated project order, unsaved target
  overlays, disk changes and close cleanup. Unit tests additionally check multifile predicates,
  custom meta-goals, shared/repeated include conflicts, and a token interpreted as data in one
  include context and a goal in another. Actual editor navigation UI remains unverified.

- The completion smoke test passed against managed and native executables: capability negotiation,
  UTF-16 replacement of a whole identifier, incomplete unsaved buffers, clause-local variables,
  module visibility and explicit qualification, source shadowing, comment exclusion, close cleanup
  and StrictIso filtering. Unit tests additionally cover repeated/shared include contexts, an
  unfinished include with no parsed clauses, project membership changes and request cancellation.

- The hover smoke test passed against managed and native executables: negotiated Markdown/plaintext,
  UTF-16 positions after supplementary Unicode characters, quoted names, source shadowing, exclusion
  of ordinary data terms, current unsaved edits, close cleanup and StrictIso availability notes.

- The symbol smoke test passed against managed and native executables: hierarchical and flat
  responses, Unicode selections, multi-clause predicates, DCGs, recovery from incomplete syntax,
  current unsaved edits and close cleanup. An actual editor outline UI remains unverified.

- The process smoke command passed against managed and native executables, covering the original lifecycle,
  include overlays, and a live session that mutates disk files between LSP notifications.
  The live check covers registration, change/create/delete, overlay precedence and close recovery.
  A burst of 20 edits publishes only the final version after debounce.
- The project smoke script passed against managed and native executables. It uses a real imported
  project with a deliberately failing InitialTargets
  target; evaluation succeeds without executing it or creating `obj`. Debug/Release flags, source
  removal, cross-file resolution, strict-mode diagnostics and invalid-flag errors are checked.
- The live-reload smoke script exercises real MSBuild imports, mode/flag changes, added/deleted
  globbed files, invalid-settings retention and recovery, preserved buffers, and source removal.
  It uses 40-second response deadlines around the server's 30-second evaluation limit.
- The cancellation script passed against managed and native executables with real MSBuild blocked
  inside evaluation: requests and shutdown responded within their 2-second limits, and evaluation
  and its child process terminated. This is a bounded test, not a general performance benchmark.
- A repeated lifecycle regression test verifies responses are flushed before server exit returns;
  direct stream-backed pipes avoid the earlier background-writer completion race.
- The NativeAOT publish command above completed with no warnings or AOT suppressions.
- CSharpier checked the changed feature files; `git diff --check` passed.

Windows/Linux native runs and editor-client verification remain unmeasured. The full repository
integration/conformance suite was not rerun for this predicate-rename increment.

## Design references

- [MSBuild evaluation-only queries](https://learn.microsoft.com/en-us/visualstudio/msbuild/evaluate-items-and-properties)
- [LSP specification](https://microsoft.github.io/language-server-protocol/)
- [LSP 3.17 rename contract](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_rename)
- [LSP 3.17 workspace edits](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#workspaceEdit)
- [LSP 3.17 references contract](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_references)
- [LSP 3.17 definition contract](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_definition)
- [LSP 3.17 completion contract](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_completion)
- [LSP 3.17 hover contract](https://raw.githubusercontent.com/microsoft/language-server-protocol/gh-pages/_specifications/lsp/3.17/language/hover.md)
- [StreamJsonRpc transport extensibility](https://microsoft.github.io/vs-streamjsonrpc/docs/extensibility.html)
- [StreamJsonRpc NativeAOT restrictions](https://microsoft.github.io/vs-streamjsonrpc/docs/nativeAOT.html)
- [VS Code language server guide](https://code.visualstudio.com/api/language-extensions/language-server-extension-guide)
