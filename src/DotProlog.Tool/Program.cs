using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Packages;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Tool;

/// <summary>Command line entry point for the <c>dotnet prolog</c> tool.</summary>
internal static class Program
{
    private const string LanguageModeNames = PrologLanguageModes.Names;
    private const string LintProfileNames = "semantic|covington";

    private const string LintOptInRuleNames =
        LintDiagnosticIds.PossibleNonSteadfastClause
        + "|"
        + LintDiagnosticIds.PossibleNonTailRecursion
        + "|"
        + LintDiagnosticIds.PossibleMultifileCut
        + "|"
        + LintDiagnosticIds.PossibleRepeatWithoutCut
        + "|"
        + LintDiagnosticIds.PossibleFinalCut
        + "|"
        + LintDiagnosticIds.PossibleCatchAll
        + "|"
        + LintDiagnosticIds.PossibleMissingElse
        + "|"
        + LintDiagnosticIds.NonSnakeCasePredicate
        + "|"
        + LintDiagnosticIds.ExcessivePredicateArity
        + "|"
        + LintDiagnosticIds.ExcessiveSubgoalCount
        + "|"
        + LintDiagnosticIds.LocalImportShadow
        + "|"
        + LintDiagnosticIds.BuiltinShadow
        + "|"
        + LintDiagnosticIds.ContractOutputTypeMismatch
        + "|"
        + LintDiagnosticIds.LaterContractOutputTypeMismatch
        + "|"
        + LintDiagnosticIds.GroundRuleContractOutputTypeMismatch
        + "|"
        + LintDiagnosticIds.NumericGoal
        + "|"
        + LintDiagnosticIds.ContractInputTypeMismatch
        + "|"
        + LintDiagnosticIds.ContractImportArityMismatch;

    private const int ExitLintWarnings = 1;
    private const int ExitSuccess = 0;
    private const int ExitUsage = 64;
    private const int ExitCompileError = 65;
    private const int ExitGoalFailed = 66;
    private const int ExitRuntimeError = 70;

    private static int Main(string[] args) => Execute(args, Console.Out, Console.Error);

    /// <summary>Executes a tool command against explicit output streams.</summary>
    internal static int Execute(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            WriteUsage(output);
            return args.Length == 0 ? ExitUsage : ExitSuccess;
        }

