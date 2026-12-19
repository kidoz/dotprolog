using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Performs non-executing source analysis over parsed Prolog clauses.</summary>
/// <remarks>
/// The linter consumes syntax terms rather than consulting them, so directives are inspected but
/// never run. Variable scope is one clause, including a directive or grammar rule. Double-quoted
/// text is judged under the <c>double_quotes</c> value in force where it appears: the initial value
/// the caller supplies, moved by <c>:- set_prolog_flag(double_quotes, Value).</c> directives in the
/// file.
/// </remarks>
public static class PrologLinter
{
    /// <summary>Analyzes <paramref name="clauses"/> and returns warnings in source order.</summary>
    /// <param name="clauses">Parsed clauses and directives in source order.</param>
    /// <param name="fileName">Source file used in diagnostics, when known.</param>
    /// <param name="initialDoubleQuotes">
    /// The <c>double_quotes</c> value the file starts under; the default mode's <c>chars</c> when omitted.
    /// </param>
    public static IReadOnlyList<Diagnostic> Analyze(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName = null,
        DoubleQuotesMode initialDoubleQuotes = DoubleQuotesMode.Chars
    )
    {
        return AnalyzeCore(clauses, fileName, initialDoubleQuotes, clauseReadings: null);
    }

    private static IReadOnlyList<Diagnostic> AnalyzeCore(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        DoubleQuotesMode initialDoubleQuotes,
        IReadOnlyList<DoubleQuotesMode>? clauseReadings,
        PrologLintProgramModel? model = null
    )
    {
        ArgumentNullException.ThrowIfNull(clauses);

        model ??= PrologLintProgramModel.Build([
            new PrologLintSource(fileName ?? string.Empty, string.Empty, clauses, initialDoubleQuotes, true),
        ]);
        List<Diagnostic> diagnostics = [];
        foreach (var clause in clauses)
        {
            AnalyzeClause(clause, fileName, diagnostics);
        }

        DoubleQuotesLinter.Analyze(clauses, initialDoubleQuotes, fileName, diagnostics, clauseReadings);
        PrologLiteralLinter.Analyze(clauses, fileName, model, diagnostics);
        PrologAllSolutionsLinter.Analyze(clauses, fileName, model, diagnostics);
        PrologStructureLinter.Analyze(clauses, fileName, diagnostics);
        PrologMetaPredicateDeclarationLinter.Analyze(clauses, fileName, diagnostics);
        PrologSemanticSingletonLinter.Analyze(clauses, fileName, diagnostics);

        return [.. diagnostics.OrderBy(diagnostic => diagnostic.Span.Start).ThenBy(diagnostic => diagnostic.Id)];
    }

    /// <summary>
    /// Analyzes parsed clauses together with their original source, applying semantic rules and the
    /// source-text rules selected by <paramref name="options"/>.
    /// </summary>
    /// <param name="source">The exact source from which <paramref name="clauses"/> were read.</param>
    /// <param name="clauses">Parsed clauses and directives in source order.</param>
    /// <param name="fileName">Source file used in diagnostics, when known.</param>
    /// <param name="options">Layout policy and opt-in semantic rules; defaults are used when omitted.</param>
    /// <param name="initialDoubleQuotes">
    /// The <c>double_quotes</c> value the file starts under; the default mode's <c>chars</c> when omitted.
    /// </param>
    /// <param name="codePoints">
    /// Whether a character is a Unicode code point, as in the default mode, or a UTF-16 code unit, as
    /// in strict ISO mode; the layout rules count characters that way.
    /// </param>
    public static IReadOnlyList<Diagnostic> AnalyzeSource(
        string source,
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName = null,
        PrologLintOptions? options = null,
        DoubleQuotesMode initialDoubleQuotes = DoubleQuotesMode.Chars,
        bool codePoints = true
    )
    {
        return AnalyzeSourceCore(source, clauses, fileName, options, initialDoubleQuotes, codePoints, clauseReadings: null);
    }

