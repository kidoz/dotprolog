using System.Runtime.CompilerServices;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Rewrites reader output into the subset the clause compiler lowers, including the representation
/// selected by the <c>double_quotes</c> flag.
/// </summary>
/// <remarks>
/// <para>
/// Both language modes set <c>codePoints</c> so a character or code list holds one element
/// per Unicode code point.
/// </para>
/// <para>
/// The walk is iterative. Reader terms are depth-bounded, but the same normalisation runs over terms
/// a running program builds before they are asserted or meta-called, and those are unbounded.
/// </para>
/// </remarks>
internal static class TermNormalizer
{
    internal static SyntaxTerm Normalize(
        SyntaxTerm term,
        DoubleQuotesMode doubleQuotes = DoubleQuotesMode.Codes,
        bool codePoints = true
    )
    {
        // Host and runtime terms have no reader metadata. Avoid allocating
        // rewrite frames for compounds that contain no quoted literals.
        if (term is CompoundTerm compound && !HoldsQuotedText(compound))
        {
            return term;
        }

        return NormalizeQuoted(term, doubleQuotes, codePoints);
    }

    internal static SyntaxTerm NormalizeQuoted(SyntaxTerm term, DoubleQuotesMode doubleQuotes, bool codePoints) =>
        term switch
        {
            StringTerm text => NormalizeString(text, doubleQuotes, codePoints),
            CompoundTerm compound => Rewrite(compound, doubleQuotes, codePoints),
            _ => term,
        };

    [InlineArray(8)]
    private struct LocalTerms
    {
        private CompoundTerm _first;
    }

    private static bool HoldsQuotedText(CompoundTerm root)
    {
        // Overflow is only populated while the local buffer is full,
        // so an empty buffer always ends the walk.
        LocalTerms buffer = default;
        Span<CompoundTerm> local = buffer;
        local[0] = root;
        var count = 1;
        Stack<CompoundTerm>? overflow = null;
        while (count > 0)
        {
            var compound = overflow is { Count: > 0 } ? overflow.Pop() : local[--count];

            // Visit the head before the tail so a long right spine does
            // not leave every preceding goal on the stack.
            for (var i = compound.Arity - 1; i >= 0; i--)
            {
                var argument = compound.Arguments[i];
                if (argument is StringTerm)
                {
                    return true;
                }

                if (argument is CompoundTerm nested)
                {
                    if (count < local.Length)
                    {
                        local[count++] = nested;
                    }
                    else
                    {
                        (overflow ??= []).Push(nested);
                    }
                }
            }
        }

        return false;
    }

    private static CompoundTerm Rewrite(CompoundTerm root, DoubleQuotesMode doubleQuotes, bool codePoints)
    {
        // Compounds complete bottom-up. A compound is rebuilt only when an argument below it
        // changed, which leaves the untouched majority of a term shared with the reader output.
        Stack<Frame> pending = [];
        pending.Push(new Frame(root));

        while (true)
        {
            var frame = pending.Peek();

            if (frame.Index < frame.Term.Arguments.Count)
            {
                switch (frame.Term.Arguments[frame.Index])
                {
                    case StringTerm text:
                        Store(frame, NormalizeString(text, doubleQuotes, codePoints));
                        break;

                    case CompoundTerm nested:
                        pending.Push(new Frame(nested));
                        continue;

                    default:
                        frame.Index++;
                        break;
                }

                continue;
            }

            pending.Pop();
            var completed = frame.Rewritten is null ? frame.Term : frame.Term with { Arguments = frame.Rewritten };

            if (pending.Count == 0)
            {
                return completed;
            }

            Store(pending.Peek(), completed);
        }
    }

    private static void Store(Frame frame, SyntaxTerm argument)
    {
        if (!ReferenceEquals(frame.Term.Arguments[frame.Index], argument))
        {
            frame.Rewritten ??= [.. frame.Term.Arguments];
            frame.Rewritten[frame.Index] = argument;
        }

        frame.Index++;
    }

    private static SyntaxTerm NormalizeString(StringTerm text, DoubleQuotesMode doubleQuotes, bool codePoints)
    {
        if (doubleQuotes == DoubleQuotesMode.Atom)
        {
            return new AtomTerm(text.Value, text.Span);
        }

        if (doubleQuotes == DoubleQuotesMode.String)
        {
            return new StringValueTerm(text.Value, text.Span);
        }

        SyntaxTerm result = new AtomTerm(TermReader.EmptyListAtom, text.Span);
        var value = text.Value;

        for (var end = value.Length; end > 0; )
        {
            var width =
                codePoints && end >= 2 && char.IsLowSurrogate(value[end - 1]) && char.IsHighSurrogate(value[end - 2]) ? 2 : 1;
            end -= width;

            SyntaxTerm character =
                doubleQuotes == DoubleQuotesMode.Codes
                    ? new IntegerTerm(width == 2 ? char.ConvertToUtf32(value[end], value[end + 1]) : value[end], text.Span)
                    : new AtomTerm(value.Substring(end, width), text.Span);

            result = new CompoundTerm(TermReader.ListFunctor, [character, result], text.Span);
        }

        return result;
    }

    private sealed class Frame(CompoundTerm term)
    {
        internal CompoundTerm Term { get; } = term;

        internal SyntaxTerm[]? Rewritten { get; set; }

        internal int Index { get; set; }
    }
}
