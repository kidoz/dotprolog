# DotProlog task shortcuts. Run `just` to list them.
# Requires the .NET 10 SDK; `just tools` installs the local tools (CSharpier).

solution := "DotProlog.slnx"
sample := "samples/HelloProlog/hello.pl"

default:
    @just --list

# Restore the local dotnet tools declared in .config/dotnet-tools.json.
tools:
    dotnet tool restore

# Restore NuGet packages for the whole solution.
restore:
    dotnet restore {{solution}}

# Build every project.
build configuration="Debug":
    dotnet build {{solution}} -c {{configuration}} --nologo

# Run every test project.
test configuration="Debug":
    dotnet test --solution {{solution}} -c {{configuration}} --no-ansi

# Run isolated compiler and runtime mutations on a POSIX host.
mutations:
    python3 tests/Integration/conformance_mutations.py

# Test generated C# on managed and published NativeAOT hosts.
mutations-generated:
    python3 tests/Integration/conformance_mutations.py --generated

# Test the standalone plc compiler's IL and NativeAOT executables.
mutations-plc:
    python3 tests/Integration/conformance_mutations.py --plc

# Compare seeded programs with a local SWI-Prolog installation.
swi-generated:
    DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*GeneratedProgramsMatchSwi' --fail-skips on

# Test dynamic predicate updates against an ordered list model without SWI-Prolog.
database-model:
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*DatabaseProgramsMatchOrderedModel' --fail-skips on

# Test seeded source parsing, stream reading and writer round trips offline.
reader-model:
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*SeededReaderMatchesModel' --fail-skips on

# Also check the same generated terms with SWI-Prolog.
swi-reader:
    DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*SeededReaderMatches*' --fail-skips on

# Check seeded arithmetic on the VM and direct IL without SWI-Prolog.
arithmetic-model:
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*SeededArithmeticMatchesModel' --fail-skips on

# Also check the shared arithmetic cases with SWI-Prolog.
swi-arithmetic:
    DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*SeededArithmeticMatches*' --fail-skips on

# Cross-check seeded programs and arithmetic on the VM, IL, generated C# and NativeAOT.
swi-seeds-compiled:
    DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*ReplayGeneratedSwiSeeds' --fail-skips on

# Save a verified reduction as a regression. The original mismatch still fails.
swi-promote seed:
    DOTPROLOG_SWI_SEED={{quote(seed)}} DOTPROLOG_SWI_COUNT=1 DOTPROLOG_SWI_PROMOTE=1 just swi-generated

# Replay permanent regressions on the VM and direct IL without SWI-Prolog.
swi-regressions:
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*ReplaySwiRegression' --fail-skips on

# Replay the same fixtures as generated C# on managed .NET and NativeAOT.
swi-regressions-compiled:
    DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration/Integration.Tests.csproj -c Release -- --filter-method '*ReplayGeneratedSwiRegressions' --fail-skips on

# Consult and run a Prolog file: `just run path/to/file.pl`.
run file:
    dotnet run --project src/DotProlog.Tool -- run {{file}}

# Run the Hello World sample.
hello:
    @just run {{sample}}

# Format all C# with CSharpier.
format: tools
    dotnet csharpier format .

# Fail if any C# file is not formatted; this is what CI should run.
format-check: tools
    dotnet csharpier check .

# Lint the Python tool scripts with Ruff.
lint-python:
    uv run --locked --only-group dev ruff check tests/Integration tests/conformance

# Type-check the Python tool scripts with mypy.
typecheck-python:
    uv run --locked --only-group dev mypy

# Replay a core ID or a qualified name such as 'reader#integer.rational'.
iso-case id:
    @python3 tests/conformance/iso_group.py --case {{quote(id)}}

# Retry only failed case, mode and route combinations from the latest replay or a saved directory.
[positional-arguments]
iso-failed *options:
    @python3 tests/conformance/iso_group.py --failed "$@"

# Compare saved replay directories and fail on newly failing executions.
iso-compare baseline current:
    @python3 tests/conformance/iso_history.py {{quote(baseline)}} {{quote(current)}}

# Select ISO replays by suite, clause, predicate, route or mode. Use --groups to browse.
[positional-arguments]
iso-group *filters:
    @python3 tests/conformance/iso_group.py "$@"

# Compare ordered answers, exceptions and effects from bytecode and direct IL.
[positional-arguments]
iso-diff *filters:
    @python3 tests/conformance/iso_group.py --suite differential "$@"

# Compare bytecode, direct IL, generated C# and its NativeAOT executable.
[positional-arguments]
iso-matrix *filters:
    @python3 tests/conformance/iso_group.py --suite differential --route matrix "$@"

# Check generated Prolog programs against independent models. Use --family all for every family.
[positional-arguments]
iso-properties *filters:
    @python3 tests/conformance/iso_group.py --suite property "$@"

# Sample distinct reproducible seeds across all property families.
[positional-arguments]
iso-random *options:
    @python3 tests/conformance/iso_random.py "$@"

