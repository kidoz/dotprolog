using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Finds variables whose occurrences in alternative branches communicate no bindings.</summary>
internal static class PrologSemanticSingletonLinter
{
    internal static void Analyze(IReadOnlyList<SyntaxTerm> clauses, string? fileName, List<Diagnostic> diagnostics)
    {
        foreach (var clause in clauses)
        {
            var clauseCounts = Counts(clause);
            HashSet<string> reported = new(StringComparer.Ordinal);
            foreach (var body in LintGoalWalker.Bodies(clause))
            {
                Stack<SyntaxTerm> pending = new();
                pending.Push(body);
                while (pending.TryPop(out var current))
                {
                    if (current is not CompoundTerm compound)
                    {
                        continue;
                    }

                    if (compound.Arity == 2 && compound.Name is ";" or "|")
                    {
                        var alternatives = Alternatives(compound);
                        CheckAlternatives(alternatives, clauseCounts, reported, fileName, diagnostics);

                        // Descend into each flattened branch rather than the inner ';' nodes, so a
                        // long chain of alternatives is walked once instead of once per tail.
                        for (var index = alternatives.Count - 1; index >= 0; index--)
                        {
                            pending.Push(alternatives[index]);
                        }

                        continue;
                    }

                    for (var index = compound.Arguments.Count - 1; index >= 0; index--)
                    {
                        pending.Push(compound.Arguments[index]);
                    }
                }
            }
        }
    }

    private static void CheckAlternatives(
        List<SyntaxTerm> alternatives,
        Dictionary<string, int> clauseCounts,
        HashSet<string> reported,
        string? fileName,
        List<Diagnostic> diagnostics
    )
    {
        if (alternatives.Count < 2 || clauseCounts.Count == 0)
        {
            return;
        }

        // A variable that appears once in every branch must appear once in the first branch, and
        // its total clause count must equal the branch count. Filtering here avoids counting every
        // branch of a long ladder when nothing in the first branch qualifies.
        var firstCounts = Counts(alternatives[0]);
        List<string> candidates = [];
        foreach ((var name, var count) in firstCounts)
        {
            if (
                count == 1
                && !name.StartsWith('_')
                && !reported.Contains(name)
                && clauseCounts.GetValueOrDefault(name) == alternatives.Count
                && !IntroducedInConditionalCondition(alternatives[0], name)
            )
            {
                candidates.Add(name);
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        for (var index = 1; index < alternatives.Count; index++)
        {
            var branchCounts = Counts(alternatives[index]);
            candidates.RemoveAll(name => branchCounts.GetValueOrDefault(name) != 1);
            if (candidates.Count == 0)
            {
                return;
            }
        }

        foreach (var name in candidates)
        {
            var occurrence = LintSyntax.Variables(alternatives[0]).First(variable => variable.Name == name);
            diagnostics.Add(
                Warning(
                    LintDiagnosticIds.SemanticSingletonVariable,
                    $"Variable '{name}' occurs once in each alternative and nowhere else, so it communicates no binding between branches; use '_' or rename separate variables.",
                    occurrence.Span,
                    fileName
                )
            );
            reported.Add(name);
        }
    }

    private static bool IntroducedInConditionalCondition(SyntaxTerm firstAlternative, string name) =>
        firstAlternative is CompoundTerm { Name: "->" or "*->", Arity: 2 } conditional
        && LintSyntax.Variables(conditional.Arguments[0]).Any(variable => variable.Name == name);

    private static List<SyntaxTerm> Alternatives(SyntaxTerm term)
    {
        List<SyntaxTerm> result = [];
        Stack<SyntaxTerm> pending = new();
        pending.Push(term);
        while (pending.TryPop(out var current))
        {
            if (current is CompoundTerm { Name: ";" or "|", Arity: 2 } disjunction)
            {
                pending.Push(disjunction.Arguments[1]);
                pending.Push(disjunction.Arguments[0]);
            }
            else
            {
                result.Add(current);
            }
        }

        return result;
    }

    private static Dictionary<string, int> Counts(SyntaxTerm term)
    {
        Dictionary<string, int> result = new(StringComparer.Ordinal);
        foreach (var variable in LintSyntax.Variables(term))
        {
            if (!variable.IsAnonymous)
            {
                result[variable.Name] = result.GetValueOrDefault(variable.Name) + 1;
            }
        }

        return result;
    }

    private static Diagnostic Warning(string id, string message, SourceSpan span, string? fileName) =>
        new(id, DiagnosticSeverity.Warning, message, span, fileName);
}
