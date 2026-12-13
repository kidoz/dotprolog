namespace DotProlog.Runtime;

/// <summary>
/// Builds the ISO error terms the engine raises, each of the shape <c>error(Formal, Context)</c>.
/// </summary>
/// <remarks>
/// Every factory returns an exception carrying both a Prolog term, for <c>catch/3</c> to unify
/// against, and a readable message for a host that lets the error escape. The two are built
/// separately so that constructing an error never depends on the operator table: an error raised
/// while the table is being changed still has to describe itself.
/// </remarks>
public static class PrologErrors
{
    /// <summary>A term that should have been instantiated was not.</summary>
    public static PrologException Instantiation(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Build(machine, Cell.Atom(machine.Symbols.InternAtom("instantiation_error")), "instantiation_error");
    }

    /// <summary>A term that was required to be a variable was already instantiated.</summary>
    public static PrologException Uninstantiation(Machine machine, Cell culprit)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var formal = machine.CreateStructure(machine.Symbols.InternFunctor("uninstantiation_error", 1), [culprit]);
        return Build(machine, formal, $"uninstantiation_error({TermWriter.ToDisplayString(machine, culprit, quoted: true)})");
    }

    /// <summary>A term was the wrong type: <c>type_error(Expected, Culprit)</c>.</summary>
    public static PrologException Type(Machine machine, string expected, Cell culprit)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Binary(machine, "type_error", expected, culprit);
    }

    internal static PrologException Callable(Machine machine, Cell culprit)
    {
        culprit = machine.Dereference(culprit);
        if (culprit.Tag == CellTag.Structure)
        {
            var functor = machine.Symbols.GetFunctor(machine.HeapAt(culprit.Index).Index);
            if (
                functor.Arity == 2
                && machine.Symbols.AtomName(functor.NameAtom) == ":"
                && machine.Dereference(machine.HeapAt(culprit.Index + 1)) is { Tag: CellTag.Atom } module
                && machine.Symbols.AtomName(module.Index) == "user"
            )
            {
                culprit = machine.HeapAt(culprit.Index + 2);
            }
        }

        return Type(machine, "callable", SourceGoal(machine, culprit));
    }

    private static Cell SourceGoal(Machine machine, Cell culprit)
    {
        Dictionary<int, Cell> rewritten = [];
        HashSet<int> active = [];
        List<(Cell Goal, bool Leaving)> pending = [(culprit, false)];

        while (pending.Count > 0)
        {
            (var current, var leaving) = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            current = machine.Dereference(current);
            if (current.Tag != CellTag.Structure)
            {
                continue;
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(current.Index).Index);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            var binary = functor.Arity == 2 && name is "," or ";" or "->" or "*->";
            var unary = functor.Arity == 1 && name == "\\+";
            if (!binary && !unary)
            {
                if (TrySourcePredicate(machine, current, functor, name, out var source))
                {
                    rewritten[current.Index] = source;
                }

                continue;
            }

            if (leaving)
            {
                active.Remove(current.Index);
                var arguments = new Cell[functor.Arity];
                var changed = false;
                for (var index = 0; index < arguments.Length; index++)
                {
                    var argument = machine.HeapAt(current.Index + index + 1);
                    arguments[index] = SourceSubgoal(machine, argument, rewritten);
                    changed |= !arguments[index].Equals(argument);
                }

                if (changed)
                {
                    rewritten[current.Index] = machine.CreateStructure(machine.HeapAt(current.Index).Index, arguments);
                }

                continue;
            }

            if (!active.Add(current.Index))
            {
                continue;
            }

            pending.Add((current, true));
            for (var index = functor.Arity; index >= 1; index--)
            {
                pending.Add((machine.HeapAt(current.Index + index), false));
            }
        }

        return SourceSubgoal(machine, culprit, rewritten);
    }

    private static Cell SourceSubgoal(Machine machine, Cell goal, Dictionary<int, Cell> rewritten)
    {
        goal = machine.Dereference(goal);
        if (goal.Tag == CellTag.Atom)
        {
            var name = machine.Symbols.AtomName(goal.Index);
            return ModuleProcedureName.TryDecode(name, out _, out var sourceName) && sourceName != name
                ? Cell.Atom(machine.Symbols.InternAtom(sourceName))
                : goal;
        }

        return goal.Tag == CellTag.Structure && rewritten.TryGetValue(goal.Index, out var source) ? source : goal;
    }

    private static bool TrySourcePredicate(Machine machine, Cell goal, Functor functor, string name, out Cell source)
    {
        var contextual = (name, functor.Arity) switch
        {
            ("$predicate_property", 3) => "predicate_property",
            ("$current_predicate", 2) => "current_predicate",
            ("$op", 4) => "op",
            ("$current_op", 4) => "current_op",
            ("$char_conversion", 3) => "char_conversion",
            ("$current_char_conversion", 3) => "current_char_conversion",
            ("$set_prolog_flag", 3) => "set_prolog_flag",
            ("$current_prolog_flag", 3) => "current_prolog_flag",
            ("$assert", 2) => "assert",
            ("$asserta", 2) => "asserta",
            ("$assertz", 2) => "assertz",
            ("$retract", 2) => "retract",
            ("$retractall", 2) => "retractall",
            ("$clause", 3) => "clause",
            ("$abolish", 2) => "abolish",
            ("$write", 2 or 3) => "write",
            ("$writeq", 2 or 3) => "writeq",
            ("$write_term", 3 or 4) => "write_term",
            ("$read", 2 or 3) => "read",
            ("$read_term", 3 or 4) => "read_term",
            _ => null,
        };
        if (contextual is not null)
        {
            var arguments = new Cell[functor.Arity - 1];
            for (var index = 0; index < arguments.Length; index++)
            {
                arguments[index] = machine.HeapAt(goal.Index + index + 2);
            }

            source = machine.CreateStructure(machine.Symbols.InternFunctor(contextual, arguments.Length), arguments);
            return true;
        }

        if (ModuleProcedureName.TryDecode(name, out _, out var sourceName) && sourceName != name)
        {
            var arguments = new Cell[functor.Arity];
            for (var index = 0; index < arguments.Length; index++)
            {
                arguments[index] = machine.HeapAt(goal.Index + index + 1);
            }

            source = machine.CreateStructure(machine.Symbols.InternFunctor(sourceName, functor.Arity), arguments);
            return true;
        }

        source = goal;
        return false;
    }

    /// <summary>A term was the right type but an unacceptable value: <c>domain_error(Domain, Culprit)</c>.</summary>
    public static PrologException Domain(Machine machine, string domain, Cell culprit)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Binary(machine, "domain_error", domain, culprit);
    }

    /// <summary>An object does not exist: <c>existence_error(ObjectType, Culprit)</c>.</summary>
    public static PrologException Existence(Machine machine, string objectType, Cell culprit)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Binary(machine, "existence_error", objectType, culprit);
    }

    /// <summary>A predicate has no definition: <c>existence_error(procedure, Name/Arity)</c>.</summary>
    public static PrologException UndefinedProcedure(Machine machine, int functorId)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var functor = machine.Symbols.GetFunctor(functorId);
        var compiledName = machine.Symbols.AtomName(functor.NameAtom);
        _ = ModuleProcedureName.TryDecode(compiledName, out var module, out var name);
        var indicator = machine.CreateStructure(
            machine.Symbols.InternFunctor("/", 2),
            [Cell.Atom(machine.Symbols.InternAtom(name)), Cell.Integer60(functor.Arity)]
        );

        if (module != "user")
        {
            indicator = machine.CreateStructure(
                machine.Symbols.InternFunctor(":", 2),
                [Cell.Atom(machine.Symbols.InternAtom(module)), indicator]
            );
        }

        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("existence_error", 2),
            [Cell.Atom(machine.Symbols.InternAtom("procedure")), indicator]
        );

        return Build(
            machine,
            formal,
            $"existence_error(procedure, {TermWriter.ToDisplayString(machine, indicator, quoted: true)})"
        );
    }

    /// <summary>An operation is not allowed: <c>permission_error(Operation, Type, Name/Arity)</c>.</summary>
    public static PrologException Permission(Machine machine, string operation, string type, int functorId)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var functor = machine.Symbols.GetFunctor(functorId);
        var compiledName = machine.Symbols.AtomName(functor.NameAtom);
        _ = ModuleProcedureName.TryDecode(compiledName, out _, out var name);
        var indicator = machine.CreateStructure(
            machine.Symbols.InternFunctor("/", 2),
            [Cell.Atom(machine.Symbols.InternAtom(name)), Cell.Integer60(functor.Arity)]
        );

        return Permission(machine, operation, type, indicator);
    }

    /// <summary>An operation is not allowed: <c>permission_error(Operation, Type, Culprit)</c>.</summary>
    public static PrologException Permission(Machine machine, string operation, string type, Cell culprit)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("permission_error", 3),
            [Cell.Atom(machine.Symbols.InternAtom(operation)), Cell.Atom(machine.Symbols.InternAtom(type)), culprit]
        );

        return Build(
            machine,
            formal,
            $"permission_error({operation}, {type}, {TermWriter.ToDisplayString(machine, culprit, quoted: true)})"
        );
    }

    /// <summary>An arithmetic operation could not produce a value: <c>evaluation_error(What)</c>.</summary>
    public static PrologException Evaluation(Machine machine, string what)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Unary(machine, "evaluation_error", what);
    }

    /// <summary>An implementation limit was reached: <c>representation_error(Flag)</c>.</summary>
    public static PrologException Representation(Machine machine, string flag)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Unary(machine, "representation_error", flag);
    }

    /// <summary>A computation exceeded an implementation resource: <c>resource_error(What)</c>.</summary>
    public static PrologException Resource(Machine machine, string what)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(what);
        return machine.CreateResourceError(what);
    }

    /// <summary>The host I/O system failed while carrying out a Prolog operation.</summary>
    public static PrologException System(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Build(machine, Cell.Atom(machine.Symbols.InternAtom("system_error")), "system_error");
    }

    /// <summary>A term is not evaluable as arithmetic: <c>type_error(evaluable, Name/Arity)</c>.</summary>
    public static PrologException NotEvaluable(Machine machine, string name, int arity)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var indicator = machine.CreateStructure(
            machine.Symbols.InternFunctor("/", 2),
            [Cell.Atom(machine.Symbols.InternAtom(name)), Cell.Integer60(arity)]
        );

        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("type_error", 2),
            [Cell.Atom(machine.Symbols.InternAtom("evaluable")), indicator]
        );

        return Build(machine, formal, $"type_error(evaluable, {name}/{arity})");
    }

    private static PrologException Unary(Machine machine, string kind, string argument)
    {
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor(kind, 1),
            [Cell.Atom(machine.Symbols.InternAtom(argument))]
        );

        return Build(machine, formal, $"{kind}({argument})");
    }

    /// <summary>
    /// The Modern-only <c>occurs_check</c> flag's error action:
    /// <c>error(representation_error(term), occurs_check(Variable, Term))</c>. This is a
    /// DotProlog extension: ISO defines neither this flag nor the representation flag
    /// <c>term</c>. The second argument preserves the rejected unification. The description
    /// leaves the term unrendered because it may already be a rational tree.
    /// </summary>
    public static PrologException OccursCheck(Machine machine, Cell variable, Cell term)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("representation_error", 1),
            [Cell.Atom(machine.Symbols.InternAtom("term"))]
        );
        var context = machine.CreateStructure(machine.Symbols.InternFunctor("occurs_check", 2), [variable, term]);
        var error = machine.CreateStructure(machine.Symbols.InternFunctor("error", 2), [formal, context]);
        return machine.CreateBall(error, "representation_error(term): the binding would create a rational tree");
    }

    /// <summary>
    /// A <c>format/2,3</c> directive was given an argument it cannot print:
    /// <c>format_argument_type(Directive, Culprit)</c>, SWI-Prolog's formal for it.
    /// </summary>
    internal static PrologException FormatArgumentType(Machine machine, char directive, Cell culprit) =>
        Binary(machine, "format_argument_type", directive.ToString(), culprit);

    private static PrologException Binary(Machine machine, string kind, string first, Cell culprit)
    {
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor(kind, 2),
            [Cell.Atom(machine.Symbols.InternAtom(first)), culprit]
        );

        return Build(machine, formal, $"{kind}({first}, {TermWriter.ToDisplayString(machine, culprit, quoted: true)})");
    }

    private static PrologException Build(Machine machine, Cell formal, string description)
    {
        var error = machine.CreateStructure(machine.Symbols.InternFunctor("error", 2), [formal, machine.CreateVariable()]);

        return machine.CreateBall(error, description);
    }
}
