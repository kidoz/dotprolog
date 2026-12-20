using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// What each loaded module exports, what each imports, and which of a predicate's arguments are
/// goals. This outlives a single load, because a module compiled now may be imported later.
/// </summary>
/// <remarks>
/// A predicate <c>p/1</c> defined in module <c>m</c> uses an encoded compiled key distinct from
/// source atom text. Ordinary machine dispatch stays module-unaware; resolution is a rewrite
/// performed while loading.
/// </remarks>
public sealed class ModuleTable
{
    /// <summary>The module a file with no <c>:- module/2</c> declaration belongs to.</summary>
    public const string UserModule = "user";

    /// <summary>An argument that is not a goal.</summary>
    public const int OrdinaryArgument = -1;

    /// <summary>An argument that is a clause: a head, or a head and a body.</summary>
    public const int ClauseArgument = -2;

    /// <summary>An argument that is a clause head on its own.</summary>
    public const int HeadArgument = -3;

    private readonly Dictionary<string, HashSet<PredicateIndicator>> _exports = new(StringComparer.Ordinal);

    // The constructor registers 54 predefined metapredicates.
    private readonly Dictionary<PredicateIndicator, int[]> _metaArguments = new(54);
    private readonly Dictionary<(string Module, PredicateIndicator Predicate), int[]> _moduleMetaArguments = [];
    private readonly Dictionary<string, string> _loaded = new(StringComparer.Ordinal);

    // Definitions published by each named text, including an interrupted prefix.
    // An entry address distinguishes a static definition superseded by another file.
    internal Dictionary<string, Dictionary<int, int>> SourceDefinitions { get; } = new(StringComparer.Ordinal);

    // A compiled prefix can precede the clauses supplied by runtime consultation.
    private readonly Dictionary<MultifileKey, int?> _multifile = [];
    private readonly Dictionary<MultifileKey, List<Contribution>> _multifileClauses = [];

    /// <summary>Creates a table holding the meta-predicates every program starts with.</summary>
    public ModuleTable(ModuleCatalog? catalog = null)
    {
        Catalog = catalog ?? new ModuleCatalog();
        // Which arguments of a predicate are goals, and how many arguments each will gain before it
        // is called. Zero means the argument is called as it stands; a positive number means it is a
        // closure that call/N will extend, so it has to carry its module with it rather than being
        // resolved here.
        DeclareMeta("^", 2, [(1, 0)]);
        DeclareMeta("findall", 3, [(1, 0)]);
        DeclareMeta("findall", 4, [(1, 0)]);
        DeclareMeta("bagof", 3, [(1, 0)]);
        DeclareMeta("setof", 3, [(1, 0)]);
        DeclareMeta("aggregate_all", 3, [(1, 0)]);
        DeclareMeta("aggregate_all", 4, [(2, 0)]);
        DeclareMeta("aggregate", 3, [(1, 0)]);
        DeclareMeta("aggregate", 4, [(2, 0)]);
        DeclareMeta("forall", 2, [(0, 0), (1, 0)]);
        DeclareMeta("once", 1, [(0, 0)]);
        DeclareMeta("ignore", 1, [(0, 0)]);
        DeclareMeta("setup_call_cleanup", 3, [(0, 0), (1, 0), (2, 0)]);
        DeclareMeta("call_cleanup", 2, [(0, 0), (1, 0)]);
        DeclareMeta("not", 1, [(0, 0)]);
        DeclareMeta("catch", 3, [(0, 0), (2, 0)]);
        DeclareMeta("with_output_to", 2, [(1, 0)]);
        DeclareMeta("call", 1, [(0, 0)]);
        DeclareMeta("initialization", 2, [(0, 0)]);
        DeclareMeta("freeze", 2, [(1, 0)]);
        DeclareMeta("call_nth", 2, [(0, 0)]);
        DeclareMeta("countall", 2, [(0, 0)]);

        // The database predicates take clauses rather than goals, and a clause names a predicate
        // just as much as a call does: assertz(fact(x)) inside a module is that module's fact/1.
        DeclareMeta("assert", 1, [(0, ClauseArgument)]);
        DeclareMeta("asserta", 1, [(0, ClauseArgument)]);
        DeclareMeta("assertz", 1, [(0, ClauseArgument)]);
        DeclareMeta("retract", 1, [(0, ClauseArgument)]);
        DeclareMeta("retractall", 1, [(0, HeadArgument)]);
        DeclareMeta("clause", 2, [(0, HeadArgument)]);

        for (var extra = 1; extra <= 7; extra++)
        {
            DeclareMeta("call", extra + 1, [(0, extra)]);
        }

        for (var lists = 1; lists <= 7; lists++)
        {
            DeclareMeta("maplist", lists + 1, [(0, lists)]);
        }

        DeclareMeta("foldl", 4, [(0, 3)]);
        DeclareMeta("foldl", 5, [(0, 4)]);
        DeclareMeta("foldl", 6, [(0, 5)]);
        DeclareMeta("map_assoc", 2, [(0, 1)]);
        DeclareMeta("map_assoc", 3, [(0, 2)]);
        DeclareMeta("include", 3, [(0, 1)]);
        DeclareMeta("exclude", 3, [(0, 1)]);
        DeclareMeta("partition", 4, [(0, 1)]);
        DeclareMeta("predsort", 3, [(0, 3)]);
        DeclareMeta("phrase", 2, [(0, 2)]);
        DeclareMeta("phrase", 3, [(0, 2)]);
        DeclareMeta("predicate_property", 2, [(0, HeadArgument)]);
    }

