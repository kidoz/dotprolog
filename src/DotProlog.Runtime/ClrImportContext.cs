namespace DotProlog.Runtime;

/// <summary>Checked term conversions used by generated CLR import adapters.</summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public readonly ref partial struct ClrImportContext
{
    private readonly Machine _machine;

    /// <summary>Creates a context for one machine call.</summary>
    public ClrImportContext(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        _machine = machine;
    }

    private Cell Input(Cell term)
    {
        var value = _machine.Dereference(term);
        return value.IsReference ? throw PrologErrors.Instantiation(_machine) : value;
    }

    /// <summary>Reads an integer within the signed 32-bit range.</summary>
    public int ReadInt32(int index) => ReadInt32(_machine.Argument(index));

    /// <summary>Converts a term for a CLR Int32 argument or element.</summary>
    public int ReadInt32(Cell term) => (int)ReadInteger(term, int.MinValue, int.MaxValue, "int32");

    /// <summary>Reads an integer within the signed 64-bit range.</summary>
    public long ReadInt64(int index) => ReadInt64(_machine.Argument(index));

    /// <summary>Converts a term for a CLR Int64 argument or element.</summary>
    public long ReadInt64(Cell term) => ReadInteger(term, long.MinValue, long.MaxValue, "int64");

    private long ReadInteger(Cell term, long min, long max, string range)
    {
        var value = Input(term);
        switch (value.Tag)
        {
            case CellTag.Integer:
                if (value.Integer >= min && value.Integer <= max)
                    return value.Integer;
                break;
            case CellTag.BigInteger:
                var big = _machine.Symbols.GetBig(value.Index);
                if (big >= min && big <= max)
                    return (long)big;
                break;
            default:
                throw PrologErrors.Type(_machine, "integer", value);
        }
        throw PrologErrors.Representation(_machine, range);
    }

    /// <summary>Reads a finite float without integer coercion.</summary>
    public double ReadDouble(int index) => ReadDouble(_machine.Argument(index));

    /// <summary>Converts a term for a CLR Double argument or element.</summary>
    public double ReadDouble(Cell term)
    {
        var value = Input(term);
        return value.Tag == CellTag.Float
            ? Finite(_machine.Symbols.GetFloat(value.Index))
            : throw PrologErrors.Type(_machine, "float", value);
    }

    private double Finite(double value) =>
        double.IsFinite(value)
            ? value
            : throw PrologErrors.Evaluation(_machine, double.IsNaN(value) ? "undefined" : "float_overflow");

    /// <summary>Reads the atom true or false.</summary>
    public bool ReadBoolean(int index) => ReadBoolean(_machine.Argument(index));

    /// <summary>Converts a term for a CLR Boolean argument or element.</summary>
    public bool ReadBoolean(Cell term)
    {
        var value = Input(term);
        if (value.Tag != CellTag.Atom)
            throw PrologErrors.Type(_machine, "atom", value);
        return _machine.Symbols.AtomName(value.Index) switch
        {
            "true" => true,
            "false" => false,
            _ => throw PrologErrors.Domain(_machine, "boolean", value),
        };
    }

    /// <summary>Reads an atom without coercing other text representations.</summary>
    public string ReadAtom(Cell term) => ReadText(term, CellTag.Atom, "atom");

    /// <summary>Reads a Modern string term.</summary>
    public string ReadString(Cell term) => ReadText(term, CellTag.String, "string");

    private string ReadText(Cell term, CellTag tag, string expected)
    {
        var value = Input(term);
        return value.Tag == tag ? _machine.Symbols.AtomName(value.Index) : throw PrologErrors.Type(_machine, expected, value);
    }

    /// <summary>Checks the compound name and arity before exposing its field terms in order.</summary>
    public void ReadRecord(Cell term, string functor, scoped Span<Cell> fields)
    {
        var value = Input(term);
        if (value.Tag != CellTag.Structure)
            throw PrologErrors.Type(_machine, "compound", value);
        if (_machine.HeapAt(value.Index).Index != _machine.Symbols.InternFunctor(functor, fields.Length))
            throw PrologErrors.Domain(_machine, FormattableString.Invariant($"{functor}/{fields.Length}"), value);

        for (var i = 0; i < fields.Length; i++)
            fields[i] = _machine.HeapAt(value.Index + i + 1);
    }

    /// <summary>Builds a compound term after all property values have been converted.</summary>
    public Cell WriteRecord(string functor, scoped ReadOnlySpan<Cell> fields) =>
        _machine.CreateStructure(_machine.Symbols.InternFunctor(functor, fields.Length), fields);

    /// <summary>Converts a null record or provider failure to a catchable system error.</summary>
    public PrologException ProviderError() => PrologErrors.System(_machine);

    /// <summary>Copies a proper list into a new array in source order.</summary>
    public T[] ReadArray<T>(Cell term, Func<ClrImportContext, Cell, T> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);
        var list = Input(term);
        if (!TermList.TrySkip(_machine, list, out var length, out var tail))
            throw PrologErrors.Type(_machine, "list", list);
        if (tail.IsReference)
            throw PrologErrors.Instantiation(_machine);
        if (!TermList.IsEmpty(_machine, tail))
            throw PrologErrors.Type(_machine, "list", list);

        var items = new T[length];
        for (var i = 0; i < items.Length; i++)
        {
            _machine.CancellationToken.ThrowIfCancellationRequested();
            items[i] = convert(this, _machine.HeapAt(list.Index + 1));
            list = _machine.Dereference(_machine.HeapAt(list.Index + 2));
        }
        return items;
    }

    /// <summary>Converts a returned integer, promoting large values to big integers.</summary>
    public Cell WriteInteger(long value) =>
        Cell.FitsInteger(value) ? Cell.Integer60(value) : Cell.Big(_machine.Symbols.InternBig(value));

    /// <summary>Converts a finite double.</summary>
    public Cell WriteDouble(double value) => Cell.Float(_machine.Symbols.InternFloat(Finite(value)));

    /// <summary>Converts a boolean to the atom true or false.</summary>
    public Cell WriteBoolean(bool value) => Cell.Atom(_machine.Symbols.InternAtom(value ? "true" : "false"));

    /// <summary>Converts returned text to an atom.</summary>
    public Cell WriteAtom(string? value) => Cell.Atom(_machine.Symbols.InternAtom(value ?? throw PrologErrors.System(_machine)));

    /// <summary>Converts returned text to a Modern string.</summary>
    public Cell WriteString(string? value) =>
        Cell.String(_machine.Symbols.InternAtom(value ?? throw PrologErrors.System(_machine)));

    /// <summary>Copies a returned array or read-only list into a proper Prolog list.</summary>
    public Cell WriteList<T>(IReadOnlyList<T>? items, Func<ClrImportContext, T, Cell> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);
        if (items is null)
            throw PrologErrors.System(_machine);

        // Count and the indexer can run arbitrary provider code. Keep conversion and
        // machine exceptions outside those catches.
        int count;
        try
        {
            count = items.Count;
        }
        catch (Exception error) when (IsProviderError(error))
        {
            throw PrologErrors.System(_machine);
        }
        if (count < 0)
            throw PrologErrors.System(_machine);
        if (count > _machine.MaxHeapCells / 3)
            throw PrologErrors.Resource(_machine, "memory");

        var empty = Cell.Atom(_machine.Symbols.EmptyList);
        if (count == 0)
            return empty;
        // Reserve the entire spine first. Nested elements may grow the heap, so only
        // retain addresses, never references into the backing array.
        var start = _machine.ReserveHeap(3 * count);
        var pair = Cell.Functor(_machine.Symbols.ListFunctor);
        for (var i = 0; i < count; i++)
        {
            _machine.CancellationToken.ThrowIfCancellationRequested();
            T item;
            try
            {
                item = items[i];
            }
            catch (Exception error) when (IsProviderError(error))
            {
                throw PrologErrors.System(_machine);
            }
            var head = convert(this, item);
            var address = start + 3 * i;
            _machine.WriteHeap(address, pair);
            _machine.WriteHeap(address + 1, head);
            _machine.WriteHeap(address + 2, i + 1 == count ? empty : Cell.Structure(address + 3));
        }
        return Cell.Structure(start);
    }

    /// <summary>Whether to translate a provider exception into a catchable Prolog system error.</summary>
    public static bool IsProviderError(Exception error) =>
        error is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException);

    /// <summary>Unifies an integer return value.</summary>
    public bool Unify(int index, long value) => _machine.Unify(_machine.Argument(index), WriteInteger(value));

    /// <summary>Unifies a finite float return value.</summary>
    public bool Unify(int index, double value) => _machine.Unify(_machine.Argument(index), WriteDouble(value));

    /// <summary>Unifies the atom true or false, independently of predicate success.</summary>
    public bool Unify(int index, bool value) => _machine.Unify(_machine.Argument(index), WriteBoolean(value));
}
