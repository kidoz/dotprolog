namespace DotProlog.Runtime;

/// <summary>ISO/IEC 13211-2 module enumeration and procedure reflection.</summary>
internal static class ModuleBuiltins
{
    internal static void Register(BuiltinRegistry registry)
    {
        registry.RegisterNondeterministic("current_module", 1, static machine => CurrentModule(machine, 0), CurrentModule);
        registry.RegisterNondeterministic(
            "predicate_property",
            2,
            static machine => PredicateProperty(machine, "user", prototypeArgument: 0, propertyArgument: 1, state: 0),
            static (machine, state) => PredicateProperty(machine, "user", 0, 1, state)
        );
        registry.RegisterNondeterministic(
            "$predicate_property",
            3,
            static machine => PredicateProperty(machine, Context(machine, 0), 1, 2, 0),
            static (machine, state) => PredicateProperty(machine, Context(machine, 0), 1, 2, state)
        );
        registry.RegisterNondeterministic(
            "$current_predicate",
            2,
            static machine => CurrentPredicate(machine, Context(machine, 0), 1, 0),
            static (machine, state) => CurrentPredicate(machine, Context(machine, 0), 1, state)
        );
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

        return machine.Symbols.AtomName(module.Index);
    }

    private static bool CurrentModule(Machine machine, long state)
    {
        var requested = machine.Argument(0);
        if (requested.Tag is not (CellTag.Reference or CellTag.Atom))
        {
            throw PrologErrors.Type(machine, "atom", requested);
        }

        ModuleDefinition[] modules = [.. machine.Program.Modules.Definitions];
        for (var index = (int)state; index < modules.Length; index++)
        {
            if (modules[index].Name != "user" && !modules[index].InterfacePrepared)
            {
                continue;
            }

            var candidate = Cell.Atom(machine.Symbols.InternAtom(modules[index].Name));
            if (!machine.CanUnify(requested, candidate))
            {
                continue;
            }

            if (index + 1 < modules.Length)
            {
                machine.PushRetry(index + 1);
            }

            return machine.Unify(requested, candidate);
        }

        return false;
    }

    internal static bool CurrentPredicate(Machine machine, string context, int argument, long state)
    {
        var requested = machine.Argument(argument);
        var pattern = DatabaseBuiltins.Unqualify(machine, requested, ref context);
        if (state != 0)
        {
            return PredicateIndicatorSnapshot.Retry(machine, pattern, state);
        }

        var snapshot = new PredicateIndicatorSnapshot(machine, pattern);

        if (!machine.Program.Modules.TryGet(context, out var module))
        {
            throw PrologErrors.Existence(machine, "module", Atom(machine, context));
        }

        // Plain queries also see host definitions and Modern aliases in functor order.
        // Explicit module calls use the declarations of the selected module.
        var plain = argument == 0 && requested.Equals(pattern);
        HashSet<ModulePredicateIndicator>? visible = module!.Imports.Count == 0 ? null : [];
        if (plain)
        {
            AddUserPredicates(machine, snapshot, visible);
        }
        else
        {
            foreach (var predicate in module.Predicates)
            {
                if (!predicate.Defined || !IsUserProcedure(machine, predicate.DefiningModule, predicate.Indicator))
                {
                    continue;
                }

                visible?.Add(predicate.Indicator);
                snapshot.Add(predicate.Indicator.Name, predicate.Indicator.Arity);
            }
        }

        foreach ((var indicator, var source) in module.Imports)
        {
            var defining = machine.Program.Modules.FollowImports(source, indicator, out var metadata);
            if (metadata is { Defined: true } && IsUserProcedure(machine, defining, indicator) && visible!.Add(indicator))
            {
                snapshot.Add(indicator.Name, indicator.Arity);
            }
        }

        return snapshot.First();
    }

    private static void AddUserPredicates(
        Machine machine,
        PredicateIndicatorSnapshot snapshot,
        HashSet<ModulePredicateIndicator>? visible
    )
    {
        var count = machine.Symbols.FunctorCount;
        for (var functorId = 0; functorId < count; functorId++)
        {
            if (!machine.Program.IsUserPredicate(functorId))
            {
                continue;
            }

            var functor = machine.Symbols.GetFunctor(functorId);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            if (name.StartsWith('$') || ModuleProcedureName.IsModuleQualified(name))
            {
                continue;
            }

            if (!ModuleProcedureName.TryDecode(name, out _, out var sourceName))
            {
                continue;
            }

            snapshot.Add(sourceName, functor.Arity);
            visible?.Add(new ModulePredicateIndicator(sourceName, functor.Arity));
        }
    }

