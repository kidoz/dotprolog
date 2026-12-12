using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports literal numbers in direct goal positions without predicting reachability.</summary>
internal static class PrologNumericGoalLinter
{
    internal static void Analyze(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        PrologLintOptions? options,
        List<Diagnostic> diagnostics
    )
    {
        if (options?.Enables(LintDiagnosticIds.NumericGoal) != true)
        {
            return;
        }

        foreach (var clause in clauses)
        {
            foreach (var span in NumericGoals(clause))
            {
                diagnostics.Add(Warning(span, fileName));
            }
        }
    }

    internal static void Analyze(PrologLintProgramModel model, PrologLintOptions? options, List<Diagnostic> diagnostics)
    {
        if (options?.Enables(LintDiagnosticIds.NumericGoal) != true)
        {
            return;
        }

        // A named source may also be included by another file in the same analysis.
        HashSet<(string FileName, SourceSpan Span)> reported = [];
        foreach (var clause in model.Clauses)
        {
            foreach (var span in NumericGoals(clause.Clause))
            {
                if (reported.Add((clause.Source.FileName, span)))
                {
                    diagnostics.Add(Warning(span, clause.Source.FileName));
                }
            }
        }
    }

    private static Diagnostic Warning(SourceSpan span, string? fileName) =>
        new(
            LintDiagnosticIds.NumericGoal,
            DiagnosticSeverity.Warning,
            "A numeric goal raises a callable type error if reached.",
            span,
            fileName
        );

    private static IEnumerable<SourceSpan> NumericGoals(SyntaxTerm clause)
    {
        if (
            clause is not CompoundTerm { Name: ":-" or "-->", Arity: 2 } rule
            || !LintSyntax.TryPredicate(LintSyntax.ClauseHead(rule), rule.Name == "-->", out _)
        )
        {
            yield break;
        }

        // Bodies yields only braced ordinary goals for a grammar rule. Keep meta-call arguments opaque.
        Stack<SyntaxTerm> pending = new();
        foreach (var body in LintGoalWalker.Bodies(rule))
        {
            pending.Push(body);
            while (pending.TryPop(out var goal))
            {
                switch (goal)
                {
                    case CompoundTerm { Name: "," or ";" or "->" or "*->", Arity: 2 } control:
                        pending.Push(control.Arguments[1]);
                        pending.Push(control.Arguments[0]);
                        break;
                    case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                        pending.Push(negation.Arguments[0]);
                        break;
                    case IntegerTerm or BigIntegerTerm or FloatTerm or RationalTerm:
                        yield return goal.Span;
                        break;
                }
            }
        }
    }
}