        return args[0] switch
        {
            "package" => PackageCommands.Execute(args[1..], output, error),
            "restore" => PackageCommands.Execute(args, output, error),
            "lint" => Lint(args.AsSpan(1), error),
            "run" => Run(args.AsSpan(1), output, error),
            _ => UnknownCommand(args[0], error),
        };
    }

    private static int Run(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
    {
        var languageMode = PrologLanguageMode.Modern;
        List<string> flagEntries = [];
        List<string> paths = [];
        string? packageDirectory = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument == "--packages")
            {
                if (++index >= args.Length)
                {
                    error.WriteLine("error: missing directory after --packages");
                    return ExitUsage;
                }

                packageDirectory = args[index];
                continue;
            }

            if (argument == "--mode")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing language mode after --mode");
                    error.WriteLine($"       expected one of: {LanguageModeNames}");
                    return ExitUsage;
                }

                var selected = args[++index];
                if (!PrologLanguageModes.TryParse(selected, out languageMode))
                {
                    error.WriteLine($"error: unknown language mode: {selected}");
                    error.WriteLine($"       expected one of: {LanguageModeNames}");
                    return ExitUsage;
                }

                continue;
            }

            if (argument == "--flag")
            {
                if (!TryReadFlagEntry(args, ref index, flagEntries, error))
                {
                    return ExitUsage;
                }

                continue;
            }

            if (argument.StartsWith('-'))
            {
                error.WriteLine($"error: unknown run option: {argument}");
                WriteRunUsage(error);
                return ExitUsage;
            }

            paths.Add(argument);
        }

        if (paths.Count != 1)
        {
            WriteRunUsage(error);
            return ExitUsage;
        }

        if (!TryParseFlagEntries(flagEntries, error, out var flagOverrides))
        {
            return ExitUsage;
        }

        var path = paths[0];
        if (!File.Exists(path))
        {
            error.WriteLine($"error: file not found: {path}");
            return ExitUsage;
        }

        if (!TryCreateProgram(languageMode, flagOverrides, error, out _))
        {
            return ExitUsage;
        }

        using var engine = new PrologEngine(languageMode, flagOverrides) { Output = output, Error = error };

        // Directives run while the file loads, so an error one raises surfaces here as it would from
        // an initialization goal.
        try
        {
            if (packageDirectory is not null)
            {
                try
                {
                    var version = typeof(Program).Assembly.GetName().Version!;
                    engine.LibraryFiles = new PackageWorkspace(packageDirectory).GetLibraries(
                        "dotprolog",
                        $"{version.Major}.{version.Minor}.{version.Build}"
                    );
                }
                catch (Exception exception)
                    when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    error.WriteLine($"error: {exception.Message}");
                    return ExitCompileError;
                }
            }

            var loaded = engine.ConsultFile(path);
            foreach (var diagnostic in loaded.Diagnostics)
            {
                error.WriteLine(diagnostic.ToString());
            }

            if (!loaded.Success)
            {
                return ExitCompileError;
            }

            var result = engine.RunPendingGoals();
            output.Flush();

            return result switch
            {
                RunResult.Halted => engine.Machine.ExitCode,
                RunResult.Failure => ExitGoalFailed,
                _ => ExitSuccess,
            };
        }
        catch (Exception exception)
            when (exception
                    is InvalidDataException
                        or IOException
                        or UnauthorizedAccessException
                        or System.Text.Json.JsonException
            )
        {
            error.WriteLine($"error: {exception.Message}");
            return ExitCompileError;
        }
        catch (PrologException exception)
        {
            output.Flush();
            error.WriteLine($"error: {exception.Message}");
            return ExitRuntimeError;
        }
    }

    private static int Lint(ReadOnlySpan<string> args, TextWriter error)
    {
        var languageMode = PrologLanguageMode.Modern;
        var lintOptions = PrologLintOptions.SemanticOnly;
        var warningsAsErrors = false;
        int? indentSize = null;
        int? maxLineLength = null;
        int? maxClauseLines = null;
        int? maxPredicateArity = null;
        int? maxClauseSubgoals = null;
        string? includeRoot = null;
        List<string> flagEntries = [];
        List<string> enabledRules = [];
        List<string> contractPaths = [];
        List<string> mappingPaths = [];
        List<string> paths = [];

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument == "--warnings-as-errors")
            {
                warningsAsErrors = true;
                continue;
            }

            if (argument == "--mapping")
            {
                if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error.WriteLine("error: missing mapping file after --mapping");
                    return ExitUsage;
                }
                mappingPaths.Add(args[++index]);
                continue;
            }

            if (argument == "--contract")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing contract file after --contract");
                    return ExitUsage;
                }

                contractPaths.Add(args[++index]);
                continue;
            }

            if (argument == "--mode")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing language mode after --mode");
                    error.WriteLine($"       expected one of: {LanguageModeNames}");
                    return ExitUsage;
                }

                var selected = args[++index];
                if (!PrologLanguageModes.TryParse(selected, out languageMode))
                {
                    error.WriteLine($"error: unknown language mode: {selected}");
                    error.WriteLine($"       expected one of: {LanguageModeNames}");
                    return ExitUsage;
                }

                continue;
            }

            if (argument == "--flag")
            {
                if (!TryReadFlagEntry(args, ref index, flagEntries, error))
                {
                    return ExitUsage;
                }

                continue;
            }

            if (argument == "--enable-rule")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing diagnostic identifier after --enable-rule");
                    error.WriteLine($"       expected one of: {LintOptInRuleNames}");
                    return ExitUsage;
                }

                var selected = args[++index];
                var rule = selected.ToUpperInvariant() switch
                {
                    LintDiagnosticIds.PossibleNonSteadfastClause => LintDiagnosticIds.PossibleNonSteadfastClause,
                    LintDiagnosticIds.PossibleNonTailRecursion => LintDiagnosticIds.PossibleNonTailRecursion,
                    LintDiagnosticIds.PossibleMultifileCut => LintDiagnosticIds.PossibleMultifileCut,
                    LintDiagnosticIds.PossibleRepeatWithoutCut => LintDiagnosticIds.PossibleRepeatWithoutCut,
                    LintDiagnosticIds.PossibleFinalCut => LintDiagnosticIds.PossibleFinalCut,
                    LintDiagnosticIds.PossibleCatchAll => LintDiagnosticIds.PossibleCatchAll,
                    LintDiagnosticIds.PossibleMissingElse => LintDiagnosticIds.PossibleMissingElse,
                    LintDiagnosticIds.NonSnakeCasePredicate => LintDiagnosticIds.NonSnakeCasePredicate,
                    LintDiagnosticIds.ExcessivePredicateArity => LintDiagnosticIds.ExcessivePredicateArity,
                    LintDiagnosticIds.ExcessiveSubgoalCount => LintDiagnosticIds.ExcessiveSubgoalCount,
                    LintDiagnosticIds.LocalImportShadow => LintDiagnosticIds.LocalImportShadow,
                    LintDiagnosticIds.BuiltinShadow => LintDiagnosticIds.BuiltinShadow,
                    LintDiagnosticIds.ContractOutputTypeMismatch => LintDiagnosticIds.ContractOutputTypeMismatch,
                    LintDiagnosticIds.LaterContractOutputTypeMismatch => LintDiagnosticIds.LaterContractOutputTypeMismatch,
                    LintDiagnosticIds.GroundRuleContractOutputTypeMismatch =>
                        LintDiagnosticIds.GroundRuleContractOutputTypeMismatch,
                    LintDiagnosticIds.NumericGoal => LintDiagnosticIds.NumericGoal,
                    LintDiagnosticIds.ContractInputTypeMismatch => LintDiagnosticIds.ContractInputTypeMismatch,
                    LintDiagnosticIds.ContractImportArityMismatch => LintDiagnosticIds.ContractImportArityMismatch,
                    _ => null,
                };
                if (rule is null)
                {
                    error.WriteLine($"error: unsupported lint rule: {selected}");
                    error.WriteLine($"       expected one of: {LintOptInRuleNames}");
                    return ExitUsage;
                }

                enabledRules.Add(rule);
                continue;
            }

            if (argument == "--profile")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing lint profile after --profile");
                    error.WriteLine($"       expected one of: {LintProfileNames}");
                    return ExitUsage;
                }

                var selected = args[++index];
                if (selected.Equals("semantic", StringComparison.OrdinalIgnoreCase))
                {
                    lintOptions = PrologLintOptions.SemanticOnly;
                }
                else if (selected.Equals("covington", StringComparison.OrdinalIgnoreCase))
                {
                    lintOptions = PrologLintOptions.Covington;
                }
                else
                {
                    error.WriteLine($"error: unknown lint profile: {selected}");
                    error.WriteLine($"       expected one of: {LintProfileNames}");
                    return ExitUsage;
                }

                continue;
            }

            if (argument == "--include-root")
            {
                if (index + 1 >= args.Length)
                {
                    error.WriteLine("error: missing directory after --include-root");
                    return ExitUsage;
                }

                if (!Directory.Exists(args[index + 1]))
                {
                    error.WriteLine($"error: --include-root is not a directory: {args[index + 1]}");
                    return ExitUsage;
                }

                includeRoot = Path.GetFullPath(args[++index]);
                continue;
            }

            if (argument == "--indent-size")
            {
                if (!TryReadPositiveLintInteger(args, ref index, argument, error, out var value))
                {
                    return ExitUsage;
                }

                indentSize = value;
                continue;
            }

            if (argument == "--max-line-length")
            {
                if (!TryReadPositiveLintInteger(args, ref index, argument, error, out var value))
                {
                    return ExitUsage;
                }

                maxLineLength = value;
                continue;
            }

            if (argument == "--max-clause-lines")
            {
                if (!TryReadPositiveLintInteger(args, ref index, argument, error, out var value))
                {
                    return ExitUsage;
                }

                maxClauseLines = value;
                continue;
            }

            if (argument == "--max-predicate-arity")
            {
                if (!TryReadPositiveLintInteger(args, ref index, argument, error, out var value))
                {
                    return ExitUsage;
                }

                maxPredicateArity = value;
                continue;
            }

            if (argument == "--max-clause-subgoals")
            {
                if (!TryReadPositiveLintInteger(args, ref index, argument, error, out var value))
                {
                    return ExitUsage;
                }

                maxClauseSubgoals = value;
                continue;
            }

            if (argument.StartsWith('-'))
            {
                error.WriteLine($"error: unknown lint option: {argument}");
                WriteLintUsage(error);
                return ExitUsage;
            }

            paths.Add(argument);
        }

        if (paths.Count == 0 && (mappingPaths.Count == 0 || contractPaths.Count != 0))
        {
            WriteLintUsage(error);
            return ExitUsage;
        }

        if (!TryParseFlagEntries(flagEntries, error, out var flagOverrides))
        {
            return ExitUsage;
        }

        lintOptions = lintOptions with
        {
            IndentSize = indentSize ?? lintOptions.IndentSize,
            MaxLineLength = maxLineLength ?? lintOptions.MaxLineLength,
            MaxClauseLines = maxClauseLines ?? lintOptions.MaxClauseLines,
            MaxPredicateArity = maxPredicateArity ?? lintOptions.MaxPredicateArity,
            MaxClauseSubgoals = maxClauseSubgoals ?? lintOptions.MaxClauseSubgoals,
            EnabledRules = enabledRules,
        };

        var foundErrors = false;
        var foundWarnings = false;
        List<(string Name, string Text)> mappingFiles = [];
        foreach (var path in mappingPaths)
        {
            if (!TryReadContractFile(path, error, out var file))
                return ExitCompileError;
            mappingFiles.Add(file);
        }
        var sharedMappings = SharedRecordMappings.Read(mappingFiles, languageMode);
        foreach (var diagnostic in sharedMappings.Diagnostics)
        {
            error.WriteLine(diagnostic.ToString());
            foundWarnings |= diagnostic.Severity == DiagnosticSeverity.Warning;
        }
        if (!sharedMappings.Success)
            return ExitCompileError;
        if (paths.Count == 0)
            return warningsAsErrors && foundWarnings ? ExitLintWarnings : ExitSuccess;

        List<(ModuleContract Contract, string FileName)> contracts = [];
        foreach (var path in contractPaths)
        {
            string[] matchingSources = [.. paths.Where(source => SameBaseName(path, source))];
            if (matchingSources.Length != 1)
            {
                error.WriteLine($"error: contract {path} must have the same base name as exactly one named .pl source");
                return ExitUsage;
            }

            if (!TryReadContractFile(path, error, out var file))
            {
                foundErrors = true;
                continue;
            }
            var result = ContractReader.Read(file.Text, "DotProlog", file.Name, languageMode, sharedMappings);
            foreach (var diagnostic in result.Diagnostics)
            {
                error.WriteLine(diagnostic.ToString());
                foundErrors |= diagnostic.Severity == DiagnosticSeverity.Error;
                foundWarnings |= diagnostic.Severity == DiagnosticSeverity.Warning;
            }

            if (result.Success)
            {
                contracts.Add((result.Contract!, file.Name));
            }
        }

        List<PrologLintSource> sources = [];
        var includeRootDirectory = includeRoot ?? CommonDirectory(paths);
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                error.WriteLine($"error: file not found: {path}");
                foundErrors = true;
                continue;
            }

            var absolute = Path.GetFullPath(path);
            string source;
            try
            {
                source = File.ReadAllText(absolute);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"error: cannot read {path}: {exception.Message}");
                foundErrors = true;
                continue;
            }

            if (!TryCreateProgram(languageMode, flagOverrides, error, out var program))
            {
                return ExitUsage;
            }

            var loaded = PrologLintSourceLoader.LoadBounded(
                absolute,
                source,
                program,
                PrologLintSourceLoader.ReadBounded,
                includeRootDirectory,
                CancellationToken.None
            );
            sources.Add(loaded.Source);
            foreach (var diagnostic in loaded.Diagnostics)
            {
                error.WriteLine(diagnostic.ToString());
                foundErrors |= diagnostic.Severity == DiagnosticSeverity.Error;
                foundWarnings |= diagnostic.Severity == DiagnosticSeverity.Warning;
            }
        }

        var imports = contracts.SelectMany(item => item.Contract.Imports).ToArray();
        lintOptions = lintOptions with
        {
            ForeignPredicates =
            [
                .. imports.Select(import => new PredicateIndicator(import.PredicateName, import.Signature.Count)),
            ],
        };
        var diagnostics = PrologLinter.AnalyzeProgram(sources, lintOptions).ToList();
        PrologContractLinter.AddImportDiagnostics(sources, imports, diagnostics, CancellationToken.None);
        foreach (var diagnostic in diagnostics)
        {
            error.WriteLine(diagnostic.ToString());
            foundErrors |= diagnostic.Severity == DiagnosticSeverity.Error;
            foundWarnings |= diagnostic.Severity == DiagnosticSeverity.Warning;
        }

        foreach ((var contract, var fileName) in contracts)
        {
            foreach (var diagnostic in PrologContractLinter.Analyze(sources, contract, fileName, lintOptions))
            {
                error.WriteLine(diagnostic.ToString());
                foundErrors |= diagnostic.Severity == DiagnosticSeverity.Error;
                foundWarnings |= diagnostic.Severity == DiagnosticSeverity.Warning;
            }
        }

        if (foundErrors)
        {
            return ExitCompileError;
        }

        return warningsAsErrors && foundWarnings ? ExitLintWarnings : ExitSuccess;
    }

    private static bool TryReadContractFile(string path, TextWriter error, out (string Name, string Text) file)
    {
        file = default;
        if (!File.Exists(path))
        {
            error.WriteLine($"error: file not found: {path}");
            return false;
        }
        try
        {
            var absolute = Path.GetFullPath(path);
            file = (absolute, File.ReadAllText(absolute));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"error: cannot read {path}: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// The deepest directory that holds every named source. A source's text names the files it
    /// includes, so analysis follows an include only inside a directory the user named a source in.
    /// </summary>
    private static string CommonDirectory(IReadOnlyList<string> paths)
    {
        string? common = null;
        foreach (var path in paths)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (directory is null)
            {
                continue;
            }

            if (common is null)
            {
                common = directory;
                continue;
            }

            // Step up until the directory is inside the common one. A filesystem root has no parent,
            // and a path on another root is never inside it, so the walk stops there.
            while (!Contains(common, directory) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(common)) is { } parent)
            {
                common = parent;
            }
        }

        return common ?? Directory.GetCurrentDirectory();

        static bool Contains(string directory, string candidate)
        {
            var relative = Path.GetRelativePath(directory, candidate);

            return relative == "."
                || !(relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative));
        }
    }

    private static bool SameBaseName(string left, string right) =>
        string.Equals(
            Path.GetFileNameWithoutExtension(left),
            Path.GetFileNameWithoutExtension(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
        );

    private static int UnknownCommand(string command, TextWriter error)
    {
        error.WriteLine($"error: unknown command '{command}'");
        WriteUsage(error);
        return ExitUsage;
    }

    private static bool TryReadFlagEntry(ReadOnlySpan<string> args, ref int index, List<string> flagEntries, TextWriter error)
    {
        if (index + 1 >= args.Length)
        {
            error.WriteLine("error: missing flag override after --flag");
            error.WriteLine($"       expected: {PrologFlagOverrides.Entries}");
            return false;
        }

        flagEntries.Add(args[++index]);
        return true;
    }

    private static bool TryCreateProgram(
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        TextWriter error,
        out BytecodeProgram program
    )
    {
        try
        {
            program = new BytecodeProgram(languageMode, flagOverrides);
            return true;
        }
        catch (ArgumentException exception)
        {
            error.WriteLine($"error: invalid flag override: {exception.Message}");
            program = null!;
            return false;
        }
    }

    private static bool TryParseFlagEntries(List<string> flagEntries, TextWriter error, out PrologFlagOverrides flagOverrides)
    {
        if (PrologFlagOverrides.TryParse(string.Join(';', flagEntries), out flagOverrides, out var flagError))
        {
            return true;
        }

        error.WriteLine($"error: invalid flag override: {flagError}");
        return false;
    }

    private static bool TryReadPositiveLintInteger(
        ReadOnlySpan<string> args,
        ref int index,
        string option,
        TextWriter error,
        out int value
    )
    {
        if (index + 1 >= args.Length)
        {
            error.WriteLine($"error: missing positive integer after {option}");
            value = 0;
            return false;
        }

        var selected = args[++index];
        if (!int.TryParse(selected, out value) || value <= 0)
        {
            error.WriteLine($"error: invalid value for {option}: {selected}");
            error.WriteLine("       expected a positive integer");
            return false;
        }

        return true;
    }

    private static void WriteUsage(TextWriter output)
    {
        output.WriteLine("dotnet prolog — run and analyze Prolog on .NET");
        output.WriteLine();
        output.WriteLine("Usage:");
        output.WriteLine($"  dotnet prolog run [--mode {LanguageModeNames}] [--flag name=value] <file.pl>");
        output.WriteLine("      consult a file and run its goals; --packages DIR uses a verified package lock");
        output.WriteLine("  dotnet prolog restore [--locked] [--offline] [--project DIR]");
        output.WriteLine("  dotnet prolog package <command> (init, add, remove, restore, update, check, tree, run)");
        output.WriteLine($"  dotnet prolog lint [--mode {LanguageModeNames}] [--flag name=value] [--profile {LintProfileNames}]");
        output.WriteLine(
            $"      [--enable-rule {LintOptInRuleNames}] [--contract FILE] [--mapping FILE] [--include-root DIR] [--warnings-as-errors] <file.pl>..."
        );
        output.WriteLine("      analyze source without consulting it or executing directives");
        output.WriteLine("  dotnet prolog lint --mapping FILE [--mapping FILE ...]");
        output.WriteLine("      validate shared record mappings without a contract or source file");
        output.WriteLine();
        output.WriteLine("Language modes:");
        output.WriteLine("  modern       ISO core with DotProlog extensions (default)");
        output.WriteLine("  strict-iso   same ISO core and defaults, with implementation-specific features rejected");
        output.WriteLine("  Both modes start with double_quotes=chars and char_conversion=on.");
        output.WriteLine();
        output.WriteLine("Flag overrides (--flag, repeatable) layer an initial flag value over the mode:");
        output.WriteLine($"  {PrologFlagOverrides.Entries}");
        output.WriteLine("  Only modern accepts an explicit double_quotes=string override.");
    }

    private static void WriteRunUsage(TextWriter output)
    {
        output.WriteLine($"Usage: dotnet prolog run [--mode {LanguageModeNames}] [--flag name=value] <file.pl>");
    }

    private static void WriteLintUsage(TextWriter output)
    {
        output.WriteLine(
            $"Usage: dotnet prolog lint [--mode {LanguageModeNames}] [--flag name=value] [--profile {LintProfileNames}]"
        );
        output.WriteLine("       [--indent-size N] [--max-line-length N] [--max-clause-lines N]");
        output.WriteLine("       [--max-predicate-arity N] [--max-clause-subgoals N]");
        output.WriteLine(
            $"       [--enable-rule {LintOptInRuleNames}] [--contract FILE] [--mapping FILE] [--include-root DIR] [--warnings-as-errors]"
        );
        output.WriteLine("       <file.pl>...");
        output.WriteLine("       dotnet prolog lint --mapping FILE [--mapping FILE ...]");
        output.WriteLine();
        output.WriteLine("An include is followed only inside the directory that holds every named source;");
        output.WriteLine("--include-root DIR widens that to DIR.");
    }
}
