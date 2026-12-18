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

# Check ISO tracker consistency and build the documentation with warnings as errors.
docs:
    uv run --locked --only-group docs python tests/conformance/iso_tracker_check.py
    uv run --locked --only-group docs mkdocs build --strict

# Preview the documentation at http://127.0.0.1:8000/.
docs-serve:
    uv run --locked --only-group docs mkdocs serve

# Build, format-check, documentation, and test — the gate before committing.
check: format-check docs build test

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
