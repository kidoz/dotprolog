using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>Interactions between core predicates, module resolution and grammar expansion.</summary>
public sealed class IsoRecheckTests
{
    private const string Interface = """
        :- module(other).
        :- end_module(other).

        """;

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void PredicateIndicatorsValidateTheWholePatternAndKeepTheInitialAnswers(PrologLanguageMode mode, bool modules)
    {
        Run(
            mode,
            (modules ? Interface : "")
                + """
                :- dynamic(sample/1).
                :- dynamic(sample/2).
                sample(_).
                sample(_, _).
                invalid(PI) :- catch((current_predicate(PI), fail), error(type_error(predicate_indicator, PI), _), true).
                change(1) :- abolish(sample/2), assertz(sample(a,b,c)).
                change(2) :- abolish(sample/1), assertz(sample(a,b,c)).
                check :-
                    invalid(4/1), invalid(p/(-1)), invalid(p/a), invalid(p/(-99999999999999999999999)),
                    \+ current_predicate(p/99999999999999999999999),
                    \+ current_predicate(X/X), var(X),
                    findall(A, (current_predicate(sample/A), (current_predicate(sample/3) -> true ; change(A))), Answers),
                    sort(Answers, [1,2]), Answers = [_,_],
                    findall(A, current_predicate(sample/A), Now), Now = [_,_], current_predicate(sample/3).
                """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InspectionAndExportAreIndependent(PrologLanguageMode mode)
    {
        Run(
            mode,
            Interface
                + """
                :- dynamic(local/1).
                check :-
                    predicate_property(local(_), public), \+ predicate_property(local(_), private),
                    \+ predicate_property(local(_), exported),
                    predicate_property(var(_), private), predicate_property(var(_), built_in),
                    predicate_property(var(_), static), \+ predicate_property(var(_), defined_in(_)),
                    predicate_property(true, private), predicate_property(true, static),
                    \+ predicate_property(true, built_in), \+ predicate_property(true, public).
                """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void QuantifiedGoalsAreCheckedWithoutBindingTheInnerVariable(PrologLanguageMode mode, bool modules)
    {
        Run(
            mode,
            (modules ? Interface : "")
                + """
                check :-
                    catch((bagof(X, _^_^G, _), fail), error(instantiation_error, _), true), var(G),
                    catch((setof(X, _^G, _), fail), error(instantiation_error, _), true), var(G),
                    bagof(X, Y^((X=Y, Y=a) ; (X=Y, Y=b)), [a,b]),
                    setof(X, Y^(X=Y, Y=a), [a]).
                """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void PhraseChecksItsInputAndDefersNegationUntilExecution(PrologLanguageMode mode, bool modules)
    {
        Run(
            mode,
            (modules ? Interface : "")
                + """
                token --> [a].
                delayed --> {T = []}, \+ [a|T].
                check :-
                    phrase([a], [a]), phrase(token, [a], []), phrase(delayed, []),
                    phrase([a], [a|Tail], Tail), var(Tail),
                    catch((phrase([], bad), fail), error(type_error(list,bad), _), true),
                    catch((phrase([], bad, []), fail), error(type_error(list,bad), _), true),
                    phrase(({T=[]}, \+ [a|T]), [], []),
                    \+ phrase(({fail}, \+ [a|_]), [], []),
                    catch((phrase(\+ [a|_], [], []), fail), error(instantiation_error, _), true).
                """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void GrammarCallsResolveLocalNonterminalsAndBracedGoalsInTheCaller(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            :- module(grammar).
            :- export(check/0).
            :- end_module(grammar).
            :- body(grammar).
            token --> [a].
            local.
            check :- phrase(({local}, token, \+ token), [a]), G = phrase(token, [a]), call(G).
            :- end_body(grammar).
            check :- grammar:check, grammar:phrase(token, [a], []).
            """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void NestedQualificationPreservesTheMetaArgumentAndSelectsTheInnerModule(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            :- module(inner).
            :- export(tag/1).
            :- end_module(inner).
            :- module(outer).
            :- export(tag/1).
            :- metapredicate(inspect(:,*)).
            :- end_module(outer).
            :- body(inner).
            tag(inner).
            :- end_body(inner).
            :- body(outer).
            tag(outer).
            inspect(Goal, Goal) :- call(Goal).
            :- end_body(outer).
            check :-
                outer:inspect(outer:inner:tag(X), Seen),
                X == inner, Seen == outer:inner:tag(inner),
                Goal = outer:inner:tag(Y), call(outer:inspect(Goal, Again)),
                Y == inner, Again == outer:inner:tag(inner).
            """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void EmptyBracesCanNameAUserGrammarRule(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            {} --> [mark].
            consume --> {}.
            check :-
                phrase({}, [mark,tail], [tail]), \+ phrase({}, []),
                phrase(consume, [mark]), \+ phrase(consume, []).
            """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void LiteralGoalsInClausesAndGrammarBracesRaiseOnlyWhenReached(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            ordinary :- 42.
            guarded :- fail, 42.
            invoke(G) :- G.
            braced --> [token], {42}.
            guarded_rule --> {fail}, {42}.
            invoke_rule(G) --> {G}.
            explicit_call --> {call(42)}.
            raises(Goal) :-
                catch((call(Goal), fail), error(type_error(callable, Culprit), _), true),
                Culprit == 42.
            check :-
                raises(ordinary), \+ guarded,
                raises(phrase(braced, [token])), \+ phrase(braced, []),
                \+ phrase(guarded_rule, []), raises(phrase(explicit_call, [])),
                invoke(true), phrase(invoke_rule(true), []),
                raises(invoke(42)), raises(phrase(invoke_rule(42), [])).
            """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void PhraseDistinguishesFailedExpansionFromAnInvalidExpandedGoal(PrologLanguageMode mode)
    {
        const string source = """
            check :-
                catch((phrase(({write(unexpected)}, 17), [], []), fail),
                      error(type_error(callable, Bare), _), true),
                Bare == 17,
                catch((phrase(({write(unexpected)}, {17}), [], []), fail),
                      error(type_error(callable, Expanded), _), true),
                nonvar(Expanded), Expanded = ((write(unexpected), []=Mid), 17, Next=Rest),
                var(Mid), Mid == Next, var(Rest), Mid \== Rest.
            """;
        Run(mode, source);
        Run(mode, Interface + source);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void PhraseReportsTheLogicalExpansionBeforeModuleLookup(PrologLanguageMode mode)
    {
        const string source = """
            check :-
                catch((phrase((\+ [q], {17}), [x], rejected), fail),
                      error(type_error(callable, G), _), true),
                nonvar(G), G = ((\+ phrase([q], [x], Ignored), Left=Mid), 17, Next=Rest),
                Left == [x], var(Ignored), var(Mid), Mid == Next, var(Rest),
                Ignored \== Mid, Ignored \== Rest, Mid \== Rest,
                catch((phrase(({other:write(unexpected)}, {17}), []), fail),
                      error(type_error(callable, Explicit), _), true),
                nonvar(Explicit), Explicit = ((other:write(unexpected), []=A), 17, B=C),
                var(A), A == B, var(C), A \== C.
            """;
        Run(mode, source);
        Run(mode, Interface + source);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void PhraseValidatesTheInputBeforeExpandingANonvariableBody(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            check :-
                catch((phrase(_, bad), fail), error(instantiation_error, _), true),
                catch((phrase(17, bad, []), fail), error(type_error(list,bad), _), true),
                catch((phrase([a|_], bad), fail), error(type_error(list,bad), _), true),
                Cycle = [a|Cycle],
                catch((phrase([], Cycle), fail), error(type_error(list,Input), _), true), Input == Cycle,
                catch((phrase(Cycle, [], _), fail), error(type_error(list,Body), _), true), Body == Cycle,
                phrase([a], [a|Tail], Rest), var(Tail), Tail == Rest.
            """
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void PhraseUnifiesTheRemainderOnlyAfterTheGrammarSucceeds(PrologLanguageMode mode)
    {
        Run(
            mode,
            """
            check :-
                \+ phrase([], [], bad),
                phrase([], [token|Tail], [token|end]), Tail == end,
                catch((phrase({throw(entered)}, [], bad), fail), entered, true).
            """
        );
    }

    private static void Run(PrologLanguageMode mode, string source)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode)
        {
            Output = output,
            Limits = new MachineLimits { MaxHeapCells = 100_000 },
        };
        var loaded = engine.ConsultText(source + "\n:- initialization((check, write(ok))).\n", "iso-recheck.pl");
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }
}