    /// <summary>The runtime-visible catalog populated alongside compiler resolution tables.</summary>
    public ModuleCatalog Catalog { get; }

    internal bool UserTextPrepared { get; set; }

    internal ModuleTable CopyForPreparation(ModuleCatalog catalog)
    {
        var copy = new ModuleTable(catalog) { UserTextPrepared = UserTextPrepared };
        foreach (var module in Catalog.Definitions)
            module.CopyDeclarationsTo(catalog.Declare(module.Name));
        copy._moduleMetaArguments.EnsureCapacity(_moduleMetaArguments.Count);
        foreach (var (key, modes) in _moduleMetaArguments)
            copy._moduleMetaArguments.Add(key, modes);
        copy._loaded.EnsureCapacity(_loaded.Count);
        foreach (var (path, module) in _loaded)
            copy._loaded.Add(path, module);
        copy._multifile.EnsureCapacity(_multifile.Count);
        foreach (var key in _multifile.Keys)
            copy._multifile.Add(key, null);
        return copy;
    }

    /// <summary>Records that <paramref name="module"/> exports <paramref name="exports"/>.</summary>
    public void Declare(string module, IEnumerable<PredicateIndicator> exports)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(exports);

        if (!_exports.TryGetValue(module, out var set))
        {
            set = [];
            _exports[module] = set;
        }

