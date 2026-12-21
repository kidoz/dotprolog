using System.Globalization;
using System.Text;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

/// <summary>
/// Emits the entry point for a <c>.dplproj</c> built as an application, so that Prolog is a language
/// you can write a program in rather than only a library other languages call.
/// </summary>
/// <remarks>
/// The program's sources are lowered to generated C# at build time, then its
/// <c>:- initialization</c> goals run. Exit codes follow the <c>dotnet prolog</c> tool: the code
/// <c>halt/1</c> asked for, 1 for a goal that failed, and 70 for a ball nothing caught.
/// </remarks>
public static class EntryPointGenerator
{
    /// <summary>The type name generated, which the SDK points <c>StartupObject</c> at.</summary>
    public const string TypeName = "PrologProgram";

    /// <summary>
    /// Generates a test host entry point, which hands the sources to Microsoft.Testing.Platform so
    /// that <c>dotnet test</c> discovers and runs the project's <c>test_*</c> predicates.
    /// </summary>
    /// <param name="namespace">Namespace to generate into.</param>
    /// <param name="sources">Each source file's name and contents.</param>
    public static string GenerateTestHost(string @namespace, IReadOnlyList<(string Name, string Text)> sources) =>
        GenerateTestHost(@namespace, sources, PrologLanguageMode.Modern);

    /// <summary>Generates a test host using <paramref name="languageMode"/>.</summary>
    public static string GenerateTestHost(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode
    ) => GenerateTestHost(@namespace, sources, languageMode, PrologFlagOverrides.None);

    /// <summary>Generates a test host with <paramref name="flagOverrides"/> layered over the mode.</summary>
    public static string GenerateTestHost(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides
    )
    {
        var source = GenerateTestHost(@namespace, sources, languageMode, flagOverrides, out var diagnostics);
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            throw new ArgumentException($"Prolog tests did not compile: {string.Join("; ", diagnostics)}", nameof(sources));
        }

