using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

// Each session has a dedicated process. Only the worker touches the VM. The request
// loop sees immutable snapshots and can interrupt a stop or a blocking read.
internal sealed class DebugAdapter : IDisposable
{
    private readonly Stream _output;
    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEventSlim _resume = new();
    private readonly Lock _gate = new();
    private readonly DebugInput _input;
    private readonly DebugOutput _stdout;
    private readonly DebugOutput _stderr;
    private readonly Dictionary<string, Dictionary<int, int>> _breakpoints = new(DocumentSnapshot.KeyComparer);
    private readonly Dictionary<string, HashSet<int>> _lines = new(DocumentSnapshot.KeyComparer);
    private readonly List<Frame> _frames = [];
    private int _sequence;
    private int _nextBreakpoint;
    private int _nextFrame;
    private int _pausedFrame;
    private SourceDebugger.Point? _previousPoint;
    private int _previousFrame;
    private string _step = "continue";
    private string? _program;
    private PrologLanguageMode _mode;
    private bool _noDebug;
    private Task? _worker;
    private SourceDebugger? _debugger;

    private sealed record Frame(int Id, SourceDebugger.Point Point, Dictionary<string, string> Variables);

    internal DebugAdapter(Stream output)
    {
        _output = output;
        _stdout = new(text => Output("stdout", text));
        _stderr = new(text => Output("stderr", text));
        _input = new(Flush, _stop.Token);
    }

    public void Dispose()
    {
        _output.Dispose();
        _input.Dispose();
        _stdout.Dispose();
        _stderr.Dispose();
        _resume.Dispose();
        _stop.Dispose();
    }

