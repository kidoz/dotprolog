namespace DotProlog.Runtime;

/// <summary>
/// The predicates that change the clause database at run time, plus runtime <c>consult/1</c>.
/// </summary>
/// <remarks>
/// Compiling a term or a file needs the compiler, which the runtime does not reference. Both reach it
/// through <see cref="BytecodeProgram.RuntimeCompiler"/>, so the dependency points the right way and
/// nothing here needs reflection or a JIT — the whole path stays valid under NativeAOT.
/// </remarks>
internal static class DatabaseBuiltins
{
    internal static void Register(BuiltinRegistry registry)
    {
        registry.Register("assertz", 1, static machine => Assert(machine, atEnd: true));
        registry.Register("assert", 1, static machine => Assert(machine, atEnd: true));
        registry.Register("asserta", 1, static machine => Assert(machine, atEnd: false));
        // Nondeterministic: on redo, both resume the clause list where they left off. The generation
        // is snapshotted on the first call and carried through every redo, so the whole enumeration
        // sees exactly the clauses that existed when it started — the logical update view.
        registry.RegisterNondeterministic("retract", 1, static machine => Retract(machine, null, 0), RetryRetract);
        registry.RegisterNondeterministic("clause", 2, static machine => Clause(machine, "user", 0), RetryClause);
        registry.RegisterNondeterministic(
            "current_predicate",
            1,
            static machine => ModuleBuiltins.CurrentPredicate(machine, "user", 0, 0),
            static (machine, state) => ModuleBuiltins.CurrentPredicate(machine, "user", 0, state)
        );
        registry.Register("retractall", 1, static machine => RetractAll(machine, "user", machine.Argument(0)));
        registry.Register("$retractall", 2, static machine => RetractAll(machine, Context(machine, 0), machine.Argument(1)));
        registry.Register("$assert", 2, static machine => ContextualAssert(machine, atEnd: true));
        registry.Register("abolish", 1, static machine => Abolish(machine, "user", machine.Argument(0)));
        registry.Register("$assertz", 2, static machine => ContextualAssert(machine, atEnd: true));
        registry.Register("$asserta", 2, static machine => ContextualAssert(machine, atEnd: false));
        registry.RegisterNondeterministic(
            "$retract",
            2,
            static machine => Retract(machine, Context(machine, 0), 1),
            RetryRetract
        );
        registry.RegisterNondeterministic("$clause", 3, static machine => Clause(machine, Context(machine, 0), 1), RetryClause);
        registry.Register("$abolish", 2, static machine => Abolish(machine, Context(machine, 0), machine.Argument(1)));

        registry.Register(
            "consult",
            1,
            static machine =>
            {
                Consult(machine, machine.Argument(0));
                return true;
            }
        );

        registry.Register(
            "ensure_loaded",
            1,
            static machine =>
            {
                EnsureLoaded(machine, machine.Argument(0));
                return true;
            }
        );
    }

    private static bool Assert(Machine machine, bool atEnd) => Assert(machine, atEnd, null, machine.Argument(0));

    private static bool ContextualAssert(Machine machine, bool atEnd) =>
        Assert(machine, atEnd, Context(machine, 0), machine.Argument(1));

