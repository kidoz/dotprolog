namespace DotProlog.Runtime;

/// <summary>
/// The operator definitions in force while reading. A table starts from the ISO default set and can
/// be extended or overridden through <see cref="Define"/>, which is what <c>op/3</c> maps onto.
/// </summary>
public sealed class OperatorTable
{
    private readonly bool _includeExtensions;
    private readonly Dictionary<string, PrologOperator> _prefix = [];
    private readonly Dictionary<string, PrologOperator> _infixOrPostfix = [];
    private readonly List<PrologOperator[]> _versions = [];

    // Every version ever appended has a token of its own, and a reset does not start the tokens
    // over. A retry state taken before a reset therefore names no version afterwards instead of a
    // different one, and the enumeration ends rather than reading whatever took its index.
    private int _firstToken;
    private int _token;

    /// <summary>Creates a table containing the ISO default operators.</summary>
    public OperatorTable()
        : this(includeExtensions: true) { }

    /// <summary>Creates the ISO table and optionally adds DotProlog's predefined extensions.</summary>
    internal OperatorTable(bool includeExtensions)
    {
        _includeExtensions = includeExtensions;
        DefineDefaults(includeExtensions);
        AddVersion();
    }

    private OperatorTable(OperatorTable source)
    {
        _includeExtensions = source._includeExtensions;
        ReplaceWith(source);
    }

    /// <summary>The token of the immutable operator-table version current when this property is read.</summary>
    internal int Version => _token - 1;

    /// <summary>
    /// Installs an operator. A priority of zero removes the definition in the matching class
    /// (prefix, or infix/postfix), matching <c>op/3</c>.
    /// </summary>
    public void Define(int priority, OperatorType type, string name)
    {
        if (SetDefinition(priority, type, name))
        {
            AddVersion();
        }
    }

    // Only the completed table is visible when installing defaults or replacing reader state.
    private bool SetDefinition(int priority, OperatorType type, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(priority);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(priority, 1200);

        var target = type is OperatorType.Fx or OperatorType.Fy ? _prefix : _infixOrPostfix;
        if (priority == 0)
        {
            return target.Remove(name);
        }

        var definition = new PrologOperator(priority, type, name);
        if (target.TryGetValue(name, out var previous) && previous == definition)
        {
            return false;
        }

        target[name] = definition;
        return true;
    }

    /// <summary>Looks up a prefix definition for <paramref name="name"/>.</summary>
    public bool TryGetPrefix(string name, out PrologOperator op) => _prefix.TryGetValue(name, out op);

    /// <summary>Looks up an infix or postfix definition for <paramref name="name"/>.</summary>
    public bool TryGetInfixOrPostfix(string name, out PrologOperator op) => _infixOrPostfix.TryGetValue(name, out op);

    /// <summary>Reads trusted processor library soft cut without predefining it for strict user text.</summary>
    internal bool TryGetReadableInfixOrPostfix(string name, bool isoReading, out PrologOperator op)
    {
        if (TryGetInfixOrPostfix(name, out op))
        {
            return true;
        }

        if (isoReading || _includeExtensions || name != "*->")
        {
            return false;
        }

        op = new PrologOperator(1050, OperatorType.Xfy, name);
        return true;
    }

    /// <summary>Whether <paramref name="name"/> has any operator definition.</summary>
    public bool IsOperator(string name) => _prefix.ContainsKey(name) || _infixOrPostfix.ContainsKey(name);

    /// <summary>
    /// Every definition, ordered by name and then by specifier. The order is fixed rather than
    /// insertion-dependent so that <c>current_op/3</c> enumerates the same way every run.
    /// </summary>
    public PrologOperator[] All() => _versions[^1];

    /// <summary>Creates an independent table containing exactly the current definitions.</summary>
    public OperatorTable Copy() => new(this);

    /// <summary>Replaces every definition with the current definitions of another table.</summary>
    public void ReplaceWith(OperatorTable source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _prefix.Clear();
        _infixOrPostfix.Clear();
        _prefix.EnsureCapacity(source._prefix.Count);
        _infixOrPostfix.EnsureCapacity(source._infixOrPostfix.Count);
        foreach (var definition in source.All())
        {
            SetDefinition(definition.Priority, definition.Type, definition.Name);
        }
        ResetVersions();
    }

    /// <summary>Removes every operator definition.</summary>
    public void Clear()
    {
        _prefix.Clear();
        _infixOrPostfix.Clear();
        ResetVersions();
    }

    // Drops every earlier version and starts a new one with a token of its own.
    private void ResetVersions()
    {
        _firstToken = _token;
        _versions.Clear();
        AddVersion();
    }

