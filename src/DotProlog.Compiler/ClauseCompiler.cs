using System.Runtime.CompilerServices;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Lowers one clause to bytecode.
/// </summary>
/// <remarks>
/// Every clause variable — named or temporary — gets an environment slot holding a heap cell, so the
/// engine never has to distinguish stack variables from heap variables. Argument registers are used
/// only to pass arguments across a call. Reloaded constant facts can match those registers
/// directly and return without allocating an environment.
/// </remarks>
internal sealed class ClauseCompiler
{
    private readonly BytecodeProgram _program;
    private readonly ConstantPool _constants;
    private readonly bool _reclaimableCode;

    // Collect normalizes whole clauses under the flags at their source position.
    // Runtime callers and host-supplied multifile clauses can still pass reader syntax.
    internal bool ClausesAreNormalized { get; init; }

    internal DynamicCodeBlock CodeStorage { get; private set; }
    private readonly List<Diagnostic> _diagnostics;
    private readonly string? _fileName;
    private readonly IReadOnlySet<int>? _unitDefinitions;
    private readonly bool _enforceStrictIso;
    private readonly bool _allowImplementationHelpers;
    private readonly bool _allowQueryBindings;
    private readonly bool _sourceGoals;
    private readonly CompilationSourceMap? _sourceMap;
    private string? _sourceFileName;
    private SourceDebugger.Clause? _debugClause;
    private readonly Dictionary<string, int> _slots;

    private Queue<(int Slot, CompoundTerm Term)>? _pendingHead;
    private StructureScratch? _structures;
    private int _slotCount;
    private bool _failed;

    /// <summary>Environment slot holding the barrier a <c>!</c> should cut to, or -1 for the clause barrier.</summary>
    private int _cutSlot = -1;

    // Bound the scratch space carried from a wide predicate into later ones.
    // Clearing a nonempty variable map touches its entire bucket array.
    internal bool CanReuseForNextPredicate => _slots.Capacity <= 256 && (_pendingHead is null || _pendingHead.Capacity <= 256);

    internal ClauseCompiler(
        BytecodeProgram program,
        ConstantPool? constants,
        List<Diagnostic> diagnostics,
        string? fileName,
        IReadOnlySet<int>? unitDefinitions = null,
        bool trustedImplementation = false,
        bool allowImplementationHelpers = false,
        bool allowQueryBindings = false,
        CompilationSourceMap? sourceMap = null,
        bool reclaimableCode = false,
        bool sourceGoals = false,
        Dictionary<string, int>? variableSlots = null
    )
    {
        _program = program;
        // A query can hand over its first-occurrence table. CompileCore
        // clears the entries before assigning any environment slots.
        _slots = variableSlots ?? new Dictionary<string, int>(StringComparer.Ordinal);
        _sourceGoals = sourceGoals;
        _reclaimableCode = reclaimableCode;
        _constants = reclaimableCode
            ? new ConstantPool(program)
            : constants ?? throw new ArgumentNullException(nameof(constants));
        _diagnostics = diagnostics;
        _fileName = fileName;
        _unitDefinitions = unitDefinitions;
        _enforceStrictIso = program.LanguageMode == PrologLanguageMode.StrictIso && !trustedImplementation;
        _allowImplementationHelpers = allowImplementationHelpers;
        _allowQueryBindings = allowQueryBindings;
        _sourceMap = sourceMap;
    }

    /// <summary>
    /// Emits <paramref name="head"/> and <paramref name="body"/> and returns the address of the
    /// clause's first instruction, or -1 if the clause could not be compiled.
    /// </summary>
    internal int Compile(SyntaxTerm head, SyntaxTerm? body, bool compactFacts = false) =>
        Compile(head, body, out _, compactFacts);

