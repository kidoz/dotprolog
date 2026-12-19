using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>A non-executing view of the modules, declarations, and clauses supplied for linting.</summary>
internal sealed class PrologLintProgramModel
{
    private readonly Dictionary<string, string?> _moduleByPath;
    private readonly Dictionary<SyntaxTerm, (int Scope, PrologLanguageMode? Mode)> _scopeByClause = new(
        ReferenceEqualityComparer.Instance
    );
    private readonly HashSet<string> _unresolvedImportModules = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unboundedImports = new(StringComparer.Ordinal);
    private readonly HashSet<(string Module, PredicateIndicator Predicate)> _unresolvedImportPredicates = [];
    private readonly HashSet<(string Module, PredicateIndicator Predicate)> _ordinary = [];
    private readonly HashSet<(string Module, PredicateIndicator Predicate)> _nonterminals = [];
    private readonly HashSet<(string Module, PredicateIndicator Predicate)> _dynamicOrMultifile = [];
    private readonly HashSet<string> _effectfulModules = new(StringComparer.Ordinal);
    private readonly HashSet<(string Importer, string SourceModule, PredicateIndicator Indicator)> _localImportShadows = [];
    private readonly HashSet<(string Importer, string SourceModule, PredicateIndicator Indicator)> _missingExports = [];
    private readonly HashSet<string> _incompleteExportModules = new(StringComparer.Ordinal);
    private readonly HashSet<(string Module, PredicateIndicator Predicate)> _incompleteExportPredicates = [];

    private PrologLintProgramModel(IReadOnlyList<PrologLintSource> sources)
    {
        Sources = sources;
        _moduleByPath = new Dictionary<string, string?>(PathComparer);
        Modules = new ModuleTable();
        Modules.Catalog.Declare(ModuleTable.UserModule);
    }

    internal IReadOnlyList<PrologLintSource> Sources { get; }

    internal int ContextOf(SyntaxTerm clause) =>
        _scopeByClause.TryGetValue(clause, out var index) ? ModuleScopes[index.Scope].Context : 0;

    internal string ModuleOf(SyntaxTerm clause) =>
        _scopeByClause.TryGetValue(clause, out var index) ? ModuleScopes[index.Scope].Module : ModuleTable.UserModule;

    internal PrologLanguageMode? ModeOf(SyntaxTerm clause) => _scopeByClause.GetValueOrDefault(clause).Mode;

    internal bool HasUnresolvedImports => _unresolvedImportModules.Count > 0 || _unresolvedImportPredicates.Count > 0;
    internal IReadOnlySet<PredicateIndicator>? ForeignPredicates { get; set; }
    internal ModuleTable Modules { get; }
    internal List<ClauseContext> Clauses { get; } = [];
    internal List<DeclarationSite> Declarations { get; } = [];
    internal List<DeclarationSite> LocalProcedureDeclarations { get; } = [];
    internal List<MetaPredicateDeclaration> MetaPredicateDeclarations { get; } = [];
    internal List<ImportSite> Imports { get; } = [];
    internal List<ImportConflict> ImportConflicts { get; } = [];
    internal List<LocalImportShadow> LocalImportShadows { get; } = [];
    internal List<MissingExport> MissingExports { get; } = [];
    internal List<(string File, int Offset, string Module, int Context)> ModuleScopes { get; } = [];

    internal static PrologLintProgramModel Build(
        IReadOnlyList<PrologLintSource> sources,
        PrologLanguageMode? defaultMode = null
    ) => BuildCore(sources, null, leadingOnly: true, defaultMode);

    /// <summary>Builds directives and selected predicate clauses without source-navigation scopes.</summary>
    internal static PrologLintProgramModel BuildForPredicates(
        IReadOnlyList<PrologLintSource> sources,
        IReadOnlySet<PredicateIndicator> predicates,
        bool leadingOnly = true
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(predicates);
        return BuildCore(sources, predicates, leadingOnly);
    }