        var definition = Catalog.Declare(module);
        foreach (var export in exports)
        {
            set.Add(export);
            definition.Predicate(ToRuntime(export)).Exported = true;
        }
    }

    /// <summary>Whether <paramref name="module"/> exports <paramref name="predicate"/>.</summary>
    public bool Exports(string module, PredicateIndicator predicate) =>
        (_exports.TryGetValue(module, out var set) && set.Contains(predicate))
        || (
            Catalog.TryGet(module, out var definition)
            && definition!.TryPredicate(ToRuntime(predicate), out var metadata)
            && metadata!.Exported
        );

    /// <summary>What <paramref name="module"/> exports, or nothing if it declared no module.</summary>
    public IReadOnlyCollection<PredicateIndicator> ExportsOf(string module)
    {
        HashSet<PredicateIndicator> exports = _exports.TryGetValue(module, out var declared) ? [.. declared] : [];
        if (Catalog.TryGet(module, out var definition))
        {
            exports.UnionWith(
                definition!.Predicates.Where(predicate => predicate.Exported).Select(predicate => ToCompiler(predicate.Indicator))
            );
        }

        return exports;
    }

    internal readonly record struct Reexport(string Importer, string Source, HashSet<PredicateIndicator>? Selection);

    // Determine which names can flow through the interfaces before binding imports in
    // declaration order. Each (module, predicate) enters the queue once, even in a cycle.
    internal Dictionary<string, HashSet<PredicateIndicator>> PrepareReexports(IEnumerable<Reexport> requests)
    {
        var ordered = requests.ToArray();
        var clients = ordered.ToLookup(request => request.Source, StringComparer.Ordinal);
        Dictionary<(string Module, PredicateIndicator Predicate), string> routes = [];
        Dictionary<string, HashSet<PredicateIndicator>> available = new(StringComparer.Ordinal);
        Queue<(string Module, PredicateIndicator Predicate)> pending = new();
        foreach (var group in clients)
        {
            var exports = available[group.Key] = [.. ExportsOf(group.Key)];
            foreach (var predicate in exports)
            {
                pending.Enqueue((group.Key, predicate));
            }
        }

        while (pending.TryDequeue(out var item))
        {
            foreach (var request in clients[item.Module])
            {
                if (
                    request.Selection?.Contains(item.Predicate) == false
                    || Defines(request.Importer, item.Predicate)
                    || (ImportedFrom(request.Importer, item.Predicate) is { } existing && existing != item.Module)
                )
                {
                    continue;
                }

                if (!available.TryGetValue(request.Importer, out var exports))
                {
                    available[request.Importer] = exports = [.. ExportsOf(request.Importer)];
                }

                if (exports.Add(item.Predicate))
                {
                    routes.Add((request.Importer, item.Predicate), item.Module);
                    pending.Enqueue((request.Importer, item.Predicate));
                }
            }
        }

        BindReexportRoutes(ordered, available, routes);
        return available;
    }

    private void BindReexportRoutes(
        Reexport[] ordered,
        Dictionary<string, HashSet<PredicateIndicator>> available,
        Dictionary<(string Module, PredicateIndicator Predicate), string> routes
    )
    {
        // The first discovery gives each name a finite route to an export. Prefer
        // declaration order where it doesn't turn that route into a cycle.
        HashSet<(string Module, PredicateIndicator Predicate)> chosen = [];
        foreach (var request in ordered)
        {
            foreach (var predicate in request.Selection ?? available[request.Source])
            {
                var key = (request.Importer, predicate);
                if (
                    !routes.TryGetValue(key, out var route)
                    || chosen.Contains(key)
                    || !available[request.Source].Contains(predicate)
                )
                {
                    continue;
                }

                if (route != request.Source)
                {
                    var current = request.Source;
                    while (current != request.Importer && routes.TryGetValue((current, predicate), out var next))
                    {
                        current = next;
                    }
                    if (current == request.Importer)
                    {
                        continue;
                    }
                    routes[key] = request.Source;
                }
                chosen.Add(key);
            }
        }

        // All primary paths must exist before a second source can be compared with the first.
        foreach (var (key, source) in routes)
        {
            _ = TryImport(key.Module, key.Predicate, source, out _);
        }
    }

    /// <summary>
    /// Records that <paramref name="importer"/> takes <paramref name="predicate"/> from
    /// <paramref name="from"/>, unless the name already refers to another procedure.
    /// </summary>
    public bool TryImport(string importer, PredicateIndicator predicate, string from, out string? conflictingModule) =>
        TryImport(importer, predicate, from, isoImport: false, out conflictingModule);

    internal bool TryImport(
        string importer,
        PredicateIndicator predicate,
        string from,
        bool isoImport,
        out string? conflictingModule
    )
    {
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(from);

        // Generated programs install their bindings directly in the runtime catalog.
        if (Defines(importer, predicate) && ImportedFrom(importer, predicate) is null)
        {
            conflictingModule = importer;
            return false;
        }

        return Catalog.Declare(importer).TryImport(ToRuntime(predicate), from, isoImport, out conflictingModule);
    }

    /// <summary>The immediate source used to call <paramref name="predicate"/> in <paramref name="importer"/>, if any.</summary>
    public string? ImportedFrom(string importer, PredicateIndicator predicate) =>
        Catalog.TryGet(importer, out var definition) ? definition!.Imports.GetValueOrDefault(ToRuntime(predicate)) : null;

    internal IEnumerable<string> ImportSources(string importer, PredicateIndicator predicate) =>
        Catalog.TryGet(importer, out var definition) ? definition!.ImportSources(ToRuntime(predicate)) : [];

    /// <summary>Follows reexports to the module that contains the procedure's clauses.</summary>
    public string? DefiningModuleOf(string importer, PredicateIndicator predicate) =>
        ImportedFrom(importer, predicate) is { } source ? Catalog.FollowImports(source, ToRuntime(predicate), out _) : null;

    /// <summary>Declares which arguments of a predicate are goals.</summary>
    /// <param name="name">Predicate name.</param>
    /// <param name="arity">Predicate arity.</param>
    /// <param name="arguments">Zero-based argument positions, each with the arguments it will gain.</param>
    public void DeclareMeta(string name, int arity, IReadOnlyList<(int Position, int Extra)> arguments)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);

        _metaArguments[new PredicateIndicator(name, arity)] = ArgumentModes(arity, arguments);
    }

    private static int[] ArgumentModes(int arity, IReadOnlyList<(int Position, int Extra)> arguments)
    {
        var positions = new int[arity];
        Array.Fill(positions, OrdinaryArgument);
        for (var i = 0; i < arguments.Count; i++)
        {
            var (position, extra) = arguments[i];
            if (position >= 0 && position < arity)
                positions[position] = extra;
        }

        return positions;
    }

    /// <summary>Declares a module-local metapredicate template.</summary>
    public void DeclareMeta(
        string module,
        string name,
        int arity,
        IReadOnlyList<(int Position, int Extra)> arguments,
        string template
    )
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(template);

        var indicator = new PredicateIndicator(name, arity);
        _moduleMetaArguments[(module, indicator)] = ArgumentModes(arity, arguments);
        Catalog.Declare(module).Predicate(ToRuntime(indicator)).MetapredicateTemplate = template;
    }

    /// <summary>
    /// For each argument of <paramref name="predicate"/>, how many arguments it will gain before
    /// being called, or -1 when it is not a goal. Null when the predicate is not a meta-predicate.
    /// </summary>
    public int[]? MetaArgumentsOf(PredicateIndicator predicate) =>
        _metaArguments.TryGetValue(predicate, out var positions) ? positions : null;

    /// <summary>Returns the module-local, imported, or predefined metapredicate template.</summary>
    public int[]? MetaArgumentsOf(string module, PredicateIndicator predicate) =>
        DeclaredMetaArgumentsOf(module, predicate) ?? MetaArgumentsOf(predicate);

    internal static bool IsGroupedCollector(PredicateIndicator predicate) =>
        predicate is { Name: "bagof" or "setof", Arity: 3 } or { Name: "aggregate", Arity: 3 or 4 };

    internal int[]? DeclaredMetaArgumentsOf(string module, PredicateIndicator predicate)
    {
        if (_moduleMetaArguments.TryGetValue((module, predicate), out var local))
        {
            return local;
        }

        if (
            Catalog.TryGet(module, out var localDefinition)
            && localDefinition!.TryPredicate(ToRuntime(predicate), out var localMetadata)
        )
        {
            if (localMetadata!.MetapredicateTemplate is string localTemplate)
            {
                return RuntimeMetaArguments(localTemplate);
            }

            if (localMetadata.Defined)
            {
                return null;
            }
        }

        var from = DefiningModuleOf(module, predicate);
        if (from is not null && _moduleMetaArguments.TryGetValue((from, predicate), out var imported))
        {
            return imported;
        }

        if (
            from is not null
            && Catalog.TryGet(from, out var importedDefinition)
            && importedDefinition!.TryPredicate(ToRuntime(predicate), out var importedMetadata)
            && importedMetadata!.MetapredicateTemplate is string importedTemplate
        )
        {
            return RuntimeMetaArguments(importedTemplate);
        }

        return null;
    }

    private static int[] RuntimeMetaArguments(string template) =>
        [.. template.Select(mode => mode == ':' ? 0 : OrdinaryArgument)];

    private static PredicateIndicator ToCompiler(ModulePredicateIndicator indicator) => new(indicator.Name, indicator.Arity);

    /// <summary>Records a procedure defined by a module.</summary>
    public void Define(string module, PredicateIndicator predicate) =>
        Catalog.Declare(module).Predicate(ToRuntime(predicate)).Defined = true;

    internal void DefineAll(string module, HashSet<PredicateIndicator> predicates)
    {
        if (predicates.Count == 0)
            return;

        var definition = Catalog.Declare(module);
        // A reload can redefine every predicate already in the catalog.
        definition.EnsurePredicateCapacity(predicates.Count);
        foreach (var predicate in predicates)
            definition.Predicate(ToRuntime(predicate)).Defined = true;
    }

    /// <summary>Whether a module contains or declares a local procedure.</summary>
    public bool Defines(string module, PredicateIndicator predicate) =>
        Catalog.TryGet(module, out var definition)
        && definition!.TryPredicate(ToRuntime(predicate), out var metadata)
        && metadata!.Defined;

    /// <summary>Marks a module procedure dynamic.</summary>
    public void DeclareDynamic(string module, PredicateIndicator predicate) =>
        Catalog.Declare(module).Predicate(ToRuntime(predicate)).Dynamic = true;

    /// <summary>
    /// Records that <paramref name="path"/> is being loaded, before it is, so that two files that
    /// use each other do not load forever.
    /// </summary>
    public void BeginLoad(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        RecordCanonicalLoad(SourcePath.Canonical(path), UserModule);
    }

    /// <summary>Records which module a loaded file declared.</summary>
    public void RecordLoad(string path, string module)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(module);
        RecordCanonicalLoad(SourcePath.Canonical(path), module);
    }

    internal void RecordCanonicalLoad(string canonicalPath, string module) => _loaded[canonicalPath] = module;

    /// <summary>The module a file declared, or null when the file has not been loaded.</summary>
    public string? LoadedModuleOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return LoadedModuleOf(new SourceFile(path));
    }

    internal string? LoadedModuleOf(SourceFile file) => _loaded.GetValueOrDefault(file.Canonical);

    /// <summary>Declares a predicate to accept static clauses from more than one source unit.</summary>
    public void DeclareMultifile(string module, PredicateIndicator predicate) => DeclareMultifile(module, predicate, null);

    internal void DeclareMultifile(string module, PredicateIndicator predicate, int? previous)
    {
        var metadata = Catalog.Declare(module).Predicate(ToRuntime(predicate));
        // A matching plain name may be an unrelated alias. Preserve an installed
        // entry only for a procedure already declared multifile by that module.
        var installed = metadata.Multifile && previous is int entry && BytecodeProgram.IsCompiledTarget(entry);
        _multifile.TryAdd(new MultifileKey(module, predicate), installed ? previous : null);
        metadata.Multifile = true;
    }

    /// <summary>Whether a predicate is a persistent static multifile predicate.</summary>
    public bool IsMultifile(string module, PredicateIndicator predicate) =>
        _multifile.ContainsKey(new MultifileKey(module, predicate));

    /// <summary>
    /// Appends clauses contributed by one source unit and returns every clause accumulated for the
    /// multifile predicate in load order.
    /// </summary>
    public IReadOnlyList<(SyntaxTerm Head, SyntaxTerm? Body)> AppendMultifileClauses(
        string module,
        PredicateIndicator predicate,
        IEnumerable<(SyntaxTerm Head, SyntaxTerm? Body)> clauses
    ) => AppendMultifileClauses(module, predicate, [.. clauses], null);

    // The catalog owns this snapshot. The loader can continue extending the
    // same predicate after a directive without changing earlier contributions.
    internal (SyntaxTerm Head, SyntaxTerm? Body)[] AppendMultifileClauses(
        string module,
        PredicateIndicator predicate,
        (SyntaxTerm Head, SyntaxTerm? Body)[] clauses,
        DynamicClauseSource? source
    )
    {
        var key = new MultifileKey(module, predicate);
        if (!_multifileClauses.TryGetValue(key, out var accumulated))
        {
            accumulated = [];
            _multifileClauses[key] = accumulated;
        }

        if (source is not null)
        {
            accumulated.RemoveAll(part => part.Source == source && !ReferenceEquals(part.Source, source));
        }
        accumulated.Add(new Contribution(source, clauses));
        return [.. accumulated.SelectMany(part => part.Clauses)];
    }

    internal int? CompiledMultifileEntry(string module, PredicateIndicator predicate) =>
        _multifile.GetValueOrDefault(new MultifileKey(module, predicate));

    /// <summary>The compiled key of <paramref name="predicate"/> inside <paramref name="module"/>.</summary>
    public static string QualifiedName(string module, string predicate) => ModuleProcedureName.For(module, predicate);

    private static ModulePredicateIndicator ToRuntime(PredicateIndicator predicate) => new(predicate.Name, predicate.Arity);

    private sealed record Contribution(DynamicClauseSource? Source, (SyntaxTerm Head, SyntaxTerm? Body)[] Clauses);

    private readonly record struct MultifileKey(string Module, PredicateIndicator Predicate);
}

/// <summary>A predicate named by its name and arity.</summary>
/// <param name="Name">Predicate name.</param>
/// <param name="Arity">Number of arguments.</param>
public readonly record struct PredicateIndicator(string Name, int Arity)
{
    /// <inheritdoc />
    public override string ToString() => $"{Name}/{Arity.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}
