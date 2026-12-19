using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Disjunction, if-then-else, soft cut, and negation, compiled in place inside a clause body — plus
/// the cut-scoping rules that make them behave like ISO expects.
/// </summary>
public sealed class ControlConstructTests
{
    [Theory]
    [InlineData("choose(X), true", "[a,b]")]
    [InlineData("(choose(X), true), true", "[a,b]")]
    [InlineData("true, choose(X), true", "[a,b]")]
    [InlineData("choose(X), (true, true)", "[a,b]")]
    [InlineData("(true, choose(X)), true", "[a,b]")]
    [InlineData("(choose(X); X = c), true", "[a,b,c]")]
    [InlineData("(choose(X), !), true", "[a]")]
    [InlineData("(true -> choose(X), true; fail), true", "[a,b]")]
    [InlineData("(fail -> fail; true), choose(X), true", "[a,b]")]
    [InlineData("\\+ (fail, true), choose(X), true", "[a,b]")]
    public void TrailingTruePreservesConjunctionSolutionsAndCutScope(string body, string expected)
    {
        var output = PrologTestHost.Run(
            $"""
            choose(a).
            choose(b).
            p(X) :- {body}.
            :- initialization((findall(X, p(X), Xs), write(Xs))).
            """
        );

        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("true, true")]
    [InlineData("(true, true), true")]
    public void EmptyConjunctionBranchesContinueIntoFollowingGoals(string body)
    {
        Assert.Equal("after", PrologTestHost.RunGoal($"({body}; fail), write(after)"));
        Assert.Equal("after", PrologTestHost.Run($"p :- {body}.\n:- initialization((p, write(after)))."));
    }

    [Fact]
    public void DisjunctionTakesTheFirstBranchThatSucceeds()
    {
        Assert.Equal("1\n", PrologTestHost.RunGoal("( X = 1 ; X = 2 ), write(X), nl"));
    }

    [Fact]
    public void DisjunctionBacktracksIntoItsSecondBranch()
    {
        Assert.Equal("2\n", PrologTestHost.RunGoal("( X = 1 ; X = 2 ), X = 2, write(X), nl"));
    }

