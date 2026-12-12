using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports literal numbers used as goals or closures without predicting reachability.</summary>
internal static class PrologNumericGoalLinter
{
    // The resolver handles ^/2 separately from the module table's meta-predicate templates.
    private static readonly int[] CaretGoalPositions = [ModuleTable.OrdinaryArgument, 0];

    internal static void Analyze(
        PrologLintProgramModel model,
        List<Diagnostic> diagnostics,
        PrologLanguageMode defaultMode,
        bool anonymous = false
    )
    {
        // A named source may also be included by another file in the same analysis.
        HashSet<(string FileName, SourceSpan Span)> reported = [];
        foreach (var clause in model.Clauses)
        {
            if (clause.Clause is not CompoundTerm { Name: ":-" or "-->", Arity: 2 } rule)
            {
                continue;
            }

            var mode = clause.Source.LoadedLanguageMode ?? defaultMode;
            foreach (var span in NumericGoals(rule.Arguments[1], clause, model, mode))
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

    private enum GoalContext
    {
        Ordinary,
        GrammarRule,
        PhraseBody,
    }

    private static IEnumerable<SourceSpan> NumericGoals(
        SyntaxTerm body,
        PrologLintProgramModel.ClauseContext clause,
        PrologLintProgramModel model,
        PrologLanguageMode mode
    )
    {
        Stack<(SyntaxTerm Goal, GoalContext Context)> pending = new();
        pending.Push((body, clause.Grammar ? GoalContext.GrammarRule : GoalContext.Ordinary));
        while (pending.TryPop(out var item))
        {
            var grammar = item.Context != GoalContext.Ordinary;
            switch (item.Goal)
            {
                case CompoundTerm { Name: "{}", Arity: 1 } braces when grammar:
                    pending.Push((braces.Arguments[0], GoalContext.Ordinary));
                    break;
                case CompoundTerm { Arity: 2 } control
                    when control.Name is "," or ";" or "->"
                        || (control.Name == "*->" && (!grammar || mode == PrologLanguageMode.Modern))
                        || (grammar && control.Name == "|"):
                    pending.Push((control.Arguments[1], item.Context));
                    pending.Push((control.Arguments[0], item.Context));
                    break;
                case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                    pending.Push((negation.Arguments[0], item.Context));
                    break;
                case CompoundTerm call when PredefinedGoalPositions(call, grammar, clause.Module, model, mode) is { } positions:
                    // phrase expands its first argument as a grammar body, including controls and braces.
                    if (call.Name == "phrase")
                    {
                        pending.Push((call.Arguments[0], GoalContext.PhraseBody));
                        break;
                    }

                    // Zero means a goal, a positive value gives the number of extra closure arguments,
                    // and a negative value means data (including the catcher of catch/3).
                    for (var index = call.Arity - 1; index >= 0; index--)
                    {
                        var argument = call.Arguments[index];
                        if (positions[index] == 0 || (positions[index] > 0 && IsNumber(argument)))
                        {
                            pending.Push((UnwrapGoal(call.Name, argument), GoalContext.Ordinary));
                        }
                    }
                    break;
                // Static grammar rules already reject bare numbers during translation.
                case SyntaxTerm number when item.Context != GoalContext.GrammarRule && IsNumber(number):
                    yield return number.Span;
                    break;
            }
        }
    }

    private static SyntaxTerm UnwrapGoal(string predicate, SyntaxTerm goal)
    {
        // Grouped collectors strip leading existential qualifiers. findall and aggregate_all call the goal as written.
        if (predicate is "bagof" or "setof" or "aggregate")
        {
            while (goal is CompoundTerm { Name: "^", Arity: 2 } quantified)
            {
                goal = quantified.Arguments[1];
            }
        }

        return goal;
    }

    private static int[]? PredefinedGoalPositions(
        CompoundTerm call,
        bool grammar,
        string module,
        PrologLintProgramModel model,
        PrologLanguageMode mode
    )
    {
        if (grammar)
        {
            if (call is not { Name: "call" or "phrase", Arity: 1 })
            {
                return null;
            }
        }
        else if (
            call.Name
            is not (
                "call"
                or "^"
                or "phrase"
                or "once"
                or "ignore"
                or "not"
                or "with_output_to"
                or "freeze"
                or "catch"
                or "call_cleanup"
                or "setup_call_cleanup"
                or "findall"
                or "bagof"
                or "setof"
                or "aggregate"
                or "aggregate_all"
                or "forall"
                or "call_nth"
                or "countall"
                or "maplist"
                or "foldl"
                or "include"
                or "exclude"
                or "partition"
                or "predsort"
                or "map_assoc"
            )
        )
        {
            return null;
        }

        // Resolve call//1 and phrase//1 with their two added list arguments.
        var predicate = new PredicateIndicator(call.Name, grammar ? 3 : call.Arity);
        if (mode == PrologLanguageMode.StrictIso && !IsoLanguageProfile.IsStandardPredicate(predicate.Name, predicate.Arity))
        {
            return null;
        }

        if (!model.Resolve(module, predicate).IsBuiltin || model.CouldOverridePredefinedCall(module, predicate))
        {
            return null;
        }

        return predicate is { Name: "^", Arity: 2 } ? CaretGoalPositions : model.Modules.MetaArgumentsOf(predicate);
    }

    private static bool IsNumber(SyntaxTerm term) => term is IntegerTerm or BigIntegerTerm or FloatTerm or RationalTerm;
}
