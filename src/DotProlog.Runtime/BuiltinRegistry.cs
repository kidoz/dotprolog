namespace DotProlog.Runtime;

/// <summary>
/// The native predicates a program may call. Entries are registered explicitly — there is no
/// reflection-based discovery — which keeps the registry trim-safe and usable under NativeAOT.
/// </summary>
public sealed class BuiltinRegistry
{
    private readonly SymbolTable _symbols;
    private readonly BytecodeProgram? _program;

    private readonly List<PrologBuiltin> _implementations = [];
    private readonly List<PrologRetry?> _retries = [];
    private readonly List<int> _functors = [];
    private readonly Dictionary<int, int> _idByFunctor = [];
    private Dictionary<int, string>? _displayOverrides;

    internal BuiltinRegistry(BytecodeProgram program)
        : this(program.Symbols) => _program = program;

    /// <summary>Creates a registry over <paramref name="symbols"/>.</summary>
    public BuiltinRegistry(SymbolTable symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        _symbols = symbols;
    }

    internal void EnsureCapacity(int capacity)
    {
        _implementations.EnsureCapacity(capacity);
        _retries.EnsureCapacity(capacity);
        _functors.EnsureCapacity(capacity);
        _idByFunctor.EnsureCapacity(capacity);
    }

    /// <summary>Installs a generated set of static imports after checking every indicator for conflicts.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public void RegisterImports(ReadOnlySpan<(string Name, int Arity, PrologBuiltin Implementation)> imports)
    {
        HashSet<int> seen = [];
        foreach (var (name, arity, implementation) in imports)
        {
            ArgumentNullException.ThrowIfNull(implementation);
            var functor = _symbols.InternFunctor(name, arity);
            if (
                !seen.Add(functor)
                || _program?.IsDefined(functor) == true
                || _program?.IsDynamic(functor) == true
                || (_idByFunctor.TryGetValue(functor, out var existing) && _implementations[existing] != implementation)
            )
            {
                throw new InvalidOperationException($"Cannot import {name}/{arity} because the predicate is already registered.");
            }
        }

        foreach (var (name, arity, implementation) in imports)
        {
            if (!_idByFunctor.ContainsKey(_symbols.InternFunctor(name, arity)))
                Register(name, arity, implementation);
        }
    }

    /// <summary>Registers <paramref name="implementation"/> as <c>name/arity</c> and returns its identifier.</summary>
    public int Register(string name, int arity, PrologBuiltin implementation)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(implementation);

        var atom = _symbols.InternAtom(name);
        var functorId = _symbols.InternFunctor(atom, arity);
        var id = _implementations.Count;
        // Atom interning repairs unpaired surrogates. NameOf preserves the host's original spelling.
        if (name != _symbols.AtomName(atom))
            (_displayOverrides ??= [])[id] = $"{name}/{arity}";
        _implementations.Add(implementation);
        _retries.Add(null);
        _functors.Add(functorId);
        _idByFunctor[functorId] = id;
        return id;
    }

    /// <summary>
    /// Registers a native predicate that can yield more than one solution. The first call runs
    /// <paramref name="implementation"/>; each redo runs <paramref name="retry"/>. Either may call
    /// <see cref="Machine.PushRetry(long)"/> to offer a further solution.
    /// </summary>
    public int RegisterNondeterministic(string name, int arity, PrologBuiltin implementation, PrologRetry retry)
    {
        ArgumentNullException.ThrowIfNull(retry);

        var id = Register(name, arity, implementation);
        _retries[id] = retry;
        return id;
    }

    /// <summary>Looks up the builtin registered for a functor identifier.</summary>
    public bool TryGetId(int functorId, out int builtinId) => _idByFunctor.TryGetValue(functorId, out builtinId);

    /// <summary>Returns the display name of builtin <paramref name="builtinId"/>, such as <c>write/1</c>.</summary>
    public string NameOf(int builtinId) =>
        _displayOverrides?.GetValueOrDefault(builtinId) ?? _symbols.DescribeFunctor(_functors[builtinId]);

    // Each registration keeps its own ID even when a later one replaces the lookup for that functor.
    internal IReadOnlyList<int> RegisteredFunctors => _functors;

    // Registrations can be repeated or made out of functor order.
    internal void CopySortedFunctors(Span<int> destination)
    {
        var ordered = true;
        var previous = -1;
        var i = 0;
        foreach (var entry in _idByFunctor)
        {
            ordered &= entry.Key > previous;
            destination[i++] = entry.Key;
            previous = entry.Key;
        }
        if (!ordered)
            destination.Sort();
    }

    internal int DistinctFunctorCount => _idByFunctor.Count;

    internal PrologBuiltin Implementation(int builtinId) => _implementations[builtinId];

    internal PrologRetry Retry(int builtinId) =>
        _retries[builtinId] ?? throw new PrologException($"{NameOf(builtinId)} is not a nondeterministic builtin.");
}
