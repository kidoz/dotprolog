using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

// Also compiled into the standalone runner. Only the test host emits source or loads direct IL.
internal static class IndependentPartsRunner
{
    internal static PrologFlagOverrides Flags => new() { DoubleQuotes = DoubleQuotesMode.Codes };

    internal static string Prepare(PrologLanguageMode mode, string id, string source)
    {
        using var engine = new PrologEngine(mode, Flags);
        var loaded = engine.ConsultText(source, id);
        if (loaded.Success)
            return "accepted";

        var invalidRule = loaded.Diagnostics.FirstOrDefault(d => d.Id == CompilerDiagnosticIds.InvalidGrammarRule);
        if (invalidRule == null)
            throw new InvalidOperationException($"{id} ({mode}) {string.Join("; ", loaded.Diagnostics)}");
        return invalidRule.Message.Contains("predefined procedure", StringComparison.Ordinal)
            ? "predefined procedure"
            : "rejected";
    }

    internal readonly record struct MixedCall(
        string Source,
        string Caller,
        string Provider,
        int Arity,
        bool GeneratedCaller,
        bool Reconsult = false
    );

    internal static string Execute(
        PrologLanguageMode mode,
        Func<PrologEngine, int[]> install,
        MixedCall? mixed = null,
        CancellationToken token = default
    )
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode, Flags) { Input = TextReader.Null, Output = output };
        engine.Machine.CancellationToken = token;
        var initialization = install(engine);
        if (mixed is { } call)
        {
            var loaded = engine.ConsultText(call.Source, "consulted.pl");
            if (!loaded.Success)
                return string.Join("; ", loaded.Diagnostics);
            if (!HasTarget(engine.Program, call.Caller, 0, call.GeneratedCaller))
                return "Wrong or missing check/0 entry point";
            if (!HasTarget(engine.Program, call.Provider, call.Arity, !call.GeneratedCaller))
                return "Wrong or missing provider entry point";
            if (call.Reconsult)
                ReconsultGrammar(engine);
        }
        var result = engine.RunInitializers(initialization);
        if (mixed is { Reconsult: true } && result == RunResult.Success)
        {
            CheckInterruptedInitialization(engine);
            CheckAlternatingReloads(engine);
        }
        // Preserve the complete outcome on one report line, including unexpected trailing text.
        var text = output.ToString().ReplaceLineEndings("\\n");
        return result == RunResult.Success ? text : $"Initialization returned {result}, output '{text}'.";
    }

    // The host can replace a named source between answers in either language mode.
    // Run the same sequence in the generated and native executables.
    private static void ReconsultGrammar(PrologEngine engine)
    {
        const string file = "rules.pl";
        const string header = ":- body(store). :- dynamic(entry//1). :- multifile(part//1). ";
        const string end = " :- end_body(store).\n";
        engine.ConsultOrThrow(
            header + "entry(old) --> [t]. entry(old) --> [t]. part(old) --> [t]. word(old) --> [t]." + end,
            file
        );
        Verify("assertz(store:(entry(asserted) --> [t]))");
        Verify("findall(X,client:phrase(part(X),[t]),[base,old]), client:phrase(word(old),[t])");
        Reject(header + "word(broken) --> [t]." + end + "'unterminated", DiagnosticIds.UnterminatedQuoted);
        var query = engine.Query("client:gather(X)");
        const string invalid =
            header + "entry(bad) --> [t]. part(bad) --> [t]. word(bad) --> [t]." + end + ":- body(store). bad --> 42." + end;
        ResumeAcross(() => Reject(invalid, CompilerDiagnosticIds.InvalidGrammarRule));
        Verify("findall(X,client:gather(X),[base,old,old,asserted]), findall(X,client:phrase(part(X),[t]),[base,old])");
        Verify("findall(X,client:phrase(word(X),[t]),[old]), findall(X,clause(store:word(X,_,_),_),[old])");
        ResumeAcross(() => engine.ConsultOrThrow(header + end, file));

        void Reject(string text, string expected)
        {
            var result = engine.ConsultText(text, file);
            if (result.Success || !result.Diagnostics.Any(d => d.Id == expected))
                throw new InvalidOperationException($"Expected {expected} on reload: {string.Join("; ", result.Diagnostics)}");
        }

        void ResumeAcross(Action replace)
        {
            using var answers = query.Solutions().GetEnumerator();
            Expect("base");
            replace();
            Expect("old");
            Expect("old");
            Expect("asserted");
            if (answers.MoveNext())
                throw new InvalidOperationException("The suspended grammar returned extra answers.");

            void Expect(string value)
            {
                if (!answers.MoveNext() || answers.Current["X"].ToString() != value)
                    throw new InvalidOperationException($"Expected {value} from the suspended grammar.");
            }
        }

        Verify("findall(X,client:gather(X),[base,asserted]), findall(X,client:phrase(part(X),[t]),[base])");
        Verify("findall(X,clause(store:part(X,_,_),_),[base]), \\+ current_predicate(client:word/3)");
        if (engine.Program.LanguageMode == PrologLanguageMode.Modern)
        {
            try
            {
                engine.ConsultOrThrow(
                    header + "entry(prefix) --> [t]. temporary. :- throw(interrupted). entry(late) --> [t]." + end,
                    file
                );
                throw new InvalidOperationException("The replacement directive did not throw.");
            }
            catch (PrologException error) when (error.HasBall && error.Message.Contains("interrupted", StringComparison.Ordinal))
            {
                Verify("store:temporary, findall(X,client:gather(X),[base,asserted,prefix])");
            }
        }
        var replacement = header + "entry(new) --> [t]. part(extra) --> [t]. word(replaced) --> [t]." + end;
        engine.ConsultOrThrow(replacement, file);
        Verify("\\+ current_predicate(store:temporary/0)");
        engine.ConsultOrThrow(replacement, file);

        void Verify(string goal)
        {
            if (!engine.Query(goal).Prove())
                throw new InvalidOperationException($"Grammar reconsultation failed: {goal}");
        }
    }

    // Let the mixed caller finish its initialization before deliberately
    // interrupting a separate batch of pending goals.
    private static void CheckInterruptedInitialization(PrologEngine engine)
    {
        const string header = ":- body(store). :- dynamic(entry//1). ";
        const string end = " :- end_body(store).\n";
        engine.ConsultOrThrow(
            header + "entry(loaded) --> [t]. :- initialization(throw(stopped)). :- initialization(write(stale))." + end,
            "rules.pl"
        );
        try
        {
            engine.RunPendingGoals();
            throw new InvalidOperationException("The initialization goal did not throw.");
        }
        catch (PrologException error) when (error.HasBall && error.Message.Contains("stopped", StringComparison.Ordinal))
        {
            if (!engine.Query("findall(X,client:gather(X),[base,asserted,loaded])").Prove())
                throw new InvalidOperationException("Initialization changed the published grammar.");
        }
        engine.ConsultOrThrow(header + "entry(fixed) --> [t]." + end, "rules.pl");
        if (
            engine.RunPendingGoals() != RunResult.Success
            || !engine.Query("findall(X,client:gather(X),[base,asserted,fixed])").Prove()
        )
            throw new InvalidOperationException("Reload after interrupted initialization failed.");
    }

    private static void CheckAlternatingReloads(PrologEngine engine)
    {
        var program = engine.Program;
        using var older = new Machine(program);
        using var newer = new Machine(program);
        var gather = program.Symbols.InternFunctor(ModuleProcedureName.For("client", "gather"), 1);
        var fresh = engine.Query("client:gather(X)");
        void Load(string tag)
        {
            engine.ConsultOrThrow(
                $":- body(store). :- dynamic(entry//1). entry({tag}) --> [t]. entry({tag}) --> [t]. word({tag}) --> [t]. :- end_body(store).\n",
                "rules.pl"
            );
        }
        Cell Start(Machine reader, string tag)
        {
            Load(tag);
            reader.BeginCall();
            var answer = reader.CreateVariable();
            if (
                reader.Call(gather, [answer]) != RunResult.Success
                || reader.Dereference(answer) != Cell.Atom(program.Symbols.InternAtom("base"))
            )
                throw new InvalidOperationException("The mixed reader missed the installed clause.");
            return answer;
        }
        void Finish(Machine reader, Cell answer, string tag)
        {
            foreach (var expected in new[] { "asserted", tag, tag })
                if (
                    reader.Redo() != RunResult.Success
                    || reader.Dereference(answer) != Cell.Atom(program.Symbols.InternAtom(expected))
                )
                    throw new InvalidOperationException($"A suspended mixed reader lost {expected}.");
            if (reader.Redo() != RunResult.Failure)
                throw new InvalidOperationException("A mixed reader reached a later version.");
        }
        void Cycle()
        {
            foreach (var tag in new[] { "a", "b", "c" })
            {
                Load(tag);
                var answers = fresh.Solutions().Select(answer => answer["X"].ToString());
                if (!answers.SequenceEqual(["base", "asserted", tag, tag]))
                    throw new InvalidOperationException($"Incorrect mixed answers after loading {tag}.");
            }
        }

        var a = Start(older, "a");
        var b = Start(newer, "b");
        Cycle();
        Cycle();
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        for (var i = 0; i < 4; i++)
            Cycle();
        if (program.CodeLength > code || program.ConstantCount > constants)
            throw new InvalidOperationException("Alternating versions kept growing while readers were suspended.");
        Finish(newer, b, "b");
        Finish(older, a, "a");
    }

    private static bool HasTarget(BytecodeProgram program, string name, int arity, bool compiled)
    {
        var id = program.Symbols.InternFunctor(name, arity);
        return program.IsDefined(id) && BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)) == compiled;
    }
}
