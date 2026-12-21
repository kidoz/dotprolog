using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Source points and live environments for one dedicated bytecode engine.</summary>
internal sealed partial class SourceDebugger
{
    private readonly PrologEngine _engine;
    internal Action<Point, int>? Returned { get; set; }
    private readonly Dictionary<int, Point> _exits = [];
    private readonly Dictionary<int, Point> _points = [];
    private readonly Dictionary<int, Point> _callers = [];
    private readonly Action<string, int> _loaded;

    internal SourceDebugger(PrologEngine engine, Action<string, int> loaded, Action<Point, int> visit)
    {
        _engine = engine;
        _loaded = loaded;
        // A source address must stay stable even after a dynamic clause is retracted.
        engine.Program.ReuseDynamicCode = false;
        engine.SourceMap = new CompilationSourceMap { Debugger = this };
        engine.Machine.DebugPoint = (address, frame) =>
        {
            if (_points.TryGetValue(address, out var point))
                visit(point, frame);
            else if (_exits.TryGetValue(address, out point))
                Returned?.Invoke(point, frame);
        };
    }

    internal Clause? BeginClause(string? file, string name, int arity) =>
        file is null
            ? null
            : new(this, file, name == "$directive" ? "directive" : $"{ModuleProcedureName.Display(name)}/{arity}");

    internal sealed record Point(
        string File,
        string Name,
        int Line,
        int Column,
        bool Entry,
        List<KeyValuePair<string, int>> Variables,
        int Count,
        string? Goal
    )
    {
        internal IEnumerable<KeyValuePair<string, int>> Slots => Variables.Take(Count);
    }

    internal sealed class Clause(SourceDebugger debugger, string file, string name)
    {
        private Point? _current;

        // A clause only appends named slots. Share the list and save its initialized
        // prefix at each point, so long goal sequences need linear debug metadata.
        private readonly List<KeyValuePair<string, int>> _slots = [];

        internal void AddVariable(string variable, int slot) => _slots.Add(new(variable, slot));

        internal void Mark(SourceSpan span, string? goal = null)
        {
            if (span.Line < 1 || span.Length == 0)
                return;
            var program = debugger._engine.Program;
            var address = program.Emit(OpCode.Jump, program.CodeLength + 2);
            _current = new Point(file, name, span.Line, span.Column, _current is null, _slots, _slots.Count, goal);
            debugger._points.Add(address, _current);
            debugger._loaded(file, span.Line);
        }

        internal void Exit()
        {
            if (_current is null)
                return;
            var program = debugger._engine.Program;
            var address = program.Emit(OpCode.Jump, program.CodeLength + 2);
            debugger._exits.Add(address, _current with { Count = _slots.Count });
        }

        internal void RecordCaller()
        {
            if (_current is not null)
                debugger._callers[debugger._engine.Program.CodeLength] = _current with { Count = _slots.Count };
        }
    }

    // Follow restored VM links, including across hidden library frames. No separate call
    // stack to unwind when a choice point, catch, or cut transfers control.
    internal IEnumerable<(Point Point, int Frame)> Frames(Point point, int frame)
    {
        yield return (point, frame);
        while (frame >= 0)
        {
            var (parent, address) = _engine.Machine.DebugCaller(frame);
            if (parent >= 0 && _callers.TryGetValue(address, out var caller))
                yield return (caller, parent);
            frame = parent;
        }
    }

    internal void Observe(Action<string, int> transfer, Action<PrologException, int> error)
    {
        _engine.Machine.DebugTransfer = transfer;
        _engine.Machine.DebugException = error;
    }

    internal IEnumerable<string> Alternatives()
    {
        foreach (var (address, continuation) in _engine.Machine.DebugChoices())
        {
            var owner = _callers.GetValueOrDefault(continuation);
            yield return owner is null
                ? $"VM retry at {address}"
                : $"{owner.Goal} from {owner.Name} line {owner.Line} (retry {address})";
        }
    }

    internal IEnumerable<(string Name, string Text)> Database()
    {
        var program = _engine.Program;
        using var scratch = new Machine(program);
        foreach (var (id, predicate) in program.DynamicPredicates)
        {
            var functor = program.Symbols.GetFunctor(id);
            var encoded = program.Symbols.AtomName(functor.NameAtom);
            var name = ModuleProcedureName.Display(encoded);
            var prefix = Preview(scratch, Cell.Atom(functor.NameAtom));
            var index = 0;
            for (var clause = predicate.First; clause is not null; clause = clause.Next)
            {
                if (!clause.IsVisibleAt(program.Generation))
                    continue;
                var text = "…";
                if (clause.Term.Count <= 8192)
                {
                    text = PreviewClause(scratch, clause);
                    if (name != encoded && text.StartsWith(prefix, StringComparison.Ordinal))
                        text = name + text[prefix.Length..];
                    if (text.EndsWith(":-true", StringComparison.Ordinal))
                        text = text[..^6];
                }
                yield return ($"{name}/{functor.Arity} [{++index}]", text);
            }
        }
    }

    private static string PreviewClause(Machine scratch, DynamicClause clause)
    {
        using var temporary = new Machine.TemporaryHeap(scratch);
        var origin = clause.Term.Materialize(scratch);
        return Preview(scratch, scratch.HeapAt(origin + clause.TermRoot));
    }

    internal Cell Slot(int frame, int slot) => _engine.Machine.Dereference(_engine.Machine.DebugSlot(frame, slot));

    internal IEnumerable<(string Name, Cell Value)> Children(Cell root)
    {
        var machine = _engine.Machine;
        if (root.Tag != CellTag.Structure)
            yield break;
        var id = machine.HeapAt(root.Index).Index;
        if (id != machine.Symbols.ListFunctor)
        {
            var count = machine.Symbols.GetFunctor(id).Arity;
            for (var i = 1; i <= count; i++)
                yield return ($"arg({i})", machine.Dereference(machine.HeapAt(root.Index + i)));
            yield break;
        }
        HashSet<int> seen = [];
        while (root.Tag == CellTag.Structure && machine.HeapAt(root.Index).Index == id && seen.Add(root.Index))
        {
            if (seen.Count > 256)
            {
                yield return ("Remaining list", root);
                yield break;
            }
            yield return ($"[{seen.Count - 1}]", machine.Dereference(machine.HeapAt(root.Index + 1)));
            root = machine.Dereference(machine.HeapAt(root.Index + 2));
        }
        if (root.Tag != CellTag.Atom || root.Index != machine.Symbols.EmptyList)
            yield return ("Tail", root);
    }

    internal string Value(int frame, int slot) => Value(Slot(frame, slot));

    internal string Value(Cell cell) => Preview(_engine.Machine, cell);

    private static string Preview(Machine machine, Cell cell)
    {
        using var output = new PreviewWriter();
        try
        {
            TermWriter.Write(machine, cell, output, quoted: true);
        }
        catch (InvalidDataException)
        {
            return output.ToString() + "…";
        }
        return output.ToString();
    }

    // A compact shared term can have exponentially large printed output.
    private sealed class PreviewWriter() : StringWriter(System.Globalization.CultureInfo.InvariantCulture)
    {
        public override void Write(string? value)
        {
            if (value is null)
                return;
            var remaining = Math.Max(0, 4096 - GetStringBuilder().Length);
            if (value.Length > remaining)
            {
                if (remaining > 0 && char.IsHighSurrogate(value[remaining - 1]))
                    remaining--;
                GetStringBuilder().Append(value, 0, remaining);
                throw new InvalidDataException("Term exceeds the debugger preview limit.");
            }
            base.Write(value);
        }
    }
}
