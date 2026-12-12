using System.Runtime.InteropServices;

namespace DotProlog.Runtime;

/// <summary>
/// The native predicates every program gets. Registration is an explicit list rather than a scan of
/// attributes or assemblies, which is what keeps the set intact under trimming and NativeAOT.
/// </summary>
public static class CoreBuiltins
{
    /// <summary>Registers the core builtins into <paramref name="program"/>'s registry.</summary>
    public static void RegisterAll(BytecodeProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var registry = program.Builtins;

        registry.Register("true", 0, static _ => true);
        registry.Register("fail", 0, static _ => false);
        registry.Register("false", 0, static _ => false);

        registry.Register(
            "halt",
            0,
            static machine =>
            {
                machine.RequestHalt(0);
                return false;
            }
        );

        registry.Register(
            "halt",
            1,
            static machine =>
            {
                var code = machine.Argument(0);
                if (code.Tag == CellTag.Reference)
                {
                    throw PrologErrors.Instantiation(machine);
                }

                if (code.Tag != CellTag.Integer)
                {
                    throw PrologErrors.Type(machine, "integer", code);
                }

                machine.RequestHalt((int)code.Integer);
                return false;
            }
        );

        registry.Register("=", 2, static machine => machine.Unify(machine.Argument(0), machine.Argument(1)));

        registry.Register(
            "is",
            2,
            static machine =>
            {
                var value = ArithmeticEvaluator.Evaluate(machine, machine.Argument(1));
                return machine.Unify(machine.Argument(0), ArithmeticEvaluator.ToCell(machine, value));
            }
        );

        registry.Register("=:=", 2, static machine => CompareArguments(machine) == 0);
        registry.Register("=\\=", 2, static machine => CompareArguments(machine) != 0);
        registry.Register("<", 2, static machine => CompareArguments(machine) < 0);
        registry.Register(">", 2, static machine => CompareArguments(machine) > 0);
        registry.Register("=<", 2, static machine => CompareArguments(machine) <= 0);
        registry.Register(">=", 2, static machine => CompareArguments(machine) >= 0);

        TermBuiltins.Register(registry, program.Symbols);

        registry.Register(
            "throw",
            1,
            static machine =>
            {
                var ball = machine.Argument(0);
                throw ball.Tag == CellTag.Reference
                    ? PrologErrors.Instantiation(machine)
                    : machine.CreateBall(ball, TermWriter.ToDisplayString(machine, ball, quoted: true));
            }
        );

        // The three halves of findall/3's failure-driven loop; see the bootstrap library.
        registry.Register(
            "$collect_begin",
            0,
            static machine =>
            {
                machine.BeginCollect();
                return true;
            }
        );

        registry.Register(
            "$collect_add",
            1,
            static machine =>
            {
                machine.AddCollected(machine.Argument(0));
                return true;
            }
        );

        registry.Register("$collect_end", 1, static machine => machine.Unify(machine.Argument(0), machine.EndCollect()));
        registry.Register(
            "$validate_callable",
            1,
            static machine =>
            {
                machine.ValidateCallable(machine.Argument(0));
                return true;
            }
        );
        registry.Register("$validate_partial_list", 1, ValidatePartialList);
        registry.Register("$validate_proper_list", 1, ValidateProperList);
        registry.Register("$validate_terminal_sequence", 1, ValidateTerminalSequence);
        registry.Register("$grammar_soft_cut", 0, static machine => machine.Program.LanguageMode != PrologLanguageMode.StrictIso);
        registry.Register(
            "$grammar_literal_colon",
            0,
            static machine => machine.Program.LanguageMode == PrologLanguageMode.StrictIso
        );

        // Records where a host query's variables live, so each solution can be read back. The engine
        // compiles '$bindings'(v(V1, ..., Vn)) as the first goal of a query it was handed.
        registry.Register(
            "$bindings",
            1,
            static machine =>
            {
                // Only the engine's own query code calls this, with v(V1, ..., Vn). The host later
                // reads the bindings out of that structure, so anything else must not be recorded.
                var holder = machine.Dereference(machine.Argument(0));
                if (
                    holder.Tag != CellTag.Structure
                    || machine.Symbols.AtomName(machine.Symbols.GetFunctor(machine.HeapAt(holder.Index).Index).NameAtom) != "v"
                )
                {
                    throw PrologErrors.Type(machine, "compound", machine.Argument(0));
                }

                machine.QueryBindings = machine.Argument(0);
                return true;
            }
        );

        registry.RegisterNondeterministic("repeat", 0, static machine => Repeat(machine, 0), Repeat);

        // between/3 is the simplest nondeterministic native predicate, and the clearest example of one.
        registry.RegisterNondeterministic("between", 3, static machine => Between(machine, long.MinValue), Between);

        registry.Register("succ", 2, Succ);
        registry.Register("plus", 3, Plus);

        // The one piece call/2..8 needs from the runtime: everything else about them is Prolog.
        registry.Register("$add_args", 3, AddArguments);

        // The one piece setup_call_cleanup/3 needs: whether a meta-call left alternatives behind.
        registry.Register(
            "$choice_points",
            1,
            static machine => machine.Unify(machine.Argument(0), Cell.Integer60(machine.ChoicePointDepth))
        );

        // Resolves Module:Goal to the predicate a module system compiled it to.
        registry.Register("$qualify", 3, Qualify);
        registry.Register("$call_resolved", 1, static machine => machine.MetaCallResolved());

        TextBuiltins.Register(registry);
        StringBuiltins.Register(registry);
        OperatorBuiltins.Register(registry);
        StreamBuiltins.Register(registry);
        SortBuiltins.Register(registry);
        FormatBuiltins.Register(registry);
        DatabaseBuiltins.Register(registry);
        ModuleBuiltins.Register(registry);
        PrologFlagBuiltins.Register(registry);
        CharacterConversionBuiltins.Register(registry);
        GlobalVariableBuiltins.Register(registry);
        ControlPredicates.Install(program);
    }

