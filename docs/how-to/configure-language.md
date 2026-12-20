# Configure language modes and flags

Use these settings when a program needs strict ISO validation or a different interpretation of
double-quoted text. The default is `modern` with `double_quotes=chars`. For the full contract, see
the [language reference](../language-guide.md#language-modes).

## Run a source file in strict mode

From the repository root:

```console
dotnet run --project src/DotProlog.Tool -- run --mode strict-iso path/to/program.pl
```

Replace the path with your file. StrictIso shares the default `double_quotes=chars` and Unicode
character model with Modern. Implementation-specific syntax, directives, flags, options, and
controls are rejected. An unreplaced extension predicate name is instead an undefined strict
procedure and follows the `unknown` flag; user-defined static and dynamic predicates remain
available. With the [packaged tool installed](../index.md#run-a-single-file), use `dotnet prolog run` followed by the same options.

## Keep code-list text in either mode

For source written to read `"abc"` as `[97,98,99]`, run:

```console
dotnet run --project src/DotProlog.Tool -- run --flag double_quotes=codes path/to/program.pl
```

The former `extended` mode has been removed. Use `modern` with this flag override for its former
starting settings.

To find where source still assumes code lists, lint it under the default reading: `DPL3011` marks
double-quoted text passed to a code conversion, and `DPL3012` marks text reaching a grammar that
compares character codes. See [double-quoted text diagnostics](../linting.md#double-quoted-text).

```console
dotnet run --project src/DotProlog.Tool -- lint path/to/program.pl
```

## Configure a project

Add a property group to your `.dplproj` to select strict mode:

```xml
<PropertyGroup>
  <DotPrologLanguageMode>strict-iso</DotPrologLanguageMode>
</PropertyGroup>
```

For Modern mode with code-list text, use:

```xml
<PropertyGroup>
  <DotPrologLanguageMode>modern</DotPrologLanguageMode>
  <DotPrologFlags>double_quotes=codes</DotPrologFlags>
</PropertyGroup>
```

Rebuild the project after changing these values. The generated code records the settings and
requires a matching engine. See the [SDK settings reference](../dotnet-integration.md#reference-prolog-from-another-net-language).

## Configure an embedded engine

Select strict mode before consulting source:

```csharp
using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
```

Use the `DotProlog.Compiler` and `DotProlog.Runtime` namespaces. The parameterless constructor
selects Modern mode. The engine's mode cannot be changed after construction.

## Change one source load unit

Place the directive before the clauses that need it:

```prolog
:- set_prolog_flag(double_quotes, codes).
```

This governs the rest of that load unit, including text inserted by `include/1`.
A dependency reached through `ensure_loaded/1` starts with the value in effect
when the parent unit began. Use the command-line or project override to set
the initial convention for the program. See [nested loads](../explanation/language-modes.md#defaults-and-local-directives-have-different-scopes).
