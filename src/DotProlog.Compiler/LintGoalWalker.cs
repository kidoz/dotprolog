using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Walks terms that occupy goal positions, without treating ordinary term data as code.</summary>
internal static class LintGoalWalker
{
    internal static IEnumerable<SyntaxTerm> Bodies(SyntaxTerm clause)
    {
        switch (clause)
        {
            case CompoundTerm { Name: ":-", Arity: 2 } rule:
                yield return rule.Arguments[1];
                break;
            case CompoundTerm { Name: ":-", Arity: 1 } directive:
                yield return directive.Arguments[0];
                break;
            case CompoundTerm { Name: "-->", Arity: 2 } grammar:
                foreach (var body in GrammarGoals(grammar.Arguments[1]))
                {
                    yield return body;
                }

                break;
        }
    }

    // Literal and all-solutions checks apply only to the predefined meaning of a
    // predicate. Replacements can still expose goals through their own declarations.
    internal static IEnumerable<CompoundTerm> Goals(
        SyntaxTerm body,
        string module,
        PrologLintProgramModel model,
        PrologLanguageMode? mode
    )
    {
        Stack<(SyntaxTerm Term, string Module)> pending = new();
        pending.Push((body, module));

        while (pending.TryPop(out var item))
        {
            if (item.Term is not CompoundTerm goal)
            {
                continue;
            }

            if (goal is { Name: ":", Arity: 2 })
            {
                if (goal.Arguments[0] is AtomTerm target)
                {
                    pending.Push((goal.Arguments[1], target.Name));
                }
                continue;
            }

            if (goal.Arity == 2 && goal.Name is "," or ";" or "|" or "->" or "*->")
            {
                pending.Push((goal.Arguments[1], item.Module));
                pending.Push((goal.Arguments[0], item.Module));
                continue;
            }

            if (goal is { Name: "\\+" or "initialization", Arity: 1 })
            {
                pending.Push((goal.Arguments[0], item.Module));
                continue;
            }

            var predicate = new PredicateIndicator(goal.Name, goal.Arity);
            var resolution = model.Resolve(item.Module, predicate);
            if (!resolution.IsDefined && !resolution.IsUnknown)
            {
                yield return goal;
            }

            var meta = model.MetaArgumentsOf(item.Module, predicate, mode, resolution);
            if (meta is null)
            {
                continue;
            }

            for (var index = meta.Length - 1; index >= 0; index--)
            {
                if (meta[index] == 0)
                {
                    var (argument, qualifier) = model.GoalArgumentOf(item.Module, predicate, goal.Arguments[index]);
                    pending.Push((argument, qualifier ?? item.Module));
                }
            }
        }
    }

    private static IEnumerable<SyntaxTerm> GrammarGoals(SyntaxTerm body)
    {
        Stack<SyntaxTerm> pending = new();
        pending.Push(body);

        while (pending.TryPop(out var term))
        {
            if (term is not CompoundTerm compound)
            {
                continue;
            }

            if (compound.Name == "{}" && compound.Arity == 1)
            {
                yield return compound.Arguments[0];
                continue;
            }

            if (compound.Arity == 2 && compound.Name is "," or ";" or "|" or "->" or "*->")
            {
                pending.Push(compound.Arguments[1]);
                pending.Push(compound.Arguments[0]);
            }
            else if (compound.Name == "\\+" && compound.Arity == 1)
            {
                pending.Push(compound.Arguments[0]);
            }
        }
    }
}
