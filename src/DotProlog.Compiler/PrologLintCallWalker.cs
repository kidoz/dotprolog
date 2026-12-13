using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Traverses statically visible calls and marks goal shapes that make analysis incomplete.</summary>
internal sealed class PrologLintCallWalker
{
    private readonly PrologLintProgramModel _model;
    private readonly PrologLanguageMode? _mode;
    private readonly Action<PredicateIndicator, string, bool> _ordinaryCall;
    private readonly Action<PredicateIndicator, string, bool> _nonterminalCall;

    internal PrologLintCallWalker(
        PrologLintProgramModel model,
        PrologLanguageMode? mode,
        Action<PredicateIndicator, string, bool> ordinaryCall,
        Action<PredicateIndicator, string, bool> nonterminalCall
    )
    {
        _model = model;
        _mode = mode;
        _ordinaryCall = ordinaryCall;
        _nonterminalCall = nonterminalCall;
    }

    internal bool Incomplete { get; private set; }

    internal void WalkGoal(SyntaxTerm term, string module, bool explicitlyQualified = false) =>
        Walk(new WalkItem(WalkKind.Goal, term, module, explicitlyQualified));

    internal void WalkGrammarBody(SyntaxTerm term, string module, bool explicitlyQualified = false) =>
        Walk(new WalkItem(WalkKind.GrammarBody, term, module, explicitlyQualified));

    private void Walk(WalkItem root)
    {
        Stack<WalkItem> pending = new();
        pending.Push(root);

        while (pending.TryPop(out var item))
        {
            switch (item.Kind)
            {
                case WalkKind.Goal:
                    StepGoal(item.Term, item.Module, item.ExplicitlyQualified, pending);
                    break;
                // A phrase argument may qualify a whole grammar body, including a sequence.
                case WalkKind.PhraseBody when item.Term is CompoundTerm { Name: ":", Arguments: [AtomTerm target, var body] }:
                    pending.Push(new WalkItem(WalkKind.PhraseBody, body, target.Name, ExplicitlyQualified: true));
                    break;
                case WalkKind.PhraseBody:
                case WalkKind.GrammarBody:
                    StepGrammarBody(item.Term, item.Module, item.ExplicitlyQualified, pending);
                    break;
                case WalkKind.Closure:
                    StepClosure(item.Term, item.ExtraArguments, item.Module, item.ExplicitlyQualified, pending);
                    break;
            }
        }
    }

    private void StepGoal(SyntaxTerm term, string module, bool explicitlyQualified, Stack<WalkItem> pending)
    {
        switch (term)
        {
            case VariableTerm:
                Incomplete = true;
                return;
            case AtomTerm atom:
                if (atom.Name is not ("!" or "true" or "fail" or "false" or "[]"))
                {
                    _ordinaryCall(new PredicateIndicator(atom.Name, 0), module, explicitlyQualified);
                }

                return;
            case CompoundTerm { Name: ":", Arity: 2 } qualified:
                if (qualified.Arguments[0] is AtomTerm target)
                {
                    pending.Push(new WalkItem(WalkKind.Goal, qualified.Arguments[1], target.Name, ExplicitlyQualified: true));
                }
                else
                {
                    Incomplete = true;
                }

                return;
            case CompoundTerm goal when goal.Arity == 2 && goal.Name is "," or ";" or "|" or "->" or "*->":
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[1], module, explicitlyQualified));
                pending.Push(new WalkItem(WalkKind.Goal, goal.Arguments[0], module, explicitlyQualified));
                return;
            case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                pending.Push(new WalkItem(WalkKind.Goal, negation.Arguments[0], module, explicitlyQualified));
                return;
            case CompoundTerm goal:
                var predicate = new PredicateIndicator(goal.Name, goal.Arity);
                if (ChangesProgramOrLoadsSource(goal) && !_model.Resolve(module, predicate).IsDefined)
                {
                    Incomplete = true;
                    return;
                }

