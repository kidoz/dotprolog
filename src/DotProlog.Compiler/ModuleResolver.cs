using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Rewrites a clause so that each name in it says which module's predicate it means.
/// </summary>
/// <remarks>
/// <para>
/// A predicate defined in module <c>m</c> uses an encoded compiled key, and a call inside
/// <c>m</c> to something <c>m</c> defines is rewritten to that name. A call to anything else — a
/// builtin, a library predicate, something in <c>user</c> — is left alone, so the fallback is always
/// the global name.
/// </para>
/// <para>
/// A goal passed as data rather than called directly is treated differently. Where the argument is
/// called as it stands it is resolved like any other goal, but a closure that <c>call/N</c> will
/// extend is wrapped as <c>m:Closure</c>, because how many arguments it ends up with is only known
/// when it is called. That wrapping is what <c>'$qualify'/3</c> unwinds at run time.
/// </para>
/// </remarks>
internal sealed class ModuleResolver
{
    private readonly ModuleTable _modules;
    private readonly string _module;
    private readonly HashSet<PredicateIndicator> _local;
    private readonly BytecodeProgram? _program;
    private readonly bool _isoContext;
    private readonly Action<SyntaxTerm>? _reservedName;

    /// <summary>Creates a resolver for clauses being loaded into <paramref name="module"/>.</summary>
    /// <param name="modules">The program's module table.</param>
    /// <param name="module">The module being loaded into.</param>
    /// <param name="local">Every predicate the unit being loaded defines.</param>
    /// <param name="program">Program used to distinguish predefined global procedures from unknown local ones.</param>
    /// <param name="isoContext">Whether the source is an ISO module body, including the default <c>user</c> module.</param>
    /// <param name="reservedName">Reports a reserved implementation predicate found in original source.</param>
    internal ModuleResolver(
        ModuleTable modules,
        string module,
        HashSet<PredicateIndicator> local,
        BytecodeProgram? program = null,
        bool isoContext = false,
        Action<SyntaxTerm>? reservedName = null
    )
    {
        _modules = modules;
        _module = module;
        _local = local;
        _program = program;
        _reservedName = reservedName;
        _isoContext = isoContext || (modules.Catalog.TryGet(module, out var definition) && definition!.InterfacePrepared);
    }

    /// <summary>Whether this resolver has anything to do.</summary>
    internal bool IsIdentity => _module == ModuleTable.UserModule && _local.Count == 0;

    /// <summary>Rewrites a clause head to the name its predicate is compiled under.</summary>
    internal SyntaxTerm ResolveHead(SyntaxTerm head)
    {
        if (head is not (AtomTerm or CompoundTerm))
        {
            return head;
        }

        var name = head is AtomTerm atom ? atom.Name : ((CompoundTerm)head).Name;
        if (name.StartsWith('$'))
        {
            _reservedName?.Invoke(head);
        }

        return BindGoal(head, _module, asTerm: false);
    }

    /// <summary>Rewrites a goal, and every goal reachable from it, to the predicates they mean.</summary>
    internal SyntaxTerm ResolveGoal(SyntaxTerm goal, bool clauseBody = false) => ResolveGoal(goal, clauseBody, null);

    /// <summary>Resolves a goal that can be inspected or called as a Prolog term.</summary>
    internal SyntaxTerm ResolveGoalTerm(SyntaxTerm goal) => ResolveGoal(goal, false, null, asTerm: true);

