using System.Globalization;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// A source unit may state one long spine: a list, quoted text, a sequence of goals, a chain of
/// alternatives. The reader bounds genuine nesting, not the length of such a spine, so every walk
/// that consumes reader output on the way to a running program must follow it without a frame per
/// link. A stack overflow cannot be caught and ends the host process.
/// </summary>
public sealed class SourceSpineDepthTests
{
    // Far below the default thread stack, so a walk that recursed per link would overflow here.
    private const int SmallStackBytes = 512 * 1024;

    // 600 is just past the term depth the reader used to grant such a spine.
    [Theory]
    [InlineData(600)]
    [InlineData(100_000)]
    public void AFactHoldingALongListIsLoadedAndQueried(int length)
    {
        var source = $"big({List("a", length)}).\n" + Goal($"big(L), length(L, N), write(N)");

        AssertSucceedsOnSmallStack(source, Digits(length));
    }

    [Fact]
    public void ALongBodyListPreservesSiblingStructuresAndSharedVariables()
    {
        const int length = 20_000;
        var source =
            $"build(X, T) :- T = packet(left(X), {List("leaf(X)", length)}, right(X)).\n"
            + Goal("build(X, packet(left(a), L, right(a))), L = [leaf(a)|_], length(L, N), write(X-N)");

        AssertSucceedsOnSmallStack(source, "a-20000");
    }

    [Theory]
    [InlineData(600)]
    [InlineData(20_000)]
    public void ADynamicClauseHoldingALongListIsRetractedAsATerm(int length)
    {
        var source = $":- dynamic(d/1).\nd({List("a", length)}).\n" + Goal($"retract(d(C)), length(C, N), write(N)");

        AssertSucceedsOnSmallStack(source, Digits(length));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(50_000)]
    public void LongQuotedTextIsACodeListAGrammarTerminal(int length)
    {
        var text = new string('a', length);
        var source = ":- set_prolog_flag(double_quotes, codes).\n" + $"text --> \"{text}\".\n";
        source += Goal($"phrase(text, L), !, length(L, N), write(N)");

        AssertSucceedsOnSmallStack(source, Digits(length));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(20_000)]
    public void ATermReadAtRunTimeHoldingALongListIsBuiltOnTheHeap(int length)
    {
        // The read term reaches the heap through the same conversion a stored clause does.
        var goal = $"read_term_from_atom('{List("b", length)}', T, []), length(T, N), write(N)";

        AssertSucceedsOnSmallStack(Goal(goal), Digits(length));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(20_000)]
    public void ABodyOfManyGoalsIsCompiledAndRun(int length)
    {
        var body = string.Concat(Enumerable.Repeat("true, ", length - 1)) + "last(X)";
        var source = $"chain(X) :- {body}.\nlast(done).\n" + Goal($"chain(X), write(X)");

        AssertSucceedsOnSmallStack(source, "done");
    }

    [Fact]
    public void IsoModuleConversionHandlesLongQualifiedConjunctions()
    {
        var body = string.Concat(Enumerable.Repeat("true, ", 5000)) + "G, !";
        var source = $"""
            :- module(chain). :- end_module(chain).
            :- body(chain).
            pick(a). pick(b).
            run(M, G) :- M:({body}).
            run(_, _).
            :- end_body(chain).
            :- initialization((findall(X, chain:run(chain, pick(X)), L), write(L))).
            """;

        AssertSucceedsOnSmallStack(source + "\n", "[a]");
    }

    [Theory]
    [InlineData(600)]
    [InlineData(20_000)]
    public void ABodyOfManyAlternativesIsCompiledAndRun(int length)
    {
        var alternatives = string.Join(" ; ", Enumerable.Range(1, length).Select(i => $"X = {i}"));
        var source = $"alt(X) :- ({alternatives}).\n" + Goal($"findall(X, alt(X), L), length(L, N), write(N)");

        AssertSucceedsOnSmallStack(source, Digits(length));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(5_000)]
    public void AGrammarRuleWithManyTerminalsIsTranslated(int length)
    {
        var body = string.Join(", ", Enumerable.Repeat("[a]", length));
        var source = $"g --> {body}.\n" + Goal($"phrase(g, L), !, length(L, N), write(N)");

        AssertSucceedsOnSmallStack(source, Digits(length));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(5_000)]
    public void AModuleClauseWithManyGoalsIsResolved(int length)
    {
        var body = string.Concat(Enumerable.Repeat("step, ", length)) + "X = done";
        var source = ":- module(m, [p/1]).\nstep.\n" + $"p(X) :- {body}.\n" + Goal($"p(X), write(X)");

        AssertSucceedsOnSmallStack(source, "done");
    }

    // A ladder of if-then-elses is a chain of alternatives whose last link is the fallback, so it
    // is read and lowered link by link like any other.
    [Theory]
    [InlineData("->")]
    [InlineData("*->")]
    public void ALadderOfIfThenElsesIsCompiledAndRun(string op)
    {
        const int length = 20_000;
        var rungs = string.Join(" ; ", Enumerable.Range(1, length).Select(i => $"X = {i} {op} R = r{i}"));
        var source = $"ladder(X, R) :- ({rungs} ; R = fallback).\n";
        source += Goal($"ladder({length}, R), write(R), write('/'), ladder(0, S), write(S)");

        AssertSucceedsOnSmallStack(source, "r" + length + "/fallback");
    }

    [Theory]
    [InlineData(600)]
    [InlineData(5_000)]
    public void ADirectiveNamingManyPredicatesIsLoaded(int length)
    {
        var indicators = string.Join(", ", Enumerable.Range(1, length).Select(i => $"p{i}/1"));
        var source = $":- dynamic([{indicators}]).\np{length}(x).\n";
        // Asserting succeeds only into a dynamic procedure, so the declaration reached the last name.
        source += Goal($"assertz(p{length}(y)), p{length}(X), write(X)");

        AssertSucceedsOnSmallStack(source, "x");
    }

    private static string List(string element, int length) => "[" + string.Join(",", Enumerable.Repeat(element, length)) + "]";

    private static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Helper clauses stay outside the directive that runs the goal.
    private static string Goal(string goal) => $":- initialization(({goal})).\n";

    // An exception on the small-stack thread is handed back as the failure of the test; letting it
    // escape would end the test process instead.
    private static void AssertSucceedsOnSmallStack(string source, string expected)
    {
        (RunResult Result, string Output, IReadOnlyList<Diagnostic> Diagnostics)? outcome = null;
        Exception? failure = null;
        var worker = new Thread(
            () =>
            {
                try
                {
                    outcome = PrologTestHost.Execute(source);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            SmallStackBytes
        );
        worker.Start();
        worker.Join();

        Assert.Null(failure);
        var (result, output, diagnostics) = outcome!.Value;
        Assert.True(diagnostics.Count == 0, string.Join("; ", diagnostics));
        Assert.Equal(RunResult.Success, result);
        Assert.Equal(expected, output);
    }
}
