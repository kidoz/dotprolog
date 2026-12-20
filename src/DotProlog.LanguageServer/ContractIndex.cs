using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

[Flags]
internal enum ReferenceLenses
{
    None = 0,
    Fields = 1,
    Predicates = 2,
    Records = 4,
    Constructors = 8,
    All = Fields | Predicates | Records | Constructors,
}

// A project snapshot. Resolve only after collecting declarations, including forward references.
// A null entry means the name is ambiguous and must not silently resolve to a different scope.
internal sealed partial class ContractIndex(string projectDirectory)
{
    internal ContractHover Hovers { get; } = new(projectDirectory);
    private readonly Dictionary<PredicateIndicator, ContractPredicates.Binding> _imports = [];
    private readonly Dictionary<string, Dictionary<PredicateIndicator, ContractExport?>> _exports = new(
        DocumentSnapshot.KeyComparer
    );
    internal IReadOnlyDictionary<PredicateIndicator, ContractImport?> Methods { get; set; } =
        new Dictionary<PredicateIndicator, ContractImport?>();

    internal IEnumerable<KeyValuePair<string, ImportType>> RecordChoices(string? path) =>
        _records
            .Where(pair => pair.Value.Owner.Shared || pair.Value.Owner.FileName == path)
            .Select(pair => KeyValuePair.Create(pair.Value.Key, pair.Key));

    internal bool HasImports => _imports.Count > 0;

    internal ContractExport? Export(string file, string name, int arity) =>
        _exports.GetValueOrDefault(file)?.GetValueOrDefault(new PredicateIndicator(name, arity));

    internal void AddExports(IEnumerable<(string Source, ContractExport Method)> exports)
    {
        // A clause being typed may have no parsed head yet. Only use its own paired contract.
        foreach (var (source, method) in exports)
        {
            if (!_exports.TryGetValue(source, out var methods))
                _exports[source] = methods = [];
            var key = new PredicateIndicator(method.PredicateName, method.Arity);
            if (!methods.TryAdd(key, method))
                methods[key] = null;
        }
    }

    internal ContractPredicates.Binding? Import(string name, int arity) =>
        _imports.GetValueOrDefault(new PredicateIndicator(name, arity));

    private readonly Dictionary<string, Document> _documents = new(DocumentSnapshot.KeyComparer);
    private readonly Dictionary<string, Site?> _shared = new(StringComparer.Ordinal);

    private sealed class Document(string file, bool shared, string text, CancellationToken token)
    {
        internal string FileName { get; } = file;
        internal string Text { get; } = text;
        internal string Uri { get; } = new Uri(file).AbsoluteUri;
        internal bool Shared { get; } = shared;
        internal PrologDefinitionSite[] Predicates { get; set; } = [];
        internal bool HasPredicates => Predicates.Length > 0;
        internal bool HasRecordArguments { get; set; }
        internal SourcePositions Positions { get; } = new(text);
        internal ContractSymbols Symbols { get; } = new();
        internal PrologCompletionText Lexical { get; } = PrologCompletionText.Create(text, token);
        internal Dictionary<string, Site?> Local { get; } = new(StringComparer.Ordinal);
        internal List<Site> Sites { get; } = [];
        internal List<Site> Fields { get; } = [];
        internal List<Site> Functors { get; } = [];

        internal Site? At(int line, int character) => At(Sites, line, character);

        internal Site? FieldAt(int line, int character) => At(Fields, line, character);

        internal Site? FunctorAt(int line, int character) => At(Functors, line, character);

        private Site? At(List<Site> sites, int line, int character) =>
            Positions.Offset(line, character) is { } offset
                ? sites.Find(site => offset >= site.Name.Start && offset < site.Name.Start + site.Name.Length)
                : null;
    }

    private sealed class Site(Document document, AtomTerm atom, SourceSpan? declaration = null, string? type = null)
    {
        internal Document Owner { get; } = document;
        internal string Key { get; } = atom.Name;
        internal SourceSpan Name { get; } = atom.Span;
        internal SourceSpan? Declaration { get; } = declaration;
        internal string? Type { get; } = type;
        internal ImportType? Shape { get; init; }
        internal Site? Functor { get; set; }
        internal List<Site> References { get; } = [];

        // A resolved record's reference list includes the declaration itself exactly once.
        internal int RecordUseCount => References.Count - 1;

        internal JsonObject Location() => new() { ["uri"] = Owner.Uri, ["range"] = Owner.Positions.Range(Name) };
    }

    private bool Modern { get; init; }
    internal bool DeclarationsComplete { get; init; }

