# Embed Prolog in C#

Use an embedded engine when a .NET application needs to consult source and query answers at run
time. Use [a supported SDK](../getting-started.md#prerequisites) and the .NET 10 runtime.
Start in your projects directory.

```console
dotnet new console -n PrologHostApp --framework net10.0
cd PrologHostApp
dotnet package add DotProlog.Compiler
```

Replace `Program.cs` in that directory with the following code.

```csharp
using DotProlog.Compiler;
using DotProlog.Runtime;

using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
var loaded = engine.ConsultText("colour(red). colour(green). colour(blue).\n");
if (!loaded.Success)
{
    foreach (var diagnostic in loaded.Diagnostics)
    {
        Console.Error.WriteLine(diagnostic);
    }

    return;
}

foreach (PrologSolution solution in engine.Query("colour(C)").Solutions())
{
    Console.WriteLine(solution["C"]);
}
```

Run the host:

```console
dotnet run
```

The final `\n` supplies the whitespace StrictIso expects after the last full stop.
The output should contain `red`, `green`, and `blue`, one per line. Substitute your own source
and goal once the host works. Check consultation diagnostics before querying.

Finish enumerating or dispose the current query before starting another goal on that engine.
Use separate engines for independent concurrent callers. See the
[embedding reference](../dotnet-integration.md#embed-the-engine) for value lifetimes and mode selection.

`Prove()`, `FirstOrDefault()`, and `PrologHost.CallOnce()` discard remaining alternatives before
returning. Disposing a `Solutions()` or `CallAll()` enumerator does the same. Detached answers
remain valid; use the low-level machine API when deliberately managing `Call()` and `Redo()`.

Dispose the engine after execution stops to flush and close streams opened by Prolog. Host-owned
standard input, output, and error remain open. `using` gives the engine that lifetime automatically.
When creating a typed facade over an existing engine, keep the engine alive for every facade call.

Host values are finite detached trees. Returning a cyclic term through `PrologQuery`,
`PrologHost.CallOnce`, or `PrologHost.CallAll` raises `representation_error(cyclic_term)`.
Shared finite subterms remain supported.

Set `engine.Machine.CancellationToken` before starting work to cancel execution cooperatively.
Cancellation raises `OperationCanceledException` between bytecode instructions or compiled blocks.
After cancellation, wait for execution to finish before disposing the engine. Blocking host code
and I/O require their own cancellation support; process isolation is needed for hard termination.
An escaping exception or cancellation discards the interrupted query, so `Redo()` reports failure.
Temporary `with_output_to/2` capture and redirection unwind to the preceding output selection.

For repeated calls with .NET values, use [predicate binding](../dotnet-integration.md#bind-a-predicate).
For generated methods such as `pricing.Discount(100.0, 15)`, follow
[create a typed Prolog library](create-library.md).
