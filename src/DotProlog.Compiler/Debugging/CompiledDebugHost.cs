using System.ComponentModel;
using DotProlog.Runtime;

namespace DotProlog.Compiler;

/// <summary>Generated entry-point support for applications built with debug probes.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CompiledDebugHost
{
    /// <summary>True when the editor launches this debug build as its adapter.</summary>
    public static bool Requested => Environment.GetCommandLineArgs() is [_, "--debug-adapter"];

    /// <summary>Relocates the source map after all block targets have been registered.</summary>
    public static void Register(PrologEngine engine, CompiledProgram program, string map)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(map);
        engine.SourceMap?.Debugger?.Register(program, map);
    }

    /// <summary>Hosts a single DAP session in the actual application process.</summary>
    public static int Run(PrologEngine engine, Func<PrologEngine, int[]> install)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(install);
        return RunAsync(engine, install).GetAwaiter().GetResult();
    }

    private static async Task<int> RunAsync(PrologEngine engine, Func<PrologEngine, int[]> install)
    {
        var input = Console.OpenStandardInput();
        await using var lifetime = input.ConfigureAwait(false);
        using var adapter = new DebugAdapter(Console.OpenStandardOutput()) { CompiledEngine = engine, Install = install };
        var stdin = Console.In;
        var stdout = Console.Out;
        var stderr = Console.Error;
        try
        {
            adapter.RedirectConsole();
            return await adapter.RunAsync(input).ConfigureAwait(false);
        }
        finally
        {
            Console.SetIn(stdin);
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }
}
