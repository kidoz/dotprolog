using System.Text;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reads Prolog source and expands includes without consulting source or executing directives.</summary>
/// <remarks>
/// <para>
/// These tools read source they are given rather than run it, and the text of a source names the files
/// it includes. An include is therefore followed only inside the analysis root, which is the root
/// source's own directory unless the caller names a wider one, and expansion is bounded by a number
/// of expansions and a number of characters. A target outside the root or past a bound is a
/// source-resolution warning, and the rest of the source is still analyzed.
/// </para>
/// </remarks>
public static class PrologLintSourceLoader
{
    private const int MaxIncludeDepth = 64;

    /// <summary>The most include expansions one load performs.</summary>
    internal const int MaxIncludeExpansions = 1000;

    /// <summary>The most characters one load reads through includes.</summary>
    internal const int MaxIncludeCharacters = 16 * 1024 * 1024;

    /// <summary>Reads one physical source unit using the language state owned by <paramref name="program"/>.</summary>
    public static PrologLintSourceLoadResult Load(string fileName, string source, BytecodeProgram program) =>
        LoadBounded(fileName, source, program, ReadBounded, null, CancellationToken.None);

    /// <summary>Reads source and includes using a caller-owned source provider, without executing goals.</summary>
    /// <param name="fileName">Physical path of the root source.</param>
    /// <param name="source">Root source text, including unsaved changes when applicable.</param>
    /// <param name="program">Fresh language state for this source unit.</param>
    /// <param name="readSource">Reads an absolute include path. I/O failures become source-resolution diagnostics.</param>
    public static PrologLintSourceLoadResult Load(
        string fileName,
        string source,
        BytecodeProgram program,
        Func<string, string> readSource
    ) => Load(fileName, source, program, readSource, CancellationToken.None);

    /// <summary>Reads source and includes with cooperative cancellation at clause and include boundaries.</summary>
    public static PrologLintSourceLoadResult Load(
        string fileName,
        string source,
        BytecodeProgram program,
        Func<string, string> readSource,
        CancellationToken cancellationToken
    ) => LoadBounded(fileName, source, program, (path, _) => readSource(path), null, cancellationToken);

