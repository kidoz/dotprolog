using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Environment frames must stay protected while any live choice point still references them.
/// Deallocate lowers the stack top below such frames (last-call optimisation, or a clause that
/// ends in a control construct), so a later choice point must not record the lowered top as its
/// protection watermark — Allocate would reuse the frame's space and backtracking would resume
/// through a clobbered continuation, silently dropping solutions.
/// </summary>
public sealed class ChoicePointProtectionTests
{
    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void RedoRestoresEveryArgumentAcrossNestedWideCalls(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const int depth = 20;
        const int padding = Machine.ArgumentRegisterCount - 3;
        static string Repeat(string argument) => string.Join(",", Enumerable.Repeat(argument, padding));

        // Keep a narrow alternative live while each recursive call saves 255 arguments.
        // On redo the second clause checks every restored register against this level's N.
        engine.ConsultOrThrow(
            $"""
            outer(X) :- N = {depth}, wide(N, {Repeat("N")}, X).
            outer(done).
            wide(N, {Repeat("_")}, X) :- N > 0, M is N - 1, wide(M, {Repeat("M")}, X).
            wide(N, {Repeat("N")}, N).

            """,
            "wide.pl"
        );
        var answers = string.Join(",", Enumerable.Range(0, depth + 1));
        Assert.True(engine.Query($"findall(X, outer(X), [{answers},done])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ZeroArityAlternativesSurviveTheFirstArgumentSave(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow("twice. twice. pick(a). pick(b).\n", "zero.pl");
        Assert.True(engine.Query("findall(ok, twice, [ok,ok])").Prove());
        Assert.True(engine.Query("findall(X, (twice, pick(X)), [a,b,a,b])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DynamicRetryKeepsItsOriginalClausesAcrossChoicePointGrowth(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- dynamic(item/1).
            item(a).
            item(b).

            descend(0) :- !.
            descend(N) :- M is N - 1, descend(M).
            descend(_) :- fail.

            visit(X) :- item(X), (X == a -> descend(600), retract(item(b)), assertz(item(c)) ; true).

            """,
            "dynamic_growth.pl"
        );

        // The suspended call still sees b, while a fresh call sees its replacement.
        Assert.True(engine.Query("findall(X, visit(X), [a,b]), findall(Y, item(Y), [a,c])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void LiveAlternativesSurviveStackChoicePointAndHeapGrowth(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(
            """
            chain(0, end) :- !.
            chain(N, link(T)) :- M is N - 1, chain(M, T).

            walk(0, X) :- !, chain(5000, T), unify_with_occurs_check(X, T).
            walk(N, X) :- M is N - 1, walk(M, X), nonvar(X).
            walk(N, X) :- N = 1200, X = fallback.

            """,
            "growth.pl"
        );
        Assert.True(loaded.Success, string.Join(Environment.NewLine, loaded.Diagnostics));

        // Keep a frame and an alternative at every level. The leaf grows the heap
        // before redo must restore the unbound argument in the middle of the chain.
        Assert.True(engine.Query("findall(K, (walk(2200, X), functor(X, K, _)), [link, fallback])").Prove());
    }

    [Fact]
    public void SolutionsSurviveAUserPredicateCallAfterAnLcoReturn()
    {
        // The minimal shape: p/1 leaves a choice point referencing mid/1's frame, q/1 is reached
        // by last-call optimisation so the frame is deallocated, and out/1 — a user predicate,
        // because builtins allocate no frame — must not clobber it before backtracking.
        var output = PrologTestHost.Run(
            """
            p(a). p(b).
            q(a). q(b).

            mid(X) :- p(X), q(X).
            out(X) :- write(X), nl.

            main :- mid(X), out(X), fail.
            main :- write(done), nl.

            :- initialization(main).
            """
        );

        Assert.Equal("a\nb\ndone\n", output);
    }

    [Fact]
    public void ForallRunsACompoundActionForEverySolution()
    {
        var output = PrologTestHost.Run(
            """
            p(a). p(b).
            q(a). q(b).

            :- initialization(forall((p(X), q(X)), (write(X), nl))).
            """
        );

        Assert.Equal("a\nb\n", output);
    }

    [Fact]
    public void FindallCollectsThroughInClauseDisjunctionAndNegation()
    {
        var output = PrologTestHost.Run(
            """
            parent(tom, bob). parent(bob, ann).

            person(P) :- parent(P, _) ; parent(_, P).

            :- initialization((findall(P, (person(P), \+ parent(P, _)), L), write(L), nl)).
            """
        );

        Assert.Equal("[ann]\n", output);
    }

    [Fact]
    public void BacktrackingThroughAClauseEndingInADisjunctionReachesEverySolution()
    {
        // person/1 ends in a disjunction, so its frame is deallocated while the disjunction's
        // choice point is live; the negation's choice point then records the lowered stack top,
        // and the leaf/1 report must not clobber the frame before the remaining redos.
        var output = PrologTestHost.Run(
            """
            parent(tom, bob). parent(bob, ann).

            person(P) :- parent(P, _) ; parent(_, P).

            report(P) :- write(leaf(P)), nl.

            t :- person(P), write(P), nl, \+ parent(P, _), report(P), fail.
            t :- write(done), nl.

            :- initialization(t).
            """
        );

        Assert.Equal("tom\nbob\nbob\nann\nleaf(ann)\ndone\n", output);
    }

    [Fact]
    public void AnUncaughtBallIsNotSwallowedByBacktrackingThroughCatch()
    {
        // catch/3's deactivated frame is still referenced by p/1's choice point after the first
        // solution; if throw_if/1's frames clobber it, the redo path jumps past throw_if(2) and
        // the program "succeeds" instead of aborting.
        using var engine = new PrologEngine { Output = new StringWriter() };
        Assert.True(
            engine
                .ConsultText(
                    """
                    p(1). p(2).

                    throw_if(2) :- throw(oops).
                    throw_if(_).

                    main :- catch(p(X), caught, true), throw_if(X), fail.
                    main :- write(done), nl.

                    :- initialization(main).
                    """
                )
                .Success
        );

        var error = Assert.Throws<PrologException>(() => engine.RunPendingGoals());
        Assert.Equal("oops", error.Message);
    }
}
