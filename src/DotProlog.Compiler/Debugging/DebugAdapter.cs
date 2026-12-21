using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.Compiler;

// Each session has a dedicated process. The worker owns the VM until a stop.
// While it waits, inspection is read-only and serialized by _gate.
internal sealed partial class DebugAdapter : IDisposable
{
    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    internal Func<
        string,
        string,
        CancellationToken,
        Task<(PrologLanguageMode Mode, PrologFlagOverrides Flags, IReadOnlyList<string> Sources)>
    >? EvaluateProject { get; init; }
    internal Func<PrologEngine, IEnumerable<string>, string?, int>? RunSource { get; init; }
    internal Func<PrologEngine, int[]>? Install { get; init; }
    internal PrologEngine? CompiledEngine { get; init; }
    private bool _managed;
    private readonly TaskCompletionSource _attached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stream _output;
    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEventSlim _resume = new();
    private readonly Lock _gate = new();
    private readonly DebugInput _input;
    private readonly DebugOutput _stdout;
    private readonly DebugOutput _stderr;
    private readonly Dictionary<string, Dictionary<int, DebugBreakpoint>> _breakpoints = new(PathComparer);
    private readonly Dictionary<string, HashSet<int>> _lines = new(PathComparer);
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

    private sealed record Frame(int Id, SourceDebugger.Point Point, Dictionary<string, Cell> Variables);

    private readonly Dictionary<string, DebugBreakpoint> _functions = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Cell> _terms = [];
    private readonly Dictionary<Cell, int> _handles = [];
    private readonly Dictionary<string, HashSet<int>> _covered = new(PathComparer);
    private string? _project;
    private string? _test;
    private string? _stdin;
    private string? _exception;
    private string? _tracePredicate;
    private string _configuration = "Debug";
    private bool _exceptionFilter;
    private bool _justMyCode;
    private string? _sourceDirectory;
    private HashSet<string>? _roots;
    private bool _breakOnException;
    private bool _coverage;
    private bool _trace;
    private bool _breakOnFailure;
    private bool _pendingStep;
    private int _choices;
    private int _database;

    internal DebugAdapter(Stream output)
    {
        _output = output;
        _stdout = new(text => Output("stdout", text));
        _stderr = new(text => Output("stderr", text));
        _input = new(Flush, _stop.Token);
    }