    internal static ContractIndex? Create(
        ProjectConfiguration project,
        IReadOnlyDictionary<string, string> texts,
        IReadOnlyDictionary<string, ParseResult> parsed,
        IReadOnlyDictionary<(string File, string Name), ImportType> records,
        bool complete,
        CancellationToken token
    )
    {
        if (texts.Count == 0)
            return null;

        // Navigation can use recovered clauses. A rename needs every evaluated declaration
        // to validate and every physical file to have a single role.
        var index = new ContractIndex(Path.GetDirectoryName(project.ProjectPath)!)
        {
            Modern = project.Mode == PrologLanguageMode.Modern,
            DeclarationsComplete =
                complete
                && texts.Count
                    == project.Mappings.Count
                        + project.Contracts.Count
                        + project.Selections.Select(s => s.Path).Distinct(DocumentSnapshot.KeyComparer).Count(),
        };
        var shared = project.Mappings.ToLookup(path => path, DocumentSnapshot.KeyComparer);
        foreach (var (path, text) in texts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var document = new Document(path, shared.Contains(path), text, token);
            index._documents.Add(path, document);
            var scope = document.Shared ? index._shared : document.Local;
            var duplicateFile = shared[path].Count() > 1;
            foreach (var clause in parsed[path].Clauses)
            {
                token.ThrowIfCancellationRequested();
                if (clause is not CompoundTerm { Name: ":-", Arguments: [CompoundTerm directive] })
                    continue;
                if (
                    index.Modern
                    && directive
                        is { Name: "clr_record", Arguments: [AtomTerm name, AtomTerm type, AtomTerm functor, var fields] }
                    && ContractMappingReader.IsName(name.Name)
                )
                {
                    var site = new Site(document, name, clause.Span, type.Name)
                    {
                        Shape = records.GetValueOrDefault((path, name.Name)),
                    };
                    if (site.Shape is { } shape)
                    {
                        index.Hovers.Add(shape, name.Name, path, name.Span.Line, document.Shared);
                        site.Functor = new Site(document, functor) { Shape = shape };
                        document.Functors.Add(site.Functor);
                    }
                    document.Sites.Add(site);
                    if (duplicateFile || !scope.TryAdd(site.Key, site))
                        scope[site.Key] = null;
                    var record = document.Symbols.AddRecord(name, type, clause.Span, document.Shared);
                    AddFields(document, fields, record, 1, token);
                }
                else if (!document.Shared)
                {
                    var entry = document.Symbols.AddDirective(directive, clause.Span, index.Modern);
                    if (!index.Modern)
                        continue;
                    if (directive is { Name: "clr_import", Arity: 4 })
                        AddModes(document, directive.Arguments[3], 1, entry, token);
                    else if (directive is { Name: "clr_export", Arity: 3 or 4 })
                        AddModes(document, directive.Arguments[2], 2, entry, token);
                }
            }
            if (!document.Shared)
                document.Symbols.Group();
        }

        // Iterate in physical file and token order for stable Find References results.
        foreach (var document in index._documents.Values)
        {
            foreach (var site in document.Sites.OrderBy(site => site.Name.Start))
            {
                token.ThrowIfCancellationRequested();
                var target = index.Resolve(document, site.Key);
                target?.References.Add(site);
                if (site.Shape is { } shape && target == site)
                    index._records[shape] = site;
            }
        }
        return index;
    }

    private Site? Resolve(Document document, string name) =>
        document.Local.TryGetValue(name, out var local)
            ? _shared.ContainsKey(name)
                ? null
                : local
            : _shared.GetValueOrDefault(name);

