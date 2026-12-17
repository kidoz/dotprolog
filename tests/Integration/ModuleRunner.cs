using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>One isolated Part 2 or Part 3 program per engine, shared by managed and native hosts.</summary>
internal static class ModuleRunner
{
    internal static readonly (string Suite, string Id, string Module, string Predicate)[] Cases =
    [
        ("modules", "iso_module_assertions", "caller", "verify"),
        ("modules", "iso_module_boundaries", "consumer", "verify"),
        ("modules", "iso_module_clauses", "series_client", "verify"),
        ("modules", "iso_module_context", "context_client", "verify"),
        ("modules", "iso_module_controls", "control_client", "verify"),
        ("modules", "iso_module_conversion", "route_client", "verify"),
        ("modules", "iso_module_errors", "error_client", "verify"),
        ("modules", "iso_module_execution", "exec_client", "verify"),
        ("modules", "iso_module_meta", "meta_client", "verify"),
        ("modules", "iso_module_reexports", "reexport_client", "verify"),
        ("modules", "iso_module_retrieval", "retrieval_client", "verify"),
        ("modules", "iso_module_updates", "user", "verify_updates"),
        ("modules", "iso_module_visibility", "visibility_client", "verify"),
        ("modules", "iso_library_names", "user", "verify_library_names"),
        ("grammars", "iso_grammar_preparation", "grammar_client", "verify"),
        ("grammars", "iso_grammar_controls", "dcg_checks", "verify"),
        ("grammars", "iso_grammar_sentences", "sentences", "verify"),
    ];

    internal static void Verify(
        string id,
        PrologLanguageMode mode,
        Func<PrologEngine, int[]>? install,
        string? source = null,
        CancellationToken token = default
    )
    {
        var (suite, _, module, predicate) = Cases.Single(c => c.Id == id);
        var context = id == "iso_module_context";
        using var input = new StringReader(context ? "x joins \"ok\". x.\n" : "");
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Input = input, Output = output };
        engine.Machine.CancellationToken = token;
        if (source != null)
            engine.ConsultOrThrow(source, id + ".pl");
        var result = install == null ? engine.RunPendingGoals() : engine.RunInitializers(install(engine));
        if (result != RunResult.Success)
            throw new InvalidOperationException($"{mode}/{id} initialization returned {result}.");

        var dialect = mode == PrologLanguageMode.StrictIso ? "strict" : "modern";
        var arity = suite == "grammars" ? 1 : 0;
        var program = engine.Program;
        var target = program.Symbols.InternFunctor(ModuleProcedureName.For(module, predicate), arity);
        if (!program.IsDefined(target) || BytecodeProgram.IsCompiledTarget(program.EntryPointOf(target)) != (install != null))
            throw new InvalidOperationException(
                $"{mode}/{id} did not install the expected target for {module}:{predicate}/{arity}."
            );

        // The checks collect ordered answers inside Prolog. Do not replay a stateful check on redo.
        var goal = module == "user" ? predicate : $"{module}:{predicate}";
        if (!engine.Query(arity == 0 ? goal : $"{goal}({dialect})").Prove())
            throw new InvalidOperationException($"{mode}/{id} failed in {module}:{predicate}/{arity}.");

        if (id == "iso_grammar_sentences")
        {
            VerifySentences(engine, "generate");
            VerifySentences(engine, "generate_full");
        }

        var expected = context ? "y joins ok\ny joins ok\ny joins ok\ny joins ok\njoins(y,ok)\ny joins ok\njoins(y,ok)\n" : "";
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
