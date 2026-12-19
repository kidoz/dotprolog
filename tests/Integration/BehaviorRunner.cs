using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Shared by the managed test host and the statically linked generated runner.</summary>
internal static class BehaviorRunner
{
    // Expected atoms are independent of the Prolog parser, writer and solution collectors.
    // Preserve query order. Later queries check database and flag changes made by earlier ones.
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
        ("type_order", "sorted_terms", 2, ["ranked"]),
        ("number_order", "order_of", 3, ["exact"]),
        ("atom_order", "order_of", 3, ["scalars"]),
        ("compound_order", "order_of", 3, ["arity", "name", "arguments"]),
        ("variable_order", "sorted_terms", 2, ["stable"]),
        ("alias_order", "order_of", 3, ["distinct", "equal"]),
        ("key_order", "sorted_pairs", 2, ["stable"]),
        ("order_errors", "order_of", 3, ["order", "pair"]),
        ("copy_sharing", "term_copy", 2, ["fresh", "independent"]),
        ("copy_rollback", "term_copy", 2, ["bound", "clean"]),
        ("variable_list", "variables_of", 2, ["ordered"]),
        ("term_parts", "variables_of", 2, ["shared"]),
        ("subsumption", "covers", 2, ["rigid"]),
        ("occurs_guard", "checked_match", 2, ["rollback"]),
        ("finite_shape", "is_finite", 1, ["shared", "cycle"]),
        ("copy_cycle", "term_copy", 2, ["caught"]),
        ("throw_cycle", "throw_loop", 0, ["preserved"]),
        ("atom_splits", "join_atom", 3, ["start", "left", "right", "end"]),
        ("atom_alias", "join_atom", 3, ["half"]),
        ("atom_slices", "slice_atom", 5, ["overlapping", "empty", "scalars"]),
        ("atom_roundtrip", "codes_of", 2, ["codes", "chars"]),
        ("atom_errors", "codes_of", 2, ["surrogate", "partial", "character", "offset"]),
        ("db_order", "db_front", 1, ["first", "same", "same", "last"]),
        ("rule_sharing", "db_read", 2, ["linked", "fresh"]),
        ("variable_rule", "db_add", 1, ["converted"]),
        ("bad_heads", "db_add", 1, ["unbound", "number"]),
        ("bad_bodies", "db_front", 1, ["nested", "alternative"]),
        ("clause_view", "db_read", 2, ["start", "removed", "kept"]),
        ("clause_after", "db_read", 2, ["start", "kept", "added"]),
        ("retract_view", "db_take", 1, ["one", "two", "two"]),
        ("retract_after", "db_call", 1, ["new"]),
        ("selective_clear", "db_clear", 1, ["unbound", "survivor"]),
        ("db_lifetime", "db_drop", 1, ["absent", "restored"]),
        ("procedure_scope", "db_known", 1, ["hidden", "public"]),
        ("import_boundary", "pick", 1, ["protected"]),
        ("private_controls", "db_read", 2, ["call", "choice"]),
        ("static_controls", "db_front", 1, ["call", "choice", "conjunction"]),
        ("static_retract", "db_take", 1, ["denied"]),
        ("unknown_policy", "db_call", 1, ["error", "fail", "restored"]),
        ("call_validation", "db_call", 1, ["sequence", "branch"]),
        ("condition_cut", "pick", 1, ["fallback", "outside", "corrected"]),
        ("then_cut", "pick", 1, ["a", "again"]),
        ("repeat_steps", "db_take", 1, ["red", "blue", "stop"]),
        ("meta_choice", "db_call", 1, ["a", "a", "b", "outside"]),
        ("malformed_term", "open_fixture", 3, ["recovered"]),
        ("incomplete_term", "open_fixture", 3, ["recovered"]),
        ("bad_number", "number_input", 2, ["chars", "codes"]),
        ("bad_status", "stop_with", 1, ["unbound", "atom", "float"]),
        ("sublist_bag", "subsequence_item", 2, ["a", "b"]),
        ("sublist_set", "subsequence_item", 2, ["a", "b"]),
        ("qualified_set", "set_member", 2, ["copied"]),
        ("unqualified_set", "set_member", 2, ["shared"]),
        ("bar_forms", "open_fixture", 3, ["parsed"]),
        ("float_type", "value_of", 2, ["computed", "large", "valid"]),
        ("code_errors", "codes_of", 2, ["element", "tail", "range"]),
        ("arity_limit", "make_term", 3, ["maximum", "next", "large"]),
        ("date_flag", "set_flag", 2, ["rejected"]),
        ("alias_difference", "different_terms", 2, ["distinct", "unifiable"]),
        ("negated_probe", "probe_answer", 1, ["short", "propagated"]),
    ];

    internal static readonly (string Name, MachineLimits Limits, string Expected)[] Effects =
    [
        ("heap_bound", new MachineLimits { MaxHeapCells = 500 }, "memory"),
        ("choice_bound", new MachineLimits { MaxChoicePoints = 8 }, "memory"),
        ("input_fault", MachineLimits.None, "system"),
        ("output_fault", MachineLimits.None, "system"),
    ];

    internal static readonly (string Name, int Status)[] Stops = [("stop_zero", 0), ("stop_status", 37)];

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

        CheckTarget("behavior_client", "host_effect", 2, compiledCaller);
        CheckTarget("behavior_source", "host_operation", 1, compiledProvider);
        foreach (var (name, limits, expected) in Effects)
        {
            Probe(name, MachineLimits.None, "ok");
            Probe(name, limits, expected);
            Probe(name, MachineLimits.None, "ok");
        }

        CheckTarget("behavior_client", "stop_test", 1, compiledCaller);
        CheckTarget("behavior_source", "stop_now", 1, compiledProvider);
        foreach (var (name, status) in Stops)
        {
            output.GetStringBuilder().Clear();
            var result = engine.RunGoal($"behavior_client:stop_test({name})", out var diagnostics);
            if (diagnostics.Count != 0 || result != RunResult.Halted || engine.Machine.ExitCode != status)
                throw new InvalidOperationException(
                    $"{route}/{name} expected Halted({status}), got {result}({engine.Machine.ExitCode})."
                );
            if (output.ToString().ReplaceLineEndings("\n") != name + "\n")
                throw new InvalidOperationException($"{route}/{name} unexpected output: {output}");
        }

        void Probe(string name, MachineLimits limits, string expected)
        {
            var readFault = name == "input_fault" && expected == "system";
            var writeFault = name == "output_fault" && expected == "system";
            using var input = new ProbeReader(readFault);
            using var writer = new ProbeWriter(writeFault);
            engine.Input = input;
            engine.Output = writer;
            engine.Limits = limits;
            try
            {
                var answers = engine.Query($"behavior_client:host_effect({name}, X)").Solutions().Take(2).ToArray();
                if (answers.Length != 1 || answers[0]["X"] is not PrologAtom atom || atom.Name != expected)
                    throw new InvalidOperationException(
                        $"{route}/{name} expected one {expected}, got [{string.Join(",", answers.Select(a => a["X"]))}]."
                    );
                var text = name == "output_fault" && !writeFault ? "y" : "";
                if (input.Triggered != readFault || writer.Triggered != writeFault || writer.ToString() != text)
                    throw new InvalidOperationException($"{route}/{name} unexpected stream activity during {expected}.");
            }
            finally
            {
                engine.Input = TextReader.Null;
                engine.Output = output;
                engine.Limits = MachineLimits.None;
            }
        }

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

    private sealed class ProbeReader(bool fail) : StringReader("x")
    {
        internal bool Triggered { get; private set; }

        public override int Peek() => fail ? Inject() : base.Peek();

        public override int Read() => fail ? Inject() : base.Read();

        private int Inject()
        {
            Triggered = true;
            throw new IOException("Injected input failure.");
        }
    }

    private sealed class ProbeWriter(bool fail) : StringWriter
    {
        internal bool Triggered { get; private set; }

        public override void Write(string? value)
        {
            if (fail)
            {
                Triggered = true;
                throw new IOException("Injected output failure.");
            }
            base.Write(value);
        }
    }
}