    // The loader indexes the same head that produced the matching instructions.
    // In particular, a host can supply multifile clauses with raw string literals.
    internal int Compile(SyntaxTerm head, SyntaxTerm? body, out SyntaxTerm normalizedHead, bool compactFacts = false)
    {
        CodeStorage = default;
        if (!_reclaimableCode)
            return CompileCore(head, body, out normalizedHead, compactFacts);

        _constants.Reset();
        var start = _program.CodeLength;
        var constantStart = _program.ConstantCount;
        try
        {
            var address = CompileCore(head, body, out normalizedHead, compactFacts: false);
            if (address < 0)
            {
                _program.DiscardPrivateCompilation(start, constantStart);
                return -1;
            }
            CodeStorage = _program.StoreDynamicCode(start, constantStart);
            return CodeStorage.CodeStart;
        }
        catch
        {
            _program.DiscardPrivateCompilation(start, constantStart);
            throw;
        }
    }

    private int CompileCore(SyntaxTerm rawHead, SyntaxTerm? body, out SyntaxTerm head, bool compactFacts)
    {
        // Reuse storage across clauses and predicates, but no clause-local state.
        _slots.Clear();
        _pendingHead?.Clear();
        _slotCount = 0;
        _failed = false;
        _cutSlot = -1;
        _sourceFileName = _sourceMap?.DocumentOf(rawHead, _fileName) ?? _fileName;

        head = rawHead;
        if (!ClausesAreNormalized)
        {
            head = TermNormalizer.Normalize(rawHead, _program.Flags.DoubleQuotes, _program.Flags.CodePointCharacters);
            if (body is not null)
                body = TermNormalizer.Normalize(body, _program.Flags.DoubleQuotes, _program.Flags.CodePointCharacters);
        }

        if (head is not (AtomTerm or CompoundTerm))
        {
            Report(CompilerDiagnosticIds.InvalidClauseHead, "A clause head must be an atom or a compound term.", head.Span);
            return -1;
        }

        var headName = head is AtomTerm headAtom ? headAtom.Name : ((CompoundTerm)head).Name;
        if (
            _enforceStrictIso
            && !_allowImplementationHelpers
            && headName.StartsWith('$')
            && headName is not ("$goal" or "$directive" or "$query" or "$meta_control")
        )
        {
            Report(
                CompilerDiagnosticIds.StrictIsoViolation,
                $"The reserved implementation predicate {headName} is not available in strict ISO mode.",
                head.Span
            );
            return -1;
        }

        // GetConstant needs no slots and leaves the continuation intact.
        // Proceed still wakes goals after the entire head has matched.
        if (_sourceMap?.Debugger is null && compactFacts && body is null && HasOnlyConstantArguments(head))
        {
            var entry = _program.CodeLength;
            CompileHead(head);
            _program.Emit(_failed ? OpCode.Fail : OpCode.Proceed);
            return _failed ? -1 : entry;
        }

        var start = _program.Emit(OpCode.Allocate, 0);
        _sourceMap?.Record(start, _sourceFileName, head.Span);
        var slotCountOperand = start + 1;

        _debugClause = _sourceMap?.Debugger?.BeginClause(_sourceFileName, headName, head is CompoundTerm term ? term.Arity : 0);
        CompileHead(head);
        if (headName != "$directive")
            _debugClause?.Mark(head.Span);
        if (body is null)
        {
            _debugClause?.Exit();
            _program.Emit(OpCode.Deallocate);
            _program.Emit(OpCode.Proceed);
        }
        else
        {
            // Keep the caller visible across tail calls only in a source debug session.
            CompileSequence(body, isTail: _debugClause is null);
            if (_debugClause is not null)
            {
                _debugClause.Exit();
                EmitReturnIfLast(true);
            }
        }

        _program.Patch(slotCountOperand, _slotCount);

        if (!_failed)
        {
            return start;
        }

        // A goal the compiler rejects returns without ending the clause. End it here: the loader
        // keeps what was emitted for the clauses around the rejected one, and without this the
        // rejected clause would run on into the code emitted after it when called.
        _program.Emit(OpCode.Deallocate);
        _program.Emit(OpCode.Fail);
        return -1;
    }

