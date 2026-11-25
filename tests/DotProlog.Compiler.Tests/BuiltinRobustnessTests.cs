using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Built-ins that used to end the process or answer wrongly on an input the program could hand them
/// directly: internal helpers, a narrowed index, and an argument that is no list.
/// </summary>
public sealed class BuiltinRobustnessTests
{
    // The library calls these only in its own sequences. Called on their own they reached into engine
    // state that was not there, with an exception catch/3 cannot see.
    [Theory]
    [InlineData("'$defer_cleanup'(0)")]
    [InlineData("'$collect_end'(X)")]
    [InlineData("'$output_end'")]
    public void AnInternalHelperMisusedByAProgramIsACatchableSystemError(string goal) =>
        Assert.Equal("caught", PrologTestHost.RunGoal($"catch({goal}, error(system_error, _), write(caught))"));

    [Theory]
    [InlineData("4294967297")]
    [InlineData("4294967298")]
    [InlineData("99999999999999999999")]
    public void StringCodeFailsForAnIndexBeyondTheText(string index) =>
        Assert.Equal("failed", PrologTestHost.RunGoal($"( string_code({index}, abc, C) -> write(found) ; write(failed) )"));

    [Fact]
    public void StringCodeStillReadsACharacterInsideTheText() =>
        Assert.Equal("98", PrologTestHost.RunGoal("string_code(2, abc, C), write(C)"));

    // memberchk/2 used to fail silently on an argument that is no list, where SWI-Prolog, the
    // reference, reports a type error for a search that runs off the end of one.
    [Theory]
    [InlineData("memberchk(a, foo)")]
    [InlineData("memberchk(a, 2)")]
    [InlineData("memberchk(a, [b|2])")]
    [InlineData("memberchk(a, [b, c|2])")]
    public void MemberchkReportsAnArgumentThatIsNoList(string goal) =>
        Assert.Equal("caught", PrologTestHost.RunGoal("catch((" + goal + "), error(type_error(list, _), _), write(caught))"));

    [Theory]
    [InlineData("memberchk(a, [a|2]), write(ok)")]
    [InlineData("memberchk(X, [a|2]), write(ok)")]
    [InlineData("memberchk(a, X), write(ok)")]
    [InlineData("memberchk(b, [a, b|T]), write(ok)")]
    [InlineData("memberchk(c, [a, b|T]), T = [c|_], write(ok)")]
    [InlineData("memberchk(b, [a, b]), write(ok)")]
    [InlineData("memberchk('5', \"0123456789\"), write(ok)")]
    [InlineData("memberchk(D, \"0123456789\"), D == '0', write(ok)")]
    public void MemberchkStillAnswersForAnOpenOrProperList(string goal) => Assert.Equal("ok", PrologTestHost.RunGoal(goal));

    [Fact]
    public void MemberchkStillFindsNothingInAList() =>
        Assert.Equal("failed", PrologTestHost.RunGoal("( memberchk(c, [a, b]) -> write(found) ; write(failed) )"));

    // The other list predicates fail on an argument that is no list, which is what SWI-Prolog does too.
    [Theory]
    [InlineData("length(foo, 0)")]
    [InlineData("length(2, 0)")]
    [InlineData("nth0(0, foo, E)")]
    [InlineData("nth1(1, foo, E)")]
    [InlineData("last(foo, X)")]
    [InlineData("reverse(foo, R)")]
    [InlineData("max_member(M, foo)")]
    [InlineData("min_member(M, foo)")]
    [InlineData("clause(undefined_pred(_), B)")]
    public void APredicateWhoseListOrProcedureIsMissingFails(string goal) =>
        Assert.Equal("failed", PrologTestHost.RunGoal($"( {goal} -> write(found) ; write(failed) )"));

    [Theory]
    [InlineData("length([a,b], N), N =:= 2, write(ok)")]
    [InlineData("length(L, 2), L = [_, _], write(ok)")]
    [InlineData("nth0(I, [a,b], b), write(I)", "1")]
    [InlineData("nth1(I, [a,b,c], b), write(I)", "2")]
    [InlineData("last([a,b,c], X), write(X)", "c")]
    [InlineData("reverse([a,b], R), writeq(R)", "[b,a]")]
    [InlineData("max_member(M, [1,3,2]), write(M)", "3")]
    [InlineData("min_member(M, [1,3,2]), write(M)", "1")]
    public void ListPredicatesStillEnumerateLists(string goal, string expected = "ok") =>
        Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void AListPredicateStillAcceptsAnOpenList()
    {
        using var engine = new PrologEngine();

        Assert.NotNull(engine.Query("length([X], 1), X = a").FirstOrDefault());
        Assert.NotNull(engine.Query("nth0(I, L, a), !, I == 0").FirstOrDefault());
        Assert.NotNull(engine.Query("append(L, [x], _), last(L, y), L == [y]").FirstOrDefault());
    }

    // A goal built as m:V where V is the goal itself never ends. The host's cancellation is its way
    // out, so a built-in that walks such a term keeps observing it.
    [Fact]
    public void AModuleChainThatRefersToItselfStopsWhenTheHostCancels()
    {
        using var engine = new PrologEngine();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        engine.Machine.CancellationToken = cancellation.Token;

        Assert.Throws<OperationCanceledException>(() => engine.Query("catch((Y = m:Y, call(Y)), _, true)").Prove());
    }
}