    private SyntaxTerm ResolveGoal(SyntaxTerm goal, bool clauseBody, SyntaxTerm? qualifier, bool asTerm = false)
    {
        // ISO 13211-2 6.5.2 distributes a clause's qualification over controls.
        // Compiling M:(A, !) as one meta-call would limit the cut to that call.
        while (
            clauseBody
            && goal is CompoundTerm { Name: ":", Arity: 2 } qualified
            && qualified.Arguments[0] is AtomTerm or VariableTerm
        )
        {
            qualifier = qualified.Arguments[0];
            goal = qualified.Arguments[1];
        }

        if (goal is CompoundTerm control && IsControl(control, qualifier))
        {
            return ResolveControl(control, clauseBody, qualifier, asTerm);
        }

        if (goal is CompoundTerm { Name: "\\+", Arity: 1 } negation)
        {
            var inner = ResolveGoal(negation.Arguments[0], clauseBody, qualifier, asTerm);
            return ReferenceEquals(inner, negation.Arguments[0]) ? negation : negation with { Arguments = [inner] };
        }

        if (qualifier is not null)
        {
            if (goal is AtomTerm { Name: "!" or "true" or "fail" } or CompoundTerm { Name: "throw", Arity: 1 })
            {
                return goal;
            }

            if (qualifier is not AtomTerm atomQualifier || atomQualifier.Name != _module || goal is VariableTerm)
            {
                return new CompoundTerm(":", [qualifier, goal], goal.Span);
            }
        }

        if (goal is AtomTerm or CompoundTerm)
        {
            var name = goal is AtomTerm atom ? atom.Name : ((CompoundTerm)goal).Name;
            if (name.StartsWith('$'))
            {
                _reservedName?.Invoke(goal);
            }

            // An imported dynamic procedure can disappear and be redefined.
            // Retain the lookup module for subsequent calls and their errors.
            var arity = goal is CompoundTerm call ? call.Arity : 0;
            var indicator = new ModulePredicateIndicator(name, arity);
            if (_modules.Catalog.TryGet(_module, out var lookup) && lookup!.IsImplicitImport(indicator))
            {
                // A later body may only have predeclared the name so far.
                var owner = _modules.Catalog.FollowImports(_module, indicator, out var predicate);
                if (
                    predicate is not { Defined: true, Dynamic: false }
                    // A later plain source can still call an ISO metapredicate imported in user.
                    || (!_isoContext && predicate.MetapredicateTemplate is not null)
                    || (
                        _program is not null
                        && !_program.IsDefined(_program.Symbols.InternFunctor(ModuleTable.QualifiedName(owner, name), arity))
                    )
                )
                {
                    return new CompoundTerm(":", [new AtomTerm(_module, goal.Span), goal], goal.Span);
                }
            }
            // An unresolved call may acquire a local definition or an import
            // from a later body, including one consulted after compilation.
            else if (
                _isoContext
                && !_local.Contains(new(name, arity))
                && !_modules.Defines(_module, new(name, arity))
                && (name, arity) is not ("!" or "true" or "fail" or "false", 0) and not (":", 2)
                // A bundled library call can also acquire a local definition or import.
                && (!IsGlobalProcedure(name, arity) || _modules.Catalog.IsLibraryExtension(indicator))
            )
            {
                return Qualify(goal);
            }
        }

        return goal switch
        {
            // A variable goal is only known at run time, so it carries its module and is resolved then.
            VariableTerm => Qualify(goal),
            AtomTerm { Name: "!" or "true" or "fail" or "false" } => goal,
            AtomTerm atom => BindGoal(atom, Owner(atom.Name, 0), asTerm),
            CompoundTerm compound => ResolveCompound(compound, asTerm),
            _ => goal,
        };
    }

    // Only direct calls may contain compiled keys. A goal passed as data must
    // have the same representation as one constructed at run time with =../2.
    private static SyntaxTerm BindGoal(SyntaxTerm goal, string? owner, bool asTerm)
    {
        if (asTerm)
        {
            return QualifyOwner(owner, goal);
        }

        var name = goal is AtomTerm atom ? atom.Name : ((CompoundTerm)goal).Name;
        var compiled = ModuleTable.QualifiedName(owner ?? ModuleTable.UserModule, name);
        return compiled == name ? goal
            : goal is CompoundTerm compound ? new CompoundTerm(compiled, compound.Arguments, compound.Span)
            : new AtomTerm(compiled, goal.Span);
    }

