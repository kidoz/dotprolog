using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Packages;
using DotProlog.Runtime;
using DotProlog.Syntax;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Task = Microsoft.Build.Utilities.Task;

namespace DotProlog.Build.Tasks;

/// <summary>
/// Reads each <c>.dpli</c> contract, generates the typed C# facade for its module, and reports the
/// generated files so the SDK can add them to the compilation.
/// </summary>
/// <remarks>
/// Contract and reader diagnostics are reported through MSBuild's logger with their file and
/// position, so a mistake in a <c>.dpli</c> or <c>.pl</c> appears as an ordinary build error rather
/// than as a runtime surprise.
/// </remarks>
public sealed class GeneratePrologFacade : Task
{
    /// <summary>The module's Prolog sources.</summary>
    [Required]
    public ITaskItem[] Sources { get; set; } = [];

    /// <summary>The contracts declaring each module's .NET surface.</summary>
    [Required]
    public ITaskItem[] Contracts { get; set; } = [];

    /// <summary>Shared record declarations available to every contract in this project.</summary>
    public ITaskItem[] Mappings { get; set; } = [];

    /// <summary>Exact CLR signatures selected by the consuming project.</summary>
    public ITaskItem[] ClrImports { get; set; } = [];

    /// <summary>The project directory used to pair sources and contracts by relative path.</summary>
    [Required]
    public string ProjectDirectory { get; set; } = string.Empty;

    /// <summary>Directory the generated C# is written to, normally <c>obj/</c>.</summary>
    [Required]
    public string OutputPath { get; set; } = string.Empty;

    /// <summary>Namespace used when a contract does not declare one.</summary>
    public string RootNamespace { get; set; } = "Prolog.Generated";

    /// <summary>Whether to generate an entry point, set by the SDK when the project builds an application.</summary>
    public bool GenerateEntryPoint { get; set; }

    /// <summary>Whether that entry point should host the test platform rather than run the program.</summary>
    public bool GenerateTestHost { get; set; }

    /// <summary>Retain Prolog source markers in the application entry point.</summary>
    public bool DebugProlog { get; set; }

    /// <summary>The language mode generated source is built against; see <c>DotPrologLanguageMode</c>.</summary>
    public string LanguageMode { get; set; } = "modern";

    /// <summary>Initial flag overrides layered over the mode; see <c>DotPrologFlags</c>.</summary>
    public string Flags { get; set; } = string.Empty;

    /// <summary>Optional package workspace, restored explicitly before building.</summary>
    public string PackageDirectory { get; set; } = string.Empty;

    /// <summary>Files recorded by the previous successful generation.</summary>
    public ITaskItem[] PreviousGeneratedFiles { get; set; } = [];

    /// <summary>The generated C# files, to be added to <c>Compile</c>.</summary>
    [Output]
    public ITaskItem[] GeneratedFiles { get; private set; } = [];

    /// <summary>
    /// Files the sources read while compiling besides the sources themselves — the targets of
    /// <c>include/1</c>, <c>ensure_loaded/1</c> and <c>use_module/1,2</c>. They are not in the
    /// project's source glob, so the SDK records them as further inputs of generation.
    /// </summary>
    [Output]
    public ITaskItem[] AdditionalInputs { get; private set; } = [];

