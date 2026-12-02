using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports opt-in direct repeat goals without a cut in the clause's own cut scope.</summary>
internal static class PrologRepeatLoopLinter
{
    internal static void Analyze(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        PrologLintOptions? options,
        List<Diagnostic> diagnostics
    )
    {
        if (options?.Enables(LintDiagnosticIds.PossibleRepeatWithoutCut) != true)
        {
            return;
        }

        foreach (var clause in clauses)
        {
            AnalyzeClause(clause, fileName, diagnostics);
        }
    }

    internal static void Analyze(PrologLintProgramModel model, PrologLintOptions? options, List<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(diagnostics);

        if (options?.Enables(LintDiagnosticIds.PossibleRepeatWithoutCut) != true)
        {
            return;
        }

        foreach (var clause in model.Clauses)
        {
            AnalyzeClause(clause.Clause, clause.Source.FileName, diagnostics);
        }
    }

    private static void AnalyzeClause(SyntaxTerm clause, string? fileName, List<Diagnostic> diagnostics)
    {
        var grammar = clause is CompoundTerm { Name: "-->", Arity: 2 };
        if (
            clause is not CompoundTerm { Name: ":-" or "-->", Arity: 2 } rule
            || !LintSyntax.TryPredicate(LintSyntax.ClauseHead(rule), grammar, out var indicator)
            || LintCutScope.FirstClauseCut(rule.Arguments[1], grammar) is not null
            || FirstRepeat(rule.Arguments[1], grammar) is not { } repeat
        )
        {
            return;
        }

        diagnostics.Add(
            new Diagnostic(
                LintDiagnosticIds.PossibleRepeatWithoutCut,
                DiagnosticSeverity.Warning,
                $"Direct repeat/0 in {(grammar ? "nonterminal" : "predicate")} {LintSyntax.Display(indicator, grammar)} has no cut in the clause's own cut scope; review backtracking and loop-exit behavior.",
                repeat,
                fileName
            )
        );
    }

    private static SourceSpan? FirstRepeat(SyntaxTerm root, bool initialGrammar)
    {
        Stack<(SyntaxTerm Body, bool Grammar)> pending = new();
        pending.Push((root, initialGrammar));

        while (pending.TryPop(out var work))
        {
            var body = work.Body;
            var grammar = work.Grammar;

            switch (body)
            {
                case AtomTerm { Name: "repeat" } repeat:
                    return repeat.Span;
                case CompoundTerm { Name: "{}", Arity: 1 } ordinary when grammar:
                    pending.Push((ordinary.Arguments[0], false));
                    break;
                case CompoundTerm { Name: ",", Arity: 2 } conjunction:
                    pending.Push((conjunction.Arguments[1], grammar));
                    pending.Push((conjunction.Arguments[0], grammar));
                    break;
                case CompoundTerm { Name: ";", Arity: 2 } disjunction:
                    pending.Push((disjunction.Arguments[1], grammar));
                    if (disjunction.Arguments[0] is CompoundTerm { Name: "->" or "*->", Arity: 2 } ifConditional)
                    {
                        pending.Push((ifConditional.Arguments[1], grammar));
                        pending.Push((ifConditional.Arguments[0], grammar));
                    }
                    else
                    {
                        pending.Push((disjunction.Arguments[0], grammar));
                    }

                    break;
                case CompoundTerm { Name: "->" or "*->", Arity: 2 } conditional:
                    pending.Push((conditional.Arguments[1], grammar));
                    pending.Push((conditional.Arguments[0], grammar));
                    break;
            }
        }

        return null;
    }
}