    private static void AddModes(
        Document document,
        SyntaxTerm modes,
        int arity,
        ContractSymbols.Entry? parent,
        CancellationToken token
    )
    {
        while (modes is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
        {
            token.ThrowIfCancellationRequested();
            if (head is CompoundTerm { Name: "in" or "out" } mode && mode.Arity == arity)
                AddType(document, mode.Arguments[^1], parent, 0, token);
            modes = tail;
        }
    }

    private static void AddFields(
        Document document,
        SyntaxTerm fields,
        ContractSymbols.Entry? parent,
        int depth,
        CancellationToken token
    )
    {
        while (fields is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
        {
            token.ThrowIfCancellationRequested();
            if (head is CompoundTerm { Name: "field", Arguments: [AtomTerm property, var type] })
            {
                document.Fields.Add(new Site(document, property, head.Span));
                AddType(document, type, parent?.AddField(property, type, head.Span, depth), depth, token);
            }
            fields = tail;
        }
    }

    private static void AddType(
        Document document,
        SyntaxTerm type,
        ContractSymbols.Entry? parent,
        int depth,
        CancellationToken token
    )
    {
        while (type is CompoundTerm { Name: "list" or "array", Arguments: [var element] })
            type = element;
        if (depth == 0 && type is CompoundTerm { Name: "record" })
            document.HasRecordArguments = true;
        if (type is CompoundTerm { Name: "record", Arguments: [AtomTerm name] })
            document.Sites.Add(new Site(document, name));
        else if (type is CompoundTerm { Name: "record", Arguments: [AtomTerm clr, AtomTerm, var fields] })
        {
            if (depth == 0)
                parent = parent?.AddInlineRecord(clr, type.Span);
            AddFields(document, fields, parent, depth + 1, token);
        }
    }

    // Share the source navigation index without treating a contract as executable Prolog.
    internal void AddPredicateOutlines(Dictionary<string, SourceOutline> outlines, IEnumerable<ContractPredicates.Binding> sites)
    {
        foreach (var group in sites.GroupBy(binding => binding.Site.FileName, DocumentSnapshot.KeyComparer))
        {
            var document = _documents[group.Key];
            document.Predicates = [.. group.Select(binding => binding.Site)];
            foreach (var binding in group)
            {
                var site = binding.Site;
                Hovers.AddPredicate(binding);
                if (binding.ImportSignature is not null)
                    _imports.Add(new PredicateIndicator(site.Name, site.Arity), binding);
            }
            outlines.Add(group.Key, new SourceOutline(document.Text, [], [], document.Lexical, [], [document.Predicates], []));
        }
    }

    internal JsonArray? Definition(string file, int line, int character, bool links, SourceOutline? source)
    {
        if (!_documents.TryGetValue(file, out var document))
            return source is not null && ConstructorTargetAt(source, line, character) is { } target
                ? Definition(source.Positions, target.Origin, target.Declaration, links)
                : null;
        // Editors can request a definition at an inlay label's destination.
        if (document.FieldAt(line, character) is { } property)
            return Definition(document.Positions, property.Name, property, links);
        if (document.At(line, character) is not { } site)
            return document.HasPredicates ? null : [];
        return Definition(document.Positions, site.Name, Resolve(document, site.Key), links);
    }

    private static JsonArray Definition(SourcePositions positions, SourceSpan origin, Site? target, bool links)
    {
        if (target is not { Declaration: { } range })
            return [];
        if (!links)
            return new JsonArray(target.Location());
        return new JsonArray(
            new JsonObject
            {
                ["originSelectionRange"] = positions.Range(origin),
                ["targetUri"] = target.Owner.Uri,
                ["targetRange"] = target.Owner.Positions.Range(range),
                ["targetSelectionRange"] = target.Owner.Positions.Range(target.Name),
            }
        );
    }

    internal readonly record struct Lens(string Label, SourceSpan Name, int Count, ReferenceLenses Kind)
    {
        internal string Title =>
            Kind switch
            {
                ReferenceLenses.Constructors => $"{Label} · {ConstructorUseCount(Count)}",
                ReferenceLenses.Predicates => $"{Label} · {PrologCallCount(Count)}",
                _ => $"{Label} · {ReferenceCount(Count)}",
            };

        internal string Command =>
            Kind switch
            {
                ReferenceLenses.Fields => "dotprolog.showFieldReferences",
                ReferenceLenses.Predicates => "dotprolog.showPredicateReferences",
                ReferenceLenses.Records => "dotprolog.showRecordReferences",
                ReferenceLenses.Constructors => "dotprolog.showConstructorReferences",
                _ => throw new InvalidOperationException("Expected a single reference lens kind."),
            };
    }

    internal IEnumerable<Lens> LensCounts(string file, ReferenceIndex references, ReferenceLenses enabled)
    {
        // An incomplete set of contracts can leave uses unbound and produce misleading zeros.
        if (!DeclarationsComplete || !_documents.TryGetValue(file, out var document))
            yield break;
        if (enabled.HasFlag(ReferenceLenses.Records))
            foreach (var site in document.Sites)
            {
                if (site.Shape is null || Resolve(document, site.Key) != site)
                    continue;
                var name = document.Text.Substring(site.Name.Start, site.Name.Length);
                yield return new Lens($"record({name})", site.Name, site.RecordUseCount, ReferenceLenses.Records);
            }
        if (enabled.HasFlag(ReferenceLenses.Constructors))
            foreach (var functor in document.Functors)
            {
                var shape = functor.Shape!;
                var name = document.Text.Substring(functor.Name.Start, functor.Name.Length);
                yield return new Lens(
                    $"{name}/{shape.Fields.Count}",
                    functor.Name,
                    references.ConstructorCount(shape),
                    ReferenceLenses.Constructors
                );
            }
        if (enabled.HasFlag(ReferenceLenses.Fields))
            foreach (var field in document.Fields)
                yield return new Lens(
                    field.Key,
                    field.Name,
                    references.FieldCount(document.FileName, field.Name),
                    ReferenceLenses.Fields
                );
        if (enabled.HasFlag(ReferenceLenses.Predicates))
            foreach (var site in document.Predicates)
            {
                var name = document.Text.Substring(site.Range.Start, site.Range.Length);
                yield return new Lens($"{name}/{site.Arity}", site.Range, references.CallCount(site), ReferenceLenses.Predicates);
            }
    }

    internal static string ReferenceCount(int count) => $"{count} {(count == 1 ? "reference" : "references")}";

    private static string ConstructorUseCount(int count) => $"{count} constructor {(count == 1 ? "use" : "uses")}";

    internal string? ConstructorUsage(ImportType shape, ReferenceIndex? references) =>
        references is not null && _records.ContainsKey(shape) ? ConstructorUseCount(references.ConstructorCount(shape)) : null;

    private static string PrologCallCount(int count) => $"{count} Prolog {(count == 1 ? "call" : "calls")}";

    internal static string? PrologCallCount(PrologDefinitionSite site, ReferenceIndex? references) =>
        references is null ? null : PrologCallCount(references.CallCount(site));

    internal JsonArray CodeLenses(string file, DocumentSnapshot snapshot, ReferenceIndex references, ReferenceLenses enabled)
    {
        JsonArray lenses = [];
        foreach (var lens in LensCounts(file, references, enabled).OrderBy(lens => lens.Name.Start))
        {
            var range = _documents[file].Positions.Range(lens.Name);
            if (!JsonNode.DeepEquals(range["start"]!["line"], range["end"]!["line"]))
                continue;
            lenses.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["range"] = range,
                        ["command"] = new JsonObject
                        {
                            ["title"] = lens.Title,
                            ["command"] = lens.Command,
                            ["arguments"] = new JsonArray(snapshot.Uri, snapshot.Version, range["start"]!.DeepClone()),
                        },
                    }
            );
        }
        return lenses;
    }

