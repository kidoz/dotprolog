using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed partial class ContractPredicates
{
    internal IEnumerable<Diagnostic> CheckInputs(
        IReadOnlyList<PrologCallSite> calls,
        IReadOnlyDictionary<string, SourceOutline> outlines,
        ContractHover hover,
        CancellationToken token
    )
    {
        // A shared include may have different bindings or literal readings in each compilation unit.
        // Publish only a mismatch that occurs in every physical context at the same source location.
        foreach (var file in calls.GroupBy(call => call.FileName, DocumentSnapshot.KeyComparer))
        {
            token.ThrowIfCancellationRequested();
            if (!outlines.TryGetValue(file.Key, out var outline))
                continue;
            var contexts = outline.Definitions.Count;
            foreach (var group in file.GroupBy(call => (call.Range, call.Predicate)))
            {
                token.ThrowIfCancellationRequested();
                if (
                    group.Count() != contexts
                    || (contexts > 1 && group.Select(call => call.Context).Distinct().Count() != contexts)
                )
                    continue;
                var method = _methods[group.Key.Predicate];
                var first = group.First();
                // Extra DCG and closure arguments are implicit. Only check complete ordinary calls.
                if (group.Any(call => call.Grammar || call.Goal?.Arity != method.Signature.Count))
                    continue;

                // The last argument unifies with the provider result and is never read as an input.
                for (var index = 0; index < method.Signature.Count - 1; index++)
                {
                    var type = method.Signature[index];
                    var mismatch = Check(first);
                    if (mismatch is not { } error || group.Skip(1).Any(call => Check(call) != error))
                        continue;
                    var expected = hover.DescribeType(type).Term;
                    yield return new Diagnostic(
                        LintDiagnosticIds.ContractInputTypeMismatch,
                        DiagnosticSeverity.Warning,
                        $"Argument {index + 1} of {first.Predicate} expects in({expected}) for {method.TypeName}.{method.MethodName}. {error.Reason}",
                        error.Span,
                        file.Key
                    );

                    Mismatch? Check(PrologCallSite call) =>
                        CheckInput(type, call.Goal!.Arguments[index], call.DoubleQuotes, token);
                }
            }
        }
    }

    private readonly record struct Mismatch(SourceSpan Span, string Reason);

    // Recurse only through contract nesting (bounded by the reader). Walk list spines iteratively.
    private static Mismatch? CheckInput(ImportType type, SyntaxTerm term, DoubleQuotesMode quotes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (term is VariableTerm)
            return null;
        term = ReadLiteral(term, quotes);

        if (type.Element is { } element)
        {
            while (term is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
            {
                if (CheckInput(element, head, quotes, token) is { } error)
                    return error;
                term = ReadLiteral(tail, quotes);
            }
            return term is AtomTerm { Name: "[]" } or VariableTerm ? null : new(term.Span, "Expected a proper list.");
        }

        if (type.Functor is { } name)
        {
            if (term is not CompoundTerm record || record.Name != name || record.Arity != type.Fields.Count)
                return new(term.Span, $"Expected a {name}/{type.Fields.Count} compound.");
            for (var i = 0; i < record.Arity; i++)
                if (CheckInput(type.Fields[i].Type, record.Arguments[i], quotes, token) is { } error)
                    return error;
            return null;
        }

        var reason = type.Name switch
        {
            nameof(ImportType.Int32) when !FitsInteger(term, int.MinValue, int.MaxValue) => "Expected a signed 32-bit integer.",
            nameof(ImportType.Int64) when !FitsInteger(term, long.MinValue, long.MaxValue) => "Expected a signed 64-bit integer.",
            nameof(ImportType.Double) when term is not FloatTerm real || !double.IsFinite(real.Value) =>
                "Expected a finite float.",
            nameof(ImportType.Boolean) when term is not AtomTerm { Name: "true" or "false" } => "Expected true or false.",
            nameof(ImportType.Atom) when term is not AtomTerm => "Expected an atom.",
            nameof(ImportType.String) when term is not StringValueTerm => "Expected a string.",
            _ => null,
        };
        return reason is null ? null : new(term.Span, reason);
    }

    private static SyntaxTerm ReadLiteral(SyntaxTerm term, DoubleQuotesMode quotes)
    {
        if (term is not StringTerm text)
            return term;
        // Every code point fits int32, and every single-character atom has the same
        // import compatibility. Avoid expanding a long literal into millions of list cells.
        if (quotes is DoubleQuotesMode.Codes or DoubleQuotesMode.Chars && text.Value.Length > 0)
            text = text with { Value = "x" };
        return TermNormalizer.Normalize(text, quotes);
    }

    private static bool FitsInteger(SyntaxTerm term, long min, long max) =>
        term switch
        {
            IntegerTerm value => value.Value >= min && value.Value <= max,
            BigIntegerTerm value => value.Value >= min && value.Value <= max,
            RationalTerm value => FitsRational(value, min, max),
            _ => false,
        };

    private static bool FitsRational(RationalTerm term, long min, long max)
    {
        var integer = System.Numerics.BigInteger.DivRem(term.Numerator, term.Denominator, out var remainder);
        return remainder.IsZero && integer >= min && integer <= max;
    }
}
