namespace DotProlog.Runtime;

/// <summary>
/// Calls Prolog predicates with .NET values and reads the results back.
/// </summary>
/// <remarks>
/// <para>
/// This is the surface a generated facade sits on. It deliberately says nothing about determinism:
/// the caller picks <see cref="Prove(PrologPredicate, PrologInput[])"/>, <see cref="CallOnce(PrologPredicate, PrologInput[])"/>, or <see cref="CallAll(PrologPredicate, CancellationToken, PrologInput[])"/> according to
/// the contract, and the facade's signature follows from that choice.
/// </para>
/// <para>
/// A host wraps one machine, so it runs one call at a time and is not thread-safe.
/// </para>
/// </remarks>
public sealed class PrologHost
{
    private readonly Machine _machine;

    /// <summary>Creates a host over <paramref name="machine"/>.</summary>
    public PrologHost(Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        _machine = machine;
    }

    /// <summary>The machine this host calls into.</summary>
    public Machine Machine => _machine;

    /// <summary>Resolves <c>name/arity</c> once, so that repeated calls cost no lookup.</summary>
    /// <exception cref="PrologException">
    /// No such predicate is defined and the <c>unknown</c> flag is <c>error</c>.
    /// </exception>
    public PrologPredicate Bind(string name, int arity)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(arity);
        if (arity >= Machine.ArgumentRegisterCount)
            throw PrologErrors.Representation(_machine, "max_arity");

        var functorId = _machine.Symbols.InternFunctor(ModuleProcedureName.For("user", name), arity);
        functorId = ResolveExportedHostPredicate(functorId, name, arity);
        if (
            (!_machine.Program.IsDefined(functorId) || _machine.Program.IsStrictIsoExtension(functorId))
            && _machine.Program.UnknownAction(functorId) == UnknownProcedureAction.Error
        )
        {
            throw PrologErrors.UndefinedProcedure(_machine, functorId);
        }