    private static bool IsUserProcedure(Machine machine, string module, ModulePredicateIndicator indicator)
    {
        var compiledName = ModuleProcedureName.For(module, indicator.Name);
        var functor = machine.Symbols.InternFunctor(compiledName, indicator.Arity);
        return machine.Program.IsUserPredicate(functor);
    }

    private static bool PredicateProperty(
        Machine machine,
        string context,
        int prototypeArgument,
        int propertyArgument,
        long state
    )
    {
        var prototype = machine.Argument(prototypeArgument);
        var requestedProperty = machine.Argument(propertyArgument);
        ValidateProperty(machine, requestedProperty);

        var procedure = ResolveProcedure(machine, context, prototype);
        var properties = Properties(machine, procedure);

        for (var index = (int)state; index < properties.Count; index++)
        {
            if (!machine.CanUnify(requestedProperty, properties[index]))
            {
                continue;
            }

            if (index + 1 < properties.Count)
            {
                machine.PushRetry(index + 1);
            }

            return machine.Unify(requestedProperty, properties[index]);
        }

        return false;
    }

    private static ResolvedProcedure ResolveProcedure(Machine machine, string context, Cell prototype)
    {
        var module = context;
        prototype = DatabaseBuiltins.Unqualify(machine, prototype, ref module);

        string name;
        int arity;
        switch (prototype.Tag)
        {
            case CellTag.Reference:
                throw PrologErrors.Instantiation(machine);
            case CellTag.Atom:
                name = machine.Symbols.AtomName(prototype.Index);
                arity = 0;
                break;
            case CellTag.Structure:
                var functor = machine.Symbols.GetFunctor(machine.HeapAt(prototype.Index).Index);
                name = machine.Symbols.AtomName(functor.NameAtom);
                arity = functor.Arity;
                break;
            default:
                throw PrologErrors.Type(machine, "callable", prototype);
        }

        if (!machine.Program.Modules.TryGet(module, out var visibleModule))
        {
            var culprit = Cell.Atom(machine.Symbols.InternAtom(module));
            throw PrologErrors.Existence(machine, "module", culprit);
        }

        var indicator = new ModulePredicateIndicator(name, arity);
        var defining = module;
        ModuleDefinition? importer = null;
        // Export status belongs to the queried interface, even when the clauses live elsewhere.
        visibleModule!.TryPredicate(indicator, out var metadata);
        var exported = metadata is { Exported: true };
        if (metadata is not { Defined: true })
        {
            if (visibleModule.Imports.TryGetValue(indicator, out var source))
            {
                importer = visibleModule;
                defining = machine.Program.Modules.FollowImports(source, indicator, out metadata);
            }
            else
            {
                metadata = null;
            }
        }

        var compiledName = ModuleProcedureName.For(defining, name);
        var functorId = machine.Symbols.InternFunctor(compiledName, arity);
        var builtinFunctor = machine.Symbols.InternFunctor(name, arity);
        var control = IsoLanguageProfile.IsControlConstruct(name, arity);
        var builtin =
            !control
            && !machine.Program.IsUserPredicate(functorId)
            && !machine.Program.IsStrictIsoExtension(builtinFunctor)
            && (
                (name, arity) is ("\\+", 1)
                || machine.Program.Builtins.TryGetId(builtinFunctor, out _)
                || (machine.Program.IsDefined(builtinFunctor) && !machine.Program.IsUserPredicate(builtinFunctor))
            );
        var defined = machine.Program.IsDefined(functorId) || machine.Program.IsDynamic(functorId) || builtin || control;

        return new ResolvedProcedure(indicator, defining, importer, metadata, functorId, builtin, control, defined, exported);
    }

