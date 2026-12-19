# Portable package format, schema 1

This reference describes the [propack 0.18.0 candidate](https://github.com/kidoz/dotprolog/blob/main/CHANGELOG.md#propack-0180--unreleased).
Standalone 0.17.2 reads schema 1 but ignores policy files, rejects HTTPS redirects and lacks
offline restore.

This is the schema 1 contract for `propack.json`, a root catalog, and `propack.lock.json`.
Schema 1's fields and version rules are fixed for the stable release. Incompatible format
changes require a new schema number; additions to these strict objects are incompatible with older
readers. Tool releases may fix implementation defects without changing the format.

The [manifest editor schema](propack-manifest.schema.json) and
[lock editor schema](propack-lock.schema.json) describe object structure. The semantic checks below
also apply; JSON Schema alone cannot verify package contents, dependency graphs, or file hashes.
Configure schemas in the editor rather than adding `$schema` to a manifest: unknown fields are errors.

## Manifest

All names are case-sensitive. JSON is UTF-8; object property names use the spellings below. Unknown
fields and null values for non-nullable properties are rejected. Omitted properties take their defaults.
A root application and a dependency package use the same manifest format.

| Field | Type | Default | Meaning |
|---|---|---|---|
| `schema` | integer | `1` | Only schema 1 is supported |
| `name` | string | required | `owner/name`; each component starts with `[a-z]`, followed by `[a-z0-9_-]*` |
| `version` | string | `0.1.0` | Stable three-component package version |
| `engine` | string | `dotprolog` | Default execution/resolution target: `dotprolog` or `swi` |
| `catalog` | string or null | null | Root catalog path, relative to the root manifest |
| `engines` | object of string requirements | `{}` | Author-declared support by engine identifier |
| `modules` | object of source paths | `{}` | Module identifier to relative `.pl` source path |
| `dependencies` | object of dependency specifications | `{}` | Package identity to version/source specification |

An empty `engines` object means support is unspecified, not independently verified. Resolution
checks the root and every dependency against the root default engine when they restrict their engines. Execution checks
the installed engine version. The lock does not pin an installed engine, compiler, OS, or language
flags; consumers must pin their build environment separately.

A module identifier matches `[a-z][a-zA-Z0-9_]*`. Each module's file basename is `<identifier>.pl`.
The file starts with `:- module(identifier, Exports).`, after optional whitespace, `%` comments or
non-nested block comments. Schema 1 does not support quoted module identifiers in this header.
The header through the module name and following comma must occur within the first 64 KiB;
leading comments and whitespace count toward this limit. Header validation scans this prefix linearly.
Paths must remain inside the package. Each dependency declares its own `.pl` files in
`modules`. A declared path dependency nested within a package owns its subtree and declares
its modules separately. The parent tree hash still covers these files. Textual include
fragments can use another extension. Root applications can have
non-module entry files. Duplicate declared module names are errors across the whole graph,
including the root. Imports can see the whole graph, including transitive packages.
Module paths cannot contain the excluded segments `.git`, `bin`, `obj`, `.propack` or
`propack.lock.json`, including in root applications.

License and upstream provenance belong in package files such as `LICENSE.txt` and `UPSTREAM.json`;
they are not additional manifest fields. Packaging does not confer permission to redistribute code.

## Versions and dependencies

Versions are `major.minor.patch`, with decimal integers from 0 through 2147483647, no leading zeroes
except zero itself, no whitespace, prerelease suffix or build metadata. Dependency and engine
requirements are one of:

| Requirement | Matching versions |
|---|---|
| `1.2.3` | Exactly 1.2.3 |
| `*` | Any stable version |
| `^1.2.3` | At least 1.2.3 and below 2.0.0 |
| `^0.2.3` | At least 0.2.3 and below 0.3.0 |
| `^0.0.3` | Exactly 0.0.3 |

Each dependency is an object with the following fields; all except `version` default to null.

| Field | Meaning |
|---|---|
| `version` | Requirement, default `*` |
| `path` | Local source directory relative to the declaring manifest |
| `git` | Local repository path, HTTPS URL or `ssh://` URL |
| `revision` | Explicit Git branch, tag or commit; required with `git`, invalid without it |
| `archive` | Local ZIP path or HTTPS URL; package manifest at the archive root |
| `sha256` | Expected archive-byte digest; required for HTTPS archives, optional for local ZIPs; exactly 64 hexadecimal digits, compared without regard to case |

Choose exactly one non-null transport (`path`, `git`, `archive`), or omit transports to use the
root catalog. Git submodules and native build hooks are unsupported. Remote dependency packages
should use catalog dependencies; relative path dependencies must resolve within the acquired
snapshot to remain available on another machine. SCP-style Git addresses are not a transport URL
in schema 1. Absolute local paths are accepted but reduce portability.

HTTPS downloads follow at most five redirects. Every redirect target must be an `https` URL: a redirect to
`http` or to any other scheme, a redirect without a usable `Location` header, and a chain longer than
five redirects each stop the download with an error. No credentials are sent, so a redirect has nothing
to forward to another host. The digest authenticates the fetched bytes against the manifest however many
servers the request passed; it is not signed publisher metadata. Requiring a digest for HTTPS is a
security tightening of the earlier optional-checksum behavior. Existing manifests with unpinned
HTTPS archives must add a digest and explicitly update their lock.

Git acquisition disables local-clone optimization, recursive submodules, hooks and symbolic-link
checkout. Git symlinks become regular files containing the link text; their targets are never copied.
System/global Git configuration, user attributes and inherited `GIT_*` overrides are ignored,
including configured checkout filters, credential helpers and URL rewrites. SSH can still use the
installed SSH client's configuration and agent. Remote clones cannot use Git's file protocol.
Git locations, revisions and archive locations cannot contain control characters; spaces in local
paths remain supported. Resolved Git revisions must be hexadecimal commit object IDs.

The root catalog is a JSON object mapping package identities to arrays of source specifications.
Candidate `version` values are exact versions and must match their package manifests. Local catalog
source paths are relative to the catalog file. Dependency packages do not select their own catalogs.
Resolution tries candidates from newer to older and backtracks for version/source constraints.
An unavailable catalog transport is skipped so older candidates can be tried. Failed transports
are not retried during the same solve; if no solution remains, diagnostics include those failures.
Explicit source failures, checksum mismatches, refused redirects, corrupt cache entries and invalid
package contents are fatal and never trigger an automatic downgrade.
There is one version/source per package identity. Cycles, conflicting module exports, mismatched
package identities and unreachable or duplicate lock entries are errors. Resolution is bounded to
256 packages and 10,000 search steps.

## Lock and integrity

A generated lock contains:

| Field | Meaning |
|---|---|
| `schema` | `1` |
| `manifestHash` | Lowercase SHA-256 of the root manifest's exact bytes |
| `engine` | The manifest's default engine |
| `packages` | Selected packages sorted by name |

Each package contains `name`, its exact `version`, `source`, `requestedRevision` (nullable), and
`hash` (lowercase SHA-256 of the source tree). The source keeps its original requirement in
`source.version`. Git sources record the resolved commit in `source.revision` and the original
request in `requestedRevision`. Archive sources record their actual archive digest in `source.sha256`.
Local source locations in a generated lock are relative to the root project, including those
originally declared by dependencies. A bundled child inside a Git or archive snapshot instead
uses a path relative to its containing package so the lock can move between caches. Each
explicit request is resolved from its own manifest and compared with the same selected source.
Transport objects use the same field spellings as dependencies.

A tree hash is SHA-256 of the concatenation of records, ordered by relative path using ordinal
comparison. Each record is UTF-8 encoding of:

```text
<relative path with / separators><NUL><lowercase SHA-256 of file bytes><LF>
```

Directories contribute no records. At any depth, `.git`, `bin`, `obj`, `.propack` and
`propack.lock.json` are excluded. Filesystem symbolic links, FIFOs, sockets and devices are rejected.
Reads open without following symbolic links and check the opened file's type before reading;
package-relative parent directories are protected against replacement by symbolic links.
The native input checks support Windows and Linux/macOS x64/ARM64; other Unix ABIs fail explicitly.
Source trees have at most 10,000 files and 128 MiB of included file bytes. ZIP inputs validate
entry paths, types, and declared sizes before writing anything, then stream entries through a
bounded copy that enforces the 128 MiB total on actual extracted bytes, verifies each entry's
extracted size against its header, and rejects compression ratios above 200:1 past 1 MiB. Hashing
and copying count bytes actually read, including growth after the initial directory walk. The
two-minute HTTPS timeout
covers the whole download: every redirect, the response headers and the body. Integrity hashes
authenticate bytes against the committed lock; they do not authenticate a publisher or establish that
package code is safe.

Every transport publishes only the included file set into the cache. Excluded paths and empty
directories are omitted. Cache validation rejects those paths if they are later present, even when
the included file bytes still match the lock hash. Older Git/ZIP cache entries containing excluded
paths or empty directories must be removed and restored from their locked origins. A module that
used an excluded path must be moved into an included path and the lock explicitly updated.

`restore` creates a missing lock. With an existing lock it validates without changing the graph;
a changed manifest or local source package requires `update`. `restore --locked` also requires an
existing lock. Cached content is verified before use; missing content is reacquired from its locked
origin. Local source dependencies must remain present and unchanged even when cached. Catalog
changes alone do not invalidate a lock. Failed resolution leaves the old lock intact.

The cache location is not part of the lock. `PROPACK_CACHE` or `--cache` can select a different cache,
which must be outside the root project. On Linux and macOS a cache directory that propack creates is
accessible to its owner only, because cached content is trusted after it is verified; a directory that
already exists keeps its permissions. A complete cache permits locked restore without contacting
Git/archive origins or reading the catalog. `restore --offline` requires a lock and a complete
cache. It validates local sources, all snapshots and policy without acquisition or writes.
It accepts `--locked` as well. Compilation and graph inspection never fetch packages.

## Vulnerability and license policy

`propack.policy.json` is a root project file. It is not a schema 1 manifest, catalog, or lock field.
When the file is absent, restore and compilation behave as before. When it is present, `restore`,
`update`, `check`, `tree`, `run`, and every compile path that reads the lock apply it after the
bytes match the lock. A policy failure leaves an existing lock unchanged and does not write a new one.
`check` reports that the filters were not applied when the file is absent.

The policy object uses schema 1. Unknown fields are rejected.

| Field | Meaning |
|---|---|
| `schema` | `1` |
| `advisories` | Known-bad packages. Each has `id`, `package`, `summary`, and a `version`, a `versions` range or 64-digit `hash` |
| `advisoryFiles` | Advisory files relative to the project. Each is `{ "schema": 1, "advisories": [] }` |
| `ignore` | Advisory ids to accept. An id that is missing from the loaded advisories is an error |
| `licenses` | SPDX identifiers that may be declared. Omit the field to skip the license filter |

An advisory matches a locked dependency when the package name matches and every supplied version,
version range and tree hash matches; at least one of the three is required. The root application is
included; its hash is the included-file tree hash when an advisory supplies one. There is no network
advisory feed. The committed files are the whole database.

`version` names one exact version. `versions` names a range of versions, written as comparators
separated by spaces; a version is in the range when every comparator holds:

| Range | Matching versions |
|---|---|
| `<1.4.2` | Below 1.4.2 |
| `<=1.4.2` | 1.4.2 and below |
| `>=1.0.0 <1.4.2` | At least 1.0.0 and below 1.4.2 |
| `=1.2.3` or `1.2.3` | Exactly 1.2.3 |
| `^1.2.3` | The same versions as the dependency requirement `^1.2.3` |
| `*` | Any stable version |

An operator must be written directly before its version; `>= 1.0.0` is not a range. A range that does not
parse is rejected like any other invalid advisory field. Dependency and engine requirements are
unchanged and accept only an exact version, `*` or a caret range. `versions` was added to the policy
after the first stable release: propack versions that predate it reject a policy file that uses the
field as containing an unknown field.

The license filter reads the `license` string from each package's `UPSTREAM.json`, including the
root. `LICENSE.txt` remains human-readable text and is not parsed. The expression uses SPDX `AND`,
`OR`, `WITH`, and parentheses. `OR` passes when one side is allowed. `AND` passes when both sides
are allowed. `Apache-2.0 WITH LLVM-exception` is one allow-list entry. A missing or blank
declaration fails the check.

## Execution and exit codes

Restore requires no Prolog engine. `run` uses `swipl` or `dotnet-prolog`, and Git sources use `git`.
All three are looked up in the directories `PATH` lists, on Windows with each `PATHEXT` extension. Only
absolute `PATH` entries are searched: an empty or relative entry is skipped, so the current directory
never supplies one of these programs. A program that no absolute entry has is an error naming it; the
bare name is never handed to the operating system to search for again. `run` hands the engine its own
standard input, output and error
streams, so the program's output appears as the program produces it and `propack run` adds nothing of
its own. DotProlog's Modern
`use_module(library(Name))` resolves the explicit alias map; StrictIso rejects `use_module`.
There is no automatic dialect conversion. Engine support declarations are limited claims requiring
separate engine-specific tests. Initialization goals in applications should explicitly use `halt(1)`
on failed acceptance conditions, because engine initialization-failure behavior can differ.

| Result | Exit code |
|---|---|
| Successful package command | 0 |
| Usage/argument error | 64 |
| Package, integrity, input/output or engine-launch error | 65 |
| Executed program | Child process exit code |

`--version` reports the installed tool's informational version. The CLI and package schema versions
are separate: tool release versions are independent of dependency package versions even though schema 1 package versions
support only stable versions.
