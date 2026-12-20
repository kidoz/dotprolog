using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

/// <summary>Resolves one scope of CLR shapes, either a shared set or a single contract.</summary>
internal sealed class ContractMappingReader(
    List<Diagnostic> diagnostics,
    string? fileName,
    SharedRecordMappings? shared = null,
    Action<ImportType, string, IReadOnlyList<SourceSpan>>? recordFields = null
)
{
    private const int MaxDepth = 8;
    private const int MaxExpansion = 1_048_576;
    private string? _currentFile = fileName;
    private readonly Dictionary<string, (CompoundTerm Term, string? File)> _declarations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImportType> _resolved = new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, ImportType> Resolved => _resolved;
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private long _remaining = MaxExpansion;

    internal bool Collect(IReadOnlyList<SyntaxTerm> clauses, string? path, bool sharedFile)
    {
        _currentFile = path;
        foreach (var clause in clauses)
        {
            if (clause is not CompoundTerm { Name: ":-", Arguments: [CompoundTerm { Name: "clr_record" } declaration] })
            {
                if (!sharedFile)
                    continue;
                Error(
                    CodeGenDiagnosticIds.InvalidMappingFile,
                    "A shared mapping file accepts only clr_record/4 directives.",
                    clause
                );
                return false;
            }
            if (declaration.Arguments is not [AtomTerm name, AtomTerm, AtomTerm, _] || !IsName(name.Name))
            {
                Error(
                    CodeGenDiagnosticIds.InvalidRecordDeclaration,
                    "Expected clr_record(Name, 'Namespace.Type', Functor, Fields) with a simple identifier as Name.",
                    declaration
                );
                return false;
            }
            if (shared is not null && shared.Records.TryGetValue(name.Name, out var existing))
            {
                Error(
                    CodeGenDiagnosticIds.InvalidRecordDeclaration,
                    $"Record mapping '{name.Name}' is already declared in shared file '{existing.File}'.",
                    name
                );
                return false;
            }
            if (!_declarations.TryAdd(name.Name, (declaration, path)))
            {
                var previous = _declarations[name.Name];
                Error(
                    CodeGenDiagnosticIds.InvalidRecordDeclaration,
                    $"Record mapping '{name.Name}' is already declared in '{previous.File}' at line {previous.Term.Span.Line}.",
                    name
                );
                return false;
            }
        }

        return true;
    }

    // Resolve unused definitions too. A bad declaration must fail lint independently of its callers.
    internal bool ResolveDeclarations()
    {
        foreach (var (name, declaration) in _declarations)
            if (Resolve(name, declaration.Term, 0) is null)
                return false;
        return true;
    }

    internal IReadOnlyDictionary<string, (ImportType Type, string? File)> SharedRecords() =>
        _resolved.ToDictionary(pair => pair.Key, pair => (pair.Value, _declarations[pair.Key].File), StringComparer.Ordinal);

    internal ImportType? Read(SyntaxTerm term, int depth, string diagnosticId)
    {
        var before = diagnostics.Count;
        var shape = ReadShape(term, depth);
        if (shape is null && diagnostics.Count == before)
            Error(
                diagnosticId,
                diagnosticId == CodeGenDiagnosticIds.UnknownType
                    ? "Expected record(Name) or record(Type, Functor, Fields) with 1 to 255 distinct field(Property, T) entries and at most eight nesting layers."
                    : "Expected a numeric type (sbyte, byte, int16, uint16, int32, uint32, integer, uint64, single, float, decimal), guid, date_only, time_only, date_time_offset, time_span, boolean, atom, string, list(T), array(T), record(Name) or record(Type, Functor, Fields). Use 1 to 255 distinct field(Property, T) entries and at most eight nesting layers.",
                term
            );
        return shape;
    }

    private ImportType? ReadReference(SyntaxTerm term, int depth)
    {
        if (term is not AtomTerm name || !IsName(name.Name))
            return Error(
                CodeGenDiagnosticIds.InvalidRecordReference,
                "Expected record(Name) with a simple identifier as Name.",
                term
            );

        var mapping = Resolve(name.Name, name, depth);
        if (mapping is null)
            return null;
        // Count each use in an import or export once. Nested declarations are
        // already included in the resolved descriptor length of their parent.
        if (_active.Count == 0)
        {
            _remaining -= mapping.DescriptorLength;
            if (_remaining < 0)
                return Error(
                    CodeGenDiagnosticIds.InvalidRecordReference,
                    "Named record references expand beyond 1,048,576 descriptor characters in this contract.",
                    term
                );
        }
        return mapping;
    }

    private ImportType? Resolve(string name, SyntaxTerm site, int depth)
    {
        if (shared is not null && shared.Records.TryGetValue(name, out var entry))
            return depth + entry.Type.Depth <= MaxDepth ? entry.Type : TooDeep(name, site);

        if (!_declarations.TryGetValue(name, out var declaration))
            return Error(
                CodeGenDiagnosticIds.InvalidRecordReference,
                $"Unknown record mapping '{name}'. Declare it with clr_record/4 in this scope.",
                site
            );
        if (_active.Contains(name))
            return Error(CodeGenDiagnosticIds.InvalidRecordReference, $"Cyclic reference to record mapping '{name}'.", site);
        if (depth >= MaxDepth)
            return TooDeep(name, site);

        if (!_resolved.TryGetValue(name, out var shape))
        {
            _active.Add(name);
            var before = diagnostics.Count;
            var args = declaration.Term.Arguments;
            // Each nested reference may switch files. Keep errors attached to its own declaration.
            var caller = _currentFile;
            _currentFile = declaration.File;
            shape = ReadRecordType(((AtomTerm)args[1]).Name, ((AtomTerm)args[2]).Name, args[3], depth + 1, name);
            _active.Remove(name);
            if (shape is null)
            {
                if (diagnostics.Count == before)
                    Error(
                        CodeGenDiagnosticIds.InvalidRecordDeclaration,
                        $"Invalid mapping '{name}'. Use a qualified CLR type, a simple functor and 1 to 255 distinct field(Property, Type) entries within eight nesting layers.",
                        declaration.Term
                    );
                return null;
            }
            if (shape.DescriptorLength > MaxExpansion)
                return Error(
                    CodeGenDiagnosticIds.InvalidRecordReference,
                    $"Record mapping '{name}' expands beyond 1,048,576 descriptor characters.",
                    declaration.Term
                );
            _currentFile = caller;
            _resolved.Add(name, shape);
        }
        // A previously resolved mapping may be referenced under more collections.
        return depth + shape.Depth <= MaxDepth ? shape : TooDeep(name, site);
    }

    private ImportType? TooDeep(string name, SyntaxTerm term) =>
        Error(
            CodeGenDiagnosticIds.InvalidRecordReference,
            $"Record mapping '{name}' exceeds the limit of eight nesting layers here.",
            term
        );

    private ImportType? Error(string id, string message, SyntaxTerm term)
    {
        diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, term.Span, _currentFile));
        return null;
    }

    private ImportType? ReadShape(SyntaxTerm term, int depth) =>
        term switch
        {
            AtomTerm { Name: "sbyte" } => ImportType.SByte,
            AtomTerm { Name: "byte" } => ImportType.Byte,
            AtomTerm { Name: "int16" } => ImportType.Int16,
            AtomTerm { Name: "uint16" } => ImportType.UInt16,
            AtomTerm { Name: "uint32" } => ImportType.UInt32,
            AtomTerm { Name: "uint64" } => ImportType.UInt64,
            AtomTerm { Name: "single" } => ImportType.Single,
            AtomTerm { Name: "decimal" } => ImportType.Decimal,
            AtomTerm { Name: "guid" } => ImportType.Guid,
            AtomTerm { Name: "date_only" } => ImportType.DateOnly,
            AtomTerm { Name: "time_only" } => ImportType.TimeOnly,
            AtomTerm { Name: "date_time_offset" } => ImportType.DateTimeOffset,
            AtomTerm { Name: "time_span" } => ImportType.TimeSpan,
            AtomTerm { Name: "int32" } => ImportType.Int32,
            AtomTerm { Name: "integer" } => ImportType.Int64,
            AtomTerm { Name: "float" } => ImportType.Double,
            AtomTerm { Name: "boolean" } => ImportType.Boolean,
            AtomTerm { Name: "atom" } => ImportType.Atom,
            AtomTerm { Name: "string" } => ImportType.String,
            CompoundTerm { Name: "record", Arguments: [var name] } => ReadReference(name, depth),
            CompoundTerm { Name: "record", Arguments: [AtomTerm type, AtomTerm functor, var fields] } when depth < MaxDepth =>
                ReadRecordType(type.Name, functor.Name, fields, depth + 1),
            CompoundTerm { Name: "list" or "array", Arguments: [var item] } collection
                when depth < MaxDepth && ReadShape(item, depth + 1) is { } element => collection.Name == "list"
                ? ImportType.List(element)
                : ImportType.Array(element),
            _ => null,
        };

    private ImportType? ReadRecordType(string type, string functor, SyntaxTerm fields, int depth, string? mappingName = null)
    {
        if (!type.Contains('.') || !SyntaxFacts.IsDottedIdentifierSequence(type) || !IsName(functor))
            return null;

        HashSet<string> properties = new(StringComparer.Ordinal);
        List<(string, ImportType)> mapping = [];
        // Only the editor needs property-token spans. Keep source paths out of the CLR descriptor.
        List<SourceSpan>? spans = recordFields is null ? null : [];
        while (fields is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
        {
            if (
                mapping.Count >= 255
                || head is not CompoundTerm { Name: "field", Arguments: [AtomTerm property, var fieldType] }
                || !IsName(property.Name)
                || !properties.Add(property.Name)
                || ReadShape(fieldType, depth) is not { } field
            )
                return null;
            mapping.Add((property.Name, field));
            spans?.Add(property.Span);
            fields = tail;
        }
        if (fields is not AtomTerm { Name: "[]" } || mapping.Count == 0)
            return null;
        var shape = ImportType.Record(type, functor, mapping.AsReadOnly());
        if (mappingName is not null)
            shape = shape with { MappingName = mappingName };
        if (spans is not null && _currentFile is { } file)
            recordFields!(shape, file, spans);
        return shape;
    }

    internal static bool IsName(string name) => SyntaxFacts.IsIdentifier(name) || SyntaxFacts.IsKeyword(name);
}
