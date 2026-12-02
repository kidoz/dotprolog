using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports call-resolution findings over a non-executing whole-program lint model.</summary>
internal static class PrologCallGraphLinter
{
    internal static void Analyze(PrologLintProgramModel model, List<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(diagnostics);

        CheckDeclarations(model, diagnostics);
        foreach (var clause in model.Clauses)
        {
            if (clause.Clause is CompoundTerm { Name: ":-", Arity: 2 } rule)
            {
                AnalyzeGoal(rule.Arguments[1], clause.Module, model, clause.Source.FileName, diagnostics);
            }
            else if (clause.Clause is CompoundTerm { Name: "-->", Arity: 2 } grammar)
            {
                AnalyzeGrammarBody(grammar.Arguments[1], clause.Module, model, clause.Source.FileName, diagnostics);
            }
            else if (
                clause.Clause is CompoundTerm
                {
                    Name: ":-",
                    Arity: 1,
                    Arguments: [CompoundTerm { Name: "initialization" } directive]
                }
            )
            {
                AnalyzeGoal(directive.Arguments[0], clause.Module, model, clause.Source.FileName, diagnostics);
            }
        }
    }

    private static void CheckDeclarations(PrologLintProgramModel model, List<Diagnostic> diagnostics)
    {
        HashSet<(string Module, PredicateIndicator Indicator, string Kind)> reported = [];
        foreach (var declaration in model.Declarations)
        {
            if (
                model.Modules.Defines(declaration.Module, declaration.Indicator)
                || !reported.Add((declaration.Module, declaration.Indicator, declaration.Kind))
            )
            {
                continue;
            }

            diagnostics.Add(
                Warning(
                    LintDiagnosticIds.MissingPredicateDefinition,
                    $"The {declaration.Kind} declaration for {LintSyntax.Display(declaration.Indicator, declaration.Nonterminal)} "
                        + "has no definition in the supplied program.",
                    declaration.Span,
                    declaration.FileName
                )
            );
        }
    }

    private static void AnalyzeGoal(
        SyntaxTerm term,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics
    ) => Analyze(new WalkItem(WalkKind.Goal, term, module), model, fileName, diagnostics);

    private static void AnalyzeGrammarBody(
        SyntaxTerm term,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics
    ) => Analyze(new WalkItem(WalkKind.GrammarBody, term, module), model, fileName, diagnostics);

    private static void Analyze(WalkItem root, PrologLintProgramModel model, string fileName, List<Diagnostic> diagnostics)
    {
        Stack<WalkItem> pending = new();
        pending.Push(root);

        while (pending.TryPop(out var item))
        {
            switch (item.Kind)
            {
                case WalkKind.Goal:
                    StepGoal(item.Term, item.Module, model, fileName, diagnostics, pending);
                    break;
                case WalkKind.GrammarBody:
                    StepGrammarBody(item.Term, item.Module, model, fileName, diagnostics, pending);
                    break;
                case WalkKind.Closure:
                    StepClosure(item.Term, item.ExtraArguments, item.Module, model, fileName, diagnostics, pending);
                    break;
                case WalkKind.Nonterminal:
                    StepNonterminal(item.Term, item.Module, model, fileName, diagnostics, pending);
                    break;
            }
        }
    }

    private static void StepGoal(
        SyntaxTerm term,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics,
        Stack<WalkItem> pending
    )
    {
        switch (term)
        {
            case VariableTerm:
                return;
            case AtomTerm atom:
                if (atom.Name is not ("!" or "true" or "fail" or "false" or "[]"))
                {
                    CheckOrdinaryCall(atom, new PredicateIndicator(atom.Name, 0), module, model, fileName, diagnostics);
                }

                return;
            case CompoundTerm goal when goal.Name == ":" && goal.Arity == 2:
                if (goal.Arguments[0] is AtomTerm qualified)
                {
                    pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[1], qualified.Name));
                }

