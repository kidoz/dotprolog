# Security policy

## Supported versions

The current release is 0.18.0, published on NuGet.org and as a GitHub release carrying the packages,
native sample binaries, an SBOM, and checksums. 0.1.0 was released on GitHub only and never
reached NuGet.org. The latest released minor version is the one that receives security fixes;
older ones do not.

| Version | Supported |
|---|---|
| 0.18.x | Latest release only |
| 0.17.x and earlier | Unsupported |

## Reporting a vulnerability

Report privately through [GitHub Security Advisories](https://github.com/kidoz/dotprolog/security/advisories/new),
or by email to <ckidoz@gmail.com>. Please do not open a public issue for a vulnerability.

Include what you have: the version, a description, and the smallest program that shows the problem.
You should get an acknowledgement within seven days, and an assessment within thirty.

## What counts

DotProlog runs Prolog programs. The engine's job is to run what it is given, so a Prolog program
doing something destructive is not itself a vulnerability — it is the program doing what it says.
What matters is when the engine does something the program did not ask for:

- Memory corruption, or reading or writing outside the heap, trail, or stacks. The engine is
  written in safe C#, so this should be impossible; a way to do it is a serious bug.
- A crash of the host process that a Prolog program can cause without calling `halt/0` — anything
  the host cannot catch as a `PrologException`.
- A generated facade or entry point that emits C# doing something the contract did not describe.
- Reading a term, or consulting a file, that executes code as a side effect of parsing it.

## What does not count

- A Prolog program that loops forever, exhausts memory, or grows the heap without bound. The engine
  has no execution limits by default (hosts may configure `MachineLimits` on `Machine` or
  `PrologEngine` for heap, stack, trail, and choice-point bounds and `CancellationToken` for
  cancellation).
- `consult/1` running the directives of the file it loads. That is what consulting means; do not
  consult files you do not trust.
- A host that hands `user_input` or a writable stream to an untrusted program and is surprised by
  what the program does with it.
- Reaching a module's unexported predicate by qualifying it as `Module:Goal`. ISO/IEC 13211-2
  permits a processor to make such procedures inaccessible, and DotProlog deliberately does not:
  a module is a namespace, not a protection boundary.

DotProlog is not a sandbox. A Prolog program has whatever access the process running it has.
There is no per-engine filesystem grant or confinement policy. File predicates such as `open/3,4`,
`consult/1`, `ensure_loaded/1`, `include/1`, `see/1`, `tell/1`, and `append/1` use process
filesystem permissions. Redirecting `user_input` or `user_output` does not restrict access to other
files. Run untrusted programs in a separate process with operating-system-enforced filesystem and
resource restrictions.

`dotnet prolog lint` and the language server do not execute what they read, and they follow
`include/1` only inside the directory of the files they were given, or of the project for the
language server. They do not follow a symbolic link, an include outside that directory is reported
and not read, and expansion stops after 1,000 inclusions or 16 MiB of included text. A lint command
can widen the directory with `--include-root DIR`. This holds for analysis only; it does not
constrain what a loaded program reads.
