namespace DotProlog.Runtime;

/// <summary>Converts clause bodies and meta-called controls using ISO 13211-2 6.5.2.</summary>
internal static class GoalConversion
{
    internal static Cell ForClause(Machine machine, Cell goal, (string? Caller, string Defining)? modules)
    {
        Cell? defining = modules is { } scope ? Cell.Atom(machine.Symbols.InternAtom(scope.Defining)) : null;
        Cell? caller = modules?.Caller is { } source ? Cell.Atom(machine.Symbols.InternAtom(source)) : null;
        return ConvertGoal(machine, goal, caller, defining, metaCall: false);
    }

    // Runtime lookups still need their module even when it matches the caller.
    internal static Cell ForMetaCall(Machine machine, Cell goal, Cell? caller) =>
        ConvertGoal(machine, goal, caller, defining: null, metaCall: true);

    /// <summary>
    /// Canonicalizes variable goals without CLR recursion. Only arguments that are themselves goal
    /// positions in an ISO control construct are traversed; a variable passed to an ordinary
    /// predicate remains an ordinary argument.
    /// </summary>
    private static Cell ConvertGoal(Machine machine, Cell goal, Cell? caller, Cell? defining, bool metaCall)
    {
        var distributeQualifications = metaCall || defining.HasValue;
        var colon = machine.Symbols.InternFunctor(":", 2);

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
            distributeQualifications
            && machine.HeapAt(term.Index).Index == colon
            && machine.Dereference(machine.HeapAt(term.Index + 1)).Tag is CellTag.Atom or CellTag.Reference;

        bool IsBranch(Cell term, Cell? context) =>
            term.Tag == CellTag.Structure
            && (
                IsQualification(term)
                || machine.IsControlGoal(term, includeNegation: metaCall, module: context.GetValueOrDefault())
            );

        goal = machine.Dereference(goal);
        if (!IsBranch(goal, caller))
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

            if (rewritten.ContainsKey(key))
            {
                continue;
            }

            // Reusing a completed branch is legal. Revisiting an ancestor would
            // leave a cyclic goal hidden behind a freshly created qualifier.
            if (!active.Add(current.Index))
            {
                throw PrologErrors.Representation(machine, "cyclic_term");
            }

            work.Add((current, key.Context, true));
            for (var i = arity; i >= (qualified ? 2 : 1); i--)
            {
                var child = machine.Dereference(machine.HeapAt(current.Index + i));
                if (IsBranch(child, context))
                {
                    work.Add((child, context, false));
                }
            }
        }

        return rewritten[(goal.Index, caller)];
    }
}
