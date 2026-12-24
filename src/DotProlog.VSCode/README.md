# DotProlog for Visual Studio Code

![DotProlog — Prolog on .NET](images/banner.png)

Write Prolog with diagnostics, completion, hover documentation and navigation powered by
DotProlog's bundled language server. DotProlog supports .NET 10 and .NET 11 projects.

## Features

- Prolog highlighting, brackets, comments and snippets.
- Parser and lint diagnostics for unsaved `.pl` files and their includes.
- Builtin hover, predicate Outline, predicate and clause-local variable completion.
- Definitions, references and conservative predicate rename across analyzed sources.
- One explicitly selected `.dplproj` per window, with evaluated mode, flags and source items.
- Live project diagnostics for `.dpli` contracts and shared `.dplmap` files.
- Outline, directive completion and navigation for CLR modules, imports, exports, records and fields.
- CLR import suggestions with method signatures, Prolog call counts and editable argument placeholders.
- Argument suggestions for matching variables, mapped constructors and literals. Unknown variables remain available.
- Record previews in completion, hover and signature help, including nested fields and collection elements.
- Signature help highlights the active input, return value or constructor field and shows its CLR type.
- Warnings for incorrect CLR call arity and incompatible inputs, including nested fields and list elements.
- Inlay hints label constructor arguments. Hover over a label, argument or property for its types and reference count.
- **F12** opens a constructor's mapping or an argument's property. **Shift+F12** lists uses across Prolog files.
- Click CodeLens counts to find Prolog calls, mapping references, constructor uses or property references.
- Record name completion in `.dpli` and `.dplmap` with declaration locations, mapping references and constructor counts.
- Rename shared record mappings across the selected project.
- Server restart, output and bounded automatic recovery after server crashes.
- Highlighting for CLR directives, argument modes, types and fields in both declaration formats.
- XML editing for `.dplproj` files.

![Prolog syntax highlighting and predicate outline in VS Code](images/editor.jpg)

Prolog diagnostics update as you type, including changes in unsaved included files.
With a project selected, renaming a shared record in an unsaved mapping also updates the
Problems panel for every contract that uses it.

## Run and debug

Open a trusted folder and press **F5** in a Prolog file. With a single enclosing
`.dplproj`, even F5 in a helper module starts the project. **DotProlog: Select Project**
pins a project in the workspace settings for analysis and execution. If multiple
projects share the same directory, the launcher remembers your choice. Select
**Loose files** to clear the pin. Automatic launch discovery still applies.
Choose **Debug Current File** from the editor play menu to bypass discovery.

| Action                              | What runs                                                                                            |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------- |
| **F5** or **Run Without Debugging** | Bundled Prolog engine with the selected project's sources, flags and mode, or the current loose file |
| **Run File**                        | Current source and its imports in a task terminal                                                    |
| **Run Project**                     | SDK build and execution via `dotnet run`, including generated CLR bindings                           |
| **Debug Project**                   | Source debug session for the selected project, also available on a `.dplproj` in Explorer            |
| **Run Last Configuration**          | Most recent launch in this window                                                                    |
| **Tasks: Run Task**                 | Build, rebuild, clean and restore tasks for discovered projects                                      |

Source project launches evaluate MSBuild with `dotprolog.dotnetPath`. For a bare name
such as `dotnet`, the extension searches only absolute directories on `PATH`.
Set an absolute executable path to choose a specific installation.
Loose source launches use `dotprolog.mode` and work without an SDK in a native package. Source debugging
retains tail callers, so deep recursion can use more memory.

### Debug compiled applications

Use the editor play menu to choose a target. F5 defaults to source debugging.
Compiled sessions require .NET 10 or later on the workspace host.