    private static PrologLintProgramModel BuildCore(
        IReadOnlyList<PrologLintSource> sources,
        IReadOnlySet<PredicateIndicator>? predicates,
        bool leadingOnly,
        PrologLanguageMode? defaultMode = null
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        var model = new PrologLintProgramModel(sources);
        List<ImportRequest> imports = [];
        HashSet<(string Module, PredicateIndicator Indicator)>? leadingClauses = predicates is null || !leadingOnly ? null : [];
        foreach (var source in sources)
        {
            model._moduleByPath.TryAdd(source.FileName, null);
            var unit =
                source.LoadedLanguageMode is null && defaultMode is not null
                    ? source with
                    {
                        LoadedLanguageMode = defaultMode,
                    }
                    : source;
            model.CollectDefinitions(unit, imports, predicates, leadingClauses);
        }

        model.ResolveImports(imports);
        model.PropagateUnresolvedImports();
        model.PropagateIncompleteExports(imports);
        model.MissingExports.RemoveAll(missing =>
            model.Modules.ExportsOf(missing.SourceModule).Contains(missing.Indicator)
            || model.HasIncompleteExport(missing.SourceModule, missing.Indicator)
        );

        var propagated = true;
        while (propagated)
        {
            propagated = false;
            foreach (var import in model.Imports)
            {
                if (
                    import.SourceModule is { } sourceModule
                    && model._effectfulModules.Contains(sourceModule)
                    && model._effectfulModules.Add(import.Importer)
                )
                {
                    propagated = true;
                }
            }
        }

        return model;
    }

    internal LintResolution Resolve(string module, PredicateIndicator predicate)
    {
        if (!Modules.Catalog.Contains(module))
        {
            return LintResolution.Unknown;
        }

        if (Modules.Defines(module, predicate))
        {
            return LintResolution.Defined(module);
        }

        var imported = Modules.DefiningModuleOf(module, predicate);
        if (imported is not null)
        {
            return LintResolution.Defined(imported);
        }

        if (module != ModuleTable.UserModule && Modules.Defines(ModuleTable.UserModule, predicate))
        {
            return LintResolution.Defined(ModuleTable.UserModule);
        }

        if (LintBuiltinCatalog.IsPredefinedCall(predicate) || ForeignPredicates?.Contains(predicate) == true)
        {
            return _unboundedImports.Contains(module) || _unresolvedImportPredicates.Contains((module, predicate))
                ? LintResolution.Unknown
                : LintResolution.Defined(null);
        }

        if (HasUnresolvedImport(module, predicate))
        {
            return LintResolution.Unknown;
        }

        return LintResolution.Undefined;
    }

    internal bool HasUnresolvedImport(string module, PredicateIndicator predicate) =>
        _unresolvedImportModules.Contains(module) || _unresolvedImportPredicates.Contains((module, predicate));

    // A missing source leaves its direct importer incomplete. Only the names allowed
    // by each selection can replace predefined calls or pass through to clients.
    private void PropagateUnresolvedImports()
    {
        if (_unresolvedImportModules.Count == 0)
        {
            return;
        }

        var imports = Imports.ToLookup(site =>
            site.SourceModule is { } source && Modules.Catalog.Contains(source) ? source : null
        );
        HashSet<(string Module, PredicateIndicator? Predicate)> forwarded = [];
        Queue<(string? Module, PredicateIndicator? Predicate)> pending = new();
        pending.Enqueue((null, null));
        while (pending.TryDequeue(out var item))
        {
            foreach (var site in imports[item.Module])
            {
                if (site.Selective && site.BindingsComplete)
                {
                    foreach (var binding in site.Bindings)
                    {
                        if (item.Predicate is null || item.Predicate == binding.Indicator)
                        {
                            Forward(site, binding.Indicator);
                        }
                    }
                }
                else
                {
                    Forward(site, item.Predicate);
                }
            }
        }

        void Forward(ImportSite site, PredicateIndicator? predicate)
        {
            if (predicate is { } selected)
            {
                _unresolvedImportPredicates.Add((site.Importer, selected));
            }
            else
            {
                _unboundedImports.Add(site.Importer);
                _unresolvedImportModules.Add(site.Importer);
            }

            if (site.Reexport && forwarded.Add((site.Importer, predicate)))
            {
                pending.Enqueue((site.Importer, predicate));
            }
        }
    }