    private static bool Assert(Machine machine, bool atEnd, string? context, Cell clause)
    {
        if (clause.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        clause = QualifyClause(machine, context, clause, out var bodyContext, asserting: true);

        // Compiling a qualified head records its definition in the module catalog.
        // Reject protected names before a failed assertion can leave one behind.
        var target = FunctorOf(machine, clause);
        RequireModifiable(machine, target);

        var normalized = NormalizeClause(machine, clause, bodyContext);
        // Keep the callable and inspectable forms in the same context. Facts and
        // grammar rules still need their original shape for the runtime compiler.
        if (bodyContext is not null)
        {
            clause = normalized;
        }

        // Copy before compiling so a cyclic clause is rejected before the compiler walks it.
        var term = new TermBuffer();
        var root = term.Copy(machine, normalized);

        DynamicCodeBlock storage = default;
        try
        {
            var compiler = CompilerOf(machine);
            int functorId;
            var address =
                machine.Program.ReuseDynamicCode && compiler is IReclaimableClauseCompiler ownedCompiler
                    ? ownedCompiler.CompileDynamicClause(machine, clause, out functorId, out storage)
                    : compiler.CompileClause(machine, clause, out functorId);
            // A grammar rule expands to a different predicate.
            if (functorId != target)
            {
                RequireModifiable(machine, functorId);
            }

            var predicate = machine.Program.DeclareDynamic(functorId);

            var entry = new DynamicClause
            {
                CodeAddress = address,
                CodeStorage = storage,
                Term = term,
                TermRoot = root,
                Birth = machine.Program.NextGeneration(),
                IndexKey = ClauseIndexing.ClauseKeyFromHeap(
                    machine,
                    normalized,
                    machine.Symbols.InternFunctor(":-", 2),
                    functorId
                ),
            };

            if (atEnd)
            {
                predicate.Append(entry);
            }
            else
            {
                predicate.Prepend(entry);
            }

            storage = default;
            RecordDynamic(machine, functorId);
            return true;
        }
        finally
        {
            machine.Program.ReleaseDynamicCode(storage);
        }
    }

    private static bool StaticModuleClause(Machine machine, ModulePredicateDefinition predicate, int index)
    {
        var pattern = machine.Argument(0);
        // Multifile bodies can append clauses during consult/1. The saved limit belongs to this call.
        var limit = checked((int)machine.Argument(1).Integer);
        var clauses = predicate.StaticClauses;
        for (; index < limit; index++)
        {
            var clause = clauses[index];
            var candidate = machine.HeapAt(clause.Term.Materialize(machine) + clause.Root);
            if (!machine.CanUnify(pattern, candidate))
            {
                continue;
            }

            if (index + 1 < limit)
            {
                machine.PushRetry(-(index + 2L));
            }

            return machine.Unify(pattern, candidate);
        }

        return false;
    }

    private static ModulePredicateDefinition? StaticModulePredicate(Machine machine, int functorId)
    {
        if (machine.Program.IsDynamic(functorId))
        {
            return null;
        }

        var functor = machine.Symbols.GetFunctor(functorId);
        var compiledName = machine.Symbols.AtomName(functor.NameAtom);
        return
            ModuleProcedureName.TryDecode(compiledName, out var module, out var name)
            && machine.Program.Modules.TryGet(module, out var definition)
            && definition!.InterfacePrepared
            && definition.TryPredicate(new ModulePredicateIndicator(name, functor.Arity), out var predicate)
            && predicate!.Defined
            ? predicate
            : null;
    }

    private static string Context(Machine machine, int argument)
    {
        var module = machine.Argument(argument);
        if (module.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (module.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", module);
        }

        var name = machine.Symbols.AtomName(module.Index);
        if (!machine.Program.Modules.Contains(name))
        {
            throw PrologErrors.Existence(machine, "module", module);
        }

        return name;
    }

    private static Cell QualifyClause(
        Machine machine,
        string? caller,
        Cell source,
        out (string? Caller, string Defining)? bodyContext,
        bool asserting
    )
    {
        var context = caller ?? "user";
        bodyContext = null;
        var clause = Unqualify(machine, source, ref context);
        var rule = machine.Symbols.InternFunctor(":-", 2);
        if (clause.Tag == CellTag.Structure && machine.HeapAt(clause.Index).Index == rule)
        {
            // ISO 13211-2 7.4.1: qualifying just the head selects where to store the
            // rule, whereas qualifying the whole clause also selects its body context.
            var originalHead = machine.Dereference(machine.HeapAt(clause.Index + 1));
            var head = QualifyHead(machine, context, originalHead, "modify", out var definingModule);
            // Keep plain Part 1 goals distinct from an explicit user: qualifier.
            // Part 2 applies if the operation, clause or head specifies a module.
            var qualified =
                caller is not null
                || source != clause
                || (
                    originalHead.Tag == CellTag.Structure
                    && machine.HeapAt(originalHead.Index).Index == machine.Symbols.InternFunctor(":", 2)
                );
            bodyContext = (qualified ? context : null, definingModule);

            var body = machine.HeapAt(clause.Index + 2);
            if (asserting || qualified)
            {
                ValidateClauseBody(machine, machine.Dereference(body));
            }

            return machine.CreateStructure(rule, [head, body]);
        }

        return QualifyHead(machine, context, clause, "modify");
    }

    private static Cell QualifyHead(Machine machine, string context, Cell head, string operation) =>
        QualifyHead(machine, context, head, operation, out _);

    private static Cell QualifyHead(Machine machine, string context, Cell head, string operation, out string definingModule)
    {
        head = Unqualify(machine, head, ref context);
        definingModule = context;
        if (head.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        string name;
        int arity;
        Cell[] arguments;
        if (head.Tag == CellTag.Atom)
        {
            name = machine.Symbols.AtomName(head.Index);
            arity = 0;
            arguments = [];
        }
        else if (head.Tag == CellTag.Structure)
        {
            var functor = machine.Symbols.GetFunctor(machine.HeapAt(head.Index).Index);
            name = machine.Symbols.AtomName(functor.NameAtom);
            arity = functor.Arity;
            arguments = new Cell[arity];
            for (var index = 0; index < arity; index++)
            {
                arguments[index] = machine.HeapAt(head.Index + index + 1);
            }
        }
        else
        {
            throw PrologErrors.Type(machine, "callable", head);
        }

        var indicator = new ModulePredicateIndicator(name, arity);
        if (
            !machine.AllowImplementationGoals
            && machine.Program.LanguageMode == PrologLanguageMode.StrictIso
            && name.StartsWith('$')
        )
        {
            throw PrologErrors.Permission(
                machine,
                operation,
                "implementation_specific_feature",
                PredicateIndicator(machine, indicator)
            );
        }

        if (machine.Program.Modules.Declare(context).IsImplicitImport(indicator))
        {
            throw PrologErrors.Permission(machine, operation, "implicit", PredicateIndicator(machine, indicator));
        }

        var qualifiedName = ModuleProcedureName.IsModuleQualified(name) ? name : ModuleProcedureName.For(context, name);
        if (arity == 0)
        {
            return Cell.Atom(machine.Symbols.InternAtom(qualifiedName));
        }

        return machine.CreateStructure(machine.Symbols.InternFunctor(qualifiedName, arity), arguments);
    }

    internal static Cell Unqualify(Machine machine, Cell value, ref string context)
    {
        value = machine.Dereference(value);
        var colon = machine.Symbols.InternFunctor(":", 2);
        while (value.Tag == CellTag.Structure && machine.HeapAt(value.Index).Index == colon)
        {
            // A term built as m:V where V is the term itself never ends; the host's cancellation stays observed.
            machine.CancellationToken.ThrowIfCancellationRequested();
            var module = machine.Dereference(machine.HeapAt(value.Index + 1));
            if (module.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (module.Tag != CellTag.Atom)
            {
                throw PrologErrors.Type(machine, "atom", module);
            }

            context = machine.Symbols.AtomName(module.Index);
            if (!machine.Program.Modules.Contains(context))
            {
                throw PrologErrors.Existence(machine, "module", module);
            }

            value = machine.Dereference(machine.HeapAt(value.Index + 2));
        }

        return value;
    }

    private static Cell PredicateIndicator(Machine machine, ModulePredicateIndicator indicator) =>
        machine.CreateStructure(
            machine.Symbols.InternFunctor("/", 2),
            [Cell.Atom(machine.Symbols.InternAtom(indicator.Name)), Cell.Integer60(indicator.Arity)]
        );

    private static void RecordDynamic(Machine machine, int functorId)
    {
        var functor = machine.Symbols.GetFunctor(functorId);
        var compiledName = machine.Symbols.AtomName(functor.NameAtom);
        if (!ModuleProcedureName.TryDecode(compiledName, out var module, out var name))
        {
            return;
        }

        var metadata = machine.Program.Modules.Declare(module).Predicate(new ModulePredicateIndicator(name, functor.Arity));
        metadata.Defined = true;
        metadata.Dynamic = true;
    }

    /// <summary>
    /// Retract and clause save the original pattern in argument zero. On redo the saved cursor
    /// and generation still identify the old clauses even if abolish/1 removed the definition.
    /// </summary>
    private static bool Retract(Machine machine, string? context, int argument)
    {
        var clause = QualifyClause(machine, context, machine.Argument(argument), out _, asserting: false);
        var pattern = NormalizeClausePattern(machine, clause);
        var functorId = FunctorOf(machine, pattern);
        RequireModifiable(machine, functorId);
        machine.SetArgument(0, pattern);
        return MatchClause(
            machine,
            pattern,
            machine.Program.FindDynamic(functorId)?.First,
            machine.Program.Generation,
            erase: true
        );
    }

    private static bool RetryRetract(Machine machine, long generation) =>
        MatchClause(machine, machine.Argument(0), machine.BuiltinCursor, (int)generation, erase: true);

    private static bool Clause(Machine machine, string context, int argument)
    {
        var head = QualifyHead(machine, context, machine.Argument(argument), "access");
        var functorId = FunctorOf(machine, head);
        var predicate = StaticModulePredicate(machine, functorId);
        if (predicate is null)
        {
            RequireClauseAccessible(machine, functorId);
        }

        var body = machine.Argument(argument + 1);
        if (body.Tag is not CellTag.Reference and not CellTag.Atom and not CellTag.Structure)
        {
            throw PrologErrors.Type(machine, "callable", body);
        }

        var pattern = machine.CreateStructure(RuleFunctor(machine), [head, body]);
        machine.SetArgument(0, pattern);
        if (predicate is not null)
        {
            machine.SetArgument(1, Cell.Integer60(predicate.StaticClauses.Count));
            return StaticModuleClause(machine, predicate, 0);
        }

        return MatchClause(
            machine,
            pattern,
            machine.Program.FindDynamic(functorId)?.First,
            machine.Program.Generation,
            erase: false
        );
    }

    private static bool RetryClause(Machine machine, long state) =>
        state < 0
            ? StaticModulePredicate(machine, FunctorOf(machine, machine.Argument(0))) is { } predicate
                && StaticModuleClause(machine, predicate, checked((int)(-state - 1)))
            : MatchClause(machine, machine.Argument(0), machine.BuiltinCursor, (int)state, erase: false);

    /// <summary>
    /// Finds the first clause at or after <paramref name="from"/> visible at
    /// <paramref name="generation"/> that unifies with <paramref name="pattern"/>, and offers the
    /// rest on backtracking.
    /// </summary>
    /// <remarks>
    /// The choice point is pushed <em>before</em> the binding unification, not after. A choice point
    /// records the trail as it stands when it is created, so bindings made before it exists are never
    /// undone — the next solution would then be matched against an already-bound pattern and fail.
    /// The match is therefore tried first with <see cref="Machine.CanUnify"/>, which leaves nothing
    /// behind, and only repeated for real once the choice point is in place.
    /// </remarks>
    private static bool MatchClause(Machine machine, Cell pattern, DynamicClause? from, int generation, bool erase)
    {
        for (var clause = from; clause is not null; clause = clause.Next)
        {
            if (!clause.IsVisibleAt(generation))
            {
                continue;
            }

            var candidate = machine.HeapAt(clause.Term.Materialize(machine) + clause.TermRoot);
            if (!machine.CanUnify(pattern, candidate))
            {
                continue;
            }

            if (DynamicPredicate.FirstVisible(clause.Next, generation) is DynamicClause next)
            {
                machine.PushRetry(generation, next);
            }

            machine.Unify(pattern, candidate);

            if (erase && clause.Death == int.MaxValue)
            {
                clause.Death = machine.Program.NextGeneration();
                machine.Program.NoteRetraction();
            }

            return true;
        }

        return false;
    }

    private static bool RetractAll(Machine machine, string context, Cell head)
    {
        if (head.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        head = QualifyHead(machine, context, head, "modify");
        machine.SetArgument(0, head);

        // An unknown procedure is not created by retractall/1.
        var functorId = FunctorOf(machine, head);
        RequireModifiable(machine, functorId);
        var predicate = machine.Program.FindDynamic(functorId);
        if (predicate is null)
        {
            if (!machine.Program.IsDefined(functorId))
            {
                throw PrologErrors.UndefinedProcedure(machine, functorId);
            }

            return true;
        }

        var generation = machine.Program.Generation;

        for (var clause = predicate.First; clause is not null; clause = clause.Next)
        {
            if (!clause.IsVisibleAt(generation))
            {
                continue;
            }

            var candidate = machine.HeapAt(clause.Term.Materialize(machine) + clause.TermRoot);
            var candidateHead = machine.HeapAt(candidate.Index + 1);

            if (machine.CanUnify(head, candidateHead))
            {
                clause.Death = machine.Program.NextGeneration();
                machine.Program.NoteRetraction();
            }
        }

        return true;
    }

    private static bool Abolish(Machine machine, string context, Cell value)
    {
        value = Unqualify(machine, value, ref context);
        var indicator = ReadPredicateIndicator(machine, value);
        if (
            !machine.AllowImplementationGoals
            && machine.Program.LanguageMode == PrologLanguageMode.StrictIso
            && indicator.Name.StartsWith('$')
        )
        {
            throw PrologErrors.Permission(machine, "modify", "implementation_specific_feature", value);
        }

        if (machine.Program.Modules.Declare(context).IsImplicitImport(indicator))
        {
            throw PrologErrors.Permission(machine, "modify", "implicit", value);
        }

        var functorId = machine.Symbols.InternFunctor(ModuleProcedureName.For(context, indicator.Name), indicator.Arity);
        RequireModifiable(machine, functorId);
        machine.Program.AbolishDynamic(functorId);
        return true;
    }

    private static ModulePredicateIndicator ReadPredicateIndicator(Machine machine, Cell indicator)
    {
        if (indicator.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        var slash = machine.Symbols.InternFunctor("/", 2);
        if (indicator.Tag != CellTag.Structure || machine.HeapAt(indicator.Index).Index != slash)
        {
            throw PrologErrors.Type(machine, "predicate_indicator", indicator);
        }

        // For competing errors, keep the same arity-first order on every call path.
        var arity = machine.Dereference(machine.HeapAt(indicator.Index + 2));
        if (arity.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (arity.Tag == CellTag.BigInteger)
        {
            throw machine.Symbols.GetBig(arity.Index).Sign < 0
                ? PrologErrors.Domain(machine, "not_less_than_zero", arity)
                : PrologErrors.Representation(machine, "max_arity");
        }

        if (arity.Tag != CellTag.Integer)
        {
            throw PrologErrors.Type(machine, "integer", arity);
        }

        if (arity.Integer < 0)
        {
            throw PrologErrors.Domain(machine, "not_less_than_zero", arity);
        }

        if (arity.Integer >= Machine.ArgumentRegisterCount)
        {
            throw PrologErrors.Representation(machine, "max_arity");
        }

        var name = machine.Dereference(machine.HeapAt(indicator.Index + 1));
        if (name.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (name.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", name);
        }

        return new ModulePredicateIndicator(machine.Symbols.AtomName(name.Index), (int)arity.Integer);
    }

    private static void Consult(Machine machine, Cell path)
    {
        CompilerOf(machine).ConsultFile(machine, SourcePath(machine, path));
    }

    private static void EnsureLoaded(Machine machine, Cell path) =>
        CompilerOf(machine).EnsureLoadedFile(machine, SourcePath(machine, path));

    private static string SourcePath(Machine machine, Cell path)
    {
        if (path.Tag != CellTag.Atom)
        {
            throw path.Tag == CellTag.Reference ? PrologErrors.Instantiation(machine) : PrologErrors.Type(machine, "atom", path);
        }

        return machine.Symbols.AtomName(path.Index);
    }

    private static IRuntimeCompiler CompilerOf(Machine machine) =>
        machine.Program.RuntimeCompiler
        ?? throw new PrologException("permission_error(modify, database, no_runtime_compiler_installed)");

    private static void ValidateClauseBody(Machine machine, Cell body)
    {
        List<(Cell Goal, Cell Whole)> pending = [(body, body)];
        HashSet<int> visited = [];
        while (pending.Count > 0)
        {
            var index = pending.Count - 1;
            (var goal, var whole) = pending[index];
            pending.RemoveAt(index);
            goal = machine.Dereference(goal);
            if (goal.Tag is CellTag.Reference or CellTag.Atom)
            {
                continue;
            }

            if (goal.Tag != CellTag.Structure)
            {
                throw PrologErrors.Type(machine, "callable", whole);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(goal.Index).Index);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            var binary = functor.Arity == 2 && name is "," or ";" or "->" or "*->";
            var unary = functor.Arity == 1 && name == "\\+";
            var qualified = functor.Arity == 2 && name == ":";
            if ((!binary && !unary && !qualified) || !visited.Add(goal.Index))
            {
                continue;
            }

            if (qualified)
            {
                // A variable module can be supplied when the rule is called. Check
                // the goal without resolving or executing it during the update.
                var module = machine.Dereference(machine.HeapAt(goal.Index + 1));
                if (module.Tag is not (CellTag.Reference or CellTag.Atom))
                {
                    throw PrologErrors.Type(machine, "callable", whole);
                }
                pending.Add((machine.HeapAt(goal.Index + 2), whole));
            }
            else if (binary)
            {
                pending.Add((machine.HeapAt(goal.Index + 2), whole));
                pending.Add((machine.HeapAt(goal.Index + 1), whole));
            }
            else
            {
                var inner = machine.Dereference(machine.HeapAt(goal.Index + 1));
                pending.Add((inner, inner));
            }
        }
    }

    /// <summary>
    /// Rewrites a clause into its ISO database form: facts acquire a <c>true</c> body and variables
    /// used directly as goals become <c>call(Variable)</c>.
    /// </summary>
    internal static Cell NormalizeClause(Machine machine, Cell clause, (string? Caller, string Defining)? bodyContext = null)
    {
        if (clause.Tag != CellTag.Structure || machine.HeapAt(clause.Index).Index != RuleFunctor(machine))
        {
            return machine.CreateStructure(RuleFunctor(machine), [clause, Cell.Atom(machine.Symbols.True)]);
        }

        var head = machine.HeapAt(clause.Index + 1);
        var body = CanonicalizeGoal(machine, machine.HeapAt(clause.Index + 2), bodyContext);
        return machine.CreateStructure(RuleFunctor(machine), [head, body]);
    }

    /// <summary>
    /// Gives a fact pattern its implicit <c>true</c> body while preserving variables in an explicit
    /// rule body so they can match and receive the canonical stored goal.
    /// </summary>
    private static Cell NormalizeClausePattern(Machine machine, Cell clause)
    {
        if (clause.Tag == CellTag.Structure && machine.HeapAt(clause.Index).Index == RuleFunctor(machine))
        {
            return clause;
        }

        return machine.CreateStructure(RuleFunctor(machine), [clause, Cell.Atom(machine.Symbols.True)]);
    }

    private static int RuleFunctor(Machine machine) => machine.Symbols.InternFunctor(":-", 2);

    /// <summary>
    /// Canonicalizes variable goals without CLR recursion. Only arguments that are themselves goal
    /// positions in an ISO control construct are traversed; a variable passed to an ordinary
    /// predicate remains an ordinary argument.
    /// </summary>
    private static Cell CanonicalizeGoal(Machine machine, Cell goal, (string? Caller, string Defining)? modules)
    {
        // ISO 13211-2 6.5.2. Distribute qualification over controls so cut stays
        // transparent. Ordinary calls within their defining module lose the prefix.
        var colon = machine.Symbols.InternFunctor(":", 2);
        Cell? defining = modules is { } scope ? Cell.Atom(machine.Symbols.InternAtom(scope.Defining)) : null;
        Cell? caller = modules?.Caller is { } source ? Cell.Atom(machine.Symbols.InternAtom(source)) : null;

        Cell Leaf(Cell term, Cell? context)
        {
            // A delayed goal carries the module in call/1 even when that module
            // also defines the clause. Its value may only be supplied at execution.
            if (term.Tag == CellTag.Reference)
            {
                var goalArgument = context is { } module ? machine.CreateStructure(colon, [module, term]) : term;
                return machine.CreateStructure(machine.Symbols.InternFunctor("call", 1), [goalArgument]);
            }

            if (
                context is null
                || context == defining
                || (term.Tag == CellTag.Atom && machine.Symbols.AtomName(term.Index) is "true" or "fail" or "!")
                || (
                    term.Tag == CellTag.Structure && machine.HeapAt(term.Index).Index == machine.Symbols.InternFunctor("throw", 1)
                )
            )
            {
                return term;
            }

            return machine.CreateStructure(colon, [context.Value, term]);
        }

        bool IsQualification(Cell term) =>
            modules.HasValue
            && machine.HeapAt(term.Index).Index == colon
            && machine.Dereference(machine.HeapAt(term.Index + 1)).Tag is CellTag.Atom or CellTag.Reference;

        bool IsBranch(Cell term) => term.Tag == CellTag.Structure && (IsQualification(term) || IsControlConstruct(machine, term));

        goal = machine.Dereference(goal);
        if (!IsBranch(goal))
        {
            return Leaf(goal, caller);
        }

        // A shared control term can occur under different qualifiers in the same
        // clause. Memoize by context as well as heap address, and never recurse.
        var rewritten = new Dictionary<(int Index, Cell? Context), Cell>();
        var active = new HashSet<int>();
        List<(Cell Goal, Cell? Context, bool Leaving)> work = [(goal, caller, false)];

        Cell Result(Cell term, Cell? context) =>
            term.Tag == CellTag.Structure && rewritten.TryGetValue((term.Index, context), out var replacement)
                ? replacement
                : Leaf(term, context);

        while (work.Count > 0)
        {
            var (current, context, leaving) = work[^1];
            work.RemoveAt(work.Count - 1);
            var key = (current.Index, Context: context);
            var qualified = IsQualification(current);
            if (qualified)
            {
                context = machine.Dereference(machine.HeapAt(current.Index + 1));
            }

            var functor = machine.HeapAt(current.Index).Index;
            var arity = machine.Symbols.ArityOf(functor);
            if (leaving)
            {
                active.Remove(current.Index);
                if (qualified)
                {
                    rewritten.Add(key, Result(machine.Dereference(machine.HeapAt(current.Index + 2)), context));
                    continue;
                }

                var arguments = new Cell[arity];
                for (var i = 0; i < arity; i++)
                {
                    arguments[i] = Result(machine.Dereference(machine.HeapAt(current.Index + i + 1)), context);
                }

                rewritten.Add(key, machine.CreateStructure(functor, arguments));
                continue;
            }

            // Preserve a back edge for the term copier to reject cyclic source.
            if (rewritten.ContainsKey(key) || !active.Add(current.Index))
            {
                continue;
            }

            work.Add((current, key.Context, true));
            for (var i = arity; i >= (qualified ? 2 : 1); i--)
            {
                var child = machine.Dereference(machine.HeapAt(current.Index + i));
                if (IsBranch(child))
                {
                    work.Add((child, context, false));
                }
            }
        }

        return rewritten[(goal.Index, caller)];
    }

    private static bool IsControlConstruct(Machine machine, Cell goal)
    {
        var functorId = machine.HeapAt(goal.Index).Index;
        var functor = machine.Symbols.GetFunctor(functorId);
        var name = machine.Symbols.AtomName(functor.NameAtom);
        return (functor.Arity == 2 && name is "," or ";" or "->" or "*->") || (functor.Arity == 1 && name == "\\+");
    }

    private static int FunctorOf(Machine machine, Cell clauseOrHead)
    {
        var head = clauseOrHead;
        if (head.Tag == CellTag.Structure && machine.HeapAt(head.Index).Index == RuleFunctor(machine))
        {
            head = machine.Dereference(machine.HeapAt(head.Index + 1));
        }

        return head.Tag switch
        {
            CellTag.Atom => machine.Symbols.InternFunctor(head.Index, 0),
            CellTag.Structure => machine.HeapAt(head.Index).Index,
            CellTag.Reference => throw PrologErrors.Instantiation(machine),
            _ => throw PrologErrors.Type(machine, "callable", head),
        };
    }

    private static bool IsStaticProcedure(Machine machine, int functorId)
    {
        // Qualified calls can reach predefined procedures by their plain names. A procedure
        // defined only in user, however, is absent from an unrelated module.
        if (!machine.Program.IsDefined(functorId) && !machine.Program.IsDynamic(functorId))
        {
            var functor = machine.Symbols.GetFunctor(functorId);
            var compiledName = machine.Symbols.AtomName(functor.NameAtom);
            if (ModuleProcedureName.TryDecode(compiledName, out var module, out var name) && module != "user")
            {
                var plain = machine.Symbols.InternFunctor(name, functor.Arity);
                if (!machine.Program.IsUserPredicate(plain))
                {
                    functorId = plain;
                }
            }
        }

        return IsControlProcedure(machine, functorId)
            || (
                !machine.Program.IsDynamic(functorId)
                && !machine.Program.IsStrictIsoExtension(functorId)
                && (machine.Program.IsDefined(functorId) || machine.Program.Builtins.TryGetId(functorId, out _))
            );
    }

    /// <summary>Rejects inspection of private procedures after checking for retained module clauses.</summary>
    private static void RequireClauseAccessible(Machine machine, int functorId)
    {
        if (IsStaticProcedure(machine, functorId))
        {
            throw PrologErrors.Permission(machine, "access", "private_procedure", functorId);
        }
    }

    /// <summary>Rejects an attempt to change a static or control procedure.</summary>
    private static void RequireModifiable(Machine machine, int functorId)
    {
        if (IsStaticProcedure(machine, functorId))
        {
            throw PrologErrors.Permission(machine, "modify", "static_procedure", functorId);
        }
    }

    private static bool IsControlProcedure(Machine machine, int functorId)
    {
        var functor = machine.Symbols.GetFunctor(functorId);
        var name = machine.Symbols.AtomName(functor.NameAtom);
        return (functor.Arity == 0 && name == "!")
            || (functor.Arity == 1 && name is "call" or "\\+")
            || (functor.Arity == 2 && name is "," or ";" or "->" or "*->");
    }
}