| Command                     | Launch settings                                        | Application                                                    |
| --------------------------- | ------------------------------------------------------ | -------------------------------------------------------------- |
| **Debug Compiled Project**  | `"target": "sdk"` and `project`                        | SDK executable with its C# code and foreign predicate registry |
| **Debug Prolog and .NET**   | SDK target plus `"attachManaged": true`                | Prolog and Microsoft C# debugger sessions in one process       |
| **Debug File as Direct IL** | `"target": "il"` and `program`                         | Bundled `plc` compiles the file and its imports                |
| **Debug NativeAOT**         | `"target": "native"` and either `program` or `project` | Locally published native executable with Prolog probes         |

SDK targets require an executable project using DotProlog SDK 0.21.0 or later,
which supports `DotPrologDebug`. Use **Test Explorer** for source tests. Native publishing requires
the [platform build tools](https://learn.microsoft.com/dotnet/core/deploying/native-aot/).
The **DotProlog Build** output channel records build errors.

For a mixed session install Microsoft's **C#** extension on the workspace host.
Place a breakpoint on the foreign call in Prolog, a second inside the C# method
and a third on the next Prolog goal. Continue at each stop. The **Call Stack**
view shows two sessions. The active session owns stepping and variables. While
the CLR suspends the process, continue the .NET session to resume Prolog.
Managed attach is unavailable on NativeAOT. A launch profile can select the
compiled workflow directly.

```json
{
    "type": "dotprolog",
    "request": "launch",
    "name": "Debug application and foreign predicates",
    "project": "${workspaceFolder}/Example.dplproj",
    "target": "sdk",
    "attachManaged": true,
    "console": "integratedTerminal"
}
```

Debug builds retain absolute source paths, bindings and tail callers. Rebuild
without the debug option for distribution. A normal invocation of a debug build
still runs the application. The editor passes `--debug-adapter` to start a session.

### Try Greymere

1. Open `samples/GreymereAdventure`. Set a breakpoint on `handle_command(Command) :-`
   in `greymere_adventure.pl`. Switch to `greymere_art.pl` and press **F5**.
2. Enter `talk(reeve).` in the integrated terminal, including the period. Expand
   `Command` in **Variables**, inspect its argument and open **Dynamic database**.
3. Continue and enter `quit.` to finish. Use the arrow keys to recall input or
   Ctrl+C to stop the session.

A saved configuration is optional. This one uses the directory containing the project.

```json
{
    "type": "dotprolog",
    "request": "launch",
    "name": "Debug Greymere",
    "project": "${workspaceFolder}/GreymereAdventure.dplproj",
    "cwd": "${workspaceFolder}",
    "configuration": "Debug",
    "console": "integratedTerminal",
    "stopOnEntry": false,
    "justMyCode": true,
    "breakOnException": true,
    "traceBacktracking": false
}
```

Set `stdin` to `${workspaceFolder}/winning_path.txt` to replay the game. Set
`env` to an object of environment strings. Use `program` for a specific entry file.
With both `program` and `project`, the entry file loads first. Loose files accept
`mode` values `modern` and `strict-iso`. Set `console` to `internalConsole` for
Debug Console input. While paused, the Debug Console accepts variable names only.

### Inspect a running program

- Click a clause head to stop after it matches or click a goal to stop before
  it runs. Set a function breakpoint such as `handle_command/1` or
  `greymere_adventure:handle_command/1`. Use `assertz/1`, `asserta/1`, `retract/1`
  or `retractall/1` for direct database calls.
- Conditions compare printed terms (`Command == talk(reeve)`, `X \\== Y`) or
  decimal numbers (`N >= 3`). Hit counts accept `3`, `>= 3` and `% 3`. Logpoints
  interpolate clause variables, for example `command {Command}`.
- **Step Into**, **Step Over**, **Step Out**, **Continue** and **Pause** work at
  source points. **Just My Code** steps inside the project directory and
  explicit sources. The **DotProlog: Step to** commands stop at a clause,
  a successful return, a failure or the next source point after a retry.
- Enable uncaught exceptions or VM failures under **Breakpoints**. A VM failure
  can be an ordinary search step. **DotProlog: Trace Predicates** filters the
  Debug Console by predicate. Use `tracePredicate` for a saved filter. The trace
  shows source calls, head matches, exits, cuts, failures, retries and uncaught
  exceptions. Fail and Redo describe VM transfers at the last source location.
- Inspect the selected frame in **Variables** and **Watch**. Enable
  `debug.inlineValues` for inline bindings. **Choice points** lists retry
  addresses and available callers. **Dynamic database** lists current clauses.
  Previews are bounded to 4,096 characters. The adapter shows up to 2,048
  frames, 256 list elements per expansion and 256 database rows per request.

### Query and test

**DotProlog: Open REPL** starts a fresh prompt. **Consult Current File** loads
the source or enclosing project without starting its initialization goals.
Use **Shift+Enter** for a selection or **Ctrl+Enter** for a single-line goal
under the cursor. Try `member(X, [a,b]).`, then type `;` and press Enter for
another answer. An empty line accepts the answer. Tab completes predicate names,
and arrow keys recall commands. Use `:clear`, `:reload` or `:quit`.
**Reload REPL Sources** starts a fresh engine and evaluates project settings again.

**Test Explorer** discovers zero-argument predicates beginning with `test_`.
Use **Run Test** or **Debug Test** above a definition or run a group from the
Testing view. Each test starts in a fresh process. Failed goals, failed initialization,
halts and exceptions fail the test. The coverage profile counts executed source
lines with clause or goal markers. Run and coverage sessions time out after 60
seconds per test. Debug sessions allow time at breakpoints.

## Import a CLR method

1. Build a Modern `.dplproj` with the provider reference. Select that project
   in a trusted workspace and open a project source or contract.
2. Run **DotProlog: Import CLR Method** or use the Quick Fix on an unresolved call.
   Choose **Insert into contract** for a `.dpli` declaration or **Generate on build**
   for an explicit `PrologClrImport` item in the project.
3. Search by assembly, type or method. Start with `+` to include framework
   assemblies. Narrow the search if the first 100 matches omit your overload.
4. Choose the compiled signature, predicate name and any text or record mappings.
   Review the edit, choose **Insert**, save and build. Rebuild after changing references.

Use **Go to Implementation** on an imported goal or the method or predicate
in its contract to open the matching C#, F# or VB.NET source. The server
needs local source matching an adjacent or embedded portable PDB. Save and
rebuild after changing provider code. **Go to Definition** opens the contract
or project selection even when source navigation is unavailable.

## Inspect a CLR call

Select `Shop.Rules.dplproj` in the [multilingual shop walkthrough](../../docs/how-to/multilingual-shop.md).
In `checkout.pl`, press **Ctrl+Space** inside `calculate_price` and open the suggestion
details. The method takes a `Product` and returns a `Quote`. Hover over the call to
compare both layouts, or run **Trigger Parameter Hints** inside the argument list
to focus on one of them.

Type `(`, `,` or `[` in a CLR call to request argument suggestions. In the first slot,
`Item` and `product/4` preview the same fields. The constructor also shows its use
count. Accept it and press **Tab** to move through `Sku`, `OnHand`, `Reserved` and
`UnitCents`. Signature help highlights `OnHand: int32` and shows the CLR type
`int` and the property's reference count. Counts include parsed clauses in unsaved
files. Closing the constructor restores the method signature and its call count.

In the last slot, `Quote`, a fresh variable and `_` all preview the returned record.
Choose `_` to discard the result. Inspecting a suggestion does not run the method.
Undo any changes to `checkout.pl` before checking the counts below.

## Navigate record fields

In `inventory.pl`, change the F# call to
`available_units(product(notebook, 8, 3, 249), Units)`. Hover over `product` to see
the properties of `Shop.Models.Product` in order. The value `8` is
`OnHand` and `3` is `Reserved`. Inline mappings show the same field details.
With inlay hints enabled, you can read `OnHand: 8` and `Reserved: 3` directly
in the editor. Hover over the `OnHand:` label to see
`Shop.Models.Product.OnHand · int32 → int` and **1 reference**. The count
updates when you add a product constructor in another file. Follow the label link to select
`'OnHand'` in `field('OnHand', int32)` in `models.dplmap`. The labels leave
the source text unchanged. Use VS Code's `editor.inlayHints.enabled` setting
to control their visibility.

Hover over `'OnHand'` in the mapping to see the same type information and
the current reference count. This works even when CodeLens is off.
With the cursor on `'OnHand'`, press **Shift+F12** to find
the corresponding arguments in Prolog constructors. In this example the
result selects `8`. A property with the same name in another record has its
own results. The search covers explicit constructors in typed calls and
exported clause heads. It cannot infer individual fields from a variable
that stands for the entire record.

With `editor.codeLens` enabled, click **OnHand · 1 reference** above the field
to open the same argument. Counts exclude the declaration and update as you
edit Prolog files. They appear in `.dpli` and `.dplmap` files when the selected
project's contracts and mappings are valid.

Press **F12** on `product` to open its declaration in `models.dplmap`. Go to Definition
also follows local mappings in `.dpli` files, including named records inside
other records, lists and arrays. The enclosing import or export must identify
one signature and the constructor must match its functor and field count.

## Check CLR inputs and capture results

If `units/2` declares `[in(atom), out(integer)]`, the editor underlines
`42` in `units(42, N)` with warning `DPL3056`. Use an atom such as `units(book, N)`.
Variables may be bound by earlier goals, so the editor leaves them unchecked. The
final argument receives the method result through unification.

If you write `units(book)`, warning `DPL3057` highlights `units` and suggests
`units(in(atom), out(integer))`. With one unambiguous import and all its inputs
present, place the cursor on `units` and open **Quick Fix** (`Ctrl+.` or `Cmd+.`).

- **Capture CLR result in Result** inserts `units(book, Result)`. If the clause
  already uses `Result`, the action offers `Result2`, then `Result3`, and so on.
  Use the new variable in the head or another goal to clear the singleton warning.
- **Add missing CLR result argument (\_)** inserts `units(book, _)` to discard the value.

For a method with no inputs, the actions change `count` to `count(Result)` or `count(_)`.

![Parser diagnostics in the editor and Problems panel](images/diagnostics.jpg)

Static analysis does not execute Prolog goals. Rename only covers the analyzed snapshot and can refuse
operations when the server cannot prove an unambiguous static edit. Formatting and CLR method
binding are outside the editor's analysis; build the project to verify CLR bindings.

## Install and use

Install **DotProlog** from the Marketplace. In VS Code, open **Extensions**, search for
`DotProlog`, and select **Install**. Or run:

```sh
code --install-extension kidoz.dotprolog
```

VS Code 1.91.0 or newer is required. The extension bundles the DotProlog language server and
starts it automatically for `.pl`, `.dpli` and `.dplmap` files; no separate language server
installation is needed. To update an existing installation, use the **Extensions** view or run:

```sh
code --install-extension kidoz.dotprolog --force
```

For a local build, use **Extensions: Install from VSIX...** or supply the path to the package.

```sh
code --install-extension /absolute/path/to/dotprolog-1.2.0.vsix
```

The universal managed package requires the .NET 10 runtime on the machine holding the workspace.
Native platform packages include their server and need no separately installed .NET runtime for
loose files. **Project mode always requires a compatible .NET SDK**, including with native packages:
use SDK 10.0.404 or later for `net10.0` projects, and the .NET 11 SDK or later for `net11.0`
projects. The extension does not install SDKs, restore packages or download servers automatically.
Language services require Workspace Trust; Restricted Mode provides syntax highlighting only.

Open a `.pl` file. If another extension owns the suffix, select **DotProlog** in the language picker,
or configure `"files.associations": { "*.pl": "dotprolog" }`.

Use **DotProlog: Show Language Server Output** from the Command Palette to check server startup
and errors, and **DotProlog: Restart Language Server** to restart the bundled server. See
[install the language server](../../docs/how-to/install-language-server.md) for other LSP clients.

Use **DotProlog: Select Project** to select a workspace project or choose **Loose files**. The
selected project supplies its mode, flags and file membership. Unrelated Prolog sources use Modern mode.
One client owns all Prolog buffers in the window. Simultaneous independent project contexts are
not supported.

Open a `.dpli` or `.dplmap` file in **DotProlog Contract** mode. In a selected project, edits
to these files update diagnostics before you save. For example, in the repository select
`samples/MultilingualShop/Shop.Rules/Shop.Rules.dplproj`. In `models.dplmap`, change the first
argument of `clr_record(product, ...)` to `goods`. Both `checkout.dpli` and `inventory.dpli`
report `DPL2021` at each `record(product)`. Undo the edit to clear the errors.
Loose or excluded declarations retain syntax highlighting without project diagnostics.

Try these commands in the same project with the original mapping restored.

- In **Explorer → Outline**, expand `product` in `models.dplmap`. Select `UnitCents` to
  jump to its field declaration. In `inventory.dpli`, expand `Inventory` to see the
  `available_units/2` import and the `available/2` export. The outline follows unsaved edits.
- In `inventory.dpli`, press **F12** on `available` in `clr_export` to open its clauses in
  `inventory.pl`. Press **Shift+F12** on the clause head to find the export and the call
  from `checkout.pl`.
- With `editor.codeLens` enabled, click **available/2 · 1 Prolog call** above the export
  to open the call in `checkout.pl`. Click **available_units/2 · 1 Prolog call** above the
  import to find the call in `inventory.pl`. Counts exclude clause heads, declarations
  and calls from .NET code.
- In `inventory.pl`, press **F12** on `available_units` to see the F# binding in
  `inventory.dpli`. Try the same on `calculate_price` in `checkout.pl` for the VB.NET
  binding. **Shift+F12** on either import finds its Prolog calls. After building,
  use **Go to Implementation** on the calls to open `Stock.fs` and `Pricing.vb`.
- In `checkout.pl`, start a new rule with `probe :- calculate_pr` and press **Ctrl+Space**.
  Select `calculate_price/4` to insert `calculate_price(Arg1, Arg2, Arg3, Result)`.
  Press **Tab** to move through the inputs and the returned value. Undo the edit after
  trying it. Completing a name before existing parentheses keeps the arguments intact.
- In the same file, type `probe :- calculate_price(Item, Quantity, ` to see the third
  parameter, `in(int32)`. It maps to the VB.NET `Integer` discount percentage. Type
  `Percent, ` to highlight `out(record(quote))`, which receives the returned
  `Shop.Models.Quote`. Use **Trigger Parameter Hints** to reopen the hints inside a call.
  Undo the probe when you finish.
- Hover over `calculate_price` in `checkout.pl` or `checkout.dpli` to see the static
  `Shop.Discounts.Pricing.Calculate` signature and **1 Prolog call**. Its last Prolog
  argument receives the returned `Shop.Models.Quote`. Hover over `quote` in `clr_export`
  to see the generated `TryQuote` method and **0 Prolog calls**. The C# console calls
  the generated method directly. The count follows unsaved Prolog edits even with CodeLens off.
- In `inventory.dpli`, shorten `record(product)` to `record(pro)` and press **Ctrl+Space**
  after `pro`. Accept `product` to restore the name. You can also complete directives after `:- clr_`.
- Hover over `product` inside `record(product)` to see `Shop.Models.Product`, its Prolog
  functor `product/4`, the four fields in constructor order and the declaration in
  `models.dplmap`. The last two lines show **4 references** and **0 constructor uses**.
  The contracts use the mapping four times. The Prolog rules pass whole records as variables.
  Try changing `UnitCents` from `int32` to `integer` in the mapping.
  The hover changes from `int` to `long` before you save. Undo the edit to keep the
  contract consistent with the C# model.
- Press **F12** on `product` inside `record(product)` to open its declaration in `models.dplmap`.
- Hover over the third argument of `clr_record` to see the same layout and counts.
  This argument names the Prolog functor. The first argument names the mapping.
- Click **record(product) · 4 references** above `clr_record` or press **Shift+F12**
  on the declared name to find the four uses across both contracts. The count includes
  `record(product)` inside field types and collections. Prolog constructors such as
  `product(notebook, 8, 3, 249)` do not add a reference to the mapping name.
- In the `calculate_price/4` call in `checkout.pl`, temporarily replace `Item` with
  `product(notebook, 8, 3, 249)`. Hover over `product` to see **4 references** and
  **1 constructor use**. Press **F12** on `8` to select `'OnHand'` in `models.dplmap`.
  Click **product/4 · 1 constructor use**
  or press **Shift+F12** on the third argument of `clr_record` to find the Prolog
  constructor. Undo the edit to return the count to zero.
- Press **F2** on the first argument of `clr_record` or on `product` in `record(product)`.
  Enter `goods` to update the declaration and all four uses together.
  The CLR type `Shop.Models.Product` and the Prolog
  functor `product` stay the same. Hover over the functor to see the new mapping name
  `goods`. Undo the rename to restore the sample.

Shared names are visible throughout the selected project. Local records are visible only in
their own contract. Hover shows the mapping declared in the project. Build to verify it
against the CLR type. Ambiguous names have no completion or navigation target in the affected
scope. Record rename requires a shared declaration and valid contracts and mappings in
the selected Modern project. Enter an identifier without quotes. VS Code adds quotes when
needed, for example `StockItem` becomes `'StockItem'`. A name already declared anywhere
in the project, even in a local mapping, blocks the rename.

The extension runs beside source files in the local or remote workspace Node host, including SSH,
WSL, containers and Codespaces. Browser-only and virtual workspaces are unsupported. Restricted Mode
retains highlighting and snippets; language services start after trust is granted because project
evaluation and configured executables can execute code.

## Settings and commands

| Setting                   | Default  | Purpose                                                                               |
| ------------------------- | -------- | ------------------------------------------------------------------------------------- |
| `dotprolog.serverPath`    | Empty    | Absolute alternative server executable or DLL; empty uses the bundle.                 |
| `dotprolog.dotnetPath`    | `dotnet` | Executable used to launch a managed server and evaluate projects.                     |
| `dotprolog.project`       | Empty    | Selected project; relative paths require exactly one workspace folder.                |
| `dotprolog.console`       | `auto`   | In auto mode, projects use the integrated terminal and loose files use Debug Console. |
| `dotprolog.configuration` | `Debug`  | Selected project's MSBuild configuration.                                             |
| `dotprolog.mode`          | `modern` | Loose-session mode: `modern` or `strict-iso`.                                         |

Settings changes restart the server. Use **DotProlog: Restart Language Server** to retry after a
failure and **DotProlog: Show Language Server Output** for startup and evaluation logs.

File changes follow VS Code's workspace watcher coverage and exclusions. Includes can have any
extension; dependencies outside that coverage may require reopening or a server restart. Save
project XML and imports before expecting their evaluated settings to change. Address missing SDKs
or unrestored project SDK packages explicitly outside the editor.

## Build and test

Requires Node.js 22 or newer, npm and the .NET SDK (10.0.404 or later in the 10.0 series, or 11)
and the .NET 10 runtime. Run these commands from this directory.

```sh
npm ci
npm run build:server
npm test
npm run test:integration
npm run test:restricted
npm run package
```

Editor tests use isolated Extension Hosts, profiles and temporary workspaces with spaces in their
paths. Project coverage checks configured SDK resolution with an empty executable search path and
includes `net11.0` evaluation automatically when a stable .NET 11 SDK or later is installed.
VS Code stable is downloaded by default; set `VSCODE_EXECUTABLE_PATH` to use an installed
VS Code executable. Set `VSCODE_VERSION=minimum` to test the exact lower bound declared by the
tested extension's `engines.vscode` (currently 1.91.0), or set an exact version such as `1.91.0`.
Both integration and Restricted Mode tests honor this setting. The Extension Host logs its actual
VS Code and Node versions and rejects a mismatch for an exact/minimum selection, including when
an executable override is supplied. On headless Linux, run editor tests under `xvfb-run -a`. Set
`DOTPROLOG_EXTENSION_PATH` to an extracted VSIX's `extension` directory to test the packaged payload.
Build outputs and VSIX files live under `bin/`; npm dependencies live in `node_modules/`.

The extension, tests and build tooling are written in TypeScript. Tooling sources use `.mts`
for ECMAScript modules and compile to `bin/scripts/` through `npm run compile:scripts`.
The npm commands compile the tooling automatically; the language server remains C#.

Format the extension's TypeScript, JSON and README with `npm run format`; use
`npm run format:check` to check formatting without modifying files. CI runs the check.
The repository's `.prettierrc.json` defines the style, and `.prettierignore` excludes
generated build outputs, dependencies and lockfiles. In VS Code, install **Prettier - Code
formatter** (`esbenp.prettier-vscode`) and select it as the TypeScript default formatter
to use **Format Document** or format on save. Run `npm ci` first to make the pinned local
Prettier version available to the editor.

For example, in a POSIX shell, test a locally packaged managed extension at the minimum version:

```sh
npm run package
python3 -m zipfile -e bin/dotprolog-1.2.0.vsix bin/compatibility/managed
export DOTPROLOG_EXTENSION_PATH="$PWD/bin/compatibility/managed/extension"
export VSCODE_VERSION=minimum
npm run test:integration
npm run test:restricted
```

Set `VSCODE_VERSION=stable` to repeat the same checks on current stable. CI tests both selections
on Linux for both managed and native packages, and current stable on Windows x64 for both packages
and macOS arm64 for the native package, installed through VS Code's CLI.
The native targets are Windows x64, Linux x64 and macOS arm64. The Mocha harness is bundled as
CommonJS and runs serially, so tests also load in the older Node runtime embedded in VS Code 1.91.
The test harness is excluded from the VSIX.

`npm run package` creates `bin/dotprolog-1.2.0.vsix` with the managed server. Native packaging
requires a matching OS and native toolchain: clang and zlib on Linux, and OpenSSL
(`libssl`/`libcrypto`) available to the linker on macOS. To build a NativeAOT platform package:

```sh
npm run package -- darwin-arm64
VSCODE_VERSION=minimum npm run test:install -- darwin-arm64
DOTPROLOG_EXTENSION_PATH="$PWD/bin/installed/extension" VSCODE_VERSION=minimum npm run test:integration
DOTPROLOG_EXTENSION_PATH="$PWD/bin/installed/extension" VSCODE_VERSION=minimum npm run test:restricted
```

Targets are `darwin-arm64`, `darwin-x64`, `linux-x64`, `linux-arm64`, `win32-x64` and `win32-arm64`.
Targets map to .NET RIDs; cross-OS native compilation is unsupported. These commands create local
artifacts and never publish to the Marketplace. Test each generated platform package on its target.

`test:install` requires Python 3 for the native protocol smoke test. It uses an isolated VS Code
profile and extensions directory under `bin/installed`, checks the installed executable permissions
without repairing them, and runs the native server with an empty executable search path and isolated
`DOTNET_ROOT`. The smoke test covers diagnostics, include overlays, file changes and shutdown without
launching `dotnet`. Editor integration also covers project evaluation with the SDK available.
Omit the target to install the managed VSIX. Native publish treats trimming and AOT warnings as errors;
CI retains platform VSIX files and native symbols. Other target architectures remain unverified.

## License

MIT. Bundled dependency notices accompany the extension.

Report bugs and request features in [GitHub Issues](https://github.com/kidoz/dotprolog/issues).
Maintainers can follow the [Marketplace publishing guide](../../docs/how-to/publish-vscode-extension.md).