    /// <inheritdoc />
    public override bool Execute()
    {
        // The namespace is declared word for word in the generated C#, so it may be a namespace and nothing else.
        if (!SyntaxFacts.IsDottedIdentifierSequence(RootNamespace))
        {
            Error(
                $"RootNamespace '{RootNamespace}' is not a dot-separated sequence of C# identifiers, so generated code cannot declare it. "
                    + "Set RootNamespace in the project to a valid namespace such as MyApp. MSBuild takes it from the project name unless the project sets it, and a name such as my-app is not an identifier.",
                CodeGenDiagnosticIds.InvalidNamespace,
                FindProjectFile()
            );
            return false;
        }

        var relativeProject = Path.GetRelativePath(Path.GetFullPath(OutputPath), Path.GetFullPath(ProjectDirectory));
        if (
            !Path.IsPathRooted(relativeProject)
            && relativeProject != ".."
            && !relativeProject.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        )
        {
            Error("DotPrologGeneratedPath must not be the project directory or one of its ancestors.");
            return false;
        }
        if (Contracts.Length == 0 && !GenerateEntryPoint)
        {
            Error(
                "A Prolog library needs a PrologContract item declaring its .NET surface. "
                    + "Set OutputType to Exe to build an application instead."
            );

            return false;
        }

        if (!PrologLanguageModes.TryParse(LanguageMode, out var languageMode))
        {
            Error(
                $"DotPrologLanguageMode '{LanguageMode}' is not a known Prolog language mode. "
                    + $"Expected one of: {PrologLanguageModes.Names}."
            );

            return false;
        }

        if (!PrologFlagOverrides.TryParse(Flags, out var flagOverrides, out var flagsError))
        {
            Error($"DotPrologFlags is invalid: {flagsError}");
            return false;
        }

        if (languageMode == PrologLanguageMode.StrictIso && flagOverrides.DoubleQuotes == DoubleQuotesMode.String)
        {
            Error("DotPrologFlags is invalid: double_quotes=string is not available in strict ISO mode.");
            return false;
        }

        IReadOnlyDictionary<string, string>? libraryFiles = null;
        if (PackageDirectory.Length > 0)
        {
            try
            {
                var version = typeof(GeneratePrologFacade).Assembly.GetName().Version!;
                libraryFiles = new PackageWorkspace(PackageDirectory).GetLibraries(
                    "dotprolog",
                    $"{version.Major}.{version.Minor}.{version.Build}"
                );
            }
            catch (ArgumentException exception)
            {
                Error($"Package configuration is invalid: {exception.Message}");
                return false;
            }
            catch (Exception exception)
                when (exception
                        is InvalidDataException
                            or IOException
                            or UnauthorizedAccessException
                            or System.Text.Json.JsonException
                )
            {
                Error($"Package validation failed: {exception.Message}");
                return false;
            }
        }
        Directory.CreateDirectory(OutputPath);
        List<ITaskItem> generated = [];
        List<PrologLintSource>? analysisSources = null;

        if (!ReadFiles(Sources, "Prolog source", out var sources) || !ReadFiles(Mappings, "mapping file", out var mappingFiles))
        {
            return false;
        }

        var sharedMappings = SharedRecordMappings.Read(mappingFiles, languageMode);
        ReportDiagnostics(sharedMappings.Diagnostics, string.Empty);
        if (!sharedMappings.Success)
            return false;

        if (GenerateEntryPoint)
        {
            var entryPoint = Path.Combine(OutputPath, $"{EntryPointGenerator.TypeName}.g.cs");
            IReadOnlyList<Diagnostic> diagnostics;
            var sourceText = GenerateTestHost
                ? EntryPointGenerator.GenerateTestHost(
                    RootNamespace,
                    sources,
                    languageMode,
                    flagOverrides,
                    out diagnostics,
                    libraryFiles
                )
                : EntryPointGenerator.Generate(
                    RootNamespace,
                    sources,
                    languageMode,
                    flagOverrides,
                    out diagnostics,
                    libraryFiles,
                    DebugProlog
                );
            ReportDiagnostics(diagnostics, string.Empty);
            if (!diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            {
                WriteIfChanged(entryPoint, sourceText);
                generated.Add(new TaskItem(entryPoint));
            }
        }

        var imports = new ImportGenerator();
        foreach (var item in ClrImports)
        {
            var path = item.GetMetadata("DefiningProjectFullPath");
            var selection = new ClrSelection(
                item.ItemSpec,
                item.GetMetadata("Assembly"),
                item.GetMetadata("ReturnType"),
                item.GetMetadata("Predicate"),
                item.GetMetadata("Types"),
                path
            );
            if (
                selection.Resolve(
                    File.Exists(path) ? File.ReadAllText(path) : "",
                    sharedMappings,
                    languageMode,
                    diagnostic => ReportDiagnostics([diagnostic], path)
                ) is
                { } selected
            )
                imports.Add(selected, path);
        }
        if (Log.HasLoggedErrors)
            return false;
        Dictionary<string, string> outputOwners = new(PathComparer);
        foreach (var contractItem in Contracts)
        {
            var contractPath = contractItem.GetMetadata("FullPath");

            if (!TryFindSource(contractPath, out var sourcePath))
            {
                continue;
            }

            var result = ContractReader.Read(
                File.ReadAllText(contractPath),
                RootNamespace,
                contractPath,
                languageMode,
                sharedMappings
            );
            ReportDiagnostics(result.Diagnostics, contractPath);

            if (!result.Success)
            {
                continue;
            }

            imports.Add(result.Contract!, contractPath);
            var target = Path.Combine(OutputPath, $"{result.Contract!.ClrTypeName}Module.g.cs");
            if (outputOwners.TryGetValue(target, out var existingContract))
            {
                Error(
                    $"Contracts '{existingContract}' and '{contractPath}' both generate '{Path.GetFileName(target)}'. "
                        + "Give each contract a distinct clr_module/1 name."
                );
                continue;
            }

            outputOwners.Add(target, contractPath);
            var facade = FacadeGenerator.Generate(
                result.Contract!,
                File.ReadAllText(sourcePath),
                sourcePath,
                languageMode,
                flagOverrides,
                out var sourceDiagnostics,
                libraryFiles
            );

            ReportDiagnostics(sourceDiagnostics, sourcePath);
            if (sourceDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            {
                continue;
            }

            analysisSources ??= LoadAnalysisSources(languageMode, flagOverrides, libraryFiles);
            ReportDiagnostics(
                PrologContractLinter.Analyze(analysisSources, result.Contract!, contractPath, PrologLintOptions.SemanticOnly),
                sourcePath
            );

            WriteIfChanged(target, facade);
            generated.Add(new TaskItem(target));

            Log.LogMessage(MessageImportance.Normal, $"Generated {target} from {Path.GetFileName(contractPath)}.");
        }

        if (!Log.HasLoggedErrors)
        {
            RecordAdditionalInputs(sources, languageMode, flagOverrides, libraryFiles, imports);
            if (imports.HasImports && !Log.HasLoggedErrors)
            {
                analysisSources ??= LoadAnalysisSources(languageMode, flagOverrides, libraryFiles);
                ReportDiagnostics(PrologContractLinter.AnalyzeImports(analysisSources, imports.Imports), string.Empty);
            }
            if (imports.HasDescriptors && !Log.HasLoggedErrors)
            {
                var descriptors = Path.Combine(OutputPath, "DotPrologImports.g.cs");
                WriteIfChanged(descriptors, imports.Generate());
                generated.Add(new TaskItem(descriptors));
            }
        }

        RemoveStaleOutputs(generated);

        GeneratedFiles = [.. generated];
        return !Log.HasLoggedErrors;
    }

    private bool ReadFiles(ITaskItem[] items, string kind, out List<(string Name, string Text)> sources)
    {
        sources = [];
        foreach (var source in items)
        {
            var path = source.GetMetadata("FullPath");
            try
            {
                sources.Add((path, File.ReadAllText(path)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Error($"Could not read {kind} '{path}': {exception.Message}", file: path);
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Records which files the sources read while compiling, so that the SDK can treat a change to
    /// one of them as a reason to generate again. The list is rewritten only when it differs, so an
    /// unchanged build stays incremental.
    /// </summary>
    private void RecordAdditionalInputs(
        List<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyDictionary<string, string>? libraryFiles,
        ImportGenerator imports
    )
    {
        List<string> read = [];
        try
        {
            read.AddRange(
                imports.HasImports
                    ? imports.InspectSources(
                        sources,
                        languageMode,
                        flagOverrides,
                        libraryFiles,
                        diagnostic => ReportDiagnostics([diagnostic], string.Empty)
                    )
                    : PrologSourceDependencies.FilesRead(sources, languageMode, flagOverrides, libraryFiles)
            );
        }
        catch (Exception exception)
            when (exception
                    is DotProlog.Runtime.PrologException
                        or IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or InvalidOperationException
            )
        {
            if (imports.HasImports)
            {
                Error($"Could not check CLR import conflicts: {exception.Message}");
                return;
            }
            Log.LogWarning(
                BuildLogText.SingleLine(
                    $"Could not determine which files the Prolog sources read: {exception.Message} "
                        + "A change to a file included or loaded by them may not regenerate the program."
                )
            );
            return;
        }

        read.Sort(StringComparer.Ordinal);
        WriteIfChanged(
            Path.Combine(OutputPath, ".reads"),
            read.Count == 0 ? string.Empty : string.Join(Environment.NewLine, read)
        );
        AdditionalInputs = [.. read.Select(file => new TaskItem(file))];
    }

    private List<PrologLintSource> LoadAnalysisSources(
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyDictionary<string, string>? libraryFiles
    )
    {
        List<PrologLintSource> sources = [];
        HashSet<string> paths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var source in Sources)
        {
            Add(source.GetMetadata("FullPath"));
        }

        if (libraryFiles is not null)
        {
            foreach (var path in libraryFiles.Values)
            {
                Add(path);
            }
        }

        return sources;

        void Add(string path)
        {
            var fullPath = Path.GetFullPath(path);
            if (!paths.Add(fullPath))
            {
                return;
            }

            // The project's directory is what the build was given; an include is followed inside it.
            var loaded = PrologLintSourceLoader.LoadBounded(
                fullPath,
                File.ReadAllText(fullPath),
                new BytecodeProgram(languageMode, flagOverrides),
                PrologLintSourceLoader.ReadBounded,
                ProjectDirectory,
                CancellationToken.None
            );
            sources.Add(loaded.Source);
        }
    }

    /// <summary>
    /// Deletes generated files a previous build wrote but this one did not, so a renamed or removed
    /// contract cannot leave its old facade behind to be compiled. Only manifest-owned files in
    /// the output directory may be deleted; other generators can share the directory.
    /// </summary>
    private void RemoveStaleOutputs(List<ITaskItem> generated)
    {
        HashSet<string> expected = new(PathComparer);
        foreach (var item in generated)
        {
            expected.Add(Path.GetFullPath(item.ItemSpec));
        }

        foreach (var file in PreviousGeneratedFiles)
        {
            var path = Path.GetFullPath(file.ItemSpec);
            if (
                !PathComparer.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(OutputPath)))
                || !path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            )
            {
                Error($"Generated output manifest contains an invalid path: {path}.");
                continue;
            }
            if (expected.Contains(path))
            {
                continue;
            }

            File.Delete(path);
            Log.LogMessage(MessageImportance.Normal, $"Deleted stale generated file {path}.");
        }
    }

    private bool TryFindSource(string contractPath, out string path)
    {
        var relativeContract = Path.GetRelativePath(ProjectDirectory, contractPath);
        var expectedSource = Path.ChangeExtension(relativeContract, ".pl");
        path = string.Empty;

        foreach (var source in Sources)
        {
            var candidate = source.GetMetadata("FullPath");
            var relativeSource = Path.GetRelativePath(ProjectDirectory, candidate);
            if (!PathComparer.Equals(relativeSource, expectedSource))
            {
                continue;
            }

            if (path.Length == 0)
            {
                path = candidate;
                continue;
            }

            Error(
                $"Multiple PrologCompile items match '{expectedSource}'. Remove duplicate items so each contract has one source.",
                CodeGenDiagnosticIds.MissingModuleDeclaration,
                contractPath
            );
            path = string.Empty;
            return false;
        }

        if (path.Length > 0)
        {
            return true;
        }

        Error(
            $"No PrologCompile item at '{expectedSource}' matches this contract. "
                + "A source and contract with the same basename must have the same relative path.",
            CodeGenDiagnosticIds.MissingModuleDeclaration,
            contractPath
        );
        return false;
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// The project being built, so an error in one of its properties can point at it. MSBuild gives
    /// the task only the project directory, which normally holds exactly one project file.
    /// </summary>
    private string? FindProjectFile()
    {
        string[] projects = [.. Directory.EnumerateFiles(ProjectDirectory, "*.*proj")];
        string[] prolog = [.. projects.Where(path => path.EndsWith(".dplproj", StringComparison.OrdinalIgnoreCase))];
        return prolog.Length == 1 ? prolog[0]
            : projects.Length == 1 ? projects[0]
            : null;
    }

    /// <summary>
    /// Reports an error. The message is the only free text in it, so a line break there, such as
    /// one inside a name quoted from a contract, would print as a diagnostic of its own.
    /// </summary>
    private void Error(string message, string? code = null, string? file = null, int line = 0, int column = 0) =>
        Log.LogError(null, code, null, file, line, column, 0, 0, BuildLogText.SingleLine(message));

    /// <summary>Reports a warning; see <see cref="Error"/> for why the message is kept to one line.</summary>
    private void Warning(string message, string? code, string? file, int line, int column) =>
        Log.LogWarning(null, code, null, file, line, column, 0, 0, BuildLogText.SingleLine(message));

    private void ReportDiagnostics(IReadOnlyList<Diagnostic> diagnostics, string defaultFile)
    {
        foreach (var diagnostic in diagnostics)
        {
            var file = diagnostic.FileName ?? defaultFile;

            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                Error(diagnostic.Message, diagnostic.Id, file, diagnostic.Span.Line, diagnostic.Span.Column);
            }
            else
            {
                Warning(diagnostic.Message, diagnostic.Id, file, diagnostic.Span.Line, diagnostic.Span.Column);
            }
        }
    }

    /// <summary>Writes only when the content differs, so an unchanged build stays incremental.</summary>
    private static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path) && string.Equals(File.ReadAllText(path), content, StringComparison.Ordinal))
        {
            return;
        }

        File.WriteAllText(path, content);
    }
}