    /// <summary>
    /// Compiles a conjunction of goals. When <paramref name="isTail"/> is set, the last goal returns
    /// from the clause; otherwise control falls through to whatever follows.
    /// </summary>
    private void CompileSequence(SyntaxTerm body, bool isTail)
    {
        // Walk the right spine without materializing a list, retaining the preceding goal's
        // tail position when the final term is true.
        while (body is CompoundTerm { Name: ",", Arity: 2 } conjunction)
        {
            var goal = conjunction.Arguments[0];
            body = conjunction.Arguments[1];
            if (body is AtomTerm { Name: "true" })
            {
                CompileGoal(goal, isLast: isTail);
                return;
            }

            CompileGoal(goal, isLast: false);
        }

        if (body is AtomTerm { Name: "true" })
        {
            EmitReturnIfLast(isTail);
        }
        else
        {
            CompileGoal(body, isLast: isTail);
        }
    }

    private static bool HasOnlyConstantArguments(SyntaxTerm head)
    {
        if (head is CompoundTerm compound)
        {
            for (var i = 0; i < compound.Arity; i++)
                if (compound.Arguments[i] is VariableTerm or CompoundTerm)
                    return false;
        }
        return true;
    }

    private void CompileHead(SyntaxTerm head)
    {
        if (head is not CompoundTerm compound)
        {
            return;
        }

        if (!CheckArity(compound.Arity, compound.Span))
        {
            return;
        }

        for (var i = 0; i < compound.Arity; i++)
        {
            var argument = compound.Arguments[i];
            switch (argument)
            {
                case VariableTerm variable:
                {
                    var isFirst = ResolveSlot(variable, out var slot);
                    _program.Emit(isFirst ? OpCode.GetVariable : OpCode.GetValue, slot, i);
                    break;
                }

                case CompoundTerm nested:
                    _program.Emit(OpCode.GetStructureArgument, FunctorOf(nested), i);
                    EmitStructureArguments(nested);
                    break;

                default:
                    _program.Emit(OpCode.GetConstant, ConstantIndexOf(argument), i);
                    break;
            }
        }

        // Match breadth-first. Keep only the outstanding structures, so a list of atoms
        // needs one queue entry and sibling clauses can reuse the same storage.
        while (_pendingHead is not null && _pendingHead.TryDequeue(out var pending))
        {
            _program.Emit(OpCode.GetStructureSlot, FunctorOf(pending.Term), pending.Slot);
            EmitStructureArguments(pending.Term);
        }
    }

    private void EmitStructureArguments(CompoundTerm term)
    {
        if (!CheckArity(term.Arity, term.Span))
        {
            return;
        }

        for (var i = 0; i < term.Arity; i++)
        {
            var argument = term.Arguments[i];
            switch (argument)
            {
                case VariableTerm variable:
                {
                    var isFirst = ResolveSlot(variable, out var slot);
                    _program.Emit(isFirst ? OpCode.UnifyVariable : OpCode.UnifyValue, slot);
                    break;
                }

                case CompoundTerm nested:
                {
                    var slot = AllocateTemporary();
                    _program.Emit(OpCode.UnifyVariable, slot);
                    (_pendingHead ??= new()).Enqueue((slot, nested));
                    break;
                }

                default:
                    _program.Emit(OpCode.UnifyConstant, ConstantIndexOf(argument));
                    break;
            }
        }
    }