    [Fact]
    public void DisjunctionChainsMoreThanTwoBranches()
    {
        Assert.Equal("3\n", PrologTestHost.RunGoal("( X = 1 ; X = 2 ; X = 3 ), X = 3, write(X), nl"));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void WideFailedBranchLeavesFreshVariablesForNestedAlternatives(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var variables = string.Join(",", Enumerable.Range(1, 64).Select(i => $"V{i}"));
        var values = string.Join(",", Enumerable.Repeat("bound", 64));
        engine.ConsultOrThrow(
            $$"""
            pick(Result) :-
                ( row({{variables}}) = row({{values}}), fail
                ; (V1 = a ; V1 = b), (var(V32) -> V64 = ok ; V64 = stale)
                ; V1 = c, V64 = last
                ),
                Result = pair(V1, V64).

            """,
            "wide.pl"
        );

        Assert.True(engine.Query("findall(R, pick(R), L), L == [pair(a,ok),pair(b,ok),pair(c,last)]").Prove());
    }

    [Fact]
    public void NestedSoftCutAndItsReplacementResumeAtTheSameContinuation()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            pick(Result) :-
                ( X = first
                ; (fail *-> Y = lost ; true *-> Y = inline ; Y = fallback), X = inner(Y)
                ; X = last
                ),
                Result = seen(X).

            """,
            "choice.pl"
        );
        Assert.True(engine.Query("findall(R, pick(R), L), L == [seen(first),seen(inner(inline)),seen(last)]").Prove());

        engine.ConsultOrThrow("'*->'(true, X = inline) :- X = replacement.\n", "replacement.pl");
        const string expected = "[seen(first),seen(inner(replacement)),seen(inner(fallback)),seen(last)]";
        Assert.True(engine.Query($"findall(R, pick(R), L), L == {expected}").Prove());
    }

    [Theory]
    [InlineData(10, "big")]
    [InlineData(1, "small")]
    public void IfThenElseCommitsToTheBranchTheConditionSelects(int input, string expected)
    {
        var output = PrologTestHost.Run(
            $"""
            classify(X, R) :- ( X > 5 -> R = big ; R = small ).

            :- initialization((classify({input}, R), write(R), nl)).
            """
        );

        Assert.Equal($"{expected}\n", output);
    }

    [Fact]
    public void IfThenElseCommitsToTheFirstSolutionOfItsCondition()
    {
        var output = PrologTestHost.Run(
            """
            q(1).
            q(2).

            pick(R) :- ( q(R) -> true ; R = none ).

            :- initialization((pick(R), write(R), nl)).
            """
        );

        Assert.Equal("1\n", output);
    }

    [Fact]
    public void IfThenWithoutAnElseFailsWhenItsConditionFails()
    {
        (var result, var output, _) = PrologTestHost.Execute(":- initialization(( fail -> write(then) )).");

        Assert.Equal(RunResult.Success, result);
        Assert.Equal("Warning: initialization goal failed.\n", output);
    }

    [Fact]
    public void CutInsideAConditionIsLocalToThatCondition()
    {
        // ISO 7.8.7: '->' is opaque to a cut in its condition. The cut must prune only what the
        // condition created, so the else branch is still reachable when the condition then fails.
        Assert.Equal("else\n", PrologTestHost.RunGoal("( ( !, fail ) -> write(then) ; write(else) ), nl"));
    }

    [Fact]
    public void ACutInTheLeftBranchOfADisjunctionPrunesTheRightOne()
    {
        // The cut is transparent to ;/2, so it removes the alternative and the whole goal fails.
        var output = PrologTestHost.Run(
            """
            p :- ( !, fail ; true ).

            :- initialization(( p -> write(succeeded) ; write(failed) )).
            """
        );

        Assert.Equal("failed", output);
    }

    [Fact]
    public void TheSameDisjunctionFailsWhenItIsMetaCalled() =>
        Assert.Equal("failed", PrologTestHost.RunGoal("( call(( !, fail ; true )) -> write(succeeded) ; write(failed) )"));

    [Fact]
    public void CutInsideAConditionStillPrunesTheConditionsOwnAlternatives()
    {
        var output = PrologTestHost.Run(
            """
            q(1).
            q(2).

            pick(R) :- ( q(R), ! -> true ; R = none ).

            :- initialization((pick(R), write(R), nl)).
            """
        );

        Assert.Equal("1\n", output);
    }

    [Fact]
    public void CutInsideABranchIsTransparentAndPrunesTheWholeClause()
    {
        var output = PrologTestHost.Run(
            """
            p(1).
            p(2).

            committed(R) :- p(R), ( true -> ! ; true ).
            open(R) :- p(R), ( true -> true ; true ).

            :- initialization(( \+ ( committed(R), R = 2 ), open(S), S = 2, write(S), nl )).
            """
        );

        Assert.Equal("2\n", output);
    }

    [Fact]
    public void SoftCutKeepsEverySolutionOfItsCondition()
    {
        var output = PrologTestHost.Run(
            """
            q(1).
            q(2).

            pick(R) :- ( q(R) *-> true ; R = none ).

            :- initialization((pick(R), R = 2, write(R), nl)).
            """
        );

        Assert.Equal("2\n", output);
    }

    [Fact]
    public void SoftCutRunsItsElseBranchWhenTheConditionHasNoSolution()
    {
        Assert.Equal("none\n", PrologTestHost.RunGoal("( fail *-> R = some ; R = none ), write(R), nl"));
    }

    [Fact]
    public void SoftCutDoesNotRunItsElseBranchAfterTheConditionSucceeded()
    {
        // Backtracking past both solutions of q/1 must not fall through to the else branch.
        var output = PrologTestHost.Run(
            """
            q(1).
            q(2).

            pick(R) :- ( q(R) *-> true ; R = none ).

            :- initialization(( \+ ( pick(R), R = none ), write(ok), nl )).
            """
        );

        Assert.Equal("ok\n", output);
    }

    [Fact]
    public void NegationSucceedsWhenItsGoalFails()
    {
        Assert.Equal("yes\n", PrologTestHost.RunGoal("\\+ (1 = 2), write(yes), nl"));
    }

    [Fact]
    public void NegationFailsWhenItsGoalSucceeds()
    {
        (var result, var output, _) = PrologTestHost.Execute(":- initialization(( \\+ (1 = 1), write(no) )).");

        Assert.Equal(RunResult.Success, result);
        Assert.Equal("Warning: initialization goal failed.\n", output);
    }

    [Fact]
    public void NegationUndoesTheBindingsItsGoalMade()
    {
        Assert.Equal("unbound\n", PrologTestHost.RunGoal("\\+ \\+ (X = 1), var(X), write(unbound), nl"));
    }

    [Fact]
    public void ControlConstructsNestAndStillReturnFromTheClause()
    {
        var output = PrologTestHost.Run(
            """
            sign(N, R) :- ( N > 0 -> R = positive ; N < 0 -> R = negative ; R = zero ).

            :- initialization(( sign(3, A), sign(-3, B), sign(0, C), write(A/B/C), nl )).
            """
        );

        Assert.Equal("positive/negative/zero\n", output);
    }
}
