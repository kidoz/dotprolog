using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// A term a running program builds is not bounded by the reader's depth budget, so lowering such a
/// term through <c>assertz/1</c>, <c>asserta/1</c> and <c>call/1</c> must not recurse once per
/// nesting level: a stack overflow cannot be caught and ends the host process. The walks that stay
/// recursive reject nesting beyond the reader's budget with a catchable resource error instead.
/// </summary>
public sealed class RuntimeTermDepthTests
{
    // Far below the default thread stack, so a walk that recursed per element would overflow here.
    private const int SmallStackBytes = 512 * 1024;
    private const int Budget = TermReader.MaxNestingDepth;

    private const string Nesting = "nest(0, a) :- !.\nnest(N, f(X)) :- M is N - 1, nest(M, X).\n";
    private const string Conjunction = "goals(0, G, G) :- !. goals(N, (true, G), X) :- M is N - 1, goals(M, G, X).\n";
    private const string Disjunction = "alts(0, G, G) :- !. alts(N, (fail ; G), X) :- M is N - 1, alts(M, G, X).\n";
    private const string Branching = "branch(0, G, G) :- !. branch(N, (true -> G), X) :- M is N - 1, branch(M, G, X).\n";
    private const string Ladder =
        "ladder(0, _, fail) :- !.\nladder(N, X, (X == N -> true ; G)) :- M is N - 1, ladder(M, X, G).\n";

    [Theory]
    [InlineData(20_000)]
    [InlineData(400_000)]
    public void AssertingAClauseThatHoldsALongListDoesNotRecurse(int length)
    {
        var goal =
            $"length(L, {length}), assertz(data(L)), clause(data(C), true), length(C, N), N =:= {length}, "
            + $"write(ok-{length})";

        AssertSucceedsOnSmallStack(Goal(goal), $"ok-{length}");
    }

    [Theory]
    [InlineData(100_000)]
    public void AssertingADeeplyNestedTermDoesNotRecurse(int depth)
    {
        var goal = $"nest({depth}, X), assertz(p(X)), clause(p(C), true), functor(C, f, 1), write(ok)";

        AssertSucceedsOnSmallStack(Nesting + Goal(goal), "ok");
    }

    [Theory]
    [InlineData(100_000)]
    public void MetaCalledConjunctionAndDisjunctionChainsDoNotRecurse(int depth)
    {
        var goal =
            $"goals({depth}, G, true), call(G), alts({depth}, A, true), call(A), "
            + "findall(., call(A), L), length(L, 1), write(ok)";

        AssertSucceedsOnSmallStack(Conjunction + Disjunction + Goal(goal), "ok");
    }

    [Fact]
    public void BranchingNestedWithinTheReadersBudgetIsLowered()
    {
        var goal = $"branch({Budget}, G, true), call(G), write(ok)";

        Assert.Equal("ok", PrologTestHost.Run(Branching + Goal(goal)));
    }

    [Fact]
    public void BranchingNestedBeyondTheReadersBudgetRaisesACatchableResourceError()
    {
        var goal = $"branch({Budget + 1}, G, true), catch(call(G), error(resource_error(stack), _), write(caught))";

        Assert.Equal("caught", PrologTestHost.Run(Branching + Goal(goal)));
    }

    [Fact]
    public void AModuleQualifiedBodyWithinTheControlBudgetIsLowered()
    {
        var goal = $"goals({Budget}, B, true), assertz((m:p :- B)), clause(m:p, _), write(ok)";

        Assert.Equal("ok", QueryModule(goal));
    }

    // Module resolution follows a chain of goals link by link, so its length costs no level.
    [Fact]
    public void AModuleQualifiedBodyBeyondTheFormerControlBudgetIsLowered()
    {
        var goal = $"goals({Budget + 1}, B, true), assertz((m:p :- B)), clause(m:p, _), write(ok)";

        Assert.Equal("ok", QueryModule(goal));
    }

    [Fact]
    public void AnAssertedGrammarRuleWithinTheControlBudgetIsLowered()
    {
        // The braces that make the conjunction a grammar goal are themselves one level.
        var goal = $"goals({Budget - 1}, B, true), assertz((g --> {{B}})), phrase(g, [], []), write(ok)";

        Assert.Equal("ok", PrologTestHost.Run(Conjunction + Goal(goal)));
    }

    // A grammar rule is translated along its body, so the number of goals costs no level.
    [Fact]
    public void AnAssertedGrammarRuleBeyondTheFormerControlBudgetIsLowered()
    {
        var goal = $"goals({Budget}, B, true), assertz((g --> {{B}})), phrase(g, [], []), write(ok)";

        Assert.Equal("ok", PrologTestHost.Run(Conjunction + Goal(goal)));
    }

    // Each rung of a ladder of if-then-elses opens its own choice point, so the rungs are laid out
    // one after another rather than nested inside the else goal of the rung before.
    [Theory]
    [InlineData(600)]
    [InlineData(20_000)]
    public void ALadderOfIfThenElsesBuiltAtRunTimeIsMetaCalledWithoutRecursing(int length)
    {
        var goal = $"ladder({length}, X, G), X = {length}, call(G), write(ok)";

        AssertSucceedsOnSmallStack(Ladder + Goal(goal), "ok");
    }

    // Helper clauses stay outside the directive that runs the goal.
    private static string Goal(string goal) => $"main_goal :- ({goal}).\n:- initialization(main_goal).\n";

    // A module-qualified clause can only be asserted into a module that exists.
    private static string QueryModule(string goal)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var module = engine.ConsultText(":- module(m, [p/0]).\n", "m.pl");
        Assert.True(module.Success, string.Join("; ", module.Diagnostics));
        var library = engine.ConsultText(Conjunction, "goals.pl");
        Assert.True(library.Success, string.Join("; ", library.Diagnostics));

        Assert.NotNull(engine.Query(goal).FirstOrDefault());
        return output.ToString();
    }

    private static void AssertSucceedsOnSmallStack(string source, string expected)
    {
        (RunResult Result, string Output, IReadOnlyList<Diagnostic> Diagnostics)? outcome = null;
        var worker = new Thread(() => outcome = PrologTestHost.Execute(source), SmallStackBytes);
        worker.Start();
        worker.Join();

        var (result, output, diagnostics) = outcome!.Value;
        Assert.Empty(diagnostics);
        Assert.Equal(RunResult.Success, result);
        Assert.Equal(expected, output);
    }
}
