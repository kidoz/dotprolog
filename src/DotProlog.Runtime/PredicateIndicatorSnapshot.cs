using System.Runtime.InteropServices;

namespace DotProlog.Runtime;

/// <summary>One current_predicate/1 enumeration, shared by plain and module-aware calls.</summary>
internal sealed class PredicateIndicatorSnapshot
{
    private readonly Machine _machine;
    private readonly Cell _pattern;
    private readonly int _slash;
    private readonly string? _name;
    private readonly long? _arity;
    private readonly List<Cell> _matches = [];

    internal PredicateIndicatorSnapshot(Machine machine, Cell pattern)
    {
        _machine = machine;
        _pattern = pattern;
        _slash = machine.Symbols.InternFunctor("/", 2);
        if (pattern.Tag == CellTag.Reference)
        {
            return;
        }

        if (pattern.Tag != CellTag.Structure || machine.HeapAt(pattern.Index).Index != _slash)
        {
            throw PrologErrors.Type(machine, "predicate_indicator", pattern);
        }

        var name = machine.Dereference(machine.HeapAt(pattern.Index + 1));
        var arity = machine.Dereference(machine.HeapAt(pattern.Index + 2));
        if (name.Tag is not (CellTag.Reference or CellTag.Atom))
        {
            throw PrologErrors.Type(machine, "predicate_indicator", pattern);
        }

        _name = name.Tag == CellTag.Atom ? machine.Symbols.AtomName(name.Index) : null;
        // An arity above max_arity is a valid filter that cannot match a procedure.
        _arity = arity.Tag switch
        {
            CellTag.Reference => null,
            CellTag.Integer when arity.Integer >= 0 => arity.Integer,
            CellTag.BigInteger when machine.Symbols.GetBig(arity.Index).Sign >= 0 => long.MaxValue,
            _ => throw PrologErrors.Type(machine, "predicate_indicator", pattern),
        };
    }

    internal void Add(string name, int arity)
    {
        if ((_name is not null && _name != name) || (_arity.HasValue && _arity != arity))
        {
            return;
        }

        var candidate = _machine.CreateStructure(_slash, [Cell.Atom(_machine.Symbols.InternAtom(name)), Cell.Integer60(arity)]);
        if (_machine.CanUnify(_pattern, candidate))
        {
            _matches.Add(candidate);
        }
    }

    internal bool First()
    {
        if (_matches.Count == 0)
        {
            return false;
        }

        if (_matches.Count > 1)
        {
            // The retry choice point keeps the remaining answers live until exhaustion, cut or unwind.
            var tail = TermList.Build(_machine, CollectionsMarshal.AsSpan(_matches)[1..]);
            _machine.PushRetry((long)tail.Index + 1);
        }

        return _machine.Unify(_pattern, _matches[0]);
    }

    internal static bool Retry(Machine machine, Cell pattern, long state)
    {
        var address = checked((int)(state - 1));
        var tail = machine.HeapAt(address + 2);
        if (!TermList.IsEmpty(machine, tail))
        {
            machine.PushRetry((long)tail.Index + 1);
        }

        return machine.Unify(pattern, machine.HeapAt(address + 1));
    }
}