    internal async Task<int> RunAsync(Stream input)
    {
        // DAP and LSP share Content-Length framing and UTF-8 JSON.
        var reader = new LspMessageReader(input);
        await using var lifetime = reader.ConfigureAwait(false);
        try
        {
            while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { Body: JsonObject request })
            {
                lock (_gate)
                {
                    if (!Handle(request))
                        break;
                }
            }
        }
        finally
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            if (_worker is not null)
                await _worker.ConfigureAwait(false);
        }
        return 0;
    }

    private bool Handle(JsonObject request)
    {
        var command = request["command"]?.GetValue<string>() ?? "";
        void Reply(JsonObject? body = null, string? error = null) =>
            Send(
                new JsonObject
                {
                    ["type"] = "response",
                    ["request_seq"] = request["seq"]?.GetValue<int>(),
                    ["command"] = command,
                    ["success"] = error is null,
                    ["message"] = error,
                    ["body"] = body ?? new JsonObject(),
                }
            );

        try
        {
            var args = request["arguments"]?.AsObject() ?? new JsonObject();
            switch (command)
            {
                case "initialize":
                    Reply(
                        new JsonObject
                        {
                            ["supportsConfigurationDoneRequest"] = true,
                            ["supportsTerminateRequest"] = true,
                            ["supportsEvaluateForHovers"] = true,
                        }
                    );
                    break;
                case "launch":
                    if (_program is not null)
                        throw new InvalidOperationException("Already launched.");
                    var file = args["program"]?.GetValue<string>();
                    if (
                        !Path.IsPathFullyQualified(file ?? "")
                        || !File.Exists(file)
                        || !file.EndsWith(".pl", StringComparison.OrdinalIgnoreCase)
                    )
                        throw new InvalidOperationException("Choose an existing .pl file using its absolute path.");
                    if (!PrologLanguageModes.TryParse(args["mode"]?.GetValue<string>() ?? "modern", out _mode))
                        throw new InvalidOperationException("Expected modern or strict-iso mode.");
                    _noDebug = args["noDebug"]?.GetValue<bool>() ?? false;
                    _step = args["stopOnEntry"]?.GetValue<bool>() == true ? "entry" : "continue";
                    _program = Path.GetFullPath(file);
                    Reply();
                    Event("initialized");
                    break;
                case "setBreakpoints":
                    Reply(SetBreakpoints(args));
                    break;
                case "setExceptionBreakpoints":
                    Reply();
                    break;
                case "configurationDone":
                    if (_program is null || _worker is not null)
                        throw new InvalidOperationException("Expected one launch.");
                    Reply();
                    _worker = Task.Run(RunProgram);
                    break;
                case "threads":
                    Reply(new JsonObject { ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Prolog" }) });
                    break;
                case "stackTrace":
                    var frames = new JsonArray();
                    foreach (var frame in _frames)
                        frames.Add(
                            (JsonNode)
                                new JsonObject
                                {
                                    ["id"] = frame.Id,
                                    ["name"] = frame.Point.Name,
                                    ["line"] = frame.Point.Line,
                                    ["column"] = frame.Point.Column,
                                    ["source"] = Source(frame.Point.File),
                                }
                        );
                    Reply(new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = frames.Count });
                    break;
                case "scopes":
                    var scope = FindFrame(args["frameId"]);
                    Reply(
                        new JsonObject
                        {
                            ["scopes"] = new JsonArray(
                                new JsonObject
                                {
                                    ["name"] = "Clause variables",
                                    ["variablesReference"] = scope.Id,
                                    ["expensive"] = false,
                                }
                            ),
                        }
                    );
                    break;
                case "variables":
                    var variables = new JsonArray();
                    foreach (var (name, value) in FindFrame(args["variablesReference"]).Variables)
                        variables.Add(
                            (JsonNode)
                                new JsonObject
                                {
                                    ["name"] = name,
                                    ["value"] = value,
                                    ["variablesReference"] = 0,
                                }
                        );
                    Reply(new JsonObject { ["variables"] = variables });
                    break;
                case "evaluate":
                    var expression = args["expression"]?.GetValue<string>() ?? "";
                    string result;
                    if (_frames.Count == 0 && args["context"]?.GetValue<string>() == "repl" && _worker is { IsCompleted: false })
                    {
                        _input.Submit(expression);
                        result = "";
                    }
                    else
                    {
                        var frame = FindFrame(args["frameId"]);
                        result =
                            frame.Variables.GetValueOrDefault(expression.Trim())
                            ?? throw new InvalidOperationException("Unknown clause variable.");
                    }
                    Reply(new JsonObject { ["result"] = result, ["variablesReference"] = 0 });
                    break;
                case "pause":
                    if (_noDebug || _frames.Count != 0)
                        throw new InvalidOperationException("No running debug session.");
                    _step = "pause";
                    Reply();
                    break;
                case "continue":
                case "stepIn":
                case "stepOut":
                case "next":
                    if (_frames.Count == 0)
                        throw new InvalidOperationException("Program is not stopped.");
                    _step = command;
                    _frames.Clear();
                    Reply();
                    _resume.Set();
                    break;
                case "terminate":
                case "disconnect":
                    Reply();
                    return false;
                default:
                    Reply(error: $"Unsupported request: {command}");
                    break;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or FormatException)
        {
            Reply(error: error.Message);
        }
        return true;
    }

    private Frame FindFrame(JsonNode? id) =>
        (id is null ? _frames.FirstOrDefault() : _frames.Find(frame => frame.Id == id.GetValue<int>()))
        ?? throw new InvalidOperationException("Select a stopped frame.");

    private static JsonObject Source(string file) => new() { ["path"] = file, ["name"] = Path.GetFileName(file) };

    private static JsonObject Breakpoint(string path, int line, int id, bool verified) =>
        new()
        {
            ["id"] = id,
            ["source"] = Source(path),
            ["line"] = line,
            ["verified"] = verified,
        };

    private JsonObject SetBreakpoints(JsonObject args)
    {
        var path = Path.GetFullPath(args["source"]?["path"]?.GetValue<string>() ?? "");
        Dictionary<int, int> selected = [];
        var result = new JsonArray();
        foreach (var item in args["breakpoints"]?.AsArray() ?? new JsonArray())
        {
            var line = item?["line"]?.GetValue<int>() ?? 0;
            if (line < 1)
                throw new InvalidOperationException("Expected a positive line number.");
            selected.TryAdd(line, ++_nextBreakpoint);
            result.Add((JsonNode)Breakpoint(path, line, selected[line], _lines.GetValueOrDefault(path)?.Contains(line) == true));
        }
        _breakpoints[path] = selected;
        return new JsonObject { ["breakpoints"] = result };
    }

    private void Loaded(string file, int line)
    {
        lock (_gate)
        {
            if (!_lines.TryGetValue(file, out var lines))
                _lines[file] = lines = [];
            if (lines.Add(line) && _breakpoints.TryGetValue(file, out var points) && points.TryGetValue(line, out var id))
                Event("breakpoint", new JsonObject { ["reason"] = "changed", ["breakpoint"] = Breakpoint(file, line, id, true) });
        }
    }

    private void Visit(SourceDebugger.Point point, int frame)
    {
        lock (_gate)
        {
            // A line breakpoint fires once across the head and successive goals on
            // that line. A new clause invocation or backtracking can hit it again.
            var sameLine =
                !point.Entry
                && frame == _previousFrame
                && _previousPoint is { } last
                && last.File == point.File
                && last.Line == point.Line
                && last.Column < point.Column;
            _previousFrame = frame;
            _previousPoint = point;
            var hit = !sameLine && _breakpoints.GetValueOrDefault(point.File)?.ContainsKey(point.Line) == true;
            var reason = hit
                ? "breakpoint"
                : _step switch
                {
                    "entry" when point.Name != "directive" => _step,
                    "pause" => _step,
                    "stepIn" => "step",
                    "next" when frame <= _pausedFrame => "step",
                    "stepOut" when frame < _pausedFrame => "step",
                    _ => null,
                };
            if (reason is null)
                return;
            Flush();
            _pausedFrame = frame;
            _resume.Reset();
            foreach (var (site, environment) in _debugger!.Frames(point, frame).Take(256))
            {
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, slot) in site.Slots.Take(256))
                    values[name] = _debugger.Value(environment, slot);
                _frames.Add(new Frame(++_nextFrame, site, values));
            }
            Event(
                "stopped",
                new JsonObject
                {
                    ["reason"] = reason,
                    ["threadId"] = 1,
                    ["allThreadsStopped"] = true,
                }
            );
        }
        _resume.Wait(_stop.Token);
    }

    private void RunProgram()
    {
        var code = 70;
        try
        {
            using var engine = new PrologEngine(_mode)
            {
                Input = _input,
                Output = _stdout,
                Error = _stderr,
            };
            engine.Machine.CancellationToken = _stop.Token;
            if (!_noDebug)
                _debugger = new SourceDebugger(engine, Loaded, Visit);
            code = SourceRunner.Run(engine, _program!);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            code = 130;
        }
        finally
        {
            Flush();
            Event("exited", new JsonObject { ["exitCode"] = code });
            Event("terminated");
        }
    }

    private void Flush()
    {
        _stdout.Flush();
        _stderr.Flush();
    }

    private void Output(string category, string text) =>
        Event("output", new JsonObject { ["category"] = category, ["output"] = text });

    private void Event(string name, JsonObject? body = null) =>
        Send(
            new JsonObject
            {
                ["type"] = "event",
                ["event"] = name,
                ["body"] = body ?? new JsonObject(),
            }
        );

    private void Send(JsonObject message)
    {
        lock (_gate)
        {
            message["seq"] = ++_sequence;
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
            _output.Write(Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n"));
            _output.Write(bytes);
            _output.Flush();
        }
    }
}
