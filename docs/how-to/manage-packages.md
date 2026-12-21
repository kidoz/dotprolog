# Manage portable Prolog packages

The `propack` tool restores pure Prolog source packages independently of a Prolog
engine. The same manifest and lock work with SWI-Prolog, `dotnet prolog`, and DotProlog SDK projects.

This guide covers [Propack 0.18.0](https://github.com/kidoz/dotprolog/blob/main/CHANGELOG.md#propack-0180--2026-12-19).
It keeps [schema 1](../reference/propack-format.md) and adds
[advisory and license checks](check-package-policy.md) and offline restore.
DotProlog tools and the SDK ship their own copies of the package library.
Installing Propack does not upgrade those tools.

## Install Propack 0.18.0

For a new installation with the .NET 10 SDK, run the following command.

```sh
dotnet tool install --global DotProlog.Packages.Cli --version 0.18.0
```

To upgrade an existing global installation, use the update command instead.

```sh
dotnet tool update --global DotProlog.Packages.Cli --version 0.18.0
```

Run `propack --version` and expect `propack 0.18.0`. If your shell cannot find
`propack`, add the tools directory printed by the installer to `PATH`.

Version 0.17.2 ignores
`propack.policy.json` and lacks `check` and `restore --offline`.
Run `propack restore --locked` to verify an existing project before updating dependencies.

For a native installation, download the ZIP for your platform and `SHA256SUMS` from the
[Propack 0.18.0 release](https://github.com/kidoz/dotprolog/releases/tag/propack-v0.18.0).
Verify the archive checksum, extract it, and put the executable on `PATH`.

## Build and verify Propack from source

From the repository root, use Python 3, [a supported .NET SDK](../getting-started.md#prerequisites)
and [the NativeAOT prerequisites](publish-nativeaot.md) for your platform. The example targets Apple silicon.

```sh
python3 tests/Integration/prepare-propack-release.py --rid osx-arm64 --version 0.18.0 --output artifacts/propack-release
dotnet tool install --tool-path ./artifacts/propack-tools --source ./artifacts/propack-release --version 0.18.0 DotProlog.Packages.Cli
./artifacts/propack-tools/propack --version
```

Use `linux-x64`, `win-x64`, or `osx-arm64` on the matching operating system. The producer requires
a new output directory. It creates a portable `.nupkg`, a native ZIP containing the executable,
license and instructions, and `SHA256SUMS`. The ZIP executable can be extracted and placed on PATH;
Windows uses `propack.exe`. Verify the SHA-256 digests against `SHA256SUMS` before installation.
The managed tool requires .NET 10; the native executable restores packages independently of .NET.
The command above creates only local artifacts. The ordinary solution/release pack excludes this
propack tool; explicit packing uses `-p:PropackRelease=true`.

The `Propack release` CI workflow builds these artifacts on Windows, Linux and macOS, installs the
actual tool package from an isolated feed, and runs an unchanged, pinned SWI-Prolog `heaps` library
under both engines from clean temporary projects. It also extracts and tests the native ZIP, checks
its version and hashes, exercises offline restore and policy rejection, and verifies that a local
edit requires explicit update. The fixture's
upstream commit, file digest and BSD license are retained in `tests/fixtures/packages/swi-heaps`.
The probe checks that SWI loaded the restored source, rather than its bundled `heaps` library.
The workflow uploads verified artifacts on main. A `propack-v<version>` tag creates a stable GitHub
release using the matching `[Propack <version>]` section of the root `CHANGELOG.md` after all
three platform checks pass, then dispatches `release.yml` with `product=propack`.
NuGet publication uses the existing `release` environment and trusted-publishing policy; it pushes
only the propack tool and verifies installation from NuGet.org. `src/DotProlog.Packages.Cli/Version.props`
is the propack version source. The full-product `v*` tags use their existing release path.

To run the same acceptance locally (requires `swipl`, Python and the native toolchain):

```sh
DOTPROLOG_RUN_PACKAGE_RELEASE_TESTS=1 dotnet test --project tests/Integration -- --filter-class Integration.Tests.PropackReleaseTests
```

Set `DOTPROLOG_RELEASE_ARTIFACTS` to an existing producer output directory to validate those exact
artifacts instead of producing another release artifact set. The acceptance exercises all twelve exported heap
operations, including priority ordering, merge, deletion, empty-heap failure and validation. It does
not claim general SWI compatibility.

A preliminary unchanged upstream `pairs` probe found a DotProlog compatibility limitation:
its meta-predicate callback formed a nested module-qualified closure and raised
`existence_error(procedure, (:)/4)`. Root-level imports also conflicted with pair predicates already
defined in `user`. These results are not claims of support; that library is excluded from the
portable acceptance fixture. A package manifest cannot make engine-specific behavior portable.

## Run the portable example

From the repository root:

```sh
dotnet run --project src/DotProlog.Packages.Cli -- restore --locked --project samples/PortablePackages/app
dotnet run --project src/DotProlog.Packages.Cli -- run main.pl --engine swi --project samples/PortablePackages/app
dotnet run --project src/DotProlog.Tool -- run --packages samples/PortablePackages/app samples/PortablePackages/app/main.pl
dotnet run --project samples/PortablePackages/app/PortablePackages.dplproj
```

Each execution prints `hello`. The application depends on `example/greeting`, which depends on
`example/words`. SWI execution requires `swipl` on PATH. Standalone `propack run --engine dotprolog`
requires `dotnet-prolog` on PATH with package support (either the native executable or a .NET tool shim); the source-tree command above
uses the tool from this checkout. The NuGet-published DotProlog.Tool 0.21.0 also includes package
support.
SWI-Prolog works with its regular installed executable. `git`, `swipl` and `dotnet-prolog` are looked
up in the absolute directories that `PATH` lists, never in the current directory, so a project folder
cannot supply one of them. One that no absolute entry has is reported as not found; `propack` does not
hand the bare name to the operating system, whose own search would look in the current directory.
`propack run` gives the program its own input and output streams, so the
program's output appears as the program produces it.

Build a standalone executable for your platform, for example:

```sh
dotnet publish src/DotProlog.Packages.Cli -c Release -r osx-arm64 -p:PublishAot=true -o ./artifacts/propack
./artifacts/propack/propack help
```

Native publication requires the platform's .NET NativeAOT prerequisites. The resulting executable
can restore packages without .NET, SWI-Prolog, or DotProlog installed. Git sources require `git`.
No packages are published by these commands.

## Manifest and sources

A project contains `propack.json`:

```json
{
  "schema": 1,
  "name": "example/app",
  "version": "0.1.0",
  "engine": "dotprolog",
  "dependencies": {
    "example/words": { "version": "^1.0.0", "path": "../words" }
  }
}
```

Names use `owner/name`, with lowercase ASCII letters, digits, underscores and hyphens. Each
component starts with a letter. Versions are stable `major.minor.patch`; requirements are exact,
`*`, or caret ranges. `^1.2.3` permits versions below 2.0.0; `^0.2.3` permits versions below 0.3.0;
`^0.0.3` permits only 0.0.3. Prereleases are not supported in schema 1.

A dependency specifies exactly one source, or omits the source to use a catalog:

| Source | Fields | Notes |
|---|---|---|
| Local directory | `path` | Relative to the declaring manifest; snapshot and verify its contents |
| Git | `git`, `revision` | Local repository, HTTPS or SSH URL; explicit revision locked to its commit |
| ZIP archive | `archive`, `sha256` required for HTTPS | Local file or HTTPS URL with the manifest at the archive root. Version 0.18.0 allows up to five HTTPS redirects. Version 0.17.2 rejects redirects. |
| Catalog | `version` only | Candidates come from the root project's `catalog` file |

Git revisions can name a tag, commit or branch. For example, `--rev topic/next` selects
the remote branch if ordinary Git revision lookup finds no match. The lock keeps the
commit until an explicit update.

A root manifest can set `"catalog": "catalog.json"`. The local catalog maps package identities
to candidate arrays; source paths are relative to the catalog:

```json
{
  "example/words": [
    { "version": "1.0.0", "path": "../words-v1" },
    { "version": "2.0.0", "git": "https://example.org/words.git", "revision": "v2.0.0" }
  ]
}
```

Resolution tries newer compatible candidates first and backtracks when dependencies disagree.
One version and one source identity are selected for each package. Cycles and unsatisfied
requirements fail with a diagnostic; failed resolution leaves the previous lock intact.
Only the root project's catalog is used. This version has no hosted discovery service.

## Define a library package

To try the local dependency from the manifest above, start in an empty directory.
Create `words/src` and save the following as `words/propack.json`.

```json
{
  "schema": 1,
  "name": "example/words",
  "version": "1.0.0",
  "engines": { "dotprolog": "^0.21.0", "swi": "*" },
  "modules": { "portable_words": "src/portable_words.pl" }
}
```

Save this source as `words/src/portable_words.pl`. Only whitespace and comments may precede the module declaration.

```prolog
:- module(portable_words, [word/1]).
word(hello).
```

Consumers use:

```prolog
:- use_module(library(portable_words)).
```

Declare every `.pl` file in the `modules` map of its owning package. A bundled child
declares its own modules. The parent lists the child as a path dependency and includes
the child's files in its snapshot. Schema 1 requires a simple
unquoted module identifier and a matching `<module>.pl` basename. It rejects duplicate module
names across the root's declared modules and dependencies. Additional textual include fragments
should use a different extension. Module validation checks the declaration header, not the behavior
of arbitrary directives. The complete dependency graph's declared modules are visible to imports.
Root applications may contain non-module entry files such as `main.pl`.

`engines` contains author-declared compatibility requirements. Empty or omitted means unspecified;
it does not prove portability. The adapter checks the selected installed engine's version when
running. Keep engine/toolchain versions and language flags pinned separately for reproducible
behavior. DotProlog packages currently use Modern mode; StrictIso still rejects `use_module`.
Packages requiring foreign libraries, build scripts, or automatic dialect conversion are outside
this milestone.

## Restore, update, and inspect

Create an empty `app` directory beside `words` and run these commands inside `app`.
The first two commands create the application manifest, so skip them if you already
saved the [example manifest](#manifest-and-sources). The final two commands remove
the dependency and refresh the lock.

```sh
propack init example/app
propack add example/words --path ../words --version '^1.0.0'
propack update
propack restore --locked
propack restore --offline
propack tree
propack remove example/words
propack update
```

`add` and `remove` edit the manifest; `update` resolves it. `restore` creates a missing lock, but
preserves and validates an existing one. Changes to the manifest or local source packages require
explicit `update`. `restore --locked` fails if the lock is missing or stale. Commit the manifest and
`propack.lock.json` together. Catalog changes alone do not alter an existing lock.

The lock records the manifest hash, selected engine default, exact package versions, source
locations, requested Git revisions, resolved commits, and SHA-256 tree hashes. Local paths are
relative to the project in the lock. A bundled path inside a Git or ZIP snapshot stays relative
to its parent. In manifests, paths are relative to the declaring package. All explicit references
to one identity must resolve to the same source. Local dependencies must remain present
and unchanged even when their snapshot is cached.

DotProlog 0.18.0 and 0.19.0 wrote explicit transitive locations relative to the declaring
manifest. Propack 0.18.0 can read those locks. Older DotProlog consumers may reject a newly
generated project-relative path if the parent is in a different directory. For such graphs,
use the matching CLI, compiler and SDK from this checkout.

The shared cache lives under the platform's local application data directory in `propack/cache-v1`.
Override it with `PROPACK_CACHE` or `--cache DIR`. The cache must be outside the project. On Linux and
macOS, a cache directory that propack creates is accessible to its owner only; a directory that
already exists keeps its permissions. Cache
snapshots are checked before use; missing snapshots can be restored from locked sources. With
all required snapshots present, locked restore does not contact Git/archive origins or the catalog.
Use `propack restore --offline` to forbid acquisition. This requires an existing lock and every
cached snapshot, even for local origins. It checks local directories and policy without changing
the lock or cache. Add `--locked` if desired. To fill a missing cache, run `propack restore --locked`.

Package hashes include regular files, excluding `.git`, `bin`, `obj`, `.propack`, and
`propack.lock.json`. Symbolic links, archive traversal, and non-regular archive entries are rejected.
Packages are limited to 128 MiB and 10,000 files. Restore does not execute Prolog or package build
hooks. Checksums verify content, not publisher identity or safety of executing package code.

## DotProlog integration

[Install the CLI](../index.md#run-a-single-file) to use the `dotnet prolog` commands.
`dotnet prolog restore --locked --project DIR` shares the standalone implementation. Other commands
are available under `dotnet prolog package`, for example `dotnet prolog package tree --project DIR`.
Pass `--packages DIR` to `dotnet prolog run` to use its lock. Normal `run` keeps its existing behavior.

A `.dplproj` with `propack.json` beside it automatically consumes that workspace; alternatively set
`DotPrologPackageDirectory`. Restore explicitly before building. Builds validate the lock and cache
without fetching. Lock/manifest changes invalidate generated source, while unchanged builds retain
normal incremental behavior. Changed local packages fail until `update`, even on an incremental
build. Design-time builds do not restore packages.

Embedding hosts can supply `PrologEngine.LibraryFiles`. Generated C# and direct-IL emitter APIs
also accept a library map. `library(Name)` resolves only explicit aliases, with no ambient fallback
or downloads. Missing aliases produce DPL1009; malformed specifications produce DPL1008.
Existing filename imports are unchanged. The standalone compiler also accepts `--packages DIR`.
After [restoring the repository sample](#run-the-portable-example), compile it from the
repository root into a new output directory. The last command prints `hello`.

```sh
dotnet run --project src/DotProlog.Compiler.Cli -- samples/PortablePackages/app/main.pl --packages samples/PortablePackages/app --output artifacts/portable-compiled
dotnet artifacts/portable-compiled/PrologProgram.dll
```

Compiled applications contain imported predicates and do not need the source cache to run.
This does not embed a package resolver or source map for later runtime imports into a published
application; hosts that consult additional source at runtime must supply their own library map.

## Dependency source boundaries

Root manifests and local `path` packages may explicitly select local dependencies. Packages
imported through Git or archives, including local Git repositories and ZIP files, may depend only
on HTTPS/SSH Git sources, SHA-256-pinned HTTPS archives, or catalog entries resolving to those
remote sources. Relative `path` dependencies are allowed only within the verified parent snapshot,
and those bundled subpackages inherit the same restrictions. Imported packages cannot select
arbitrary local filesystem dependencies. The same rule applies to
existing lockfiles before acquisition or use. UNC and device paths are rejected as package sources.