    private void CompileGoal(SyntaxTerm goal, bool isLast)
    {
        _sourceMap?.Record(_program.CodeLength, _sourceFileName, goal.Span);
        _debugClause?.Mark(
            goal.Span,
            goal switch
            {
                AtomTerm atom => atom.Name == "!" ? "!" : $"{ModuleProcedureName.Display(atom.Name)}/0",
                CompoundTerm call => $"{ModuleProcedureName.Display(call.Name)}/{call.Arity}",
                _ => "call/1",
            }
        );
        if (goal is AtomTerm { Name: "!" })
        {
            // A cut inside the condition of if-then-else is local to that condition; everywhere else
            // it prunes the whole clause.
            if (_cutSlot < 0)
            {
                _program.Emit(OpCode.Cut);
            }
            else
            {
                _program.Emit(OpCode.CutTo, _cutSlot);
            }

            EmitReturnIfLast(isLast);
            return;
        }

        // A variable goal is a meta-call: 'p :- X' means the same as 'p :- call(X)'.
        if (goal is VariableTerm variableGoal)
        {
            EmitMetaCall(variableGoal, isLast);
            return;
        }

        if (goal is not (AtomTerm or CompoundTerm))
        {
            // ISO treats this as an execution error, not a source rejection. Emitting a meta-call
            // keeps the error catchable and preserves control flow: fail, 4 never evaluates 4.
            EmitMetaCall(goal, isLast);
            return;
        }

        var name = goal is CompoundTerm compound ? compound.Name : ((AtomTerm)goal).Name;
        var arity = goal is CompoundTerm withArguments ? withArguments.Arity : 0;

        if (
            _enforceStrictIso
            && !_allowImplementationHelpers
            && name.StartsWith('$')
            && !(_allowQueryBindings && name == "$bindings" && arity == 1)
        )
        {
            Report(
                CompilerDiagnosticIds.StrictIsoViolation,
                $"The reserved implementation predicate {name}/{arity} is not available in strict ISO mode.",
                goal.Span
            );
            return;
        }

        // Host queries and dynamically constructed goals have not passed through ModuleResolver.
        var compiled = _sourceGoals ? ModuleProcedureName.For("user", name) : name;
        var functorId = _program.Symbols.InternFunctor(compiled, arity);
        var hasUserDefinition = HasUserDefinition(functorId);

        if (
            goal is CompoundTerm control
            && (!hasUserDefinition || name != "*->")
            && CompileControlConstruct(control, name, isLast)
        )
        {
            return;
        }

        if (!CheckArity(arity, goal.Span))
        {
            return;
        }

        // A host query or a dynamically compiled control can contain a bare
        // import or a metapredicate declared by the user module itself.
        if (_program.Modules.User.RequiresContextLookup(new(name, arity)))
        {
            EmitMetaCall(goal, isLast);
            return;
        }

        if (goal is CompoundTerm callable)
        {
            EmitArguments(callable);
        }

        if (
            !hasUserDefinition
            && (
                !_enforceStrictIso
                || !_program.IsStrictIsoExtension(functorId)
                || (_allowQueryBindings && name == "$bindings" && arity == 1)
            )
            && _program.Builtins.TryGetId(functorId, out var builtinId)
        )
        {
            _program.Emit(OpCode.CallBuiltin, builtinId, arity);
            EmitReturnIfLast(isLast);
            return;
        }

        if (isLast)
        {
            // Last-call optimisation: drop the environment before jumping so tail recursion is flat.
            _program.Emit(OpCode.Deallocate);
            _program.Emit(OpCode.Execute, functorId, arity);
            return;
        }

        _program.Emit(OpCode.Call, functorId, arity);
        _debugClause?.RecordCaller();
    }

