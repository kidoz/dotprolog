using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Measures, without recursing, how deeply a term nests the constructs that later walks lower
/// recursively. Reader output is depth-bounded already; a term a running program builds and then
/// asserts or meta-calls is not, and a stack overflow there would end the host process.
/// </summary>
internal static class RuntimeTermDepth
{
    /// <summary>
    /// Nesting the clause compiler lowers recursively: a branch construct anywhere, and a
    /// conjunction or disjunction wherever it is not the next link of the spine being walked.
    /// </summary>
    internal static int Branching(SyntaxTerm term) => Deepest(term, spinesAreWalked: true);

    /// <summary>
    /// Nesting of control constructs as module resolution and grammar-rule translation visit it:
    /// every link of every spine costs one level.
    /// </summary>
    internal static int Control(SyntaxTerm term) => Deepest(term, spinesAreWalked: false);

    private static int Deepest(SyntaxTerm root, bool spinesAreWalked)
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
                case { Name: "," or ";", Arity: 2 } chain:
                    // Both spines are walked link by link, so a same-kind right argument continues
                    // this level and every other argument starts a deeper one.
                    var continues =
                        spinesAreWalked && chain.Arguments[1] is CompoundTerm { Arity: 2 } next && next.Name == chain.Name;
                    Descend(pending, chain.Arguments[0], depth + 1);
                    Descend(pending, chain.Arguments[1], continues ? depth : depth + 1);
                    break;

                case { Name: "->" or "*->", Arity: 2 }:
                    Descend(pending, compound.Arguments[0], depth + 1);
                    Descend(pending, compound.Arguments[1], depth + 1);
                    break;

                case { Name: "\\+", Arity: 1 }:
                    Descend(pending, compound.Arguments[0], depth + 1);
                    break;

                // Soft-cut disjunction and the bagof caret are visited only by the walks that do
                // not iterate spines, as is the braced goal of a grammar rule.
                case { Name: "|" or "^", Arity: 2 } when !spinesAreWalked:
                    Descend(pending, compound.Arguments[0], depth + 1);
                    Descend(pending, compound.Arguments[1], depth + 1);
                    break;

                case { Name: "{}", Arity: 1 } when !spinesAreWalked:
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
        if (IsControl(term))
        {
            pending.Push((term, depth));
        }
    }

    private static bool IsControl(SyntaxTerm term) =>
        term is CompoundTerm { Arity: 2, Name: "," or ";" or "|" or "->" or "*->" or "^" }
        || term is CompoundTerm { Arity: 1, Name: "\\+" or "{}" };
}