    internal JsonArray? References(
        string file,
        int line,
        int character,
        bool includeDeclaration,
        ReferenceIndex references,
        SourceOutline? source
    )
    {
        if (!_documents.TryGetValue(file, out var document))
        {
            if (ConstructorTargetAt(source, line, character) is not { } origin)
                return null;
            // Constructor references belong to the declared functor, field references to the property itself.
            return origin.Declaration.Functor is { } constructor
                ? ConstructorReferences(constructor)
                : FieldReferences(origin.Declaration);
        }
        if (document.FieldAt(line, character) is { } property)
            return FieldReferences(property);
        if (document.FunctorAt(line, character) is { } functor)
            return ConstructorReferences(functor);
        JsonArray result = [];
        if (document.At(line, character) is not { } site)
            return document.HasPredicates ? null : [];
        if (Resolve(document, site.Key) is { } target)
            foreach (var occurrence in target.References)
                if (includeDeclaration || occurrence.Declaration is null)
                    result.Add((JsonNode)occurrence.Location());
        return result;

        JsonArray FieldReferences(Site field) =>
            references.FindField(field.Owner.FileName, field.Name, includeDeclaration ? field.Location() : null);

        JsonArray ConstructorReferences(Site declared) =>
            DeclarationsComplete && declared.Shape is { } shape
                ? references.FindConstructors(declared.Owner.FileName, shape, includeDeclaration ? declared.Location() : null)
                : [];
    }

    internal bool Contains(string file) => _documents.ContainsKey(file);

    internal JsonArray Symbols(string file, string uri, bool hierarchical)
    {
        var document = _documents[file];
        return document.Symbols.Convert(uri, document.Positions, hierarchical);
    }

    internal JsonObject? Hover(string file, int line, int character, bool markdown, ReferenceIndex? references)
    {
        var document = _documents[file];
        if (
            references is not null
            && document.FieldAt(line, character) is { } field
            && Hovers.DescribeField(document.FileName, field.Name, references, markdown) is { } description
        )
            return DocumentHover.Result(description, markdown, document.Positions.Range(field.Name));
        // A functor can spell the name of a different mapping. Use its own validated declaration.
        if (document.FunctorAt(line, character) is { Shape: { } mapping } functor && _records.ContainsKey(mapping))
            return RecordHover(mapping, document.Positions, functor.Name, markdown, references);
        if (document.At(line, character) is not { } site || Resolve(document, site.Key)?.Shape is not { } shape)
            return null;
        return RecordHover(shape, document.Positions, site.Name, markdown, references);
    }

