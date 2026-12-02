using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Finds cuts whose scope is the source clause rather than an opaque nested goal.</summary>
internal static class LintCutScope
{
    internal static SourceSpan? FirstClauseCut(SyntaxTerm root, bool initialGrammar)
    {
        Stack<(SyntaxTerm Body, bool Grammar)> pending = new();
        pending.Push((root, initialGrammar));

        while (pending.TryPop(out var work))
        {
            var body = work.Body;
            var grammar = work.Grammar;

            switch (body)
            {
                case AtomTerm { Name: "!" } cut:
                    return cut.Span;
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
                    }
                    else
                    {
                        pending.Push((disjunction.Arguments[0], grammar));
                    }

                    break;
                case CompoundTerm { Name: "->", Arity: 2 } conditional:
                    pending.Push((conditional.Arguments[1], grammar));
                    break;
                case CompoundTerm { Name: "*->", Arity: 2 } softConditional:
                    pending.Push((softConditional.Arguments[1], grammar));
                    pending.Push((softConditional.Arguments[0], grammar));
                    break;
            }
        }

        return null;
    }
}
