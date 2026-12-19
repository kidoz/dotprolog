using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>One isolated source program per engine, shared by managed and native hosts.</summary>
internal static class ModuleRunner
{
    internal static readonly (string Suite, string Id, string Module, string Predicate)[] Cases =
    [
        ("profiles", "iso_profile_arithmetic", "user", "verify"),
        ("profiles", "iso_profile_control", "user", "verify"),
        ("profiles", "iso_profile_conversion", "user", "verify"),
        ("profiles", "iso_profile_flags", "user", "verify"),
        ("profiles", "iso_profile_operators", "user", "verify"),
        ("profiles", "iso_profile_options", "user", "verify"),
        ("profiles", "iso_profile_output", "user", "verify"),
        ("profiles", "iso_profile_reserved", "user", "verify"),
        ("profiles", "iso_profile_shadow", "user", "verify"),
        ("extensions", "iso_ext_backquotes", "user", "verify"),
        ("extensions", "iso_ext_control", "user", "verify"),
        ("extensions", "iso_ext_digits", "user", "verify"),
        ("extensions", "iso_ext_directive", "user", "verify"),
        ("extensions", "iso_ext_dynamic", "user", "verify"),
        ("extensions", "iso_ext_escape", "user", "verify"),
        ("extensions", "iso_ext_operator", "user", "verify"),
        ("extensions", "iso_ext_rational", "user", "verify"),
        ("extensions", "iso_ext_reserved", "user", "verify"),
        ("loading", "iso_load_declarations", "user", "verify"),
        ("loading", "iso_load_include", "user", "verify"),
        ("loading", "iso_load_initialization", "user", "verify"),
        ("loading", "iso_load_layout", "user", "verify"),
        ("loading", "iso_load_multifile", "user", "verify"),
        ("loading", "iso_load_operators", "user", "verify"),
        ("loading", "iso_load_quotes", "user", "verify"),
        ("loading", "iso_load_reader", "user", "verify"),
        ("modules", "iso_module_assertions", "caller", "verify"),
        ("modules", "iso_module_boundaries", "consumer", "verify"),
        ("modules", "iso_module_clauses", "series_client", "verify"),
        ("modules", "iso_module_context", "context_client", "verify"),
        ("modules", "iso_module_controls", "control_client", "verify"),
        ("modules", "iso_module_conversion", "route_client", "verify"),
        ("modules", "iso_module_errors", "error_client", "verify"),
        ("modules", "iso_module_execution", "exec_client", "verify"),
        ("modules", "iso_module_meta", "meta_client", "verify"),
        ("modules", "iso_module_readers", "reader_client", "verify"),
        ("modules", "iso_module_recovery", "rescuer", "verify"),
        ("modules", "iso_module_reexports", "reexport_client", "verify"),
        ("modules", "iso_module_retrieval", "retrieval_client", "verify"),
        ("modules", "iso_module_selection", "selection_client", "verify"),
        ("modules", "iso_module_trace", "trace_client", "verify"),
        ("modules", "iso_module_updates", "user", "verify_updates"),
        ("modules", "iso_module_user", "user", "verify_user"),
        ("modules", "iso_module_visibility", "visibility_client", "verify"),
        ("modules", "iso_library_names", "user", "verify_library_names"),
        ("grammars", "iso_grammar_preparation", "grammar_client", "verify"),
        ("grammars", "iso_grammar_controls", "dcg_checks", "verify"),
        ("grammars", "iso_grammar_routes", "route_parser", "verify"),
        ("grammars", "iso_grammar_sentences", "sentences", "verify"),
    ];

    internal static void Verify(
        string id,
        PrologLanguageMode mode,
        Func<PrologEngine, int[]>? install,
        (string Name, string Text)? source = null,
        CancellationToken token = default
    )
    {
        var (suite, _, module, predicate) = Cases.Single(c => c.Id == id);
        var data = id switch
        {
            "iso_module_context" => "x joins \"ok\". x.\n",
            "iso_module_readers" => "q links b links \"a\". q links b links \"a\". q.\n",
            "iso_profile_conversion" => "q. q. q. q.\n",
            _ => "",
        };
        using var input = new StringReader(data);
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Input = input, Output = output };
        engine.Machine.CancellationToken = token;
        if (source is { } fixture)
        {
            if (suite == "loading")
            {
                var loaded = engine.ConsultFile(fixture.Name);
                if (!loaded.Success)
                    throw new InvalidOperationException($"{mode}/{id} failed to load: {string.Join("; ", loaded.Diagnostics)}");
            }
            else
                engine.ConsultOrThrow(fixture.Text, fixture.Name);
        }
        var goals = install?.Invoke(engine);
        if (suite == "loading" && output.GetStringBuilder().Length != 0)
            throw new InvalidOperationException($"{mode}/{id} premature initialization: {output}");
        var result = goals == null ? engine.RunPendingGoals() : engine.RunInitializers(goals);
        if (result != RunResult.Success)
            throw new InvalidOperationException($"{mode}/{id} initialization returned {result}.");