    /// <summary>
    /// Compiles <c>;/2</c>, <c>-&gt;/2</c>, <c>*-&gt;/2</c>, <c>\+/1</c>, and <c>call/1</c> in place
    /// rather than as calls, and reports whether it did. Compiling them inline is what gives cut its
    /// correct scope: the condition of if-then-else gets its own barrier, while the branches stay
    /// transparent to a cut that should prune the whole clause. A user-defined <c>*-&gt;/2</c> is
    /// an ordinary predicate instead.
    /// </summary>
    private bool CompileControlConstruct(CompoundTerm goal, string name, bool isLast)
    {
        switch (name)
        {
            case "," when goal.Arity == 2:
                CompileSequence(goal, isLast);
                return true;

            case "call" when goal.Arity == 1:
                EmitMetaCall(goal.Arguments[0], isLast);
                return true;

            case ";" when goal.Arity == 2:
                CreateVariablesBeforeBranching(goal);
                CompileDisjunction(goal.Arguments[0], goal.Arguments[1], isLast);
                return true;

            case "->" when goal.Arity == 2:
                // A bare if-then fails when its condition fails.
                CreateVariablesBeforeBranching(goal);
                CompileIfThen(goal.Arguments[0], goal.Arguments[1], soft: false, isLast);
                return true;

            case "*->" when goal.Arity == 2:
                if (_enforceStrictIso)
                {
                    Report(
                        CompilerDiagnosticIds.StrictIsoViolation,
                        "*->/2 is an implementation-specific control construct and is not available in strict ISO mode.",
                        goal.Span
                    );
                    return true;
                }

                // Both paths must agree on slots even when only one of them executes.
                CreateVariablesBeforeBranching(goal);
                var end = EmitSoftCutReplacement(goal, isLast);
                CompileSequence(new CompoundTerm(",", [goal.Arguments[0], goal.Arguments[1]], goal.Span), isLast);
                if (!isLast)
                {
                    _program.Patch(end, _program.CodeLength);
                }
                return true;

            case "\\+" when goal.Arity == 1:
                CreateVariablesBeforeBranching(goal);
                CompileNegation(goal.Arguments[0], isLast);
                return true;

            default:
                return false;
        }
    }

    // A later consultation can supply '*->'/2. Take the ordinary call path in that case,
    // leaving the surrounding disjunction intact. Only the inline control can prune its else.
    private int EmitSoftCutReplacement(CompoundTerm goal, bool isLast, int previousEnd = -1)
    {
        var functor = FunctorOf(goal);
        var control = _program.Emit(OpCode.JumpUnlessUserDefined, functor, 0) + 2;
        EmitArguments(goal);
        if (isLast)
        {
            _program.Emit(OpCode.Deallocate);
            _program.Emit(OpCode.Execute, functor, 2);
            _program.Patch(control, _program.CodeLength);
            return -1;
        }

        _program.Emit(OpCode.Call, functor, 2);
        _debugClause?.RecordCaller();
        var end = _program.Emit(OpCode.Jump, previousEnd) + 1;
        _program.Patch(control, _program.CodeLength);
        return end;
    }

    private void CompileDisjunction(SyntaxTerm left, SyntaxTerm right, bool isLast)
    {
        // '(C -> T ; E)' and '(C *-> T ; E)' are single constructs, not a disjunction of two goals.
        // A right-nested chain of alternatives is walked rather than recursed into, because a goal a
        // running program assembles is not depth-bounded the way reader output is. A ladder of
        // if-then-elses is such a chain: every rung opens its own choice point and commits only
        // that one, so the rungs are laid out one after another and share one end.
        // Until the end address is known, each exit jump's operand links to the
        // previous operand in this disjunction. Nested choices have their own chain.
        var pendingEnd = -1;

        while (true)
        {
            int alternative;
            if (
                left is CompoundTerm { Name: "->" or "*->", Arity: 2 } rung
                && (rung.Name != "*->" || !HasUserDefinition(FunctorOf(rung)))
            )
            {
                var soft = rung.Name == "*->";
                if (soft && _enforceStrictIso)
                {
                    Report(
                        CompilerDiagnosticIds.StrictIsoViolation,
                        "*->/2 is an implementation-specific control construct and is not available in strict ISO mode.",
                        rung.Span
                    );
                    break;
                }

                var slot = AllocateTemporary();
                var conditionSlot = AllocateTemporary();
                alternative = _program.Emit(OpCode.TryBranch, slot, 0) + 2;
                if (soft)
                {
                    pendingEnd = EmitSoftCutReplacement(rung, isLast: false, previousEnd: pendingEnd);
                }
                _program.Emit(OpCode.MarkBarrier, conditionSlot);

                CompileCondition(rung.Arguments[0], conditionSlot);

                // A hard commit discards the condition's own alternatives; a soft cut keeps them and
                // only removes the branch to the else goal.
                _program.Emit(soft ? OpCode.SoftCut : OpCode.CutTo, slot);
                CompileSequence(rung.Arguments[1], isTail: false);
            }
            else
            {
                var slot = AllocateTemporary();
                alternative = _program.Emit(OpCode.TryBranch, slot, 0) + 2;
                CompileSequence(left, isTail: false);
            }

            pendingEnd = _program.Emit(OpCode.Jump, pendingEnd) + 1;
            _program.Patch(alternative, _program.CodeLength);
            _program.Emit(OpCode.TrustMe);

            if (right is not CompoundTerm { Name: ";", Arity: 2 } rest)
            {
                CompileSequence(right, isTail: false);
                break;
            }

            left = rest.Arguments[0];
            right = rest.Arguments[1];
        }

        while (pendingEnd >= 0)
        {
            var previous = _program.Code[pendingEnd];
            _program.Patch(pendingEnd, _program.CodeLength);
            pendingEnd = previous;
        }

        EmitReturnIfLast(isLast);
    }

