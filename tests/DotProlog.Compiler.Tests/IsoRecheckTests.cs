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
