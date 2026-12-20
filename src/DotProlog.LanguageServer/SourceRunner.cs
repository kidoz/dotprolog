using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal static class SourceRunner
{
    internal static bool Load(PrologEngine engine, IEnumerable<string> sources)
    {
        foreach (var path in sources)
        {
            if (engine.SourcesRead.Contains(path, DocumentSnapshot.KeyComparer))
                continue;
            var loaded = engine.ConsultFile(path);
            foreach (var diagnostic in loaded.Diagnostics)
                engine.Error.WriteLine(diagnostic.ToString());
            if (!loaded.Success)
                return false;
        }
        return true;
    }

    internal static int Run(PrologEngine engine, IEnumerable<string> sources, string? test = null)
    {
        try
        {
            if (!Load(engine, sources))
                return 65;
            var result = engine.DrainPendingGoals(failOnInitializationError: test is not null);
            if (test is null)
                return result switch
                {
                    RunResult.Halted => engine.Machine.ExitCode,
                    RunResult.Failure => 66,
                    _ => 0,
                };
            if (result != RunResult.Success)
            {
                engine.Error.WriteLine("Test initialization failed or halted.");
                return 66;
            }
            var program = engine.Program;
            for (var id = 0; id < program.Symbols.FunctorCount; id++)
            {
                var functor = program.Symbols.GetFunctor(id);
                if (functor.Arity != 0 || !program.IsDefined(id))
                    continue;
                var name = program.Symbols.AtomName(functor.NameAtom);
                if (
                    ModuleProcedureName.Display(name) == test
                    && ModuleProcedureName.TryDecode(name, out _, out var local)
                    && local.StartsWith("test_", StringComparison.Ordinal)
                )
                    return engine.Machine.Solve(id) == RunResult.Success ? 0 : 66;
            }
            engine.Error.WriteLine($"Test {test}/0 was not found.");
            return 65;
        }
        catch (Exception error)
            when (error is PrologException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            engine.Error.WriteLine(error.Message);
            return error is PrologException ? 70 : 65;
        }
    }

    // Consulting here deliberately leaves initialization pending. A game loop must
    // not take over the prompt just because its source was selected in the editor.
    internal static int Repl(
        TextReader input,
        TextWriter output,
        PrologLanguageMode mode,
        ProjectConfiguration? project,
        string? path
    )
    {
        while (true)
        {
            using var engine = new PrologEngine(project?.Mode ?? mode, project?.Flags)
            {
                Input = input,
                Output = output,
                Error = output,
            };
            try
            {
                if (!Load(engine, project?.Sources ?? (path is null ? [] : [path])))
                    return 65;
            }
            catch (PrologException exception)
            {
                output.WriteLine(exception.Message);
                return 65;
            }
            string? pending = null;
            while (true)
            {
                if (pending is null)
                    output.Write("?- ");
                output.Flush();
                var line = pending ?? input.ReadLine()?.Trim();
                pending = null;
                if (line is null or ":quit")
                    return 0;
                if (line == ":reload")
                    break;
                if (line == ":clear")
                {
                    output.Write("\u001b[2J\u001b[H");
                    continue;
                }
                if (line.Length == 0)
                    continue;
                try
                {
                    using var solutions = engine.Query(line.EndsWith('.') ? line : line + ".").Solutions().GetEnumerator();
                    while (true)
                    {
                        if (!solutions.MoveNext())
                        {
                            output.WriteLine("false.");
                            break;
                        }
                        output.Write(solutions.Current.ToString());
                        if (solutions.Current.Bindings.Count == 0)
                        {
                            output.WriteLine(".");
                            break;
                        }
                        output.Write("  ");
                        output.Flush();
                        var response = input.ReadLine()?.Trim();
                        if (response != ";")
                        {
                            if (response is { Length: > 0 } and not ".")
                                pending = response;
                            output.WriteLine(".");
                            break;
                        }
                    }
                }
                catch (PrologException exception)
                {
                    output.WriteLine(exception.Message);
                }
            }
        }
    }
}
