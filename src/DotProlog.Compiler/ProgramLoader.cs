using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Lowers read clauses into a <see cref="BytecodeProgram"/>: groups clauses by predicate, chains the
/// alternatives with try/retry/trust, and compiles directives into anonymous goal blocks.
/// </summary>
public sealed class ProgramLoader
{
    private readonly BytecodeProgram _program;
    private readonly ConstantPool _constants;
    private readonly Machine? _machine;
    private readonly ModuleTable _modules;
    private readonly bool _userPredicates;
    private readonly IReadOnlyDictionary<string, string>? _libraryFiles;
    private readonly bool _allowReservedSourceNames;

    internal CompilationSourceMap? SourceMap { get; set; }

    internal ReloadCodeCache? ReloadCode { get; init; }
    private int _directiveOrdinal;

    internal SourceLoadContext? SourceContext { get; init; }

    internal int MainInitializationAddress { get; private set; } = -1;

    /// <summary>Creates a loader that appends to <paramref name="program"/>.</summary>
    /// <param name="program">The program to load into.</param>
    /// <param name="machine">
    /// Machine used to build the clause terms a dynamic predicate needs for <c>retract/1</c>. Without
    /// one, a <c>:- dynamic</c> declaration is reported rather than honoured.
    /// </param>
    /// <param name="modules">
    /// The program's modules. Without one, every file loads into <c>user</c>, which is what a caller
    /// that only wants to compile a term wants.
    /// </param>
    /// <param name="userPredicates">
    /// Whether predicates emitted by this loader came from user source. The engine's bundled
    /// libraries pass <see langword="false"/> so ISO predicate enumeration excludes them.
    /// </param>
    public ProgramLoader(
        BytecodeProgram program,
        Machine? machine = null,
        ModuleTable? modules = null,
        bool userPredicates = true
    )
        : this(program, machine, modules, userPredicates, null) { }

    /// <summary>Creates a loader using explicit library aliases supplied by the host.</summary>
    public ProgramLoader(
        BytecodeProgram program,
        Machine? machine,
        ModuleTable? modules,
        bool userPredicates,
        IReadOnlyDictionary<string, string>? libraryFiles,
        bool allowReservedSourceNames = false
    )
    {
        ArgumentNullException.ThrowIfNull(program);
        _program = program;
        _constants = new ConstantPool(program);
        _machine = machine;
        _modules = modules ?? new ModuleTable(program.Modules);
        _userPredicates = userPredicates;
        _libraryFiles = libraryFiles;
        _allowReservedSourceNames = allowReservedSourceNames;
    }

    /// <summary>Lowers <paramref name="clauses"/> into the program.</summary>
    /// <param name="clauses">Clauses and directives in source order.</param>
    /// <param name="fileName">File name used in diagnostics, when known.</param>
    /// <param name="directiveExecutor">
    /// Optional preparation callback for ordinary directives. When present, each directive is offered
    /// at its source position; otherwise its address is returned for a non-reentrant runtime consult to queue.
    /// </param>
    public LoadResult Load(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName = null,
        Func<int, RunResult>? directiveExecutor = null
    ) => LoadSource(clauses, SourceFile.FromName(fileName), directiveExecutor);

    internal LoadResult LoadSource(IReadOnlyList<SyntaxTerm> clauses, SourceFile? file, Func<int, RunResult>? directiveExecutor)
    {
        ArgumentNullException.ThrowIfNull(clauses);
        var fileName = file?.Name;
        MainInitializationAddress = -1;
        _halted = false;
        // The file is spelled as the file system spells it, so a second load under another spelling replaces.
        _clauseSource = file is null ? null : new DynamicClauseSource(file.Canonical);
        _sourceDefinitions = _userPredicates && fileName is not null ? [] : null;
        _emptyDeclarations = null;

        // double_quotes belongs to the load unit. A directive still changes how the rest of this file
        // reads, but the entering value is restored afterwards, so a library that declares its own
        // convention cannot silently change how whatever is consulted next is read.
        var isoModuleText = ContainsIsoModuleMarker(clauses);
        var entering = _program.Flags.DoubleQuotes;
        var enclosing = _program.SourceReaderState;
        if (isoModuleText)
        {
            // A preparation directive may call user:Goal while a named body's
            // syntax is installed. Keep the executable user context independent.
            _program.SourceReaderState = enclosing.Copy();
        }

        var completed = false;
        try
        {
            var result = isoModuleText
                ? LoadIsoModuleText(clauses, fileName, directiveExecutor)
                : LoadScoped(clauses, fileName, directiveExecutor);
            if (_halted)
                return new LoadResult(result.Diagnostics, [], []) { Halted = true };
            completed = true;
            if (result.Success && _clauseSource is { } source && _sourceDefinitions is { } definitions)
                return FinishSource(source, definitions, result);
            return result;
        }
        finally
        {
            // A directive saw these already published definitions. Keep track of
            // them alongside untouched ones so the next complete load can remove
            // either set, without treating an interruption as an empty suffix.
            if (!completed && _clauseSource is { File: var path } && _sourceDefinitions is { Count: > 0 } published)
            {
                if (_modules.SourceDefinitions.TryGetValue(path, out var previous))
                {
                    foreach (var (id, address) in published)
                        previous[id] = address;
                }
                else
                    _modules.SourceDefinitions[path] = published;
            }
            if (isoModuleText)
            {
                _program.SourceReaderState = enclosing;
            }
            else
            {
                _program.Flags.DoubleQuotes = entering;
            }
        }
    }

    // The double-quote convention in force when the unit being loaded began. A directive in the
    // unit governs the rest of that file only, so a file it loads is read under this value.
    private DoubleQuotesMode _unitDoubleQuotes;

    // Identifies this load of its file on each clause it adds, so that loading the file
    // again replaces what an earlier load added and nothing this load added before a directive.
    private DynamicClauseSource? _clauseSource;
    private bool _halted;
    private Dictionary<int, int>? _sourceDefinitions;
    private HashSet<int>? _emptyDeclarations;

    // Ordinary replacement happens as each predicate is emitted. A predicate with
    // no clauses left never reaches that path. Wait for every body before removing it.
    private LoadResult FinishSource(DynamicClauseSource source, Dictionary<int, int> definitions, LoadResult result)
    {
        List<Diagnostic>? diagnostics = null;
        if (_modules.SourceDefinitions.TryGetValue(source.File, out var previous))
        {
            foreach (var (id, entry) in previous)
            {
                if (definitions.ContainsKey(id))
                    continue;
                if (_program.FindDynamic(id) is { } dynamicPredicate)
                {
                    RetirePreviousClauses(dynamicPredicate, source);
                    continue;
                }

                var functor = _program.Symbols.GetFunctor(id);
                var key = _program.Symbols.AtomName(functor.NameAtom);
                if (!ModuleProcedureName.TryDecode(key, out var module, out var name))
                    continue;
                var indicator = new PredicateIndicator(name, functor.Arity);
                var multifile = _modules.IsMultifile(module, indicator);
                if (!multifile && _program.EntryPointOf(id) != entry)
                    continue;

                var metadata = _modules.Catalog.Declare(module).Predicate(new(name, functor.Arity));
                metadata.BeginStaticDefinition(source.File);
                if (multifile)
                {
                    var remaining = _modules.AppendMultifileClauses(module, indicator, [], source);
                    var installed = _modules.CompiledMultifileEntry(module, indicator);
                    if (remaining.Length == 0 && installed is int target)
                        _program.DefinePredicate(id, target);
                    else
                        EmitPredicate(id, remaining, diagnostics ??= [], source.File, null, installed);
                }
                else if (_emptyDeclarations?.Contains(id) == true)
                {
                    EmitPredicate(id, [], diagnostics ??= [], source.File, null);
                    definitions[id] = _program.EntryPointOf(id);
                }
                else
                {
                    metadata.Defined = false;
                    _program.RemoveStaticDefinition(id);
                }
            }
        }
        // Even a declaration-only text has been prepared and may be reconsulted.
        _modules.SourceDefinitions[source.File] = definitions;
        return diagnostics is { Count: > 0 } ? result with { Diagnostics = [.. result.Diagnostics, .. diagnostics] } : result;
    }

    private LoadResult LoadScoped(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        Func<int, RunResult>? directiveExecutor,
        string? forcedModule = null,
        Dictionary<int, ClauseGroup>? textClauses = null
    )
    {
        _unitDoubleQuotes = _program.Flags.DoubleQuotes;
        List<Diagnostic> diagnostics = [];

        // Reading happens in two passes. The first settles which module the unit belongs to and what
        // it defines; only then can a call in a body be told from one to somewhere else.
        var unit = new LoadUnit([], new(clauses.Count)) { Module = forcedModule ?? ModuleTable.UserModule };
        if (!Collect(clauses, unit, diagnostics, fileName))
        {
            return new LoadResult(diagnostics, [], []);
        }
        if (_userPredicates && unit.Module == ModuleTable.UserModule && (forcedModule is not null || clauses.Count != 0))
        {
            _modules.UserTextPrepared = true;
        }
        return CompileUnit(unit, diagnostics, fileName, directiveExecutor, forcedModule, textClauses);
    }

    private LoadResult CompileUnit(
        LoadUnit unit,
        List<Diagnostic> diagnostics,
        string? fileName,
        Func<int, RunResult>? directiveExecutor = null,
        string? forcedModule = null,
        Dictionary<int, ClauseGroup>? textClauses = null,
        List<int>? bundledGroupStarts = null
    )
    {
        List<int> directives = [];
        List<int> initialization = [];
        var main = -1;

        _modules.DefineAll(unit.Module, unit.Defines);
        DeclareMultifilePredicates(unit);

        var resolver = new ModuleResolver(
            _modules,
            unit.Module,
            unit.Defines,
            _program,
            isoContext: forcedModule is not null,
            reservedName: _program.LanguageMode == PrologLanguageMode.StrictIso && _userPredicates && !_allowReservedSourceNames
                ? term =>
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.StrictIsoViolation,
                        "Reserved implementation predicates are not available in strict ISO mode.",
                        term.Span,
                        fileName
                    )
                : null
        );
        HashSet<int> unitDefinitions = new(unit.Defines.Count);
        foreach (var indicator in unit.Defines)
        {
            var id = _program.Symbols.InternFunctor(ModuleTable.QualifiedName(unit.Module, indicator.Name), indicator.Arity);
            unitDefinitions.Add(id);
            if (bundledGroupStarts is not null && (_program.IsDynamic(id) || _modules.IsMultifile(unit.Module, indicator)))
                bundledGroupStarts = null;
        }
        if (bundledGroupStarts is not null)
        {
            EmitBundledPredicates(unit, bundledGroupStarts, resolver, unitDefinitions, diagnostics, fileName);
            return new LoadResult(diagnostics, directives, initialization);
        }

        var dynamicPredicates = DeclareDynamicPredicates(unit, diagnostics, fileName);
        // One declaration can name many predicates without supplying any clauses.
        var predicateCount = Math.Min(unit.Defines.Count, unit.Clauses.Count);
        var accumulated = textClauses ?? new Dictionary<int, ClauseGroup>(predicateCount);
        // ISO module bodies keep the original goals for clause/2 and retract/1.
        Dictionary<int, ClauseGroup>? storedPending = forcedModule is null ? null : [];
        List<int> dirtyOrder = new(predicateCount);