    private JsonObject RecordHover(
        ImportType shape,
        SourcePositions positions,
        SourceSpan name,
        bool markdown,
        ReferenceIndex? references
    )
    {
        var counts = RecordCounts(shape, references, "\n");
        return DocumentHover.Result(Hovers.Describe(shape, markdown, counts), markdown, positions.Range(name));
    }

    // Only validated named records have a declaration shared by the mapping and constructor indexes.
    private string? RecordCounts(ImportType? shape, ReferenceIndex? references, string separator) =>
        references is not null && shape is not null && _records.TryGetValue(shape, out var site)
            ? $"{ReferenceCount(site.RecordUseCount)}{separator}{ConstructorUseCount(references.ConstructorCount(shape))}"
            : null;

    private Site? RenameOrigin(string file, int line, int character)
    {
        if (!DeclarationsComplete || _documents[file].At(line, character) is not { } site)
            return null;
        return Resolve(site.Owner, site.Key) is { Owner.Shared: true } ? site : null;
    }

    internal JsonObject? PrepareRename(string file, int line, int character) =>
        RenameOrigin(file, line, character) is { } origin
            ? new JsonObject { ["range"] = origin.Owner.Positions.Range(origin.Name), ["placeholder"] = origin.Key }
            : null;

    internal JsonObject Rename(
        IReadOnlyDictionary<string, DocumentSnapshot> documents,
        string file,
        int line,
        int character,
        string newName
    )
    {
        if (!DeclarationsComplete)
            throw new AnalysisRequestException(
                "Resolve incomplete or invalid project contracts and mappings before renaming a record."
            );
        if (RenameOrigin(file, line, character) is not { } origin)
            throw new AnalysisRequestException("Select a shared record declaration or a reference to it.");
        if (!ContractMappingReader.IsName(newName))
            throw new AnalysisRequestException(
                -32602,
                "Enter a record identifier without quotes, starting with a letter or underscore."
            );
        if (newName == origin.Key)
            return DocumentRename.EmptyEdit();

        // A shared name enters every contract, including contracts that never used the old name.
        if (_shared.ContainsKey(newName) || _documents.Values.Any(document => document.Local.ContainsKey(newName)))
            throw new AnalysisRequestException($"Record mapping '{newName}' is already declared in the selected project.");

        return DocumentRename.WorkspaceEdit(
            documents,
            _shared[origin.Key]!.References.Select(site => (site.Owner.FileName, site.Name)),
            path => _documents[path].Positions,
            AtomText(newName)
        );
    }

    internal static string AtomText(string key) => char.IsLower(key[0]) ? key : $"'{key}'";

    internal JsonArray? Completion(string file, int line, int character, ReferenceIndex? references)
    {
        if (!_documents.TryGetValue(file, out var document))
            return null;
        if (document.Positions.Offset(line, character) is not { } offset || document.Lexical.At(offset) is not { } prefix)
            return [];

        var context = ContractCompletion.Context(document.Lexical.Tokens, prefix, document.Shared);
        if (context == ContractCompletion.Kind.Directive)
            return ContractCompletion.Directives(prefix, document.Positions, document.Shared, Modern);
        if (!Modern || context != ContractCompletion.Kind.Record)
            return [];

        JsonArray items = [];
        foreach (var key in _shared.Keys.Concat(document.Local.Keys).Order(StringComparer.Ordinal))
        {
            if (!key.StartsWith(prefix.Text, StringComparison.Ordinal) || Resolve(document, key) is not { } site)
                continue;
            if (
                site.Owner == document
                && site.Declaration is { } range
                && offset >= range.Start
                && offset < range.Start + range.Length
            )
                continue;
            var name = AtomText(key);
            var detail = (site.Owner.Shared ? "Shared record " : "Local record ") + site.Type;
            if (RecordCounts(site.Shape, references, " · ") is { } counts)
                detail += " · " + counts;
            var preview = site.Shape is { } shape ? Hovers.Describe(shape, markdown: false, counts: null) : null;
            var item = DocumentCompletion.Item(key, name, 22, detail, preview, document.Positions, prefix.Range);
            item["filterText"] = key;
            items.Add((JsonNode)item);
        }
        return items;
    }
}
