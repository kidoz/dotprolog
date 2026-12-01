using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Measures, without recursing, how deeply a term nests the constructs that the walks lowering it
/// follow recursively. Reader output is depth-bounded already; a term a running program builds and
/// then asserts or meta-calls is not, and a stack overflow there would end the host process.
/// </summary>
internal static class RuntimeTermDepth
{
    /// <summary>
    /// Nesting of control constructs as the clause compiler, module resolution, and grammar-rule
    /// translation follow it recursively: a branch construct anywhere, the goal of a bagof caret,
    /// and a conjunction or disjunction wherever it is not the next link of the spine being walked.
    /// </summary>
    internal static int Nesting(SyntaxTerm root)
    {
        var deepest = 0;
        Stack<(SyntaxTerm Term, int Depth)> pending = new();
        pending.Push((root, 1));

        while (pending.TryPop(out var entry))
        {
            if (entry.Term is not CompoundTerm compound)
            {
                continue;
            }

            var depth = entry.Depth;
            switch (compound)
            {
                case { Name: "," or ";" or "|", Arity: 2 } chain:
                    // Both spines are walked link by link, so a same-kind right argument continues
                    // this level and every other argument starts a deeper one.
                    var continues = chain.Arguments[1] is CompoundTerm { Arity: 2 } next && next.Name == chain.Name;
                    Descend(pending, chain.Arguments[0], depth + 1);
                    Descend(pending, chain.Arguments[1], continues ? depth : depth + 1);
                    break;

                case { Name: "->" or "*->", Arity: 2 }:
                    Descend(pending, compound.Arguments[0], depth + 1);
                    Descend(pending, compound.Arguments[1], depth + 1);
                    break;

                case { Name: "^", Arity: 2 }:
                    Descend(pending, compound.Arguments[1], depth + 1);
                    break;

                case { Name: "\\+", Arity: 1 }:
                    Descend(pending, compound.Arguments[0], depth + 1);
                    break;

                default:
                    // An ordinary goal is a leaf: its arguments are lowered iteratively or not at all.
                    continue;
            }

            deepest = Math.Max(deepest, depth);
        }

        return deepest;
    }

    private static void Descend(Stack<(SyntaxTerm Term, int Depth)> pending, SyntaxTerm term, int depth)
    {
        if (
            term is CompoundTerm { Arity: 2, Name: "," or ";" or "|" or "->" or "*->" or "^" }
            || term is CompoundTerm { Arity: 1, Name: "\\+" }
        )
        {
            pending.Push((term, depth));
        }
    }
}