    private SyntaxTerm ResolveCompound(CompoundTerm compound, bool asTerm)
    {
        // Outside a module clause, qualification is resolved at execution time.
        if (compound is { Name: ":", Arity: 2 })
        {
            return compound;
        }

        var indicator = new PredicateIndicator(compound.Name, compound.Arity);
        var owner = Owner(compound.Name, compound.Arity);
        var meta = _modules.DeclaredMetaArgumentsOf(_module, indicator);
        var grouped = false;
        // A replacement has its own argument modes. Only the predefined procedure
        // gets a contextual helper or the library's meta-predicate template.
        if (owner is null or ModuleTable.UserModule && meta is null)
        {
            var contextual =
                _isoContext || (_module != ModuleTable.UserModule && indicator is { Name: "phrase", Arity: 2 or 3 })
                    ? ModuleProcedureName.ContextualBuiltin(indicator.Name, indicator.Arity, _program?.LanguageMode)
                    : null;
            var predefined = _modules.MetaArgumentsOf(indicator);
            if (
                (contextual is not null || predefined is not null)
                && !_local.Contains(indicator)
                && (_program is null || IsGlobalProcedure(indicator.Name, indicator.Arity))
            )
            {
                if (contextual is not null)
                {
                    return new CompoundTerm(
                        contextual,
                        [new AtomTerm(_module, compound.Span), .. compound.Arguments],
                        compound.Span
                    );
                }

                meta = predefined;
                grouped = ModuleTable.IsGroupedCollector(indicator);
            }
        }

        // ISO 13211-2 6.4.3 tests qualification at activation. A forwarded
        // variable can already contain M:G. Let :/2 inspect the live arguments
        // before adding the caller's module to any unqualified ones.
        if (_isoContext && meta is not null)
        {
            for (var i = 0; i < meta.Length; i++)
            {
                if (meta[i] >= 0 && compound.Arguments[i] is VariableTerm)
                {
                    return new CompoundTerm(":", [new AtomTerm(_module, compound.Span), compound], compound.Span);
                }
            }
        }

        var arguments = meta is null ? compound.Arguments : ResolveMetaArguments(compound, meta, grouped);

        var goal = ReferenceEquals(arguments, compound.Arguments) ? compound : compound with { Arguments = arguments };
        return BindGoal(goal, owner, asTerm);
    }

    private bool IsControl(CompoundTerm term, SyntaxTerm? qualifier)
    {
        if (term is not { Name: "*->", Arity: 2 })
        {
            return term is { Name: "," or ";" or "->", Arity: 2 };
        }

        // A replacement takes data arguments. Resolving them as goals would qualify them.
        var module = qualifier is AtomTerm atom ? atom.Name : _module;
        var indicator = new PredicateIndicator("*->", 2);
        return !(module == _module && _local.Contains(indicator))
            && !_modules.Defines(module, indicator)
            && _modules.ImportedFrom(module, indicator) is null
            && !_modules.Defines(ModuleTable.UserModule, indicator);
    }

    // Follow the right-hand chain iteratively. Each copy points at the original suffix
    // until a later change requires extending the copy. Unchanged chains need no storage.
    private CompoundTerm ResolveControl(CompoundTerm spine, bool clauseBody, SyntaxTerm? qualifier, bool asTerm)
    {
        var result = spine;
        SyntaxTerm[]? tail = null;
        var pending = spine;
        var current = spine;

        while (true)
        {
            var first = ResolveGoal(current.Arguments[0], clauseBody, qualifier, asTerm);
            var second = current.Arguments[1];
            var next = second is CompoundTerm term && IsControl(term, qualifier) ? term : null;
            if (next is null)
                second = ResolveGoal(second, clauseBody, qualifier, asTerm);

            if (!ReferenceEquals(first, current.Arguments[0]) || !ReferenceEquals(second, current.Arguments[1]))
            {
                // Copy skipped links without resolving their goals or reporting diagnostics again.
                while (!ReferenceEquals(pending, current))
                {
                    Append(pending, pending.Arguments[0], pending.Arguments[1]);
                    pending = (CompoundTerm)pending.Arguments[1];
                }

                Append(current, first, second);
                if (next is not null)
                    pending = next;
            }

            if (next is null)
                return result;
            current = next;
        }

        void Append(CompoundTerm link, SyntaxTerm first, SyntaxTerm second)
        {
            SyntaxTerm[] arguments = [first, second];
            var copy = link with { Arguments = Array.AsReadOnly(arguments) };
            if (tail is null)
                result = copy;
            else
                tail[1] = copy;
            tail = arguments;
        }
    }

