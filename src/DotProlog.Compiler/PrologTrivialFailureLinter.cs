using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Checks ground calls against supplied clause heads without executing clause bodies.</summary>
internal static class PrologTrivialFailureLinter
{
    internal static void CheckCall(
        SyntaxTerm site,
        PredicateIndicator predicate,
        string targetModule,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics
    )
    {
        var arguments = site switch
        {
            AtomTerm => [],
            CompoundTerm compound => compound.Arguments,
            _ => [],
        };
        if (site is not (AtomTerm or CompoundTerm) || arguments.Any(argument => !IsSupportedGround(argument)))
        {
            return;
        }

        if (!model.TryStaticClauses(targetModule, predicate, out var clauses))
        {
            return;
        }

        foreach (var clause in clauses)
        {
            if (HeadMatches(arguments, LintSyntax.ClauseHead(clause.Clause)) != HeadMatch.NoMatch)
            {
                return;
            }
        }

        diagnostics.Add(
            new Diagnostic(
                LintDiagnosticIds.TrivialCallFailure,
                DiagnosticSeverity.Warning,
                $"No supplied clause head of {targetModule}:{LintSyntax.Display(predicate)} matches this ground call.",
                site.Span,
                fileName
            )
        );
    }

    private static HeadMatch HeadMatches(IReadOnlyList<SyntaxTerm> arguments, SyntaxTerm head)
    {
        if (ContainsReaderDependentText(head))
        {
            return HeadMatch.Unknown;
        }

        if (head is AtomTerm && arguments.Count == 0)
        {
            return HeadMatch.Match;
        }

        if (head is not CompoundTerm compound || compound.Arity != arguments.Count)
        {
            return HeadMatch.NoMatch;
        }

        Dictionary<string, SyntaxTerm> bindings = new(StringComparer.Ordinal);
        for (var index = 0; index < arguments.Count; index++)
        {
            if (!TermMatches(arguments[index], compound.Arguments[index], bindings))
            {
                return HeadMatch.NoMatch;
            }
        }

        return HeadMatch.Match;
    }

    private static bool TermMatches(SyntaxTerm argument, SyntaxTerm pattern, Dictionary<string, SyntaxTerm> bindings)
    {
        Stack<(SyntaxTerm Argument, SyntaxTerm Pattern)> pending = new();
        pending.Push((argument, pattern));

        while (pending.TryPop(out var pair))
        {
            if (pair.Pattern is VariableTerm variable)
            {
                if (variable.IsAnonymous)
                {
                    continue;
                }

                if (bindings.TryGetValue(variable.Name, out var bound))
                {
                    if (LintSyntax.CanonicalForm(pair.Argument) != LintSyntax.CanonicalForm(bound))
                    {
                        return false;
                    }

                    continue;
                }

                bindings.Add(variable.Name, pair.Argument);
                continue;
            }

            if (pair.Pattern is CompoundTerm compound)
            {
                if (pair.Argument is not CompoundTerm value || compound.Name != value.Name || compound.Arity != value.Arity)
                {
                    return false;
                }

                for (var index = compound.Arity - 1; index >= 0; index--)
                {
                    pending.Push((value.Arguments[index], compound.Arguments[index]));
                }

                continue;
            }

            if (LintSyntax.CanonicalForm(pair.Argument) != LintSyntax.CanonicalForm(pair.Pattern))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSupportedGround(SyntaxTerm root)
    {
        Stack<SyntaxTerm> pending = new();
        pending.Push(root);

        while (pending.TryPop(out var term))
        {
            switch (term)
            {
                case VariableTerm or StringTerm:
                    return false;
                case CompoundTerm compound:
                    for (var index = compound.Arguments.Count - 1; index >= 0; index--)
                    {
                        pending.Push(compound.Arguments[index]);
                    }

                    break;
            }
        }

        return true;
    }

    private static bool ContainsReaderDependentText(SyntaxTerm root)
    {
        Stack<SyntaxTerm> pending = new();
        pending.Push(root);

        while (pending.TryPop(out var term))
        {
            if (term is StringTerm)
            {
                return true;
            }

            if (term is CompoundTerm compound)
            {
                for (var index = compound.Arguments.Count - 1; index >= 0; index--)
                {
                    pending.Push(compound.Arguments[index]);
                }
            }
        }

        return false;
    }

    private enum HeadMatch
    {
        Match,
        NoMatch,
        Unknown,
    }
}
