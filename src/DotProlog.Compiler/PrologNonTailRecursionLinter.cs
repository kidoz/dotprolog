using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Reports opt-in direct self-calls outside compiler tail positions.</summary>
internal static class PrologNonTailRecursionLinter
{
    internal static void Analyze(
        IReadOnlyList<SyntaxTerm> clauses,
        string? fileName,
        PrologLintOptions? options,
        List<Diagnostic> diagnostics
    )
    {
        if (options?.Enables(LintDiagnosticIds.PossibleNonTailRecursion) != true)
        {
            return;
        }

        var module = ModuleTable.UserModule;
        foreach (var clause in clauses)
        {
            if (clause is CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm directive] })
            {
                module = NextModule(directive, module);
                continue;
            }

            AnalyzeClause(clause, module, fileName, diagnostics);
        }
    }

    internal static void Analyze(PrologLintProgramModel model, PrologLintOptions? options, List<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(diagnostics);

        if (options?.Enables(LintDiagnosticIds.PossibleNonTailRecursion) != true)
        {
            return;
        }

        foreach (var clause in model.Clauses)
        {
            AnalyzeClause(clause.Clause, clause.Module, clause.Source.FileName, diagnostics);
        }
    }

    private static string NextModule(CompoundTerm directive, string module) =>
        (directive.Name, directive.Arity, directive.Arguments[0]) switch
        {
            ("module", 1 or 2, AtomTerm name) => name.Name,
            ("body", 1, AtomTerm name) => name.Name,
            ("end_module" or "end_body", 1, _) => ModuleTable.UserModule,
            _ => module,
        };

    private static void AnalyzeClause(SyntaxTerm clause, string module, string? fileName, List<Diagnostic> diagnostics)
    {
        var grammar = clause is CompoundTerm { Name: "-->", Arity: 2 };
        if (
            clause is not CompoundTerm { Name: ":-" or "-->", Arity: 2 } rule
            || !LintSyntax.TryPredicate(LintSyntax.ClauseHead(rule), grammar, out var indicator)
        )
        {
            return;
        }

        var sourceIndicator = grammar ? new PredicateIndicator(indicator.Name, indicator.Arity - 2) : indicator;
        AnalyzeGoals(rule.Arguments[1], module, module, sourceIndicator, grammar, isTail: true, fileName, diagnostics);
    }

    private static void AnalyzeGoals(
        SyntaxTerm root,
        string initialModule,
        string definitionModule,
        PredicateIndicator self,
        bool initialGrammar,
        bool isTail,
        string? fileName,
        List<Diagnostic> diagnostics
    )
    {
        Stack<GoalWork> pending = new();
        pending.Push(new GoalWork(root, initialModule, initialGrammar, isTail));

        while (pending.TryPop(out var work))
        {
            var goal = work.Goal;
            var module = work.Module;
            var grammar = work.Grammar;
            var inTail = work.IsTail;

            switch (goal)
            {
                case AtomTerm atom when atom.Name != "!":
                    CheckSelfCall(
                        atom,
                        new PredicateIndicator(atom.Name, 0),
                        module,
                        definitionModule,
                        self,
                        grammar,
                        inTail,
                        fileName,
                        diagnostics
                    );
                    break;
                case CompoundTerm { Name: ":", Arity: 2 } qualified when qualified.Arguments[0] is AtomTerm target:
                    pending.Push(new GoalWork(qualified.Arguments[1], target.Name, grammar, inTail));
                    break;
                case CompoundTerm { Name: "{}", Arity: 1 } ordinary when grammar:
                    pending.Push(new GoalWork(ordinary.Arguments[0], module, Grammar: false, inTail));
                    break;
                case CompoundTerm { Name: ",", Arity: 2 } conjunction:
                    pending.Push(new GoalWork(conjunction.Arguments[1], module, grammar, inTail));
                    pending.Push(new GoalWork(conjunction.Arguments[0], module, grammar, IsTail: false));
                    break;
                case CompoundTerm { Name: ";", Arity: 2 } disjunction:
                    pending.Push(new GoalWork(disjunction.Arguments[1], module, grammar, inTail));
                    if (disjunction.Arguments[0] is CompoundTerm { Name: "->" or "*->", Arity: 2 } ifConditional)
                    {
                        pending.Push(new GoalWork(ifConditional.Arguments[1], module, grammar, inTail));
                        pending.Push(new GoalWork(ifConditional.Arguments[0], module, grammar, IsTail: false));
                    }
                    else
                    {
                        pending.Push(new GoalWork(disjunction.Arguments[0], module, grammar, inTail));
                    }

                    break;
                case CompoundTerm { Name: "->" or "*->", Arity: 2 } conditional:
                    pending.Push(new GoalWork(conditional.Arguments[1], module, grammar, inTail));
                    pending.Push(new GoalWork(conditional.Arguments[0], module, grammar, IsTail: false));
                    break;
                case CompoundTerm { Name: "\\+" or "call" }:
                case CompoundTerm { Name: "phrase", Arity: 1 } when grammar:
                case CompoundTerm { Name: ".", Arity: 2 } when grammar:
                    break;
                case CompoundTerm compound:
                    CheckSelfCall(
                        compound,
                        new PredicateIndicator(compound.Name, compound.Arity),
                        module,
                        definitionModule,
                        self,
                        grammar,
                        inTail,
                        fileName,
                        diagnostics
                    );
                    break;
            }
        }
    }

    private readonly record struct GoalWork(SyntaxTerm Goal, string Module, bool Grammar, bool IsTail);

    private static void CheckSelfCall(
        SyntaxTerm site,
        PredicateIndicator called,
        string module,
        string definitionModule,
        PredicateIndicator self,
        bool grammar,
        bool isTail,
        string? fileName,
        List<Diagnostic> diagnostics
    )
    {
        if (isTail || called != self || module != definitionModule)
        {
            return;
        }

        diagnostics.Add(
            new Diagnostic(
                LintDiagnosticIds.PossibleNonTailRecursion,
                DiagnosticSeverity.Warning,
                $"Direct self-call to {(grammar ? "nonterminal" : "predicate")} {Display(self, grammar)} is not in a tail position; remaining control flow prevents last-call optimization.",
                site.Span,
                fileName
            )
        );
    }

    private static string Display(PredicateIndicator indicator, bool grammar) =>
        grammar ? $"{indicator.Name}//{indicator.Arity}" : LintSyntax.Display(indicator);
}
