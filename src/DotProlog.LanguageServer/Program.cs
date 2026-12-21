using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--debug-adapter"])
        {
            using var input = Console.OpenStandardInput();
            using var adapter = new DebugAdapter(Console.OpenStandardOutput())
            {
                RunSource = SourceRunner.Run,
                EvaluateProject = async (path, configuration, token) =>
                {
                    var project = await ProjectEvaluator.EvaluateAsync(path, configuration, token).ConfigureAwait(false);
                    return (project.Mode, project.Flags, project.Sources);
                },
            };
            return await adapter.RunAsync(input).ConfigureAwait(false);
        }
        if (args is ["--run-file", var path, "--mode", var language] && PrologLanguageModes.TryParse(language, out var fileMode))
        {
            using var engine = new Compiler.PrologEngine(fileMode);
            return SourceRunner.Run(engine, [path]);
        }

        var repl = args is ["--repl", ..];
        if (repl)
            args = args[1..];
        string? source = null;
        var mode = PrologLanguageMode.Modern;
        string? projectPath = null;
        var configuration = "Debug";
        HashSet<string> options = new(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 == args.Length || !options.Add(args[index]))
                return Usage();
            switch (args[index])
            {
                case "--file" when repl:
                    source = args[index + 1];
                    break;
                case "--mode":
                    if (!PrologLanguageModes.TryParse(args[index + 1], out mode))
                        return Usage();
                    break;
                case "--project":
                    projectPath = args[index + 1];
                    break;
                case "--configuration":
                    configuration = args[index + 1];
                    break;
                default:
                    return Usage();
            }
        }
        if (
            (projectPath is not null && options.Contains("--mode"))
            || (projectPath is null && options.Contains("--configuration"))
        )
            return Usage();

        try
        {
            var project = projectPath is null
                ? null
                : await ProjectEvaluator.EvaluateAsync(projectPath, configuration).ConfigureAwait(false);
            if (repl)
                return SourceRunner.Repl(Console.In, Console.Out, mode, project, source);
            Func<CancellationToken, Task<ProjectConfiguration>>? reload = project is null
                ? null
                : token => ProjectEvaluator.EvaluateAsync(project.ProjectPath, configuration, token);
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            return await new LanguageServer(mode, project, reload).RunAsync(input, output).ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or InvalidDataException
                        or System.Text.Json.JsonException
                        or System.ComponentModel.Win32Exception
                        or ArgumentException
                        or InvalidOperationException
            )
        {
            await Console.Error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return projectPath is null ? 1 : 65;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            "Usage: dotprolog-lsp [--mode modern|strict-iso] | --project file.dplproj [--configuration Debug]"
        );
        return 64;
    }
}
