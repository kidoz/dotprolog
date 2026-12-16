using DotProlog.Runtime;

namespace DotProlog.Compiler;

/// <summary>
/// A compiled goal that a host can ask for answers, one at a time.
/// </summary>
/// <remarks>
/// <para>
/// The goal is compiled once and can be run again; each call to <see cref="Solutions"/> starts it
/// from the beginning. Solutions are produced lazily — the engine is resumed only when the consumer
/// asks for the next one — so an infinite goal is fine as long as the consumer stops taking.
/// </para>
/// <para>
/// A machine runs one goal at a time. Nested calls while an enumeration is active throw
/// InvalidOperationException. Finish or dispose the enumeration before reusing the engine.
/// Do not use an engine from more than one thread.
/// </para>
/// </remarks>
public sealed class PrologQuery
{
    private readonly PrologEngine _engine;
    private readonly int _address;
    private readonly QueryVariables _variableNames;

    internal PrologQuery(PrologEngine engine, int address, string[] variableNames)
    {
        _engine = engine;
        _address = address;
        _variableNames = new QueryVariables(variableNames);
    }

    /// <summary>The query's variables, in the order they appear in the goal.</summary>
    public IReadOnlyList<string> VariableNames => _variableNames;

    /// <summary>Enumerates every answer, resuming the engine on each step.</summary>
    public IEnumerable<PrologSolution> Solutions()
    {
        var machine = _engine.Machine;

        // Held by this enumerator: disposed, it ends the call; collected unfired, it gives the
        // engine up as well, so an abandoned enumeration cannot lock it for good.
        using var lease = HostCallLease.Acquire(machine);
        var result = machine.RunHost(_address);

        while (result == RunResult.Success)
        {
            yield return Capture(machine);
            result = machine.RedoHost();
        }
    }

    /// <summary>Proves the goal once and reports whether it succeeded.</summary>
    public bool Prove()
    {
        var machine = _engine.Machine;
        machine.AcquireHostCall();
        try
        {
            return machine.RunHost(_address) == RunResult.Success;
        }
        finally
        {
            machine.ReleaseHostCall();
        }
    }

    /// <summary>Returns the first answer, or <see langword="null"/> when the goal fails.</summary>
    public PrologSolution? FirstOrDefault()
    {
        var machine = _engine.Machine;
        machine.AcquireHostCall();
        try
        {
            return machine.RunHost(_address) == RunResult.Success ? Capture(machine) : null;
        }
        finally
        {
            machine.ReleaseHostCall();
        }
    }

    private PrologSolution Capture(Machine machine)
    {
        var count = _variableNames.Count;
        if (count == 0)
            return new PrologSolution(_variableNames, []);

        // Validate the holder before copying anything from the machine. Redo
        // can reclaim every cell referenced by this answer.
        var holder = machine.Dereference(machine.QueryBindings);
        if (holder.Tag != CellTag.Structure || machine.Symbols.GetFunctor(machine.HeapAt(holder.Index).Index).Arity != count)
        {
            throw new PrologException("A goal replaced the query's bindings, so its answer cannot be read.");
        }

        var start = holder.Index + 1;
        if (count == 1)
            return new PrologSolution(_variableNames, PrologValue.FromTerm(machine, machine.HeapAt(start)));

        var values = new PrologValue[count];
        for (var i = 0; i < count; i++)
            values[i] = PrologValue.FromTerm(machine, machine.HeapAt(start + i));
        return new PrologSolution(_variableNames, values);
    }
}