    internal bool IsOrdinary(string module, PredicateIndicator predicate) =>
        _ordinary.Contains((module, predicate)) || LintBuiltinCatalog.Contains(predicate);

    internal bool IsNonterminal(string module, PredicateIndicator predicate) => _nonterminals.Contains((module, predicate));

    internal bool IsDynamicOrMultifile(string module, PredicateIndicator predicate) =>
        _dynamicOrMultifile.Contains((module, predicate));

    internal bool HasNonPredicateEffects(string module) => _effectfulModules.Contains(module);

    internal bool IsPredefinedPhrase(string module, PredicateIndicator predicate) =>
        predicate is { Name: "phrase", Arity: 2 or 3 } && Resolve(module, predicate).IsBuiltin;

    // call//1 and phrase//1 expand to arity three. A grammar definition at that
    // arity is a nonterminal, while a regular definition uses its own argument modes.
    internal bool ResolvesToNonterminal(string module, PredicateIndicator compiled) =>
        Resolve(module, compiled).Module is { } target && IsNonterminal(target, compiled);

    internal int[]? MetaArgumentsOf(string module, PredicateIndicator predicate, PrologLanguageMode? mode) =>
        MetaArgumentsOf(module, predicate, mode, Resolve(module, predicate));

    internal int[]? MetaArgumentsOf(
        string module,
        PredicateIndicator predicate,
        PrologLanguageMode? mode,
        LintResolution resolution
    )
    {
        if (resolution.IsUnknown)
        {
            return null;
        }

        if (resolution.Module is { } target)
        {
            return Modules.DeclaredMetaArgumentsOf(target, predicate);
        }

        if (mode == PrologLanguageMode.StrictIso && !IsoLanguageProfile.IsStandardPredicate(predicate.Name, predicate.Arity))
        {
            return null;
        }

        return Modules.MetaArgumentsOf(module, predicate);
    }

    // The library strips leading quantifiers even across explicit module qualifications.
    // Once a control construct or another goal is reached, carets are ordinary calls again.
    internal (SyntaxTerm Goal, string? Qualifier) GoalArgumentOf(string module, PredicateIndicator predicate, SyntaxTerm goal)
    {
        string? qualifier = null;
        if (ModuleTable.IsGroupedCollector(predicate) && Resolve(module, predicate).IsBuiltin)
        {
            while (true)
            {
                goal = LintSyntax.StripExistentialQuantifiers(goal);
                if (goal is not CompoundTerm { Name: ":", Arguments: [AtomTerm target, var inner] })
                {
                    break;
                }

                qualifier = target.Name;
                goal = inner;
            }
        }

        return (goal, qualifier);
    }

    internal bool TryStaticClauses(string module, PredicateIndicator predicate, out IReadOnlyList<ClauseContext> clauses)
    {
        clauses = [.. Clauses.Where(clause => clause.Module == module && clause.Indicator == predicate)];
        return clauses.Count > 0 && !_dynamicOrMultifile.Contains((module, predicate));
    }

