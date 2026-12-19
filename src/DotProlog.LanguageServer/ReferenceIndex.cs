using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Constructed in the analysis worker and never mutated after publication.
internal sealed class ReferenceIndex
{
    private readonly Dictionary<(string Module, string Name, int Arity), List<Entry>> _references = [];
    private readonly Dictionary<(string File, SourceSpan Name), List<MappedUse>> _fields = [];
    private readonly Dictionary<ImportType, List<MappedUse>> _constructors = new(ReferenceEqualityComparer.Instance);

    internal static ReferenceIndex Create(
        IReadOnlyDictionary<string, SourceOutline> documents,
        CancellationToken cancellationToken
    )
    {
        var result = new ReferenceIndex();
        foreach (var (file, outline) in documents.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = new Uri(file, UriKind.Absolute).AbsoluteUri;
            var positions = outline.Positions;
            // Constructor analysis already reconciled physical includes. Identical functors and
            // CLR layouts can belong to distinct mappings, even in the same contract.
            foreach (var constructor in outline.Constructors.OrderBy(item => item.Name.Start))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (constructor.Mapping.MappingName is null)
                    continue;
                if (!result._constructors.TryGetValue(constructor.Mapping, out var uses))
                    result._constructors.Add(constructor.Mapping, uses = []);
                uses.Add(new MappedUse(file, uri, positions, constructor.Name));
            }
            foreach (var (argument, field) in outline.FieldArguments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = (field.File, field.Name);
                if (!result._fields.TryGetValue(key, out var uses))
                    result._fields.Add(key, uses = []);
                uses.Add(new MappedUse(file, uri, positions, argument));
            }
            foreach (var site in NavigationSites.All(outline, cancellationToken).OrderBy(site => site.Range.Start))
            {
                var key = (site.Module!, site.Name, site.Arity);
                if (!result._references.TryGetValue(key, out var entries))
                {
                    entries = [];
                    result._references.Add(key, entries);
                }
                entries.Add(new Entry(site, uri, positions));
            }
        }
        return result;
    }

    internal int FieldCount(string file, SourceSpan name) => _fields.GetValueOrDefault((file, name))?.Count ?? 0;

    internal int ConstructorCount(ImportType shape) => _constructors.GetValueOrDefault(shape)?.Count ?? 0;

    internal JsonArray FindConstructors(string file, ImportType shape, JsonObject? declaration) =>
        FindMapped(file, _constructors.GetValueOrDefault(shape), declaration);

    internal JsonArray FindField(string file, SourceSpan name, JsonObject? declaration) =>
        FindMapped(file, _fields.GetValueOrDefault((file, name)), declaration);

    private static JsonArray FindMapped(string file, List<MappedUse>? uses, JsonObject? declaration)
    {
        JsonArray locations = [];
        if (uses is not null)
        {
            foreach (var use in uses)
            {
                if (declaration is not null && string.CompareOrdinal(file, use.File) < 0)
                {
                    locations.Add((JsonNode)declaration);
                    declaration = null;
                }
                locations.Add((JsonNode)new JsonObject { ["uri"] = use.Uri, ["range"] = use.Positions.Range(use.Span) });
            }
        }
        if (declaration is not null)
            locations.Add((JsonNode)declaration);
        return locations;
    }

    internal bool HasContractDeclaration(PrologDefinitionSite origin) =>
        origin.Module is { } module
        && _references.TryGetValue((module, origin.Name, origin.Arity), out var entries)
        && entries.Any(entry => entry.Site.IsDeclaration && NavigationSites.SamePredicate(origin, entry.Site));

    internal int CallCount(PrologDefinitionSite origin) => Matches(origin, includeDeclaration: false).Count();

    private IEnumerable<Entry> Matches(PrologDefinitionSite origin, bool includeDeclaration)
    {
        if (!_references.TryGetValue((origin.Module!, origin.Name, origin.Arity), out var entries))
            yield break;
        foreach (var entry in entries)
        {
            if (!includeDeclaration && (entry.Site.IsDefinition || entry.Site.IsDeclaration))
                continue;
            if (NavigationSites.SamePredicate(origin, entry.Site))
                yield return entry;
        }
    }

    internal JsonArray Find(SourceOutline? outline, int line, int character, bool includeDeclaration)
    {
        JsonArray locations = [];
        if (
            outline is null
            || outline.Positions.Offset(line, character) is not { } offset
            || NavigationSites.At(outline, offset) is not { } origin
        )
            return locations;
        foreach (var entry in Matches(origin, includeDeclaration))
            locations.Add((JsonNode)new JsonObject { ["uri"] = entry.Uri, ["range"] = entry.Positions.Range(entry.Site.Range) });
        return locations;
    }

    private sealed record Entry(PrologDefinitionSite Site, string Uri, SourcePositions Positions);

    private readonly record struct MappedUse(string File, string Uri, SourcePositions Positions, SourceSpan Span);
}