    /// <summary>
    /// Reads source and includes, reading no more of each include than the expansion budget allows and
    /// following an include only inside the analysis root.
    /// </summary>
    /// <param name="fileName">Physical path of the root source.</param>
    /// <param name="source">Root source text, including unsaved changes when applicable.</param>
    /// <param name="program">Fresh language state for this source unit.</param>
    /// <param name="readSource">
    /// Reads an absolute include path and returns at most one character more than the limit it is
    /// given, so a file larger than what is left of the budget is reported without being read whole.
    /// I/O failures become source-resolution diagnostics.
    /// </param>
    /// <param name="rootDirectory">
    /// The directory an include must stay inside. The root source's own directory when null.
    /// </param>
    /// <param name="cancellationToken">Checked at clause and include boundaries.</param>
    public static PrologLintSourceLoadResult LoadBounded(
        string fileName,
        string source,
        BytecodeProgram program,
        Func<string, int, string> readSource,
        string? rootDirectory,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(readSource);
        cancellationToken.ThrowIfCancellationRequested();

        var absolute = Path.GetFullPath(fileName);
        // The text names the files to read, so it cannot reach past the root it was found in.
        var root = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(rootDirectory ?? Path.GetDirectoryName(absolute) ?? absolute)
        );
        HashSet<string> activeIncludes = new(PathComparer);
        Dictionary<SyntaxTerm, string> owners = new(ReferenceEqualityComparer.Instance);
        Dictionary<SyntaxTerm, DoubleQuotesMode> doubleQuotes = new(ReferenceEqualityComparer.Instance);
        List<(string FileName, SyntaxTerm? Clause)> sourceOrder = [];
        var budget = new IncludeBudget();
        var parsed = ReadWithIncludes(
            source,
            absolute,
            program,
            activeIncludes,
            owners,
            doubleQuotes,
            sourceOrder,
            readSource,
            root,
            budget,
            cancellationToken
        );
        cancellationToken.ThrowIfCancellationRequested();
        string[] clauseFiles = [.. parsed.Clauses.Select(clause => owners[clause])];
        DoubleQuotesMode[] clauseReadings = [.. parsed.Clauses.Select(clause => doubleQuotes[clause])];
        var unit = new PrologLintSource(
            absolute,
            source,
            parsed.Clauses,
            program.InitialDoubleQuotes,
            program.Flags.CodePointCharacters,
            clauseFiles
        )
        {
            LoadedLanguageMode = program.LanguageMode,
            HasAnalysisGaps = parsed.Diagnostics.Count > 0,
            SourceOrder = sourceOrder,
            ClauseDoubleQuotes = clauseReadings,
        };
        return new PrologLintSourceLoadResult(unit, parsed.Diagnostics);
    }

    /// <summary>
    /// Reads at most one character more than <paramref name="limit"/>, so a caller can tell that a
    /// file is larger than its budget without holding the whole file. The encoding is detected the
    /// way <see cref="File.ReadAllText(string)"/> detects it.
    /// </summary>
    public static string ReadBounded(string path, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan
        );
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var remaining = (long)limit + 1;
        var text = new StringBuilder();
        var buffer = new char[81920];

        while (remaining > 0)
        {
            var count = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (count == 0)
            {
                break;
            }

            text.Append(buffer, 0, count);
            remaining -= count;
        }

        return text.ToString();
    }

    private static ParseResult ReadWithIncludes(
        string source,
        string fileName,
        BytecodeProgram program,
        HashSet<string> activeIncludes,
        Dictionary<SyntaxTerm, string> owners,
        Dictionary<SyntaxTerm, DoubleQuotesMode> doubleQuotes,
        List<(string FileName, SyntaxTerm? Clause)> sourceOrder,
        Func<string, int, string> readSource,
        string root,
        IncludeBudget budget,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!activeIncludes.Add(fileName))
        {
            return new ParseResult([], [ResolutionWarning($"Include cycle detected at {fileName}.", fileName, default)]);
        }

        try
        {
            if (activeIncludes.Count > MaxIncludeDepth)
            {
                return new ParseResult(
                    [],
                    [ResolutionWarning($"Include expansion exceeds the maximum depth of {MaxIncludeDepth}.", fileName, default)]
                );
            }

            sourceOrder.Add((fileName, null));
            var parsed = TermReader.ReadProgram(
                source,
                fileName,
                program.Operators,
                program.CharacterConversions,
                program.Flags,
                directive =>
                    ExpandInclude(
                        directive,
                        fileName,
                        program,
                        activeIncludes,
                        owners,
                        doubleQuotes,
                        sourceOrder,
                        readSource,
                        root,
                        budget,
                        cancellationToken
                    ),
                clauseBoundary: clause =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    doubleQuotes[clause] = program.Flags.DoubleQuotes;
                    sourceOrder.Add((fileName, clause));
                },
                readerDirectiveApplied: clause => ApplyDoubleQuotesDirective(clause, program)
            );
            foreach (var clause in parsed.Clauses)
            {
                owners.TryAdd(clause, fileName);
            }

            return parsed;
        }
        finally
        {
            activeIncludes.Remove(fileName);
        }
    }

    private static ParseResult? ExpandInclude(
        SyntaxTerm directive,
        string includingFile,
        BytecodeProgram program,
        HashSet<string> activeIncludes,
        Dictionary<SyntaxTerm, string> owners,
        Dictionary<SyntaxTerm, DoubleQuotesMode> doubleQuotes,
        List<(string FileName, SyntaxTerm? Clause)> sourceOrder,
        Func<string, int, string> readSource,
        string root,
        IncludeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (
            directive
            is not CompoundTerm
            {
                Name: ":-",
                Arity: 1,
                Arguments: [CompoundTerm { Name: "include", Arity: 1, Arguments: [AtomTerm include] }],
            }
        )
        {
            return null;
        }

        try
        {
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(includingFile) ?? string.Empty, include.Name));
            if (activeIncludes.Contains(path))
            {
                return new ParseResult(
                    [],
                    [ResolutionWarning($"Include cycle detected at {include.Name}.", includingFile, include.Span)]
                );
            }

            if (activeIncludes.Count >= MaxIncludeDepth)
            {
                return new ParseResult(
                    [],
                    [
                        ResolutionWarning(
                            $"Include expansion exceeds the maximum depth of {MaxIncludeDepth}.",
                            includingFile,
                            include.Span
                        ),
                    ]
                );
            }

            // The source text chose this path. Only a file inside the root is read, and a symbolic
            // link is not followed, because where it leads is not where it was checked. The root
            // check compares names, so this holds for every directory of the path as well: one
            // inside the root may lead out of it. A file the provider holds instead of the disk has
            // no attributes to inspect.
            if (!IsInsideRoot(root, path))
            {
                return new ParseResult(
                    [],
                    [
                        ResolutionWarning(
                            $"Cannot include {include.Name}: it is outside the analysis root {root}.",
                            includingFile,
                            include.Span
                        ),
                    ]
                );
            }

            if (LinkedComponent(root, path) is { } linked)
            {
                return new ParseResult(
                    [],
                    [
                        ResolutionWarning(
                            linked == path
                                ? $"Cannot include {include.Name}: it is a symbolic link or a junction."
                                : $"Cannot include {include.Name}: it goes through the symbolic link or junction {linked}.",
                            includingFile,
                            include.Span
                        ),
                    ]
                );
            }

            if (budget.ExpansionsLeft-- <= 0)
            {
                return new ParseResult(
                    [],
                    [
                        ResolutionWarning(
                            $"Include expansion exceeds the maximum of {MaxIncludeExpansions} expansions.",
                            includingFile,
                            include.Span
                        ),
                    ]
                );
            }

            cancellationToken.ThrowIfCancellationRequested();
            var text = readSource(path, (int)Math.Min(budget.CharactersLeft, int.MaxValue - 1L));
            if (text.Length > budget.CharactersLeft)
            {
                // Nothing is left to read: every later include is refused without touching the disk.
                budget.CharactersLeft = 0;

                return new ParseResult(
                    [],
                    [
                        ResolutionWarning(
                            $"Include expansion exceeds the maximum of {MaxIncludeCharacters} characters.",
                            includingFile,
                            include.Span
                        ),
                    ]
                );
            }

            budget.CharactersLeft -= text.Length;
            return ReadWithIncludes(
                source: text,
                fileName: path,
                program,
                activeIncludes,
                owners,
                doubleQuotes,
                sourceOrder,
                readSource,
                root,
                budget,
                cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new ParseResult(
                [],
                [ResolutionWarning($"Cannot include {include.Name}: {exception.Message}", includingFile, include.Span)]
            );
        }
    }

    private static bool IsInsideRoot(string root, string path)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        return path.StartsWith(
            prefix,
            PathComparer == StringComparer.OrdinalIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
        );
    }

    /// <summary>
    /// The first part of <paramref name="path"/> below <paramref name="root"/> that is a symbolic
    /// link or a junction, or null when there is none. A junction is a symbolic link in the way the
    /// file system reports it, and it is named where it can occur, on Windows. A part that is not on the disk is not one:
    /// nothing below it is there either, and whether the file can be read is for the reader to say.
    /// </summary>
    private static string? LinkedComponent(string root, string path)
    {
        var current = root;
        foreach (
            var component in Path.GetRelativePath(root, path).Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
        )
        {
            if (component is "" or ".")
            {
                continue;
            }

            current = Path.Join(current, component);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return current;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    private static void ApplyDoubleQuotesDirective(SyntaxTerm clause, BytecodeProgram program)
    {
        if (
            DoubleQuotesLinter.TryDoubleQuotesDirective(clause, out var selected)
            && (selected != DoubleQuotesMode.String || program.InitialDoubleQuotes == DoubleQuotesMode.String)
        )
        {
            program.Flags.DoubleQuotes = selected;
        }
    }

    private static Diagnostic ResolutionWarning(string message, string fileName, SourceSpan span) =>
        new(LintDiagnosticIds.UnresolvedLintSource, DiagnosticSeverity.Warning, message, span, fileName);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>What one load may still read through includes.</summary>
    private sealed class IncludeBudget
    {
        internal int ExpansionsLeft { get; set; } = MaxIncludeExpansions;

        internal long CharactersLeft { get; set; } = MaxIncludeCharacters;
    }
}
