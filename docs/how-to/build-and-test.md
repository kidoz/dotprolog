# Build and test the repository

Use this guide when changing DotProlog itself or running the repository samples. Install Git and
[the .NET SDK and runtime](../getting-started.md#prerequisites). Clone the repository
and run the following commands.

```console
git clone https://github.com/kidoz/dotprolog.git
cd dotprolog
dotnet restore DotProlog.slnx
dotnet build DotProlog.slnx
dotnet test --solution DotProlog.slnx --no-ansi
```

The build must succeed and the test summary must report no failures. Integration tests that
publish native binaries or invoke external toolchains are opt-in; a normal test run skips them.
See [NativeAOT verification](publish-nativeaot.md#verify-runtime-consultation).

For the full contributor gate, install [just](https://just.systems/) and
[uv](https://docs.astral.sh/uv/), then run:

```console
uv sync --locked
just check
```

This also checks C# formatting, Python lint and types, the ISO trackers and the documentation build. See
[contributing](../contributing.md#repository-checks) for the individual commands.
