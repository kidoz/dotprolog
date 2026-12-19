using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Shared by the managed test host and the statically linked generated runner.</summary>
internal static class BehaviorRunner
{
    // Expected atoms are independent of the Prolog parser, writer and solution collectors.
    // Keep snapshot before fresh and ticket_redo before ticket_empty. Each pair shares database state.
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
        ("wide_product", "value_of", 2, ["exact"]),
        ("negative_divisor", "value_of", 2, ["truncated", "floored"]),
        ("division_examples", "value_of", 2, ["integer", "real"]),
        ("magnitude", "value_of", 2, ["negative", "zero"]),
        ("fraction_parts", "value_of", 2, ["split"]),
        ("rounding", "value_of", 2, ["down", "tie", "directions"]),
        ("binary_ties", "value_of", 2, ["conversion", "addition"]),
        ("signed_bits", "value_of", 2, ["masked", "shifted"]),
        ("extrema", "value_of", 2, ["adjacent"]),
        ("roots", "value_of", 2, ["zero", "power"]),
        ("angles", "value_of", 2, ["origin", "inverse"]),
        ("exp_log", "value_of", 2, ["inverse"]),
        ("unbound_operand", "value_of", 2, ["left", "nested"]),
        ("bad_operand", "value_of", 2, ["compound", "integer", "float"]),
        ("bad_bit_operand", "value_of", 2, ["and_error", "or_error", "left_error", "right_error"]),
        ("float_limits", "value_of", 2, ["overflow", "underflow", "undefined", "zero_divisor"]),
        ("division_redo", "quotient", 1, ["first", "recovered", "fallback"]),
        ("nested_unwind", "signal", 1, ["copied", "retry", "outer"]),
        ("branch_rollback", "pick", 1, ["a", "a", "b"]),
        ("once_scope", "pick", 1, ["a", "again", "outside"]),
        ("then_scope", "pick", 1, ["b", "more"]),
        ("collected", "pick", 1, ["copies"]),
        ("witness_groups", "group_value", 2, ["left", "right"]),
        ("ticket_redo", "take_ticket", 1, ["red", "red", "blue"]),
        ("ticket_empty", "take_ticket", 1, ["empty"]),
        ("text_input", "open_fixture", 3, ["restored"]),
        ("text_end", "open_fixture", 3, ["markers"]),
        ("binary_input", "open_fixture", 3, ["replayed"]),
        ("input_redo", "open_fixture", 3, ["first", "second"]),
        ("past_end", "open_fixture", 3, ["text", "binary"]),
        ("append_reset", "fixture_path", 2, ["resumed"]),
        ("text_output", "emit_text", 1, ["visible"]),
        ("binary_output", "emit_bytes", 1, ["visible"]),
        ("term_output", "emit_terms", 1, ["named"]),
        ("term_input", "open_fixture", 3, ["ordered"]),
        ("converted_input", "open_fixture", 3, ["mapped"]),
        ("input_errors", "open_fixture", 3, ["text", "binary"]),
        ("invalid_utf8", "open_fixture", 3, ["rejected"]),
        ("position_errors", "open_fixture", 3, ["unchanged"]),
        ("open_errors", "fixture_path", 2, ["protected"]),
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
