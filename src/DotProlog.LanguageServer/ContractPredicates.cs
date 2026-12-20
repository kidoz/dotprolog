using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Collected only from paired contracts accepted by ContractReader in this project snapshot.
internal sealed class ContractPredicates
{
    // Foreign predicates have project scope. Their identity also includes the physical declaration.
    internal const string ForeignModule = "\0clr";

    internal sealed record Parameter(string Label, string Documentation, ImportType Type);

    internal sealed record Binding(
        PrologDefinitionSite Site,
        string Description,
        string? ImportSignature = null,
        IReadOnlyList<Parameter>? Parameters = null,
        ContractExport? Export = null
    );

    private readonly Dictionary<PredicateIndicator, PrologSourceSymbol?> _imports = [];
    private readonly Dictionary<PredicateIndicator, ContractImport?> _methods = [];
    private readonly List<(
        string Source,
        PrologSourceSymbol Declaration,
        ModuleContract Module,
        ContractExport Export
    )> _exports = [];

    internal IReadOnlyDictionary<PredicateIndicator, PrologSourceSymbol?> Imports => _imports;

    internal IReadOnlyDictionary<PredicateIndicator, ContractImport?> Methods => _methods;

    internal Dictionary<ImportType, (string File, IReadOnlyList<SourceSpan> Names)> FieldSources { get; } =
        new(ReferenceEqualityComparer.Instance);

    internal void RecordFields(ImportType shape, string file, IReadOnlyList<SourceSpan> names) =>
        FieldSources.Add(shape, (file, names));

    internal IEnumerable<(string Source, ContractExport Method)> Exports => _exports.Select(item => (item.Source, item.Export));

    internal void AddSelection(ClrSelection selection, ContractImport method)
    {
        var key = new PredicateIndicator(method.PredicateName, method.Signature.Count);
        var declaration = new PrologSourceSymbol(
            selection.Path,
            ForeignModule,
            key.Name,
            key.Arity,
            false,
            method.Span,
            method.Span
        );
        if (!_imports.TryAdd(key, declaration))
            _imports[key] = null;
        _methods[key] = _imports[key] is null ? null : method;
    }

    internal void Add(string path, string source, ParseResult parsed, ModuleContract contract, CancellationToken token)
    {
        // ContractReader preserves the order of each directive kind. Multiple exports
        // can have the same indicator but different modes and generated method names.
        var exportIndex = 0;
        var importIndex = 0;
        foreach (var clause in parsed.Clauses)
        {
            token.ThrowIfCancellationRequested();
            if (clause is not CompoundTerm { Name: ":-", Arguments: [CompoundTerm directive] })
                continue;
            var indicator = directive switch
            {
                { Name: "clr_import", Arity: 4 } => directive.Arguments[2],
                { Name: "clr_export", Arity: 3 or 4 } => directive.Arguments[0],
                _ => null,
            };
            if (indicator is not CompoundTerm { Name: "/", Arguments: [AtomTerm name, IntegerTerm arity] })
                continue;

            var key = new PredicateIndicator(name.Name, (int)arity.Value);
            var declaration = new PrologSourceSymbol(path, ForeignModule, key.Name, key.Arity, false, clause.Span, name.Span);
            if (directive.Name == "clr_export")
                _exports.Add((source, declaration, contract, contract.Exports[exportIndex++]));
            else
            {
                var method = contract.Imports[importIndex++];
                if (!_imports.TryAdd(key, declaration))
                    _imports[key] = null;
                _methods[key] = _imports[key] is null ? null : method;
            }
        }
    }

    internal IEnumerable<Binding> Declarations(
        PrologLintProgramModel model,
        IReadOnlyList<PrologLintSource> units,
        IReadOnlyList<PrologDefinitionSite> definitions,
        ContractHover hover,
        CancellationToken token
    )
    {
        foreach (var (key, import) in _imports)
        {
            token.ThrowIfCancellationRequested();
            if (import is null)
                continue;
            var site = new PrologDefinitionSite(
                import.FileName,
                import.SelectionRange,
                import.Module,
                import.Name,
                import.Arity,
                [import],
                0
            )
            {
                IsDeclaration = true,
            };
            yield return hover.DescribeImport(site, _methods[key]!);
        }
        if (_exports.Count == 0)
            yield break;

        // A CLR type name does not identify a Prolog module. Use the paired compilation
        // unit's clause contexts, including physical includes, to select the source identity.
        var roots = new Dictionary<int, string>();
        foreach (var unit in units)
        foreach (var clause in unit.Clauses)
        {
            token.ThrowIfCancellationRequested();
            roots[model.ContextOf(clause)] = unit.FileName;
        }
        var heads = definitions.Where(site => site.IsDefinition).ToLookup(site => (roots[site.Context], site.Name, site.Arity));
        foreach (var (source, export, module, method) in _exports)
        {
            token.ThrowIfCancellationRequested();
            var matches = heads[(source, export.Name, export.Arity)];
            if (matches.FirstOrDefault() is not { } head || matches.Any(site => site.Module != head.Module))
                continue;
            var declaration = head with
            {
                FileName = export.FileName,
                Range = export.SelectionRange,
                Context = 0,
                IsDefinition = false,
                IsDeclaration = true,
            };
            yield return new Binding(declaration, hover.DescribeExport(declaration, module, method), Export: method);
        }
    }
}