    private static IReadOnlyList<Diagnostic> AnalyzeSourceCore(
        string source,
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        PrologLintOptions? options,
        DoubleQuotesMode initialDoubleQuotes,
        bool codePoints,
        IReadOnlyList<DoubleQuotesMode>? clauseReadings,
        PrologLintProgramModel? model = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(clauses);

        model ??= PrologLintProgramModel.Build(
            [new PrologLintSource(fileName ?? string.Empty, source, clauses, initialDoubleQuotes, codePoints)],
            options?.DefaultLanguageMode
        );
        List<Diagnostic> diagnostics = [.. AnalyzeCore(clauses, fileName, initialDoubleQuotes, clauseReadings, model)];
        PrologNonSteadfastLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologNonTailRecursionLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologMultifileCutLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologRepeatLoopLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologFinalCutLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologCatchAllLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologMissingElseLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologNamingLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologExcessiveArityLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologExcessiveSubgoalCountLinter.Analyze(clauses, fileName, options, diagnostics);
        PrologBuiltinShadowLinter.Analyze(clauses, fileName, options, diagnostics);
        if (options?.Enables(LintDiagnosticIds.NumericGoal) == true)
        {
            PrologNumericGoalLinter.Analyze(model, diagnostics, options.DefaultLanguageMode, anonymous: fileName is null);
        }

        PrologLayoutLinter.Analyze(source, clauses, options ?? PrologLintOptions.SemanticOnly, fileName, diagnostics, codePoints);

        return [.. diagnostics.OrderBy(diagnostic => diagnostic.Span.Start).ThenBy(diagnostic => diagnostic.Id)];
    }