                _ordinaryCall(predicate, module, explicitlyQualified);
                PushMetaArguments(goal, predicate, module, explicitlyQualified, pending);
                return;
        }
    }

    private void StepGrammarBody(SyntaxTerm term, string module, bool explicitlyQualified, Stack<WalkItem> pending)
    {
        switch (term)
        {
            case VariableTerm:
                Incomplete = true;
                return;
            case StringTerm:
                return;
            case CompoundTerm { Name: "{}", Arity: 1 } ordinary:
                pending.Push(new WalkItem(WalkKind.Goal, ordinary.Arguments[0], module, explicitlyQualified));
                return;
            case CompoundTerm { Name: ".", Arity: 2 }:
            case AtomTerm { Name: "!" or "[]" }:
                return;
            case AtomTerm atom:
                _nonterminalCall(new PredicateIndicator(atom.Name, 0), module, explicitlyQualified);
                return;
            case CompoundTerm goal when goal.Arity == 2 && goal.Name is "," or ";" or "|" or "->" or "*->":
                pending.Push(new WalkItem(WalkKind.GrammarBody, goal.Arguments[1], module, explicitlyQualified));
                pending.Push(new WalkItem(WalkKind.GrammarBody, goal.Arguments[0], module, explicitlyQualified));
                return;
            case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                pending.Push(new WalkItem(WalkKind.GrammarBody, negation.Arguments[0], module, explicitlyQualified));
                return;
            case CompoundTerm { Name: "call" or "phrase", Arity: 1 } meta:
                var compiled = new PredicateIndicator(meta.Name, 3);
                if (_model.ResolvesToNonterminal(module, compiled))
                {
                    _nonterminalCall(new PredicateIndicator(meta.Name, 1), module, explicitlyQualified);
                    return;
                }

                _ordinaryCall(compiled, module, explicitlyQualified);
                PushMetaArguments(meta, compiled, module, explicitlyQualified, pending);
                return;
            case CompoundTerm nonterminal:
                _nonterminalCall(new PredicateIndicator(nonterminal.Name, nonterminal.Arity), module, explicitlyQualified);
                return;
            default:
                Incomplete = true;
                return;
        }
    }

    private static bool ChangesProgramOrLoadsSource(CompoundTerm goal) =>
        goal.Name
            is "assert"
                or "asserta"
                or "assertz"
                or "retract"
                or "retractall"
                or "abolish"
                or "consult"
                or "ensure_loaded"
                or "load_files";

    private void PushMetaArguments(
        CompoundTerm goal,
        PredicateIndicator predicate,
        string module,
        bool explicitlyQualified,
        Stack<WalkItem> pending
    )
    {
        if (_model.IsPredefinedPhrase(module, predicate))
        {
            pending.Push(new WalkItem(WalkKind.PhraseBody, goal.Arguments[0], module, explicitlyQualified));
            return;
        }

        var meta = _model.MetaArgumentsOf(module, predicate, _mode);
        if (meta is null)
        {
            return;
        }

        for (var index = goal.Arity - 1; index >= 0; index--)
        {
            if (meta[index] == 0)
            {
                var (argument, qualifier) = _model.GoalArgumentOf(module, predicate, goal.Arguments[index]);
                pending.Push(
                    new WalkItem(WalkKind.Goal, argument, qualifier ?? module, explicitlyQualified || qualifier is not null)
                );
            }
            else if (meta[index] > 0)
            {
                pending.Push(new WalkItem(WalkKind.Closure, goal.Arguments[index], module, explicitlyQualified, meta[index]));
            }
        }
    }

    private void StepClosure(
        SyntaxTerm term,
        int extraArguments,
        string module,
        bool explicitlyQualified,
        Stack<WalkItem> pending
    )
    {
        switch (term)
        {
            case VariableTerm:
                Incomplete = true;
                return;
            case AtomTerm atom:
                _ordinaryCall(new PredicateIndicator(atom.Name, extraArguments), module, explicitlyQualified);
                return;
            case CompoundTerm { Name: ":", Arity: 2 } qualified when qualified.Arguments[0] is AtomTerm target:
                pending.Push(
                    new WalkItem(WalkKind.Closure, qualified.Arguments[1], target.Name, ExplicitlyQualified: true, extraArguments)
                );
                return;
            case CompoundTerm compound:
                _ordinaryCall(
                    new PredicateIndicator(compound.Name, compound.Arity + extraArguments),
                    module,
                    explicitlyQualified
                );
                return;
            default:
                Incomplete = true;
                return;
        }
    }

    private enum WalkKind : byte
    {
        Goal,
        GrammarBody,
        Closure,
        PhraseBody,
    }

    private readonly record struct WalkItem(
        WalkKind Kind,
        SyntaxTerm Term,
        string Module,
        bool ExplicitlyQualified,
        int ExtraArguments = 0
    );
}