    /// <summary>
    /// The definitions held by the version <paramref name="token"/> names, when that version still
    /// exists. A version is dropped when the table is replaced or cleared.
    /// </summary>
    internal bool TryEntries(int token, out ReadOnlySpan<PrologOperator> entries)
    {
        var index = token - _firstToken;
        if ((uint)index < (uint)_versions.Count)
        {
            entries = _versions[index];
            return true;
        }

        entries = default;
        return false;
    }

    /// <summary>The highest priority of any definition for <paramref name="name"/>, or zero if it is not an operator.</summary>
    public int MaxPriority(string name)
    {
        var priority = 0;
        if (_prefix.TryGetValue(name, out var prefix))
        {
            priority = prefix.Priority;
        }

        if (_infixOrPostfix.TryGetValue(name, out var other) && other.Priority > priority)
        {
            priority = other.Priority;
        }

        return priority;
    }

    /// <summary>
    /// Reports the ISO permission conflict that would prevent a definition. This is shared with the
    /// reader so an invalid <c>op/3</c> directive never changes parsing before the runtime goal
    /// raises its error.
    /// </summary>
    internal OperatorDefinitionConflict DefinitionConflict(int priority, OperatorType type, string name)
    {
        if (name == ",")
        {
            return OperatorDefinitionConflict.Modify;
        }

        if (priority == 0)
        {
            return OperatorDefinitionConflict.None;
        }

        var requestedInfix = type is OperatorType.Xfx or OperatorType.Xfy or OperatorType.Yfx;
        if (name is "[]" or "{}" || (name == "|" && (priority <= 1000 || !requestedInfix)))
        {
            return OperatorDefinitionConflict.Create;
        }

        var requestedPostfix = type is OperatorType.Xf or OperatorType.Yf;
        if (
            (requestedInfix || requestedPostfix)
            && _infixOrPostfix.TryGetValue(name, out var existing)
            && existing.IsInfix != requestedInfix
        )
        {
            return OperatorDefinitionConflict.Create;
        }

        return OperatorDefinitionConflict.None;
    }

    private void DefineDefaults(bool includeExtensions)
    {
        SetDefinition(1200, OperatorType.Xfx, ":-");
        SetDefinition(1200, OperatorType.Xfx, "-->");
        SetDefinition(1200, OperatorType.Fx, ":-");
        SetDefinition(1200, OperatorType.Fx, "?-");
        SetDefinition(1100, OperatorType.Xfy, ";");
        SetDefinition(1105, OperatorType.Xfy, "|");
        SetDefinition(1050, OperatorType.Xfy, "->");
        SetDefinition(1000, OperatorType.Xfy, ",");
        SetDefinition(900, OperatorType.Fy, "\\+");

        foreach (
            var name in (string[])
                ["=", "\\=", "==", "\\==", "@<", "@>", "@=<", "@>=", "=..", "is", "=:=", "=\\=", "<", ">", "=<", ">="]
        )
        {
            SetDefinition(700, OperatorType.Xfx, name);
        }

        SetDefinition(600, OperatorType.Xfy, ":");
        foreach (var name in (string[])["+", "-", "/\\", "\\/"])
        {
            SetDefinition(500, OperatorType.Yfx, name);
        }

        foreach (var name in (string[])["*", "/", "//", "rem", "mod", "div", "<<", ">>"])
        {
            SetDefinition(400, OperatorType.Yfx, name);
        }

        SetDefinition(200, OperatorType.Xfx, "**");
        SetDefinition(200, OperatorType.Xfy, "^");
        SetDefinition(200, OperatorType.Fy, "-");
        SetDefinition(200, OperatorType.Fy, "+");
        SetDefinition(200, OperatorType.Fy, "\\");

        if (!includeExtensions)
        {
            return;
        }

        foreach (var name in (string[])["meta_predicate", "module", "use_module"])
        {
            SetDefinition(1150, OperatorType.Fx, name);
        }

        SetDefinition(1050, OperatorType.Xfy, "*->");
        SetDefinition(500, OperatorType.Yfx, "xor");

        foreach (var name in (string[])["dynamic", "discontiguous", "ensure_loaded", "include", "initialization", "multifile"])
        {
            SetDefinition(1150, OperatorType.Fx, name);
        }

        SetDefinition(990, OperatorType.Xfx, ":=");
        SetDefinition(400, OperatorType.Yfx, "rdiv");
        SetDefinition(100, OperatorType.Yfx, ".");
        SetDefinition(1, OperatorType.Fx, "$");
    }

    private void AddVersion()
    {
        _token++;
        _versions.Add([
            .. _prefix
                .Values.Concat(_infixOrPostfix.Values)
                .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                .ThenBy(entry => entry.Type),
        ]);
    }
}

internal enum OperatorDefinitionConflict
{
    None,
    Create,
    Modify,
}
