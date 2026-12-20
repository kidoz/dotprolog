using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed partial class ContractIndex
{
    // A named mapping has one object per declaration, even for identical CLR layouts.
    private readonly Dictionary<ImportType, Site> _records = new(ReferenceEqualityComparer.Instance);
    internal bool HasRecordArguments => _documents.Values.Any(document => document.HasRecordArguments);

    private sealed record Candidate(SourceSpan Name, PrologDefinitionSite Predicate, ImportType Mapping, SourceSpan[] Arguments);

    // Keep token and argument ranges in the snapshot, never the clause trees.
    internal void AddConstructors(
        IReadOnlyDictionary<string, SourceOutline> outlines,
        IEnumerable<(PrologDefinitionSite Site, CompoundTerm Term)> compounds,
        IEnumerable<ContractPredicates.Binding> bindings,
        ContractPredicates predicates,
        CancellationToken token
    )
    {
        Dictionary<string, List<Candidate>> candidates = new(DocumentSnapshot.KeyComparer);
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
                    if (!candidates.TryGetValue(predicate.FileName, out var occurrences))
                        candidates[predicate.FileName] = occurrences = [];
                    occurrences.Add(
                        new Candidate(name, predicate, mapping, [.. record.Arguments.Select(argument => argument.Span)])
                    );
                }
                for (var field = 0; field < record.Arity; field++)
                    Visit(record.Arguments[field], mapping.Fields[field].Type);
            }
        }

        // Share one immutable set of labels across all uses of the same layout.
        Dictionary<ImportType, SourceOutline.FieldLabel[]> labels = new(ReferenceEqualityComparer.Instance);
        // Resolve once per physical token. A shared include may have a different role,
        // mapping or argument layout in another expansion.
        foreach (var (file, occurrences) in candidates)
        {
            if (!outlines.TryGetValue(file, out var outline))
                continue;
            var owners = NavigationSites.All(outline, token).ToDictionary(site => site.Range);
            foreach (var matches in occurrences.GroupBy(item => item.Name.Start))
            {
                token.ThrowIfCancellationRequested();
                var first = matches.First();
                if (
                    matches.Any(item =>
                        item.Name != first.Name
                        || !ReferenceEquals(item.Mapping, first.Mapping)
                        || item.Predicate.Range != first.Predicate.Range
                        || !item.Arguments.AsSpan().SequenceEqual(first.Arguments)
                    )
                    || matches.Select(item => item.Predicate.Context).Distinct().Count() != outline.Definitions.Count
                    || !owners.TryGetValue(first.Predicate.Range, out var owner)
                    || !NavigationSites.SamePredicate(owner, first.Predicate)
                )
                    continue;

                outline.Constructors.Add(new(first.Name, first.Mapping));
                if (!labels.TryGetValue(first.Mapping, out var fields))
                {
                    var (path, names) = predicates.FieldSources[first.Mapping];
                    fields = new SourceOutline.FieldLabel[first.Mapping.Fields.Count];
                    // Label equality must detect edits to nested layouts even when the argument is a variable.
                    for (var index = 0; index < fields.Length; index++)
                    {
                        fields[index] = new(
                            first.Mapping.Fields[index].Property,
                            Hovers.FieldDescription(first.Mapping, index).Description,
                            path,
                            names[index]
                        );
                    }
                    labels.Add(first.Mapping, fields);
                }
                for (var field = 0; field < first.Arguments.Length; field++)
                    outline.FieldArguments.Add((first.Arguments[field], fields[field]));
            }
            // Nested fields can precede later arguments of their containing record.
            outline.FieldArguments.Sort(static (left, right) => left.Argument.Start.CompareTo(right.Argument.Start));
        }
    }

    internal JsonArray FieldLabel(SourceOutline.FieldLabel field, string tooltip)
    {
        var target = _documents[field.File];
        return new JsonArray(
            new JsonObject
            {
                ["value"] = field.Property + ":",
                ["tooltip"] = tooltip,
                ["location"] = new JsonObject { ["uri"] = target.Uri, ["range"] = target.Positions.Range(field.Name) },
            }
        );
    }

    private (SourceSpan Origin, Site Declaration)? ConstructorTargetAt(SourceOutline? outline, int line, int character)
    {
        if (outline is null || outline.Constructors.Count == 0 || outline.Positions.Offset(line, character) is not { } offset)
            return null;

        // A nested constructor's functor takes precedence over the enclosing property.
        if (ConstructorAt(outline, offset) is { } record && _records.TryGetValue(record.Mapping, out var declaration))
            return (record.Name, declaration);

        if (FieldArgumentAt(outline, offset) is not { } match)
            return null;
        var property = _documents[match.Field.File].Fields.Find(site => site.Name == match.Field.Name);
        return property is null ? null : (match.Argument, property);
    }

    private static (SourceSpan Argument, SourceOutline.FieldLabel Field)? FieldArgumentAt(SourceOutline outline, int offset)
    {
        // Arguments are sorted by start. The last enclosing argument is the innermost field.
        for (var index = outline.FieldArguments.Count - 1; index >= 0; index--)
        {
            var argument = outline.FieldArguments[index].Argument;
            if (offset >= argument.Start && offset < argument.Start + argument.Length)
                return outline.FieldArguments[index];
        }
        return null;
    }

    internal JsonObject? ConstructorHover(
        SourceOutline outline,
        SourcePositions positions,
        int offset,
        bool markdown,
        ReferenceIndex? references
    )
    {
        if (ConstructorAt(outline, offset) is { } record)
            return RecordHover(record.Mapping, positions, record.Name, markdown, references);
        if (
            references is null
            || FieldArgumentAt(outline, offset) is not { } match
            || Hovers.DescribeField(match.Field.File, match.Field.Name, references, markdown) is not { } description
        )
            return null;
        return DocumentHover.Result(description, markdown, positions.Range(match.Argument));
    }

    private static SourceOutline.Constructor? ConstructorAt(SourceOutline outline, int offset) =>
        outline.Constructors.Find(item => offset >= item.Name.Start && offset < item.Name.Start + item.Name.Length);
}
