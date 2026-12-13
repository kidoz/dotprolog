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

    internal Func<SyntaxTerm, (int Depth, string? FileName)>? SourceSiteOf { get; set; }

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
    )
    {
        ArgumentNullException.ThrowIfNull(clauses);
        MainInitializationAddress = -1;
        // The file is spelled as the file system spells it, so a second load under another spelling replaces.
        _clauseSource = fileName is null ? null : new DynamicClauseSource(SourcePath.Canonical(fileName));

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

        try
        {
            return isoModuleText
                ? LoadIsoModuleText(clauses, fileName, directiveExecutor)
                : LoadScoped(clauses, fileName, directiveExecutor);
        }
        finally
        {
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

    private LoadResult LoadScoped(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        Func<int, RunResult>? directiveExecutor,
        string? forcedModule = null,
        Dictionary<int, List<(SyntaxTerm Head, SyntaxTerm? Body)>>? textClauses = null
    )
    {
        _unitDoubleQuotes = _program.Flags.DoubleQuotes;
        List<Diagnostic> diagnostics = [];
        List<int> directives = [];
        List<int> initialization = [];
        var main = -1;

        // Reading happens in two passes. The first settles which module the unit belongs to and what
        // it defines; only then can a call in a body be told from one to somewhere else.
        var unit = new LoadUnit { Module = forcedModule ?? ModuleTable.UserModule };
        if (!Collect(clauses, unit, diagnostics, fileName))
        {
            return new LoadResult(diagnostics, [], []);
        }
        if (_userPredicates && unit.Module == ModuleTable.UserModule && (forcedModule is not null || clauses.Count != 0))
        {
            _modules.UserTextPrepared = true;
        }
        DeclareMultifilePredicates(unit, diagnostics, fileName);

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
        HashSet<int> unitDefinitions =
        [
            .. unit.Defines.Select(indicator =>
                _program.Symbols.InternFunctor(ModuleTable.QualifiedName(unit.Module, indicator.Name), indicator.Arity)
            ),
        ];
        var dynamicPredicates = DeclareDynamicPredicates(unit, resolver, diagnostics, fileName);
        var accumulated = textClauses ?? [];
        Dictionary<int, List<(SyntaxTerm Head, SyntaxTerm? Body)>> pending = [];
        // ISO module bodies keep source goals for clause/2 and retract/1. Other load units
        // store the resolved goals already held by pending, so they need no second copy.
        Dictionary<int, List<(SyntaxTerm Head, SyntaxTerm? Body)>>? storedPending = forcedModule is null ? null : [];
        List<int> dirtyOrder = [];
        HashSet<int> dirty = [];
        var halted = false;

        foreach (var item in unit.Items)
        {
            if (item is ClauseItem clause)
            {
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

                if (!accumulated.TryGetValue(functorId, out List<(SyntaxTerm, SyntaxTerm?)>? allClauses))
                {
                    allClauses = [];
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

                allClauses.Add((resolvedHead, resolvedBody));

                if (!pending.TryGetValue(functorId, out List<(SyntaxTerm, SyntaxTerm?)>? newClauses))
                {
                    newClauses = [];
                    pending[functorId] = newClauses;
                }

                newClauses.Add((resolvedHead, resolvedBody));
                if (storedPending is not null)
                {
                    if (!storedPending.TryGetValue(functorId, out List<(SyntaxTerm, SyntaxTerm?)>? storedClauses))
                    {
                        storedClauses = [];
                        storedPending[functorId] = storedClauses;
                    }

                    storedClauses.Add((resolvedHead, clause.Body));
                }
                if (dirty.Add(functorId))
                {
                    dirtyOrder.Add(functorId);
                }

                continue;
            }

            FlushPredicates();
            var directiveItem = (DirectiveItem)item;
            var goal = directiveItem.Goal;
            var sourceFile = SourceMap?.DocumentOf(goal, fileName) ?? fileName;
            if (goal is CompoundTerm { Name: "ensure_loaded", Arity: 1 } ensureLoaded)
            {
                LoadDependency(() =>
                    EnsureLoaded(ensureLoaded, diagnostics, directiveItem.SourceFile, directiveItem.SourceDepth)
                );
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
            var address = CompileDirective(resolvedDirective, diagnostics, out var deferred, sourceFile, unitDefinitions);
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

            var result = directiveExecutor(address);
            if (result == RunResult.Halted)
            {
                halted = true;
                break;
            }
        }

        if (!halted)
        {
            FlushPredicates();
            DefineDeclaredEmptyPredicates();
        }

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

        void FlushPredicates()
        {
            foreach (var functorId in dirtyOrder)
            {
                if (dynamicPredicates.Contains(functorId) || _program.IsDynamic(functorId))
                {
                    EmitDynamicClauses(
                        functorId,
                        pending[functorId],
                        storedPending is null ? pending[functorId] : storedPending[functorId],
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
                        pending[functorId],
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

                EmitPredicate(functorId, accumulated[functorId], diagnostics, fileName, unitDefinitions);
            }

            pending.Clear();
            storedPending?.Clear();
            dirty.Clear();
            dirtyOrder.Clear();
        }

        void DefineDeclaredEmptyPredicates()
        {
            foreach (var declarations in unit.Multifile.Concat(unit.Discontiguous))
            {
                foreach (var item in Indicators(declarations))
                {
                    if (!TryIndicator(item, out var indicator))
                    {
                        continue;
                    }

                    var functorId = _program.Symbols.InternFunctor(
                        ModuleTable.QualifiedName(unit.Module, indicator.Name),
                        indicator.Arity
                    );
                    if (
                        !accumulated.ContainsKey(functorId)
                        && !dynamicPredicates.Contains(functorId)
                        && !_program.IsDefined(functorId)
                    )
                    {
                        EmitPredicate(functorId, [], diagnostics, fileName, unitDefinitions);
                    }
                }
            }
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
            metadata.BeginStaticDefinition(_program, _clauseSource?.File);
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
        }

        List<int> directives = [];
        List<int> initialization = [];
        // The module-qualified functor identifies a procedure across every body in
        // this text. Each flush sees its earlier clauses, but never a later body.
        Dictionary<int, List<(SyntaxTerm Head, SyntaxTerm? Body)>> textClauses = [];
        foreach (var body in bodies)
        {
            var definition = _modules.Catalog.Declare(body.Module);
            if (definition.TryTakePreparedBody(out var state))
            {
                _program.Operators.ReplaceWith(state!.Operators);
                _program.CharacterConversions.ReplaceWith(state.CharacterConversions);
                _program.Flags.ReplaceWith(state.Flags);
            }
            else
            {
                _program.Operators.ReplaceWith(definition.Operators);
                _program.CharacterConversions.ReplaceWith(definition.CharacterConversions);
                _program.Flags.ReplaceWith(definition.Flags);
            }

            var executable = PrepareIsoBody(body, diagnostics, fileName);
            var result = LoadScoped(executable, fileName, directiveExecutor, body.Module, textClauses);
            // The reader already saved the final state on the module. Contextual
            // directives update it directly. The program holds only the body-start copy.
            diagnostics.AddRange(result.Diagnostics);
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

                List<PredicateIndicator> declared = [];
                foreach (var item in Indicators(declaration.Arguments[0]))
                {
                    if (TryIndicator(item, out var indicator))
                    {
                        if (IsPredefinedProcedure(indicator))
                        {
                            ReportInvalidIsoModuleText(
                                diagnostics,
                                $"A module cannot declare the predefined procedure {indicator}.",
                                item,
                                fileName
                            );
                            return true;
                        }
                        declared.Add(indicator);
                    }
                }
                foreach (var indicator in declared)
                {
                    Predeclare(indicator);
                }
                return false;
            }

            var head = clause;
            var extra = 0;
            if (clause is CompoundTerm { Name: ":-", Arity: 2 } rule)
            {
                head = rule.Arguments[0];
            }
            else if (clause is CompoundTerm { Name: "-->", Arity: 2 } grammar)
            {
                head = grammar.Arguments[0] is CompoundTerm { Name: ",", Arity: 2 } semicontext
                    ? semicontext.Arguments[0]
                    : grammar.Arguments[0];
                extra = 2;
            }

            if (head is CompoundTerm { Name: ":", Arity: 2 })
            {
                ReportInvalidIsoModuleText(diagnostics, "A module clause head must be unqualified.", head, fileName);
                return true;
            }

            if (head is not (AtomTerm or CompoundTerm))
            {
                return false; // Collect diagnoses malformed heads.
            }

            var predicate = head is CompoundTerm compound
                ? new PredicateIndicator(compound.Name, compound.Arity + extra)
                : new PredicateIndicator(((AtomTerm)head).Name, extra);
            // Grammar translation performs its own predefined-head check.
            if (extra == 0 && IsPredefinedProcedure(predicate))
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
                _program.Builtins.TryGetId(functor, out _) || (_program.IsDefined(functor) && !_program.IsUserPredicate(functor))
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
    private void LoadDependency(Action load)
    {
        var selected = _program.Flags.DoubleQuotes;
        _program.Flags.DoubleQuotes = _unitDoubleQuotes;
        try
        {
            load();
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
            (var sourceDepth, var sourceFile) = SourceSiteOf?.Invoke(rawClause) ?? (0, fileName);
            sourceFile ??= fileName;
            var clause = TermNormalizer.Normalize(rawClause, doubleQuotes, _program.Flags.CodePointCharacters);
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

                        LoadDependency(() => UseModule(import, unit, diagnostics, sourceFile, sourceDepth));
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

                    case CompoundTerm { Name: "multifile", Arity: 1 } multifile:
                        unit.Multifile.Add(multifile.Arguments[0]);
                        AddDeclaredPredicates(multifile.Arguments[0]);
                        continue;

                    case CompoundTerm { Name: "discontiguous", Arity: 1 } discontiguous:
                        ValidateDeclaration(
                            discontiguous.Arguments[0],
                            CompilerDiagnosticIds.InvalidDiscontiguousDeclaration,
                            "discontiguous",
                            diagnostics,
                            fileName
                        );
                        unit.Discontiguous.Add(discontiguous.Arguments[0]);
                        AddDeclaredPredicates(discontiguous.Arguments[0]);
                        continue;

                    // A dynamic declaration changes how later clauses are stored, so it is collected
                    // here and acted on once the module is known.
                    case CompoundTerm { Name: "dynamic", Arity: 1 } dynamic:
                        unit.Dynamic.Add(dynamic.Arguments[0]);

                        // A dynamic predicate belongs to the module whether or not the file holds a
                        // clause of it, so a call to it resolves the same way as one with clauses.
                        AddDeclaredPredicates(dynamic.Arguments[0]);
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
                unit.Items.Add(new DirectiveItem(goal, sourceDepth, sourceFile));
                continue;
            }

            var head = clause;
            SyntaxTerm? body = null;

            // A grammar rule becomes an ordinary clause before anything else looks at it, so the
            // rest of the loader and the whole compiler never learn that DCGs exist.
            if (clause is CompoundTerm { Name: "-->", Arity: 2 } grammarRule)
            {
                if (
                    GrammarHeadIsReserved(
                        grammarRule.Arguments[0],
                        _program.LanguageMode == PrologLanguageMode.StrictIso,
                        out var culprit
                    )
                )
                {
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.InvalidGrammarRule,
                        "A grammar rule head may not be a grammar control construct.",
                        culprit.Span,
                        fileName
                    );
                    continue;
                }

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

                if (GrammarHeadCollidesWithPredefinedProcedure(head))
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
            else if (clause is CompoundTerm { Name: ":-", Arity: 2 } rule)
            {
                head = rule.Arguments[0];
                body = rule.Arguments[1];
            }

            switch (head)
            {
                case AtomTerm atom:
                    AddDefinition(new(atom.Name, 0), atom);
                    break;

                case CompoundTerm compound:
                    AddDefinition(new(compound.Name, compound.Arity), compound);
                    break;

                default:
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.InvalidClauseHead,
                        "A clause head must be an atom or a compound term.",
                        head.Span,
                        fileName
                    );
                    continue;
            }

            SourceMap?.SetDocument(head, SourceMap.DocumentOf(rawClause, fileName));
            unit.Items.Add(new ClauseItem(head, body));
        }

        if (conflict)
        {
            return false;
        }

        foreach (var predicate in unit.Defines)
        {
            _modules.Define(unit.Module, predicate);
        }
        return true;

        void AddDeclaredPredicates(SyntaxTerm declarations)
        {
            foreach (var item in Indicators(declarations))
            {
                if (TryIndicator(item, out var predicate))
                {
                    AddDefinition(predicate, item);
                }
            }
        }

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

    private bool GrammarHeadCollidesWithPredefinedProcedure(SyntaxTerm head)
    {
        string name;
        int arity;
        switch (head)
        {
            case AtomTerm atom:
                name = atom.Name;
                arity = 0;
                break;

            case CompoundTerm compound:
                name = compound.Name;
                arity = compound.Arity;
                break;

            default:
                return false;
        }

        var functor = _program.Symbols.InternFunctor(name, arity);
        return !_program.IsStrictIsoExtension(functor)
            && (
                _program.Builtins.TryGetId(functor, out _) || (_program.IsDefined(functor) && !_program.IsUserPredicate(functor))
            );
    }

    private static bool GrammarHeadIsReserved(SyntaxTerm head, bool strictIso, out SyntaxTerm culprit)
    {
        culprit = head;
        var nonTerminal = head is CompoundTerm { Name: ",", Arity: 2 } semicontext ? semicontext.Arguments[0] : head;
        culprit = nonTerminal;

        return nonTerminal switch
        {
            AtomTerm { Name: "[]" or "!" } => true,
            CompoundTerm { Name: "," or ";" or "|" or "->", Arity: 2 } => true,
            CompoundTerm { Name: "*->", Arity: 2 } => !strictIso,
            CompoundTerm { Name: "\\+" or "{}" or "call" or "phrase", Arity: 1 } => true,
            CompoundTerm { Name: ".", Arity: 2 } => true,
            _ => false,
        };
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

        if (
            sourceDepth >= PrologEngine.MaxSourceChainDepth
            && (_program.RuntimeCompiler is not PrologEngine engine || engine.NeedsEnsureLoaded(path))
        )
        {
            ReportSourceDepthExceeded(diagnostics, "ensure_loaded", file, fileName);
            return;
        }

        try
        {
            if (_program.RuntimeCompiler is PrologEngine prologEngine)
            {
                var dependency = prologEngine.EnsureLoadedDependency(_machine, path, sourceDepth + 1);
                if (dependency is { Success: false })
                {
                    diagnostics.AddRange(dependency.Diagnostics);
                }
            }
            else
            {
                _program.RuntimeCompiler.EnsureLoadedFile(_machine, path);
            }
        }
        catch (PrologException exception)
        {
            Report(diagnostics, CompilerDiagnosticIds.EnsureLoadedNotFound, exception.Message, file.Span, fileName);
        }
    }

    private static void ValidateDeclaration(
        SyntaxTerm declarations,
        string diagnosticId,
        string declarationName,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        foreach (var item in Indicators(declarations))
        {
            if (TryIndicator(item, out _))
            {
                continue;
            }

            Report(
                diagnostics,
                diagnosticId,
                $"{declarationName}/1 expected a predicate indicator of the form Name/Arity or Name//Arity.",
                item.Span,
                fileName
            );
        }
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
        if (fileName is not null)
        {
            _modules.RecordLoad(Path.GetFullPath(fileName), name.Name);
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

        var loaded = _modules.LoadedModuleOf(path);
        if (_program.RuntimeCompiler is PrologEngine prologEngine && prologEngine.HasFailedSource(path))
        {
            loaded = null;
        }

        // A file further up the load chain that imports its importer is already being read. Loading
        // it again would define its clauses twice and run its directives twice.
        if (loaded is null && _program.RuntimeCompiler is PrologEngine { } loading && loading.IsLoadingSource(path))
        {
            loaded = _modules.LoadedModuleOf(path) ?? ModuleTable.UserModule;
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

            _modules.BeginLoad(path);
            if (_program.RuntimeCompiler is PrologEngine engine)
            {
                var dependency = engine.ConsultDependency(path, sourceDepth + 1);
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

            loaded = _modules.LoadedModuleOf(path) ?? ModuleTable.UserModule;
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

    /// <summary>Acts on the unit's dynamic declarations, now that the module is known.</summary>
    private HashSet<int> DeclareDynamicPredicates(
        LoadUnit unit,
        ModuleResolver resolver,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        HashSet<int> declared = [];

        foreach (var indicators in unit.Dynamic)
        {
            DeclareDynamic(indicators, declared, diagnostics, fileName, unit.Module);
        }

        _ = resolver;
        return declared;
    }

    /// <summary>Validates and persists the unit's static multifile declarations.</summary>
    private void DeclareMultifilePredicates(LoadUnit unit, List<Diagnostic> diagnostics, string? fileName)
    {
        foreach (var declarations in unit.Multifile)
        {
            foreach (var item in Indicators(declarations))
            {
                if (!TryIndicator(item, out var indicator))
                {
                    Report(
                        diagnostics,
                        CompilerDiagnosticIds.InvalidMultifileDeclaration,
                        "multifile/1 expected a predicate indicator of the form Name/Arity or Name//Arity.",
                        item.Span,
                        fileName
                    );
                    continue;
                }

                var functor = _program.Symbols.InternFunctor(
                    ModuleTable.QualifiedName(unit.Module, indicator.Name),
                    indicator.Arity
                );
                _modules.DeclareMultifile(unit.Module, indicator, _program.EntryPointOf(functor));
            }
        }
    }

    /// <summary>The items of a comma sequence or a list, which is how these declarations are written.</summary>
    /// <remarks>
    /// The spine is followed by a work stack rather than by nested enumerators, because a
    /// declaration may name any number of predicates.
    /// </remarks>
    private static IEnumerable<SyntaxTerm> Indicators(SyntaxTerm term)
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
                    pending.Push(cons.Arguments[1]);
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

    /// <summary>What one unit of loading knows about itself.</summary>
    private sealed class LoadUnit
    {
        internal string Module { get; set; } = ModuleTable.UserModule;

        internal bool HasModuleDeclaration { get; set; }

        internal HashSet<PredicateIndicator> Defines { get; } = [];

        internal List<SyntaxTerm> Dynamic { get; } = [];

        internal List<SyntaxTerm> Multifile { get; } = [];

        internal List<SyntaxTerm> Discontiguous { get; } = [];

        internal List<LoadItem> Items { get; } = [];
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
        internal string Module { get; } = module;

        internal SourceSpan Span { get; } = span;

        internal List<SyntaxTerm> Clauses { get; } = [];
    }

    private abstract record LoadItem;

    private sealed record ClauseItem(SyntaxTerm Head, SyntaxTerm? Body) : LoadItem;

    private sealed record DirectiveItem(SyntaxTerm Goal, int SourceDepth, string? SourceFile) : LoadItem;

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

    /// <summary>Handles <c>:- dynamic Name/Arity</c>, a comma sequence of them, or a list of them.</summary>
    private void DeclareDynamic(
        SyntaxTerm indicators,
        HashSet<int> declared,
        List<Diagnostic> diagnostics,
        string? fileName,
        string module
    )
    {
        foreach (var term in Indicators(indicators))
        {
            if (!TryIndicator(term, out var indicator))
            {
                Report(
                    diagnostics,
                    CompilerDiagnosticIds.InvalidDynamicDeclaration,
                    "Expected a predicate indicator of the form Name/Arity or Name//Arity.",
                    term.Span,
                    fileName
                );
                continue;
            }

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

            var functorId = _program.Symbols.InternFunctor(ModuleTable.QualifiedName(module, indicator.Name), indicator.Arity);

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

            _modules.DeclareDynamic(module, indicator);
            _program.DeclareDynamic(functorId, _userPredicates);
            declared.Add(functorId);
        }
    }

    /// <summary>Compiles each clause of a dynamic predicate separately and adds it to the database.</summary>
    private void EmitDynamicClauses(
        int functorId,
        List<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        List<(SyntaxTerm Head, SyntaxTerm? Body)> storedClauses,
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
        if (_clauseSource is { } source && predicate.Retire(_program.NextGeneration(), source) is var retired and > 0)
        {
            _program.NoteRetraction(retired);
        }

        for (var index = 0; index < clauses.Count; index++)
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
            );
            var address = compiler.Compile(head, body);
            if (address < 0)
            {
                continue;
            }

            try
            {
                // retract/1 matches against the clause as a term, so keep a detached copy of it.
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
                        IndexKey = FirstArgumentSyntaxKey(head),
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
        out bool deferred,
        string? fileName,
        IReadOnlySet<int> unitDefinitions
    )
    {
        deferred = goal is CompoundTerm { Name: "initialization", Arity: 1 };
        var actual = deferred ? ((CompoundTerm)goal).Arguments[0] : goal;

        var compiler = new ClauseCompiler(
            _program,
            _constants,
            diagnostics,
            fileName,
            unitDefinitions,
            trustedImplementation: !_userPredicates,
            allowImplementationHelpers: true,
            sourceMap: SourceMap
        );
        return compiler.Compile(new AtomTerm("$directive", actual.Span), actual);
    }

    private void EmitPredicate(
        int functorId,
        IReadOnlyList<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int> unitDefinitions,
        int? installed = null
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

        if (clauses.Count > 1 && _program.EmitFirstArgumentIndexing && _program.Symbols.GetFunctor(functorId).Arity >= 1)
        {
            EmitIndexedPredicate(clauses, diagnostics, fileName, unitDefinitions);
            _program.DefinePredicate(functorId, entry, _userPredicates);
            return;
        }

        if (clauses.Count == 0)
        {
            _program.Emit(OpCode.Fail);
        }

        var pendingAlternative = -1;
        var compiler = new ClauseCompiler(
            _program,
            _constants,
            diagnostics,
            fileName,
            unitDefinitions,
            trustedImplementation: !_userPredicates,
            allowImplementationHelpers: true,
            sourceMap: SourceMap
        );

        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses.Count > 1)
            {
                if (i == 0)
                {
                    pendingAlternative = _program.Emit(OpCode.TryMeElse, 0) + 1;
                }
                else if (i < clauses.Count - 1)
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

            compiler.Compile(clauses[i].Head, clauses[i].Body);
        }

        _program.DefinePredicate(functorId, entry, _userPredicates);
    }

    /// <summary>
    /// Emits a multi-clause predicate behind a first-argument clause index: an
    /// <see cref="OpCode.EnterStatic"/> stub, then the clause bodies without try/retry/trust
    /// headers, dispatched through the registered clause table.
    /// </summary>
    private void EmitIndexedPredicate(
        IReadOnlyList<(SyntaxTerm Head, SyntaxTerm? Body)> clauses,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int> unitDefinitions
    )
    {
        var stub = _program.Emit(OpCode.EnterStatic, 0);
        List<int> addresses = new(clauses.Count);
        List<Cell> keys = new(clauses.Count);
        var compiler = new ClauseCompiler(
            _program,
            _constants,
            diagnostics,
            fileName,
            unitDefinitions,
            trustedImplementation: !_userPredicates,
            allowImplementationHelpers: true,
            sourceMap: SourceMap
        );

        foreach ((var head, var body) in clauses)
        {
            var address = compiler.Compile(head, body);
            if (address < 0)
            {
                continue;
            }

            addresses.Add(address);
            keys.Add(FirstArgumentSyntaxKey(head));
        }

        _program.Patch(stub + 1, _program.AddStaticIndex([.. addresses], [.. keys]));
    }

    /// <summary>
    /// Derives the first-argument index key of a clause head. Anything the mapping does not
    /// recognise keys as matching every call, which is always correct.
    /// </summary>
    private Cell FirstArgumentSyntaxKey(SyntaxTerm head)
    {
        if (
            TermNormalizer.Normalize(head, _program.Flags.DoubleQuotes, _program.Flags.CodePointCharacters)
                is not CompoundTerm compound
            || compound.Arity == 0
        )
        {
            return ClauseIndexing.AnyKey;
        }

        return TermNormalizer.Normalize(
            compound.Arguments[0],
            _program.Flags.DoubleQuotes,
            _program.Flags.CodePointCharacters
        ) switch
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
        switch (head)
        {
            case AtomTerm atom:
                functorId = _program.Symbols.InternFunctor(atom.Name, 0);
                return true;

            case CompoundTerm compound:
                functorId = _program.Symbols.InternFunctor(compound.Name, compound.Arity);
                return true;

            default:
                functorId = -1;
                return false;
        }
    }

    private PredicateIndicator SourceIndicatorOf(string module, int functorId)
    {
        var functor = _program.Symbols.GetFunctor(functorId);
        var compiledName = _program.Symbols.AtomName(functor.NameAtom);
        _ = ModuleProcedureName.TryDecode(compiledName, out _, out var sourceName);
        return new PredicateIndicator(sourceName, functor.Arity);
    }
}