                return;
            case CompoundTerm goal when goal.Arity == 2 && goal.Name is "," or ";" or "|" or "->" or "*->":
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[1], module));
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[0], module));
                return;
            case CompoundTerm goal when goal.Name == "\\+" && goal.Arity == 1:
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[0], module));
                return;
            case CompoundTerm goal when goal.Name == "^" && goal.Arity == 2:
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[1], module));
                return;
            case CompoundTerm goal:
                CheckOrdinaryCall(goal, new PredicateIndicator(goal.Name, goal.Arity), module, model, fileName, diagnostics);
                if (goal.Name == "phrase" && goal.Arity is 2 or 3)
                {
                    pending.Push(new WalkItem(WalkKind.Nonterminal, goal.Arguments[0], module));
                    return;
                }

                PushMetaArguments(goal, module, model, pending);
                return;
        }
    }

    private static void PushMetaArguments(CompoundTerm goal, string module, PrologLintProgramModel model, Stack<WalkItem> pending)
    {
        var meta = model.MetaArgumentsOf(module, new PredicateIndicator(goal.Name, goal.Arity));
        if (meta is null)
        {
            return;
        }

        for (var index = meta.Length - 1; index >= 0; index--)
        {
            if (meta[index] == 0)
            {
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[index], module));
            }
            else if (meta[index] > 0)
            {
                pending.Push(new WalkItem(WalkKind.Closure, goal.Arguments[index], module, meta[index]));
            }
        }
    }

    private static void StepClosure(
        SyntaxTerm term,
        int extraArguments,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics,
        Stack<WalkItem> pending
    )
    {
        switch (term)
        {
            case VariableTerm:
                return;
            case AtomTerm atom:
                CheckOrdinaryCall(
                    atom,
                    new PredicateIndicator(atom.Name, extraArguments),
                    module,
                    model,
                    fileName,
                    diagnostics,
                    allowTrivialFailure: false
                );
                return;
            case CompoundTerm { Name: ":", Arity: 2 } qualified when qualified.Arguments[0] is AtomTerm target:
                pending.Push(new WalkItem(WalkKind.Closure, qualified.Arguments[1], target.Name, extraArguments));
                return;
            case CompoundTerm compound:
                CheckOrdinaryCall(
                    compound,
                    new PredicateIndicator(compound.Name, compound.Arity + extraArguments),
                    module,
                    model,
                    fileName,
                    diagnostics,
                    allowTrivialFailure: false
                );
                return;
        }
    }

    private static void StepGrammarBody(
        SyntaxTerm term,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics,
        Stack<WalkItem> pending
    )
    {
        switch (term)
        {
            case VariableTerm or StringTerm:
                return;
            case CompoundTerm { Name: "{}", Arity: 1 } ordinary:
                pending.Push(new WalkItem(WalkKind.Goal, ordinary.Arguments[0], module));
                return;
            case CompoundTerm { Name: ".", Arity: 2 }:
            case AtomTerm { Name: "!" or "[]" }:
                return;
            case AtomTerm atom:
                CheckNonterminalCall(atom, module, model, fileName, diagnostics);
                return;
            case CompoundTerm goal when goal.Arity == 2 && goal.Name is "," or ";" or "|" or "->" or "*->":
                pending.Push(new WalkItem(WalkKind.GrammarBody, goal.Arguments[1], module));
                pending.Push(new WalkItem(WalkKind.GrammarBody, goal.Arguments[0], module));
                return;
            case CompoundTerm goal when goal.Name == "\\+" && goal.Arity == 1:
                pending.Push(new WalkItem(WalkKind.GrammarBody, goal.Arguments[0], module));
                return;
            case CompoundTerm { Name: "call", Arity: 1 } call:
                pending.Push(new WalkItem(WalkKind.Closure, call.Arguments[0], module, ExtraArguments: 2));
                return;
            case CompoundTerm { Name: "phrase", Arity: 1 } phrase:
                pending.Push(new WalkItem(WalkKind.Nonterminal, phrase.Arguments[0], module));
                return;
            case CompoundTerm nonterminal:
                CheckNonterminalCall(nonterminal, module, model, fileName, diagnostics);
                return;
        }
    }

    private static void StepNonterminal(
        SyntaxTerm term,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics,
        Stack<WalkItem> pending
    )
    {
        switch (term)
        {
            case VariableTerm:
                return;
            case AtomTerm atom:
                CheckNonterminalCall(atom, module, model, fileName, diagnostics);
                return;
            case CompoundTerm { Name: ":", Arity: 2 } qualified when qualified.Arguments[0] is AtomTerm target:
                pending.Push(new WalkItem(WalkKind.Nonterminal, qualified.Arguments[1], target.Name));
                return;
            case CompoundTerm compound:
                CheckNonterminalCall(compound, module, model, fileName, diagnostics);
                return;
        }
    }

    private enum WalkKind : byte
    {
        Goal,
        GrammarBody,
        Closure,
        Nonterminal,
    }

    private readonly record struct WalkItem(WalkKind Kind, SyntaxTerm Term, string Module, int ExtraArguments = 0);

    private static void CheckOrdinaryCall(
        SyntaxTerm site,
        PredicateIndicator predicate,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics,
        bool allowTrivialFailure = true
    )
    {
        var resolution = model.Resolve(module, predicate);
        if (!resolution.Known)
        {
            diagnostics.Add(
                Warning(
                    LintDiagnosticIds.UndefinedPredicate,
                    $"Predicate {module}:{LintSyntax.Display(predicate)} is not defined in the supplied program.",
                    site.Span,
                    fileName
                )
            );
            return;
        }

        if (resolution.Module is { } target)
        {
            if (model.IsNonterminal(target, predicate) && !model.IsOrdinary(target, predicate))
            {
                diagnostics.Add(
                    Warning(
                        LintDiagnosticIds.PredicateNonterminalMismatch,
                        $"Predicate {LintSyntax.Display(predicate)} is called as an ordinary predicate, but only a nonterminal with the corresponding arity is defined.",
                        site.Span,
                        fileName
                    )
                );
                return;
            }

            if (allowTrivialFailure)
            {
                PrologTrivialFailureLinter.CheckCall(site, predicate, target, model, fileName, diagnostics);
            }
        }
    }

    private static void CheckNonterminalCall(
        SyntaxTerm site,
        string module,
        PrologLintProgramModel model,
        string fileName,
        List<Diagnostic> diagnostics
    )
    {
        if (!TrySourceIndicator(site, out var sourceIndicator))
        {
            return;
        }

        PredicateIndicator compiled = new(sourceIndicator.Name, sourceIndicator.Arity + 2);
        var resolution = model.Resolve(module, compiled);
        if (resolution.Module is { } target && model.IsNonterminal(target, compiled))
        {
            return;
        }

        var ordinary = model.Resolve(module, sourceIndicator);
        if (ordinary.Module is { } ordinaryModule && model.IsOrdinary(ordinaryModule, sourceIndicator))
        {
            diagnostics.Add(
                Warning(
                    LintDiagnosticIds.PredicateNonterminalMismatch,
                    $"Nonterminal {LintSyntax.Display(sourceIndicator, nonterminal: true)} is called here, but only an ordinary predicate with that source arity is defined.",
                    site.Span,
                    fileName
                )
            );
            return;
        }

        if (!resolution.Known && !ordinary.Known)
        {
            diagnostics.Add(
                Warning(
                    LintDiagnosticIds.UndefinedPredicate,
                    $"Nonterminal {module}:{sourceIndicator.Name}//{sourceIndicator.Arity} is not defined in the supplied program.",
                    site.Span,
                    fileName
                )
            );
        }
    }

    private static bool TrySourceIndicator(SyntaxTerm term, out PredicateIndicator indicator)
    {
        indicator = term switch
        {
            AtomTerm atom => new PredicateIndicator(atom.Name, 0),
            CompoundTerm compound => new PredicateIndicator(compound.Name, compound.Arity),
            _ => default,
        };
        return term is AtomTerm or CompoundTerm;
    }

    private static Diagnostic Warning(string id, string message, SourceSpan span, string? fileName) =>
        new(id, DiagnosticSeverity.Warning, message, span, fileName);
}