# Run the complete local campaign or verify its saved evidence.
[positional-arguments]
iso-audit *options:
    @python3 tests/conformance/iso_audit.py "$@"

# Minimize a failed generated property from a saved replay, optionally filtering by seed, mode or route.
[positional-arguments]
iso-shrink directory *filters:
    @python3 tests/conformance/iso_group.py --shrink "$@"

# Recheck a saved reduction on the original backends without publishing a replay.
iso-repro directory:
    @python3 tests/conformance/iso_group.py --repro {{quote(directory)}}

# Recheck a minimal reduction and save its source and model answers as a permanent regression.
iso-promote directory:
    @python3 tests/conformance/iso_group.py --repro {{quote(directory)}} --promote

# Run the mapped ISO suites with fresh evidence, then report any gaps.
iso-coverage:
    #!/usr/bin/env bash
    set -eu
    mkdir -p artifacts
    reports=$(mktemp -d "${DOTPROLOG_COVERAGE_ROOT:-$PWD/artifacts}/iso-coverage.XXXXXXXX")
    echo "Evidence directory $reports"
    unset DOTPROLOG_LOGTALK_CASE_ID DOTPROLOG_PROGRAM_SEED DOTPROLOG_ISO_CASE_ID DOTPROLOG_ISO_GROUP
    failed=0
    export DOTPROLOG_EVIDENCE_DIRECTORY="$reports/evidence"
    export DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS=1 DOTPROLOG_RUN_AOT_TESTS=1
    export DOTPROLOG_RUN_EXTERNAL_CONFORMANCE_TESTS=1 MSBUILDDISABLENODEREUSE=1
    export DOTPROLOG_LOGTALK_REPORT_PATH="$reports/logtalk-iso-conformance.json"
    export DOTPROLOG_LOGTALK_IL_REPORT_PATH="$reports/logtalk-iso-direct-il.json"
    export DOTPROLOG_LOGTALK_GENERATED_REPORT_PATH="$reports/logtalk-iso-generated.json"
    export DOTPROLOG_LOGTALK_GENERATED_AOT_REPORT_PATH="$reports/logtalk-iso-generated-aot.json"
    export DOTPROLOG_PARTS_REPORT_PATH="$reports/iso-parts2-3.json"
    dotnet test --project tests/DotProlog.Compiler.Tests/DotProlog.Compiler.Tests.csproj -c Release --no-ansi -- --fail-skips on \
      --filter-class DotProlog.Compiler.Tests.ConformanceTests DotProlog.Compiler.Tests.StrictIsoReviewTests \
        DotProlog.Compiler.Tests.BuiltinBoundaryTests DotProlog.Compiler.Tests.IsoReaderCorpusTests \
        DotProlog.Compiler.Tests.ProfileConformanceTests DotProlog.Compiler.Tests.NativePredicateShadowingTests || failed=1
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release --no-ansi -- --fail-skips on \
      --filter-class Integration.Tests.BehaviorConformanceTests Integration.Tests.IndexConformanceTests \
        Integration.Tests.ModuleConformanceTests Integration.Tests.LocalIsoConformanceTests || failed=1
    dotnet test --project tests/Integration/Integration.Tests.csproj -c Release --no-ansi -- --fail-skips on \
      --filter-method '*PinnedIsoCorpusIsCompleteAndDirectCasesExecute' '*PinnedIsoCorpusExecutesThroughDirectIl' \
      '*PinnedIsoCorpusExecutesThroughGeneratedCSharpAndBothBoundaries' \
      '*PinnedGeneratedCSharpMatrixExecutesUnderNativeAot' '*IndependentModuleAndGrammarExamples' || failed=1
    python3 tests/conformance/coverage_report.py "$reports"
    exit "$failed"

# Rebuild the interactive report from one existing set of ISO evidence.
iso-report directory="artifacts":
    python3 tests/conformance/coverage_report.py {{quote(directory)}}

# Check ISO tracker consistency and build the documentation with warnings as errors.
docs:
    uv run --locked --only-group docs python tests/conformance/iso_tracker_check.py
    uv run --locked --only-group docs mkdocs build --strict

# Preview the documentation at http://127.0.0.1:8000/.
docs-serve:
    uv run --locked --only-group docs mkdocs serve

# Build, format-check, documentation, Python checks, and test — the gate before committing.
check: format-check lint-python typecheck-python docs build test

# Run the BenchmarkDotNet suite; pass a filter, e.g. `just bench '*Engine*'`.
bench filter="*":
    dotnet run -c Release --project benchmarks/DotProlog.Benchmarks -- --filter '{{filter}}'

# Delete build outputs.
clean:
    dotnet clean {{solution}} --nologo
    rm -rf BenchmarkDotNet.Artifacts

# Pack every publishable project into ./artifacts with checksums.
pack configuration="Release":
    rm -rf artifacts
    dotnet pack {{solution}} -c {{configuration}} -o artifacts --nologo
    cd artifacts && shasum -a 256 *.nupkg *.snupkg > SHA256SUMS
    @cat artifacts/SHA256SUMS
