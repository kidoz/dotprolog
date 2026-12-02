using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports opt-in direct catch goals with variable catchers.</summary>
internal static class PrologCatchAllLinter
{
    internal static void Analyze(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        PrologLintOptions? options,
        List<Diagnostic> diagnostics
    )
    {
        if (options?.Enables(LintDiagnosticIds.PossibleCatchAll) != true)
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

        if (options?.Enables(LintDiagnosticIds.PossibleCatchAll) != true)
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
        )
        {
            return;
        }

        AnalyzeGoals(rule.Arguments[1], indicator, grammar, fileName, diagnostics);
    }

    private static void AnalyzeGoals(
        SyntaxTerm root,
        PredicateIndicator indicator,
        bool initialGrammar,
        string? fileName,
        List<Diagnostic> diagnostics
    )
    {
        Stack<(SyntaxTerm Goal, bool Grammar)> pending = new();
        pending.Push((root, initialGrammar));

        while (pending.TryPop(out var work))
        {
            var goal = work.Goal;
            var grammar = work.Grammar;

            switch (goal)
            {
                case CompoundTerm { Name: "catch", Arity: 3 } catchGoal:
                    if (catchGoal.Arguments[1] is VariableTerm catcher)
                    {
                        diagnostics.Add(
                            new Diagnostic(
                                LintDiagnosticIds.PossibleCatchAll,
                                DiagnosticSeverity.Warning,
                                $"Variable catcher in {(grammar ? "nonterminal" : "predicate")} {LintSyntax.Display(indicator, grammar)} may match every thrown term; review whether broad recovery is intentional.",
                                catcher.Span,
                                fileName
                            )
                        );
                    }

                    pending.Push((catchGoal.Arguments[2], grammar));
                    pending.Push((catchGoal.Arguments[0], grammar));
                    break;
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
    }
}