    /// <summary>
    /// <c>succ(?Int, ?Successor)</c> over the natural numbers, in either direction, with the Prolog
    /// prologue's errors in its order: both unbound, then either one not an integer, then either one
    /// negative.
    /// </summary>
    private static bool Succ(Machine machine)
    {
        var value = machine.Argument(0);
        var successor = machine.Argument(1);

        if (value.Tag == CellTag.Reference && successor.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        RequireNaturalOrVariable(machine, value, checkSign: false);
        RequireNaturalOrVariable(machine, successor, checkSign: false);
        RequireNaturalOrVariable(machine, value, checkSign: true);
        RequireNaturalOrVariable(machine, successor, checkSign: true);

        if (successor.Tag != CellTag.Reference)
        {
            // succ(X, 0) has no solution, because 0 is not the successor of a natural number.
            var given = IntegerValue(machine, successor);
            return given.Sign > 0 && machine.Unify(value, IntegerCell(machine, given - 1));
        }

        return machine.Unify(successor, IntegerCell(machine, IntegerValue(machine, value) + 1));
    }

    private static void RequireNaturalOrVariable(Machine machine, Cell cell, bool checkSign)
    {
        if (cell.Tag == CellTag.Reference)
        {
            return;
        }

        if (cell.Tag is not (CellTag.Integer or CellTag.BigInteger))
        {
            throw PrologErrors.Type(machine, "integer", cell);
        }

        if (checkSign && IntegerValue(machine, cell).Sign < 0)
        {
            throw PrologErrors.Domain(machine, "not_less_than_zero", cell);
        }
    }

    /// <summary><c>plus(?A, ?B, ?Sum)</c>: any one of the three may be the unbound one.</summary>
    private static bool Plus(Machine machine)
    {
        var first = machine.Argument(0);
        var second = machine.Argument(1);
        var sum = machine.Argument(2);

        var firstIsInteger = first.Tag is CellTag.Integer or CellTag.BigInteger;
        var secondIsInteger = second.Tag is CellTag.Integer or CellTag.BigInteger;

        if (firstIsInteger && secondIsInteger)
        {
            return machine.Unify(sum, IntegerCell(machine, IntegerValue(machine, first) + IntegerValue(machine, second)));
        }

        if (sum.Tag is not (CellTag.Integer or CellTag.BigInteger))
        {
            throw sum.Tag == CellTag.Reference ? PrologErrors.Instantiation(machine) : PrologErrors.Type(machine, "integer", sum);
        }

        if (firstIsInteger)
        {
            return machine.Unify(second, IntegerCell(machine, IntegerValue(machine, sum) - IntegerValue(machine, first)));
        }

        return secondIsInteger
            ? machine.Unify(first, IntegerCell(machine, IntegerValue(machine, sum) - IntegerValue(machine, second)))
            : throw PrologErrors.Instantiation(machine);
    }

    /// <summary>The full-width value of an integer cell of either representation.</summary>
    private static System.Numerics.BigInteger IntegerValue(Machine machine, Cell cell) =>
        cell.Tag == CellTag.BigInteger ? machine.Symbols.GetBig(cell.Index) : cell.Integer;

    /// <summary>The canonical cell for an integer value: a fixnum when it fits, interned big otherwise.</summary>
    private static Cell IntegerCell(Machine machine, System.Numerics.BigInteger value) =>
        value >= Cell.MinInteger && value <= Cell.MaxInteger
            ? Cell.Integer60((long)value)
            : Cell.Big(machine.Symbols.InternBig(value));

    /// <summary>Accepts a proper or partial list and reports every other tail as an ISO list type error.</summary>
    private static bool ValidatePartialList(Machine machine)
    {
        var list = machine.Argument(0);
        List<Cell> elements = [];
        var tail = TermList.Read(machine, list, elements);

        return TermList.IsEmpty(machine, tail) || tail.Tag == CellTag.Reference
            ? true
            : throw PrologErrors.Type(machine, "list", list);
    }

    /// <summary>Accepts a proper list and preserves the required partial-list error distinction.</summary>
    private static bool ValidateProperList(Machine machine)
    {
        _ = TermList.ReadProper(machine, machine.Argument(0));
        return true;
    }

    /// <summary>
    /// Accepts a proper or partial terminal sequence and reports an ISO list type error for any other tail.
    /// </summary>
    private static bool ValidateTerminalSequence(Machine machine)
    {
        var sequence = machine.Argument(0);
        return
            TermList.TrySkip(machine, sequence, out _, out var tail)
            && (TermList.IsEmpty(machine, tail) || tail.Tag == CellTag.Reference)
            ? true
            : throw PrologErrors.Type(machine, "list", sequence);
    }

    /// <summary>
    /// <c>'$qualify'(+Module, +Goal, -Resolved)</c>: the predicate a goal names inside a module.
    /// </summary>
    /// <remarks>
    /// A module's predicates use encoded compiled keys distinct from source atom text.
    /// Resolution follows local definitions, imports, and reexports. Predefined procedures keep their plain names, is
    /// and compatibility modules can fall back to a plain user procedure when no module procedure is visible.
    /// </remarks>
    private static bool Qualify(Machine machine)
    {
        var module = machine.Argument(0);
        var goal = machine.Argument(1);
        var qualifiedSource = machine.CreateStructure(machine.Symbols.InternFunctor(":", 2), [module, goal]);

        if (module.Tag == CellTag.Reference || goal.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (module.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", module);
        }

        // A nested qualification names the innermost module, as M1:M2:G means M2:G.
        var colon = machine.Symbols.InternFunctor(":", 2);
        while (goal.Tag == CellTag.Structure && machine.HeapAt(goal.Index).Index == colon)
        {
            // A goal built as m:G where G is the goal itself never ends. Cancellation is the host's
            // way out, so it is observed here as it is between instructions.
            machine.CancellationToken.ThrowIfCancellationRequested();
            module = machine.Dereference(machine.HeapAt(goal.Index + 1));
            goal = machine.Dereference(machine.HeapAt(goal.Index + 2));

            if (module.Tag != CellTag.Atom)
            {
                throw module.Tag == CellTag.Reference
                    ? PrologErrors.Instantiation(machine)
                    : PrologErrors.Type(machine, "atom", module);
            }
        }

        var prefix = machine.Symbols.AtomName(module.Index);
        if (!machine.Program.Modules.Contains(prefix))
        {
            throw PrologErrors.Existence(machine, "module", module);
        }

        RejectReservedGoal(machine, goal);
        machine.ValidateCallable(goal, qualifiedSource);

        if (goal.Tag == CellTag.Atom)
        {
            var atomGoalName = machine.Symbols.AtomName(goal.Index);
            if (ModuleProcedureName.IsModuleQualified(atomGoalName))
            {
                return machine.Unify(machine.Argument(2), goal);
            }

            if (atomGoalName is "!" or "true" or "fail" or "false")
            {
                return machine.Unify(machine.Argument(2), goal);
            }

            var atomIndicator = new ModulePredicateIndicator(atomGoalName, 0);
            var atomDefiningModule = DefiningModule(machine, prefix, atomIndicator);
            var qualified = machine.Symbols.InternFunctor(QualifiedName(atomDefiningModule, atomGoalName), 0);
            var plain = machine.Symbols.InternFunctor(atomGoalName, 0);
            var isoContext = machine.Program.Modules.TryGet(prefix, out var atomDefinition) && atomDefinition!.InterfacePrepared;
            return machine.Unify(
                machine.Argument(2),
                atomDefiningModule != prefix
                || machine.Program.IsDefined(qualified)
                || machine.Program.IsDynamic(qualified)
                || machine.Program.Builtins.TryGetId(qualified, out _)
                || (isoContext && !IsPredefined(machine, plain))
                    ? Cell.Atom(machine.Symbols.GetFunctor(qualified).NameAtom)
                    : goal
            );
        }

        if (goal.Tag != CellTag.Structure)
        {
            throw PrologErrors.Type(machine, "callable", goal);
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(goal.Index).Index);
        var goalName = machine.Symbols.AtomName(functor.NameAtom);
        if (ModuleProcedureName.IsModuleQualified(goalName))
        {
            return machine.Unify(machine.Argument(2), goal);
        }

        if (goalName is "," or ";" or "->" or "*->" && functor.Arity == 2)
        {
            var left = machine.Dereference(machine.HeapAt(goal.Index + 1));
            // Keep the conditional visible to the disjunction. M:(If -> Then) ; M:Else
            // would leave Else as an alternative even after If succeeds.
            var conditional =
                goalName == ";"
                && left.Tag == CellTag.Structure
                && (
                    machine.HeapAt(left.Index).Index == machine.Symbols.InternFunctor("->", 2)
                    || machine.HeapAt(left.Index).Index == machine.Symbols.InternFunctor("*->", 2)
                );
            var first = conditional
                ? machine.CreateStructure(
                    machine.HeapAt(left.Index).Index,
                    [
                        WithCallingContext(machine, module, machine.HeapAt(left.Index + 1), colon),
                        WithCallingContext(machine, module, machine.HeapAt(left.Index + 2), colon),
                    ]
                )
                : WithCallingContext(machine, module, left, colon);
            return machine.Unify(
                machine.Argument(2),
                machine.CreateStructure(
                    machine.HeapAt(goal.Index).Index,
                    [first, WithCallingContext(machine, module, machine.HeapAt(goal.Index + 2), colon)]
                )
            );
        }

        if (goalName == "\\+" && functor.Arity == 1)
        {
            return machine.Unify(
                machine.Argument(2),
                machine.CreateStructure(
                    machine.Symbols.InternFunctor("\\+", 1),
                    [WithCallingContext(machine, module, machine.HeapAt(goal.Index + 1), colon)]
                )
            );
        }

        if (goalName == "^" && functor.Arity == 2)
        {
            return machine.Unify(
                machine.Argument(2),
                machine.CreateStructure(
                    machine.Symbols.InternFunctor("^", 2),
                    [machine.HeapAt(goal.Index + 1), WithCallingContext(machine, module, machine.HeapAt(goal.Index + 2), colon)]
                )
            );
        }

        var contextual = (goalName, functor.Arity) switch
        {
            ("predicate_property", 2) => "$predicate_property",
            ("current_predicate", 1) => "$current_predicate",
            ("phrase", 2 or 3) => "$phrase",
            ("op", 3) => "$op",
            ("current_op", 3) => "$current_op",
            ("char_conversion", 2) => "$char_conversion",
            ("current_char_conversion", 2) => "$current_char_conversion",
            ("set_prolog_flag", 2) => "$set_prolog_flag",
            ("current_prolog_flag", 2) => "$current_prolog_flag",
            ("asserta", 1) => "$asserta",
            ("assertz", 1) => "$assertz",
            ("retract", 1) => "$retract",
            ("clause", 2) => "$clause",
            ("abolish", 1) => "$abolish",
            ("write", 1 or 2) => "$write",
            ("writeq", 1 or 2) => "$writeq",
            ("write_term", 2 or 3) => "$write_term",
            ("read", 1 or 2) => "$read",
            ("read_term", 2 or 3) => "$read_term",
            _ => null,
        };
        if (contextual is not null)
        {
            var contextualArguments = new Cell[functor.Arity + 1];
            contextualArguments[0] = module;
            for (var index = 0; index < functor.Arity; index++)
            {
                contextualArguments[index + 1] = machine.HeapAt(goal.Index + 1 + index);
            }

            var contextualGoal = machine.CreateStructure(
                machine.Symbols.InternFunctor(contextual, contextualArguments.Length),
                contextualArguments
            );
            return machine.Unify(machine.Argument(2), contextualGoal);
        }

        var arguments = new Cell[functor.Arity];
        for (var i = 0; i < functor.Arity; i++)
        {
            arguments[i] = machine.HeapAt(goal.Index + 1 + i);
        }

        foreach (var position in MetaArgumentPositions(goalName, functor.Arity))
        {
            if (!IsQualified(machine, arguments[position], colon))
            {
                arguments[position] = WithCallingContext(machine, module, arguments[position], colon);
            }
        }

        var indicator = new ModulePredicateIndicator(goalName, functor.Arity);
        var definingModule = DefiningModule(machine, prefix, indicator);
        if (
            machine.Program.Modules.TryGet(definingModule, out var definition)
            && definition!.TryPredicate(indicator, out var metadata)
            && metadata!.MetapredicateTemplate is string template
        )
        {
            for (var index = 0; index < arguments.Length && index < template.Length; index++)
            {
                if (template[index] == ':' && !IsQualified(machine, arguments[index], colon))
                {
                    arguments[index] = machine.CreateStructure(colon, [module, arguments[index]]);
                }
            }
        }

        var target = machine.Symbols.InternFunctor(QualifiedName(definingModule, goalName), functor.Arity);
        var plainTarget = machine.Symbols.InternFunctor(goalName, functor.Arity);
        var strictModuleContext = machine.Program.Modules.TryGet(prefix, out var targetModule) && targetModule!.InterfacePrepared;
        if (
            definingModule == prefix
            && !machine.Program.IsDefined(target)
            && !machine.Program.IsDynamic(target)
            && !machine.Program.Builtins.TryGetId(target, out _)
            && (!strictModuleContext || IsPredefined(machine, plainTarget))
        )
        {
            target = plainTarget;
        }

        return machine.Unify(machine.Argument(2), machine.CreateStructure(target, arguments));
    }

    private static void RejectReservedGoal(Machine machine, Cell goal)
    {
        if (machine.Program.LanguageMode != PrologLanguageMode.StrictIso)
        {
            return;
        }

        List<Cell> pending = [goal];
        while (pending.Count > 0)
        {
            var current = machine.Dereference(pending[^1]);
            pending.RemoveAt(pending.Count - 1);
            if (current.Tag is not (CellTag.Atom or CellTag.Structure))
            {
                continue;
            }

            var functorId =
                current.Tag == CellTag.Atom
                    ? machine.Symbols.InternFunctor(current.Index, 0)
                    : machine.HeapAt(current.Index).Index;
            var functor = machine.Symbols.GetFunctor(functorId);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            if (name.StartsWith('$'))
            {
                throw PrologErrors.Permission(machine, "access", "implementation_specific_feature", functorId);
            }

            if (current.Tag != CellTag.Structure)
            {
                continue;
            }

            if (functor.Arity == 2 && name is "," or ";" or "->" or "*->")
            {
                pending.Add(machine.HeapAt(current.Index + 2));
                pending.Add(machine.HeapAt(current.Index + 1));
            }
            else if (functor.Arity == 1 && name == "\\+")
            {
                pending.Add(machine.HeapAt(current.Index + 1));
            }
            else if (functor.Arity == 2 && name == "^")
            {
                pending.Add(machine.HeapAt(current.Index + 2));
            }
        }
    }

    private static string DefiningModule(Machine machine, string context, ModulePredicateIndicator indicator)
    {
        var current = context;
        HashSet<string> visited = [];
        while (visited.Add(current))
        {
            var functor = machine.Symbols.InternFunctor(QualifiedName(current, indicator.Name), indicator.Arity);
            if (machine.Program.IsDefined(functor) || machine.Program.IsDynamic(functor))
            {
                return current;
            }

            if (
                !machine.Program.Modules.TryGet(current, out var definition)
                || !definition!.Imports.TryGetValue(indicator, out var importedFrom)
            )
            {
                break;
            }

            current = importedFrom;
        }

        return context;
    }

    private static string QualifiedName(string module, string name) => ModuleProcedureName.For(module, name);

    private static bool IsPredefined(Machine machine, int functor) =>
        ((machine.Program.IsDefined(functor) || machine.Program.IsDynamic(functor)) && !machine.Program.IsUserPredicate(functor))
        || machine.Program.Builtins.TryGetId(functor, out _)
        || IsImplicitControlProcedure(machine, functor);

    private static bool IsImplicitControlProcedure(Machine machine, int functor)
    {
        var value = machine.Symbols.GetFunctor(functor);
        var name = machine.Symbols.AtomName(value.NameAtom);
        return (value.Arity == 1 && name is "call" or "\\+") || (value.Arity == 2 && name is "," or ";" or "->" or "*->");
    }

    private static Cell WithCallingContext(Machine machine, Cell module, Cell goal, int colonFunctor) =>
        IsQualified(machine, goal, colonFunctor) ? goal : machine.CreateStructure(colonFunctor, [module, goal]);

    private static ReadOnlySpan<int> MetaArgumentPositions(string name, int arity) =>
        (name, arity) switch
        {
            ("findall", 3 or 4) or ("bagof", 3) or ("setof", 3) or ("aggregate_all", 3) or ("aggregate", 3) => [1],
            ("aggregate_all", 4) or ("aggregate", 4) => [2],
            ("forall", 2) => [0, 1],
            ("once", 1) or ("ignore", 1) or ("not", 1) => [0],
            ("setup_call_cleanup", 3) => [0, 1, 2],
            ("call_cleanup", 2) => [0, 1],
            ("catch", 3) => [0, 2],
            ("with_output_to", 2) => [1],
            ("initialization", 2) or ("call_nth", 2) or ("countall", 2) => [0],
            ("freeze", 2) => [1],
            ("call", >= 1 and <= 8) => [0],
            ("maplist", >= 2 and <= 8) or ("foldl", >= 4 and <= 6) or ("map_assoc", 2 or 3) or ("include", 3) or ("exclude", 3) =>
                [0],
            ("partition", 4) or ("predsort", 3) => [0],
            _ => [],
        };

    private static bool IsQualified(Machine machine, Cell term, int colonFunctor)
    {
        term = machine.Dereference(term);
        return term.Tag == CellTag.Structure && machine.HeapAt(term.Index).Index == colonFunctor;
    }

    /// <summary>
    /// <c>'$add_args'(+Goal, +Extra, -Expanded)</c>: appends arguments to a goal, which is the whole
    /// of what <c>call/2</c> and its higher arities do before meta-calling the result.
    /// </summary>
    private static bool AddArguments(Machine machine)
    {
        var goal = machine.Argument(0);

        if (goal.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        var extra = TermList.ReadProper(machine, machine.Argument(1));

        // A qualified closure keeps its qualification: M:foo with an extra argument is M:foo(X), so
        // that the resolution happens once, when the goal is finally called.
        var colon = machine.Symbols.InternFunctor(":", 2);
        if (goal.Tag == CellTag.Structure && machine.HeapAt(goal.Index).Index == colon && extra.Count > 0)
        {
            var module = machine.HeapAt(goal.Index + 1);
            var inner = machine.Dereference(machine.HeapAt(goal.Index + 2));
            var expanded = machine.CreateVariable();

            return Extend(machine, inner, extra, expanded)
                && machine.Unify(machine.Argument(2), machine.CreateStructure(colon, [module, expanded]));
        }

        return Extend(machine, goal, extra, machine.Argument(2));
    }

    /// <summary>Appends <paramref name="extra"/> to <paramref name="goal"/> and unifies with <paramref name="target"/>.</summary>
    private static bool Extend(Machine machine, Cell goal, List<Cell> extra, Cell target)
    {
        if (extra.Count == 0)
        {
            return machine.Unify(target, goal);
        }

        if (goal.Tag == CellTag.Atom)
        {
            if (extra.Count >= Machine.ArgumentRegisterCount)
            {
                throw PrologErrors.Representation(machine, "max_arity");
            }
            var atomFunctor = machine.Symbols.InternFunctor(goal.Index, extra.Count);
            return machine.Unify(target, machine.CreateStructure(atomFunctor, CollectionsMarshal.AsSpan(extra)));
        }

        if (goal.Tag != CellTag.Structure)
        {
            throw PrologErrors.Type(machine, "callable", goal);
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(goal.Index).Index);
        var arity = functor.Arity + extra.Count;

        if (arity >= Machine.ArgumentRegisterCount)
        {
            throw PrologErrors.Representation(machine, "max_arity");
        }

        var arguments = new Cell[arity];
        for (var i = 0; i < functor.Arity; i++)
        {
            arguments[i] = machine.HeapAt(goal.Index + 1 + i);
        }

        extra.CopyTo(arguments, functor.Arity);

        return machine.Unify(target, machine.CreateStructure(machine.Symbols.InternFunctor(functor.NameAtom, arity), arguments));
    }

    /// <summary><c>repeat/0</c>: succeeds now and on every subsequent retry.</summary>
    private static bool Repeat(Machine machine, long state)
    {
        machine.PushRetry(state);
        return true;
    }

    /// <summary>
    /// <c>between(Low, High, X)</c>: unifies X with each integer from Low to High in turn.
    /// </summary>
    /// <param name="machine">The machine.</param>
    /// <param name="next">
    /// The value to try, or <see cref="long.MinValue"/> on the first call, which means "start at Low".
    /// </param>
    private static bool Between(Machine machine, long next)
    {
        var low = machine.Argument(0);
        var high = machine.Argument(1);

        if (low.Tag == CellTag.Reference || high.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (low.Tag is not (CellTag.Integer or CellTag.BigInteger))
        {
            throw PrologErrors.Type(machine, "integer", low);
        }

        // SWI compatibility: the atoms inf and infinite leave the range open above.
        var unbounded = high.Tag == CellTag.Atom && machine.Symbols.AtomName(high.Index) is "inf" or "infinite";
        if (high.Tag is not (CellTag.Integer or CellTag.BigInteger) && !unbounded)
        {
            throw PrologErrors.Type(machine, "integer", high);
        }

        var floor = IntegerValue(machine, low);
        System.Numerics.BigInteger? ceiling = unbounded ? null : IntegerValue(machine, high);
        var target = machine.Argument(2);

        // With X already bound, between/3 is a range check with no solutions to enumerate.
        if (target.Tag is CellTag.Integer or CellTag.BigInteger)
        {
            var bound = IntegerValue(machine, target);
            return bound >= floor && (ceiling is null || bound <= ceiling.Value);
        }

        // The retry state is the offset from Low; a running enumeration cannot exhaust a long.
        var offset = next == long.MinValue ? 0 : next;
        var value = floor + offset;

        if (ceiling is not null && value > ceiling.Value)
        {
            return false;
        }

        if (ceiling is null || value < ceiling.Value)
        {
            machine.PushRetry(offset + 1);
        }

        return machine.Unify(target, IntegerCell(machine, value));
    }

    private static int CompareArguments(Machine machine) =>
        ArithmeticEvaluator.Compare(
            ArithmeticEvaluator.Evaluate(machine, machine.Argument(0)),
            ArithmeticEvaluator.Evaluate(machine, machine.Argument(1))
        );
}