        var canonicalName = _machine.Symbols.AtomName(_machine.Symbols.GetFunctor(functorId).NameAtom);
        return new PrologPredicate(functorId, canonicalName, arity) { Owner = _machine };
    }

    private int ResolveExportedHostPredicate(int functorId, string name, int arity)
    {
        var indicator = new ModulePredicateIndicator(name, arity);
        var modules = _machine.Program.Modules;
        if (modules.User.IsImplicitImport(indicator))
        {
            var owner = modules.FollowImports("user", indicator, out _);
            return _machine.Symbols.InternFunctor(ModuleProcedureName.For(owner, name), arity);
        }

        if (_machine.Program.LanguageMode != PrologLanguageMode.StrictIso || _machine.Program.IsUserPredicate(functorId))
        {
            return functorId;
        }

        var resolved = -1;
        foreach (var module in _machine.Program.Modules.Definitions)
        {
            if (
                module.Name == "user"
                || !module.TryPredicate(indicator, out var predicate)
                || predicate is null
                || !predicate.Defined
                || !predicate.Exported
            )
            {
                continue;
            }

            var qualified = _machine.Symbols.InternFunctor(ModuleProcedureName.For(module.Name, name), arity);
            if (!_machine.Program.IsUserPredicate(qualified))
            {
                continue;
            }

            if (resolved >= 0 && resolved != qualified)
            {
                return functorId;
            }

            resolved = qualified;
        }

        return resolved >= 0 ? resolved : functorId;
    }

    /// <summary>Proves the predicate once and reports whether it succeeded, ignoring any outputs.</summary>
    public bool Prove(PrologPredicate predicate, params PrologInput[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return Prove(predicate, arguments.AsSpan());
    }

    /// <summary>Proves a predicate using span inputs without allocating argument arrays.</summary>
    public bool Prove(PrologPredicate predicate, params ReadOnlySpan<PrologInput> arguments)
    {
        ValidateArguments(predicate, arguments.Length);
        Span<Cell> cells = stackalloc Cell[arguments.Length];
        _machine.AcquireHostCall();
        try
        {
            return Start(predicate, arguments, cells) == RunResult.Success;
        }
        finally
        {
            _machine.ReleaseHostCall();
        }
    }

    /// <summary>
    /// Calls the predicate and returns the values its output arguments took, or
    /// <see langword="null"/> if it failed. Later solutions are discarded.
    /// </summary>
    public PrologValue[]? CallOnce(PrologPredicate predicate, params PrologInput[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return CallOnce(predicate, arguments.AsSpan());
    }

    /// <summary>Calls once with span inputs, allocating only the detached output values.</summary>
    public PrologValue[]? CallOnce(PrologPredicate predicate, params ReadOnlySpan<PrologInput> arguments)
    {
        ValidateArguments(predicate, arguments.Length);
        Span<Cell> cells = stackalloc Cell[arguments.Length];
        _machine.AcquireHostCall();
        try
        {
            var result = Start(predicate, arguments, cells);
            return result == RunResult.Success ? ReadOutputs(arguments, cells) : null;
        }
        finally
        {
            _machine.ReleaseHostCall();
        }
    }

    /// <summary>
    /// Calls the predicate and yields the output values of every solution, resuming the engine only
    /// as the consumer asks for the next one.
    /// </summary>
    public IEnumerable<PrologValue[]> CallAll(PrologPredicate predicate, params PrologInput[] arguments) =>
        CallAll(predicate, CancellationToken.None, arguments);

    /// <summary>
    /// Calls the predicate with cooperative cancellation and yields every solution on demand.
    /// Disposing the enumerator before exhaustion discards the remaining call state.
    /// </summary>
    public IEnumerable<PrologValue[]> CallAll(
        PrologPredicate predicate,
        CancellationToken cancellationToken,
        params PrologInput[] arguments
    )
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ValidateArguments(predicate, arguments.Length);
        // Held by this enumerator: disposed, it ends the call; collected unfired, it gives the
        // engine up as well, so an abandoned enumeration cannot lock it for good.
        using var lease = HostCallLease.AcquireWithCancellation(_machine, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = Start(predicate, arguments, out var cells);

        while (result == RunResult.Success)
        {
            yield return ReadOutputs(arguments, cells);
            result = _machine.RedoHost();
        }
    }

    private RunResult Start(PrologPredicate predicate, PrologInput[] arguments, out Cell[] cells)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        ValidateArguments(predicate, arguments.Length);
        cells = new Cell[arguments.Length];
        return Start(predicate, arguments, cells);
    }

    private void ValidateArguments(PrologPredicate predicate, int count)
    {
        if (count != predicate.Arity)
        {
            throw new PrologException($"{predicate} takes {predicate.Arity} arguments, but {count} were given.");
        }
        if (count >= Machine.ArgumentRegisterCount)
            throw PrologErrors.Representation(_machine, "max_arity");
        if (!ReferenceEquals(predicate.Owner, _machine))
            throw new ArgumentException("The predicate handle must be bound to this machine.", nameof(predicate));
        if ((uint)predicate.FunctorId >= (uint)_machine.Symbols.FunctorCount)
            throw new ArgumentException("The predicate handle's identity has been changed.", nameof(predicate));
        var functor = _machine.Symbols.GetFunctor(predicate.FunctorId);
        if (functor.Arity != predicate.Arity || _machine.Symbols.AtomName(functor.NameAtom) != predicate.Name)
            throw new ArgumentException("The predicate handle's identity has been changed.", nameof(predicate));
    }

    private RunResult Start(PrologPredicate predicate, ReadOnlySpan<PrologInput> arguments, Span<Cell> cells)
    {
        // Reset before building arguments, which may refer to the cleared heap.
        _machine.BeginHostCall();
        for (var i = 0; i < arguments.Length; i++)
        {
            cells[i] = arguments[i].Build(_machine);
        }
        return _machine.CallHost(predicate.FunctorId, cells);
    }

    private PrologValue[] ReadOutputs(ReadOnlySpan<PrologInput> arguments, ReadOnlySpan<Cell> cells)
    {
        var count = 0;
        foreach (var argument in arguments)
        {
            if (argument.IsOutput)
            {
                count++;
            }
        }

        var outputs = new PrologValue[count];
        var next = 0;

        for (var i = 0; i < arguments.Length; i++)
        {
            if (arguments[i].IsOutput)
            {
                outputs[next++] = PrologValue.FromTerm(_machine, cells[i]);
            }
        }

        return outputs;
    }
}