    private static List<Cell> Properties(Machine machine, ResolvedProcedure procedure)
    {
        if (!procedure.Defined)
        {
            return [];
        }

        List<Cell> properties = [];
        var dynamic = machine.Program.IsDynamic(procedure.FunctorId);
        properties.Add(Atom(machine, dynamic ? "dynamic" : "static"));
        if (procedure.Builtin || procedure.Control)
        {
            properties.Add(Atom(machine, "private"));
            if (procedure.Builtin)
            {
                properties.Add(Atom(machine, "built_in"));
                if (BuiltinMetaTemplate(procedure.Indicator) is { } template)
                {
                    properties.Add(MetaProperty(machine, procedure.Indicator.Name, template));
                }
            }

            return properties;
        }

        // Clause inspection is independent of export. ISO module bodies retain their static clauses.
        var inspectable =
            dynamic
            || (
                machine.Program.Modules.TryGet(procedure.DefiningModule, out var definition)
                && definition!.InterfacePrepared
                && procedure.Metadata is { Defined: true }
            );
        properties.Add(Atom(machine, inspectable ? "public" : "private"));

        if (procedure.Metadata is { Multifile: true })
        {
            properties.Add(Atom(machine, "multifile"));
        }

        if (procedure.Exported)
        {
            properties.Add(Atom(machine, "exported"));
        }

        if (procedure.Metadata?.MetapredicateTemplate is string declared)
        {
            properties.Add(MetaProperty(machine, procedure.Indicator.Name, declared));
        }

        if (procedure.Importer is { } importer)
        {
            var property = machine.Symbols.InternFunctor("imported_from", 1);
            foreach (var source in importer.ImportSources(procedure.Indicator))
            {
                properties.Add(machine.CreateStructure(property, [Atom(machine, source)]));
            }
        }

        properties.Add(
            machine.CreateStructure(machine.Symbols.InternFunctor("defined_in", 1), [Atom(machine, procedure.DefiningModule)])
        );
        return properties;
    }

    // ISO 13211-2 6.4.1 includes database arguments and excludes control constructs.
    private static string? BuiltinMetaTemplate(ModulePredicateIndicator indicator) =>
        indicator switch
        {
            ("clause" or "predicate_property", 2) => ":*",
            ("asserta" or "assertz" or "retract" or "abolish" or "once" or "\\+", 1) => ":",
            ("findall" or "bagof" or "setof", 3) => "*:*",
            _ => null,
        };

    private static Cell MetaProperty(Machine machine, string name, string template)
    {
        Cell[] modes = [.. template.Select(mode => Atom(machine, mode.ToString()))];
        var indicator = machine.CreateStructure(machine.Symbols.InternFunctor(name, modes.Length), modes);
        return machine.CreateStructure(machine.Symbols.InternFunctor("metapredicate", 1), [indicator]);
    }

    private static void ValidateProperty(Machine machine, Cell property)
    {
        property = machine.Dereference(property);
        if (property.Tag == CellTag.Reference)
        {
            return;
        }

        if (property.Tag == CellTag.Atom)
        {
            var name = machine.Symbols.AtomName(property.Index);
            if (name is "static" or "dynamic" or "public" or "private" or "built_in" or "multifile" or "exported")
            {
                return;
            }

            throw PrologErrors.Domain(machine, "predicate_property", property);
        }

        if (property.Tag == CellTag.Structure)
        {
            var functor = machine.Symbols.GetFunctor(machine.HeapAt(property.Index).Index);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            if (functor.Arity == 1)
            {
                var argument = machine.Dereference(machine.HeapAt(property.Index + 1));
                var valid = name switch
                {
                    "imported_from" or "defined_in" => argument.Tag is CellTag.Reference or CellTag.Atom,
                    "metapredicate" => IsModePattern(machine, argument),
                    _ => false,
                };
                if (valid)
                {
                    return;
                }
            }
        }

        throw PrologErrors.Domain(machine, "predicate_property", property);
    }

    // A query may leave the entire template or individual modes open for unification.
    private static bool IsModePattern(Machine machine, Cell template)
    {
        if (template.Tag != CellTag.Structure)
        {
            return template.Tag == CellTag.Reference;
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(template.Index).Index);
        for (var index = 1; index <= functor.Arity; index++)
        {
            var mode = machine.Dereference(machine.HeapAt(template.Index + index));
            if (
                mode.Tag != CellTag.Reference
                && (mode.Tag != CellTag.Atom || machine.Symbols.AtomName(mode.Index) is not (":" or "*"))
            )
            {
                return false;
            }
        }

        return true;
    }

    private static Cell Atom(Machine machine, string name) => Cell.Atom(machine.Symbols.InternAtom(name));

    private sealed record ResolvedProcedure(
        ModulePredicateIndicator Indicator,
        string DefiningModule,
        ModuleDefinition? Importer,
        ModulePredicateDefinition? Metadata,
        int FunctorId,
        bool Builtin,
        bool Control,
        bool Defined,
        bool Exported
    );
}
