# Publish with NativeAOT

Use this guide to publish an existing DotProlog console project as a self-contained native
executable. Use [a supported SDK](../getting-started.md#prerequisites) and install the
native build tools for your operating system listed in the [.NET NativeAOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/).

## Publish the application

From the directory containing the [default console project](../index.md#create-a-console-project),
publish for the host platform. This example targets macOS on Apple silicon.

```console
dotnet publish HelloProlog/HelloProlog.dplproj -c Release -r osx-arm64 -p:PublishAot=true
```

Replace the project path and runtime identifier with your application's path and target; for
example, use `linux-x64` on an x64 Linux build host or `win-x64` on x64 Windows. Build on a host
that supports your chosen native target.

Run the executable in the publish directory printed by `dotnet publish`. For the example above:

```console
./HelloProlog/bin/Release/net10.0/osx-arm64/publish/HelloProlog
```

For a .NET 11 project, use its project name and the `net11.0` output directory.
On Windows, run `HelloProlog.exe` from the corresponding publish directory. Confirm that the
application produces the same results as its managed build, and investigate any trimming or AOT
warnings before distributing it.

## Compile a standalone Prolog file

`plc` translates Prolog directly into .NET IL and optionally invokes NativeAOT. From a repository
checkout, run:

```console
dotnet run --project src/DotProlog.Compiler.Cli -- samples/HelloProlog/hello.pl --output artifacts/hello-native --aot
./artifacts/hello-native/native/PrologProgram
```

Install the compiler from NuGet.org as the `DotProlog.Compiler.Cli` .NET tool:

```console
dotnet tool install DotProlog.Compiler.Cli --tool-path artifacts/compiler-tools --version 0.21.0
./artifacts/compiler-tools/plc --version
./artifacts/compiler-tools/plc samples/HelloProlog/hello.pl --output artifacts/installed-hello --aot
./artifacts/installed-hello/native/PrologProgram
```

Replace `--tool-path artifacts/compiler-tools` with `--global` to install `plc` on your tool PATH, or
use `--local` inside a directory with a tool manifest. Run the installed command from any working
directory. The tool includes the required DotProlog libraries and runs on .NET 10.
Native publishing also needs the SDK and native toolchain. For `plc --aot`, put the
directory containing `dotnet` on `PATH` as an absolute path. The compiler skips empty
and relative entries. See the
[.NET tool installation reference](https://learn.microsoft.com/dotnet/core/tools/dotnet-tool-install).

To test the compiler from the current checkout, pack it into an empty directory
and install from that directory alone. Use a fresh tool path so an existing
installation cannot affect the result.

```sh
dotnet pack src/DotProlog.Compiler.Cli -c Release -o artifacts/compiler-feed
dotnet tool install DotProlog.Compiler.Cli --tool-path artifacts/checkout-tools --source artifacts/compiler-feed
./artifacts/checkout-tools/plc --version
```

The directory passed to `plc --output` must not already exist. The native target defaults to the current host;
use `--rid` to select another target supported by your build toolchain. Windows produces
`PrologProgram.exe`. Use `:- initialization(main).` in the source to select the startup goal.

A runtime identifier may contain only letters, digits, `-` and `.`, must start with a letter, and may
be at most 64 characters long: `linux-x64`, `linux-musl-x64`, `osx-arm64`, and `win-x64` all qualify.
Any other value is a usage error, exit code 64, reported before anything is written, because the value
is passed to `dotnet publish` as an MSBuild property, where characters such as `;` and `,` have a
meaning of their own.

Native publishing is isolated from the output directory's surroundings. The generated publishing
project ignores `Directory.Build.props` and `Directory.Build.targets`, and `plc` runs `dotnet publish`
with `-noAutoResponse`, so a `Directory.Build.rsp` in the output directory or one of its ancestors
cannot add switches to the build.

Omit `--aot` to emit the managed assembly and its publishing assets only, then run it with
`dotnet artifacts/hello-native/PrologProgram.dll`. Multiple input files are compiled in argument
order. The compiler also accepts `--mode strict-iso` and `--flag double_quotes=chars`. Use
`--packages DIR` to compile Modern `library(Name)` imports from a restored propack workspace; the
lock and cache are verified without fetching, and the output runs without the workspace.

This path emits no C# source and requires no `.dplproj`. The managed output includes a deterministic
Portable PDB mapping emitted IL to the original Prolog documents and source spans. NativeAOT consumes
the emitted assembly through a generated SDK publishing project. Runtime consultation and
standard-library startup use the existing bytecode engine; build-time predicates execute the emitted
IL blocks.

## Verify runtime consultation

From the DotProlog repository root, the opt-in integration suite publishes and runs acceptance
applications, including runtime consultation, dynamic database changes, and an installed `plc`
compiling outside the repository:

```console
DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration
```

The command above uses a POSIX shell. In PowerShell:

```powershell
$env:DOTPROLOG_RUN_AOT_TESTS = '1'
dotnet test --project tests/Integration
```

This enables the integration suite, including slower toolchain checks, and may take several
minutes. Check its summary for failures and confirm the acceptance tests actually ran.

Runtime-loaded `.pl` files execute as internal bytecode inside the native application. For the
relationship to build-time generated code, see
[runtime architecture](../architecture/index.md#sdk-and-generated-facades).

## Debug a native build

Select **DotProlog: Debug NativeAOT** in VS Code to publish and launch a local debug
application. For a manual build use `dotnet publish App.dplproj -p:PublishAot=true -p:DotPrologDebug=true`
or `plc main.pl --debug --aot --output debug-app`.
The native executable runs normally unless launched with `--debug-adapter`, which
reserves standard I/O for the Debug Adapter Protocol. These builds include local
source paths and named variable slots. Omit the debug option for distribution.
