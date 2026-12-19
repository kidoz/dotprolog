using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Per-machine memory limits surface as catchable ISO <c>resource_error(memory)</c> terms, unwind
/// cleanly across <c>catch/3</c>, and leave the engine usable afterward.
/// </summary>
public sealed class MachineResourceLimitTests
{
    [Fact]
    public void HeapLimitStopsRunawayListAllocationAndIsCatchable()
    {
        using var engine = new PrologEngine { Limits = new MachineLimits { MaxHeapCells = 1_000_000 } };

        var uncaught = Assert.Throws<PrologException>(() => engine.Query("length(_, 10000000)").Prove());
        Assert.True(uncaught.HasBall);
        Assert.Equal("resource_error(memory)", uncaught.Message);
        Assert.False(engine.Machine.IsRunning);

        var caught = engine.Query("catch(length(_, 10000000), error(resource_error(R), _), true)").Solutions().FirstOrDefault();
        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    public void HeapLimitIsEnforcedAndRecoversAfterGrowth(int limit)
    {
        using var engine = new PrologEngine();
        Assert.True(engine.Query("length(_, 1000)").Prove());
        engine.Limits = new MachineLimits { MaxHeapCells = limit };

        var caught = engine.Query("catch(length(_, 1000), error(resource_error(R), _), true)").Solutions().FirstOrDefault();
        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);

        // The engine stays usable for goals that fit inside the limit.
        var ok = engine.Query("length(L, 10), length(L, N)").Solutions().FirstOrDefault();
        Assert.NotNull(ok);
        Assert.Equal(new PrologInteger(10), ok!["N"]);
    }

    [Fact]
    public void HeapLimitBoundsFindallCollectionBeforeMaterialization()
    {
        using var engine = new PrologEngine { Limits = new MachineLimits { MaxHeapCells = 20_000 } };

        var caught = engine
            .Query("catch(findall(X, between(1, 100000, X), _), error(resource_error(R), _), true)")
            .Solutions()
            .FirstOrDefault();

        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(1100)]
    public void StackLimitStopsDeepNonTailRecursionAndIsCatchable(int limit)
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(
            """
            deep(0, 0) :- !.
            deep(N, R) :- N1 is N - 1, deep(N1, R1), R is R1 + 1.
            """,
            "stack.pl"
        );
        Assert.True(loaded.Success);

        engine.Limits = new MachineLimits { MaxStackCells = limit };

        var uncaught = Assert.Throws<PrologException>(() => engine.Query("deep(500, _)").Prove());
        Assert.Equal("resource_error(memory)", uncaught.Message);

        var caught = engine.Query("catch(deep(500, _), error(resource_error(R), _), deep(2, 2))").Solutions().FirstOrDefault();
        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
    }

    [Fact]
    public void TrailLimitStopsExcessiveTrailedBindingsWithoutLeakingPartialBindings()
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(
            """
            bind_all([]).
            bind_all([H|T]) :- H = bound, bind_all(T).

            all_vars([]).
            all_vars([H|T]) :- var(H), all_vars(T).
            """,
            "trail.pl"
        );
        Assert.True(loaded.Success);

        engine.Limits = new MachineLimits { MaxTrailEntries = 40 };

        // All 100 variables live below the catch choice point, so binding them trails every cell.
        // Hitting the trail limit must not leave the failing cell bound when catch/3 unwinds.
        var caught = engine
            .Query("length(Vars, 100), catch(bind_all(Vars), error(resource_error(R), _), all_vars(Vars))")
            .Solutions()
            .FirstOrDefault();

        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(300)]
    public void TrailLimitRestoresBacktrackableSetargChangesCleanly(int limit)
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(
            """
            mutate(0, _) :- !.
            mutate(N, Term) :- setarg(1, Term, N), N1 is N - 1, mutate(N1, Term).
            """,
            "setarg_trail.pl"
        );
        Assert.True(loaded.Success);

        engine.Limits = new MachineLimits { MaxTrailEntries = limit };

        var caught = engine
            .Query("T = box(initial), catch(mutate(400, T), error(resource_error(R), _), arg(1, T, Final))")
            .Solutions()
            .FirstOrDefault();

        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
        Assert.Equal(new PrologAtom("initial"), caught!["Final"]);
    }

    [Fact]
    public void ChoicePointLimitStopsUnboundedChoiceGrowthAndIsCatchable()
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(
            """
            branch(0) :- !.
            branch(N) :- (N1 is N - 1, branch(N1) ; true).
            """,
            "choices.pl"
        );
        Assert.True(loaded.Success);

        engine.Limits = new MachineLimits { MaxChoicePoints = 30 };

        var uncaught = Assert.Throws<PrologException>(() => engine.Query("branch(200)").Prove());
        Assert.Equal("resource_error(memory)", uncaught.Message);

        var caught = engine.Query("catch(branch(200), error(resource_error(R), _), true)").Solutions().FirstOrDefault();
        Assert.NotNull(caught);
        Assert.Equal(new PrologAtom("memory"), caught!["R"]);
    }
}
