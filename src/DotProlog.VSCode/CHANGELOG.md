# Changelog

## 1.2.0

- Restart the language server after a crash even when several queued writes fail
  as the old process exits.

- Look up `dotnet` only in absolute directories on `PATH` for language services,
  builds, tasks, debugging and the REPL. Explicit executable paths still work.

- Debug SDK projects, directly emitted IL and NativeAOT applications from the
  editor. Attach the C# debugger before initialization for mixed sessions.
  VS Code 1.91 now uses an inline adapter to avoid a late exit notification.

- Start a project from a helper file, use an integrated debug terminal and
  discover SDK tasks. Inspect compound terms, retry points and dynamic clauses.
  Add conditions, hit counts, logpoints and predicate or exception breakpoints.
- Query editor selections in the REPL. Run, debug and cover zero-arity
  `test_*` predicates in Test Explorer.

- Run the active Prolog file or an SDK project in a terminal. F5 starts the
  source debugger with line breakpoints, stepping, call stacks, clause variables
  and interactive input in the Debug Console.

## 1.1.0

- **DotProlog: Import CLR Method** finds overloads in a built Modern project
  and previews a contract declaration or build selection. **Go to Implementation**
  opens matching local C#, F# and VB.NET source. Contract tooling recognizes
  additional integer widths, single precision, decimal, GUID and time types.

- CLR import suggestions now preview record inputs and results, including
  nested records in lists and arrays. Argument suggestions show the expected
  layout on variables, constructors, `[]` and discarded results. Long
  signatures leave room for the live call count in signature help.

- Hover over a CLR import or export in a contract or Prolog clause to inspect
  record inputs and results. The preview expands each layout once across all
  displayed signatures and keeps the Prolog call count visible.

- Hover over a mapped property, its Prolog argument or its inlay hint to
  preview nested records. Editing a nested field updates the tooltip even
  when the argument is a variable.

- Constructor signature help previews nested record fields, including records
  inside lists and arrays. The final line shows the enclosing property's
  reference count, even when the layout is truncated.

- Signature help previews the fields of record inputs and return values,
  even when the argument is a variable. Lists and arrays show the layout
  of their record elements.

- Constructor suggestions in `.pl` files preview field order, Prolog and CLR
  types, and nested mappings for named and inline records.

- Preview a record before accepting its name in a contract or mapping. The
  suggestion shows the declaration location, field order, Prolog and CLR types
  and nested mappings.

- Record name suggestions in `.dpli` and `.dplmap` show the number of mapping
  references and Prolog constructor uses. Both counts reflect unsaved edits
  and appear when the project declarations are valid.

- Signature help for named records shows the constructor use count below the
  CLR type. The active field retains its own reference count.

- Signature help shows the Prolog call count for each CLR method overload.
  The count includes unsaved calls once their clauses parse.

- CLR import suggestions show the Prolog call count beside the method signature.
  The count includes unsaved edits and tracks each arity separately.

- Named record suggestions show the number of constructor uses beside the
  CLR type. The count includes unsaved changes in other Prolog files.

- Signature help inside a record constructor shows how many times the active
  property is used in parsed Prolog clauses, including unsaved edits.

- Hover over a constructor argument or its inlay hint to see the mapped CLR
  property, Prolog and CLR types, and the number of references across Prolog
  files. Counts update as you edit other files, even before saving.

- Press **Shift+F12** on a constructor argument to find all uses of its
  mapped property across Prolog files, including unsaved edits.

- Press **F12** on a constructor argument to jump to its mapped property
  in a `.dpli` or `.dplmap` file. This works for nested and inline records.

- Press **Shift+F12** on a mapped Prolog constructor or on the third argument
  of `clr_record` to find constructors for the same mapping. You can also
  click the constructor count above the declaration.

- Hover over the mapping name or functor in `clr_record`, a `record(Name)` use
  or a mapped Prolog constructor to see the field layout and both counts,
  even with CodeLens disabled.

- Click the CodeLens count above `clr_record` to open uses of a shared or
  local mapping, including references in nested types and unsaved edits.

- See the current Prolog call count below the CLR signature when hovering
  over an import, export, clause head or resolved call.

- Click the CodeLens count above `clr_import` or `clr_export` to open the
  resolved Prolog calls. Counts update as you edit other files.