        var nextClause = 0;
        foreach (var directiveItem in unit.Directives)
        {
            FlushPredicates(directiveItem.ClauseCount);
            var goal = directiveItem.Goal;
            var sourceFile = SourceMap?.DocumentOf(goal, fileName) ?? fileName;
            if (goal is CompoundTerm { Name: "ensure_loaded", Arity: 1 } ensureLoaded)
            {
                LoadDependency(ensureLoaded, diagnostics, directiveItem.SourceFile, directiveItem.SourceDepth);
                if (_halted)
                    break;
                continue;
            }

            var isMain = false;
            if (TimedInitialization(goal, resolver) is { } timed)
            {
                (goal, isMain) = timed;
            }

            // Check the source name before module resolution introduces private reader helpers.
            if (_userPredicates && _program.LanguageMode == PrologLanguageMode.StrictIso && !IsStrictIsoDirective(goal))
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.StrictIsoViolation,
                    "This directive is an implementation-specific feature and is not available in strict ISO mode.",
                    goal.Span,
                    fileName
                );
                continue;
            }

            // An initialization goal is resolved like any other goal of the unit. In a module that
            // is what makes the goal reach the module's own predicates; left as written, it was
            // looked up in user and a goal naming an unexported predicate did not exist.
            var resolvedDirective = goal is CompoundTerm { Name: "initialization", Arity: 1 } initializationGoal
                ? initializationGoal with
                {
                    Arguments = [resolver.ResolveGoal(initializationGoal.Arguments[0])],
                }
                : resolver.ResolveGoal(goal);
            var deferred = resolvedDirective is CompoundTerm { Name: "initialization", Arity: 1 };
            var actual = deferred ? ((CompoundTerm)resolvedDirective).Arguments[0] : resolvedDirective;
            var immediate = !deferred && directiveExecutor is not null && ReloadCode is not null;
            var address = CompileDirective(actual, diagnostics, sourceFile, unitDefinitions, immediate, out var storage);
            if (address < 0)
            {
                continue;
            }

            if (isMain)
            {
                main = address;
                continue;
            }

            if (deferred)
            {
                initialization.Add(address);
                continue;
            }

            if (directiveExecutor is null)
            {
                directives.Add(address);
                continue;
            }

            RunResult result;
            try
            {
                result = directiveExecutor(address);
                // A host-side directive commits to its first answer. Its private
                // instructions must not be reachable by redo after release.
                if (storage.IsAllocated && result == RunResult.Success)
                    _machine!.DiscardCall();
            }
            finally
            {
                _program.ReleaseDynamicCode(storage);
            }
            if (result == RunResult.Halted)
            {
                _halted = true;
                break;
            }
        }

        if (_halted)
            return new LoadResult(diagnostics, [], []);
        FlushPredicates(unit.Clauses.Count);
        DefineDeclaredEmptyPredicates();

        // SWI-Prolog starts the main goal once everything else has loaded and initialized.
        if (main >= 0)
        {
            MainInitializationAddress = main;
            initialization.Add(main);
        }

        // Only the Quintus module/2 extension publishes plain aliases. ISO bodies
        // are loaded with a forced module and require imports or qualification.
        if (forcedModule is null)
        {
            PublishExports(unit);
        }
        Module = unit.Module;
        return new LoadResult(diagnostics, directives, initialization);

        void FlushPredicates(int clauseCount)
        {
            // Resolve only the clauses before this directive. Executing it may
            // change how a later body is resolved, or stop the load altogether.
            while (nextClause < clauseCount)
            {
                var clause = unit.Clauses[nextClause++];
                var resolvedHead = resolver.ResolveHead(clause.Head);
                SourceMap?.SetDocument(resolvedHead, SourceMap.DocumentOf(clause.Head, fileName));
                if (!TryGetHeadFunctor(resolvedHead, out var functorId))
                {
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.InvalidClauseHead,
                        "A clause head must be an atom or a compound term.",
                        clause.Head.Span,
                        fileName
                    );
                    continue;
                }

                if (!accumulated.TryGetValue(functorId, out var allClauses))
                {
                    allClauses = new ClauseGroup();
                    accumulated[functorId] = allClauses;
                }

                var dynamicPredicate = dynamicPredicates.Contains(functorId) || _program.IsDynamic(functorId);
                var resolvedBody =
                    clause.Body is null ? null
                    : dynamicPredicate && forcedModule is null ? resolver.ResolveGoalTerm(clause.Body)
                    : resolver.ResolveGoal(clause.Body, clauseBody: forcedModule is not null);
                if (forcedModule is not null && !dynamicPredicate)
                {
                    RetainIsoStaticClause(forcedModule, resolvedHead, clause.Body, allClauses.Count == 0);
                }

                if (allClauses.PublishedCount == allClauses.Count)
                    dirtyOrder.Add(functorId);
                allClauses.Add((resolvedHead, resolvedBody));
                if (storedPending is not null)
                {
                    if (!storedPending.TryGetValue(functorId, out var storedClauses))
                    {
                        storedClauses = new ClauseGroup();
                        storedPending[functorId] = storedClauses;
                    }

                    storedClauses.Add((resolvedHead, clause.Body));
                }
            }

            foreach (var functorId in dirtyOrder)
            {
                // Static predicates are recompiled in full. Dynamic and multifile
                // predicates publish only the suffix added since the last directive.
                var group = accumulated[functorId];
                var clauses = group.Clauses;
                var pending = clauses[group.PublishedCount..];
                group.PublishedCount = clauses.Length;
                if (dynamicPredicates.Contains(functorId) || _program.IsDynamic(functorId))
                {
                    EmitDynamicClauses(
                        functorId,
                        pending,
                        storedPending is null ? pending : storedPending[functorId].Clauses,
                        forcedModule,
                        diagnostics,
                        fileName,
                        unitDefinitions
                    );
                    continue;
                }

                var sourceIndicator = SourceIndicatorOf(unit.Module, functorId);
                if (_modules.IsMultifile(unit.Module, sourceIndicator))
                {
                    var multifileClauses = _modules.AppendMultifileClauses(
                        unit.Module,
                        sourceIndicator,
                        pending.ToArray(),
                        _clauseSource
                    );
                    var previous = _program.EntryPointOf(functorId);
                    var installed = _modules.CompiledMultifileEntry(unit.Module, sourceIndicator);
                    EmitPredicate(functorId, multifileClauses, diagnostics, fileName, unitDefinitions, installed);

                    // Generated programs install the Modern alias at the same entry as
                    // the original. Never redirect a plain name claimed by another module.
                    if (
                        installed is not null
                        && forcedModule is null
                        && unit.Module != ModuleTable.UserModule
                        && _program.LanguageMode == PrologLanguageMode.Modern
                    )
                    {
                        var alias = _program.Symbols.InternFunctor(
                            ModuleTable.QualifiedName(ModuleTable.UserModule, sourceIndicator.Name),
                            sourceIndicator.Arity
                        );
                        if (_program.EntryPointOf(alias) == previous)
                        {
                            _program.DefinePredicate(alias, _program.EntryPointOf(functorId));
                        }
                    }
                    continue;
                }

                EmitPredicate(functorId, clauses, diagnostics, fileName, unitDefinitions, normalizedUnit: unit);
            }

            if (_sourceDefinitions is not null)
            {
                foreach (var id in dirtyOrder)
                    _sourceDefinitions[id] = _program.EntryPointOf(id);
            }
            storedPending?.Clear();
            dirtyOrder.Clear();
        }

        void DefineDeclaredEmptyPredicates()
        {
            foreach (var indicator in unit.Multifile.Concat(unit.Discontiguous))
            {
                var functorId = _program.Symbols.InternFunctor(
                    ModuleTable.QualifiedName(unit.Module, indicator.Name),
                    indicator.Arity
                );
                if (accumulated.ContainsKey(functorId) || dynamicPredicates.Contains(functorId))
                    continue;
                if (!_program.IsDefined(functorId))
                {
                    EmitPredicate(functorId, [], diagnostics, fileName, unitDefinitions);
                    if (_sourceDefinitions is not null && !_modules.IsMultifile(unit.Module, indicator))
                        _sourceDefinitions[functorId] = _program.EntryPointOf(functorId);
                }
                else if (_sourceDefinitions is not null && !_modules.IsMultifile(unit.Module, indicator))
                    (_emptyDeclarations ??= []).Add(functorId);
            }
        }
    }

    private void EmitBundledPredicates(
        LoadUnit unit,
        List<int> starts,
        ModuleResolver resolver,
        HashSet<int> unitDefinitions,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        // Resolve the entire unit in source order before emitting any code, just as FlushPredicates does.
        // Only an engine that rewrites a head or goal needs a private copy of the clause list.
        ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> clauses = CollectionsMarshal.AsSpan(unit.Clauses);
        (SyntaxTerm Head, SyntaxTerm? Body)[]? resolved = null;
        for (var i = 0; i < clauses.Length; i++)
        {
            var (head, body) = clauses[i];
            var resolvedHead = resolver.ResolveHead(head);
            var resolvedBody = body is null ? null : resolver.ResolveGoal(body);
            if (!ReferenceEquals(head, resolvedHead) || !ReferenceEquals(body, resolvedBody))
                (resolved ??= clauses.ToArray())[i] = (resolvedHead, resolvedBody);
        }

        if (resolved is not null)
            clauses = resolved;
        for (var i = 1; i < starts.Count; i++)
        {
            var group = clauses[starts[i - 1]..starts[i]];
            if (!TryGetHeadFunctor(group[0].Head, out var id))
                throw new InvalidOperationException("A prepared library clause lost its callable head.");
            EmitPredicate(id, group, diagnostics, fileName, unitDefinitions, normalizedUnit: unit);
        }
    }

    private static bool ContainsIsoModuleMarker(IReadOnlyList<SyntaxTerm> clauses) =>
        clauses.Any(clause =>
            clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm marker] } && IsIsoModuleDirective(marker)
        );

    internal static bool IsIsoModuleDirective(CompoundTerm marker) =>
        (marker.Name, marker.Arity)
            is
                ("module" or "end_module" or "body" or "end_body" or "export" or "metapredicate", 1)
                or
                ("import" or "reexport", 1 or 2);

    private void RetainIsoStaticClause(string module, SyntaxTerm head, SyntaxTerm? body, bool firstInText)
    {
        var machine = _machine!;
        using var temporary = new Machine.TemporaryHeap(machine);
        Dictionary<string, Cell> variables = [];
        var headCell = TermReifier.ToHeap(machine, head, variables);
        var bodyCell = body is null ? Cell.Atom(machine.Symbols.True) : TermReifier.ToHeap(machine, body, variables);
        var clause = machine.CreateStructure(machine.Symbols.InternFunctor(":-", 2), [headCell, bodyCell]);
        var term = new TermBuffer();
        var root = term.Copy(machine, DatabaseBuiltins.NormalizeClause(machine, clause, (module, module)));

        string compiledName;
        int arity;
        if (headCell.Tag == CellTag.Atom)
        {
            compiledName = machine.Symbols.AtomName(headCell.Index);
            arity = 0;
        }
        else
        {
            var functor = machine.Symbols.GetFunctor(machine.HeapAt(headCell.Index).Index);
            compiledName = machine.Symbols.AtomName(functor.NameAtom);
            arity = functor.Arity;
        }

        _ = ModuleProcedureName.TryDecode(compiledName, out _, out var name);
        var metadata = _modules.Catalog.Declare(module).Predicate(new ModulePredicateIndicator(name, arity));
        if (firstInText && metadata.StaticClauses.Count != 0)
        {
            metadata.BeginStaticDefinition(_clauseSource?.File);
        }
        metadata.AddStaticClause(term.Cells, root, _clauseSource?.File);
    }

    // Only exports declared together with a body can be checked for missing definitions
    // at the end of this load. Earlier interfaces can still receive more bodies.
    private readonly Dictionary<(string Module, PredicateIndicator Indicator), SyntaxTerm> _directExports = [];

    /// <summary>Prepares an ISO/IEC 13211-2 module text containing interfaces and bodies.</summary>
    private LoadResult LoadIsoModuleText(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        Func<int, RunResult>? directiveExecutor
    )
    {
        List<Diagnostic> diagnostics = [];
        List<IsoInterface> interfaces = [];
        List<IsoBody> bodies = [];
        IsoInterface? currentInterface = null;
        IsoBody? currentBody = null;
        Stack<IsoBody> enclosingBodies = [];
        var currentBodyIsImplicitUser = false;
        var userTextSeen = _modules.UserTextPrepared;
        _directExports.Clear();

        foreach (var clause in clauses)
        {
            if (clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm marker] })
            {
                if (marker is { Name: "module", Arity: 1 })
                {
                    if (
                        currentInterface is not null
                        || currentBody is not null && !currentBodyIsImplicitUser
                        || marker.Arguments[0] is not AtomTerm name
                    )
                    {
                        ReportInvalidIsoModuleText(
                            diagnostics,
                            "module/1 must start a named interface outside another interface or explicit body.",
                            marker,
                            fileName
                        );
                        continue;
                    }

                    currentBody = null;
                    currentBodyIsImplicitUser = false;
                    currentInterface = new IsoInterface(name.Name, marker.Span);
                    if (
                        (name.Name == ModuleTable.UserModule && userTextSeen)
                        || (_modules.Catalog.TryGet(name.Name, out var existing) && existing!.InterfacePrepared)
                    )
                    {
                        ReportInvalidIsoModuleText(
                            diagnostics,
                            $"The interface for module {name.Name} has already been prepared or follows its body.",
                            marker,
                            fileName
                        );
                        currentInterface.Rejected = true;
                    }
                    continue;
                }

                if (marker is { Name: "end_module", Arity: 1 })
                {
                    if (
                        currentInterface is null
                        || marker.Arguments[0] is not AtomTerm name
                        || name.Name != currentInterface.Module
                    )
                    {
                        ReportInvalidIsoModuleText(
                            diagnostics,
                            "end_module/1 must match the open module interface.",
                            marker,
                            fileName
                        );
                        continue;
                    }

                    if (!currentInterface.Rejected)
                    {
                        interfaces.Add(currentInterface);
                        _modules.Catalog.Declare(currentInterface.Module).InterfacePrepared = true;
                    }
                    currentInterface = null;
                    continue;
                }

                if (marker is { Name: "body", Arity: 1 })
                {
                    if (currentBodyIsImplicitUser)
                    {
                        currentBody = null;
                        currentBodyIsImplicitUser = false;
                    }

                    if (
                        currentInterface is not null
                        || currentBody is not null and { Module: not ModuleTable.UserModule }
                        || marker.Arguments[0] is not AtomTerm name
                    )
                    {
                        ReportInvalidIsoModuleText(
                            diagnostics,
                            "body/1 must start a named body outside an interface or body.",
                            marker,
                            fileName
                        );
                        continue;
                    }

                    if (
                        name.Name != ModuleTable.UserModule
                        && (!_modules.Catalog.TryGet(name.Name, out var definition) || !definition!.InterfacePrepared)
                    )
                    {
                        ReportInvalidIsoModuleText(
                            diagnostics,
                            $"Module {name.Name} has no prepared interface.",
                            marker,
                            fileName
                        );
                    }

                    if (currentBody is not null)
                    {
                        enclosingBodies.Push(currentBody);
                    }

                    userTextSeen |= name.Name == ModuleTable.UserModule;
                    currentBody = new IsoBody(name.Name, marker.Span);
                    bodies.Add(currentBody);
                    currentBodyIsImplicitUser = false;
                    continue;
                }

                if (marker is { Name: "end_body", Arity: 1 })
                {
                    if (currentBody is null || marker.Arguments[0] is not AtomTerm name || name.Name != currentBody.Module)
                    {
                        ReportInvalidIsoModuleText(diagnostics, "end_body/1 must match the open module body.", marker, fileName);
                        continue;
                    }

                    if (enclosingBodies.TryPop(out var enclosing))
                    {
                        currentBody = new IsoBody(enclosing.Module, enclosing.Span);
                        bodies.Add(currentBody);
                        currentBodyIsImplicitUser = false;
                    }
                    else
                    {
                        currentBody = null;
                        currentBodyIsImplicitUser = false;
                    }
                    continue;
                }
            }

            if (currentInterface is not null)
            {
                currentInterface.Directives.Add(clause);
            }
            else if (currentBody is not null)
            {
                currentBody.Clauses.Add(clause);
            }
            else
            {
                currentBody = new IsoBody(ModuleTable.UserModule, clause.Span);
                bodies.Add(currentBody);
                currentBodyIsImplicitUser = true;
                currentBody.Clauses.Add(clause);
                userTextSeen = true;
            }
        }

        if (currentInterface is not null)
        {
            ReportInvalidIsoModuleText(
                diagnostics,
                $"The interface for {currentInterface.Module} has no matching end_module/1.",
                currentInterface.Span,
                fileName
            );
        }

        if (currentBody is not null && !currentBodyIsImplicitUser)
        {
            ReportInvalidIsoModuleText(
                diagnostics,
                $"The body for {currentBody.Module} has no matching end_body/1.",
                currentBody.Span,
                fileName
            );
        }

        List<(ModuleTable.Reexport Request, CompoundTerm Directive)> reexports = [];
        foreach (var moduleInterface in interfaces)
        {
            PrepareIsoInterface(moduleInterface, reexports, diagnostics, fileName);
        }

        if (reexports.Count > 0)
        {
            var available = _modules.PrepareReexports(reexports.Select(item => item.Request));
            foreach (var (request, directive) in reexports)
            {
                ImportIso(request.Importer, request.Source, directive, diagnostics, fileName, available[request.Source]);
            }
        }

        foreach (var body in bodies)
        {
            PredeclareIsoBody(body, diagnostics, fileName);
            // Claim this text's reader snapshots before a directive can
            // interrupt it or consult another text for the same module.
            if (_modules.Catalog.Declare(body.Module).TryTakePreparedBody(out var state))
                body.ReaderState = state;
        }

        List<int> directives = [];
        List<int> initialization = [];
        // The module-qualified functor identifies a procedure across every body in
        // this text. Each flush sees its earlier clauses, but never a later body.
        Dictionary<int, ClauseGroup> textClauses = [];
        foreach (var body in bodies)
        {
            var definition = _modules.Catalog.Declare(body.Module);
            var state = body.ReaderState ?? definition.ReaderState;
            _program.Operators.ReplaceWith(state.Operators);
            _program.CharacterConversions.ReplaceWith(state.CharacterConversions);
            _program.Flags.ReplaceWith(state.Flags);

            var executable = PrepareIsoBody(body, diagnostics, fileName);
            var result = LoadScoped(executable, fileName, directiveExecutor, body.Module, textClauses);
            // The reader already saved the final state on the module. Contextual
            // directives update it directly. The program holds only the body-start copy.
            diagnostics.AddRange(result.Diagnostics);
            if (_halted)
                return new LoadResult(diagnostics, [], []);
            directives.AddRange(result.DirectiveAddresses);
            initialization.AddRange(result.InitializationAddresses);
            Module = body.Module;
        }

        var supplied = bodies.Select(body => body.Module).ToHashSet(StringComparer.Ordinal);
        foreach (var ((module, export), location) in _directExports)
        {
            if (supplied.Contains(module) && !_modules.Defines(module, export))
            {
                ReportInvalidIsoModuleText(
                    diagnostics,
                    $"No body of {module} defines the exported procedure {export}.",
                    location,
                    fileName
                );
            }
        }

        return new LoadResult(diagnostics, directives, initialization);
    }

    private void PrepareIsoInterface(
        IsoInterface moduleInterface,
        List<(ModuleTable.Reexport Request, CompoundTerm Directive)> reexports,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        foreach (var clause in moduleInterface.Directives)
        {
            if (clause is not CompoundTerm { Name: ":-", Arity: 1 } directive)
            {
                ReportInvalidIsoModuleText(diagnostics, "A module interface may contain directives only.", clause, fileName);
                continue;
            }

            var goal = directive.Arguments[0];
            if (goal is CompoundTerm declaration && !ValidModuleSelection(declaration, diagnostics, fileName))
            {
                continue;
            }

            switch (goal)
            {
                case CompoundTerm { Name: "export", Arity: 1 } export:
                    DeclareIsoExports(moduleInterface, export.Arguments[0], diagnostics, fileName);
                    break;

                case CompoundTerm { Name: "reexport", Arity: 2 } reexport:
                    if (reexport.Arguments[0] is not AtomTerm selectedSource)
                    {
                        ReportInvalidIsoModuleText(diagnostics, "reexport/2 expects a module atom.", reexport, fileName);
                        break;
                    }

                    HashSet<PredicateIndicator> selection = [];
                    foreach (var item in Indicators(reexport.Arguments[1]))
                    {
                        if (TryIndicator(item, out var indicator))
                        {
                            selection.Add(indicator);
                        }
                    }
                    reexports.Add((new(moduleInterface.Module, selectedSource.Name, selection), reexport));
                    break;

                case CompoundTerm { Name: "reexport", Arity: 1 } reexport:
                    foreach (var item in Indicators(reexport.Arguments[0]))
                    {
                        if (item is AtomTerm source)
                        {
                            reexports.Add((new(moduleInterface.Module, source.Name, null), reexport));
                        }
                        else
                        {
                            ReportInvalidIsoModuleText(
                                diagnostics,
                                "reexport/1 expects a module atom or a list or sequence of module atoms.",
                                item,
                                fileName
                            );
                        }
                    }

                    break;

                case CompoundTerm { Name: "metapredicate", Arity: 1 } meta:
                    DeclareIsoMeta(moduleInterface, meta.Arguments[0], diagnostics, fileName);
                    break;

                case CompoundTerm readerDirective
                    when readerDirective
                        is { Name: "op", Arity: 3 }
                            or { Name: "char_conversion", Arity: 2 }
                            or { Name: "set_prolog_flag", Arity: 2 }:
                    // The reader seam accumulated these declarations in the module body state
                    // without changing the syntax of the interface itself.
                    ValidateIsoReaderDirective(readerDirective, diagnostics, fileName, _program.Flags.CodePointCharacters);
                    break;

                default:
                    ReportInvalidIsoModuleText(
                        diagnostics,
                        "This directive is not permitted in a module interface.",
                        goal,
                        fileName
                    );
                    break;
            }
        }
    }

    private void PredeclareIsoBody(IsoBody body, List<Diagnostic> diagnostics, string? fileName)
    {
        // A diagnosed head must not reach Collect and publish a local procedure.
        body.Clauses.RemoveAll(InvalidClause);

        bool InvalidClause(SyntaxTerm clause)
        {
            if (clause is CompoundTerm { Name: ":-", Arity: 1 } directive)
            {
                if (
                    directive.Arguments[0]
                    is not CompoundTerm { Name: "dynamic" or "multifile" or "discontiguous", Arity: 1 } declaration
                )
                {
                    return false;
                }

                if (!TryReadDeclaration(declaration, diagnostics, fileName, out var declared, isoBody: true))
                {
                    return true;
                }
                foreach (var (indicator, _) in declared)
                {
                    Predeclare(indicator);
                }
                return false;
            }

            // A grammar rule defines its expanded predicate only after successful
            // translation in Collect. Earlier bodies use the normal late lookup.
            if (clause is CompoundTerm { Name: "-->", Arity: 2 })
            {
                return false;
            }

            var (head, _) = SplitClause(clause);
            if (head is CompoundTerm { Name: ":", Arity: 2 })
            {
                ReportInvalidIsoModuleText(diagnostics, "A module clause head must be unqualified.", head, fileName);
                return true;
            }

            if (!TryHeadIndicator(head, out var predicate))
            {
                return false; // Collect diagnoses malformed heads.
            }

            if (IsPredefinedProcedure(predicate))
            {
                ReportInvalidIsoModuleText(diagnostics, "A module clause cannot define a predefined procedure.", head, fileName);
                return true;
            }
            Predeclare(predicate);
            return false;
        }

        void Predeclare(PredicateIndicator indicator)
        {
            // Leave an existing binding intact for Collect to diagnose.
            if (_modules.ImportedFrom(body.Module, indicator) is null)
            {
                _modules.Define(body.Module, indicator);
            }
        }
    }

    // A module directive takes one item, a comma sequence, or a proper list.
    // Check the tail before binding anything, even when it looks like another item.
    private static bool ValidModuleSelection(CompoundTerm directive, List<Diagnostic> diagnostics, string? fileName)
    {
        if (!IsIsoModuleDirective(directive) || directive.Arguments[^1] is not CompoundTerm { Name: ".", Arity: 2 })
        {
            return true;
        }

        var term = directive.Arguments[^1];
        while (term is CompoundTerm { Name: ".", Arity: 2 } cons)
        {
            term = cons.Arguments[1];
        }

        if (term is AtomTerm { Name: "[]" })
        {
            return true;
        }

        ReportInvalidIsoModuleText(diagnostics, $"{directive.Name}/{directive.Arity} expects a proper list.", term, fileName);
        return false;
    }

    private List<SyntaxTerm> PrepareIsoBody(IsoBody body, List<Diagnostic> diagnostics, string? fileName)
    {
        List<SyntaxTerm> executable = [];
        foreach (var clause in body.Clauses)
        {
            if (clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm import] })
            {
                if (import.Name is "export" or "reexport" or "metapredicate" && IsIsoModuleDirective(import))
                {
                    ReportInvalidIsoModuleText(
                        diagnostics,
                        $"{import.Name}/{import.Arity} belongs in a module interface.",
                        import,
                        fileName
                    );
                    continue;
                }

                if (import.Name == "import" && !ValidModuleSelection(import, diagnostics, fileName))
                {
                    continue;
                }

                if (import is { Name: "import", Arity: 2 })
                {
                    if (import.Arguments[0] is AtomTerm source)
                    {
                        ImportIso(body.Module, source.Name, import, diagnostics, fileName);
                    }
                    else
                    {
                        ReportInvalidIsoModuleText(diagnostics, "import/2 expects a module atom.", import.Arguments[0], fileName);
                    }
                    continue;
                }

                if (import is { Name: "import", Arity: 1 })
                {
                    foreach (var item in Indicators(import.Arguments[0]))
                    {
                        if (item is AtomTerm sourceModule)
                        {
                            ImportIso(body.Module, sourceModule.Name, import, diagnostics, fileName);
                        }
                        else
                        {
                            ReportInvalidIsoModuleText(
                                diagnostics,
                                "import/1 expects a module atom or a list or sequence of module atoms.",
                                item,
                                fileName
                            );
                        }
                    }

                    continue;
                }
            }

            executable.Add(clause);
        }

        return executable;
    }

    private void DeclareIsoExports(IsoInterface owner, SyntaxTerm declarations, List<Diagnostic> diagnostics, string? fileName)
    {
        List<PredicateIndicator> exports = [];
        foreach (var item in Indicators(declarations))
        {
            if (TryIndicator(item, out var indicator))
            {
                if (IsPredefinedProcedure(indicator))
                {
                    ReportInvalidIsoModuleText(
                        diagnostics,
                        $"A control construct or built-in procedure cannot be exported as {indicator}.",
                        item,
                        fileName
                    );
                    continue;
                }

                exports.Add(indicator);
                _directExports.TryAdd((owner.Module, indicator), item);
            }
            else
            {
                ReportInvalidIsoModuleText(diagnostics, "export/1 expects predicate indicators.", item, fileName);
            }
        }

        _modules.Declare(owner.Module, exports);
    }

    private void ImportIso(
        string importer,
        string source,
        CompoundTerm directive,
        List<Diagnostic> diagnostics,
        string? fileName,
        HashSet<PredicateIndicator>? projectedExports = null
    )
    {
        if (!_modules.Catalog.Contains(source))
        {
            ReportInvalidIsoModuleText(diagnostics, $"Module {source} does not exist.", directive, fileName);
            return;
        }

        if (directive.Arity == 1)
        {
            foreach (var indicator in projectedExports ?? _modules.ExportsOf(source))
            {
                Bind(indicator, directive);
            }
            return;
        }

        foreach (var item in Indicators(directive.Arguments[1]))
        {
            if (!TryIndicator(item, out var indicator))
            {
                ReportInvalidIsoModuleText(diagnostics, "An import must be a predicate indicator.", item, fileName);
                continue;
            }

            if (!(projectedExports?.Contains(indicator) ?? _modules.Exports(source, indicator)))
            {
                ReportInvalidIsoModuleText(diagnostics, $"Module {source} does not export {indicator}.", item, fileName);
                continue;
            }

            Bind(indicator, item);
        }

        void Bind(PredicateIndicator indicator, SyntaxTerm location)
        {
            // An exported name without an import route is reserved for a local
            // definition, even when its interface was loaded in an earlier text.
            if (_modules.Exports(importer, indicator) && _modules.ImportedFrom(importer, indicator) is null)
            {
                _directExports.Remove((importer, indicator));
                ReportInvalidIsoModuleText(
                    diagnostics,
                    $"An imported procedure cannot be exported as {indicator}; use reexport instead.",
                    location,
                    fileName
                );
                return;
            }

            if (!_modules.TryImport(importer, indicator, source, isoImport: true, out var conflict))
            {
                ReportInvalidIsoModuleText(
                    diagnostics,
                    $"{indicator} is already visible in {importer} from {conflict}.",
                    location,
                    fileName
                );
            }
            else if (directive.Name == "reexport")
            {
                _modules.Declare(importer, [indicator]);
            }
        }
    }

    private void DeclareIsoMeta(IsoInterface owner, SyntaxTerm declarations, List<Diagnostic> diagnostics, string? fileName)
    {
        var before = diagnostics.Count;
        List<(CompoundTerm Term, List<(int Position, int Extra)> Modes, string Template)> pending = [];
        foreach (var item in Indicators(declarations))
        {
            if (item is not CompoundTerm specification || TryIndicator(item, out _))
            {
                ReportInvalidIsoModuleText(
                    diagnostics,
                    "With colon_sets_calling_context true, metapredicate/1 expects a compound template with ':' or '*' modes.",
                    item,
                    fileName
                );
                continue;
            }

            List<(int Position, int Extra)> meta = [];
            var valid = true;
            var template = new char[specification.Arity];
            for (var index = 0; index < specification.Arity; index++)
            {
                if (specification.Arguments[index] is not AtomTerm mode || mode.Name is not (":" or "*"))
                {
                    ReportInvalidIsoModuleText(
                        diagnostics,
                        "ISO metapredicate modes are ':' or '*'.",
                        specification.Arguments[index],
                        fileName
                    );
                    valid = false;
                    continue;
                }

                template[index] = mode.Name[0];
                if (mode.Name == ":")
                {
                    meta.Add((index, 0));
                }
            }

            if (valid)
            {
                var indicator = new PredicateIndicator(specification.Name, specification.Arity);
                if (IsPredefinedProcedure(indicator))
                {
                    ReportInvalidIsoModuleText(
                        diagnostics,
                        $"A control construct or built-in procedure cannot be declared as {indicator}.",
                        specification,
                        fileName
                    );
                    continue;
                }

                pending.Add((specification, meta, new string(template)));
            }
        }

        // A rejected selection must not leave exports or argument modes behind.
        if (diagnostics.Count != before)
        {
            return;
        }

        foreach (var (term, modes, template) in pending)
        {
            var indicator = new PredicateIndicator(term.Name, term.Arity);
            _modules.DeclareMeta(owner.Module, term.Name, term.Arity, modes, template);
            _modules.Declare(owner.Module, [indicator]);
            _directExports.TryAdd((owner.Module, indicator), term);
        }
    }

    private static void ValidateIsoReaderDirective(
        CompoundTerm directive,
        List<Diagnostic> diagnostics,
        string? fileName,
        bool codePoints
    )
    {
        var valid = directive switch
        {
            { Name: "op", Arguments: [IntegerTerm priority, AtomTerm type, var names] } => priority.Value is >= 0 and <= 1200
                && type.Name is "xfx" or "xfy" or "yfx" or "fx" or "fy" or "xf" or "yf"
                && OperatorNames(names).All(name => name is AtomTerm),
            { Name: "char_conversion", Arguments: [AtomTerm input, AtomTerm output] } => IsSingleCharacter(input, codePoints)
                && IsSingleCharacter(output, codePoints),
            { Name: "set_prolog_flag", Arguments: [AtomTerm flag, AtomTerm value] } => (flag.Name, value.Name) switch
            {
                ("char_conversion", "on" or "off") => true,
                ("debug", "on" or "off") => true,
                ("double_quotes", "codes" or "chars" or "atom") => true,
                ("unknown", "error" or "warning" or "fail") => true,
                _ => false,
            },
            _ => false,
        };

        if (!valid)
        {
            ReportInvalidIsoModuleText(
                diagnostics,
                $"{directive.Name}/{directive.Arity} does not satisfy the corresponding built-in predicate constraints.",
                directive,
                fileName
            );
        }
    }

    private static IEnumerable<SyntaxTerm> OperatorNames(SyntaxTerm term)
    {
        var current = term;
        while (current is CompoundTerm { Name: ".", Arity: 2 } cons)
        {
            yield return cons.Arguments[0];
            current = cons.Arguments[1];
        }

        if (current is not AtomTerm { Name: "[]" })
        {
            yield return current;
        }
    }

    private static bool IsSingleCharacter(AtomTerm atom, bool codePoints) =>
        atom.Name.Length == 1 || (codePoints && atom.Name.Length == 2 && CodePointText.IsPairAt(atom.Name, 0));

    private bool IsPredefinedProcedure(PredicateIndicator indicator)
    {
        if (
            IsoLanguageProfile.IsControlConstruct(indicator.Name, indicator.Arity)
            || (indicator.Name == "\\+" && indicator.Arity == 1)
            || (indicator.Name == "*->" && indicator.Arity == 2 && _program.LanguageMode == PrologLanguageMode.Modern)
        )
        {
            return true;
        }

        var functor = _program.Symbols.InternFunctor(indicator.Name, indicator.Arity);
        return !_program.IsStrictIsoExtension(functor)
            && (
                _program.Builtins.TryGetId(functor, out _)
                || (
                    _program.IsDefined(functor)
                    && !_program.IsUserPredicate(functor)
                    && !_program.Modules.IsLibraryExtension(new(indicator.Name, indicator.Arity))
                )
            );
    }

    private static void ReportInvalidIsoModuleText(
        List<Diagnostic> diagnostics,
        string message,
        SyntaxTerm location,
        string? fileName
    ) => Report(diagnostics, CompilerDiagnosticIds.InvalidIsoModuleText, message, location.Span, fileName);

    private static void ReportInvalidIsoModuleText(
        List<Diagnostic> diagnostics,
        string message,
        SourceSpan span,
        string? fileName
    ) => Report(diagnostics, CompilerDiagnosticIds.InvalidIsoModuleText, message, span, fileName);

    /// <summary>The module the last load declared, or <c>user</c>.</summary>
    public string Module { get; private set; } = ModuleTable.UserModule;

    /// <summary>
    /// Makes a Quintus-style module's exported predicates reachable by their plain names.
    /// </summary>
    /// <remarks>
    /// The plain name is only claimed when nothing else has it, so the first module to export a name
    /// gets it and a second one is reached by qualifying it or by importing it.
    /// </remarks>
    private void PublishExports(LoadUnit unit)
    {
        if (unit.Module == ModuleTable.UserModule || _program.LanguageMode == PrologLanguageMode.StrictIso)
        {
            return;
        }

        foreach (var export in _modules.ExportsOf(unit.Module))
        {
            if (!unit.Defines.Contains(export))
            {
                continue;
            }

            var qualified = _program.Symbols.InternFunctor(ModuleTable.QualifiedName(unit.Module, export.Name), export.Arity);

            var alias = ModuleTable.QualifiedName(ModuleTable.UserModule, export.Name);
            _program.AliasPredicate(_program.Symbols.InternFunctor(alias, export.Arity), qualified);
        }
    }

    /// <summary>
    /// Runs a nested load under the double-quote convention in force when the current unit began.
    /// A <c>double_quotes</c> directive belongs to the file that issues it; without this it would
    /// also decide how a file that file loads is read, so a library would mean something different
    /// depending on which file imported it first.
    /// </summary>
    private void LoadDependency(
        CompoundTerm declaration,
        List<Diagnostic> diagnostics,
        string? sourceFile,
        int sourceDepth,
        LoadUnit? importer = null
    )
    {
        var selected = _program.Flags.DoubleQuotes;
        _program.Flags.DoubleQuotes = _unitDoubleQuotes;
        try
        {
            if (importer is null)
                EnsureLoaded(declaration, diagnostics, sourceFile, sourceDepth);
            else
                UseModule(declaration, importer, diagnostics, sourceFile, sourceDepth);
        }
        finally
        {
            _program.Flags.DoubleQuotes = selected;
        }
    }

    /// <summary>Runs the first pass: declarations, and the set of predicates the unit defines.</summary>
    private bool Collect(IReadOnlyList<SyntaxTerm> clauses, LoadUnit unit, List<Diagnostic> diagnostics, string? fileName)
    {
        var doubleQuotes = _program.Flags.DoubleQuotes;
        var firstTerm = true;
        var conflict = false;

        foreach (var rawClause in clauses)
        {
            (var sourceDepth, var sourceFile) = SourceContext?.SiteOf(rawClause) ?? (0, fileName);
            sourceFile ??= fileName;
            var clause = SourceContext is { } context
                ? context.Normalize(rawClause, doubleQuotes, _program.Flags.CodePointCharacters)
                : TermNormalizer.Normalize(rawClause, doubleQuotes, _program.Flags.CodePointCharacters);
            var isFirstTerm = firstTerm;
            firstTerm = false;

            if (clause is CompoundTerm { Name: ":-", Arity: 1 } directive)
            {
                var goal = directive.Arguments[0];

                switch (goal)
                {
                    case CompoundTerm { Name: "module", Arity: 2 } declaration:
                        if (_program.LanguageMode == PrologLanguageMode.StrictIso)
                        {
                            Report(
                                diagnostics,
                                CompilerDiagnosticIds.StrictIsoViolation,
                                "module/2 is a compatibility extension; strict ISO mode uses module/1 and end_module/1.",
                                declaration.Span,
                                fileName
                            );
                            continue;
                        }

                        if (!isFirstTerm || unit.HasModuleDeclaration)
                        {
                            Report(
                                diagnostics,
                                CompilerDiagnosticIds.InvalidModuleDeclaration,
                                "module/2 must be the first term and may occur only once in a module text.",
                                declaration.Span,
                                fileName
                            );
                            continue;
                        }

                        unit.HasModuleDeclaration = true;
                        DeclareModule(declaration, unit, diagnostics, fileName);
                        continue;

                    case CompoundTerm { Name: "use_module", Arity: 1 or 2 } import:
                        if (_program.LanguageMode == PrologLanguageMode.StrictIso)
                        {
                            Report(
                                diagnostics,
                                CompilerDiagnosticIds.StrictIsoViolation,
                                "use_module is a compatibility extension; strict ISO mode uses import/1,2 in a body.",
                                import.Span,
                                fileName
                            );
                            continue;
                        }

                        LoadDependency(import, diagnostics, sourceFile, sourceDepth, importer: unit);
                        if (_halted)
                            return false;
                        continue;

                    case CompoundTerm { Name: "meta_predicate", Arity: 1 } meta:
                        if (_program.LanguageMode == PrologLanguageMode.StrictIso)
                        {
                            Report(
                                diagnostics,
                                CompilerDiagnosticIds.StrictIsoViolation,
                                "meta_predicate/1 is a compatibility extension; strict ISO mode uses metapredicate/1.",
                                meta.Span,
                                fileName
                            );
                            continue;
                        }

                        DeclareMeta(unit.Module, meta.Arguments[0], diagnostics, fileName);
                        continue;

                    case CompoundTerm { Name: "dynamic" or "multifile" or "discontiguous", Arity: 1 } property:
                        if (TryReadDeclaration(property, diagnostics, fileName, out var declared))
                        {
                            foreach (var (indicator, item) in declared)
                            {
                                AddDefinition(indicator, item);
                                switch (property.Name)
                                {
                                    case "dynamic":
                                        unit.Dynamic.Add((indicator, item));
                                        break;
                                    case "multifile":
                                        unit.Multifile.Add(indicator);
                                        break;
                                    default:
                                        unit.Discontiguous.Add(indicator);
                                        break;
                                }
                            }
                        }
                        continue;

                    default:
                        break;
                }

                if (TryDoubleQuotesDirective(goal, _program.InitialDoubleQuotes == DoubleQuotesMode.String, out var selected))
                {
                    doubleQuotes = selected;
                    _program.Flags.DoubleQuotes = selected;
                }

                SourceMap?.SetDocument(goal, SourceMap.DocumentOf(rawClause, fileName));
                unit.Directives.Add(new DirectiveItem(unit.Clauses.Count, goal, sourceDepth, sourceFile));
                continue;
            }

            SyntaxTerm head;
            SyntaxTerm? body = null;

            // A grammar rule becomes an ordinary clause before anything else looks at it, so the
            // rest of the loader and the whole compiler never learn that DCGs exist.
            if (clause is CompoundTerm { Name: "-->", Arity: 2 } grammarRule)
            {
                if (
                    !DcgTranslator.TryTranslate(
                        grammarRule,
                        diagnostics,
                        fileName,
                        _program.LanguageMode,
                        out head,
                        out var translated
                    )
                )
                {
                    continue;
                }

                if (head is CompoundTerm { Arity: >= Machine.ArgumentRegisterCount } oversized)
                {
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.ArityTooLarge,
                        $"Arity {oversized.Arity} exceeds the maximum of {Machine.ArgumentRegisterCount - 1}.",
                        head.Span,
                        fileName
                    );
                    continue;
                }

                if (head is CompoundTerm expanded && IsPredefinedProcedure(new(expanded.Name, expanded.Arity)))
                {
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.InvalidGrammarRule,
                        "A grammar rule may not expand to a predefined procedure.",
                        grammarRule.Arguments[0].Span,
                        fileName
                    );
                    continue;
                }

                body = translated;
            }
            else
            {
                (head, body) = SplitClause(clause);
            }

            if (!TryHeadIndicator(head, out var predicate))
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidClauseHead,
                    "A clause head must be an atom or a compound term.",
                    head.Span,
                    fileName
                );
                continue;
            }

            AddDefinition(predicate, head);
            SourceMap?.SetDocument(head, SourceMap.DocumentOf(rawClause, fileName));
            unit.Clauses.Add((head, body));
        }

        return !conflict;

        // A later plain source also belongs to user. Check its definitions before
        // emitting any clauses or replacing the existing import in the catalog.
        void AddDefinition(PredicateIndicator predicate, SyntaxTerm location)
        {
            if (
                unit.Defines.Add(predicate)
                && _modules.Catalog.TryGet(unit.Module, out var definition)
                && definition!.IsIsoImport(new(predicate.Name, predicate.Arity))
            )
            {
                ReportInvalidIsoModuleText(
                    diagnostics,
                    $"{predicate} is imported or re-exported and cannot also be defined in {unit.Module}.",
                    location,
                    fileName
                );
                conflict = true;
            }
        }
    }

    /// <summary>Loads an <c>ensure_loaded/1</c> declaration once, relative to its source unit.</summary>
    private void EnsureLoaded(CompoundTerm declaration, List<Diagnostic> diagnostics, string? fileName, int sourceDepth)
    {
        if (declaration.Arguments[0] is not AtomTerm file)
        {
            Report(
                diagnostics,
                CompilerDiagnosticIds.InvalidEnsureLoadedDeclaration,
                "ensure_loaded/1 needs an atom naming a source file.",
                declaration.Arguments[0].Span,
                fileName
            );
            return;
        }

        var path = ResolvePath(file.Name, fileName);
        if (path is null || _program.RuntimeCompiler is null || _machine is null)
        {
            Report(
                diagnostics,
                CompilerDiagnosticIds.EnsureLoadedNotFound,
                $"No file for ensure_loaded({file.Name}).",
                file.Span,
                fileName
            );
            return;
        }

        var engine = _program.RuntimeCompiler as PrologEngine;
        var source = engine?.ResolveFile(path) ?? new SourceFile(path);
        if (engine is not null && !engine.NeedsEnsureLoaded(source))
            return;
        if (sourceDepth >= PrologEngine.MaxSourceChainDepth)
        {
            ReportSourceDepthExceeded(diagnostics, "ensure_loaded", file, fileName);
            return;
        }

        if (engine is not null)
        {
            var dependency = engine.ConsultDependency(source, sourceDepth + 1, (file.Span, fileName));
            _halted = dependency.Halted;
            if (!dependency.Success)
                diagnostics.AddRange(dependency.Diagnostics);
            return;
        }

        try
        {
            _program.RuntimeCompiler.EnsureLoadedFile(_machine, path);
        }
        catch (PrologException exception)
        {
            Report(diagnostics, CompilerDiagnosticIds.EnsureLoadedNotFound, exception.Message, file.Span, fileName);
        }
    }

    // Check the entire selection before publishing even its first indicator.
    private bool TryReadDeclaration(
        CompoundTerm declaration,
        List<Diagnostic> diagnostics,
        string? fileName,
        out List<(PredicateIndicator Indicator, SyntaxTerm Item)> declared,
        bool isoBody = false
    )
    {
        declared = [];
        var before = diagnostics.Count;
        var id = declaration.Name switch
        {
            "dynamic" => CompilerDiagnosticIds.InvalidDynamicDeclaration,
            "multifile" => CompilerDiagnosticIds.InvalidMultifileDeclaration,
            _ => CompilerDiagnosticIds.InvalidDiscontiguousDeclaration,
        };

        void BadTail(SyntaxTerm tail) =>
            Report(diagnostics, id, $"{declaration.Name}/1 expects a proper list.", tail.Span, fileName);

        foreach (var item in Indicators(declaration.Arguments[0], BadTail))
        {
            if (!TryIndicator(item, out var indicator))
            {
                Report(
                    diagnostics,
                    id,
                    $"{declaration.Name}/1 expected a predicate indicator of the form Name/Arity or Name//Arity.",
                    item.Span,
                    fileName
                );
            }
            else if ((isoBody || item is CompoundTerm { Name: "//" }) && IsPredefinedProcedure(indicator))
            {
                Report(
                    diagnostics,
                    isoBody ? CompilerDiagnosticIds.InvalidIsoModuleText : id,
                    $"A declaration cannot target the predefined procedure {indicator}.",
                    item.Span,
                    fileName
                );
            }
            else
            {
                declared.Add((indicator, item));
            }
        }
        return diagnostics.Count == before;
    }

    private void DeclareModule(CompoundTerm declaration, LoadUnit unit, List<Diagnostic> diagnostics, string? fileName)
    {
        if (declaration.Arguments[0] is not AtomTerm { Name.Length: > 0 } name)
        {
            Report(
                diagnostics,
                CompilerDiagnosticIds.InvalidModuleDeclaration,
                "A module name must be a non-empty atom.",
                declaration.Arguments[0].Span,
                fileName
            );
            return;
        }

        unit.Module = name.Name;
        List<PredicateIndicator> exports = [];

        foreach (var export in Indicators(declaration.Arguments[1]))
        {
            if (TryIndicator(export, out var indicator))
            {
                exports.Add(indicator);
                continue;
            }

            Report(
                diagnostics,
                CompilerDiagnosticIds.InvalidModuleDeclaration,
                "An export must be Name/Arity or Name//Arity.",
                export.Span,
                fileName
            );
        }

        _modules.Declare(name.Name, exports);

        // A file that is being loaded and is imported again from further down the chain must
        // already be known as the module it declared.
        if (_clauseSource is { } source)
        {
            _modules.RecordCanonicalLoad(source.File, name.Name);
        }
    }

    /// <summary>Loads the file a <c>use_module</c> names and imports what it exports.</summary>
    private void UseModule(CompoundTerm import, LoadUnit unit, List<Diagnostic> diagnostics, string? fileName, int sourceDepth)
    {
        string? path;
        string sourceName;
        if (import.Arguments[0] is CompoundTerm { Name: "library", Arity: 1 } library && library.Arguments[0] is AtomTerm alias)
        {
            sourceName = $"library({alias.Name})";
            path =
                _libraryFiles is not null && _libraryFiles.TryGetValue(alias.Name, out var resolved) && File.Exists(resolved)
                    ? Path.GetFullPath(resolved)
                    : null;
        }
        else if (import.Arguments[0] is AtomTerm file)
        {
            sourceName = file.Name;
            path = ResolvePath(file.Name, fileName);
        }
        else
        {
            Report(
                diagnostics,
                CompilerDiagnosticIds.InvalidModuleDeclaration,
                "use_module needs a file name or library(Name).",
                import.Span,
                fileName
            );
            return;
        }
        if (path is null)
        {
            Report(
                diagnostics,
                CompilerDiagnosticIds.ModuleNotFound,
                $"No file for use_module({sourceName}).",
                import.Span,
                fileName
            );
            return;
        }

        var engine = _program.RuntimeCompiler as PrologEngine;
        var source = engine?.ResolveFile(path) ?? new SourceFile(path);
        var loaded = _modules.LoadedModuleOf(source);
        if (engine is not null && engine.HasFailedSource(source))
        {
            loaded = null;
        }

        // A file further up the load chain that imports its importer is already being read. Loading
        // it again would define its clauses twice and run its directives twice.
        if (loaded is null && engine is not null && engine.IsLoadingSource(source))
        {
            loaded = _modules.LoadedModuleOf(source) ?? ModuleTable.UserModule;
        }

        if (loaded is null)
        {
            if (_program.RuntimeCompiler is null || _machine is null)
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.ModuleNotFound,
                    "use_module needs an engine to load the file into.",
                    import.Span,
                    fileName
                );
                return;
            }

            if (sourceDepth >= PrologEngine.MaxSourceChainDepth)
            {
                ReportSourceDepthExceeded(diagnostics, "use_module", import, fileName);
                return;
            }

            _modules.RecordCanonicalLoad(source.Canonical, ModuleTable.UserModule);
            if (engine is not null)
            {
                var dependency = engine.ConsultDependency(source, sourceDepth + 1);
                if (dependency.Halted)
                {
                    _halted = true;
                    return;
                }
                if (!dependency.Success)
                {
                    diagnostics.AddRange(dependency.Diagnostics);
                    return;
                }
            }
            else
            {
                _program.RuntimeCompiler.ConsultFile(_machine, path);
            }

            loaded = _modules.LoadedModuleOf(source) ?? ModuleTable.UserModule;
        }

        // An explicit import list narrows what is taken; without one, everything the module exports
        // is imported, which is what use_module/1 means.
        IEnumerable<PredicateIndicator> wanted = _modules.ExportsOf(loaded);

        if (import.Arity == 2)
        {
            List<PredicateIndicator> listed = [];
            foreach (var item in Indicators(import.Arguments[1]))
            {
                if (TryIndicator(item, out var indicator))
                {
                    listed.Add(indicator);
                    continue;
                }

                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidModuleImport,
                    "A selected import must be a predicate indicator of the form Name/Arity or Name//Arity.",
                    item.Span,
                    fileName
                );
            }

            wanted = listed;
        }

        foreach (var indicator in wanted)
        {
            if (!_modules.Exports(loaded, indicator))
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidModuleImport,
                    $"Module {loaded} does not export {indicator}.",
                    import.Span,
                    fileName
                );
                continue;
            }

            if (!_modules.TryImport(unit.Module, indicator, loaded, out var conflictingModule))
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidModuleImport,
                    $"{indicator} is already imported into module {unit.Module} from module {conflictingModule}.",
                    import.Span,
                    fileName
                );
            }
        }
    }

    /// <summary>Finds the file a <c>use_module</c> names, relative to the file that asked for it.</summary>
    private static string? ResolvePath(string name, string? fileName)
    {
        var directory = fileName is null
            ? Directory.GetCurrentDirectory()
            : (Path.GetDirectoryName(Path.GetFullPath(fileName)) ?? ".");

        foreach (var candidate in (string[])[name, name + ".pl"])
        {
            var absolute = Path.IsPathRooted(candidate) ? candidate : Path.Combine(directory, candidate);
            if (File.Exists(absolute))
            {
                return Path.GetFullPath(absolute);
            }
        }

        return null;
    }

    private void DeclareMeta(string module, SyntaxTerm specification, List<Diagnostic> diagnostics, string? fileName)
    {
        foreach (var item in Indicators(specification))
        {
            if (item is not CompoundTerm spec)
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidModuleDeclaration,
                    "A meta_predicate specification must be a compound term.",
                    item.Span,
                    fileName
                );
                continue;
            }

            List<(int Position, int Extra)> arguments = [];
            var template = new char[spec.Arity];
            for (var i = 0; i < spec.Arity; i++)
            {
                // An integer says the argument is a closure gaining that many arguments; ':' says it
                // is module-sensitive but not called here. Anything else is an ordinary argument.
                switch (spec.Arguments[i])
                {
                    case IntegerTerm count when count.Value >= 0:
                        template[i] = ':';
                        arguments.Add((i, (int)count.Value));
                        break;

                    case AtomTerm { Name: ":" }:
                        template[i] = ':';
                        arguments.Add((i, 1));
                        break;

                    default:
                        template[i] = '*';
                        break;
                }
            }

            _modules.DeclareMeta(module, spec.Name, spec.Arity, arguments, new string(template));
        }
    }

    private void DeclareMultifilePredicates(LoadUnit unit)
    {
        foreach (var indicator in unit.Multifile)
        {
            var functor = _program.Symbols.InternFunctor(ModuleTable.QualifiedName(unit.Module, indicator.Name), indicator.Arity);
            _modules.DeclareMultifile(unit.Module, indicator, _program.EntryPointOf(functor));
        }
    }

    /// <summary>The items of a comma sequence or a list, which is how these declarations are written.</summary>
    /// <remarks>
    /// The spine is followed by a work stack rather than by nested enumerators, because a
    /// declaration may name any number of predicates.
    /// </remarks>
    private static IEnumerable<SyntaxTerm> Indicators(SyntaxTerm term, Action<SyntaxTerm>? badTail = null)
    {
        Stack<SyntaxTerm> pending = new();
        pending.Push(term);

        while (pending.TryPop(out var current))
        {
            switch (current)
            {
                case CompoundTerm { Name: ",", Arity: 2 } sequence:
                    // Later items are pushed first, so the sequence still yields left to right.
                    pending.Push(sequence.Arguments[1]);
                    pending.Push(sequence.Arguments[0]);
                    break;

                case CompoundTerm { Name: ".", Arity: 2 } cons:
                    yield return cons.Arguments[0];
                    var tail = cons.Arguments[1];
                    if (badTail is not null && tail is not AtomTerm { Name: "[]" } and not CompoundTerm { Name: ".", Arity: 2 })
                    {
                        badTail(tail);
                    }
                    else
                    {
                        pending.Push(tail);
                    }
                    break;

                case AtomTerm { Name: "[]" }:
                    break;

                default:
                    yield return current;
                    break;
            }
        }
    }

    /// <summary>Reads <c>Name/Arity</c>, or <c>Name//Arity</c> which names a grammar rule.</summary>
    private static bool TryIndicator(SyntaxTerm term, out PredicateIndicator indicator)
    {
        indicator = default;

        if (term is not CompoundTerm { Arity: 2 } slash || slash.Name is not ("/" or "//"))
        {
            return false;
        }

        if (slash.Arguments[0] is not AtomTerm name || slash.Arguments[1] is not IntegerTerm arity)
        {
            return false;
        }

        var compiledArity = arity.Value + (slash.Name == "//" ? 2 : 0);
        if (arity.Value < 0 || compiledArity < 0 || compiledArity >= Machine.ArgumentRegisterCount)
        {
            return false;
        }

        // A grammar rule is compiled with two extra arguments, so that is what its predicate is.
        indicator = new PredicateIndicator(name.Name, (int)compiledArity);
        return true;
    }

    // Most predicates have one or two clauses. Keep those in the group itself
    // and allocate a larger buffer only when a third clause arrives.
    private sealed class ClauseGroup
    {
        [InlineArray(2)]
        private struct Pair
        {
            private (SyntaxTerm Head, SyntaxTerm? Body) _first;
        }

        private Pair _pair;
        private (SyntaxTerm Head, SyntaxTerm? Body)[]? _many;

        internal int Count { get; private set; }
        internal int PublishedCount { get; set; }

        internal ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> Clauses =>
            _many is null ? _pair[..Count] : _many.AsSpan(0, Count);

        internal void Add((SyntaxTerm Head, SyntaxTerm? Body) clause)
        {
            if (Count < 2)
            {
                _pair[Count++] = clause;
                return;
            }

            if (_many is null)
            {
                _many = new (SyntaxTerm, SyntaxTerm?)[4];
                _pair[..].CopyTo(_many);
                _pair = default;
            }
            else if (Count == _many.Length)
            {
                Array.Resize(ref _many, checked(Count * 2));
            }
            _many[Count++] = clause;
        }
    }

    private static (SyntaxTerm Head, SyntaxTerm? Body) SplitClause(SyntaxTerm clause) =>
        clause is CompoundTerm { Name: ":-", Arity: 2 } rule ? (rule.Arguments[0], rule.Arguments[1]) : (clause, null);

    private static bool TryHeadIndicator(SyntaxTerm head, out PredicateIndicator indicator)
    {
        switch (head)
        {
            case AtomTerm atom:
                indicator = new(atom.Name, 0);
                return true;
            case CompoundTerm compound:
                indicator = new(compound.Name, compound.Arity);
                return true;
            default:
                indicator = default;
                return false;
        }
    }

    // Only the two fixed libraries have a first pass independent of the engine.
    internal sealed class BundledLibrary
    {
        private readonly string _name;
        private readonly IReadOnlyList<SyntaxTerm>? _source;
        private readonly HashSet<PredicateIndicator> _defines;
        private readonly List<(SyntaxTerm Head, SyntaxTerm? Body)> _clauses;
        private readonly List<int>? _groupStarts;

        internal BundledLibrary(string source, string name, int clauseCapacity = 4, int predicateCapacity = 4)
        {
            _name = name;
            _clauses = new(clauseCapacity);
            _defines = new(predicateCapacity);
            List<int>? groupStarts = new(predicateCapacity + 1);
            PredicateIndicator previous = default;
            if (TermReader.TryReadBundledClauses(source, name, Collect))
            {
                groupStarts?.Add(_clauses.Count);
                _groupStarts = groupStarts;
                return;
            }

            // Re-read from the start so directives affect later terms and the
            // ordinary reader owns all diagnostics and recovery.
            _defines.Clear();
            _clauses.Clear();
            var parsed = TermReader.ReadProgram(source, name);
            if (!parsed.Success)
                throw new PrologException($"The {name} library failed to parse: {string.Join("; ", parsed.Diagnostics)}");
            _source = parsed.Clauses;

            bool Collect(SyntaxTerm head, SyntaxTerm? body, bool hasString)
            {
                if (body is null)
                {
                    if (head is CompoundTerm { Name: ":-", Arity: 1 } or CompoundTerm { Name: "-->", Arity: 2 })
                        return false;
                    // Parenthesized rules and explicit ':-'(Head, Body) still have a wrapper.
                    (head, body) = SplitClause(head);
                }
                if (hasString)
                {
                    head = TermNormalizer.Normalize(head);
                    if (body is not null)
                        body = TermNormalizer.Normalize(body);
                }
                if (!TryHeadIndicator(head, out var indicator))
                    return false;

                // A predicate split across runs needs the ordinary loader to gather its alternatives.
                if (_defines.Add(indicator))
                    groupStarts?.Add(_clauses.Count);
                else if (indicator != previous)
                    groupStarts = null;
                previous = indicator;
                _clauses.Add((head, body));
                return true;
            }
        }

        // Directives and grammar expansion can change state beyond static predicates.
        internal bool HasOnlyStaticClauses => _source is null;

        internal void Load(BytecodeProgram program, Machine machine, ModuleTable modules)
        {
            // A unit's compiler and its variable slots must never be shared across engines.
            var loader = new ProgramLoader(program, machine, modules, userPredicates: false);
            var loaded = _source is null
                ? loader.CompileUnit(new LoadUnit(_defines, _clauses), [], _name, bundledGroupStarts: _groupStarts)
                : loader.Load(_source, _name);
            if (!loaded.Success)
                throw new PrologException($"The {_name} library failed to compile: {string.Join("; ", loaded.Diagnostics)}");
        }
    }

    /// <summary>What one unit of loading knows about itself.</summary>
    private sealed class LoadUnit(HashSet<PredicateIndicator> defines, List<(SyntaxTerm Head, SyntaxTerm? Body)> clauses)
    {
        internal string Module { get; set; } = ModuleTable.UserModule;

        internal bool HasModuleDeclaration { get; set; }

        internal HashSet<PredicateIndicator> Defines { get; } = defines;

        internal List<(PredicateIndicator Indicator, SyntaxTerm Item)> Dynamic { get; } = [];

        internal List<PredicateIndicator> Multifile { get; } = [];

        internal List<PredicateIndicator> Discontiguous { get; } = [];

        internal List<(SyntaxTerm Head, SyntaxTerm? Body)> Clauses { get; } = clauses;

        internal List<DirectiveItem> Directives { get; } = [];

        internal ClauseCompiler? StaticCompiler { get; set; }
    }

    private sealed class IsoInterface(string module, SourceSpan span)
    {
        internal string Module { get; } = module;

        internal SourceSpan Span { get; } = span;

        internal bool Rejected { get; set; }

        internal List<SyntaxTerm> Directives { get; } = [];
    }

    private sealed class IsoBody(string module, SourceSpan span)
    {
        internal ModuleReaderState? ReaderState { get; set; }

        internal string Module { get; } = module;

        internal SourceSpan Span { get; } = span;

        internal List<SyntaxTerm> Clauses { get; } = [];
    }

    private readonly record struct DirectiveItem(int ClauseCount, SyntaxTerm Goal, int SourceDepth, string? SourceFile);

    /// <summary>
    /// Applies a valid <c>double_quotes</c> directive while collecting, because it changes how
    /// subsequent reader tokens in the same source unit are represented. The directive is still
    /// compiled and run normally so the ordinary builtin owns validation and final runtime state.
    /// </summary>
    private static bool TryDoubleQuotesDirective(SyntaxTerm goal, bool allowString, out DoubleQuotesMode selected)
    {
        selected = default;
        if (
            goal
            is not CompoundTerm
            {
                Name: "set_prolog_flag",
                Arity: 2,
                Arguments: [AtomTerm { Name: "double_quotes" }, AtomTerm value],
            }
        )
        {
            return false;
        }

        selected = value.Name switch
        {
            "codes" => DoubleQuotesMode.Codes,
            "chars" => DoubleQuotesMode.Chars,
            "atom" => DoubleQuotesMode.Atom,
            "string" when allowString => DoubleQuotesMode.String,
            _ => default,
        };

        return value.Name is "codes" or "chars" or "atom" || (allowString && value.Name == "string");
    }

    private HashSet<int> DeclareDynamicPredicates(LoadUnit unit, List<Diagnostic> diagnostics, string? fileName)
    {
        HashSet<int> declared = [];
        foreach (var (indicator, term) in unit.Dynamic)
        {
            if (
                _userPredicates
                && !_allowReservedSourceNames
                && _program.LanguageMode == PrologLanguageMode.StrictIso
                && indicator.Name.StartsWith('$')
            )
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.StrictIsoViolation,
                    $"The reserved implementation predicate {indicator} is not available in strict ISO mode.",
                    term.Span,
                    fileName
                );
                continue;
            }

            if (_machine is null)
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.DynamicNotAvailable,
                    "A dynamic declaration needs a machine to load into.",
                    term.Span,
                    fileName
                );
                continue;
            }

            var functorId = _program.Symbols.InternFunctor(
                ModuleTable.QualifiedName(unit.Module, indicator.Name),
                indicator.Arity
            );

            // assertz/1 reports the same condition with a catchable permission error; a load
            // reports it as a diagnostic, like every other rejected declaration.
            if (
                !_program.IsDynamic(functorId)
                && !_program.IsStrictIsoExtension(functorId)
                && (_program.IsDefined(functorId) || _program.Builtins.TryGetId(functorId, out _))
            )
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidDynamicDeclaration,
                    $"{indicator.Name}/{indicator.Arity} is a static or built-in procedure and cannot be declared dynamic.",
                    term.Span,
                    fileName
                );
                continue;
            }

            _modules.DeclareDynamic(unit.Module, indicator);
            _program.DeclareDynamic(functorId, _userPredicates);
            declared.Add(functorId);
        }
        return declared;
    }

    /// <summary>Compiles each clause of a dynamic predicate separately and adds it to the database.</summary>
    private void EmitDynamicClauses(
        int functorId,
        ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> storedClauses,
        string? module,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int> unitDefinitions
    )
    {
        var predicate = _program.DeclareDynamic(functorId, _userPredicates);
        var machine = _machine!;
        var rule = _program.Symbols.InternFunctor(":-", 2);

        // Loading a file again replaces the dynamic clauses an earlier load of it added, as it
        // replaces its static clauses; without this every reconsult appended them a second time. A
        // call already running keeps seeing the old clauses, as it does after retract/1.
        if (_clauseSource is { } source)
            RetirePreviousClauses(predicate, source);

        for (var index = 0; index < clauses.Length; index++)
        {
            (var head, var body) = clauses[index];
            var compiler = new ClauseCompiler(
                _program,
                _program.ReuseDynamicCode ? null : _constants,
                diagnostics,
                fileName,
                unitDefinitions,
                trustedImplementation: !_userPredicates,
                allowImplementationHelpers: true,
                sourceMap: SourceMap,
                reclaimableCode: _program.ReuseDynamicCode,
                sourceGoals: module is null
            )
            {
                ClausesAreNormalized = true,
            };
            var address = compiler.Compile(head, body, out var normalizedHead);
            if (address < 0)
            {
                continue;
            }

            try
            {
                // retract/1 matches against the clause as a term, so keep a detached copy of it.
                using var temporary = new Machine.TemporaryHeap(machine);
                Dictionary<string, Cell> variables = [];
                var headCell = TermReifier.ToHeap(machine, storedClauses[index].Head, variables);
                var bodyCell = storedClauses[index].Body is null
                    ? Cell.Atom(machine.Symbols.True)
                    : TermReifier.ToHeap(machine, storedClauses[index].Body!, variables);

                var term = new TermBuffer();
                var clause = machine.CreateStructure(rule, [headCell, bodyCell]);
                var root = term.Copy(
                    machine,
                    DatabaseBuiltins.NormalizeClause(machine, clause, module is null ? null : (module, module))
                );

                predicate.Append(
                    new DynamicClause
                    {
                        CodeAddress = address,
                        CodeStorage = compiler.CodeStorage,
                        Term = term,
                        TermRoot = root,
                        Birth = _program.Generation,
                        Source = _clauseSource,
                        IndexKey = FirstArgumentSyntaxKey(normalizedHead),
                    }
                );
            }
            catch
            {
                _program.ReleaseDynamicCode(compiler.CodeStorage);
                throw;
            }
        }
    }

    private void RetirePreviousClauses(DynamicPredicate predicate, DynamicClauseSource source)
    {
        var retired = predicate.Retire(_program.NextGeneration(), source);
        if (retired > 0)
            _program.NoteRetraction(retired);
    }

    private static void ReportSourceDepthExceeded(
        List<Diagnostic> diagnostics,
        string directive,
        SyntaxTerm location,
        string? fileName
    ) =>
        Report(
            diagnostics,
            PrologEngine.SourceChainDepthExceeded,
            $"Source dependency chain at {directive}/1 exceeds the maximum depth of {PrologEngine.MaxSourceChainDepth}.",
            location.Span,
            fileName
        );

    private static void Report(List<Diagnostic> diagnostics, string id, string message, SourceSpan span, string? fileName) =>
        diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, span, fileName));

    /// <summary>
    /// Rewrites SWI-Prolog's <c>initialization(Goal, When)</c> in <c>Modern</c> when When is one the
    /// loader acts on: <c>now</c> runs Goal as an ordinary directive, <c>after_load</c> defers it like
    /// <c>initialization/1</c>, and <c>main</c> defers it to run last, ending the program. Any other
    /// When is left to the library predicate, which reports it.
    /// </summary>
    private (SyntaxTerm Goal, bool IsMain)? TimedInitialization(SyntaxTerm goal, ModuleResolver resolver)
    {
        if (
            _program.LanguageMode == PrologLanguageMode.StrictIso
            || goal is not CompoundTerm { Name: "initialization", Arity: 2 } timed
            || timed.Arguments[1] is not AtomTerm { Name: "now" or "after_load" or "main" } when
        )
        {
            return null;
        }

        var inner = timed.Arguments[0];
        return when.Name switch
        {
            "now" => (inner, false),
            "after_load" => (new CompoundTerm("initialization", [inner], timed.Span), false),
            _ => (
                new CompoundTerm(
                    "initialization",
                    [new CompoundTerm("$initialization_main", [resolver.ResolveGoalTerm(inner)], timed.Span)],
                    timed.Span
                ),
                true
            ),
        };
    }

    private static bool IsStrictIsoDirective(SyntaxTerm goal) =>
        goal is CompoundTerm directive
        && (directive.Name, directive.Arity) switch
        {
            (
                "dynamic"
                    or "multifile"
                    or "discontiguous"
                    or "initialization"
                    or "include"
                    or "ensure_loaded"
                    or "export"
                    or "metapredicate"
                    or "module"
                    or "end_module"
                    or "body"
                    or "end_body",
                1
            ) => true,
            ("import", 1 or 2) => true,
            ("set_prolog_flag" or "char_conversion", 2) => true,
            ("op", 3) => true,
            _ => false,
        };

    private int CompileDirective(
        SyntaxTerm goal,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int> unitDefinitions,
        bool immediate,
        out DynamicCodeBlock storage
    )
    {
        var constantStart = _program.ConstantCount;
        var compiler = new ClauseCompiler(
            _program,
            immediate ? null
                : ReloadCode is null ? _constants
                : new ConstantPool(_program, ReloadCode),
            diagnostics,
            fileName,
            unitDefinitions,
            trustedImplementation: !_userPredicates,
            allowImplementationHelpers: true,
            sourceMap: SourceMap,
            reclaimableCode: immediate
        )
        {
            ClausesAreNormalized = true,
        };
        var start = compiler.Compile(new AtomTerm("$directive", goal.Span), goal);
        storage = compiler.CodeStorage;
        // Negative keys distinguish directives from predicate functor IDs.
        return start >= 0 && !immediate && ReloadCode is not null
            ? ReloadCode.Publish(_program, _clauseSource!.File, --_directiveOrdinal, start, constantStart)
            : start;
    }

    private void EmitPredicate(
        int functorId,
        ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int>? unitDefinitions,
        int? installed = null,
        LoadUnit? normalizedUnit = null
    )
    {
        var entry = _program.CodeLength;
        if (installed is int target)
        {
            // Installed clauses have compiled code but no source syntax to re-emit.
            // Jump into their entry with this predicate's cut barrier, then try
            // the newly consulted clauses on backtracking.
            var alternative = _program.Emit(OpCode.TryMeElse, 0) + 1;
            _program.Emit(OpCode.Jump, target);
            _program.Patch(alternative, _program.CodeLength);
            _program.Emit(OpCode.TrustMe);
        }

        // A compiled prefix can branch outside this range.
        var cache = installed is null ? ReloadCode : null;
        var constants = cache is null ? _constants : new ConstantPool(_program, cache);
        // Ordinary static predicates in one unit share a constant pool, source map and
        // diagnostics. Reloads need a private pool per predicate. Multifile clauses
        // can contain raw host syntax and must still go through normalization.
        var compiler = normalizedUnit?.StaticCompiler;
        if (compiler is null || !compiler.CanReuseForNextPredicate)
        {
            compiler = new ClauseCompiler(
                _program,
                constants,
                diagnostics,
                fileName,
                unitDefinitions,
                trustedImplementation: !_userPredicates,
                allowImplementationHelpers: true,
                sourceMap: SourceMap
            )
            {
                ClausesAreNormalized = normalizedUnit is not null,
            };
            if (normalizedUnit is not null && cache is null)
                normalizedUnit.StaticCompiler = compiler;
        }

        if (clauses.Length > 1 && _program.EmitFirstArgumentIndexing && _program.Symbols.GetFunctor(functorId).Arity >= 1)
        {
            var indexed = EmitIndexedPredicate(functorId, clauses, diagnostics, compiler, constants, cache);
            _program.DefinePredicate(functorId, installed is null ? indexed : entry, _userPredicates);
            return;
        }

        if (clauses.Length == 0)
        {
            _program.Emit(OpCode.Fail);
        }

        var pendingAlternative = -1;
        var constantStart = _program.ConstantCount;
        var errors = diagnostics.Count;
        for (var i = 0; i < clauses.Length; i++)
        {
            if (clauses.Length > 1)
            {
                if (i == 0)
                {
                    pendingAlternative = _program.Emit(OpCode.TryMeElse, 0) + 1;
                }
                else if (i < clauses.Length - 1)
                {
                    _program.Patch(pendingAlternative, _program.CodeLength);
                    pendingAlternative = _program.Emit(OpCode.RetryMeElse, 0) + 1;
                }
                else
                {
                    _program.Patch(pendingAlternative, _program.CodeLength);
                    _program.Emit(OpCode.TrustMe);
                }
            }

            compiler.Compile(clauses[i].Head, clauses[i].Body, compactFacts: cache is not null);
        }

        if (cache is not null && diagnostics.Count == errors)
            entry = cache.Publish(_program, _clauseSource!.File, functorId, entry, constantStart);
        _program.DefinePredicate(functorId, entry, _userPredicates);
    }

    /// <summary>
    /// Emits a multi-clause predicate behind a first-argument clause index: an
    /// <see cref="OpCode.EnterStatic"/> stub, then the clause bodies without try/retry/trust
    /// headers, dispatched through the registered clause table.
    /// </summary>
    private int EmitIndexedPredicate(
        int functorId,
        ReadOnlySpan<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        List<Diagnostic> diagnostics,
        ClauseCompiler compiler,
        ConstantPool constants,
        ReloadCodeCache? cache
    )
    {
        // A runtime replacement can point at pinned clauses from older
        // versions. Publish its ordered table only after resolving each body.
        var stub = cache is null ? _program.Emit(OpCode.EnterStatic, 0) : -1;

        // The first load predates the reload cache. Its pinned bodies are
        // candidates only for the same source file and predicate.
        var original =
            cache is not null
            && _modules.SourceDefinitions.TryGetValue(_clauseSource!.File, out var previous)
            && previous.TryGetValue(functorId, out var entry)
                ? _program.SourceIndexAt(entry)
                : null;

        var errors = diagnostics.Count;
        var addresses = new int[clauses.Length];
        var keys = new Cell[clauses.Length];
        var count = 0;
        for (var i = 0; i < clauses.Length; i++)
        {
            var (head, body) = clauses[i];
            var constantStart = _program.ConstantCount;
            var address = compiler.Compile(head, body, out var normalizedHead, compactFacts: cache is not null);
            if (address < 0)
            {
                continue;
            }

            if (cache is not null && diagnostics.Count == errors)
                address = cache.Publish(
                    _program,
                    _clauseSource!.File,
                    functorId,
                    address,
                    constantStart,
                    constants,
                    original,
                    count
                );
            addresses[count] = address;
            keys[count] = FirstArgumentSyntaxKey(normalizedHead);
            count++;
        }

        // Rejected clauses have no entry. Keep the keys and addresses aligned
        // without copying either array on a successful load.
        if (count != clauses.Length)
        {
            Array.Resize(ref addresses, count);
            Array.Resize(ref keys, count);
        }

        if (cache is not null)
        {
            if (diagnostics.Count == errors)
                return cache.PublishIndex(_program, _clauseSource!.File, functorId, addresses, keys, original?.Entry ?? -1);
            return _program.Emit(OpCode.EnterStatic, _program.AddReloadIndex(addresses, keys));
        }
        var index =
            _sourceDefinitions is not null && _program.ReuseDynamicCode && SourceMap is null
                ? _program.AddSourceIndex(stub, addresses, keys)
                : _program.AddStaticIndex(addresses, keys);
        _program.Patch(stub + 1, index);
        return stub;
    }

    /// <summary>
    /// Derives the first-argument index key of a clause head. Anything the mapping does not
    /// recognise keys as matching every call, which is always correct.
    /// </summary>
    private Cell FirstArgumentSyntaxKey(SyntaxTerm normalizedHead)
    {
        if (normalizedHead is not CompoundTerm { Arity: > 0 } compound)
        {
            return ClauseIndexing.AnyKey;
        }

        return compound.Arguments[0] switch
        {
            AtomTerm atom => Cell.Atom(_program.Symbols.InternAtom(atom.Name)),
            IntegerTerm integer when Cell.FitsInteger(integer.Value) => Cell.Integer60(integer.Value),
            FloatTerm floating => Cell.Float(_program.Symbols.InternFloat(floating.Value)),
            StringValueTerm text => Cell.String(_program.Symbols.InternAtom(text.Value)),
            CompoundTerm structure => Cell.Functor(_program.Symbols.InternFunctor(structure.Name, structure.Arity)),
            _ => ClauseIndexing.AnyKey,
        };
    }

    private bool TryGetHeadFunctor(SyntaxTerm head, out int functorId)
    {
        if (TryHeadIndicator(head, out var indicator))
        {
            functorId = _program.Symbols.InternFunctor(indicator.Name, indicator.Arity);
            return true;
        }
        functorId = -1;
        return false;
    }

    private PredicateIndicator SourceIndicatorOf(string module, int functorId)
    {
        var functor = _program.Symbols.GetFunctor(functorId);
        var compiledName = _program.Symbols.AtomName(functor.NameAtom);
        _ = ModuleProcedureName.TryDecode(compiledName, out _, out var sourceName);
        return new PredicateIndicator(sourceName, functor.Arity);
    }
}
