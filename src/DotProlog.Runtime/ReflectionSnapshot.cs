using System.Runtime.InteropServices;

namespace DotProlog.Runtime;

/// <summary>Collects the matching answers to one reflection call before it yields its first binding.</summary>
internal readonly struct ReflectionSnapshot(Machine machine, Cell pattern)
{
    private readonly List<Cell> _matches = [];

    internal void Add(Cell candidate)
    {
        if (machine.CanUnify(pattern, candidate))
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
            var tail = TermList.Build(machine, CollectionsMarshal.AsSpan(_matches)[1..]);
            machine.PushRetry((long)tail.Index + 1);
        }

        return machine.Unify(pattern, _matches[0]);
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