        var dialect = mode == PrologLanguageMode.StrictIso ? "strict" : "modern";
        var arity = suite is "grammars" or "profiles" ? 1 : 0;
        var program = engine.Program;
        var target = program.Symbols.InternFunctor(ModuleProcedureName.For(module, predicate), arity);
        if (!program.IsDefined(target) || BytecodeProgram.IsCompiledTarget(program.EntryPointOf(target)) != (install != null))
            throw new InvalidOperationException(
                $"{mode}/{id} did not install the expected target for {module}:{predicate}/{arity}."
            );

        // Avoid replaying stateful module and grammar checks on redo.
        var goal = module == "user" ? predicate : $"{module}:{predicate}";
        var query = engine.Query(arity == 0 ? goal : $"{goal}({dialect})");
        var verified = suite is "modules" or "grammars" ? query.Prove() : query.Solutions().Take(2).Count() == 1;
        if (!verified)
            throw new InvalidOperationException($"{mode}/{id} failed in {module}:{predicate}/{arity}.");

        if (id == "iso_grammar_sentences")
        {
            VerifySentences(engine, "generate");
            VerifySentences(engine, "generate_full");
        }

        var expected = id switch
        {
            "iso_module_context" => "y joins ok\ny joins ok\ny joins ok\ny joins ok\njoins(y,ok)\ny joins ok\njoins(y,ok)\n",
            // The ensured dependency initializes once before the parent and its included text.
            "iso_load_initialization" => "oncefirstinlinelast",
            "iso_ext_directive" => "loadedran",
            "iso_profile_output" => mode == PrologLanguageMode.StrictIso ? "recovered" : "direct\nindirect\nrecovered",
            "iso_profile_options" => mode == PrologLanguageMode.StrictIso ? "done" : "f(a, b)done",
            "iso_profile_operators" => mode == PrologLanguageMode.StrictIso ? "xor(1,2)" : "1 xor 2",
            _ => "",
        };
        if (output.ToString().ReplaceLineEndings("\n") != expected)
            throw new InvalidOperationException($"{mode}/{id} unexpected output: {output}");
    }

    // An independent Cartesian product checks every answer of phrase/2 and phrase/3,
    // including the point where backtracking must run out of answers.
    private static void VerifySentences(PrologEngine engine, string predicate)
    {
        string[] subjects = ["the boy", "the girl", "a boy", "a girl", "boy", "girl"];
        string[] endings = ["likes", "scares", .. subjects.Select(s => "likes " + s), .. subjects.Select(s => "scares " + s)];
        using var answers = engine.Query($"sentences:{predicate}(Words)").Solutions().GetEnumerator();
        var index = 0;
        foreach (var subject in subjects)
        {
            foreach (var ending in endings)
            {
                index++;
                var expected = $"{subject} {ending}";
                if (!answers.MoveNext())
                    throw new InvalidOperationException($"{predicate} exhausted before answer {index}, expected {expected}.");
                var words = answers.Current["Words"];
                foreach (var word in expected.Split(' '))
                {
                    if (words is not PrologCompound { Name: ".", Arguments: [PrologAtom atom, var tail] } || atom.Name != word)
                        throw new InvalidOperationException(
                            $"{predicate} answer {index} expected {expected}, got {answers.Current["Words"]}."
                        );
                    words = tail;
                }
                if (words is not PrologAtom { Name: "[]" })
                    throw new InvalidOperationException($"{predicate} answer {index} has an unexpected tail {words}.");
            }
        }
        if (answers.MoveNext())
            throw new InvalidOperationException($"{predicate} returned more than {index} sentences.");
    }
}