    /// <summary>
    /// Compiles an if-then with no else goal, which fails when its condition fails. Inside a
    /// disjunction the else goal is the rest of the chain, which <see cref="CompileDisjunction"/>
    /// lays out after the rung.
    /// </summary>
    private void CompileIfThen(SyntaxTerm condition, SyntaxTerm then, bool soft, bool isLast)
    {
        var slot = AllocateTemporary();
        var conditionSlot = AllocateTemporary();
        var alternative = _program.Emit(OpCode.TryBranch, slot, 0) + 2;
        _program.Emit(OpCode.MarkBarrier, conditionSlot);

        CompileCondition(condition, conditionSlot);

        // A hard commit discards the condition's own alternatives; a soft cut keeps them and only
        // removes the branch to the else goal.
        _program.Emit(soft ? OpCode.SoftCut : OpCode.CutTo, slot);
        CompileSequence(then, isTail: false);
        var end = _program.Emit(OpCode.Jump, 0) + 1;

        _program.Patch(alternative, _program.CodeLength);
        _program.Emit(OpCode.TrustMe);
        _program.Emit(OpCode.Fail);

        _program.Patch(end, _program.CodeLength);
        EmitReturnIfLast(isLast);
    }

    private void CompileNegation(SyntaxTerm goal, bool isLast)
    {
        var slot = AllocateTemporary();
        var goalSlot = AllocateTemporary();
        var alternative = _program.Emit(OpCode.TryBranch, slot, 0) + 2;
        _program.Emit(OpCode.MarkBarrier, goalSlot);

        CompileCondition(goal, goalSlot);

        // The goal succeeded, so '\+ Goal' fails — and backtracking undoes the goal's bindings.
        _program.Emit(OpCode.CutTo, slot);
        _program.Emit(OpCode.Fail);

        _program.Patch(alternative, _program.CodeLength);
        _program.Emit(OpCode.TrustMe);
        EmitReturnIfLast(isLast);
    }

    [InlineArray(16)]
    private struct BranchTerms
    {
        private SyntaxTerm _first;
    }

