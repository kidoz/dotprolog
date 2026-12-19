using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed partial class ContractIndex
{
    // A named mapping has one object per declaration, even for identical CLR layouts.
    private readonly Dictionary<ImportType, Site> _records = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<Constructor>> _constructors = new(DocumentSnapshot.KeyComparer);
    internal bool HasRecordArguments => _documents.Values.Any(document => document.HasRecordArguments);

    private sealed record Constructor(SourceSpan Name, PrologDefinitionSite Predicate, ImportType Mapping);

    // Keep only name ranges and resolved sites in the snapshot, never the clause trees.
    internal void AddConstructors(
        IEnumerable<(PrologDefinitionSite Site, CompoundTerm Term)> compounds,
        IEnumerable<ContractPredicates.Binding> bindings,
        CancellationToken token
    )
    {
        // A single Prolog predicate can implement several CLR exports with different modes.
        var signatures = bindings
            .GroupBy(binding => (binding.Site.Module, binding.Site.Name, binding.Site.Arity))
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
        foreach (var (predicate, term) in compounds)
        {
            token.ThrowIfCancellationRequested();
            if (
                !signatures.TryGetValue((predicate.Module, predicate.Name, predicate.Arity), out var binding)
                || !NavigationSites.SamePredicate(predicate, binding.Site)
            )
                continue;

            for (var i = 0; i < term.Arity; i++)
                Visit(term.Arguments[i], binding.Parameters?[i].Type, binding.Export?.Arguments[i].Type);

            // Record depth is bounded by the contract reader. Lists can be arbitrarily long.
            void Visit(SyntaxTerm argument, ImportType? mapping, ContractType? export = null)
            {
                if (mapping?.Element is not null || export?.Element is not null)
                {
                    while (argument is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
                    {
                        token.ThrowIfCancellationRequested();
                        Visit(head, mapping?.Element, export?.Element);
                        argument = tail;
                    }
                    return;
                }
                mapping ??= export?.RecordMapping;
                if (
                    mapping?.Functor is not { } functor
                    || argument is not CompoundTerm record
                    || record.Name != functor
                    || record.Arity != mapping.Fields.Count
                )
                    return;
                if (record.NameSpan is { } name && (mapping.MappingName is null || _records.ContainsKey(mapping)))
                {
                    if (!_constructors.TryGetValue(predicate.FileName, out var occurrences))
                        _constructors[predicate.FileName] = occurrences = [];
                    occurrences.Add(new Constructor(name, predicate, mapping));
                }
                for (var field = 0; field < record.Arity; field++)
                    Visit(record.Arguments[field], mapping.Fields[field].Type);
            }
        }
    }

    private JsonArray? ConstructorDefinition(string file, SourceOutline? outline, int line, int character, bool links)
    {
        if (outline is null || !_constructors.ContainsKey(file))
            return null;
        var positions = new SourcePositions(outline.Text);
        if (
            positions.Offset(line, character) is not { } offset
            || ConstructorAt(file, outline, offset) is not { } record
            || !_records.TryGetValue(record.Mapping, out var declaration)
        )
            return null;
        return Definition(positions, record.Name, declaration, links);
    }

    internal JsonObject? ConstructorHover(
        string file,
        SourceOutline outline,
        SourcePositions positions,
        int offset,
        bool markdown
    ) =>
        ConstructorAt(file, outline, offset) is { } record
            ? DocumentHover.Result(Hovers.Describe(record.Mapping, markdown), markdown, positions.Range(record.Name))
            : null;

    private Constructor? ConstructorAt(string file, SourceOutline outline, int offset)
    {
        if (!_constructors.TryGetValue(file, out var occurrences))
            return null;

        // A shared include may also be read as untyped data or under another predicate.
        var matches = occurrences
            .Where(item => offset >= item.Name.Start && offset < item.Name.Start + item.Name.Length)
            .ToArray();
        if (matches.Length == 0)
            return null;
        var first = matches[0];
        if (
            matches.Any(item =>
                item.Name != first.Name
                || !ReferenceEquals(item.Mapping, first.Mapping)
                || item.Predicate.Range != first.Predicate.Range
            )
            || matches.Select(item => item.Predicate.Context).Distinct().Count() != outline.Definitions.Count
            || NavigationSites.At(outline, first.Predicate.Range.Start) is not { } owner
            || !NavigationSites.SamePredicate(owner, first.Predicate)
        )
            return null;
        return first;
    }
}