    private IReadOnlyList<SyntaxTerm> ResolveMetaArguments(CompoundTerm compound, int[] meta, bool grouped)
    {
        SyntaxTerm[]? arguments = null;

        for (var i = 0; i < compound.Arity; i++)
        {
            var resolved = meta[i] switch
            {
                ModuleTable.ClauseArgument => ResolveClause(compound.Arguments[i]),
                ModuleTable.HeadArgument => ResolveLocalHead(compound.Arguments[i]),
                < 0 => compound.Arguments[i],
                0 when grouped && !_isoContext => ResolveIteratedGoal(compound.Arguments[i]),
                0 => _isoContext ? Qualify(compound.Arguments[i]) : ResolveGoalTerm(compound.Arguments[i]),
                _ => Qualify(compound.Arguments[i]),
            };
            if (!ReferenceEquals(resolved, compound.Arguments[i]) && arguments is null)
            {
                arguments = [.. compound.Arguments];
            }

            arguments?[i] = resolved;
        }

        return arguments ?? compound.Arguments;
    }

    // Only a leading chain in a grouped collector binds variables, even when the caller defines ^/2.
    private SyntaxTerm ResolveIteratedGoal(SyntaxTerm goal) =>
        goal is CompoundTerm { Name: "^", Arity: 2 } caret
            ? WithArguments(caret, caret.Arguments[0], ResolveIteratedGoal(caret.Arguments[1]))
            : ResolveGoalTerm(goal);

    private static CompoundTerm WithArguments(CompoundTerm compound, SyntaxTerm first, SyntaxTerm second) =>
        ReferenceEquals(first, compound.Arguments[0]) && ReferenceEquals(second, compound.Arguments[1])
            ? compound
            : compound with
            {
                Arguments = [first, second],
            };

    /// <summary>Rewrites a clause handed to <c>assertz/1</c> and its like.</summary>
    private SyntaxTerm ResolveClause(SyntaxTerm clause) =>
        clause is CompoundTerm { Name: ":-", Arity: 2 } rule
            ? WithArguments(rule, ResolveLocalHead(rule.Arguments[0]), ResolveGoalTerm(rule.Arguments[1]))
            : ResolveLocalHead(clause);

    // Database arguments are source terms. Keep the module explicit so a user atom
    // that happens to look like a compiled key is never treated as a resolved head.
    private SyntaxTerm ResolveLocalHead(SyntaxTerm head)
    {
        if (head is not (AtomTerm or CompoundTerm) || head is CompoundTerm { Name: ":", Arity: 2 })
        {
            return head;
        }

        var name = head is AtomTerm atom ? atom.Name : ((CompoundTerm)head).Name;
        var arity = head is CompoundTerm compound ? compound.Arity : 0;
        // A later plain source can still see an ISO import in user. Preserve implicit access checks.
        if (_module == ModuleTable.UserModule && _modules.Catalog.User.IsImplicitImport(new(name, arity)))
        {
            return head;
        }

        return QualifyOwner(Owner(name, arity), head);
    }

    private static SyntaxTerm QualifyOwner(string? owner, SyntaxTerm goal) =>
        owner is null or ModuleTable.UserModule ? goal : new CompoundTerm(":", [new AtomTerm(owner, goal.Span), goal], goal.Span);

    private string? Owner(string name, int arity)
    {
        var indicator = new PredicateIndicator(name, arity);

        // What this unit defines wins over anything imported, which is what makes a module's own
        // helper reachable even when a name it imports would otherwise shadow it.
        if (_local.Contains(indicator) || _modules.Defines(_module, indicator))
        {
            return _module;
        }

        var from = _modules.DefiningModuleOf(_module, indicator);
        if (from is not null)
        {
            return from;
        }

        if (
            _module != ModuleTable.UserModule
            && _modules.Catalog.TryGet(_module, out var definition)
            && definition!.InterfacePrepared
            && !IsGlobalProcedure(name, arity)
        )
        {
            return _module;
        }

        return null;
    }

    private bool IsGlobalProcedure(string name, int arity)
    {
        if (_program is null)
        {
            return false;
        }

        var functor = _program.Symbols.InternFunctor(name, arity);
        return !_program.IsUserPredicate(functor)
            && (
                (name == "call" && arity is >= 1 and <= 8)
                || _program.Builtins.TryGetId(functor, out _)
                || _program.IsDefined(functor)
            );
    }

    /// <summary>Wraps a term as <c>Module:Term</c>, for something resolved when it is called.</summary>
    private SyntaxTerm Qualify(SyntaxTerm term) =>
        term is CompoundTerm { Name: ":", Arity: 2 } ? term
        : _module == ModuleTable.UserModule && !_isoContext ? term
        : new CompoundTerm(":", [new AtomTerm(_module, term.Span), term], term.Span);
}
