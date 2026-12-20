namespace DotProlog.Runtime;

/// <summary>A predicate name and arity as recorded by the ISO module system.</summary>
public readonly record struct ModulePredicateIndicator(string Name, int Arity)
{
    /// <inheritdoc />
    public override string ToString() => $"{Name}/{Arity.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}

/// <summary>Program-owned metadata for ISO/IEC 13211-2 modules.</summary>
/// <remarks>
/// Calls still compile to ordinary qualified functors. This catalog is consulted only by module
/// visibility, reflection, and context-sensitive built-ins, so ordinary dispatch stays unchanged.
/// </remarks>
public sealed class ModuleCatalog
{
    private readonly Dictionary<string, ModuleDefinition> _modules = new(StringComparer.Ordinal);

    /// <summary>Creates a catalog containing the required <c>user</c> module.</summary>
    public ModuleCatalog() => User = Declare("user");

    internal ModuleDefinition User { get; }

    internal bool IsLibraryExtension(ModulePredicateIndicator indicator) =>
        User.TryPredicate(indicator, out var predicate) && predicate!.LibraryExtension;

    /// <summary>All modules in declaration order.</summary>
    public IReadOnlyCollection<ModuleDefinition> Definitions => _modules.Values;

    /// <summary>Whether a module exists.</summary>
    public bool Contains(string module) => _modules.ContainsKey(module);

    /// <summary>Returns a module definition, creating it when an interface is prepared.</summary>
    public ModuleDefinition Declare(string module)
    {
        ArgumentException.ThrowIfNullOrEmpty(module);
        if (!_modules.TryGetValue(module, out var definition))
        {
            definition = new ModuleDefinition(this, module);
            _modules.Add(module, definition);
        }

        return definition;
    }

    // Keep compiler resolution, conflict checks and predicate properties on the same path.
    // Dangling and cyclic chains have no terminal metadata to establish equivalence.
    internal string FollowImports(string module, ModulePredicateIndicator indicator, out ModulePredicateDefinition? predicate)
    {
        HashSet<string>? visited = null;
        while (_modules.TryGetValue(module, out var definition))
        {
            if (definition.TryPredicate(indicator, out predicate) && predicate!.Defined)
            {
                return module;
            }

            if (!definition.Imports.TryGetValue(indicator, out var next))
            {
                return module;
            }

            if (!(visited ??= []).Add(module))
            {
                break;
            }
            module = next;
        }

        predicate = null;
        return module;
    }

    /// <summary>Returns a module definition when it exists.</summary>
    public bool TryGet(string module, out ModuleDefinition? definition) => _modules.TryGetValue(module, out definition);
}

/// <summary>The interface, visibility, and predicate properties of one module.</summary>
public sealed class ModuleDefinition
{
    private readonly Dictionary<ModulePredicateIndicator, ModulePredicateDefinition> _predicates = [];
    private readonly ModuleCatalog _catalog;
    private readonly Dictionary<ModulePredicateIndicator, string> _imports = [];
    private HashSet<ModulePredicateIndicator>? _isoImports;
    private Dictionary<ModulePredicateIndicator, List<string>>? _additionalSources;
    private readonly Queue<ModuleReaderState> _preparedBodies = [];
    private ModuleReaderState? _readerState;
    private bool _hasSharedDeclarations;

    internal ModuleDefinition(ModuleCatalog catalog, string name)
    {
        _catalog = catalog;
        Name = name;
    }

    // A replacement is checked against the current interface and syntax. Keep
    // clause storage and pending reader states exclusive to the live module.
    internal void CopyDeclarationsTo(ModuleDefinition target)
    {
        target.InterfacePrepared = InterfacePrepared;
        target._readerState = _readerState?.Copy();

        // A run of ordinary definitions often spans the entire source. Keep a
        // private copy of its common properties until a caller needs identity.
        target.EnsurePredicateCapacity(_predicates.Count);
        ModulePredicateDefinition? previous = null;
        foreach (var (indicator, source) in _predicates)
        {
            if (previous is null || !previous.SameDeclaration(source))
                previous = source.CopyDeclaration(indicator, target.Name);
            else
            {
                previous.IsSharedDeclaration = true;
                target._hasSharedDeclarations = true;
            }
            target._predicates.Add(indicator, previous);
        }

        target._imports.EnsureCapacity(_imports.Count);
        foreach (var (indicator, from) in _imports)
            target._imports.Add(indicator, from);
        if (_isoImports is not null)
            target._isoImports = [.. _isoImports];
        if (_additionalSources is not null)
            target._additionalSources = _additionalSources.ToDictionary(p => p.Key, p => new List<string>(p.Value));
    }

    /// <summary>The module atom.</summary>
    public string Name { get; }

    /// <summary>Whether an ISO interface for the module has been closed.</summary>
    public bool InterfacePrepared { get; set; }

    // A module may never need its own reader, or may be seeded directly from
    // the enclosing text. Leave untouched defaults implicit when copying it.
    internal ModuleReaderState ReaderState => _readerState ??= new(new OperatorTable(), new(), new());

    /// <summary>The operator table accumulated by the interface and bodies.</summary>
    public OperatorTable Operators => ReaderState.Operators;

    /// <summary>The character conversions accumulated by the interface and bodies.</summary>
    public CharacterConversionTable CharacterConversions => ReaderState.CharacterConversions;

    /// <summary>The flag values accumulated by the interface and bodies.</summary>
    public PrologFlags Flags => ReaderState.Flags;

    /// <summary>Seeds module reader state from the surrounding Prolog text.</summary>
    public void SeedReaderState(OperatorTable operators, CharacterConversionTable conversions, PrologFlags flags)
    {
        ArgumentNullException.ThrowIfNull(operators);
        ArgumentNullException.ThrowIfNull(conversions);
        ArgumentNullException.ThrowIfNull(flags);
        _readerState = new ModuleReaderState(operators.Copy(), conversions.Copy(), flags.Copy());
    }

    /// <summary>Records the reader state in force at the start of a body.</summary>
    public void RecordPreparedBody() => _preparedBodies.Enqueue(ReaderState.Copy());

    /// <summary>Returns the next body-start reader state recorded while parsing.</summary>
    public bool TryTakePreparedBody(out ModuleReaderState? state) => _preparedBodies.TryDequeue(out state);

    internal void EnsurePredicateCapacity(int count) => _predicates.EnsureCapacity(count);

    /// <summary>Predicates defined or declared by this module.</summary>
    public IReadOnlyCollection<ModulePredicateDefinition> Predicates
    {
        get
        {
            if (_hasSharedDeclarations)
            {
                // Keep each run's original object for its own key. Replacing
                // the other values in place preserves declaration order.
                foreach (var (indicator, predicate) in _predicates)
                {
                    if (indicator == predicate.Indicator)
                        predicate.IsSharedDeclaration = false;
                    else
                        _predicates[indicator] = predicate.CopyDeclaration(indicator, Name);
                }
                _hasSharedDeclarations = false;
            }
            return _predicates.Values;
        }
    }

    // Export checks only need keys, so they can leave declaration copies shared.
    internal IEnumerable<ModulePredicateIndicator> ExportedIndicators()
    {
        foreach (var (indicator, predicate) in _predicates)
            if (predicate.Exported)
                yield return indicator;
    }

    /// <summary>The immediate source used for dispatch for each imported predicate.</summary>
    public IReadOnlyDictionary<ModulePredicateIndicator, string> Imports => _imports;

    /// <summary>Returns predicate metadata, creating it when a declaration first names the predicate.</summary>
    public ModulePredicateDefinition Predicate(ModulePredicateIndicator indicator)
    {
        if (!TryPredicate(indicator, out var predicate))
        {
            predicate = new ModulePredicateDefinition(indicator, Name);
            _predicates.Add(indicator, predicate);
        }

        return predicate!;
    }

    /// <summary>Returns predicate metadata when present.</summary>
    public bool TryPredicate(ModulePredicateIndicator indicator, out ModulePredicateDefinition? predicate)
    {
        if (!_predicates.TryGetValue(indicator, out predicate))
            return false;
        // Never expose shared metadata. Import resolution compares object identity
        // and callers can change properties on the returned definition.
        if (predicate.IsSharedDeclaration)
        {
            predicate = predicate.CopyDeclaration(indicator, Name);
            _predicates[indicator] = predicate;
        }
        return true;
    }

    internal void Define(ModulePredicateIndicator indicator)
    {
        // Rechecking a file often reaffirms thousands of existing definitions.
        if (_hasSharedDeclarations && _predicates.TryGetValue(indicator, out var predicate) && predicate.Defined)
            return;
        Predicate(indicator).Defined = true;
    }

    internal IEnumerable<string> ImportSources(ModulePredicateIndicator indicator)
    {
        if (_imports.TryGetValue(indicator, out var primary))
        {
            yield return primary;
            if (_additionalSources?.TryGetValue(indicator, out var others) == true)
            {
                foreach (var other in others)
                {
                    yield return other;
                }
            }
        }
    }

    internal bool RequiresContextLookup(ModulePredicateIndicator indicator) =>
        IsImplicitImport(indicator)
        || (InterfacePrepared && _predicates.TryGetValue(indicator, out var local) && local.MetapredicateTemplate is not null);

    // The default user module can mix ISO imports and Modern use_module aliases
    // without an explicit interface. Remember which bindings came from import/1,2.
    internal bool IsIsoImport(ModulePredicateIndicator indicator) =>
        InterfacePrepared ? _imports.ContainsKey(indicator) : _isoImports?.Contains(indicator) == true;

    internal bool IsImplicitImport(ModulePredicateIndicator indicator) =>
        IsIsoImport(indicator)
        && (!_predicates.TryGetValue(indicator, out var local) || !(local.Defined || local.Dynamic || local.Multifile));

    /// <summary>Registers an import with its ISO database access rules, including in the default user module.</summary>
    public bool TryImport(ModulePredicateIndicator indicator, string from, bool isoImport, out string? conflictingModule)
    {
        if (!TryImport(indicator, from, out conflictingModule))
        {
            return false;
        }
        if (isoImport && !InterfacePrepared)
        {
            (_isoImports ??= []).Add(indicator);
        }
        return true;
    }

    /// <summary>Adds an unqualified import unless it conflicts with a different procedure.</summary>
    public bool TryImport(ModulePredicateIndicator indicator, string from, out string? conflictingModule)
    {
        if (_imports.TryGetValue(indicator, out var existing))
        {
            conflictingModule = existing;
            if (existing == from)
            {
                return true;
            }

            // The same exported interface can be reached before any of its bodies are prepared.
            _catalog.FollowImports(existing, indicator, out var first);
            _catalog.FollowImports(from, indicator, out var later);
            if (first is not ({ Defined: true } or { Exported: true }) || !ReferenceEquals(first, later))
            {
                return false;
            }

            // Calls use one route. Reflection retains every distinct immediate supplier.
            _additionalSources ??= [];
            if (!_additionalSources.TryGetValue(indicator, out var others))
            {
                _additionalSources[indicator] = others = [];
            }
            if (!others.Contains(from))
            {
                others.Add(from);
            }
            return true;
        }

        _imports.Add(indicator, from);
        conflictingModule = null;
        return true;
    }
}

/// <summary>The operators, conversions and flags used to read and write terms in a module.</summary>
public sealed record ModuleReaderState(OperatorTable Operators, CharacterConversionTable CharacterConversions, PrologFlags Flags)
{
    internal ModuleReaderState Copy() => new(Operators.Copy(), CharacterConversions.Copy(), Flags.Copy());
}

/// <summary>ISO properties known for one procedure defined by a module.</summary>
public sealed class ModulePredicateDefinition
{
    // Only static ISO module clauses need detached terms for clause/2.
    private List<ModuleClauseDefinition>? _clauses;

    internal ModulePredicateDefinition(ModulePredicateIndicator indicator, string definingModule)
    {
        Indicator = indicator;
        DefiningModule = definingModule;
    }

    internal bool IsSharedDeclaration { get; set; }

    internal bool SameDeclaration(ModulePredicateDefinition other) =>
        Exported == other.Exported
        && Defined == other.Defined
        && LibraryExtension == other.LibraryExtension
        && Dynamic == other.Dynamic
        && Multifile == other.Multifile
        && MetapredicateTemplate == other.MetapredicateTemplate;

    internal ModulePredicateDefinition CopyDeclaration(ModulePredicateIndicator indicator, string module) =>
        new(indicator, module)
        {
            Exported = Exported,
            Defined = Defined,
            LibraryExtension = LibraryExtension,
            Dynamic = Dynamic,
            Multifile = Multifile,
            MetapredicateTemplate = MetapredicateTemplate,
        };

    /// <summary>The unqualified predicate indicator.</summary>
    public ModulePredicateIndicator Indicator { get; }

    /// <summary>The module containing the clauses.</summary>
    public string DefiningModule { get; }

    /// <summary>Whether the interface exports the procedure.</summary>
    public bool Exported { get; set; }

    /// <summary>Whether the module contains or declares the procedure.</summary>
    public bool Defined { get; set; }

    internal bool LibraryExtension { get; set; }

    /// <summary>Whether the procedure uses the dynamic database.</summary>
    public bool Dynamic { get; set; }

    /// <summary>Whether clauses may occur in more than one Prolog text.</summary>
    public bool Multifile { get; set; }

    /// <summary>The ISO metapredicate mode indicators, or null for an ordinary predicate.</summary>
    public string? MetapredicateTemplate { get; set; }

    /// <summary>
    /// Adds a detached static clause term used by the module-aware <c>clause/2</c> predicate.
    /// </summary>
    /// <remarks>This metadata does not make the executable procedure dynamic.</remarks>
    public void AddStaticClause(ReadOnlySpan<Cell> cells, int root) => AddStaticClause(cells, root, null);

    internal void AddStaticClause(ReadOnlySpan<Cell> cells, int root, string? file) =>
        (_clauses ??= []).Add(new ModuleClauseDefinition(TermBuffer.FromCells(cells), root, file));

    // A suspended clause/2 keeps its original list and upper bound in its
    // choice point. Replacing the list releases all intervening definitions.
    internal void BeginStaticDefinition(string? file)
    {
        if (!Multifile)
            _clauses = null;
        else if (file is not null && _clauses?.Exists(clause => clause.File == file) == true)
            _clauses = _clauses.FindAll(clause => clause.File != file);
    }

    /// <summary>The retained static clauses, in preparation order.</summary>
    internal IReadOnlyList<ModuleClauseDefinition> StaticClauses => _clauses is null ? [] : _clauses;
}

/// <summary>A detached term for a static module clause.</summary>
internal sealed record ModuleClauseDefinition(TermBuffer Term, int Root, string? File);