    internal void RedirectConsole()
    {
        Console.SetIn(_input);
        Console.SetOut(_stdout);
        Console.SetError(_stderr);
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
        var reader = new ProtocolReader<JsonObject>(
            input,
            static bytes =>
            {
                var json = new System.Text.Json.Utf8JsonReader(bytes);
                var body = JsonNode.Parse(ref json);
                if (json.Read() || body is not JsonObject request)
                    throw new System.Text.Json.JsonException("Expected one debug request.");
                return request;
            }
        );
        await using var lifetime = reader.ConfigureAwait(false);
        try
        {
            while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { } request)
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
                            ["supportsConditionalBreakpoints"] = true,
                            ["supportsHitConditionalBreakpoints"] = true,
                            ["supportsLogPoints"] = true,
                            ["supportsFunctionBreakpoints"] = true,
                            ["supportsExceptionInfoRequest"] = true,
                            ["exceptionBreakpointFilters"] = new JsonArray(
                                new JsonObject
                                {
                                    ["filter"] = "uncaught",
                                    ["label"] = "Uncaught Prolog exceptions",
                                    ["default"] = false,
                                },
                                new JsonObject
                                {
                                    ["filter"] = "failure",
                                    ["label"] = "VM failure before backtracking",
                                    ["default"] = false,
                                }
                            ),
                        }
                    );
                    break;
                case "launch":
                    if (_program is not null || _project is not null)
                        throw new InvalidOperationException("Already launched.");
                    var file = args["program"]?.GetValue<string>();
                    var project = args["project"]?.GetValue<string>();
                    if (
                        project is not null
                        && (
                            !Path.IsPathFullyQualified(project)
                            || !File.Exists(project)
                            || !project.EndsWith(".dplproj", StringComparison.OrdinalIgnoreCase)
                        )
                    )
                        throw new InvalidOperationException("Choose an existing .dplproj project using its absolute path.");
                    if (
                        (file is not null || project is null)
                        && (
                            !Path.IsPathFullyQualified(file ?? "")
                            || !File.Exists(file)
                            || !file.EndsWith(".pl", StringComparison.OrdinalIgnoreCase)
                        )
                    )
                        throw new InvalidOperationException("Choose an existing .pl file using its absolute path.");
                    if (!PrologLanguageModes.TryParse(args["mode"]?.GetValue<string>() ?? "modern", out _mode))
                        throw new InvalidOperationException("Expected modern or strict-iso mode.");
                    _noDebug = args["noDebug"]?.GetValue<bool>() ?? false;
                    _step = args["stopOnEntry"]?.GetValue<bool>() == true ? "entry" : "continue";
                    _justMyCode = args["justMyCode"]?.GetValue<bool>() ?? true;
                    _managed = !_noDebug && Install is not null && args["attachManaged"]?.GetValue<bool>() == true;
                    if (Install is null && args["target"]?.GetValue<string>() is "sdk" or "il" or "native")
                        throw new InvalidOperationException("The selected target requires a compiled debug build.");
                    _test = args["test"]?.GetValue<string>();
                    _stdin = args["stdin"]?.GetValue<string>();
                    _configuration = args["configuration"]?.GetValue<string>() ?? "Debug";
                    _coverage = args["coverage"]?.GetValue<bool>() ?? false;
                    _breakOnException = args["breakOnException"]?.GetValue<bool>() ?? false;
                    _trace = args["traceBacktracking"]?.GetValue<bool>() ?? false;
                    _tracePredicate = args["tracePredicate"]?.GetValue<string>();
                    _program = file is null ? null : Path.GetFullPath(file);
                    _project = project;
                    Reply();
                    Event("initialized");
                    break;
                case "setBreakpoints":
                    Reply(SetBreakpoints(args));
                    break;
                case "setFunctionBreakpoints":
                    Reply(SetFunctions(args));
                    break;
                case "setExceptionBreakpoints":
                    var filters = args["filters"]?.AsArray() ?? [];
                    _exceptionFilter = filters.Any(filter => filter?.GetValue<string>() == "uncaught");
                    _breakOnFailure = filters.Any(filter => filter?.GetValue<string>() == "failure");
                    Reply();
                    break;
                case "exceptionInfo":
                    Reply(
                        new JsonObject
                        {
                            ["exceptionId"] = "PrologException",
                            ["description"] = _exception,
                            ["breakMode"] = "unhandled",
                        }
                    );
                    break;
                case "dotprolog/attached":
                    Reply();
                    _attached.TrySetResult();
                    break;
                case "configurationDone":
                    if ((_program is null && _project is null) || _worker is not null)
                        throw new InvalidOperationException("Expected one launch.");
                    Reply();
                    if (_managed)
                        Event("dotprolog/attach", new JsonObject { ["processId"] = Environment.ProcessId });
                    _worker = Task.Run(RunProgram);
                    break;
                case "threads":
                    Reply(new JsonObject { ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Prolog" }) });
                    break;
                case "stackTrace":
                    var frames = new JsonArray();
                    foreach (var frame in Page(_frames, args, "startFrame", "levels"))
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
                    Reply(new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = _frames.Count });
                    break;
                case "scopes":
                    var scope = FindFrame(args["frameId"]);
                    Reply(
                        new JsonObject
                        {
                            ["scopes"] = new JsonArray(
                                Scope("Clause variables", scope.Id, false),
                                Scope("Choice points", _choices, true),
                                Scope("Dynamic database", _database, true)
                            ),
                        }
                    );
                    break;
                case "variables":
                    Reply(Variables(args));
                    break;
                case "evaluate":
                    var expression = args["expression"]?.GetValue<string>() ?? "";
                    if (_frames.Count == 0 && args["context"]?.GetValue<string>() == "repl" && _worker is { IsCompleted: false })
                    {
                        _input.Submit(expression);
                        Reply(new JsonObject { ["result"] = "", ["variablesReference"] = 0 });
                    }
                    else
                    {
                        var frame = FindFrame(args["frameId"]);
                        if (!frame.Variables.TryGetValue(expression.Trim(), out var term))
                            throw new InvalidOperationException("Unknown clause variable.");
                        Reply(new JsonObject { ["result"] = _debugger!.Value(term), ["variablesReference"] = HandleFor(term) });
                    }
                    break;
                case "dotprolog/input":
                    if (_stdin is not null)
                        throw new InvalidOperationException("Input is redirected.");
                    _input.Submit(args["line"]?.GetValue<string>() ?? "");
                    Reply();
                    break;
                case "dotprolog/trace":
                    _trace = args["enabled"]?.GetValue<bool>() ?? true;
                    _tracePredicate = args["predicate"]?.GetValue<string>();
                    Reply();
                    break;
                case "pause":
                    if (_noDebug || _frames.Count != 0)
                        throw new InvalidOperationException("No running debug session.");
                    _step = "pause";
                    Reply();
                    break;
                case "nextSolution":
                case "nextFailure":
                case "nextRedo":
                case "nextClause":
                case "continue":
                case "stepIn":
                case "stepOut":
                case "next":
                    if (_frames.Count == 0)
                        throw new InvalidOperationException("Program is not stopped.");
                    _step = command;
                    _frames.Clear();
                    _terms.Clear();
                    _handles.Clear();
                    _exception = null;
                    _pendingStep = false;
                    Reply();
                    if (command is "nextSolution" or "nextFailure" or "nextRedo" or "nextClause")
                        Event("continued", new JsonObject { ["threadId"] = 1, ["allThreadsContinued"] = true });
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
            ["message"] = verified ? null : "Waiting for an executable clause or goal on this line.",
        };

    private JsonObject SetBreakpoints(JsonObject args)
    {
        var path = Path.GetFullPath(args["source"]?["path"]?.GetValue<string>() ?? "");
        Dictionary<int, DebugBreakpoint> selected = [];
        var result = new JsonArray();
        foreach (var item in args["breakpoints"]?.AsArray() ?? new JsonArray())
        {
            var line = item?["line"]?.GetValue<int>() ?? 0;
            if (line < 1)
                throw new InvalidOperationException("Expected a positive line number.");
            var rule = new DebugBreakpoint(++_nextBreakpoint, item);
            selected[line] = rule;
            var bp = Breakpoint(
                path,
                line,
                rule.Id,
                rule.Error is null && _lines.GetValueOrDefault(path)?.Contains(line) == true
            );
            if (rule.Error is not null)
                bp["message"] = rule.Error;
            result.Add((JsonNode)bp);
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
            if (
                lines.Add(line)
                && _breakpoints.TryGetValue(file, out var points)
                && points.TryGetValue(line, out var rule)
                && rule.Error is null
            )
                Event(
                    "breakpoint",
                    new JsonObject { ["reason"] = "changed", ["breakpoint"] = Breakpoint(file, line, rule.Id, true) }
                );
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
            if (_coverage)
            {
                if (!_covered.TryGetValue(point.File, out var hits))
                    _covered[point.File] = hits = [];
                hits.Add(point.Line);
            }
            if (_noDebug)
                return;
            if (point.Entry && point.Name != "directive")
                Trace("Unify", point, point.Name);
            else if (point.Goal is { } goal)
                Trace(goal == "!" ? "Cut" : "Call", point, goal);
            string? Lookup(string key)
            {
                foreach (var (name, slot) in point.Slots)
                    if (name == key)
                        return _debugger!.Value(frame, slot);
                return null;
            }
            void Log(string text) => Output("console", text + "\n");
            var hit =
                !sameLine
                && _breakpoints.GetValueOrDefault(point.File)?.GetValueOrDefault(point.Line)?.Stops(Lookup, Log) == true;
            var function = point.Entry ? point.Name : point.Goal;
            var named = function is not null && _functions.Count > 0 && FunctionHit(function, point.Entry, Lookup, Log);
            var external =
                _justMyCode
                && !_roots!.Contains(point.File)
                && !point.File.StartsWith(
                    _sourceDirectory!,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
                );
            var reason =
                hit ? "breakpoint"
                : named ? "function breakpoint"
                : external && _step != "pause" ? null
                : _pendingStep ? "step"
                : _step switch
                {
                    "entry" when point.Name != "directive" => _step,
                    "pause" => _step,
                    "stepIn" => "step",
                    "nextClause" when point.Entry => "step",
                    "next" when frame <= _pausedFrame => "step",
                    "stepOut" when frame < _pausedFrame => "step",
                    _ => null,
                };
            if (reason is null)
                return;
            Stop(point, frame, reason);
        }
        _resume.Wait(_stop.Token);
    }

    private void Stop(SourceDebugger.Point point, int frame, string reason)
    {
        Flush();
        _pausedFrame = frame;
        _resume.Reset();
        _choices = ++_nextFrame;
        _database = ++_nextFrame;
        foreach (var (site, environment) in _debugger!.Frames(point, frame).Take(2048))
        {
            var values = new Dictionary<string, Cell>(StringComparer.Ordinal);
            foreach (var (name, slot) in site.Slots)
                values[name] = _debugger.Slot(environment, slot);
            _frames.Add(new Frame(++_nextFrame, site, values));
        }
        Event(
            "stopped",
            new JsonObject
            {
                ["reason"] = reason,
                ["description"] = _exception,
                ["text"] = _exception,
                ["threadId"] = 1,
                ["allThreadsStopped"] = true,
            }
        );
    }

    private async Task RunProgram()
    {
        var code = 70;
        try
        {
            if (_managed)
                await _attached.Task.WaitAsync(_stop.Token).ConfigureAwait(false);
            IReadOnlyList<string> sources = [];
            PrologFlagOverrides? flags = null;
            if (_project is not null && EvaluateProject is not null)
                (_mode, flags, sources) = await EvaluateProject(_project, _configuration, _stop.Token).ConfigureAwait(false);
            if (_program is not null)
                sources = [_program, .. sources.Where(file => !PathComparer.Equals(file, _program))];
            if (sources.Count == 0 && Install is null)
                throw new InvalidDataException("This project has no PrologCompile sources.");
            _sourceDirectory = Path.GetDirectoryName(_project ?? _program!)! + Path.DirectorySeparatorChar;
            _roots = new(sources, PathComparer);
            using var redirected = _stdin is null ? null : File.OpenText(_stdin);
            using var sourceEngine = CompiledEngine is null ? new PrologEngine(_mode, flags) : null;
            var engine = CompiledEngine ?? sourceEngine!;
            engine.Input = (TextReader?)redirected ?? (_test is null ? _input : TextReader.Null);
            engine.Output = _stdout;
            engine.Error = _stderr;
            engine.Machine.CancellationToken = _stop.Token;
            if (!_noDebug || _coverage)
            {
                _debugger = new SourceDebugger(engine, Loaded, Visit) { Returned = Returned };
                if (!_noDebug)
                    _debugger.Observe(Transfer, ExceptionThrown);
            }
            if (Install is null)
                code = (RunSource ?? throw new InvalidOperationException("Missing source runner."))(engine, sources, _test);
            else
            {
                var initialization = Install(engine);
                code = engine.RunInitializers(initialization) switch
                {
                    RunResult.Halted => engine.Machine.ExitCode,
                    RunResult.Failure => 1,
                    _ => 0,
                };
            }
        }
        catch (PrologException exception)
        {
            await _stderr.WriteLineAsync(exception.Message).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            code = 130;
        }
        catch (Exception error)
            when (error
                    is IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or InvalidOperationException
                        or System.ComponentModel.Win32Exception
                        or System.Text.Json.JsonException
            )
        {
            await _stderr.WriteLineAsync(error.Message).ConfigureAwait(false);
            code = 65;
        }
        finally
        {
            Flush();
            if (_coverage)
                foreach (var (path, lines) in _lines)
                {
                    var items = new JsonArray();
                    foreach (var line in lines)
                        items.Add(
                            (JsonNode)
                                new JsonObject
                                {
                                    ["line"] = line,
                                    ["hit"] = _covered.GetValueOrDefault(path)?.Contains(line) == true,
                                }
                        );
                    Event("dotprolog/coverage", new JsonObject { ["path"] = path, ["lines"] = items });
                }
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
