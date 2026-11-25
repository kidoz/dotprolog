namespace DotProlog.Runtime;

/// <summary>A marshalled compound term. Lists appear as nested <c>'.'/2</c> terms.</summary>
/// <param name="Name">The functor name.</param>
/// <param name="Arguments">The arguments.</param>
public sealed record PrologCompound(string Name, IReadOnlyList<PrologValue> Arguments) : PrologValue
{
    /// <summary>
    /// The term in functional notation, such as <c>f(a,b)</c>; a list reads as nested
    /// <c>.(head,tail)</c> terms.
    /// </summary>
    /// <remarks>
    /// Rendering is iterative. The depth of a marshalled value is the length of the lists it holds,
    /// and this method is reached by logging a solution and while reporting a contract mismatch, so
    /// a render that recursed per argument would end the host process on an ordinary long list.
    /// </remarks>
    public override string ToString()
    {
        // Work is stacked so the arguments render left to right: a string is appended as it is, a
        // compound expands into its name, its arguments with separators, and a closing bracket.
        var text = new System.Text.StringBuilder();
        Stack<object> pending = new();
        pending.Push(this);

        while (pending.TryPop(out var item))
        {
            if (item is not PrologCompound compound)
            {
                text.Append(item);
                continue;
            }

            text.Append(compound.Name).Append('(');
            pending.Push(")");

            // Each argument is followed by a separator: a comma, or nothing after the last one.
            for (var i = compound.Arguments.Count - 1; i >= 0; i--)
            {
                pending.Push(i == compound.Arguments.Count - 1 ? "" : ",");
                pending.Push(compound.Arguments[i]);
            }
        }

        return text.ToString();
    }
}