    /// <summary>Analyzes explicitly supplied files as one program without consulting them.</summary>
    /// <param name="sources">Physical source units to analyze together.</param>
    /// <param name="options">Optional source-layout policy and opt-in semantic rules.</param>
    public static IReadOnlyList<Diagnostic> AnalyzeProgram(
        IReadOnlyList<PrologLintSource> sources,
        PrologLintOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        PrologLintSource[] distinct =
        [
            .. sources.GroupBy(source => source.FileName, PathComparer).Select(group => group.First()),
        ];
        var model = PrologLintProgramModel.Build(distinct, options?.DefaultLanguageMode);
        if (options?.ForeignPredicates.Count > 0)
            model.ForeignPredicates = options.ForeignPredicates.ToHashSet();
        var localOptions = options is null ? null : options with { EnabledRules = [] };
        List<Diagnostic> diagnostics = [];
        foreach (var source in distinct)
        {
            foreach (
                var clauses in source
                    .Clauses.Select((clause, index) => (clause, index))
                    .GroupBy(item => source.FileForClause(item.index))
            )
            {
                var items = clauses.ToArray();
                IReadOnlyList<DoubleQuotesMode>? clauseReadings = source.ClauseDoubleQuotes is { } capturedReadings
                    ? items.Select(item => capturedReadings[item.index]).ToArray()
                    : null;
                var local =
                    clauses.Key == source.FileName
                        ? AnalyzeSourceCore(
                            source.Source,
                            [.. items.Select(item => item.clause)],
                            clauses.Key,
                            localOptions,
                            source.InitialDoubleQuotes,
                            source.CodePoints,
                            clauseReadings,
                            model
                        )
                        : AnalyzeCore(
                            [.. items.Select(item => item.clause)],
                            clauses.Key,
                            source.InitialDoubleQuotes,
                            clauseReadings,
                            model
                        );
                diagnostics.AddRange(
                    local.Where(diagnostic =>
                        diagnostic.Id
                            is not (
                                LintDiagnosticIds.PossibleBuiltinArityMismatch
                                or LintDiagnosticIds.DeclaredButUndefined
                                or LintDiagnosticIds.InconsistentMetaPredicate
                            )
                    )
                );
            }
        }

        PrologNonSteadfastLinter.Analyze(model, options, diagnostics);
        PrologNonTailRecursionLinter.Analyze(model, options, diagnostics);
        PrologMultifileCutLinter.Analyze(model, options, diagnostics);
        PrologRepeatLoopLinter.Analyze(model, options, diagnostics);
        PrologFinalCutLinter.Analyze(model, options, diagnostics);
        PrologCatchAllLinter.Analyze(model, options, diagnostics);
        PrologMissingElseLinter.Analyze(model, options, diagnostics);
        PrologNamingLinter.Analyze(model, options, diagnostics);
        PrologExcessiveArityLinter.Analyze(model, options, diagnostics);
        PrologExcessiveSubgoalCountLinter.Analyze(model, options, diagnostics);
        PrologLocalImportShadowLinter.Analyze(model, options, diagnostics);
        PrologBuiltinShadowLinter.Analyze(model, options, diagnostics);
        if (options?.Enables(LintDiagnosticIds.NumericGoal) == true)
        {
            PrologNumericGoalLinter.Analyze(model, diagnostics, options.DefaultLanguageMode);
        }

        PrologMetaPredicateDeclarationLinter.Analyze(model, diagnostics);
        PrologConflictingImportLinter.Analyze(model, diagnostics);
        PrologMissingExportLinter.Analyze(model, diagnostics);
        PrologCallGraphLinter.Analyze(model, diagnostics);
        PrologReachabilityLinter.Analyze(model, diagnostics);
        PrologUnusedImportLinter.Analyze(model, diagnostics);
        return
        [
            .. diagnostics
                .OrderBy(diagnostic => diagnostic.FileName, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Span.Start)
                .ThenBy(diagnostic => diagnostic.Id),
        ];
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static void AnalyzeClause(SyntaxTerm clause, string? fileName, List<Diagnostic> diagnostics)
    {
        var occurrences = VariableOccurrences(clause);
        Dictionary<string, List<VariableTerm>> byName = new(StringComparer.Ordinal);

        foreach (var variable in occurrences)
        {
            if (variable.IsAnonymous)
            {
                continue;
            }

            if (!byName.TryGetValue(variable.Name, out var namedOccurrences))
            {
                namedOccurrences = [];
                byName.Add(variable.Name, namedOccurrences);
            }

            namedOccurrences.Add(variable);
        }

        List<Diagnostic> clauseDiagnostics = [];
        foreach ((var name, var namedOccurrences) in byName)
        {
            if (name.StartsWith('_'))
            {
                if (namedOccurrences.Count > 1)
                {
                    clauseDiagnostics.Add(
                        Warning(
                            LintDiagnosticIds.RepeatedSingletonMarker,
                            $"Variable '{name}' is marked as singleton but appears more than once in this clause.",
                            namedOccurrences[1].Span,
                            fileName
                        )
                    );
                }

                continue;
            }

            if (namedOccurrences.Count == 1)
            {
                clauseDiagnostics.Add(
                    Warning(
                        LintDiagnosticIds.SingletonVariable,
                        $"Singleton variable '{name}'; prefix it with '_' when the single occurrence is intentional.",
                        namedOccurrences[0].Span,
                        fileName
                    )
                );
            }
        }

        diagnostics.AddRange(clauseDiagnostics.OrderBy(diagnostic => diagnostic.Span.Start));
    }

    private static List<VariableTerm> VariableOccurrences(SyntaxTerm clause)
    {
        List<VariableTerm> occurrences = [];
        Stack<SyntaxTerm> pending = new();
        pending.Push(clause);

        while (pending.TryPop(out var term))
        {
            if (term is VariableTerm variable)
            {
                occurrences.Add(variable);
                continue;
            }

            if (term is not CompoundTerm compound)
            {
                continue;
            }

            for (var index = compound.Arguments.Count - 1; index >= 0; index--)
            {
                pending.Push(compound.Arguments[index]);
            }
        }

        return occurrences;
    }

    private static Diagnostic Warning(string id, string message, SourceSpan span, string? fileName) =>
        new(id, DiagnosticSeverity.Warning, message, span, fileName);
}
