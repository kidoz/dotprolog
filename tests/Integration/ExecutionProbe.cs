using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Exercise the same finite resource probes in managed and statically compiled hosts.</summary>
internal static class ExecutionProbe
{
    internal const string Source =
        """
            counted(0, A, A) :- !.
            counted(N, A, R) :- M is N - 1, B is A + 1, counted(M, B, R).
            deep(0, 0) :- !.
            deep(N, R) :- M is N - 1, deep(M, B), R is B + 1.
            build(0, []) :- !.
            build(N, [N|Xs]) :- M is N - 1, build(M, Xs).
            branch(0) :- !.
            branch(N) :- M is N - 1, (branch(M) ; fail).
            fill(0, _) :- !.
            fill(N, T) :- arg(N, T, bound), M is N - 1, fill(M, T).
            clear_slots(0, _) :- !.
            clear_slots(N, T) :- arg(N, T, V), var(V), M is N - 1, clear_slots(M, T).
            """ + "\n";

    internal static void Verify(PrologLanguageMode mode, Func<PrologEngine, int[]>? install, CancellationToken token = default)
    {
        using var engine = new PrologEngine(mode);
        engine.Machine.CancellationToken = token;
        if (install is null)
            engine.ConsultOrThrow(Source, "limits.pl");
        else if (engine.RunInitializers(install(engine)) != RunResult.Success)
            throw new InvalidOperationException("Resource fixture failed to initialize.");

        foreach (var (name, arity) in new[] { ("counted", 3), ("deep", 2), ("build", 2), ("branch", 1), ("fill", 2) })
        {
            var id = engine.Program.Symbols.InternFunctor(name, arity);
            if (
                !engine.Program.IsDefined(id)
                || BytecodeProgram.IsCompiledTarget(engine.Program.EntryPointOf(id)) != (install is not null)
            )
                throw new InvalidOperationException($"{mode} unexpected dispatch for {name}/{arity}.");
        }

        engine.Limits = new MachineLimits { MaxStackCells = 512 };
        Once("counted(20000, 0, 20000)");
        Check("deep(600, 600)", engine.Limits);
        Check("build(1000, _)", new MachineLimits { MaxHeapCells = 512 });
        Check("branch(200)", new MachineLimits { MaxChoicePoints = 32 });
        Check("fill(96, T)", new MachineLimits { MaxTrailEntries = 32 }, "functor(T, slots, 96)", "clear_slots(96, T)");

        void Once(string goal)
        {
            token.ThrowIfCancellationRequested();
            if (engine.Query(goal).Solutions().Take(2).Count() != 1 || engine.Machine.IsRunning)
                throw new InvalidOperationException($"{mode} expected one solution and exhaustion for {goal}.");
        }

        void Check(string goal, MachineLimits limits, string setup = "true", string restored = "true")
        {
            // The alternative makes the slots older than the choice point even without a catcher.
            var query = $"{setup}, ({goal} ; fail)";
            engine.Limits = MachineLimits.None;
            Once(query);
            engine.Limits = limits;
            try
            {
                engine.Query(query).Prove();
                throw new InvalidOperationException($"{mode} missing resource error for {goal}.");
            }
            catch (PrologException error) when (error.HasBall && error.Message == "resource_error(memory)")
            {
                if (engine.Machine.IsRunning)
                    throw new InvalidOperationException($"{mode} engine still running after {goal}.");
            }
            Once(
                $"{setup}, catch((X = dirty, {goal}), error(resource_error(memory), _), (var(X), {restored}, X = clean)), X == clean"
            );
            Once("deep(2, 2)");
            engine.Limits = MachineLimits.None;
            Once(query);
        }
    }
}
