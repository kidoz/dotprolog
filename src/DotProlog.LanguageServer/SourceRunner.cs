using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal static class SourceRunner
{
    internal static int Run(PrologEngine engine, string path)
    {
        try
        {
            var loaded = engine.ConsultFile(path);
            foreach (var diagnostic in loaded.Diagnostics)
                engine.Error.WriteLine(diagnostic.ToString());
            if (!loaded.Success)
                return 65;
            return engine.RunPendingGoals() switch
            {
                RunResult.Halted => engine.Machine.ExitCode,
                RunResult.Failure => 66,
                _ => 0,
            };
        }
        catch (Exception error)
            when (error is PrologException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            engine.Error.WriteLine(error.Message);
            return error is PrologException ? 70 : 65;
        }
    }
}
