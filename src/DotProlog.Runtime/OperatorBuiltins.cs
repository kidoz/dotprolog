namespace DotProlog.Runtime;

/// <summary>
/// <c>op/3</c> and <c>current_op/3</c>, which read and change the table shared by the reader and the
/// term writer.
/// </summary>
/// <remarks>
/// An <c>op/3</c> run as a goal takes effect for text read afterwards — a later <c>consult/1</c>, or
/// a later goal compiled by the host — and immediately for everything written. A declaration meant
/// to affect the file it appears in has to be a directive, because the reader applies those as it
/// reads rather than waiting for the file to be loaded.
/// </remarks>
internal static class OperatorBuiltins
{
    internal static void Register(BuiltinRegistry registry)
    {
        registry.Register("op", 3, Define);
        registry.RegisterNondeterministic("current_op", 3, CurrentFirst, CurrentRetry);
        registry.Register("$op", 4, static machine => Define(machine, Context(machine, 0).Operators, 1));
        registry.RegisterNondeterministic(
            "$current_op",
            4,
            static machine => CurrentFirst(machine, Context(machine, 0).Operators, 1),
            static (machine, state) => Current(machine, Context(machine, 0).Operators, 1, (int)(state >> 32), (int)state)
        );
    }

    /// <summary>
    /// Applies <c>op(Priority, Type, Name)</c>, raising the ISO error for each way the arguments can
    /// be wrong. Name may be one atom or a list of them.
    /// </summary>
    internal static bool Define(Machine machine) => Define(machine, machine.Operators, 0);

    private static bool Define(Machine machine, OperatorTable operators, int offset)
    {
        var priority = machine.Argument(offset);
        var type = machine.Argument(offset + 1);
        var names = machine.Argument(offset + 2);

        if (priority.Tag == CellTag.Reference || type.Tag == CellTag.Reference || names.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (priority.Tag != CellTag.Integer)
        {
            throw PrologErrors.Type(machine, "integer", priority);
        }

        if (priority.Integer is < 0 or > 1200)
        {
            throw PrologErrors.Domain(machine, "operator_priority", priority);
        }

        if (type.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", type);
        }

        var specifier = machine.Symbols.AtomName(type.Index) switch
        {
            "xfx" => OperatorType.Xfx,
            "xfy" => OperatorType.Xfy,
            "yfx" => OperatorType.Yfx,
            "fy" => OperatorType.Fy,
            "fx" => OperatorType.Fx,
            "xf" => OperatorType.Xf,
            "yf" => OperatorType.Yf,
            _ => throw PrologErrors.Domain(machine, "operator_specifier", type),
        };

        // A list of names is one declaration each, which is how the ISO table itself is written.
        List<Cell> targets;
        if (names.Tag == CellTag.Atom)
        {
            targets = [names];
        }
        else if (names.Tag == CellTag.Structure && machine.HeapAt(names.Index).Index == machine.Symbols.ListFunctor)
        {
            targets = TermList.ReadProper(machine, names);
        }
        else
        {
            throw PrologErrors.Type(machine, "list", names);
        }

        var definitions = new List<(Cell Name, string Text)>(targets.Count);
        foreach (var target in targets)
        {
            var name = machine.Dereference(target);

            if (name.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (name.Tag != CellTag.Atom)
            {
                throw PrologErrors.Type(machine, "atom", name);
            }

            var text = machine.Symbols.AtomName(name.Index);
            var conflict = operators.DefinitionConflict((int)priority.Integer, specifier, text);
            if (conflict != OperatorDefinitionConflict.None)
            {
                var operation = conflict == OperatorDefinitionConflict.Create ? "create" : "modify";
                throw PrologErrors.Permission(machine, operation, "operator", name);
            }

            definitions.Add((name, text));
        }

        // Validate the whole list before changing the table so a later invalid name cannot leave
        // earlier names installed.
        foreach ((_, var text) in definitions)
        {
            operators.Define((int)priority.Integer, specifier, text);
        }

        return true;
    }

    /// <summary>
    /// <c>current_op(?Priority, ?Type, ?Name)</c>: every definition in turn, in a fixed order.
    /// </summary>
    /// <remarks>
    /// The retry state names the table version the enumeration started from. Replacing the table in
    /// the meantime, which the end of a consult does, drops that version, and the enumeration then
    /// ends instead of indexing into whatever version took its place.
    /// </remarks>
    /// <param name="machine">The machine.</param>
    private static bool CurrentFirst(Machine machine)
    {
        return CurrentFirst(machine, machine.Operators, 0);
    }

    private static bool CurrentFirst(Machine machine, OperatorTable operators, int offset)
    {
        ValidateCurrentArguments(machine, offset);
        return Current(machine, operators, offset, operators.Version, 0);
    }

    private static bool CurrentRetry(Machine machine, long state) =>
        Current(machine, machine.Operators, 0, (int)(state >> 32), (int)state);

    private static bool Current(Machine machine, OperatorTable operators, int offset, int version, int start)
    {
        if (!operators.TryEntries(version, out var entries))
        {
            return false;
        }

        for (var index = start; index < entries.Length; index++)
        {
            var entry = entries[index];
            var priority = Cell.Integer60(entry.Priority);
            var specifier = Cell.Atom(machine.Symbols.InternAtom(NameOf(entry.Type)));
            var name = Cell.Atom(machine.Symbols.InternAtom(entry.Name));

            if (
                !machine.CanUnify(machine.Argument(offset), priority)
                || !machine.CanUnify(machine.Argument(offset + 1), specifier)
                || !machine.CanUnify(machine.Argument(offset + 2), name)
            )
            {
                continue;
            }

            if (index + 1 < entries.Length)
            {
                machine.PushRetry(((long)version << 32) | (uint)(index + 1));
            }

            return machine.Unify(machine.Argument(offset), priority)
                && machine.Unify(machine.Argument(offset + 1), specifier)
                && machine.Unify(machine.Argument(offset + 2), name);
        }

        return false;
    }

    private static string NameOf(OperatorType type) =>
        type switch
        {
            OperatorType.Xfx => "xfx",
            OperatorType.Xfy => "xfy",
            OperatorType.Yfx => "yfx",
            OperatorType.Fy => "fy",
            OperatorType.Fx => "fx",
            OperatorType.Xf => "xf",
            _ => "yf",
        };

    private static void ValidateCurrentArguments(Machine machine, int offset)
    {
        var priority = machine.Argument(offset);
        if (priority.Tag != CellTag.Reference && (priority.Tag != CellTag.Integer || priority.Integer is < 0 or > 1200))
        {
            throw PrologErrors.Domain(machine, "operator_priority", priority);
        }

        var specifier = machine.Argument(offset + 1);
        if (
            specifier.Tag != CellTag.Reference
            && (specifier.Tag != CellTag.Atom || !IsSpecifier(machine.Symbols.AtomName(specifier.Index)))
        )
        {
            throw PrologErrors.Domain(machine, "operator_specifier", specifier);
        }

        var name = machine.Argument(offset + 2);
        if (name.Tag is not (CellTag.Reference or CellTag.Atom))
        {
            throw PrologErrors.Type(machine, "atom", name);
        }
    }

    private static bool IsSpecifier(string name) => name is "xfx" or "xfy" or "yfx" or "fy" or "fx" or "xf" or "yf";

    private static ModuleDefinition Context(Machine machine, int argument)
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
        return machine.Program.Modules.TryGet(name, out var definition)
            ? definition!
            : throw PrologErrors.Existence(machine, "module", module);
    }
}
