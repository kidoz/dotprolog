using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Predicates whose clauses change while the program runs, and the logical update view that fixes
/// what a goal already in progress can see.
/// </summary>
public sealed class DynamicPredicateTests
{
    private const string Declared = """
        :- dynamic p/1.

        p(1).
        p(2).
        """;

    [Fact]
    public void AssertzAddsAClauseAtTheEnd()
    {
        Assert.Equal(
            "[1,2,3]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((assertz(p(3)), findall(X, p(X), L), write(L), nl)).")
        );
    }

    [Fact]
    public void AssertaAddsAClauseAtTheFront()
    {
        Assert.Equal(
            "[0,1,2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((asserta(p(0)), findall(X, p(X), L), write(L), nl)).")
        );
    }

    [Fact]
    public void AssertingToAnUndeclaredPredicateCreatesIt()
    {
        Assert.Equal(
            "[a,b]\n",
            PrologTestHost.RunGoal("assertz(fresh(a)), assertz(fresh(b)), findall(X, fresh(X), L), write(L), nl")
        );
    }

    [Fact]
    public void AssertsARuleWithABody()
    {
        Assert.Equal("yes\n", PrologTestHost.RunGoal("assertz((big(N) :- N > 5)), big(9), write(yes), nl"));
    }

    [Fact]
    public void ConsultedVariableGoalsHaveTheIsoClauseRepresentation()
    {
        var output = PrologTestHost.Run(
            """
            :- dynamic legs/2.

            legs(A, 7) :- A, call(A).

            :- initialization((clause(legs(C, 7), Body), Body == (call(C), call(C)), write(yes), nl)).
            """
        );

        Assert.Equal("yes\n", output);
    }

    [Fact]
    public void AssertedVariableGoalsHaveTheIsoClauseRepresentation()
    {
        Assert.Equal(
            "yes\n",
            PrologTestHost.RunGoal(
                "assertz((p(X) :- X, call(X))), clause(p(Y), Body), Body == (call(Y), call(Y)), write(yes), nl"
            )
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void AssertedNegationRetainsItsArgumentUntilExecution(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.True(engine.Query(@"assertz((deny(G) :- \+ G)), clause(deny(V), B), B == (\+ V), var(V)").Prove());
        Assert.True(engine.Query(@"deny(fail), \+ deny(true)").Prove());
        Assert.True(engine.Query(@"retract((deny(X) :- Removed)), Removed == (\+ X), var(X)").Prove());
        Assert.True(engine.Query(@"asserta((bad :- \+ 4))").Prove());
        Assert.True(engine.Query("catch((bad, fail), error(type_error(callable, 4), _), true)").Prove());
        Assert.True(engine.Query(@"retract((bad :- \+ 4))").Prove());
    }

    [Fact]
    public void RetractMatchesTheIsoVariableGoalRepresentation()
    {
        Assert.Equal(
            "gone\n",
            PrologTestHost.RunGoal(
                "assertz((variable_goal(X) :- X)), retract((variable_goal(Y) :- Body)), "
                    + "Body == call(Y), \\+ clause(variable_goal(_), _), write(gone), nl"
            )
        );
    }

    [Fact]
    public void RetractRemovesTheFirstMatchingClause()
    {
        Assert.Equal(
            "[2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((retract(p(1)), findall(X, p(X), L), write(L), nl)).")
        );
    }

    [Fact]
    public void RetractFailsWhenNothingMatches()
    {
        Assert.Equal("yes", PrologTestHost.Run($"{Declared}\n:- initialization((\\+ retract(p(99)), write(yes))).")); // no clause p(99)
    }

    [Fact]
    public void RetractMatchesARuleByHeadAndBody()
    {
        Assert.Equal(
            "gone\n",
            PrologTestHost.RunGoal("assertz((r(X) :- X > 1)), retract((r(Y) :- Y > 1)), \\+ r(5), write(gone), nl")
        );
    }

    [Fact]
    public void RetractAllRemovesEveryMatchingClause()
    {
        Assert.Equal(
            "[]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((retractall(p(_)), findall(X, p(X), L), write(L), nl)).")
        );
    }

    [Fact]
    public void RetractAllKeepsClausesThatDoNotMatch()
    {
        Assert.Equal(
            "[2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((retractall(p(1)), findall(X, p(X), L), write(L), nl)).")
        );
    }

    [Fact]
    public void RetractAllOnAnUnknownPredicateRaisesAndDoesNotDefineIt()
    {
        Assert.Equal(
            "existence_error(procedure,unheard/1)absent\n",
            PrologTestHost.RunGoal(
                "catch(retractall(unheard(_)), error(E, _), write(E)), "
                    + "(current_predicate(unheard/1) -> write(present) ; write(absent)), nl"
            )
        );
    }

    [Fact]
    public void AbolishRemovesTheProcedureDefinition()
    {
        Assert.Equal(
            "gone\n",
            PrologTestHost.Run(
                $"{Declared}\n"
                    + ":- initialization((abolish(p/1), \\+ current_predicate(p/1), "
                    + "catch(p(_), error(existence_error(procedure, p/1), _), write(gone)), nl))."
            )
        );
    }

    [Fact]
    public void ADeclaredPredicateWithNoClausesFailsRatherThanErroring()
    {
        Assert.Equal("yes\n", PrologTestHost.Run(":- dynamic empty/1.\n:- initialization((\\+ empty(_), write(yes), nl))."));
    }

    [Fact]
    public void ModifyingAStaticPredicateIsAPermissionError()
    {
        var output = PrologTestHost.Run(
            """
            fixed(1).

            :- initialization(catch(assertz(fixed(2)), error(E, _), (write(E), nl))).
            """
        );

        Assert.Equal("permission_error(modify,static_procedure,fixed/1)\n", output);
    }

    [Theory]
    [InlineData("retract(fixed(_))")]
    [InlineData("retractall(fixed(_))")]
    public void RemovingAStaticPredicateIsAPermissionError(string goal)
    {
        var output = PrologTestHost.Run(
            $"""
            fixed(1).

            :- initialization(catch({goal}, error(E, _), write(E))).
            """
        );

        Assert.Equal("permission_error(modify,static_procedure,fixed/1)", output);
    }

    [Fact]
    public void AGoalDoesNotSeeClausesAssertedAfterItStarted()
    {
        // The logical update view: p(X) is fixed to the clauses that existed when it was called.
        Assert.Equal(
            "[1,2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((findall(X, (p(X), assertz(p(9))), L), write(L), nl)).")
        );
    }

    [Fact]
    public void ClausesAssertedDuringAGoalAreVisibleToTheNextOne()
    {
        var output = PrologTestHost.Run(
            $"""
            {Declared}

            :- initialization((
                   findall(X, (p(X), assertz(p(9))), _),
                   findall(Y, p(Y), L),
                   write(L), nl
               )).
            """
        );

        Assert.Equal("[1,2,9,9]\n", output);
    }

    [Fact]
    public void AGoalStillSeesClausesRetractedAfterItStarted()
    {
        // p(2) is retracted while p(X) is iterating, but the call began before that, so it is reached.
        Assert.Equal(
            "[1,2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((findall(X, (p(X), retractall(p(2))), L), write(L), nl)).")
        );
    }

    [Fact]
    public void RetractDoesNotSeeClausesAssertedAfterItStarted()
    {
        // The logical update view again: p(99) is asserted mid-enumeration, so retract(p(X))
        // must never reach it, even though 99 > 50 would succeed.
        Assert.Equal(
            "no\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((\\+ (retract(p(X)), assertz(p(99)), X > 50), write(no), nl)).")
        );
    }

    [Fact]
    public void AssertaBetweenRetractSolutionsDoesNotDisturbTheEnumeration()
    {
        Assert.Equal(
            "[1,2]\n",
            PrologTestHost.Run($"{Declared}\n:- initialization((findall(X, (retract(p(X)), asserta(p(0))), L), write(L), nl)).")
        );
    }

    [Fact]
    public void ClauseDoesNotSeeClausesAssertedAfterItStarted()
    {
        Assert.Equal(
            "no\n",
            PrologTestHost.Run(
                $"{Declared}\n:- initialization((\\+ (clause(p(X), true), assertz(p(99)), X > 50), write(no), nl))."
            )
        );
    }

    [Fact]
    public void AssertaBetweenClauseSolutionsDoesNotDisturbTheEnumeration()
    {
        Assert.Equal(
            "[1,2]\n",
            PrologTestHost.Run(
                $"{Declared}\n:- initialization((findall(X, (clause(p(X), true), asserta(p(0))), L), write(L), nl))."
            )
        );
    }

    [Fact]
    public void AssertedClausesBacktrackLikeCompiledOnes()
    {
        Assert.Equal("2\n", PrologTestHost.RunGoal("assertz(q(1)), assertz(q(2)), assertz(q(3)), q(X), X > 1, write(X), nl"));
    }

    [Fact]
    public void CutInsideAnAssertedRuleWorks()
    {
        Assert.Equal(
            "1\n",
            PrologTestHost.RunGoal("assertz(s(1)), assertz(s(2)), assertz((firsts(X) :- s(X), !)), firsts(Y), write(Y), nl")
        );
    }

    [Theory]
    [InlineData("asserta((call(_) :- true))", "permission_error(modify,static_procedure,call/1)")]
    [InlineData("assertz((','(_, _) :- true))", "permission_error(modify,static_procedure,(,)/2)")]
    [InlineData("abolish((;)/2)", "permission_error(modify,static_procedure,(;)/2)")]
    [InlineData("retractall('->'(_, _))", "permission_error(modify,static_procedure,(->)/2)")]
    [InlineData("retract('\\\\+'(_))", "permission_error(modify,static_procedure,(\\+)/1)")]
    [InlineData("clause(call(_), _)", "permission_error(access,private_procedure,call/1)")]
    [InlineData("clause((_; _), _)", "permission_error(access,private_procedure,(;)/2)")]
    public void ControlProceduresAreStaticAndPrivate(string goal, string expected)
    {
        Assert.Equal(expected, PrologTestHost.RunGoal($"catch(({goal}), error(E, _), write(E))"));
    }

    [Theory]
    [InlineData("asserta")]
    [InlineData("assertz")]
    public void AssertionRejectsNestedNonCallableBodiesWithoutDefiningThePredicate(string assertion)
    {
        var output = PrologTestHost.RunGoal(
            $"Body = (true, 4), catch({assertion}((nested_invalid :- Body)), "
                + "error(type_error(callable, Culprit), _), Culprit == Body), "
                + "\\+ current_predicate(nested_invalid/0), write(ok)"
        );

        Assert.Equal("ok", output);
    }

    [Fact]
    public void AssertionValidatesARuntimeBuiltNestedControlBody()
    {
        var output = PrologTestHost.RunGoal(
            "Body = (fail ; (true, 4)), Clause = (nested_invalid :- Body), "
                + "catch(assertz(Clause), error(type_error(callable, Culprit), _), Culprit == Body), "
                + "\\+ current_predicate(nested_invalid/0), write(ok)"
        );

        Assert.Equal("ok", output);
    }
}
