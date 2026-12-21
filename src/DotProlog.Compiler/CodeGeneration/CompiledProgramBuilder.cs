using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

internal static class CompiledProgramBuilder
{
    internal static CompiledProgramModel? Compile(
        IReadOnlyList<(string Name, string Text)> sources,
        IReadOnlyList<(string Name, int Arity)> hostBuiltins,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        out IReadOnlyList<Diagnostic> diagnostics,
        bool indexFirstArgument = false,
        IReadOnlyDictionary<string, string>? libraryFiles = null,
        List<string>? sourcesRead = null,
        bool allowReservedSourceNames = false,
        bool debug = false
    )
    {
        using var engine = new PrologEngine(languageMode, flagOverrides)
        {
            Output = TextWriter.Null,
            Error = TextWriter.Null,
            Input = TextReader.Null,
        };

        if (libraryFiles is not null)
            engine.LibraryFiles = libraryFiles;

        // Backends preserve indexes; reference benchmark paths can request clause chains.
        engine.Program.EmitFirstArgumentIndexing = indexFirstArgument;
        // Portable model extraction walks a linear, pinned instruction stream.
        engine.Program.ReuseDynamicCode = false;

        foreach ((var name, var arity) in hostBuiltins)
        {
            engine.Program.Builtins.Register(name, arity, static _ => false);
        }

        if (debug)
            _ = new SourceDebugger(engine, static (_, _) => { }, static (_, _) => { }) { Compiling = true };
        var sourceMap = engine.SourceMap ??= new CompilationSourceMap();
        var codeStart = engine.Program.CodeLength;
        List<Diagnostic> allDiagnostics = [];
        List<int> initialization = [];
        List<int> mainInitialization = [];
        List<RawPreparationStep> preparation = [];

        foreach ((var name, var source) in IncludedLast(sources, languageMode, flagOverrides, hostBuiltins, libraryFiles))
        {
            var loaded = engine.CompileForGeneratedCode(
                source,
                name,
                address => preparation.Add(new RawPreparationStep(address, SnapshotPredicates(engine.Program, codeStart))),
                initialization,
                mainInitialization,
                allowReservedSourceNames
            );
            allDiagnostics.AddRange(loaded.Diagnostics);
        }

        initialization.AddRange(mainInitialization);
        diagnostics = allDiagnostics;
        if (allDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        sourcesRead?.AddRange(ReadBeyondSources(engine, sources));

        return CompiledProgramModel.Create(engine.Program, codeStart, initialization, preparation, sourceMap);
    }

    /// <summary>
    /// The files that compiling <paramref name="sources"/> reads besides the sources themselves:
    /// the targets of <c>include/1</c>, <c>ensure_loaded/1</c> and <c>use_module/1,2</c>, and the
    /// files behind the library aliases in <paramref name="libraryFiles"/>.
    /// </summary>
    /// <remarks>
    /// The sources are loaded into an engine of their own to find out. A project's source glob does
    /// not contain these files, so without them a build would not notice that one of them changed.
    /// </remarks>
    internal static IReadOnlyList<string> FilesRead(
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyDictionary<string, string>? libraryFiles,
        Action<BytecodeProgram>? inspect = null
    )
    {
        using var engine = LoadSources(sources, languageMode, flagOverrides, [], libraryFiles);
        inspect?.Invoke(engine.Program);
        return ReadBeyondSources(engine, sources);
    }

    /// <summary>
    /// Orders the sources so that a file another source includes comes after the sources that
    /// include it. Such a file is part of the including source's text; compiled first, it would be
    /// defined once on its own and once again where it is included. Last, the include brings it in
    /// and its own compilation is skipped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Which files those are is learned by loading the sources once into an engine of their own.
    /// That load resolves an include exactly as the real one does: by the name given and by that
    /// name with <c>.pl</c>, from any directory, and under either letter case on a volume that
    /// does not tell them apart. Reading the names from the source text alone resolves less.
    /// </para>
    /// <para>
    /// The extra load costs what the real one does, and is made only when there is a second source
    /// that could be included.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<(string Name, string Text)> IncludedLast(
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyList<(string Name, int Arity)> hostBuiltins,
        IReadOnlyDictionary<string, string>? libraryFiles
    )
    {
        if (sources.Count < 2)
        {
            return sources;
        }

        using var probe = LoadSources(sources, languageMode, flagOverrides, hostBuiltins, libraryFiles);
        HashSet<string> included = [.. probe.IncludedSources];
        if (included.Count == 0)
        {
            return sources;
        }

        bool IncludesAnother((string Name, string Text) source) =>
            included.Contains(SourcePath.Canonical(Path.GetFullPath(source.Name)));

        return [.. sources.Where(source => !IncludesAnother(source)), .. sources.Where(IncludesAnother)];
    }

    /// <summary>
    /// Loads the sources in the order given into an engine of their own, without building the
    /// program model. A load that throws ends it: the real one reports what is wrong.
    /// </summary>
    private static PrologEngine LoadSources(
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyList<(string Name, int Arity)> hostBuiltins,
        IReadOnlyDictionary<string, string>? libraryFiles
    )
    {
        var engine = new PrologEngine(languageMode, flagOverrides)
        {
            Output = TextWriter.Null,
            Error = TextWriter.Null,
            Input = TextReader.Null,
        };

        if (libraryFiles is not null)
            engine.LibraryFiles = libraryFiles;

        foreach ((var name, var arity) in hostBuiltins)
        {
            engine.Program.Builtins.Register(name, arity, static _ => false);
        }

        foreach ((var name, var source) in sources)
        {
            try
            {
                engine.CompileForGeneratedCode(source, name, static _ => { }, [], []);
            }
            catch (Exception exception)
                when (exception
                        is PrologException
                            or IOException
                            or UnauthorizedAccessException
                            or ArgumentException
                            or NotSupportedException
                            or InvalidOperationException
                )
            {
                break;
            }
        }

        return engine;
    }

    private static IReadOnlyList<string> ReadBeyondSources(PrologEngine engine, IReadOnlyList<(string Name, string Text)> sources)
    {
        // The sources and what was read are compared as the files they are, not as their paths are spelled.
        HashSet<string> roots = [.. sources.Select(source => SourcePath.Canonical(Path.GetFullPath(source.Name)))];
        return [.. engine.SourcesRead.Where(path => !roots.Contains(SourcePath.Canonical(path)))];
    }

    private static List<(int Functor, int Entry)> SnapshotPredicates(BytecodeProgram program, int codeStart)
    {
        List<(int Functor, int Entry)> predicates = [];
        for (var functor = 0; functor < program.Symbols.FunctorCount; functor++)
        {
            var entry = program.EntryPointOf(functor);
            if (program.IsUserPredicate(functor) && !program.IsDynamic(functor) && entry >= codeStart)
            {
                predicates.Add((functor, entry));
            }
        }

        return predicates;
    }
}
