using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Source points and live environments for one dedicated bytecode engine.</summary>
internal sealed class SourceDebugger
{
    private readonly PrologEngine _engine;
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
        int Count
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

        internal void Mark(SourceSpan span)
        {
            if (span.Line < 1 || span.Length == 0)
                return;
            var program = debugger._engine.Program;
            var address = program.Emit(OpCode.Jump, program.CodeLength + 2);
            _current = new Point(file, name, span.Line, span.Column, _current is null, _slots, _slots.Count);
            debugger._points.Add(address, _current);
            debugger._loaded(file, span.Line);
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

    internal string Value(int frame, int slot)
    {
        var machine = _engine.Machine;
        using var output = new PreviewWriter();
        try
        {
            TermWriter.Write(machine, machine.DebugSlot(frame, slot), output, quoted: true);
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
