using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports literal numbers used as goals or closures without predicting reachability.</summary>
internal static class PrologNumericGoalLinter
{
    internal static void Analyze(PrologLintProgramModel model, List<Diagnostic> diagnostics, bool anonymous = false)
    {
        // A named source may also be included by another file in the same analysis.
        HashSet<(string FileName, SourceSpan Span)> reported = [];
        foreach (var clause in model.Clauses)
        {
            if (clause.Clause is not CompoundTerm { Name: ":-" or "-->", Arity: 2 } rule)
            {
                continue;
            }

            foreach (var span in NumericGoals(rule.Arguments[1], clause.Grammar, model, clause.Module))
            {
                if (reported.Add((clause.Source.FileName, span)))
                {
                    diagnostics.Add(Warning(span, anonymous ? null : clause.Source.FileName));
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

    private static IEnumerable<SourceSpan> NumericGoals(
        SyntaxTerm body,
        bool grammar,
        PrologLintProgramModel model,
        string module
    )
    {
        Stack<(SyntaxTerm Goal, bool Grammar)> pending = new();
        pending.Push((body, grammar));
        while (pending.TryPop(out var item))
        {
            switch (item.Goal)
            {
                case CompoundTerm { Name: "{}", Arity: 1 } braces when item.Grammar:
                    pending.Push((braces.Arguments[0], false));
                    break;
                case CompoundTerm { Arity: 2 } control
                    when control.Name is "," or ";" or "->" or "*->" || (item.Grammar && control.Name == "|"):
                    pending.Push((control.Arguments[1], item.Grammar));
                    pending.Push((control.Arguments[0], item.Grammar));
                    break;
                case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                    pending.Push((negation.Arguments[0], item.Grammar));
                    break;
                case CompoundTerm { Name: "call", Arity: >= 1 and <= 8 } call when !item.Grammar || call.Arity == 1:
                    // DCG call//1 appends two list arguments, just like ordinary call/3.
                    var predicate = new PredicateIndicator("call", item.Grammar ? 3 : call.Arity);
                    if (model.HasUnresolvedImport(module, predicate) || !model.Resolve(module, predicate).IsBuiltin)
                    {
                        break;
                    }

                    // Only call/1 runs a compound target as written. Extra arguments change its arity.
                    if (predicate.Arity == 1 || IsNumber(call.Arguments[0]))
                    {
                        pending.Push((call.Arguments[0], false));
                    }
                    break;
                case SyntaxTerm number when !item.Grammar && IsNumber(number):
                    yield return number.Span;
                    break;
            }
        }
    }

    private static bool IsNumber(SyntaxTerm term) => term is IntegerTerm or BigIntegerTerm or FloatTerm or RationalTerm;
}