        return source;
    }

    /// <summary>Generates source, returning positioned diagnostics and empty source on compilation errors.</summary>
    public static string GenerateTestHost(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics
    ) => GenerateTestHost(@namespace, sources, languageMode, flagOverrides, out diagnostics, null);

    /// <summary>Generates source using explicit library aliases, returning positioned diagnostics.</summary>
    public static string GenerateTestHost(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyDictionary<string, string>? libraryFiles
    )
    {
        ArgumentNullException.ThrowIfNull(@namespace);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(flagOverrides);

        var compiledProgram = CompiledProgramEmitter.Generate(
            sources,
            "__CompiledTests",
            [],
            languageMode,
            flagOverrides,
            out diagnostics,
            libraryFiles
        );
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DotProlog.Syntax.DiagnosticSeverity.Error))
        {
            return string.Empty;
        }

        var text = new StringBuilder();

        AppendHeader(text, @namespace);
        text.AppendLine("/// <summary>Entry point for a Prolog test project.</summary>");
        text.AppendLine(CultureInfo.InvariantCulture, $"internal static class {TypeName}");
        text.AppendLine("{");
        text.AppendLine("    private static global::System.Threading.Tasks.Task<int> Main(string[] args) =>");
        text.AppendLine("        global::DotProlog.Testing.PrologTestHost.RunAsync(args, CreateEngine);");
        text.AppendLine();
        text.AppendLine(
            "    private static global::DotProlog.Compiler.PrologEngine CreateEngine(global::System.Threading.CancellationToken cancellationToken)"
        );
        text.AppendLine("    {");
        text.AppendLine("        // Muted while loading: directive output belongs to no single test, and during");
        text.AppendLine("        // discovery it would repeat once per scan. The runner attaches per-test writers.");
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"        var engine = new global::DotProlog.Compiler.PrologEngine({FlagOverridesSyntax.EngineArguments(languageMode, flagOverrides)})"
        );
        text.AppendLine("        {");
        text.AppendLine("            Output = global::System.IO.TextWriter.Null,");
        text.AppendLine("            Error = global::System.IO.TextWriter.Null,");
        text.AppendLine("            Input = global::System.IO.TextReader.Null,");
        text.AppendLine("        };");
        text.AppendLine("        engine.Machine.CancellationToken = cancellationToken;");
        text.AppendLine("        try");
        text.AppendLine("        {");
        text.AppendLine("            global::DotProlog.Generated.ForeignPredicateRegistry.Register(engine.Program.Builtins);");
        text.AppendLine("            int[] initialization = __CompiledTests.Install(engine);");
        text.AppendLine("            global::DotProlog.Runtime.RunResult result = engine.RunInitializers(initialization);");
        text.AppendLine("            if (result != global::DotProlog.Runtime.RunResult.Success)");
        text.AppendLine("            {");
        text.AppendLine(
            "                throw new global::DotProlog.Runtime.PrologException(result == global::DotProlog.Runtime.RunResult.Halted ? $\"Initialization halted with exit code {engine.Machine.ExitCode}.\" : \"Initialization failed.\");"
        );
        text.AppendLine("            }");
        text.AppendLine("            return engine;");
        text.AppendLine("        }");
        text.AppendLine("        catch");
        text.AppendLine("        {");
        text.AppendLine("            engine.Dispose();");
        text.AppendLine("            throw;");
        text.AppendLine("        }");
        text.AppendLine("    }");
        text.AppendLine();
        text.Append(compiledProgram);
        text.AppendLine("}");

        return text.ToString();
    }

    private static void AppendHeader(StringBuilder text, string @namespace)
    {
        text.AppendLine("// <auto-generated />");
        text.AppendLine("// Generated by DotProlog.CodeGen.CSharp. Edit the .pl files instead.");
        text.AppendLine("#nullable enable");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"namespace {SyntaxFacts.NamespaceDeclaration(@namespace)};");
        text.AppendLine();
    }

    /// <summary>Generates the entry point for <paramref name="sources"/>.</summary>
    /// <param name="namespace">Namespace to generate into.</param>
    /// <param name="sources">Each source file's name and contents, consulted in order.</param>
    public static string Generate(string @namespace, IReadOnlyList<(string Name, string Text)> sources) =>
        Generate(@namespace, sources, PrologLanguageMode.Modern);

    /// <summary>Generates an application entry point using <paramref name="languageMode"/>.</summary>
    public static string Generate(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode
    ) => Generate(@namespace, sources, languageMode, PrologFlagOverrides.None);

    /// <summary>Generates an application entry point with <paramref name="flagOverrides"/> layered over the mode.</summary>
    public static string Generate(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides
    )
    {
        var source = Generate(@namespace, sources, languageMode, flagOverrides, out var diagnostics);
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            throw new ArgumentException($"Prolog sources did not compile: {string.Join("; ", diagnostics)}", nameof(sources));
        }

        return source;
    }

    /// <summary>Generates source, returning positioned diagnostics and empty source on compilation errors.</summary>
    public static string Generate(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics
    ) => Generate(@namespace, sources, languageMode, flagOverrides, out diagnostics, null);

    /// <summary>Generates source using explicit library aliases, returning positioned diagnostics.</summary>
    public static string Generate(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyDictionary<string, string>? libraryFiles
    ) => Generate(@namespace, sources, languageMode, flagOverrides, out diagnostics, libraryFiles, false);

    internal static string Generate(
        string @namespace,
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyDictionary<string, string>? libraryFiles,
        bool debug
    )
    {
        ArgumentNullException.ThrowIfNull(@namespace);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(flagOverrides);

        var compiledProgram = CompiledProgramEmitter.Generate(
            sources,
            "__CompiledProgram",
            [],
            languageMode,
            flagOverrides,
            out diagnostics,
            libraryFiles,
            debug: debug
        );
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DotProlog.Syntax.DiagnosticSeverity.Error))
        {
            return string.Empty;
        }

        var text = new StringBuilder();

        text.AppendLine("// <auto-generated />");
        text.AppendLine("// Generated by DotProlog.CodeGen.CSharp. Edit the .pl files instead.");
        text.AppendLine("#nullable enable");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"namespace {SyntaxFacts.NamespaceDeclaration(@namespace)};");
        text.AppendLine();
        text.AppendLine("/// <summary>Entry point for a Prolog application.</summary>");
        text.AppendLine(CultureInfo.InvariantCulture, $"internal static class {TypeName}");
        text.AppendLine("{");

        text.AppendLine("    private static int Main()");
        text.AppendLine("    {");
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"        using var engine = new global::DotProlog.Compiler.PrologEngine({FlagOverridesSyntax.EngineArguments(languageMode, flagOverrides)});"
        );
        text.AppendLine("        try");
        text.AppendLine("        {");
        text.AppendLine("            global::DotProlog.Generated.ForeignPredicateRegistry.Register(engine.Program.Builtins);");
        if (debug)
            text.AppendLine(
                "            if (global::DotProlog.Compiler.CompiledDebugHost.Requested) return global::DotProlog.Compiler.CompiledDebugHost.Run(engine, __CompiledProgram.Install);"
            );
        text.AppendLine("            int[] initialization = __CompiledProgram.Install(engine);");
        text.AppendLine("            global::DotProlog.Runtime.RunResult result = engine.RunInitializers(initialization);");
        text.AppendLine("            global::System.Console.Out.Flush();");
        text.AppendLine();
        text.AppendLine("            return result switch");
        text.AppendLine("            {");
        text.AppendLine("                global::DotProlog.Runtime.RunResult.Halted => engine.Machine.ExitCode,");
        text.AppendLine("                global::DotProlog.Runtime.RunResult.Failure => 1,");
        text.AppendLine("                _ => 0,");
        text.AppendLine("            };");
        text.AppendLine("        }");
        text.AppendLine("        catch (global::DotProlog.Runtime.PrologException error)");
        text.AppendLine("        {");
        text.AppendLine("            global::System.Console.Out.Flush();");
        text.AppendLine("            global::System.Console.Error.WriteLine($\"error: {error.Message}\");");
        text.AppendLine("            return 70;");
        text.AppendLine("        }");
        text.AppendLine("    }");
        text.AppendLine();
        text.Append(compiledProgram);
        text.AppendLine("}");

        return text.ToString();
    }
}