- Hover over a property in `field/2` to see its qualified CLR name, Prolog
  and CLR types, and the number of matching Prolog arguments.

- Click the CodeLens count above a mapped property to open its Prolog
  arguments. Counts follow unsaved edits across files.

- Use **Find All References** on a property in `field/2` to find the corresponding
  arguments in Prolog constructors, including nested records and collections.

- Hover over a record field hint to see the qualified CLR property, Prolog type
  and CLR type. Follow the label link to its property in a local, shared or
  inline record mapping.

- See property names beside the arguments of mapped record constructors in
  Prolog source. Inlay hints follow nested records and update when a mapping
  changes in another open file.

- Hover over a Prolog record constructor to see the mapped CLR type, field order
  and property types. The popup follows nested records and unsaved edits to
  shared, local and inline mappings.

- Press **F12** on a mapped record constructor in a Prolog clause to open its
  local or shared `clr_record` declaration. This works in imported calls,
  exported predicate heads and calls to those exports.

- See the current property and its Prolog and CLR types while filling in a mapped
  record. Signature help follows nested records in inputs, results and collections.

- Complete CLR call arguments with matching clause variables, record constructors
  and literals. Suggestions follow nested record fields and collection elements.
  Result positions offer a fresh variable or `_` alongside existing variables.

- Choose **Capture CLR result in Result** on `DPL3057` to bind a missing return
  value. The action shows the first available name in the clause, starting with
  `Result`, `Result2`, and `Result3`.

- Use **Add missing CLR result argument (_)** on `DPL3057` to discard the return
  value when the call already supplies all inputs to a unique CLR import.

- Show the expected signatures in warning `DPL3057` when a call has the wrong
  number of arguments for a visible CLR import. The warning highlights the name
  and includes the final result argument.

- Warn when a known Prolog input cannot be passed to an imported CLR method.
  Follow warning `DPL3056` to the incompatible argument, record field or list element.
- Show signature help for imported CLR predicates. Highlight the current input or
  return value and show its Prolog and CLR types, including in unfinished calls.
- Complete imported CLR predicates in Prolog files. Inspect the declared method signature,
  then use Tab to fill the inputs and result without overwriting existing arguments.
- Hover over a predicate in a project contract or its Prolog source to inspect the CLR
  method, argument modes, mapped types, determinism and declaration location.
- Follow CLR exports to Prolog clauses and imported calls to their contract declarations
  with F12. Find references on either side with Shift+F12.
- Navigate project contracts and shared mappings in Outline. Expand a module to see CLR
  imports and exports, or expand a record to jump to its fields.
- Hover over a shared or local record name to see its CLR type, Prolog functor,
  fields, nested mappings and declaring file, including unsaved edits.
- Rename a shared record with F2 across project mappings and contracts. Check for local
  and shared name conflicts before offering edits.
- Complete CLR directives and record names in project files. Use Go to Definition and
  Find All References on shared and local record names, including unsaved edits.
- Highlight CLR directives, argument modes and types in contracts and shared record mappings.
- Refresh diagnostics across a selected project while editing `.dpli` and `.dplmap` files,
  including unsaved edits restored after a server restart.

## 1.0.0

- Release the extension on the Marketplace stable channel with no preview or pre-release flags.
- Include Prolog and contract syntax highlighting, snippets and language configuration.
- Bundle the DotProlog language server for live diagnostics, completion, hover, Outline,
  definitions, references and conservative predicate rename.
- Support explicit project selection, language modes, workspace trust and server recovery.
- Provide a universal managed package and native packages for Linux x64, Windows x64 and macOS arm64.
- Keep the documented limitations: no formatting, debugging, query execution or contract diagnostics;
  one selected project per window; browser-only and virtual workspaces are unsupported.
- Add the DotProlog extension icon and Marketplace listing assets.

## 0.1.0 (preview)

- Add Prolog and contract syntax highlighting, snippets and language configuration.
- Bundle the DotProlog language server for live diagnostics, completion, hover, Outline,
  definitions, references and conservative predicate rename.
- Support explicit project selection, language modes, workspace trust and server recovery.
- Provide a managed package and native packages for Linux x64, Windows x64 and macOS arm64.
- Add the DotProlog extension icon and Marketplace listing assets.
