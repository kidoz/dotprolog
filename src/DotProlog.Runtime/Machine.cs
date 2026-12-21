using System.Runtime.CompilerServices;

namespace DotProlog.Runtime;

/// <summary>
/// The Prolog execution engine: heap, trail, environment stack, choice-point stack, argument
/// registers, and the instruction dispatch loop.
/// </summary>
/// <remarks>
/// The engine owns its control state. Prolog calls are jumps inside a single dispatch loop rather
/// than CLR method calls, so recursion depth is bounded by the machine's own stacks; failure is a
/// return value rather than an exception.
/// </remarks>
public sealed class Machine : IDisposable
{
    /// <summary>Number of argument registers, which also bounds predicate arity.</summary>
    public const int ArgumentRegisterCount = 256;

    private const int LargeHeapCells = 1 << 16;
    private const int FrameHeaderSize = 4;
    private const int FrameContinuation = 0;
    private const int FrameEnvironment = 1;
    private const int FramePreviousTop = 2;
    private const int FrameCutBarrier = 3;

    private readonly BytecodeProgram _program;
    private readonly SymbolTable _symbols;
    private readonly Cell[] _x = new Cell[ArgumentRegisterCount];

    private readonly bool _forSourceValidation;
    private Cell[] _heap = [];
    private int _h;

    private int[] _trail = [];
    private int _tr;

    private readonly Dictionary<int, GlobalVariable> _globals = [];
    private GlobalUndo[] _globalUndo = new GlobalUndo[8];
    private int _globalUndoTop;
    private readonly List<DeferredCleanup> _deferredCleanups = [];

    private ValueUndo[] _valueUndo = new ValueUndo[8];
    private int _valueUndoTop;

    // Frozen goals by the heap address of their unbound variable, restored through the trail like
    // global variables; and the addresses of frozen variables bound since the last wake point.
    private readonly Dictionary<int, Cell> _frozen = [];
    private FrozenUndo[] _frozenUndo = new FrozenUndo[8];
    private int _frozenUndoTop;
    private bool _hasFrozen;
    private int[] _woken = new int[16];
    private int _wokenCount;
    private readonly HashSet<int> _wakeSeen = [];
    private readonly List<int> _wakeAddresses = [];

    private Cell[] _stack = [];
    private int _stackTop;
    private int _e = -1;

    // Only the source debugger emits fall-through jumps as sequence points.
    // Read environments synchronously while dispatch is suspended on its own thread.
    internal Action<string, int>? DebugTransfer { get; set; }
    internal Action<PrologException, int>? DebugException { get; set; }

    internal IEnumerable<(int Alternative, int Continuation)> DebugChoices()
    {
        for (var index = _b - 1; index >= 0; index--)
            yield return (_choicePoints[index].Alternative, _choicePoints[index].Continuation);
    }

    internal Action<int, int>? DebugPoint { get; set; }

    internal (int Parent, int ReturnAddress) DebugCaller(int frame) =>
        ((int)_stack[frame + FrameEnvironment].Integer, (int)_stack[frame + FrameContinuation].Integer);

    internal Cell DebugSlot(int frame, int slot) => _stack[frame + FrameHeaderSize + slot];

    private ChoicePoint[] _choicePoints = [];
    private int _b;
    private int _b0;

    private Cell[] _savedArguments = [];
    private int _savedTop;

    internal List<(Cell Left, Cell Right)> ComparisonWork { get; } = [];
    internal HashSet<ulong> ComparisonVisited { get; } = [];

    private Cell[] _unificationStack = [];
    private int _unificationTop;
    private readonly HashSet<ulong> _unificationVisited = [];
    private readonly HashSet<(int Index, int Module)> _callableVisited = [];
    private Cell[] _callableStack = [];
    private int _callableTop;

    private Cell[] _occursCheckStack = [];
    private int _occursCheckTop;
    private int[] _occursCheckVisited = [];
    private int _occursCheckEpoch;

    private int _pc;
    private int _continuation;
    private int _structureArgument;
    private bool _writeMode;
    private int _argumentCount;
    private bool _halted;
    private bool _disposed;
    private bool _forceTrail;
    private bool _solutionPending;
    private int _callGeneration;
    private int _suspendedGeneration;
    private int _currentBuiltin = -1;
    private readonly int _callFunctor;
    private readonly int _wakeupFunctor;
    private readonly int _wakePairFunctor;
    private readonly int _frozenAndFunctor;
    private readonly int _runCleanupsFunctor;
    private readonly int _errorFunctor;
    private readonly int _resourceErrorFunctor;
    private readonly int _memoryAtom;
    private MachineLimits _limits = MachineLimits.None;
    private int _maxHeapCells = Array.MaxLength;
    private int _maxStackCells = Array.MaxLength;
    private int _maxTrailEntries = Array.MaxLength;
    private int _maxChoicePoints = Array.MaxLength;
    private int _heapLimit;
    private int _stackLimit;
    private int _trailLimit;
    private int _choicePointLimit;
    private readonly List<Collection> _collections = [];
    private int _collectDepth;

    /// <summary>Creates a machine that executes <paramref name="program"/>.</summary>
    public Machine(BytecodeProgram program)
        : this(program, forSourceValidation: false) { }

    internal Machine(BytecodeProgram program, bool forSourceValidation)
    {
        ArgumentNullException.ThrowIfNull(program);
        _forSourceValidation = forSourceValidation;
        _program = program;
        _symbols = program.Symbols;
        program.RegisterMachine(this);
        _callFunctor = _symbols.InternFunctor("call", 1);
        _wakeupFunctor = _symbols.InternFunctor("$wakeup", 1);
        _wakePairFunctor = _symbols.InternFunctor("-", 2);
        _frozenAndFunctor = _symbols.InternFunctor("$and", 2);
        _runCleanupsFunctor = _symbols.InternFunctor("$run_cleanups", 1);
        _errorFunctor = _symbols.InternFunctor("error", 2);
        _resourceErrorFunctor = _symbols.InternFunctor("resource_error", 1);
        _memoryAtom = _symbols.InternAtom("memory");
        RefreshLimits();
    }

    /// <summary>Cooperative cancellation checked between bytecode instructions and compiled blocks.</summary>
    /// <remarks>Set before running the machine. Blocking host predicates must observe cancellation themselves.</remarks>
    public CancellationToken CancellationToken { get; set; }

