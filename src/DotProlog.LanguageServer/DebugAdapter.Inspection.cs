using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal sealed partial class DebugAdapter
{
    private static JsonObject Scope(string name, int reference, bool expensive) =>
        new()
        {
            ["name"] = name,
            ["variablesReference"] = reference,
            ["expensive"] = expensive,
        };

    private static IEnumerable<T> Page<T>(IEnumerable<T> items, JsonObject args, string from = "start", string length = "count")
    {
        var count = args[length]?.GetValue<int>() ?? 0;
        var rest = items.Skip(args[from]?.GetValue<int>() ?? 0);
        return count > 0 ? rest.Take(count) : rest;
    }

    private int HandleFor(Cell cell)
    {
        if (cell.Tag != CellTag.Structure)
            return 0;
        if (_handles.TryGetValue(cell, out var handle))
            return handle;
        handle = ++_nextFrame;
        _handles[cell] = handle;
        _terms[handle] = cell;
        return handle;
    }

    private JsonObject Variables(JsonObject args)
    {
        var id = args["variablesReference"]?.GetValue<int>() ?? 0;
        if (_frames.Count == 0)
            throw new InvalidOperationException("The program is running.");
        var variables = new JsonArray();
        void Add(string name, string text, int reference = 0)
        {
            variables.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["name"] = name,
                        ["value"] = text,
                        ["variablesReference"] = reference,
                    }
            );
        }
        if (id == _choices)
        {
            var index = 0;
            foreach (var text in Page(_debugger!.Alternatives(), args).Take(1024))
                Add($"Alternative {++index}", text);
        }
        else if (id == _database)
        {
            foreach (var (name, text) in Page(_debugger!.Database(), args).Take(256))
                Add(name, text);
        }
        else
        {
            IEnumerable<(string Name, Cell Value)> values = _terms.TryGetValue(id, out var cell)
                ? _debugger!.Children(cell)
                : FindFrame(args["variablesReference"]).Variables.Select(pair => (pair.Key, pair.Value));
            foreach (var (name, value) in Page(values, args).Take(1024))
                Add(name, _debugger!.Value(value), HandleFor(value));
        }
        return new JsonObject { ["variables"] = variables };
    }

    private JsonObject SetFunctions(JsonObject args)
    {
        _functions.Clear();
        var result = new JsonArray();
        foreach (var item in args["breakpoints"]?.AsArray() ?? [])
        {
            var name = item?["name"]?.GetValue<string>()?.Trim() ?? "";
            var rule = new DebugBreakpoint(++_nextBreakpoint, item);
            var slash = name.LastIndexOf('/');
            var error =
                slash > 0
                && int.TryParse(name.AsSpan(slash + 1), System.Globalization.CultureInfo.InvariantCulture, out var arity)
                && arity >= 0
                    ? rule.Error
                    : "Enter name/arity or module:name/arity.";
            if (error is null)
                _functions[name] = rule;
            result.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["id"] = rule.Id,
                        ["verified"] = error is null,
                        ["message"] = error,
                    }
            );
        }
        return new JsonObject { ["breakpoints"] = result };
    }

    private bool FunctionHit(string name, bool entry, Func<string, string?> lookup, Action<string> log)
    {
        var local = name[(name.LastIndexOf(':') + 1)..];
        if (!entry && local is not ("asserta/1" or "assertz/1" or "retract/1" or "retractall/1"))
            return false;
        return (_functions.GetValueOrDefault(name) ?? _functions.GetValueOrDefault(local))?.Stops(lookup, log) == true;
    }

    private void Trace(string port, SourceDebugger.Point point, string name)
    {
        if (!_trace && _tracePredicate is null)
            return;
        if (_tracePredicate is { } filter && name != filter && !name.EndsWith(":" + filter, StringComparison.Ordinal))
            return;
        Output("console", $"{port} {name}  ({Path.GetFileName(point.File)}:{point.Line})\n");
    }

    private void Returned(SourceDebugger.Point point, int frame)
    {
        if (_noDebug)
            return;
        lock (_gate)
        {
            Trace("Exit", point, point.Name);
            if (_step != "nextSolution" || frame > _pausedFrame)
                return;
            Stop(point, frame, "step");
        }
        _resume.Wait(_stop.Token);
    }

    private void Transfer(string port, int frame)
    {
        lock (_gate)
        {
            if (_previousPoint is not { } point)
                return;
            Trace(port, point, point.Goal ?? point.Name);
            if (port == "Redo")
            {
                // A restored environment can reuse the same stack offset for
                // different locals. Wait for a new source point before reading it.
                _previousFrame = int.MinValue;
                if (_step == "nextRedo")
                    _pendingStep = true;
                return;
            }
            if (!_breakOnFailure && _step != "nextFailure")
                return;
            if (frame != _previousFrame)
            {
                _pendingStep = true;
                return;
            }
            Stop(point, frame, "step");
        }
        _resume.Wait(_stop.Token);
    }

    private void ExceptionThrown(PrologException exception, int frame)
    {
        lock (_gate)
        {
            if (_previousPoint is not { } point)
                return;
            Trace("Exception", point, point.Goal ?? point.Name);
            if (!_breakOnException && !_exceptionFilter)
                return;
            _exception = exception.Message;
            // An unmatched catch may already have unwound the throwing frame.
            if (frame != _previousFrame)
                point = point with { Count = 0 };
            Stop(point, frame, "exception");
        }
        _resume.Wait(_stop.Token);
    }
}
