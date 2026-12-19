using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

public static partial class PrologContractLinter
{
    /// <summary>Checks calls against all CLR imports in a single program without loading providers.</summary>
    /// <param name="sources">The source units and physical includes read for this program.</param>
    /// <param name="imports">Imports from all valid paired contracts, including repeated declarations.</param>
    /// <param name="cancellationToken">Cancels the goal and input walks.</param>
    public static IReadOnlyList<Diagnostic> AnalyzeImports(
        IReadOnlyList<PrologLintSource> sources,
        IEnumerable<ContractImport> imports,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(imports);
        cancellationToken.ThrowIfCancellationRequested();
        List<Diagnostic> findings = [];
        AddImportDiagnostics(sources, imports, findings, cancellationToken);
        return findings;
    }

    internal static void AddImportDiagnostics(
        IReadOnlyList<PrologLintSource> sources,
        IEnumerable<ContractImport> imports,
        List<Diagnostic> findings,
        CancellationToken cancellationToken
    )
    {
        // Keep ambiguous keys so an exact but duplicate declaration never looks like a missing arity.
        Dictionary<PredicateIndicator, ContractImport?> methods = [];
        foreach (var import in imports)
        {
            var key = new PredicateIndicator(import.PredicateName, import.Signature.Count);
            if (!methods.TryAdd(key, import))
                methods[key] = null;
        }
        if (methods.Count == 0)
            return;

        // Resolve source predicates and builtins first, just as project navigation does.
        var model = PrologLintProgramModel.Build(sources);
        var calls = PrologCallSites.Analyze(model, PrologLanguageMode.Modern, cancellationToken).Where(call => call.IsUndefined);
        var contexts = model.ModuleScopes.DistinctBy(scope => scope.Context).ToLookup(scope => scope.File, PathComparer);
        AddCallDiagnostics(model, calls, methods, file => contexts[file].Count(), findings, cancellationToken);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static void AddCallDiagnostics(
        PrologLintProgramModel model,
        IEnumerable<PrologCallSite> calls,
        IReadOnlyDictionary<PredicateIndicator, ContractImport?> methods,
        Func<string, int> contextCount,
        List<Diagnostic> findings,
        CancellationToken token,
        Action<Diagnostic, IEnumerable<PrologCallSite>>? missingResult = null
    )
    {
        var byName = methods.Keys.OrderBy(key => key.Arity).ToLookup(key => key.Name, StringComparer.Ordinal);
        Dictionary<string, HashSet<SourceSpan>> replaced = new(PathComparer);
        // A shared include may have different bindings or literal readings in each compilation unit.
        // Publish only a mismatch that occurs in every physical context at the same source location.
        foreach (
            var file in calls.Where(call => byName.Contains(call.Predicate.Name)).GroupBy(call => call.FileName, PathComparer)
        )
        {
            token.ThrowIfCancellationRequested();
            var contexts = contextCount(file.Key);
            foreach (var group in file.GroupBy(call => (call.Range, call.Predicate)))
            {
                token.ThrowIfCancellationRequested();
                if (
                    group.Count() != contexts
                    || (contexts > 1 && group.Select(call => call.Context).Distinct().Count() != contexts)
                )
                    continue;
                var first = group.First();
                // Closures and DCG calls can supply arguments that do not appear in the source.
                if (group.Any(call => call.Grammar || (call.Goal?.Arity ?? 0) != call.Predicate.Arity))
                    continue;

                if (!methods.TryGetValue(first.Predicate, out var method))
                {
                    var candidates = byName[first.Predicate.Name];
                    if (ArityWarning(model, group, candidates, methods, token) is { } warning)
                    {
                        findings.Add(warning);
                        if (
                            missingResult is not null
                            && candidates.Count() == 1
                            && methods[candidates.First()] is { } target
                            && target.Signature.Count == first.Predicate.Arity + 1
                            && group.All(call => call.Goal?.Span == first.Goal?.Span && AcceptsInputs(call, target, token))
                        )
                            missingResult(warning, group);
                        if (!replaced.TryGetValue(file.Key, out var spans))
                            replaced.Add(file.Key, spans = []);
                        spans.Add(first.Goal?.Span ?? first.Range);
                    }
                    continue;
                }
                if (method is null)
                    continue;

                // The last argument unifies with the provider result and is never read as an input.
                for (var index = 0; index < method.Signature.Count - 1; index++)
                {
                    var type = method.Signature[index];
                    var mismatch = Check(first);
                    if (mismatch is not { } error || group.Skip(1).Any(call => Check(call) != error))
                        continue;
                    var expected = type.Describe().Term;
                    findings.Add(
                        new Diagnostic(
                            LintDiagnosticIds.ContractInputTypeMismatch,
                            DiagnosticSeverity.Warning,
                            $"Argument {index + 1} of {first.Predicate} expects in({expected}) for {method.TypeName}.{method.MethodName}. {error.Reason}",
                            error.Span,
                            file.Key
                        )
                    );

                    Mismatch? Check(PrologCallSite call) =>
                        CheckInput(type, call.Goal!.Arguments[index], call.DoubleQuotes, token);
                }
            }
        }
        // DPL3029 covers the complete goal. DPL3057 highlights only the predicate token.
        if (replaced.Count > 0)
            findings.RemoveAll(d =>
                d.Id == LintDiagnosticIds.UndefinedPredicate
                && d.FileName is { } path
                && replaced.TryGetValue(path, out var spans)
                && spans.Contains(d.Span)
            );
    }

    // A proposed result argument must not introduce a known input mismatch.
    private static bool AcceptsInputs(PrologCallSite call, ContractImport method, CancellationToken token)
    {
        for (var index = 0; index < call.Predicate.Arity; index++)
            if (CheckInput(method.Signature[index], call.Goal!.Arguments[index], call.DoubleQuotes, token) is not null)
                return false;
        return true;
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
