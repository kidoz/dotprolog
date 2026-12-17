using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Shared by the managed test host and the statically linked generated runner.</summary>
internal static class BehaviorRunner
{
    // Expected atoms are independent of the Prolog parser, writer and solution collectors.
    // The snapshot and fresh queries form one ordered scenario on the same database.
    internal static readonly (string Predicate, string Provider, int Arity, string[] Answers)[] Cases =
    [
        ("direct_cut", "pick", 1, ["a"]),
        ("opaque_cut", "pick", 1, ["a", "a", "b", "other"]),
        ("redo_throw", "late", 1, ["first", "recovered", "last"]),
        ("deferred_error", "invalid", 0, ["caught"]),
        ("unreachable", "guarded", 0, []),
        ("negation", "pick", 1, ["a", "a", "b"]),
        ("failed_unification", "pick", 1, ["a", "a", "b"]),
        ("conditional", "pick", 1, ["a", "then_again", "fallback"]),
        ("snapshot", "current_item", 1, ["first", "old"]),
        ("fresh", "current_item", 1, ["first", "new"]),
        ("module_lookup", "imported", 1, ["source", "client"]),
        ("grammar", "token", 3, ["red", "blue", "red"]),
        ("mismatch", "token", 3, []),
    ];

    internal static string Label(PrologLanguageMode mode, bool caller, bool provider) =>
        $"behavior/{mode}/{(caller ? "compiled" : "consulted")}-to-{(provider ? "compiled" : "consulted")}";

    internal static void Verify(
        PrologLanguageMode mode,
        bool compiledCaller,
        bool compiledProvider,
        Func<PrologEngine, int[]>? install,
        string consulted,
        CancellationToken token = default
    )
    {
        var route = Label(mode, compiledCaller, compiledProvider);
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Input = TextReader.Null, Output = output };
        engine.Machine.CancellationToken = token;
        var initialization = install?.Invoke(engine) ?? [];
        if (consulted.Length > 0)
            engine.ConsultOrThrow(consulted, "behavior.pl");
        if (engine.RunInitializers(initialization) != RunResult.Success)
            throw new InvalidOperationException($"Behavior fixture initialization failed in {route}.");

        foreach (var (predicate, provider, arity, expected) in Cases)
        {
            CheckTarget("behavior_client", predicate, 1, compiledCaller);
            CheckTarget("behavior_source", provider, arity, compiledProvider);
            using var answers = engine.Query($"behavior_client:{predicate}(X)").Solutions().GetEnumerator();
            for (var index = 0; index < expected.Length; index++)
            {
                if (!answers.MoveNext())
                    throw new InvalidOperationException(
                        $"{route}/{predicate} answer {index + 1} expected {expected[index]}, got exhaustion."
                    );

                var actual = answers.Current["X"];
                if (actual is not PrologAtom atom || atom.Name != expected[index])
                    throw new InvalidOperationException(
                        $"{route}/{predicate} answer {index + 1} expected {expected[index]}, got {actual}."
                    );
            }
            if (answers.MoveNext())
                throw new InvalidOperationException(
                    $"{route}/{predicate} answer {expected.Length + 1} expected exhaustion, got {answers.Current["X"]}."
                );
        }

        if (output.GetStringBuilder().Length != 0)
            throw new InvalidOperationException($"Unexpected {route} output: {output}");

        void CheckTarget(string module, string name, int arity, bool compiled)
        {
            var program = engine.Program;
            var id = program.Symbols.InternFunctor(ModuleProcedureName.For(module, name), arity);
            if (!program.IsDefined(id) || BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)) != compiled)
                throw new InvalidOperationException(
                    $"{route} expected {(compiled ? "compiled" : "consulted")} {module}:{name}/{arity}."
                );
        }
    }
}
