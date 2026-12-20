<img src="assets/dotprolog-logo.png" alt="DotProlog logo" width="720">

DotProlog runs Prolog programs on .NET 10 and .NET 11. You can run a source file,
build a `.dplproj` application or library, or call Prolog from another .NET language.

## Create a console project

Install [a supported .NET SDK](getting-started.md#prerequisites). In your projects
directory, install the templates once. The CLI and the templates are separate packages.

```sh
dotnet new install DotProlog.Templates
```

Create and run a project targeting the default framework, .NET 10.

```sh
dotnet new prolog-console -n HelloProlog
dotnet run --project HelloProlog
```

For .NET 11, check that `dotnet --version` reports `11.x` in the build directory.
Templates 0.20.0 or later accept the following framework option.

```sh
dotnet new prolog-console -n HelloProlog11 --Framework net11.0
dotnet run --project HelloProlog11
```

Both programs print `Hello from Prolog on .NET!`. Edit `main.pl` in the generated directory
and run the project again. If the template is missing, check `dotnet new list prolog`
in the same shell.

## Run a single file

Save the [tutorial program](getting-started.md#run-your-own-program) as `greetings.pl`.
Install the CLI once and run the file from its directory.

```sh
dotnet tool install --global DotProlog.Tool
dotnet prolog run greetings.pl
```

The [standalone compiler](how-to/publish-nativeaot.md#compile-a-standalone-prolog-file)
ships as `DotProlog.Compiler.Cli`. Its `plc` command emits IL directly. SDK projects
compile through generated C#. Runtime consultation uses bytecode on both paths,
including in NativeAOT applications.

## What you can build

- Run `.pl` files with `dotnet prolog run` or the repository tool.
- Lint `.pl` files without consulting them or executing directives.
- Embed a Prolog engine in C#, F#, or Visual Basic and enumerate solutions lazily.
- Build `.dplproj` applications, libraries, and tests.
- Generate typed .NET facades from `.dpli` contracts.
- Reference a Prolog project from C#, F#, or Visual Basic.
- Publish self-contained NativeAOT applications that consult new Prolog source at run time.

<span id="try-it-from-the-repository"></span>
<span id="where-to-go-next"></span>

## Tutorials — learn by doing

Start with [your first DotProlog program](getting-started.md) for a short guided exercise.
[A Gentle Introduction to Prolog](book/index.md) is the longer path from facts and rules to a text
adventure, available in English and [Russian](book/ru/index.md).

## How-to guides — complete a task

- [Build and test the repository](how-to/build-and-test.md).
- [Embed Prolog in C#](how-to/embed-engine.md).
- [Create a typed Prolog library](how-to/create-library.md).
- [Reference Prolog from another .NET language](how-to/reference-project.md).
- [Call F# and VB.NET from Prolog in a C# shop](how-to/multilingual-shop.md).
- [Configure language modes and flags](how-to/configure-language.md).
- [Install the language server](how-to/install-language-server.md) in VS Code or another editor.
- [Lint source locally and in CI](how-to/lint-source.md).
- [Manage portable packages](how-to/manage-packages.md).
- [Check package policy](how-to/check-package-policy.md).
- [Run Prolog tests](how-to/run-tests.md).
- [Publish with NativeAOT](how-to/publish-nativeaot.md).

## Reference — look up behavior

- [Language](language-guide.md) — syntax, modes, supported features, and limits.
- [Linting](linting.md) — options, diagnostic identifiers, and exit codes.
- [.NET integration](dotnet-integration.md) — embedding, facade, and SDK contracts.
- [Runtime configuration and implementation characteristics](reference/iso-processor-characteristics.md).
- [ISO Part 1 conformance](reference/iso-part1-conformance.md).
- [ISO Parts 2 and 3 conformance](reference/iso-parts2-3-conformance.md).
- [ISO conformance tracker](reference/iso-conformance-tracker.md) — each requirement's status and
  the open gaps.
- [Modern mode tracker](reference/modern-mode-tracker.md) — how the default mode differs from ISO:
  extensions, resolved differences, and open gaps.
- [SWI compatibility ledger](reference/swi-compatibility.md).

## Explanation — understand the design

- [Runtime architecture](architecture/index.md) — the execution machine, build-time compilation,
  runtime consultation, and NativeAOT.
- [Language modes and text](explanation/language-modes.md) — profiles, text representations, and
  the scope of initial settings.

## Contributing

See [contributing](contributing.md) for repository checks and documentation authoring guidance.