    private void CollectDefinitions(
        PrologLintSource source,
        List<ImportRequest> imports,
        IReadOnlySet<PredicateIndicator>? predicates,
        HashSet<(string Module, PredicateIndicator Indicator)>? leadingClauses
    )
    {
        var module = ModuleTable.UserModule;
        if (predicates is null)
        {
            CollectModuleScopes(source);
        }

        for (var index = 0; index < source.Clauses.Count; index++)
        {
            var clause = source.Clauses[index];
            var quotes = source.ClauseDoubleQuotes?[index] ?? source.InitialDoubleQuotes;
            var owner =
                source.FileForClause(index) == source.FileName ? source : source with { FileName = source.FileForClause(index) };
            if (clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [SyntaxTerm directiveTerm] })
            {
                if (directiveTerm is not CompoundTerm directive)
                {
                    _effectfulModules.Add(module);
                    continue;
                }

                if (directive.Name == "initialization")
                {
                    Clauses.Add(new ClauseContext(owner, clause, module, default, false, quotes));
                    _effectfulModules.Add(module);
                }

                module = CollectDirective(owner, directive, module, imports);
                continue;
            }

            var grammar = clause is CompoundTerm { Name: "-->", Arity: 2 };
            var head = LintSyntax.ClauseHead(clause);
            if (
                !LintSyntax.TryPredicate(head, grammar, out var indicator)
                || (predicates is not null && !predicates.Contains(indicator))
            )
            {
                continue;
            }

            var leading = leadingClauses?.Add((module, indicator)) != false;
            if (leading)
            {
                Modules.Define(module, indicator);
            }

            if (grammar)
            {
                _nonterminals.Add((module, indicator));
            }
            else
            {
                _ordinary.Add((module, indicator));
            }

            if (leading)
            {
                Clauses.Add(new ClauseContext(owner, clause, module, indicator, grammar, quotes));
            }
        }
    }

    private void CollectModuleScopes(PrologLintSource source)
    {
        var module = ModuleTable.UserModule;
        Dictionary<string, int> contexts = new(PathComparer);
        IEnumerable<(string FileName, SyntaxTerm? Clause)> order =
            source.SourceOrder
            ?? source.Clauses.Select((clause, index) => (source.FileForClause(index), (SyntaxTerm?)clause)).ToArray();
        foreach (var (file, clause) in order)
        {
            if (!contexts.TryGetValue(file, out var context) || clause is null)
            {
                context = ModuleScopes.Count;
                contexts[file] = context;
                ModuleScopes.Add((file, 0, module, context));
            }
            if (clause is null)
                continue;
            _scopeByClause[clause] = (ModuleScopes.Count, source.LoadedLanguageMode);
            ModuleScopes.Add((file, clause.Span.Start, module, context));
            if (clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm directive] })
            {
                module = directive switch
                {
                    { Name: "module", Arity: 1 or 2, Arguments: [AtomTerm name, ..] } => name.Name,
                    { Name: "body", Arity: 1, Arguments: [AtomTerm name] } => name.Name,
                    { Name: "end_module" or "end_body", Arity: 1 } => ModuleTable.UserModule,
                    _ => module,
                };
                ModuleScopes.Add((file, clause.Span.Start + clause.Span.Length, module, context));
            }
        }
    }

    private string CollectDirective(PrologLintSource source, CompoundTerm directive, string module, List<ImportRequest> imports)
    {
        switch (directive.Name, directive.Arity)
        {
            case ("module", 2) when directive.Arguments[0] is AtomTerm modern:
                DeclareModule(modern.Name, directive.Arguments[1], source);
                _moduleByPath[source.FileName] = modern.Name;
                return modern.Name;
            case ("module", 1) when directive.Arguments[0] is AtomTerm iso:
                Modules.Catalog.Declare(iso.Name);
                _moduleByPath[source.FileName] = iso.Name;
                return iso.Name;
            case ("end_module", 1):
                return ModuleTable.UserModule;
            case ("body", 1) when directive.Arguments[0] is AtomTerm body:
                Modules.Catalog.Declare(body.Name);
                return body.Name;
            case ("end_body", 1):
                return ModuleTable.UserModule;
            case ("export", 1):
                DeclareExports(module, directive.Arguments[0], source);
                return module;
            case ("use_module", 1 or 2):
                imports.Add(ImportRequest.ForFile(source, module, directive));
                return module;
            case ("import" or "reexport", 1):
                foreach (var item in LintSyntax.SequenceItems(directive.Arguments[0]))
                {
                    imports.Add(ImportRequest.ForModule(source, module, directive, item));
                }
                return module;
            case ("import" or "reexport", 2):
                imports.Add(ImportRequest.ForModule(source, module, directive, directive.Arguments[0]));
                return module;
            case ("dynamic", 1):
                DeclarePredicates(module, directive.Arguments[0], dynamic: true, multifile: false, declarationKind: null, source);
                return module;
            case ("multifile", 1):
                DeclarePredicates(module, directive.Arguments[0], dynamic: false, multifile: true, declarationKind: null, source);
                return module;
            case ("discontiguous", 1):
                DeclarePredicates(
                    module,
                    directive.Arguments[0],
                    dynamic: false,
                    multifile: false,
                    declarationKind: "discontiguous",
                    source
                );
                return module;
            case ("meta_predicate" or "metapredicate", 1):
                DeclareMetaPredicates(directive.Name, module, directive.Arguments[0], source);
                if (directive.Name == "metapredicate")
                {
                    _effectfulModules.Add(module);
                }

                return module;
            case ("op", 3):
            case ("set_prolog_flag", 2):
            case ("char_conversion", 2):
                _effectfulModules.Add(module);
                return module;
            default:
                _effectfulModules.Add(module);
                return module;
        }
    }

    private void DeclareModule(string module, SyntaxTerm exports, PrologLintSource source)
    {
        Modules.Catalog.Declare(module);
        DeclareExports(module, exports, source);
    }

    private void DeclareExports(string module, SyntaxTerm declarations, PrologLintSource source)
    {
        List<PredicateIndicator> exports = [];
        foreach (var item in LintSyntax.SequenceItems(declarations))
        {
            if (!LintSyntax.TryIndicator(item, out var indicator, out var nonterminal))
            {
                _incompleteExportModules.Add(module);
                continue;
            }

            exports.Add(indicator);
            Declarations.Add(new DeclarationSite(module, indicator, nonterminal, "export", item.Span, source.FileName));
        }

        Modules.Declare(module, exports);
    }

    private void DeclarePredicates(
        string module,
        SyntaxTerm declarations,
        bool dynamic,
        bool multifile,
        string? declarationKind,
        PrologLintSource source
    )
    {
        foreach (var item in LintSyntax.SequenceItems(declarations))
        {
            if (!LintSyntax.TryIndicator(item, out var indicator, out var nonterminal))
            {
                continue;
            }

            if (dynamic || multifile)
            {
                Modules.Define(module, indicator);
                _ordinary.Add((module, indicator));
                _dynamicOrMultifile.Add((module, indicator));
                LocalProcedureDeclarations.Add(
                    new DeclarationSite(
                        module,
                        indicator,
                        nonterminal,
                        dynamic ? "dynamic" : "multifile",
                        item.Span,
                        source.FileName
                    )
                );
            }

            if (dynamic)
            {
                Modules.DeclareDynamic(module, indicator);
            }

            if (multifile)
            {
                Modules.DeclareMultifile(module, indicator);
            }

            if (declarationKind is not null)
            {
                Declarations.Add(
                    new DeclarationSite(module, indicator, nonterminal, declarationKind, item.Span, source.FileName)
                );
            }
        }
    }

    private void DeclareMetaPredicates(string directiveName, string module, SyntaxTerm declarations, PrologLintSource source)
    {
        foreach (var item in LintSyntax.SequenceItems(declarations))
        {
            if (
                item is not CompoundTerm compound
                || !PrologMetaPredicateDeclarationSyntax.TryNormalize(
                    directiveName,
                    item,
                    out var indicator,
                    out var template,
                    out var signature
                )
            )
            {
                continue;
            }

            MetaPredicateDeclarations.Add(
                new MetaPredicateDeclaration(module, indicator, template, signature, item.Span, source.FileName)
            );

            var arguments = new (int Position, int Extra)[indicator.Arity];
            var modes = new char[indicator.Arity];
            for (var index = 0; index < compound.Arity; index++)
            {
                var extra = compound.Arguments[index] switch
                {
                    IntegerTerm { Value: >= 0 } count => (int)count.Value,
                    AtomTerm { Name: ":" } => 0,
                    _ => ModuleTable.OrdinaryArgument,
                };
                arguments[index] = (index, extra);
                modes[index] = extra >= 0 ? ':' : '*';
            }

            Modules.DeclareMeta(module, indicator.Name, indicator.Arity, arguments, new string(modes));
            if (directiveName == "meta_predicate")
            {
                Declarations.Add(new DeclarationSite(module, indicator, false, directiveName, item.Span, source.FileName));
            }
            else
            {
                // ISO metapredicate/1 is also an interface export.
                Modules.Declare(module, [indicator]);
            }
        }
    }

    private void ResolveImports(List<ImportRequest> imports)
    {
        // Resolve dependency modules before their clients so reexport visibility is independent of file order.
        // Keep source order within a module, including competing imports of the same indicator.
        var pending = imports
            .GroupBy(import => import.Importer)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var ready = pending
                .Where(group =>
                    group.Value.All(import =>
                    {
                        var dependency = import.FileDirective ? ResolveModulePath(import) : import.SourceModule;
                        return dependency is null || dependency == group.Key || !pending.ContainsKey(dependency);
                    })
                )
                .Select(group => group.Key)
                .ToArray();
            if (ready.Length == 0)
            {
                // A client waiting on a cycle may precede the cycle in the input.
                // Project the whole remaining graph before binding any of its clients.
                var remaining = pending.Values.SelectMany(group => group).ToArray();
                var available = Modules.PrepareReexports(
                    remaining
                        .Where(import => import.Reexport && import.SourceModule is not null)
                        .Select(import => new ModuleTable.Reexport(
                            import.Importer,
                            import.SourceModule!,
                            import.Selective ? [.. import.Bindings.Select(binding => binding.Indicator)] : null
                        ))
                );
                foreach (var import in remaining)
                {
                    ResolveImport(import, available);
                }
                break;
            }
            foreach (var module in ready)
            {
                foreach (var import in pending[module])
                    ResolveImport(import);
                pending.Remove(module);
            }
        }
    }

    private void ResolveImport(ImportRequest request, Dictionary<string, HashSet<PredicateIndicator>>? available = null)
    {
        var sourceModule = request.SourceModule;
        if (request.FileDirective)
        {
            sourceModule = ResolveModulePath(request);
            if (sourceModule is null)
            {
                MarkUnresolved(request, predicate: null);
                MarkIncompleteReexport(request);
                Imports.Add(request.ToSite(sourceModule));
                return;
            }
        }
        else if (sourceModule is null || !Modules.Catalog.Contains(sourceModule))
        {
            MarkUnresolved(request, predicate: null);
            MarkIncompleteReexport(request);
            Imports.Add(request.ToSite(sourceModule));
            return;
        }

        if (request.Reexport && !request.BindingsComplete)
        {
            _incompleteExportModules.Add(request.Importer);
        }

        HashSet<PredicateIndicator> exports = available?.GetValueOrDefault(sourceModule) ?? [.. Modules.ExportsOf(sourceModule)];
        HashSet<PredicateIndicator> selectedSet = request.Selective
            ? [.. request.Bindings.Select(binding => binding.Indicator)]
            : exports;
        foreach (var predicate in selectedSet)
        {
            if (!exports.Contains(predicate))
            {
                if (request.Selective)
                {
                    RecordMissingExport(request, predicate, sourceModule);
                }

                MarkUnresolved(request, predicate);
                continue;
            }

            if (Modules.TryImport(request.Importer, predicate, sourceModule, out var conflictingModule))
            {
                if (request.Reexport)
                {
                    Modules.Declare(request.Importer, [predicate]);
                }
            }
            else
            {
                MarkUnresolved(request, predicate);
                if (conflictingModule is not null && conflictingModule != request.Importer)
                {
                    RecordImportConflict(request, predicate, conflictingModule, sourceModule);
                }
                else if (conflictingModule == request.Importer)
                {
                    RecordLocalImportShadow(request, predicate, sourceModule);
                }
            }
        }

        Imports.Add(request.ToSite(sourceModule));
    }

    private void RecordMissingExport(ImportRequest request, PredicateIndicator predicate, string sourceModule)
    {
        if (!_missingExports.Add((request.Importer, sourceModule, predicate)))
        {
            return;
        }

        var binding = request.Bindings.First(binding => binding.Indicator == predicate);
        MissingExports.Add(
            new MissingExport(request.Importer, sourceModule, predicate, binding.Nonterminal, binding.Span, request.Source)
        );
    }

    private bool HasIncompleteExport(string module, PredicateIndicator predicate) =>
        _incompleteExportModules.Contains(module) || _incompleteExportPredicates.Contains((module, predicate));

    private void MarkIncompleteReexport(ImportRequest request)
    {
        if (request.Reexport)
        {
            _incompleteExportModules.Add(request.Importer);
        }
    }

    private void PropagateIncompleteExports(List<ImportRequest> imports)
    {
        var propagated = true;
        while (propagated)
        {
            propagated = false;
            foreach (var request in imports.Where(import => import.Reexport))
            {
                var sourceModule = request.FileDirective ? ResolveModulePath(request) : request.SourceModule;
                if (sourceModule is null || !Modules.Catalog.Contains(sourceModule))
                {
                    propagated |= _incompleteExportModules.Add(request.Importer);
                    continue;
                }

                if (!request.BindingsComplete)
                {
                    propagated |= _incompleteExportModules.Add(request.Importer);
                }

                HashSet<PredicateIndicator> exports = [.. Modules.ExportsOf(sourceModule)];
                if (request.Selective)
                {
                    foreach (var binding in request.Bindings)
                    {
                        if (!exports.Contains(binding.Indicator) && HasIncompleteExport(sourceModule, binding.Indicator))
                        {
                            propagated |= _incompleteExportPredicates.Add((request.Importer, binding.Indicator));
                        }
                    }

                    continue;
                }

                if (_incompleteExportModules.Contains(sourceModule))
                {
                    propagated |= _incompleteExportModules.Add(request.Importer);
                }

                foreach (var incomplete in _incompleteExportPredicates.Where(entry => entry.Module == sourceModule).ToArray())
                {
                    propagated |= _incompleteExportPredicates.Add((request.Importer, incomplete.Predicate));
                }
            }
        }
    }

    private void RecordLocalImportShadow(ImportRequest request, PredicateIndicator predicate, string sourceModule)
    {
        if (!_localImportShadows.Add((request.Importer, sourceModule, predicate)))
        {
            return;
        }

        var nonterminal = request.Selective
            ? request.Bindings.First(binding => binding.Indicator == predicate).Nonterminal
            : _nonterminals.Contains((sourceModule, predicate)) && !_ordinary.Contains((sourceModule, predicate));
        LocalImportShadows.Add(new LocalImportShadow(request.Importer, sourceModule, predicate, nonterminal));
    }

    private void RecordImportConflict(
        ImportRequest request,
        PredicateIndicator predicate,
        string earlierModule,
        string laterModule
    )
    {
        var span = request.SourceTerm.Span;
        bool nonterminal;
        if (request.Selective)
        {
            var binding = request.Bindings.First(binding => binding.Indicator == predicate);
            span = binding.Span;
            nonterminal = binding.Nonterminal;
        }
        else
        {
            nonterminal = _nonterminals.Contains((laterModule, predicate)) && !_ordinary.Contains((laterModule, predicate));
        }

        ImportConflicts.Add(
            new ImportConflict(request.Importer, earlierModule, laterModule, predicate, nonterminal, span, request.Source)
        );
    }

    private string? ResolveModulePath(ImportRequest request)
    {
        if (request.Path is null || request.Path.StartsWith("library(", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var path = Path.GetFullPath(
                Path.Combine(Path.GetDirectoryName(request.Source.FileName) ?? string.Empty, request.Path)
            );
            // Match ProgramLoader's candidate order within the supplied snapshot. An exact
            // file without a module must still mask the .pl fallback.
            return _moduleByPath.TryGetValue(path, out var module) ? module : _moduleByPath.GetValueOrDefault(path + ".pl");
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private void MarkUnresolved(ImportRequest request, PredicateIndicator? predicate)
    {
        if (predicate is { } selected)
        {
            _unresolvedImportPredicates.Add((request.Importer, selected));
        }
        else
        {
            _unresolvedImportModules.Add(request.Importer);
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal sealed record ClauseContext(
        PrologLintSource Source,
        SyntaxTerm Clause,
        string Module,
        PredicateIndicator Indicator,
        bool Grammar,
        DoubleQuotesMode DoubleQuotes
    );

    internal sealed record DeclarationSite(
        string Module,
        PredicateIndicator Indicator,
        bool Nonterminal,
        string Kind,
        SourceSpan Span,
        string FileName
    );

    internal sealed record MetaPredicateDeclaration(
        string Module,
        PredicateIndicator Indicator,
        string Template,
        string Signature,
        SourceSpan Span,
        string? FileName
    );

    internal readonly record struct LintResolution
    {
        private LintResolution(bool known, string? module, bool unknown = false)
        {
            Known = known;
            Module = module;
            IsUnknown = unknown;
        }

        internal static readonly LintResolution Undefined = new(false, null);
        internal static readonly LintResolution Unknown = new(true, null, unknown: true);

        internal bool Known { get; }
        internal string? Module { get; }
        internal bool IsUnknown { get; }
        internal bool IsDefined => Known && Module is not null;
        internal bool IsBuiltin => Known && Module is null && !IsUnknown;

        internal static LintResolution Defined(string? module) => new(true, module);
    }

    internal sealed record ImportSite(
        string Importer,
        string? SourceModule,
        bool Selective,
        bool Reexport,
        bool BindingsComplete,
        IReadOnlyList<ImportBinding> Bindings,
        SyntaxTerm SourceTerm,
        PrologLintSource Source
    );

    internal sealed record ImportBinding(PredicateIndicator Indicator, bool Nonterminal, SourceSpan Span);

    internal sealed record ImportConflict(
        string Importer,
        string EarlierModule,
        string LaterModule,
        PredicateIndicator Indicator,
        bool Nonterminal,
        SourceSpan Span,
        PrologLintSource Source
    );

    internal sealed record LocalImportShadow(
        string Importer,
        string SourceModule,
        PredicateIndicator Indicator,
        bool Nonterminal
    );

    internal sealed record MissingExport(
        string Importer,
        string SourceModule,
        PredicateIndicator Indicator,
        bool Nonterminal,
        SourceSpan Span,
        PrologLintSource Source
    );

    private sealed record ImportRequest(
        PrologLintSource Source,
        string Importer,
        string? SourceModule,
        string? Path,
        bool FileDirective,
        bool Selective,
        bool Reexport,
        SyntaxTerm SourceTerm,
        bool BindingsComplete,
        IReadOnlyList<ImportBinding> Bindings
    )
    {
        internal static ImportRequest ForFile(PrologLintSource source, string importer, CompoundTerm directive)
        {
            var path = directive.Arguments[0] is AtomTerm atom ? atom.Name : null;
            var bindingsComplete = true;
            IReadOnlyList<ImportBinding> bindings =
                directive.Arity == 2 ? Indicators(directive.Arguments[1], out bindingsComplete) : [];
            return new ImportRequest(
                source,
                importer,
                null,
                path,
                true,
                directive.Arity == 2,
                false,
                directive.Arguments[0],
                bindingsComplete,
                bindings
            );
        }

        internal static ImportRequest ForModule(
            PrologLintSource source,
            string importer,
            CompoundTerm directive,
            SyntaxTerm sourceTerm
        )
        {
            var module = sourceTerm is AtomTerm atom ? atom.Name : null;
            var bindingsComplete = true;
            IReadOnlyList<ImportBinding> bindings =
                directive.Arity == 2 ? Indicators(directive.Arguments[1], out bindingsComplete) : [];
            return new ImportRequest(
                source,
                importer,
                module,
                null,
                false,
                directive.Arity == 2,
                directive.Name == "reexport",
                sourceTerm,
                bindingsComplete,
                bindings
            );
        }

        internal ImportSite ToSite(string? sourceModule) =>
            new(Importer, sourceModule, Selective, Reexport, BindingsComplete, Bindings, SourceTerm, Source);

        private static List<ImportBinding> Indicators(SyntaxTerm term, out bool complete)
        {
            complete = true;
            List<ImportBinding> result = [];
            foreach (var item in LintSyntax.SequenceItems(term))
            {
                if (LintSyntax.TryIndicator(item, out var indicator, out var nonterminal))
                {
                    result.Add(new ImportBinding(indicator, nonterminal, item.Span));
                }
                else
                {
                    complete = false;
                }
            }

            return result;
        }
    }
}
