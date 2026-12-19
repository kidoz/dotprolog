using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Resolves source definitions at statically identifiable predicate occurrences without execution.</summary>
public static class PrologSourceDefinitions
{
    /// <summary>Finds calls and heads in the supplied project/include snapshot, preserving ambiguous occurrences.</summary>
    public static IReadOnlyList<PrologDefinitionSite> Analyze(
        IReadOnlyList<PrologLintSource> sources,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Analyze(PrologLintProgramModel.Build(sources), cancellationToken);
    }

    internal static IReadOnlyList<PrologDefinitionSite> Analyze(
        PrologLintProgramModel model,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<PredicateIndicator, PrologSourceSymbol?>? foreign = null,
        ICollection<PrologCallSite>? unresolvedCalls = null,
        ICollection<(PrologDefinitionSite Site, CompoundTerm Term)>? compounds = null
    )
    {
        var symbols = PrologSourceSymbols.Analyze(model, cancellationToken);
        var definitions = symbols
            .GroupBy(symbol => (symbol.Module, symbol.Name, Arity: symbol.Arity + (symbol.IsNonterminal ? 2 : 0)))
            .ToDictionary(group => group.Key, group => group.Distinct().ToArray());
        List<PrologDefinitionSite> result = [];
        var clauses = model.Clauses.Where(clause => clause.Clause is not CompoundTerm { Name: ":-", Arity: 1 }).ToArray();
        for (var index = 0; index < symbols.Count; index++)
        {
            var symbol = symbols[index];
            cancellationToken.ThrowIfCancellationRequested();
            var arity = symbol.Arity + (symbol.IsNonterminal ? 2 : 0);
            result.Add(
                new(
                    symbol.FileName,
                    symbol.SelectionRange,
                    symbol.Module,
                    symbol.Name,
                    arity,
                    definitions[(symbol.Module, symbol.Name, arity)],
                    model.ContextOf(clauses[index].Clause)
                )
                {
                    IsDefinition = true,
                }
            );
            if (
                compounds is not null
                && !symbol.IsNonterminal
                && LintSyntax.ClauseHead(clauses[index].Clause) is CompoundTerm head
            )
                compounds.Add((result[^1], head));
        }
        foreach (var site in PrologCallSites.Analyze(model, PrologLanguageMode.Modern, cancellationToken))
        {
            var owner = site.DefinitionModule;
            var targets = owner is { } module
                ? definitions.GetValueOrDefault((module, site.Predicate.Name, site.Predicate.Arity)) ?? []
                : [];
            // Retain unresolved calls for contract diagnostics, including wrong arities.
            if (site.IsUndefined && foreign is { Count: > 0 })
                unresolvedCalls?.Add(site);
            // Only a definitely undefined goal can fall back to a foreign declaration.
            if (site.IsUndefined && foreign?.GetValueOrDefault(site.Predicate) is { } declaration)
            {
                owner = declaration.Module;
                targets = [declaration];
            }
            result.Add(new(site.FileName, site.Range, owner, site.Predicate.Name, site.Predicate.Arity, targets, site.Context));
            if (owner is not null && !site.Grammar && site.Goal is { } goal)
                compounds?.Add((result[^1], goal));
        }
        return result;
    }
}