    /// <summary>
    /// Upper bounds on the heap, environment stack, trail, and choice points. Crossing a bound raises
    /// ISO <c>resource_error(memory)</c>. Set only while the machine is idle.
    /// </summary>
    public MachineLimits Limits
    {
        get => _limits;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            EnsureHostCallAvailable();
            EnsureNotRunning();
            value.Validate();
            _limits = value;
            RefreshLimits();
        }
    }

    internal int MaxHeapCells => _maxHeapCells;

    private void RefreshLimits()
    {
        _maxHeapCells = _limits.EffectiveHeapLimit;
        _maxStackCells = _limits.EffectiveStackLimit;
        _maxTrailEntries = _limits.EffectiveTrailLimit;
        _maxChoicePoints = _limits.EffectiveChoicePointLimit;
        _heapLimit = Math.Min(_heap.Length, _maxHeapCells);
        _stackLimit = Math.Min(_stack.Length, _maxStackCells);
        _trailLimit = Math.Min(_trail.Length, _maxTrailEntries);
        _choicePointLimit = Math.Min(_choicePoints.Length, _maxChoicePoints);
    }

    /// <summary>Closes program-owned streams. Dispose only after execution has stopped.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Streams.AbortOutputScopes();
        Streams.CloseAll();
        _disposed = true;
        _solutionPending = false;
        _deferredCleanups.Clear();
        ReleaseDynamicCursors();
        _program.ReclaimDynamicClauses();
    }

    /// <summary>The streams this program has open.</summary>
    public StreamTable Streams { get; } = new();

    /// <summary>
    /// The program's standard output, which is what an embedding host sets to capture output.
    /// </summary>
    /// <remarks>
    /// This is <c>user_output</c>, not whatever <c>set_output/1</c> last selected. A program that
    /// redirects its own output therefore cannot detach the host from the stream it handed in.
    /// </remarks>
    public TextWriter Output
    {
        get => Streams.UserOutput.Writer!;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Streams.UserOutput.Writer = value;
        }
    }

    /// <summary>The program's standard error output.</summary>
    public TextWriter Error
    {
        get => Streams.UserError.Writer!;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Streams.UserError.Writer = value;
        }
    }

    /// <summary>The program's standard input.</summary>
    public TextReader Input
    {
        get => Streams.UserInput.Reader!;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Streams.UserInput.SetReader(value);
        }
    }

    /// <summary>Where a write with no stream argument goes.</summary>
    public TextWriter CurrentOutput => Streams.CurrentOutput.Writer!;

    /// <summary>Where a read with no stream argument comes from.</summary>
    public TextReader CurrentInput => Streams.CurrentInput.Reader!;

    /// <summary>The exit code requested by <c>halt/1</c>, or zero.</summary>
    public int ExitCode { get; private set; }

    /// <summary>The program being executed.</summary>
    public BytecodeProgram Program => _program;

    /// <summary>Whether the dispatch loop is currently executing a Prolog goal.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The program's symbol table.</summary>
    public SymbolTable Symbols => _symbols;

    /// <summary>The operators in force, which the term writer reads and <c>op/3</c> changes.</summary>
    public OperatorTable Operators => _program.UserReaderState.Operators;

    internal ModuleReaderState ReaderContext(int argument)
    {
        var module = Argument(argument);
        if (module.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(this);
        }

        if (module.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(this, "atom", module);
        }

        var name = Symbols.AtomName(module.Index);
        if (!Program.Modules.TryGet(name, out var definition))
        {
            throw PrologErrors.Existence(this, "module", module);
        }

        return definition == Program.Modules.User ? Program.UserReaderState : definition!.ReaderState;
    }

    /// <summary>Proves the goal <c>name/arity</c>, which must be a defined predicate taking no arguments.</summary>
    /// <exception cref="PrologException">The predicate is not defined.</exception>
    public RunResult Solve(int functorId)
    {
        EnsureHostCallAvailable();
        EnsureNotRunning();
        _solutionPending = false;
        if (!TryEntryPoint(functorId, out var entry))
        {
            return RunResult.Failure;
        }

        return Run(entry);
    }

    /// <summary>Runs the instruction stream from <paramref name="entryAddress"/> until it stops.</summary>
    /// <exception cref="PrologException">A goal threw a ball that no <c>catch/3</c> handles.</exception>
    public RunResult Run(int entryAddress)
    {
        EnsureHostCallAvailable();
        return RunHost(entryAddress);
    }

    internal RunResult RunHost(int entryAddress)
    {
        EnsureNotRunning();
        ResetState();

        _pc = entryAddress;
        _continuation = BytecodeProgram.TopLevelReturnAddress;
        return Dispatch();
    }

    /// <summary>
    /// Clears the machine so that argument terms can be built for a following <see cref="Call"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Run"/> resets the machine itself, which wipes the heap — so a host cannot build
    /// arguments and then run. Calling a predicate is therefore three steps: reset here, build the
    /// arguments with <see cref="CreateVariable"/> and friends, then <see cref="Call"/>.
    /// </remarks>
    public void BeginCall()
    {
        EnsureHostCallAvailable();
        BeginHostCall();
    }

    internal void BeginHostCall()
    {
        EnsureNotRunning();
        ResetState();
    }

    /// <summary>Discards the current query and its alternatives, retaining its exit code.</summary>
    /// <remarks>Detached host answers remain valid. Call only after execution has stopped.</remarks>
    public void DiscardCall()
    {
        EnsureHostCallAvailable();
        ResetCallState();
    }

    // Discards whatever a finished call left, keeping the exit code of a halted call.
    private void ResetCallState()
    {
        EnsureNotRunning();
        var exitCode = ExitCode;
        ResetState();
        ExitCode = exitCode;
    }

    /// <summary>
    /// Calls <paramref name="functorId"/> with arguments already built on the heap since
    /// <see cref="BeginCall"/>. Further solutions come from <see cref="Redo"/>.
    /// </summary>
    /// <exception cref="PrologException">The predicate is not defined, or a ball went uncaught.</exception>
    public RunResult Call(int functorId, ReadOnlySpan<Cell> arguments)
    {
        EnsureHostCallAvailable();
        return CallHost(functorId, arguments);
    }

    internal RunResult CallHost(int functorId, ReadOnlySpan<Cell> arguments)
    {
        EnsureNotRunning();
        if (arguments.Length >= ArgumentRegisterCount)
        {
            throw PrologErrors.Representation(this, "max_arity");
        }

        for (var i = 0; i < arguments.Length; i++)
        {
            _x[i] = arguments[i];
        }

        _argumentCount = arguments.Length;
        _continuation = BytecodeProgram.TopLevelReturnAddress;
        _b0 = 0;
        if (!TryEntryPoint(functorId, out _pc))
        {
            return RunResult.Failure;
        }

        return Dispatch();
    }

    /// <summary>
    /// Asks the goal proved by the last <see cref="Run"/> or <see cref="Redo"/> for another solution.
    /// </summary>
    /// <remarks>
    /// Reaching a solution leaves the machine intact — the choice-point stack, heap, and trail are all
    /// still live — so a further answer is exactly one backtrack away. This is what lets a host
    /// enumerate solutions instead of collecting them with <c>findall/3</c> from inside Prolog.
    /// </remarks>
    /// <returns>
    /// <see cref="RunResult.Success"/> for another solution, or <see cref="RunResult.Failure"/> when
    /// the goal is exhausted or the last run did not succeed.
    /// </returns>
    public RunResult Redo()
    {
        EnsureHostCallAvailable();
        return RedoHost();
    }

    internal RunResult RedoHost()
    {
        EnsureNotRunning();
        if (!_solutionPending)
            return RunResult.Failure;
        if (!Backtrack())
        {
            _solutionPending = false;
            if (_program.HasRetiredClauses)
                _program.ReclaimDynamicClauses();
            return RunResult.Failure;
        }

        return Dispatch();
    }

    /// <summary>Whether the goal in progress could still have another solution.</summary>
    public bool HasAlternatives => _solutionPending && _b > 0;

    /// <summary>
    /// The term holding a host query's variables, set by <c>'$bindings'/1</c>. It is built before the
    /// query's first choice point, so it survives every backtrack the query makes.
    /// </summary>
    public Cell QueryBindings { get; set; }

    // One while a host call owns the machine. It is taken and given up in single steps: an
    // enumeration that was abandoned gives it up from the finalizer thread.
    private int _hostCallActive;

    internal void AcquireHostCall()
    {
        EnsureNotRunning();

        // Taken in one step, so two calls entering together cannot both believe they own the machine.
        if (Interlocked.CompareExchange(ref _hostCallActive, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "Another host call is active on this engine. Finish or dispose its enumeration, materialize its results, or use a separate engine."
            );
        }
    }

    internal void ReleaseHostCall()
    {
        // The call's state is discarded while the call is still owned. The other way round, a call
        // entering from another thread would start while this one was still being reset.
        try
        {
            ResetCallState();
        }
        finally
        {
            Volatile.Write(ref _hostCallActive, 0);
        }
    }

    /// <summary>
    /// Gives up ownership without touching machine state, for an enumeration that was abandoned and
    /// is now collected. That happens on the finalizer thread, where only the ownership flag may be
    /// written; the next call resets the rest, as every call does when it starts.
    /// </summary>
    internal void AbandonHostCall() => Volatile.Write(ref _hostCallActive, 0);

    private void EnsureHostCallAvailable()
    {
        if (Volatile.Read(ref _hostCallActive) != 0)
            throw new InvalidOperationException(
                "Another host call is active on this engine. Finish or dispose its enumeration, materialize its results, or use a separate engine."
            );
    }

    private void EnsureNotRunning()
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("A Prolog machine cannot be entered recursively.");
        }
    }

    private RunResult Dispatch()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureNotRunning();

        IsRunning = true;
        try
        {
            while (true)
            {
                try
                {
                    var result = Execute();
                    _solutionPending = result == RunResult.Success;
                    if (_solutionPending)
                        _suspendedGeneration = _program.Generation;
                    if (result == RunResult.Halted)
                        Streams.AbortOutputScopes();
                    return result;
                }
                catch (PrologException error) when (error.HasBall && HasCatchFrame())
                {
                    // Re-enter the dispatch loop at the recovery goal. If no catcher matches after all,
                    // UnwindToCatch reports it and the ball continues out to the host.
                    if (!UnwindToCatch(error))
                    {
                        _solutionPending = false;
                        throw;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            // Inspect the last live frame before discarding the failed call.
            try
            {
                if (exception is PrologException error)
                    DebugException?.Invoke(error, _e);
            }
            finally
            {
                // Balls are detached from the heap. No failed dispatch may retain a resumable
                // solution, a dynamic generation, or a temporary output scope.
                ResetState();
            }
            throw;
        }
        finally
        {
            IsRunning = false;
            if (!_solutionPending && _program.HasRetiredClauses)
                _program.ReclaimDynamicClauses();
        }
    }

    private RunResult Execute()
    {
        // Cached for dispatch. Published addresses stay stable; retained generations protect private
        // clause code and constants. Builtins, meta-calls, and compiled predicates can replace the
        // backing arrays and refresh this cache before newly emitted addresses are read.
        var code = _program.Code;
        var constants = _program.Constants;

        while (true)
        {
            CancellationToken.ThrowIfCancellationRequested();
            if (_halted)
            {
                return RunResult.Halted;
            }

            var proved = true;

            if (BytecodeProgram.IsCompiledTarget(_pc))
            {
                var execution = new CompiledExecution(this);
                proved = _program.ExecuteCompiled(_pc, ref execution);

                // Compiled code can consult, assert, or lower a meta-called control goal, all of
                // which append to the program and can replace these arrays — and a lowered goal's
                // entry lies beyond the old array's length.
                code = _program.Code;
                constants = _program.Constants;

                if (proved)
                {
                    continue;
                }

                if (_halted)
                {
                    return RunResult.Halted;
                }

                if (!Backtrack())
                {
                    return RunResult.Failure;
                }

                continue;
            }

            var opCode = (OpCode)code[_pc++];

            switch (opCode)
            {
                case OpCode.Stop:
                    return RunResult.Success;

                case OpCode.Allocate:
                    Allocate(code[_pc++]);
                    break;

                case OpCode.Deallocate:
                    Deallocate();
                    break;

                case OpCode.Call:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, code[_pc + 1]))
                    {
                        break;
                    }

                    var functorId = code[_pc++];
                    _argumentCount = code[_pc++];
                    _continuation = _pc;
                    _b0 = _b;
                    proved = TryEntryPoint(functorId, out _pc);
                    break;
                }

                case OpCode.Execute:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, code[_pc + 1]))
                    {
                        break;
                    }

                    var functorId = code[_pc++];
                    _argumentCount = code[_pc++];
                    _b0 = _b;
                    proved = TryEntryPoint(functorId, out _pc);
                    break;
                }

                case OpCode.CallBuiltin:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, code[_pc + 1]))
                    {
                        break;
                    }

                    var builtinId = code[_pc++];
                    _argumentCount = code[_pc++];
                    if (_program.TryGetUserPredicate(builtinId, out var functorId))
                    {
                        _continuation = _pc;
                        _b0 = _b;
                        proved = TryEntryPoint(functorId, out _pc);
                        break;
                    }

                    _currentBuiltin = builtinId;
                    proved = _program.Builtins.Implementation(builtinId)(this);

                    // assertz/1 and consult/1 append to the program, which can replace these arrays.
                    // Addresses stay valid because the program is only ever appended to.
                    code = _program.Code;
                    constants = _program.Constants;
                    break;
                }

                case OpCode.Proceed:
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    _pc = _continuation;
                    break;

                case OpCode.WakeReturn:
                    ReturnFromWake();
                    break;

                case OpCode.Cut:
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    CutTo((int)_stack[_e + FrameCutBarrier].Integer);
                    break;

                case OpCode.CutTo:
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    CutTo((int)_stack[_e + FrameHeaderSize + code[_pc++]].Integer);
                    break;

                case OpCode.SoftCut:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    var barrier = (int)_stack[_e + FrameHeaderSize + code[_pc++]].Integer;
                    if (barrier < _b)
                    {
                        _choicePoints[barrier].Alternative = BytecodeProgram.PopAndFailAddress;
                    }

                    break;
                }

                case OpCode.MarkBarrier:
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    _stack[_e + FrameHeaderSize + code[_pc++]] = Cell.Integer60(_b);
                    break;

                case OpCode.Jump:
                    DebugPoint?.Invoke(_pc - 1, _e);
                    _pc = code[_pc];
                    break;

                case OpCode.JumpUnlessUserDefined:
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    _pc = _program.IsUserPredicate(code[_pc]) ? _pc + 2 : code[_pc + 1];
                    break;

                case OpCode.TryBranch:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    // A branch barrier needs no argument registers: each branch reloads its own.
                    _stack[_e + FrameHeaderSize + code[_pc++]] = Cell.Integer60(_b);
                    var savedArity = _argumentCount;
                    _argumentCount = 0;
                    PushChoicePoint(code[_pc++]);
                    _argumentCount = savedArity;
                    break;
                }

                case OpCode.MetaCall:
                    if (_wokenCount != 0 && Wake(_pc - 1, 1))
                    {
                        break;
                    }

                    proved = MetaCall();
                    code = _program.Code;
                    constants = _program.Constants;
                    break;

                case OpCode.EnterDynamic:
                    proved = EnterDynamic(code[_pc++]);
                    break;

                case OpCode.EnterStatic:
                    proved = EnterStatic(code[_pc++]);
                    break;

                case OpCode.NextStaticClause:
                {
                    // Reached through a choice point's alternative, so that choice point is still on top.
                    var point = _choicePoints[_b - 1];
                    var table = _program.StaticIndex(point.IndexTable);
                    var current = point.IndexNext;
                    var following = table.NextAlternative(current, point.IndexKey);

                    if (following < 0)
                    {
                        _b--;
                        _savedTop = _choicePoints[_b].ArgumentBase;
                    }
                    else
                    {
                        _choicePoints[_b - 1].IndexNext = following;
                    }

                    _pc = table.Addresses[current];
                    break;
                }

                case OpCode.RedoBuiltin:
                {
                    // The choice point is still on top; pop it, then let the builtin offer another
                    // solution and push a fresh choice point if it has more after that.
                    var point = _choicePoints[_b - 1];
                    _b--;
                    _savedTop = _choicePoints[_b].ArgumentBase;
                    _choicePoints[_b].ClauseCursor = null;

                    _currentBuiltin = point.BuiltinId;
                    _pc = point.BuiltinResume;
                    BuiltinCursor = point.ClauseCursor;
                    proved = _program.Builtins.Retry(point.BuiltinId)(this, point.BuiltinState);
                    BuiltinCursor = null;

                    code = _program.Code;
                    constants = _program.Constants;
                    break;
                }

                case OpCode.NextClause:
                {
                    // Reached through a choice point's alternative, so that choice point is still on top.
                    var point = _choicePoints[_b - 1];
                    var clause = (DynamicClause)point.ClauseCursor!;
                    var following = DynamicPredicate.FirstVisibleMatching(clause.Next, point.ClauseGeneration, point.IndexKey);

                    if (following is null)
                    {
                        _b--;
                        _savedTop = _choicePoints[_b].ArgumentBase;
                        _choicePoints[_b].ClauseCursor = null;
                    }
                    else
                    {
                        _choicePoints[_b - 1].ClauseCursor = following;
                    }

                    _pc = clause.CodeAddress;
                    break;
                }

                case OpCode.PushCatch:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    var catcherSlot = code[_pc++];
                    var recovery = code[_pc++];
                    var savedArity = _argumentCount;
                    _argumentCount = 0;

                    // The frame fails through on ordinary backtracking; only a throw uses the recovery.
                    PushChoicePoint(BytecodeProgram.PopAndFailAddress);
                    _argumentCount = savedArity;

                    ref var frame = ref _choicePoints[_b - 1];
                    frame.CatchRecovery = recovery;
                    frame.CatcherSlot = catcherSlot;
                    frame.CatchActive = true;
                    break;
                }

                case OpCode.PopCatch:
                {
                    if (_wokenCount != 0 && Wake(_pc - 1, 0))
                    {
                        break;
                    }

                    var index = (int)_stack[_e + FrameHeaderSize + code[_pc++]].Integer;
                    var reactivate = code[_pc++];

                    if (index >= _b)
                    {
                        break;
                    }

                    if (index == _b - 1)
                    {
                        // The goal was deterministic, so the frame is simply gone.
                        _b--;
                        _savedTop = _choicePoints[_b].ArgumentBase;
                        break;
                    }

                    // The goal left alternatives. Keep the frame for a redo, but out of scope until then.
                    _choicePoints[index].CatchActive = false;
                    var savedArity = _argumentCount;
                    _argumentCount = 0;
                    PushChoicePoint(reactivate);
                    _argumentCount = savedArity;
                    break;
                }

                case OpCode.ReactivateCatch:
                {
                    var index = (int)_stack[_e + FrameHeaderSize + code[_pc++]].Integer;
                    if (index < _b)
                    {
                        _choicePoints[index].CatchActive = true;
                    }

                    break;
                }

                case OpCode.TryMeElse:
                    PushChoicePoint(code[_pc++]);
                    break;

                case OpCode.RetryMeElse:
                    _choicePoints[_b - 1].Alternative = code[_pc++];
                    break;

                case OpCode.TrustMe:
                    _b--;
                    _savedTop = _choicePoints[_b].ArgumentBase;
                    break;

                case OpCode.GetVariable:
                {
                    var slot = code[_pc++];
                    _stack[_e + FrameHeaderSize + slot] = _x[code[_pc++]];
                    break;
                }

                case OpCode.GetValue:
                {
                    var slot = code[_pc++];
                    proved = Unify(_stack[_e + FrameHeaderSize + slot], _x[code[_pc++]]);
                    break;
                }

                case OpCode.GetConstant:
                {
                    var constant = constants[code[_pc++]];
                    proved = UnifyConstantWith(_x[code[_pc++]], constant);
                    break;
                }

                case OpCode.GetStructureArgument:
                {
                    var functorId = code[_pc++];
                    proved = GetStructure(functorId, _x[code[_pc++]]);
                    break;
                }

                case OpCode.GetStructureSlot:
                {
                    var functorId = code[_pc++];
                    proved = GetStructure(functorId, _stack[_e + FrameHeaderSize + code[_pc++]]);
                    break;
                }

                case OpCode.UnifyVariable:
                {
                    var slot = code[_pc++];
                    if (_writeMode)
                    {
                        _stack[_e + FrameHeaderSize + slot] = NewVariable();
                    }
                    else
                    {
                        _stack[_e + FrameHeaderSize + slot] = _heap[_structureArgument++];
                    }

                    break;
                }

                case OpCode.UnifyValue:
                {
                    var slot = code[_pc++];
                    if (_writeMode)
                    {
                        EnsureHeap(1);
                        _heap[_h++] = _stack[_e + FrameHeaderSize + slot];
                    }
                    else
                    {
                        proved = Unify(_heap[_structureArgument++], _stack[_e + FrameHeaderSize + slot]);
                    }

                    break;
                }

                case OpCode.UnifyConstant:
                {
                    var constant = constants[code[_pc++]];
                    if (_writeMode)
                    {
                        EnsureHeap(1);
                        _heap[_h++] = constant;
                    }
                    else
                    {
                        proved = UnifyConstantWith(_heap[_structureArgument++], constant);
                    }

                    break;
                }

                case OpCode.PutVariable:
                {
                    var slot = code[_pc++];
                    var variable = NewVariable();
                    _stack[_e + FrameHeaderSize + slot] = variable;
                    _x[code[_pc++]] = variable;
                    break;
                }

                case OpCode.InitVariable:
                    _stack[_e + FrameHeaderSize + code[_pc++]] = NewVariable();
                    break;

                case OpCode.PutValue:
                {
                    var slot = code[_pc++];
                    _x[code[_pc++]] = _stack[_e + FrameHeaderSize + slot];
                    break;
                }

                case OpCode.PutConstant:
                {
                    var constant = constants[code[_pc++]];
                    _x[code[_pc++]] = constant;
                    break;
                }

                case OpCode.PutStructureArgument:
                {
                    var functorId = code[_pc++];
                    _x[code[_pc++]] = BeginStructure(functorId);
                    break;
                }

                case OpCode.PutStructureSlot:
                {
                    var functorId = code[_pc++];
                    _stack[_e + FrameHeaderSize + code[_pc++]] = BeginStructure(functorId);
                    break;
                }

                case OpCode.Fail:
                    proved = false;
                    break;

                default:
                    throw new PrologException($"Unknown opcode {opCode} at address {_pc - 1}.");
            }

            if (proved)
            {
                continue;
            }

            if (_halted)
            {
                return RunResult.Halted;
            }

            if (!Backtrack())
            {
                return RunResult.Failure;
            }
        }
    }

    /// <summary>Returns argument register <paramref name="index"/>, dereferenced.</summary>
    public Cell Argument(int index) => Dereference(_x[index]);

    /// <summary>Replaces an argument register for an internal context-lowering builtin.</summary>
    internal void SetArgument(int index, Cell value) => _x[index] = value;

    /// <summary>Returns the heap cell at <paramref name="address"/>.</summary>
    public Cell HeapAt(int address) => _heap[address];

    /// <summary>The current trail position, for a builtin that wants to undo a trial unification.</summary>
    public int TrailMark => _tr;

    /// <summary>
    /// The choice-point stack depth. Comparing depths around a meta-call is how the library's
    /// <c>setup_call_cleanup/3</c> recognizes a deterministic exit.
    /// </summary>
    internal int ChoicePointDepth => _b;

    /// <summary>Undoes every binding trailed since <paramref name="mark"/>.</summary>
    public void UndoTo(int mark) => UndoTrail(mark);

    /// <summary>Pushes a fresh unbound variable onto the heap and returns its cell.</summary>
    public Cell CreateVariable() => NewVariable();

    /// <summary>
    /// Offers a further solution from the builtin currently executing. Call this before returning
    /// <see langword="true"/>; on backtracking the builtin's retry delegate runs with
    /// <paramref name="state"/>, and may call this again to offer another.
    /// </summary>
    /// <param name="state">Opaque value handed back to the retry delegate.</param>
    public void PushRetry(long state)
    {
        if (_currentBuiltin < 0)
        {
            throw new PrologException("PushRetry was called outside a builtin.");
        }

        var resume = _pc;
        var builtin = _currentBuiltin;

        PushChoicePoint(BytecodeProgram.RedoBuiltinAddress);

        ref var point = ref _choicePoints[_b - 1];
        point.BuiltinId = builtin;
        point.BuiltinResume = resume;
        point.BuiltinState = state;
    }

    /// <summary>
    /// Offers a further solution together with a clause cursor. Held as a node reference rather
    /// than a position so that <c>asserta/1</c> between solutions cannot shift the enumeration.
    /// </summary>
    internal void PushRetry(long state, object cursor)
    {
        PushRetry(state);
        _choicePoints[_b - 1].ClauseCursor = cursor;
    }

    /// <summary>The clause cursor saved by the choice point the current retry is resuming.</summary>
    internal object? BuiltinCursor { get; private set; }

    /// <summary>
    /// Low-level operations used by build-time-generated C# predicate blocks.
    /// </summary>
    /// <remarks>
    /// This is a generated-code contract. Every operation mutates the same explicit state used by
    /// bytecode, so continuations and choice-point alternatives may cross either execution path.
    /// </remarks>
    public readonly ref struct CompiledExecution
    {
        private readonly Machine _machine;

        // A generated instruction is a block of its own, so the program counter it was entered at is
        // its address: where a wake-up returns to run it again.
        private readonly int _step;

        internal CompiledExecution(Machine machine)
        {
            _machine = machine;
            _step = machine._pc;
        }

        private bool Woke(int liveArguments) => _machine._wokenCount != 0 && _machine.Wake(_step, liveArguments);

        /// <summary>Returns successfully to the current continuation.</summary>
        public bool Stop()
        {
            _machine._pc = BytecodeProgram.TopLevelReturnAddress;
            return true;
        }

        /// <summary>Allocates an environment and continues at <paramref name="next"/>.</summary>
        public bool Allocate(int slots, int next)
        {
            _machine.Allocate(slots);
            _machine._pc = next;
            return true;
        }

        /// <summary>Deallocates the current environment and continues.</summary>
        public bool Deallocate(int next)
        {
            _machine.Deallocate();
            _machine._pc = next;
            return true;
        }

        /// <summary>Calls a predicate and saves <paramref name="next"/> as its continuation.</summary>
        public bool Call(int functorId, int arity, int next)
        {
            if (Woke(arity))
            {
                return true;
            }

            _machine._argumentCount = arity;
            _machine._continuation = next;
            _machine._b0 = _machine._b;
            if (
                !_machine._program.IsUserPredicate(functorId)
                && !_machine._program.IsStrictIsoExtension(functorId)
                && _machine._program.Builtins.TryGetId(functorId, out var builtinId)
            )
            {
                return CallBuiltin(builtinId, arity, next);
            }

            return _machine.TryEntryPoint(functorId, out _machine._pc);
        }

        /// <summary>Tail-calls a predicate without changing the continuation.</summary>
        public bool Execute(int functorId, int arity)
        {
            if (Woke(arity))
            {
                return true;
            }

            _machine._argumentCount = arity;
            _machine._b0 = _machine._b;
            if (
                !_machine._program.IsUserPredicate(functorId)
                && !_machine._program.IsStrictIsoExtension(functorId)
                && _machine._program.Builtins.TryGetId(functorId, out var builtinId)
            )
            {
                return CallBuiltin(builtinId, arity, _machine._continuation);
            }

            return _machine.TryEntryPoint(functorId, out _machine._pc);
        }

        /// <summary>Calls a native predicate, or its user replacement, and continues at <paramref name="next"/>.</summary>
        public bool CallBuiltin(int builtinId, int arity, int next)
        {
            if (Woke(arity))
            {
                return true;
            }

            _machine._argumentCount = arity;
            if (_machine._program.TryGetUserPredicate(builtinId, out var functorId))
            {
                _machine._continuation = next;
                _machine._b0 = _machine._b;
                return _machine.TryEntryPoint(functorId, out _machine._pc);
            }

            _machine._currentBuiltin = builtinId;
            _machine._pc = next;
            return _machine._program.Builtins.Implementation(builtinId)(_machine);
        }

        /// <summary>Returns to the saved continuation.</summary>
        public bool Proceed()
        {
            if (Woke(0))
            {
                return true;
            }

            _machine._pc = _machine._continuation;
            return true;
        }

        /// <summary>Applies the current predicate's cut and continues.</summary>
        public bool Cut(int next)
        {
            if (Woke(0))
            {
                return true;
            }

            _machine._pc = next;
            _machine.CutTo((int)_machine._stack[_machine._e + FrameCutBarrier].Integer);
            return true;
        }

        /// <summary>Creates a branch choice point and continues.</summary>
        public bool TryBranch(int slot, int alternative, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            _machine._stack[_machine._e + FrameHeaderSize + slot] = Cell.Integer60(_machine._b);
            var savedArity = _machine._argumentCount;
            _machine._argumentCount = 0;
            _machine.PushChoicePoint(alternative);
            _machine._argumentCount = savedArity;
            _machine._pc = next;
            return true;
        }

        /// <summary>Records the current cut barrier in an environment slot.</summary>
        public bool MarkBarrier(int slot, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            _machine._stack[_machine._e + FrameHeaderSize + slot] = Cell.Integer60(_machine._b);
            _machine._pc = next;
            return true;
        }

        /// <summary>Tests the current definition without changing the branch's choice point.</summary>
        public bool JumpUnlessUserDefined(int functorId, int target, int next)
        {
            if (!Woke(0))
            {
                _machine._pc = _machine._program.IsUserPredicate(functorId) ? next : target;
            }
            return true;
        }

        /// <summary>Continues at an unconditional target.</summary>
        public bool Jump(int target)
        {
            _machine.DebugPoint?.Invoke(_step, _machine._e);
            _machine._pc = target;
            return true;
        }

        /// <summary>Cuts to the barrier stored in a slot.</summary>
        public bool CutTo(int slot, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            _machine._pc = next;
            _machine.CutTo((int)_machine._stack[_machine._e + FrameHeaderSize + slot].Integer);
            return true;
        }

        /// <summary>Applies soft cut to the branch stored in a slot.</summary>
        public bool SoftCut(int slot, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            var barrier = (int)_machine._stack[_machine._e + FrameHeaderSize + slot].Integer;
            if (barrier < _machine._b)
            {
                _machine._choicePoints[barrier].Alternative = BytecodeProgram.PopAndFailAddress;
            }

            _machine._pc = next;
            return true;
        }

        /// <summary>Calls the callable term in argument register zero.</summary>
        public bool MetaCall(int next)
        {
            if (Woke(1))
            {
                return true;
            }

            _machine._pc = next;
            return _machine.MetaCall();
        }

        /// <summary>Pushes a Prolog exception frame.</summary>
        public bool PushCatch(int catcherSlot, int recovery, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            var savedArity = _machine._argumentCount;
            _machine._argumentCount = 0;
            _machine.PushChoicePoint(BytecodeProgram.PopAndFailAddress);
            _machine._argumentCount = savedArity;

            ref var frame = ref _machine._choicePoints[_machine._b - 1];
            frame.CatchRecovery = recovery;
            frame.CatcherSlot = catcherSlot;
            frame.CatchActive = true;
            _machine._pc = next;
            return true;
        }

        /// <summary>Removes or deactivates a successful Prolog exception frame.</summary>
        public bool PopCatch(int slot, int reactivate, int next)
        {
            if (Woke(0))
            {
                return true;
            }

            var index = (int)_machine._stack[_machine._e + FrameHeaderSize + slot].Integer;
            if (index < _machine._b)
            {
                if (index == _machine._b - 1)
                {
                    _machine._b--;
                    _machine._savedTop = _machine._choicePoints[_machine._b].ArgumentBase;
                }
                else
                {
                    _machine._choicePoints[index].CatchActive = false;
                    var savedArity = _machine._argumentCount;
                    _machine._argumentCount = 0;
                    _machine.PushChoicePoint(reactivate);
                    _machine._argumentCount = savedArity;
                }
            }

            _machine._pc = next;
            return true;
        }

        /// <summary>Reactivates a suspended Prolog exception frame.</summary>
        public bool ReactivateCatch(int slot, int next)
        {
            var index = (int)_machine._stack[_machine._e + FrameHeaderSize + slot].Integer;
            if (index < _machine._b)
            {
                _machine._choicePoints[index].CatchActive = true;
            }

            _machine._pc = next;
            return true;
        }

        /// <summary>Pushes a clause alternative.</summary>
        public bool TryMeElse(int alternative, int next)
        {
            _machine.PushChoicePoint(alternative);
            _machine._pc = next;
            return true;
        }

        /// <summary>Retargets the current clause alternative.</summary>
        public bool RetryMeElse(int alternative, int next)
        {
            _machine._choicePoints[_machine._b - 1].Alternative = alternative;
            _machine._pc = next;
            return true;
        }

        /// <summary>Commits the final clause alternative.</summary>
        public bool TrustMe(int next)
        {
            _machine._b--;
            _machine._savedTop = _machine._choicePoints[_machine._b].ArgumentBase;
            _machine._pc = next;
            return true;
        }

        /// <summary>Copies an argument register to an environment slot.</summary>
        public bool GetVariable(int slot, int argument, int next)
        {
            _machine._stack[_machine._e + FrameHeaderSize + slot] = _machine._x[argument];
            _machine._pc = next;
            return true;
        }

        /// <summary>Unifies an argument register with an environment slot.</summary>
        public bool GetValue(int slot, int argument, int next)
        {
            _machine._pc = next;
            return _machine.Unify(_machine._stack[_machine._e + FrameHeaderSize + slot], _machine._x[argument]);
        }

        /// <summary>Unifies an argument register with a constant.</summary>
        public bool GetConstant(Cell constant, int argument, int next)
        {
            _machine._pc = next;
            return _machine.UnifyConstantWith(_machine._x[argument], constant);
        }

        /// <summary>Matches or builds a structure in an argument register.</summary>
        public bool GetStructureArgument(int functorId, int argument, int next)
        {
            _machine._pc = next;
            return _machine.GetStructure(functorId, _machine._x[argument]);
        }

        /// <summary>Matches or builds a structure in an environment slot.</summary>
        public bool GetStructureSlot(int functorId, int slot, int next)
        {
            _machine._pc = next;
            return _machine.GetStructure(functorId, _machine._stack[_machine._e + FrameHeaderSize + slot]);
        }

        /// <summary>Reads or writes a structure argument into an environment slot.</summary>
        public bool UnifyVariable(int slot, int next)
        {
            _machine._stack[_machine._e + FrameHeaderSize + slot] = _machine._writeMode
                ? _machine.NewVariable()
                : _machine._heap[_machine._structureArgument++];
            _machine._pc = next;
            return true;
        }

        /// <summary>Reads or writes a structure argument from an environment slot.</summary>
        public bool UnifyValue(int slot, int next)
        {
            var proved = true;
            if (_machine._writeMode)
            {
                _machine.EnsureHeap(1);
                _machine._heap[_machine._h++] = _machine._stack[_machine._e + FrameHeaderSize + slot];
            }
            else
            {
                proved = _machine.Unify(
                    _machine._heap[_machine._structureArgument++],
                    _machine._stack[_machine._e + FrameHeaderSize + slot]
                );
            }

            _machine._pc = next;
            return proved;
        }

        /// <summary>Reads or writes a constant structure argument.</summary>
        public bool UnifyConstant(Cell constant, int next)
        {
            var proved = true;
            if (_machine._writeMode)
            {
                _machine.EnsureHeap(1);
                _machine._heap[_machine._h++] = constant;
            }
            else
            {
                proved = _machine.UnifyConstantWith(_machine._heap[_machine._structureArgument++], constant);
            }

            _machine._pc = next;
            return proved;
        }

        /// <summary>Creates a fresh variable in an environment slot and argument register.</summary>
        public bool PutVariable(int slot, int argument, int next)
        {
            var variable = _machine.NewVariable();
            _machine._stack[_machine._e + FrameHeaderSize + slot] = variable;
            _machine._x[argument] = variable;
            _machine._pc = next;
            return true;
        }

        /// <summary>Creates a fresh variable in an environment slot.</summary>
        public bool InitVariable(int slot, int next)
        {
            _machine._stack[_machine._e + FrameHeaderSize + slot] = _machine.NewVariable();
            _machine._pc = next;
            return true;
        }

        /// <summary>Copies an environment slot into an argument register.</summary>
        public bool PutValue(int slot, int argument, int next)
        {
            _machine._x[argument] = _machine._stack[_machine._e + FrameHeaderSize + slot];
            _machine._pc = next;
            return true;
        }

        /// <summary>Loads a constant into an argument register.</summary>
        public bool PutConstant(Cell constant, int argument, int next)
        {
            _machine._x[argument] = constant;
            _machine._pc = next;
            return true;
        }

        /// <summary>Begins a structure in an argument register.</summary>
        public bool PutStructureArgument(int functorId, int argument, int next)
        {
            _machine._x[argument] = _machine.BeginStructure(functorId);
            _machine._pc = next;
            return true;
        }

        /// <summary>Begins a structure in an environment slot.</summary>
        public bool PutStructureSlot(int functorId, int slot, int next)
        {
            _machine._stack[_machine._e + FrameHeaderSize + slot] = _machine.BeginStructure(functorId);
            _machine._pc = next;
            return true;
        }

        /// <summary>Enters a dynamic predicate trampoline.</summary>
        public bool EnterDynamic(int functorId)
        {
            return _machine.EnterDynamic(functorId);
        }

        /// <summary>Enters a static clause index with relocated compiled targets.</summary>
        public bool EnterStatic(int tableId) => _machine.EnterStatic(tableId);

        /// <summary>Uses a compiled clause chain when the first argument is unbound.</summary>
        public bool EnterStatic(int tableId, int linearTarget) =>
            _machine.Dereference(_machine._x[0]).IsReference ? Jump(linearTarget) : _machine.EnterStatic(tableId);

        /// <summary>Captures an unbound call's first alternative before dispatching its existing clause head.</summary>
        public bool EnterStatic(int tableId, int firstClause, int alternative) =>
            _machine.Dereference(_machine._x[0]).IsReference
                ? TryMeElse(alternative, firstClause)
                : _machine.EnterStatic(tableId);

        /// <summary>Resolves local fallback block indexes only when the first argument is unbound.</summary>
        public bool EnterStatic(int tableId, CompiledProgram program, int firstClauseIndex, int alternativeIndex)
        {
            if (!_machine.Dereference(_machine._x[0]).IsReference)
            {
                return _machine.EnterStatic(tableId);
            }
            ArgumentNullException.ThrowIfNull(program);
            return TryMeElse(program.Target(alternativeIndex), program.Target(firstClauseIndex));
        }

        /// <summary>Fails and lets the machine backtrack.</summary>
        public bool Fail()
        {
            _ = _machine;
            return false;
        }
    }

    /// <summary>
    /// Checks that a meta-called goal, and every goal reachable through the control constructs
    /// inside it, is something that could be called.
    /// </summary>
    /// <param name="goal">The sub-goal being checked.</param>
    /// <param name="whole">
    /// The goal the caller passed, which is what the error names: the standard reports the culprit
    /// as the whole term, not the part of it that turned out not to be callable.
    /// </param>
    /// <param name="module">The lookup module for a possible local soft-cut replacement.</param>
    /// <returns>Whether a control contains explicit module qualifications to distribute.</returns>
    private bool RequireCallable(Cell goal, Cell whole, Cell module = default)
    {
        var root = goal;
        var hasQualification = false;
        _callableVisited.Clear();
        _callableTop = 0;
        PushCallable(goal, whole, module);

        while (_callableTop > 0)
        {
            module = _callableStack[--_callableTop];
            whole = _callableStack[--_callableTop];
            goal = Dereference(_callableStack[--_callableTop]);

            if (goal.Tag is CellTag.Reference or CellTag.Atom)
            {
                // An unbound sub-goal is not an error here: it is resolved when control reaches it.
                continue;
            }

            if (goal.Tag != CellTag.Structure)
            {
                throw PrologErrors.Callable(this, whole);
            }

            var functorId = _heap[goal.Index].Index;
            var functor = _symbols.GetFunctor(functorId);
            var name = _symbols.AtomName(functor.NameAtom);

            var binary =
                functor.Arity == 2
                && name is "," or ";" or "->" or "*->"
                && (name != "*->" || IsSoftCutControl(functorId, module));
            var unary = functor.Arity == 1 && name == "\\+";

            // A top-level qualifier is checked by $qualify before it validates the
            // goal. Inside a control, check only the goal position and keep the
            // original culprit. The module may be bound by an earlier conjunct.
            var qualified = goal != root && functor.Arity == 2 && name == ":";

            // A shared control can contain a soft cut in one module and data in another.
            // Stop only when revisiting it in the same context, including on cyclic paths.
            if (
                (binary || unary || qualified)
                && !_callableVisited.Add((goal.Index, module.Tag == CellTag.Atom ? module.Index : -1))
            )
            {
                continue;
            }

            if (binary)
            {
                PushCallable(_heap[goal.Index + 2], whole, module);
                PushCallable(_heap[goal.Index + 1], whole, module);
            }
            else if (unary)
            {
                // \+/1 names its own argument as the culprit, where call/1 names the goal it was given.
                var inner = Dereference(_heap[goal.Index + 1]);
                PushCallable(inner, inner, module);
            }
            else if (qualified)
            {
                hasQualification = true;
                PushCallable(_heap[goal.Index + 2], whole, Dereference(_heap[goal.Index + 1]));
            }
        }

        return hasQualification;
    }

    private void PushCallable(Cell goal, Cell whole, Cell module)
    {
        if (3 > _callableStack.Length - _callableTop)
        {
            GrowWorkStack(ref _callableStack, (long)_callableTop + 3);
        }

        _callableStack[_callableTop++] = goal;
        _callableStack[_callableTop++] = whole;
        _callableStack[_callableTop++] = module;
    }

    /// <summary>
    /// Validates a complete meta-call argument without executing it. Unlike recursive control
    /// sub-goals, an unbound top-level goal is immediately an instantiation error.
    /// </summary>
    internal void ValidateCallable(Cell goal)
    {
        ValidateCallable(goal, goal);
    }

    internal void ValidateCallable(Cell goal, Cell whole, Cell module = default)
    {
        goal = Dereference(goal);
        if (goal.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(this);
        }

        RequireCallable(goal, whole, module);
    }

    /// <summary>Wraps <paramref name="term"/> as a thrown ball, detached from the heap.</summary>
    /// <param name="term">The term being thrown.</param>
    /// <param name="description">Readable text for a host that lets the ball escape.</param>
    public PrologException CreateBall(Cell term, string description)
    {
        var ball = new TermBuffer();
        var root = ball.Copy(this, term, allowCycles: true);
        return new PrologException(description, ball, root);
    }

    // Builds error(resource_error(What), _) directly into a detached TermBuffer so raising a
    // memory-limit error never allocates on a heap that is already at its ceiling.
    internal PrologException CreateResourceError(string resource)
    {
        var resourceAtom = resource == "memory" ? _memoryAtom : _symbols.InternAtom(resource);
        ReadOnlySpan<Cell> cells =
        [
            Cell.Structure(1),
            Cell.Functor(_errorFunctor),
            Cell.Structure(4),
            Cell.Reference(3),
            Cell.Functor(_resourceErrorFunctor),
            Cell.Atom(resourceAtom),
        ];
        return new PrologException($"resource_error({resource})", TermBuffer.FromCells(cells), ballRoot: 0);
    }

    /// <summary>Starts collecting solutions, as <c>findall/3</c> does.</summary>
    internal void BeginCollect()
    {
        if (_collectDepth == _collections.Count)
        {
            _collections.Add(new Collection());
        }

        var collection = _collections[_collectDepth++];
        collection.Buffer.Clear();
        collection.Roots.Clear();
    }

    /// <summary>Copies one solution into the innermost collection.</summary>
    internal void AddCollected(Cell term)
    {
        if (_collectDepth == 0)
        {
            throw PrologErrors.System(this);
        }

        var collection = _collections[_collectDepth - 1];
        collection.Roots.Add(collection.Buffer.Copy(this, term));
    }

    /// <summary>Ends the innermost collection and returns its solutions as a list.</summary>
    internal Cell EndCollect()
    {
        // Only a collection in progress may end. Without this a call to the internal helper on its
        // own read one slot below the first.
        if (_collectDepth == 0)
        {
            throw PrologErrors.System(this);
        }

        var collection = _collections[--_collectDepth];
        var origin = collection.Buffer.Materialize(this);

        var list = Cell.Atom(_symbols.EmptyList);
        for (var i = collection.Roots.Count - 1; i >= 0; i--)
        {
            var element = _heap[origin + collection.Roots[i]];
            list = CreateStructure(_symbols.ListFunctor, [element, list]);
        }

        return list;
    }

    // The loader builds a fresh term and copies it into a detached buffer. Only
    // allocations belong in this scope, never execution or binding older cells.
    internal readonly ref struct TemporaryHeap(Machine machine)
    {
        private readonly int _start = machine._h;

        public void Dispose() => machine._h = _start;
    }

    /// <summary>Reserves <paramref name="count"/> contiguous heap cells and returns the first address.</summary>
    internal int ReserveHeap(int count)
    {
        EnsureHeap(count);
        var origin = _h;
        _h += count;
        return origin;
    }

    /// <summary>Writes a cell at an address reserved by <see cref="ReserveHeap"/>.</summary>
    internal void WriteHeap(int address, Cell cell) => _heap[address] = cell;

    /// <summary>
    /// Enters a dynamic predicate. The generation is snapshotted here, so the clauses this call sees
    /// are fixed even if the goal it runs asserts or retracts.
    /// </summary>
    private bool EnterDynamic(int functorId)
    {
        var predicate = _program.FindDynamic(functorId) ?? throw PrologErrors.UndefinedProcedure(this, functorId);

        var generation = _program.Generation;
        var callKey = predicate.Arity >= 1 ? ClauseIndexing.CallKey(this, _x[0]) : ClauseIndexing.AnyKey;
        var clause = DynamicPredicate.FirstVisibleMatching(predicate.First, generation, callKey);
        if (clause is null)
        {
            return false;
        }

        var following = DynamicPredicate.FirstVisibleMatching(clause.Next, generation, callKey);
        if (following is not null)
        {
            PushChoicePoint(BytecodeProgram.NextClauseAddress);
            ref var point = ref _choicePoints[_b - 1];
            point.ClauseCursor = following;
            point.ClauseGeneration = generation;
            point.IndexKey = callKey;
        }

        _pc = clause.CodeAddress;
        return true;
    }

    /// <summary>
    /// Dispatches an indexed static predicate: jump to the first clause whose first-argument key
    /// can match the call, pushing a choice point only if a later clause could match too.
    /// </summary>
    private bool EnterStatic(int tableId)
    {
        var table = _program.StaticIndex(tableId);
        var callKey = ClauseIndexing.CallKey(this, _x[0]);

        var first = table.NextMatch(0, callKey);
        if (first < 0)
        {
            return false;
        }

        var following = table.NextAlternative(first, callKey);
        if (following >= 0)
        {
            PushChoicePoint(BytecodeProgram.NextStaticClauseAddress);
            ref var point = ref _choicePoints[_b - 1];
            point.IndexTable = tableId;
            point.IndexNext = following;
            point.IndexKey = callKey;
        }

        _pc = table.Addresses[first];
        return true;
    }

    private bool HasCatchFrame()
    {
        for (var i = _b - 1; i >= 0; i--)
        {
            if (_choicePoints[i].CatchRecovery >= 0 && _choicePoints[i].CatchActive)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Unwinds to the innermost <c>catch/3</c> frame whose catcher unifies with the ball, and points
    /// execution at its recovery goal. Reports whether such a frame was found.
    /// </summary>
    private bool UnwindToCatch(PrologException error)
    {
        while (_b > 0)
        {
            var index = _b - 1;
            if (_choicePoints[index].CatchRecovery < 0 || !_choicePoints[index].CatchActive)
            {
                _b--;
                continue;
            }

            var frame = _choicePoints[index];

            // Pop the catch frame itself: a ball is caught at most once by the same catch/3.
            _b = index;
            UndoTrail(frame.TrailTop);
            _h = frame.HeapTop;
            _savedTop = frame.ArgumentBase + frame.ArgumentCount;
            _argumentCount = frame.ArgumentCount;
            _stackTop = frame.StackTop;
            _e = frame.Environment;
            _continuation = frame.Continuation;
            _b0 = frame.CutBarrier;
            _collectDepth = frame.CollectDepth;
            _wokenCount = 0;

            // Rebuild the ball above the restored heap top, then try the catcher against it.
            var origin = error.Ball!.Materialize(this);
            var ball = _heap[origin + error.BallRoot];
            var catcher = _stack[frame.Environment + FrameHeaderSize + frame.CatcherSlot];

            var mark = _tr;
            var previous = _forceTrail;
            _forceTrail = true;
            bool matched;
            try
            {
                matched = Unify(catcher, ball);
            }
            finally
            {
                _forceTrail = previous;
            }

            if (matched)
            {
                _pc = frame.CatchRecovery;
                return true;
            }

            // This catcher does not apply; drop the ball copy and keep unwinding.
            UndoTrail(mark);
            _h = frame.HeapTop;
        }

        return false;
    }

    private sealed class Collection
    {
        internal TermBuffer Buffer { get; } = new();

        internal List<int> Roots { get; } = [];
    }

    /// <summary>Builds a compound term on the heap from <paramref name="arguments"/> and returns its cell.</summary>
    public Cell CreateStructure(int functorId, ReadOnlySpan<Cell> arguments)
    {
        if (arguments.Length >= ArgumentRegisterCount || _symbols.ArityOf(functorId) >= ArgumentRegisterCount)
        {
            throw PrologErrors.Representation(this, "max_arity");
        }
        if (_symbols.ArityOf(functorId) != arguments.Length)
        {
            throw new ArgumentException("The argument count must match the functor's arity.", nameof(arguments));
        }

        EnsureHeap(1 + arguments.Length);
        var address = _h;
        _heap[_h++] = Cell.Functor(functorId);
        foreach (var argument in arguments)
        {
            _heap[_h++] = argument;
        }

        return Cell.Structure(address);
    }

    /// <summary>Builds a list from <paramref name="items"/> ending in <paramref name="tail"/>.</summary>
    public Cell CreateList(ReadOnlySpan<Cell> items, Cell tail)
    {
        var result = tail;
        for (var i = items.Length - 1; i >= 0; i--)
        {
            result = CreateStructure(_symbols.ListFunctor, [items[i], result]);
        }

        return result;
    }

    /// <summary>
    /// Reports whether two terms unify, leaving no bindings behind. Bindings made during the attempt
    /// are trailed unconditionally and undone before returning, which is what <c>\=/2</c> needs.
    /// </summary>
    public bool CanUnify(Cell left, Cell right)
    {
        var trailMark = _tr;
        var previous = _forceTrail;
        _forceTrail = true;
        try
        {
            return Unify(left, right);
        }
        finally
        {
            _forceTrail = previous;
            UndoTrail(trailMark);
        }
    }

    /// <summary>
    /// Unifies two terms without creating a new cyclic binding. A failed attempt restores every
    /// binding it made; a successful attempt retains the same bindings and trail state that
    /// ordinary unification would have retained.
    /// </summary>
    internal bool UnifyWithOccursCheck(Cell left, Cell right)
    {
        var trailMark = _tr;
        var previous = _forceTrail;
        var unified = false;
        _forceTrail = true;

        try
        {
            unified = UnifyCore(left, right, occursCheck: true);
            return unified;
        }
        finally
        {
            _forceTrail = previous;

            if (!unified)
            {
                UndoTrail(trailMark);
            }
            else if (!previous)
            {
                DiscardUnneededForcedTrail(trailMark);
            }
        }
    }

    /// <summary>
    /// Resolves the goal in argument register zero and transfers control to it. Chains of
    /// <c>call/1</c> wrappers are unwrapped first, so <c>call(call(G))</c> costs nothing extra.
    /// </summary>
    private bool MetaCall(bool implementationResolved = false)
    {
        var goal = Dereference(_x[0]);

        _callableVisited.Clear();
        while (goal.Tag == CellTag.Structure && _heap[goal.Index].Index == _callFunctor)
        {
            if (!_callableVisited.Add((goal.Index, -1)))
            {
                throw PrologErrors.Representation(this, "cyclic_term");
            }

            goal = Dereference(_heap[goal.Index + 1]);
        }

        // A control construct has to be whole before any of it runs: ISO 7.8.3 makes
        // call((fail, 4)) a type error rather than a failure, even though the conjunction would
        // never reach the 4.
        var hasQualification = RequireCallable(goal, goal);

        if (IsControlGoal(goal) && _program.RuntimeCompiler is not null)
        {
            if (hasQualification && !implementationResolved)
            {
                goal = GoalConversion.ForMetaCall(this, goal, caller: null);
            }

            var entry = _program.RuntimeCompiler.CompileControlGoal(this, goal, _x, out var controlArity, implementationResolved);
            _argumentCount = controlArity;
            _continuation = _pc;
            _b0 = _b;
            _pc = entry;
            return true;
        }

        int functorId;
        int arity;

        switch (goal.Tag)
        {
            case CellTag.Atom:
                functorId = _symbols.InternFunctor(goal.Index, 0);
                arity = 0;
                break;

            case CellTag.Structure:
                functorId = _heap[goal.Index].Index;
                arity = _symbols.ArityOf(functorId);
                if (arity >= ArgumentRegisterCount)
                {
                    throw PrologErrors.Representation(this, "max_arity");
                }
                for (var i = 0; i < arity; i++)
                {
                    _x[i] = _heap[goal.Index + 1 + i];
                }

                break;

            case CellTag.Reference:
                throw PrologErrors.Instantiation(this);

            default:
                throw PrologErrors.Type(this, "callable", goal);
        }

        var procedureName = _symbols.AtomName(_symbols.GetFunctor(functorId).NameAtom);
        // Use the ordinary qualification path for a bare import or local
        // metapredicate in user. A resolved call has already applied its template.
        if (!implementationResolved && _program.Modules.User.RequiresContextLookup(new(procedureName, arity)))
        {
            _x[0] = Cell.Atom(_symbols.InternAtom("user"));
            _x[1] = goal;
            functorId = _symbols.InternFunctor(":", 2);
            arity = 2;
        }
        else if (!implementationResolved)
        {
            var compiled = ModuleProcedureName.For("user", procedureName);
            if (compiled != procedureName)
            {
                functorId = _symbols.InternFunctor(compiled, arity);
            }
        }

        if (
            !implementationResolved
            && !AllowImplementationGoals
            && _program.LanguageMode == PrologLanguageMode.StrictIso
            && procedureName.StartsWith('$')
        )
        {
            throw PrologErrors.Permission(this, "access", "implementation_specific_feature", functorId);
        }

        _argumentCount = arity;

        if (
            !_program.IsUserPredicate(functorId)
            && !_program.IsStrictIsoExtension(functorId)
            && _program.Builtins.TryGetId(functorId, out var builtinId)
        )
        {
            _currentBuiltin = builtinId;
            return _program.Builtins.Implementation(builtinId)(this);
        }

        _continuation = _pc;
        _b0 = _b;
        return TryEntryPoint(functorId, out _pc);
    }

    internal bool MetaCallResolved() => MetaCall(implementationResolved: true);

    internal bool AllowImplementationGoals { get; set; }

    /// <summary>
    /// Whether <paramref name="goal"/> needs the clause compiler's inline control lowering to give
    /// cuts reached through <c>call/1</c> their ISO meta-call scope.
    /// </summary>
    internal bool IsControlGoal(Cell goal, bool includeNegation = true, Cell module = default)
    {
        if (goal.Tag != CellTag.Structure)
        {
            return false;
        }

        var functorId = _heap[goal.Index].Index;
        var functor = _symbols.GetFunctor(functorId);
        var name = _symbols.AtomName(functor.NameAtom);
        return (functor.Arity == 2 && (name is "," or ";" or "->" || (name == "*->" && IsSoftCutControl(functorId, module))))
            || (includeNegation && functor.Arity == 1 && name == "\\+");
    }

    private bool IsSoftCutControl(int functorId, Cell module)
    {
        if (_program.IsUserPredicate(functorId))
        {
            return false;
        }
        if (module.Tag == CellTag.Atom)
        {
            _program.Modules.FollowImports(_symbols.AtomName(module.Index), new("*->", 2), out var definition);
            return definition is not { Defined: true };
        }
        return true;
    }

    /// <summary>Requests that the current run stop with <paramref name="exitCode"/>, as <c>halt/1</c> does.</summary>
    /// <remarks>Call on the execution thread: this closes streams. Use <see cref="CancellationToken"/> for cancellation from another thread.</remarks>
    public void RequestHalt(int exitCode)
    {
        ExitCode = exitCode;
        _halted = true;

        // A program that writes a file and then halts must find the file written, so what it opened
        // is flushed and closed here rather than left to a finalizer that may never run.
        Streams.CloseAll();
    }

    /// <summary>Follows a reference chain to the term it denotes, or to the unbound variable that ends it.</summary>
    public Cell Dereference(Cell cell)
    {
        while (cell.Tag == CellTag.Reference)
        {
            var target = _heap[cell.Index];
            if (target.Tag == CellTag.Reference && target.Index == cell.Index)
            {
                return cell;
            }

            cell = target;
        }

        return cell;
    }

    private Cell _occursCycleVariable;
    private Cell _occursCycleTerm;
    private bool _occursCycleDetected;

    /// <summary>
    /// Unifies two terms, trailing every binding so that backtracking can undo them. The
    /// <c>occurs_check</c> flag guards this entry: <c>false</c> is the unchanged fast path, and
    /// the other modes route through the occurs-check unifier. Write-mode head
    /// unification does not pass through here and is not guarded.
    /// </summary>
    public bool Unify(Cell left, Cell right)
    {
        var mode = _program.UserReaderState.Flags.OccursCheck;
        return mode == OccursCheckMode.False ? UnifyCore(left, right, occursCheck: false) : UnifyGuarded(left, right, mode);
    }

    private bool UnifyGuarded(Cell left, Cell right, OccursCheckMode mode)
    {
        _occursCycleDetected = false;
        var unified = UnifyWithOccursCheck(left, right);

        if (!unified && mode == OccursCheckMode.Error && _occursCycleDetected)
        {
            throw PrologErrors.OccursCheck(this, _occursCycleVariable, _occursCycleTerm);
        }

        return unified;
    }

    private bool UnifyCore(Cell left, Cell right, bool occursCheck)
    {
        _unificationTop = 0;
        _unificationVisited.Clear();
        PushUnification(left, right);

        while (_unificationTop > 0)
        {
            var b = _unificationStack[--_unificationTop];
            var a = _unificationStack[--_unificationTop];
            a = Dereference(a);
            b = Dereference(b);

            if (a == b)
            {
                continue;
            }

            if (a.Tag == CellTag.Reference)
            {
                // Bind the younger variable to the older one so the binding survives heap truncation.
                if (b.Tag == CellTag.Reference)
                {
                    if (b.Index > a.Index)
                    {
                        Bind(b.Index, a);
                    }
                    else
                    {
                        Bind(a.Index, b);
                    }

                    continue;
                }

                if (occursCheck && OccursIn(a.Index, b))
                {
                    _occursCycleVariable = a;
                    _occursCycleTerm = b;
                    _occursCycleDetected = true;
                    _unificationTop = 0;
                    return false;
                }

                Bind(a.Index, b);
                continue;
            }

            if (b.Tag == CellTag.Reference)
            {
                if (occursCheck && OccursIn(b.Index, a))
                {
                    _occursCycleVariable = b;
                    _occursCycleTerm = a;
                    _occursCycleDetected = true;
                    _unificationTop = 0;
                    return false;
                }

                Bind(b.Index, a);
                continue;
            }

            if (a.Tag != CellTag.Structure || b.Tag != CellTag.Structure)
            {
                _unificationTop = 0;
                return false;
            }

            var functorId = _heap[a.Index].Index;
            if (functorId != _heap[b.Index].Index)
            {
                _unificationTop = 0;
                return false;
            }

            // Rational trees can lead back to the same pair of structures. Their arguments were
            // already scheduled on the first visit, so revisiting the pair adds no constraint and
            // would otherwise make ordinary unification loop forever.
            var lower = (uint)Math.Min(a.Index, b.Index);
            var upper = (uint)Math.Max(a.Index, b.Index);
            var pair = ((ulong)lower << 32) | upper;
            if (!_unificationVisited.Add(pair))
            {
                continue;
            }

            var arity = _symbols.ArityOf(functorId);
            for (var i = arity; i >= 1; i--)
            {
                PushUnification(_heap[a.Index + i], _heap[b.Index + i]);
            }
        }

        return true;
    }

    internal bool IsDisposed => _disposed;

    // A suspended call cannot have entered clauses born after its last answer.
    // Redo can enter new clauses while older alternatives are still reachable.
    internal (int First, int Last)? RetainedGenerations =>
        !_disposed && (IsRunning || _solutionPending)
            ? (_callGeneration, IsRunning ? _program.Generation : _suspendedGeneration)
            : null;

    internal void ReleaseDynamicCursors()
    {
        for (var i = 0; i < _choicePoints.Length; i++)
            _choicePoints[i].ClauseCursor = null;
        BuiltinCursor = null;
    }

    private void ResetState()
    {
        Streams.AbortOutputScopes();
        // Backtrackable global assignments must not outlive their top-level goal: fire the whole
        // undo stack before the trail and heap they are ordered against are discarded.
        UndoTrail(0);

        for (var i = 0; i < _b; i++)
            _choicePoints[i].ClauseCursor = null;
        BuiltinCursor = null;

        _h = 0;
        _tr = 0;
        _stackTop = 0;
        _e = -1;
        _b = 0;
        _b0 = 0;
        _savedTop = 0;
        _unificationTop = 0;
        _callableTop = 0;
        _occursCheckTop = 0;
        _writeMode = false;
        _structureArgument = 0;
        _argumentCount = 0;
        _halted = false;
        _forceTrail = false;
        _solutionPending = false;
        _currentBuiltin = -1;
        _collectDepth = 0;
        _hasFrozen = false;
        _wokenCount = 0;
        _deferredCleanups.Clear();
        ExitCode = 0;
        // A dispatch that is aborting is still marked running until its finally block, but its
        // reset stacks no longer retain any dynamic-clause generation.
        if (!IsRunning && _program.HasRetiredClauses)
            _program.ReclaimDynamicClauses();
        _callGeneration = _program.Generation;
    }

    private bool TryEntryPoint(int functorId, out int entry) =>
        _program.TryGetEntryPoint(functorId, out entry) || UndefinedProcedure(functorId);

    internal bool UndefinedProcedure(int functorId)
    {
        switch (_program.UnknownAction(functorId))
        {
            case UnknownProcedureAction.Fail:
                return false;

            case UnknownProcedureAction.Warning:
                var functor = _symbols.GetFunctor(functorId);
                var name = _symbols.AtomName(functor.NameAtom);
                Streams.UserError.Writer!.WriteLine(
                    $"Warning: undefined procedure {ModuleProcedureName.Display(name)}/{functor.Arity}"
                );
                return false;

            default:
                throw PrologErrors.UndefinedProcedure(this, functorId);
        }
    }

    private void Allocate(int slots)
    {
        var previousTop = _stackTop;

        // A frame may not overwrite stack space a live choice point still needs.
        var frameBase = _b > 0 ? Math.Max(_stackTop, _choicePoints[_b - 1].StackTop) : _stackTop;
        var needed = FrameHeaderSize + slots;
        if (needed > _stackLimit - frameBase)
        {
            GrowStack((long)frameBase + needed);
        }

        _stack[frameBase + FrameContinuation] = Cell.Integer60(_continuation);
        _stack[frameBase + FrameEnvironment] = Cell.Integer60(_e);
        _stack[frameBase + FramePreviousTop] = Cell.Integer60(previousTop);
        _stack[frameBase + FrameCutBarrier] = Cell.Integer60(_b0);

        _e = frameBase;
        _stackTop = frameBase + needed;
    }

    private void Deallocate()
    {
        var frame = _e;
        _continuation = (int)_stack[frame + FrameContinuation].Integer;
        _stackTop = (int)_stack[frame + FramePreviousTop].Integer;
        _e = (int)_stack[frame + FrameEnvironment].Integer;
    }

    private Cell BeginStructure(int functorId)
    {
        var arity = _symbols.ArityOf(functorId);
        EnsureHeap(1 + arity);
        var address = _h;
        _heap[_h++] = Cell.Functor(functorId);
        _writeMode = true;
        return Cell.Structure(address);
    }

    private bool GetStructure(int functorId, Cell subject)
    {
        var cell = Dereference(subject);

        if (cell.Tag == CellTag.Reference)
        {
            var structure = BeginStructure(functorId);
            Bind(cell.Index, structure);
            return true;
        }

        if (cell.Tag == CellTag.Structure && _heap[cell.Index].Index == functorId)
        {
            _structureArgument = cell.Index + 1;
            _writeMode = false;
            return true;
        }

        return false;
    }

    private bool UnifyConstantWith(Cell subject, Cell constant)
    {
        var cell = Dereference(subject);
        if (cell.Tag == CellTag.Reference)
        {
            Bind(cell.Index, constant);
            return true;
        }

        return cell == constant;
    }

    /// <summary>
    /// Pushes a fresh unbound variable and returns its cell. The cell is returned rather than the
    /// address because growing the heap replaces the array, and an expression such as
    /// <c>_heap[NewVariable()]</c> would index the array that existed before the growth.
    /// </summary>
    private Cell NewVariable()
    {
        EnsureHeap(1);
        var address = _h;
        var cell = Cell.Reference(address);
        _heap[address] = cell;
        _h = address + 1;
        return cell;
    }

    private void Bind(int address, Cell value)
    {
        // Only bindings older than the newest choice point need undoing; younger cells vanish with the
        // heap. A tentative unification suspends that reasoning and trails everything. Trail capacity
        // is ensured before mutating _heap so a trail-limit error leaves no untrailed binding behind.
        if (_forceTrail || (_b > 0 && address < _choicePoints[_b - 1].HeapTop))
        {
            if (_tr >= _trailLimit)
            {
                GrowTrail();
            }

            _trail[_tr++] = address;
        }

        _heap[address] = value;

        // Only recorded here: the goal runs at the next wake point, since a binding can happen while
        // a structure is still being written and must not allocate.
        if (_hasFrozen && _frozen.ContainsKey(address))
        {
            RecordWoken(address);
        }
    }

    private void UndoTrail(int mark)
    {
        if (_valueUndoTop == 0)
        {
            while (_tr > mark)
            {
                var address = _trail[--_tr];
                _heap[address] = Cell.Reference(address);
            }
        }
        else
        {
            // A binding and a setarg/3 can target the same heap address, so their restores must
            // interleave in exact reverse chronology. A value-undo entry's mark is the trail
            // position just above its own sentinel: it fires when the unwind reaches that
            // position, before the sentinel itself pops.
            while (_tr > mark)
            {
                while (_valueUndoTop > 0 && _valueUndo[_valueUndoTop - 1].TrailMark == _tr)
                {
                    ref var assignment = ref _valueUndo[--_valueUndoTop];
                    _heap[assignment.Address] = assignment.Previous;
                }

                var address = _trail[--_tr];
                _heap[address] = Cell.Reference(address);
            }
        }

        // A backtrackable global assignment is undone when the trail unwinds below its sentinel
        // entry. Dictionary state is disjoint from the heap, so its order against the loops above
        // does not matter. Tentative-unification undos always target a mark at or above every
        // recorded assignment, so they can never fire one.
        while (_globalUndoTop > 0 && _globalUndo[_globalUndoTop - 1].TrailMark > mark)
        {
            ref var undo = ref _globalUndo[--_globalUndoTop];
            if (undo.HadValue)
            {
                _globals[undo.KeyAtom] = undo.Previous;
            }
            else
            {
                _globals.Remove(undo.KeyAtom);
            }
        }

        // Frozen goals unwind the same way, and a trial unification never freezes, so the same
        // reasoning about tentative marks holds.
        while (_frozenUndoTop > 0 && _frozenUndo[_frozenUndoTop - 1].TrailMark > mark)
        {
            ref var undo = ref _frozenUndo[--_frozenUndoTop];
            if (undo.HadGoal)
            {
                _frozen[undo.Address] = undo.Previous;
            }
            else
            {
                _frozen.Remove(undo.Address);
            }
        }
    }

    /// <summary>
    /// Destructively assigns the heap cell at <paramref name="address"/>, a structure argument
    /// slot. A backtrackable assignment records the previous cell on the value-undo stack behind
    /// its own sentinel trail entry — unless the slot is younger than every choice point, in
    /// which case backtracking discards it with the heap and nothing needs recording.
    /// </summary>
    internal void SetArgument(int address, Cell value, bool backtrackable)
    {
        if (backtrackable && _b > 0 && address < _choicePoints[_b - 1].HeapTop)
        {
            EnsureTrail();
            EnsureValueUndo();
            var sentinel = NewVariable();
            _trail[_tr++] = sentinel.Index;

            ref var undo = ref _valueUndo[_valueUndoTop++];
            undo.TrailMark = _tr;
            undo.Address = address;
            undo.Previous = _heap[address];
        }

        _heap[address] = value;
    }

    private struct ValueUndo
    {
        public int TrailMark;
        public int Address;
        public Cell Previous;
    }

    private DetachedTerm Detach(Cell value)
    {
        var buffer = new TermBuffer();
        var frozen = HasFrozen ? TermBuiltins.FrozenPairs(this, value) : Cell.Atom(_symbols.EmptyList);
        if (TermList.IsEmpty(this, frozen))
        {
            return new DetachedTerm(buffer, buffer.Copy(this, value), false);
        }

        var pair = CreateStructure(_wakePairFunctor, [value, frozen]);
        return new DetachedTerm(buffer, buffer.Copy(this, pair), true);
    }

    private Cell MaterializeDetached(DetachedTerm detached)
    {
        var origin = detached.Buffer.Materialize(this);
        var copy = _heap[origin + detached.Root];
        if (!detached.HasFrozenGoals)
        {
            return copy;
        }

        TermBuiltins.RestoreFrozenGoals(this, _heap[copy.Index + 2]);
        return _heap[copy.Index + 1];
    }

    /// <summary>
    /// Sets the global variable named by <paramref name="keyAtom"/>. A backtrackable assignment
    /// stores the live cell and is undone when the trail unwinds below the sentinel entry pushed
    /// here; a non-backtrackable one stores a detached copy that survives any unwinding.
    /// </summary>
    internal void SetGlobal(int keyAtom, Cell value, bool backtrackable)
    {
        if (!backtrackable)
        {
            _globals[keyAtom] = new GlobalVariable(default, Detach(value));
            return;
        }

        // The sentinel gives this assignment its own trail position, so undo entries stay totally
        // ordered against choice-point trail tops even when nothing else was trailed in between.
        EnsureTrail();
        EnsureGlobalUndo();
        var sentinel = NewVariable();
        _trail[_tr++] = sentinel.Index;

        ref var undo = ref _globalUndo[_globalUndoTop++];
        undo.TrailMark = _tr;
        undo.KeyAtom = keyAtom;
        undo.HadValue = _globals.TryGetValue(keyAtom, out var previous);
        undo.Previous = previous;

        _globals[keyAtom] = new GlobalVariable(value, null);
    }

    /// <summary>
    /// Reads the global variable named by <paramref name="keyAtom"/>. A detached value
    /// materializes as a fresh copy on the heap, the way a collected solution does.
    /// </summary>
    internal bool TryGetGlobal(int keyAtom, out Cell value)
    {
        if (!_globals.TryGetValue(keyAtom, out var entry))
        {
            value = default;
            return false;
        }

        value = entry.Detached is DetachedTerm detached ? MaterializeDetached(detached) : entry.Live;
        return true;
    }

    internal bool RegisterCleanup(int barrier, Cell cleanup)
    {
        // Capture before Goal runs: its failure choice point protects this argument, including
        // an unbound reference whose binding may change between solutions or before an outer cut.
        _deferredCleanups.Add(new DeferredCleanup(barrier, cleanup, false));
        return true;
    }

    internal bool DeferCleanup(int barrier)
    {
        for (var index = _deferredCleanups.Count - 1; index >= 0; index--)
        {
            if (_deferredCleanups[index].Barrier == barrier)
            {
                _deferredCleanups[index] = _deferredCleanups[index] with { Deferred = true };
                return true;
            }
        }

        // The library registers every cleanup it defers. Anything else is a fault the program can catch.
        throw PrologErrors.System(this);
    }

    internal bool UndeferCleanup()
    {
        if (_deferredCleanups.Count > 0)
        {
            _deferredCleanups.RemoveAt(_deferredCleanups.Count - 1);
        }

        return true;
    }

    /// <summary>
    /// Finds the smallest global-variable key at or above <paramref name="fromKeyAtom"/> without
    /// materializing its value, so an enumeration can carry its position as one integer that stays
    /// valid when assignments land between solutions.
    /// </summary>
    internal bool TryPeekNextGlobalKey(int fromKeyAtom, out int keyAtom)
    {
        var found = false;
        var best = int.MaxValue;
        foreach (var candidate in _globals.Keys)
        {
            if (candidate >= fromKeyAtom && candidate < best)
            {
                best = candidate;
                found = true;
            }
        }

        keyAtom = found ? best : 0;
        return found;
    }

    private readonly record struct DetachedTerm(TermBuffer Buffer, int Root, bool HasFrozenGoals);

    private readonly record struct GlobalVariable(Cell Live, DetachedTerm? Detached);

    private readonly record struct DeferredCleanup(int Barrier, Cell Cleanup, bool Deferred);

    private struct GlobalUndo
    {
        public int TrailMark;
        public int KeyAtom;
        public bool HadValue;
        public GlobalVariable Previous;
    }

    /// <summary>
    /// Freezes <paramref name="goal"/> on the unbound variable at <paramref name="address"/>, after any
    /// goal already frozen there. Backtracking past this undoes it, through its own sentinel trail
    /// entry the way a backtrackable global assignment is undone.
    /// </summary>
    internal void Freeze(int address, Cell goal)
    {
        var hadGoal = _frozen.TryGetValue(address, out var previous);
        EnsureTrail();
        EnsureFrozenUndo();
        var frozen = hadGoal ? CreateStructure(_frozenAndFunctor, [previous, goal]) : goal;
        var sentinel = NewVariable();
        _trail[_tr++] = sentinel.Index;

        ref var undo = ref _frozenUndo[_frozenUndoTop++];
        undo.TrailMark = _tr;
        undo.Address = address;
        undo.HadGoal = hadGoal;
        undo.Previous = previous;

        _frozen[address] = frozen;
        _hasFrozen = true;
    }

    /// <summary>Whether any variable has a goal frozen on it, which is all a copy needs to know to skip looking.</summary>
    internal bool HasFrozen => _frozen.Count != 0;

    /// <summary>The goal frozen on the unbound variable at <paramref name="address"/>, if any.</summary>
    internal bool TryGetFrozen(int address, out Cell goal) => _frozen.TryGetValue(address, out goal);

    private void RecordWoken(int address)
    {
        if (_wokenCount == _woken.Length)
        {
            GrowArray(ref _woken, (long)_wokenCount + 1, Array.MaxLength);
        }

        _woken[_wokenCount++] = address;
    }

    /// <summary>
    /// At a wake point, runs the goals of the frozen variables bound since the last one before the
    /// instruction at <paramref name="resume"/> does its work. A frame keeps the instruction's
    /// address, the <paramref name="liveArguments"/> registers it still needs, and the caller's
    /// continuation and cut barrier; <c>'$wakeup'/1</c> then runs the goals and returns through
    /// <see cref="BytecodeProgram.WakeReturnAddress"/>, which restores all of it and runs the
    /// instruction again.
    /// </summary>
    /// <returns>
    /// Whether the wake-up was set up; <see langword="false"/> when every recorded binding has since
    /// been undone, which leaves the instruction to proceed as usual.
    /// </returns>
    private bool Wake(int resume, int liveArguments)
    {
        _wakeSeen.Clear();
        _wakeAddresses.Clear();
        for (var index = 0; index < _wokenCount; index++)
        {
            var address = _woken[index];

            // A record can outlive its binding: a trial unification undoes what it bound, and
            // backtracking undoes the rest without touching this array, which keeps the backtracking
            // path free of it. Either way the variable is unbound again, or its heap cell was
            // discarded, and there is nothing to wake.
            if (
                address < _h
                && _heap[address] != Cell.Reference(address)
                && _frozen.ContainsKey(address)
                && _wakeSeen.Add(address)
            )
            {
                _wakeAddresses.Add(address);
            }
        }

        _wokenCount = 0;
        if (_wakeAddresses.Count == 0)
        {
            return false;
        }

        Allocate(2 + liveArguments);
        _stack[_e + FrameHeaderSize] = Cell.Integer60(resume);
        _stack[_e + FrameHeaderSize + 1] = Cell.Integer60(liveArguments);
        for (var i = 0; i < liveArguments; i++)
        {
            _stack[_e + FrameHeaderSize + 2 + i] = _x[i];
        }

        var pairs = Cell.Atom(_symbols.EmptyList);
        for (var i = _wakeAddresses.Count - 1; i >= 0; i--)
        {
            var address = _wakeAddresses[i];
            var pair = CreateStructure(_wakePairFunctor, [Cell.Reference(address), _frozen[address]]);
            pairs = CreateList([pair], pairs);
        }

        _x[0] = pairs;
        _argumentCount = 1;
        _continuation = BytecodeProgram.WakeReturnAddress;
        _b0 = _b;
        return TryEntryPoint(_wakeupFunctor, out _pc) ? true : throw PrologErrors.UndefinedProcedure(this, _wakeupFunctor);
    }

    /// <summary>Restores what <see cref="Wake"/> saved and runs its instruction again.</summary>
    private void ReturnFromWake()
    {
        var frame = _e;
        var resume = (int)_stack[frame + FrameHeaderSize].Integer;
        var liveArguments = (int)_stack[frame + FrameHeaderSize + 1].Integer;
        for (var i = 0; i < liveArguments; i++)
        {
            _x[i] = _stack[frame + FrameHeaderSize + 2 + i];
        }

        _argumentCount = liveArguments;
        _b0 = (int)_stack[frame + FrameCutBarrier].Integer;
        Deallocate();
        _pc = resume;
    }

    private struct FrozenUndo
    {
        public int TrailMark;
        public int Address;
        public bool HadGoal;
        public Cell Previous;
    }

    private void PushChoicePoint(int alternative)
    {
        if (_b >= _choicePointLimit)
        {
            GrowChoicePoints();
        }

        if (_argumentCount > _savedArguments.Length - _savedTop)
        {
            GrowSavedArguments();
        }

        Array.Copy(_x, 0, _savedArguments, _savedTop, _argumentCount);

        ref var point = ref _choicePoints[_b];
        point.Alternative = alternative;
        point.ArgumentBase = _savedTop;
        point.ArgumentCount = _argumentCount;
        point.HeapTop = _h;
        point.TrailTop = _tr;

        // The protection watermark must be monotone up the choice-point stack. Deallocate lowers
        // _stackTop below frames that older choice points still reference; recording the raw value
        // here would let Allocate reuse their stack space and clobber a live frame.
        point.StackTop = _b > 0 ? Math.Max(_stackTop, _choicePoints[_b - 1].StackTop) : _stackTop;
        point.Environment = _e;
        point.Continuation = _continuation;
        point.CutBarrier = _b0;
        point.CollectDepth = _collectDepth;
        point.CatchRecovery = -1;
        point.CatcherSlot = 0;
        point.CatchActive = false;
        point.ClauseCursor = null;
        point.ClauseGeneration = 0;

        _savedTop += _argumentCount;
        _b++;
    }

    private bool Backtrack()
    {
        DebugTransfer?.Invoke("Fail", _e);
        if (_b == 0)
        {
            return false;
        }

        ref var point = ref _choicePoints[_b - 1];
        UndoTrail(point.TrailTop);
        _h = point.HeapTop;
        Array.Copy(_savedArguments, point.ArgumentBase, _x, 0, point.ArgumentCount);
        _argumentCount = point.ArgumentCount;
        _savedTop = point.ArgumentBase + point.ArgumentCount;
        _stackTop = point.StackTop;
        _e = point.Environment;
        _continuation = point.Continuation;
        _b0 = point.CutBarrier;
        _collectDepth = point.CollectDepth;

        _pc = point.Alternative;
        DebugTransfer?.Invoke("Redo", _e);
        return true;
    }

    private void CutTo(int barrier)
    {
        if (barrier >= _b)
        {
            return;
        }

        var retained = _deferredCleanups.Count;
        while (retained > 0 && _deferredCleanups[retained - 1].Barrier > barrier)
        {
            retained--;
        }

        var cleanups = Cell.Atom(_symbols.EmptyList);
        if (retained < _deferredCleanups.Count)
        {
            for (var index = retained; index < _deferredCleanups.Count; index++)
            {
                var record = _deferredCleanups[index];
                if (!record.Deferred)
                {
                    throw PrologErrors.System(this);
                }

                cleanups = CreateList([record.Cleanup], cleanups);
            }

            _deferredCleanups.RemoveRange(retained, _deferredCleanups.Count - retained);
        }

        _b = barrier;
        _savedTop = barrier > 0 ? _choicePoints[barrier - 1].ArgumentBase + _choicePoints[barrier - 1].ArgumentCount : 0;
        if (TermList.IsEmpty(this, cleanups))
        {
            return;
        }

        _x[0] = cleanups;
        _argumentCount = 1;
        _continuation = _pc;
        _b0 = _b;
        if (!TryEntryPoint(_runCleanupsFunctor, out _pc))
        {
            throw PrologErrors.UndefinedProcedure(this, _runCleanupsFunctor);
        }
    }

    private void PushUnification(Cell left, Cell right)
    {
        if (2 > _unificationStack.Length - _unificationTop)
        {
            GrowWorkStack(ref _unificationStack, (long)_unificationTop + 2);
        }

        _unificationStack[_unificationTop++] = left;
        _unificationStack[_unificationTop++] = right;
    }

    private bool OccursIn(int variableAddress, Cell term)
    {
        // UnifyCore has already dereferenced both terms and handled variable pairs.
        if (term.Tag != CellTag.Structure)
            return false;

        if (_occursCheckVisited.Length == 0)
        {
            GrowArray(ref _occursCheckStack, 256, Array.MaxLength);
            GrowArray(ref _occursCheckVisited, _heap.Length, Array.MaxLength);
        }

        var epoch = NextOccursCheckEpoch();
        _occursCheckTop = 0;
        PushOccursCheck(term);

        while (_occursCheckTop > 0)
        {
            var cell = Dereference(_occursCheckStack[--_occursCheckTop]);

            if (cell.Tag == CellTag.Reference)
            {
                if (cell.Index == variableAddress)
                {
                    _occursCheckTop = 0;
                    return true;
                }

                continue;
            }

            if (cell.Tag != CellTag.Structure || _occursCheckVisited[cell.Index] == epoch)
            {
                continue;
            }

            _occursCheckVisited[cell.Index] = epoch;
            var arity = _symbols.ArityOf(_heap[cell.Index].Index);
            for (var i = arity; i >= 1; i--)
            {
                PushOccursCheck(_heap[cell.Index + i]);
            }
        }

        return false;
    }

    private int NextOccursCheckEpoch()
    {
        _occursCheckEpoch = unchecked(_occursCheckEpoch + 1);
        if (_occursCheckEpoch > 0)
        {
            return _occursCheckEpoch;
        }

        Array.Clear(_occursCheckVisited);
        _occursCheckEpoch = 1;
        return _occursCheckEpoch;
    }

    private void PushOccursCheck(Cell cell)
    {
        if (_occursCheckTop == _occursCheckStack.Length)
        {
            GrowArray(ref _occursCheckStack, (long)_occursCheckTop + 1, Array.MaxLength);
        }

        _occursCheckStack[_occursCheckTop++] = cell;
    }

    private void DiscardUnneededForcedTrail(int trailMark)
    {
        if (_b == 0)
        {
            _tr = trailMark;
            return;
        }

        var heapTop = _choicePoints[_b - 1].HeapTop;
        var write = trailMark;
        for (var read = trailMark; read < _tr; read++)
        {
            if (_trail[read] < heapTop)
            {
                _trail[write++] = _trail[read];
            }
        }

        _tr = write;
    }

    private void EnsureHeap(int required)
    {
        if (required <= _heapLimit - _h)
        {
            return;
        }

        GrowHeap(required);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowHeap(int required)
    {
        var requested = (long)_h + required;
        if (_heap.Length < LargeHeapCells)
        {
            // Validation builds temporary clause terms and skips intermediate copies
            // for large clauses. Ordinary calls can stay on a smaller heap for longer.
            var target = (_forSourceValidation, requested) switch
            {
                (true, <= 256) => 256,
                (true, <= 4096) => 4096,
                (false, <= 128) => 128,
                (false, <= 512) => 512,
                (false, <= 3072) => 3072,
                (false, <= 8192) => 8192,
                _ => LargeHeapCells,
            };
            requested = Math.Max(requested, Math.Min(target, _maxHeapCells));
        }
        var capacity = MachineLimits.NextCapacity(_heap.Length, requested, _maxHeapCells);
        if (capacity < 0)
        {
            throw CreateResourceError("memory");
        }

        if (capacity > _heap.Length)
        {
            try
            {
                // Once allocated, visit marks grow atomically with the heap. No traversal
                // spans heap growth, so the marks from earlier epochs need no copying.
                var nextHeap = new Cell[capacity];
                int[] nextVisited = _occursCheckVisited.Length == 0 ? [] : new int[capacity];
                Array.Copy(_heap, nextHeap, _h);
                _heap = nextHeap;
                _occursCheckVisited = nextVisited;
            }
            catch (OutOfMemoryException)
            {
                throw CreateResourceError("memory");
            }
        }

        _heapLimit = Math.Min(_heap.Length, _maxHeapCells);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowStack(long required)
    {
        // A wide frame can skip the smaller sizes. Preserve cells above _stackTop
        // as well, since a choice point can still reference a deallocated frame.
        var target = required switch
        {
            <= 32 => 32,
            <= 256 => 256,
            <= 1024 => 1024,
            _ => 8192,
        };
        GrowArray(ref _stack, Math.Max(required, Math.Min(target, _maxStackCells)), _maxStackCells);
        _stackLimit = Math.Min(_stack.Length, _maxStackCells);
    }

    private void EnsureTrail()
    {
        if (_tr >= _trailLimit)
        {
            GrowTrail();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowTrail()
    {
        // Keep short trails small, then skip intermediate copies for deep searches.
        // Only spare capacity can be clamped. An entry past the limit must still fail.
        var required = (long)_tr + 1;
        var target = required switch
        {
            <= 64 => 64,
            <= 256 => 256,
            _ => 4096,
        };
        GrowArray(ref _trail, Math.Max(required, Math.Min(target, _maxTrailEntries)), _maxTrailEntries);
        _trailLimit = Math.Min(_trail.Length, _maxTrailEntries);
    }

    private void EnsureValueUndo()
    {
        if (_valueUndoTop == _valueUndo.Length)
        {
            GrowArray(ref _valueUndo, (long)_valueUndoTop + 1, _maxTrailEntries);
        }
    }

    private void EnsureGlobalUndo()
    {
        if (_globalUndoTop == _globalUndo.Length)
        {
            GrowArray(ref _globalUndo, (long)_globalUndoTop + 1, _maxTrailEntries);
        }
    }

    private void EnsureFrozenUndo()
    {
        if (_frozenUndoTop == _frozenUndo.Length)
        {
            GrowArray(ref _frozenUndo, (long)_frozenUndoTop + 1, _maxTrailEntries);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowSavedArguments()
    {
        // Most queries save few arguments. Allow a full register set for wide calls,
        // then skip intermediate copies on the way to the former initial capacity.
        var required = (long)_savedTop + _argumentCount;
        var target = required switch
        {
            <= 64 => 64,
            <= ArgumentRegisterCount => ArgumentRegisterCount,
            _ => Math.Max(4096, required),
        };
        GrowArray(ref _savedArguments, target, Array.MaxLength);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowChoicePoints()
    {
        // Most searches have few live alternatives. Skip intermediate copies on deep
        // searches, but never clamp the required depth to the configured limit.
        var required = (long)_b + 1;
        var target = required switch
        {
            <= 8 => 8,
            <= 32 => 32,
            _ => 512,
        };
        GrowArray(ref _choicePoints, Math.Max(required, Math.Min(target, _maxChoicePoints)), _maxChoicePoints);
        _choicePointLimit = Math.Min(_choicePoints.Length, _maxChoicePoints);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowWorkStack(ref Cell[] stack, long required)
    {
        // The small capacities fit whole unification pairs and callable triples.
        // For deeper walks, jump to the original capacity before doubling.
        var target = required switch
        {
            <= 12 => 12,
            <= 48 => 48,
            _ => Math.Max(256, required),
        };
        GrowArray(ref stack, target, Array.MaxLength);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowArray<T>(ref T[] array, long required, int limit)
    {
        var capacity = MachineLimits.NextCapacity(array.Length, required, limit);
        if (capacity < 0)
        {
            throw CreateResourceError("memory");
        }

        if (capacity > array.Length)
        {
            try
            {
                Array.Resize(ref array, capacity);
            }
            catch (OutOfMemoryException)
            {
                throw CreateResourceError("memory");
            }
        }
    }
}