    /// <summary>
    /// Creates every variable <paramref name="construct"/> mentions for the first time, before the
    /// construct pushes its choice point.
    /// </summary>
    /// <remarks>
    /// A variable created inside a branch lives above that branch's choice point, so backtracking
    /// into a later branch truncates the heap out from under the environment slot still naming it.
    /// Creating it first also makes bindings to it older than the choice point, which is what gets
    /// them trailed and therefore undone.
    /// </remarks>
    private void CreateVariablesBeforeBranching(SyntaxTerm construct)
    {
        BranchTerms buffer = default;
        Span<SyntaxTerm> work = buffer;
        work[0] = construct;
        var count = 1;

        while (count > 0)
        {
            switch (work[--count])
            {
                // An anonymous variable is never read back, so each occurrence can stay branch-local.
                case VariableTerm { IsAnonymous: false } variable when !_slots.ContainsKey(variable.Name):
                {
                    var slot = AllocateTemporary();
                    _slots[variable.Name] = slot;
                    _debugClause?.AddVariable(variable.Name, slot);
                    _program.Emit(OpCode.InitVariable, slot);
                    break;
                }

                case CompoundTerm compound:
                    // Visit arguments right to left to preserve variable slot numbering.
                    for (var i = 0; i < compound.Arity; i++)
                    {
                        var argument = compound.Arguments[i];
                        if (argument is not (CompoundTerm or VariableTerm))
                            continue;

                        if (count == work.Length)
                        {
                            // A wide term can fill several doublings in one pass.
                            var remaining = compound.Arity - i;
                            var larger = new SyntaxTerm[checked(Math.Max(work.Length * 2, count + remaining))];
                            work.CopyTo(larger);
                            work = larger;
                        }

                        work[count++] = argument;
                    }
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>Compiles a goal whose cut is local to it: the condition of if-then-else, or of negation.</summary>
    private void CompileCondition(SyntaxTerm condition, int slot)
    {
        var enclosing = _cutSlot;
        _cutSlot = slot;
        CompileSequence(condition, isTail: false);
        _cutSlot = enclosing;
    }

    private void EmitMetaCall(SyntaxTerm goal, bool isLast)
    {
        switch (goal)
        {
            case VariableTerm variable:
            {
                var isFirst = ResolveSlot(variable, out var slot);
                _program.Emit(isFirst ? OpCode.PutVariable : OpCode.PutValue, slot, 0);
                break;
            }

            case CompoundTerm nested:
                BuildStructure(nested, 0);
                break;

            default:
                _program.Emit(OpCode.PutConstant, ConstantIndexOf(goal), 0);
                break;
        }

        _program.Emit(OpCode.MetaCall);
        _debugClause?.RecordCaller();
        EmitReturnIfLast(isLast);
    }

    private void EmitReturnIfLast(bool isLast)
    {
        if (!isLast)
        {
            return;
        }

        _program.Emit(OpCode.Deallocate);
        _program.Emit(OpCode.Proceed);
    }

    private void EmitArguments(CompoundTerm goal)
    {
        for (var i = 0; i < goal.Arity; i++)
        {
            var argument = goal.Arguments[i];
            switch (argument)
            {
                case VariableTerm variable:
                {
                    var isFirst = ResolveSlot(variable, out var slot);
                    _program.Emit(isFirst ? OpCode.PutVariable : OpCode.PutValue, slot, i);
                    break;
                }

                case CompoundTerm nested:
                    BuildStructure(nested, i);
                    break;

                default:
                    _program.Emit(OpCode.PutConstant, ConstantIndexOf(argument), i);
                    break;
            }
        }
    }

    private void BuildStructure(CompoundTerm term, int argumentIndex)
    {
        if (!CheckArity(term.Arity, term.Span))
            return;

        // Reserve slots outside in, but emit children before their parent. Only a
        // descent needs scratch space. A flat term can be emitted directly.
        var scratch = _structures;
        _structures = null;
        var nextArgument = 0;
        var firstChild = 0;
        while (true)
        {
            if (nextArgument < term.Arity)
            {
                if (term.Arguments[nextArgument++] is not CompoundTerm nested)
                    continue;

                scratch ??= new StructureScratch();
                scratch.ChildSlots.Add(AllocateTemporary());
                if (!CheckArity(nested.Arity, nested.Span))
                    continue;

                scratch.Parents.Push((term, nextArgument, firstChild));
                term = nested;
                nextArgument = 0;
                firstChild = scratch.ChildSlots.Count;
                continue;
            }

            // The root goes to an argument register. A nested term's result
            // slot immediately precedes the slots for its own children.
            if (firstChild == 0)
                _program.Emit(OpCode.PutStructureArgument, FunctorOf(term), argumentIndex);
            else
                _program.Emit(OpCode.PutStructureSlot, FunctorOf(term), scratch!.ChildSlots[firstChild - 1]);

            var child = firstChild;
            for (var i = 0; i < term.Arity; i++)
            {
                switch (term.Arguments[i])
                {
                    case CompoundTerm:
                        _program.Emit(OpCode.UnifyValue, scratch!.ChildSlots[child++]);
                        break;
                    case VariableTerm variable:
                        var isFirst = ResolveSlot(variable, out var slot);
                        _program.Emit(isFirst ? OpCode.UnifyVariable : OpCode.UnifyValue, slot);
                        break;
                    default:
                        _program.Emit(OpCode.UnifyConstant, ConstantIndexOf(term.Arguments[i]));
                        break;
                }
            }

            // Release just this term's children, leaving its siblings intact.
            if (child > firstChild)
                scratch!.ChildSlots.RemoveRange(firstChild, child - firstChild);
            if (scratch is null || !scratch.Parents.TryPop(out var parent))
                break;
            (term, nextArgument, firstChild) = parent;
        }

        // Keep only small, fully drained buffers across calls.
        if (scratch is not null && scratch.Parents.Capacity <= 256 && scratch.ChildSlots.Capacity <= 256)
            _structures = scratch;
    }

    private sealed class StructureScratch
    {
        internal Stack<(CompoundTerm Term, int NextArgument, int FirstChild)> Parents { get; } = new();
        internal List<int> ChildSlots { get; } = [];
    }

    private int FunctorOf(CompoundTerm term) => _program.Symbols.InternFunctor(term.Name, term.Arity);

    private bool HasUserDefinition(int functorId) =>
        (_unitDefinitions?.Contains(functorId) ?? false) || _program.IsUserPredicate(functorId);

    private bool ResolveSlot(VariableTerm variable, out int slot)
    {
        if (variable.IsAnonymous)
        {
            slot = AllocateTemporary();
            return true;
        }

        if (_slots.TryGetValue(variable.Name, out slot))
        {
            return false;
        }

        slot = AllocateTemporary();
        _slots[variable.Name] = slot;
        _debugClause?.AddVariable(variable.Name, slot);
        return true;
    }

    private int AllocateTemporary() => _slotCount++;

    private int ConstantIndexOf(SyntaxTerm term)
    {
        switch (term)
        {
            case AtomTerm atom:
                return _constants.IndexOf(Cell.Atom(_program.Symbols.InternAtom(atom.Name)));

            case IntegerTerm integer when Cell.FitsInteger(integer.Value):
                return _constants.IndexOf(Cell.Integer60(integer.Value));

            case IntegerTerm integer:
                return _constants.IndexOf(Cell.Big(_program.Symbols.InternBig(integer.Value)));

            case BigIntegerTerm big:
                return _constants.IndexOf(Cell.Big(_program.Symbols.InternBig(big.Value)));

            case RationalTerm rational:
            {
                var value = PrologNumber.FromRational(rational.Numerator, rational.Denominator);
                var cell =
                    value.IsRational ? Cell.Rational(_program.Symbols.InternRational(value.Numerator, value.Denominator))
                    : value.IsBig ? Cell.Big(_program.Symbols.InternBig(value.Big))
                    : Cell.Integer60(value.Integer);
                return _constants.IndexOf(cell);
            }

            case FloatTerm number:
                return _constants.IndexOf(Cell.Float(_program.Symbols.InternFloat(number.Value)));

            case StringValueTerm text:
                return _constants.IndexOf(Cell.String(_program.Symbols.InternAtom(text.Value)));

            default:
                Report(CompilerDiagnosticIds.UnsupportedGoal, $"Cannot lower {term.GetType().Name} to a constant.", term.Span);
                return _constants.IndexOf(Cell.Atom(_program.Symbols.InternAtom("[]")));
        }
    }

    private bool CheckArity(int arity, SourceSpan span)
    {
        if (arity < Machine.ArgumentRegisterCount)
        {
            return true;
        }

        Report(
            CompilerDiagnosticIds.ArityTooLarge,
            $"Arity {arity} exceeds the maximum of {Machine.ArgumentRegisterCount - 1}.",
            span
        );
        return false;
    }

    private void Report(string id, string message, SourceSpan span)
    {
        _failed = true;
        _diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, span, _fileName));
    }
}
