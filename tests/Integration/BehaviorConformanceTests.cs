using System.Text;
using DotProlog.CodeGen.CSharp;
using DotProlog.CodeGen.IL;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

/// <summary>Local, network-independent fixtures for complete solution streams.</summary>
public sealed class BehaviorConformanceTests : IDisposable
{
    // Each successful assertion group owns its file. A skipped or interrupted group
    // cannot supply evidence for another route or language mode.
    private static void Record(PrologLanguageMode mode, string route, bool malformed = false)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory)
            return;
        Directory.CreateDirectory(directory);
        File.WriteAllLines(
            Path.Combine(directory, $"behavior-{mode}-{route}.txt"),
            malformed ? ["malformed"] : BehaviorRunner.Cases.Select(item => item.Predicate)
        );
        if (!malformed && route != "nativeaot-il")
            File.WriteAllLines(
                Path.Combine(directory, $"effects-{mode}-{route}.txt"),
                BehaviorRunner.Effects.Select(item => item.Name).Concat(BehaviorRunner.Stops.Select(item => item.Name))
            );
    }

    private static string Route(bool caller, bool provider, string backend) =>
        $"{(caller ? backend : "vm")}-to-{(provider ? backend : "vm")}";

    private static string Fixture(string file) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "conformance", "behavior", file));

    // Each route gets independent inputs, including the two processes that run the same plc image.
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory("dotprolog-streams-");

    public void Dispose() => _files.Delete(recursive: true);

    private string Files(int index = 0) => Path.Combine(_files.FullName, $"route-{index}");

    private static void PrepareFiles(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "text.in"), [0xEF, 0xBB, 0xBF, 65, 0xCF, 0x80, 90]);
        File.WriteAllBytes(Path.Combine(directory, "bytes.in"), [0, 255, 84, 116, 0]);
        File.WriteAllBytes(Path.Combine(directory, "invalid.in"), [0xC3, 0x28]);
        File.WriteAllText(Path.Combine(directory, "terms.in"), "f(B,A,B,_,C).\nsecond.\n");
        File.WriteAllText(Path.Combine(directory, "malformed.in"), "f(,).\n");
        File.WriteAllText(Path.Combine(directory, "incomplete.in"), "unfinished(");
        File.WriteAllText(Path.Combine(directory, "bar.in"), "[left,'|'|right]. '|'. 0'|.\n");
        File.WriteAllText(Path.Combine(directory, "empty.in"), "");
        File.WriteAllText(Path.Combine(directory, "guard.in"), "safe");
    }

    private static void VerifyFiles(string directory)
    {
        // Check the bytes independently of Prolog's own reader, including BOM and final newline behavior.
        Check("text.out", [65, 0xCF, 0x80, 10, 90, 10]);
        Check("bytes.out", [0, 255, 84, 116, 0]);
        Check("terms.out", "a b|'a b'|'.'(1,[])\nf(X,X,B1)"u8);
        Check("append.out", "ab"u8);
        Check("guard.in", "safe"u8);

        void Check(string name, ReadOnlySpan<byte> expected)
        {
            var path = Path.Combine(directory, name);
            var actual = File.ReadAllBytes(path);
            if (!expected.SequenceEqual(actual))
                throw new InvalidOperationException(
                    $"{path} expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}."
                );
        }
    }

    private static (string Compiled, string Consulted) Sources(bool caller, bool provider, string directory)
    {
        PrepareFiles(directory);
        var path = directory.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);
        var interfaces = Fixture("interfaces.pl");
        var client = Fixture("caller.pl");
        var source = Fixture("provider.pl").Replace("__FILES__", path, StringComparison.Ordinal);
        return (caller, provider) switch
        {
            (false, false) => ("", interfaces + source + client),
            (false, true) => (interfaces + source, client),
            (true, false) => (interfaces + client, source),
            (true, true) => (interfaces + source + client, ""),
        };
    }

    public static readonly TheoryData<PrologLanguageMode, bool, bool> Routes = new()
    {
        { PrologLanguageMode.StrictIso, false, false },
        { PrologLanguageMode.StrictIso, true, true },
        { PrologLanguageMode.StrictIso, true, false },
        { PrologLanguageMode.StrictIso, false, true },
        { PrologLanguageMode.Modern, false, false },
        { PrologLanguageMode.Modern, true, true },
        { PrologLanguageMode.Modern, true, false },
        { PrologLanguageMode.Modern, false, true },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public void ConsultedAndDirectIlAnswers(PrologLanguageMode mode, bool compiledCaller, bool compiledProvider)
    {
        var (compiled, consulted) = Sources(compiledCaller, compiledProvider, Files());
        var token = TestContext.Current.CancellationToken;
        if (compiled.Length == 0)
        {
            BehaviorRunner.Verify(mode, false, false, null, consulted, token);
            VerifyFiles(Files());
            Record(mode, "managed-vm-to-vm");
            return;
        }

        var model = CompiledProgramBuilder.Compile(
            [("behavior.pl", compiled)],
            [],
            mode,
            PrologFlagOverrides.None,
            out var diagnostics,
            indexFirstArgument: true
        );
        Assert.Empty(diagnostics);
        Assert.NotNull(model);
        LogtalkConformanceTests.WithDirectIl(
            model,
            install =>
            {
                BehaviorRunner.Verify(mode, compiledCaller, compiledProvider, install, consulted, token);
                return true;
            }
        );
        VerifyFiles(Files());
        Record(mode, "managed-" + Route(compiledCaller, compiledProvider, "il"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratedAnswersUnderManagedAndNativeExecution(bool nativeAot)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS") == "1"
                && (!nativeAot || Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1"),
            "Enable compiled conformance tests and, for native execution, AOT tests."
        );
        var root = Directory.CreateTempSubdirectory("dotprolog-behavior-");
        try
        {
            // Batch all routes in one build. Each invocation still gets a fresh engine.
            var source = new StringBuilder(
                """
                // <auto-generated />
                #nullable enable
                using DotProlog.Runtime;
                namespace Integration.Tests;
                internal static class CompiledConformanceGenerated
                {
                    internal static int Run()
                    {
                #if NATIVE_CONFORMANCE_RUNNER
                        global::System.Console.WriteLine("behavior/nativeaot");
                #else
                        global::System.Console.WriteLine("behavior/managed");
                #endif

                """
            );
            var fixtures = new StringBuilder();
            var host = nativeAot ? "nativeaot" : "managed";
            List<string> expected = ["behavior/" + host];
            foreach (var row in Routes)
            {
                var (mode, caller, provider) = row.Data;
                var (compiled, consulted) = Sources(caller, provider, Files(expected.Count - 1));
                var install = "null";
                if (compiled.Length != 0)
                {
                    var name = $"Fixture{expected.Count - 1}";
                    var generated = CompiledProgramEmitter.Generate(
                        [("behavior.pl", compiled)],
                        name,
                        [],
                        mode,
                        out var diagnostics
                    );
                    Assert.Empty(diagnostics);
                    Assert.NotEmpty(generated);
                    fixtures.AppendLine(generated);
                    install = name + ".Install";
                }
                var label = BehaviorRunner.Label(mode, caller, provider);
                var failurePrefix = SyntaxFacts.Literal(label + "/");
                expected.Add(label);
                var callerLiteral = caller ? "true" : "false";
                var providerLiteral = provider ? "true" : "false";
                // Each route has a fresh engine. Preserve every answer mismatch so we can
                // distinguish failures in compiled callers from failures in consulted callers.
                source.AppendLine(
                    $$"""
                    try
                    {
                        BehaviorRunner.Verify(PrologLanguageMode.{{mode}}, {{callerLiteral}}, {{providerLiteral}},
                            {{install}}, {{SyntaxFacts.Literal(consulted)}});
                        global::System.Console.WriteLine({{SyntaxFacts.Literal(label)}});
                    }
                    catch (global::System.InvalidOperationException error)
                        when (error.Message.StartsWith({{failurePrefix}}, global::System.StringComparison.Ordinal))
                    {
                        global::System.Console.WriteLine(error.Message);
                    }
                    """
                );
            }
            source.AppendLine("return 0; }").Append(fixtures).AppendLine("}");
            var path = Path.Combine(root.FullName, "Behavior.g.cs");
            await File.WriteAllTextAsync(path, source.ToString(), TestContext.Current.CancellationToken);
            var log = await LogtalkConformanceTests.RunCompiledRunnerAsync(root.FullName, path, nativeAot);
            var markers = log.ReplaceLineEndings("\n")
                .Split('\n')
                .Where(line => line.StartsWith("behavior/", StringComparison.Ordinal));
            if (!expected.SequenceEqual(markers, StringComparer.Ordinal))
                throw new InvalidOperationException(string.Join("\n", markers));
            var index = 0;
            foreach (var row in Routes)
            {
                VerifyFiles(Files(index++));
                var (mode, caller, provider) = row.Data;
                // The managed VM-only route is also run directly by the test host.
                Record(mode, $"{host}-runner-" + Route(caller, provider, "csharp"));
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // plc applications have no .NET test host. Force redo in Prolog and compare the entire
    // output, including a terminator for every goal even when there are no answers.
    [Theory]
    [InlineData("strict-iso")]
    [InlineData("modern")]
    public async Task StandaloneCompilerRejectsMalformedSourceAndPublishesAnswerTrace(string mode)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1",
            "Enable AOT tests to exercise plc and the native direct IL executable."
        );
        var root = Directory.CreateTempSubdirectory("dotprolog-behavior-il-");
        var project = Path.Combine(RepositoryLayout.Root, "src", "DotProlog.Compiler.Cli");
        var output = Path.Combine(root.FullName, "output");
        var token = TestContext.Current.CancellationToken;
        try
        {
            var invalid = Path.Combine(RepositoryLayout.Root, "tests", "conformance", "behavior", "malformed.pl");
            var (exit, log) = await ChildProcess.RunAsync(
                "dotnet",
                ["run", "--project", project, "--", "--mode", mode, invalid, "--output", output],
                RepositoryLayout.Root
            );
            Assert.Equal(65, exit);
            Assert.Contains("malformed.pl(1,8): error DPL0003:", log, StringComparison.Ordinal);
            Assert.False(Directory.Exists(output));
            var language = mode == "strict-iso" ? PrologLanguageMode.StrictIso : PrologLanguageMode.Modern;
            Record(language, "reject-plc", malformed: true);

            var program = new StringBuilder(Sources(true, true, Files()).Compiled);
            program
                .AppendLine(":- initialization(main).")
                .AppendLine(
                    "main :- read(Command), (Command == end_of_file -> trace_answers ; behavior_client:stop_test(Command), write(returned))."
                )
                .AppendLine("trace_answers :-");
            // The shared queries have identical answers in both profiles. Check the
            // installed operator table as well so a dropped --mode is observable.
            program.AppendLine(
                "    (current_op(1050, xfy, '*->') -> write(modern) ; write(strict_iso)), nl, write(profile), nl,"
            );
            foreach (var (predicate, _, _, _) in BehaviorRunner.Cases)
            {
                // A faulty conditional can redo the successful negated goal. Keep that specific
                // throw visible as a wrong answer so both standalone traces reach their terminators.
                var goal = $"behavior_client:{predicate}(X)";
                if (predicate == "negated_probe")
                    goal = $"catch({goal}, probe_redo, X = unexpected_redo)";
                program.AppendLine($"    ({goal}, writeq(X), nl, fail ; write({predicate}), nl),");
            }
            program.AppendLine("    true.");
            var file = Path.Combine(root.FullName, "behavior.pl");
            await File.WriteAllTextAsync(file, program.ToString(), token);
            var (compileExit, buildLog) = await ChildProcess.RunAsync(
                "dotnet",
                ["run", "--no-build", "--project", project, "--", "--mode", mode, file, "--output", output, "--aot"],
                RepositoryLayout.Root
            );
            Assert.True(compileExit == 0, buildLog);
            Assert.DoesNotContain("warning IL", buildLog, StringComparison.Ordinal);
            // Execute the exact IL used by NativeAOT, so an error introduced only
            // during native execution is distinguishable from an emission error.
            var (managedExit, managedTrace) = await ChildProcess.RunAsync("dotnet", ["PrologProgram.dll"], output);
            Assert.True(managedExit == 0, managedTrace);
            var managed = TraceDifferences(language, managedTrace);
            if (managed.Length == 0)
                VerifyFiles(Files());
            Directory.Delete(Files(), recursive: true);
            PrepareFiles(Files());
            var publish = Path.Combine(output, "native");
            Assert.Empty(Directory.GetFiles(publish, "*.dll"));
            var executable = Path.Combine(publish, OperatingSystem.IsWindows() ? "PrologProgram.exe" : "PrologProgram");
            var (runExit, trace) = await ChildProcess.RunAsync(executable, [], publish);
            Assert.True(runExit == 0, trace);
            var native = TraceDifferences(language, trace);
            if (native.Length == 0)
                VerifyFiles(Files());
            if (managed.Length != 0 || native.Length != 0)
                throw new InvalidOperationException($"plc/{mode} managed=[{managed}] nativeaot=[{native}]");
            Record(language, "nativeaot-il");
            var managedStops = await CheckStopsAsync("dotnet", ["PrologProgram.dll"], output, "managed-plc");
            var nativeStops = await CheckStopsAsync(executable, [], publish, "nativeaot-plc");
            if (managedStops.Length != 0 || nativeStops.Length != 0)
                throw new InvalidOperationException($"plc/{mode} managed=[{managedStops}] nativeaot=[{nativeStops}]");

            async Task<string> CheckStopsAsync(string command, string[] arguments, string directory, string route)
            {
                foreach (var (name, status) in BehaviorRunner.Stops)
                {
                    var (code, text) = await ChildProcess.RunAsync(
                        command,
                        arguments,
                        directory,
                        standardInput: name + ".\n",
                        timeout: TimeSpan.FromSeconds(30)
                    );
                    if (text.ReplaceLineEndings("\n") != name + "\n")
                        return $"{name} unexpected output: {text}";
                    if (code != status)
                        return $"{name} expected exit {status}, got {code}";
                }
                if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is { Length: > 0 } evidence)
                    await File.WriteAllLinesAsync(
                        Path.Combine(evidence, $"effects-{language}-{route}.txt"),
                        BehaviorRunner.Stops.Select(item => item.Name),
                        token
                    );
                return "";
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static string TraceDifferences(PrologLanguageMode mode, string trace)
    {
        Assert.EndsWith("\n", trace.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        using var reader = new StringReader(trace);
        List<string> differences = [];
        Check("profile", [mode == PrologLanguageMode.StrictIso ? "strict_iso" : "modern"]);
        foreach (var (predicate, _, _, answers) in BehaviorRunner.Cases)
            Check(predicate, answers);
        Assert.Null(reader.ReadLine());
        return string.Join("; ", differences);

        void Check(string name, string[] expected)
        {
            List<string> actual = [];
            while (true)
            {
                var line = reader.ReadLine();
                Assert.NotNull(line);
                if (line == name)
                    break;
                actual.Add(line);
            }
            if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
                differences.Add($"{name} expected [{string.Join(",", expected)}] got [{string.Join(",", actual)}]");
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void MalformedSourceRequiresTheSameDiagnosticBeforeEmission(PrologLanguageMode mode)
    {
        const string file = "malformed.pl";
        var text = Fixture(file);
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(text, file);
        Assert.False(loaded.Success);
        Check(loaded.Diagnostics);
        Record(mode, "reject-consult", malformed: true);
        var generated = CompiledProgramEmitter.Generate([(file, text)], "Invalid", [], mode, out var diagnostics);
        Check(diagnostics);
        Assert.Empty(generated);
        Record(mode, "reject-csharp", malformed: true);
        using var image = new MemoryStream();
        Check(IlAssemblyEmitter.Emit([(file, text)], "Invalid", image, mode));
        Assert.Equal(0, image.Length);
        Record(mode, "reject-il", malformed: true);

        static void Check(IReadOnlyList<Diagnostic> diagnostics)
        {
            var error = Assert.Single(diagnostics);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal("DPL0003", error.Id);
            Assert.Equal(file, error.FileName);
            Assert.Equal(new SourceSpan(7, 1, 1, 8), error.Span);
        }
    }

    [Theory]
    [InlineData("call(!)", "!", "opaque_cut answer 2 expected a, got exhaustion")]
    [InlineData("pick(a).", "", "opaque_cut answer 2 expected a, got b")]
    [InlineData(
        "opaque_cut(other).",
        "opaque_cut(other). opaque_cut(extra).",
        "opaque_cut answer 5 expected exhaustion, got extra"
    )]
    [InlineData("item(old).", "item(old). item(extra).", "snapshot answer 3 expected exhaustion, got extra")]
    [InlineData("item(old).", "item(old). item(old).", "snapshot answer 2 expected old, got first")]
    [InlineData("token(red) --> [t].", "", "grammar answer 1 expected red, got blue")]
    [InlineData("23 // (-5)", "23 div (-5)", "negative_divisor answer 1 expected truncated, got floored")]
    [InlineData("2.0 ** (-1100)", "2.0 ** (-10)", "float_limits answer 2 expected underflow, got undefined")]
    [InlineData("divisor(0).", "", "division_redo answer 2 expected recovered, got unexpected")]
    [InlineData("throw(packet(V,V))", "throw(packet(_,_))", "nested_unwind answer 1 expected copied, got outer")]
    [InlineData("once(pick(Y))", "pick(Y)", "once_scope answer 3 expected outside, got a")]
    [InlineData(
        "group_value(right, b).",
        "group_value(right, b). group_value(z, x).",
        "witness_groups answer 3 expected exhaustion, got unexpected"
    )]
    [InlineData("ticket(red).", "", "ticket_redo answer 2 expected red, got blue")]
    [InlineData("peek_char('A')", "get_char('A')", "text_input answer 1 expected restored, got exhaustion")]
    [InlineData("peek_byte(0)", "get_byte(0)", "binary_input answer 1 expected replayed, got exhaustion")]
    [InlineData("get_byte(S, B), B == 0", "peek_byte(S, B), B == 0", "input_redo answer 2 expected second, got exhaustion")]
    [InlineData("eof_action(error)", "eof_action(eof_code)", "past_end answer 1 expected text, got binary")]
    [InlineData("get_char(taken, s)", "get_char(taken, x)", "open_errors answer 1 expected protected, got exhaustion")]
    [InlineData("z(99), a(0,0)", "z(99), a(0)", "compound_order answer 1 expected arity, got name")]
    [InlineData("b-last,a-z,b-first", "b-first,a-z,b-last", "key_order answer 1 expected stable, got exhaustion")]
    [InlineData("tree(A,pair(B,A),B)", "tree(A,pair(B,B),B)", "copy_sharing answer 1 expected fresh, got independent")]
    [InlineData(
        "unify_with_occurs_check(Left, Right)",
        "Left = Right",
        "occurs_guard answer 1 expected rollback, got exhaustion"
    )]
    [InlineData("throw(loop(T,V))", "throw(loop(T,_))", "throw_cycle answer 1 expected preserved, got exhaustion")]
    [InlineData("join_atom(L, R, 'a😀b')", "join_atom(R, L, 'a😀b')", "atom_splits answer 1 expected start, got end")]
    [InlineData("slice_atom(ababa,", "slice_atom(ababb,", "atom_slices answer 1 expected overlapping, got empty")]
    [InlineData("db_front(queue_row(first))", "db_add(queue_row(first))", "db_order answer 1 expected first, got same")]
    [InlineData("local(A))), var(A)", "local(_))), var(A)", "rule_sharing answer 1 expected linked, got exhaustion")]
    [InlineData("view_row(kept).", "view_row(other).", "clause_view answer 3 expected kept, got other")]
    [InlineData("active_row(new)", "active_row(stale)", "retract_after answer 1 expected new, got stale")]
    [InlineData("record_row(V,V)", "record_row(V,_)", "selective_clear answer 2 expected survivor, got exhaustion")]
    [InlineData(
        "-> !, (X = Y ; X = again)",
        "-> true, (X = Y ; X = again)",
        "then_cut answer 3 expected exhaustion, got outside"
    )]
    [InlineData("step_row(blue).", "step_row(red).", "repeat_steps answer 2 expected blue, got red")]
    [InlineData("'malformed.in'", "'terms.in'", "malformed_term answer 1 expected recovered, got exhaustion")]
    [InlineData("'incomplete.in'", "'terms.in'", "incomplete_term answer 1 expected recovered, got exhaustion")]
    [InlineData("[49,46,50,120]", "[49,46,50]", "bad_number answer 2 expected codes, got exhaustion")]
    [InlineData("stop_with(bad)", "fail", "bad_status answer 2 expected atom, got float")]
    [InlineData(
        "functor(A, f, 255), functor(B, g, 255)",
        "functor(A, f, 2), functor(B, g, 2)",
        "heap_bound expected one memory, got [ok]"
    )]
    [InlineData("pending_choices(24)", "pending_choices(1)", "choice_bound expected one memory, got [ok]")]
    [InlineData("get_char(user_input, x)", "true", "input_fault expected one system, got [ok]")]
    [InlineData("put_char(user_output, y)", "true", "output_fault unexpected stream activity during ok")]
    [InlineData("stop_now(stop_zero) :- halt.", "stop_now(stop_zero).", "stop_zero expected Halted(0), got Success(0)")]
    [InlineData("stop_with(37)", "stop_with(38)", "stop_status expected Halted(37), got Halted(38)")]
    [InlineData("subsequence_item(a, blue).", "", "sublist_bag answer 1 expected a, got unexpected")]
    [InlineData(
        "subsequence_item(a, blue).",
        "subsequence_item(a, blue). subsequence_item(c, extra).",
        "sublist_bag answer 3 expected exhaustion, got unexpected"
    )]
    [InlineData("setof(V, subsequence_item", "bagof(V, subsequence_item", "sublist_set answer 1 expected a, got unexpected")]
    [InlineData("pair(U,V)^set_member", "set_member", "qualified_set answer 1 expected copied, got exhaustion")]
    [InlineData("C == f(A), D == f(B)", "C == f(B), D == f(A)", "unqualified_set answer 1 expected shared, got exhaustion")]
    [InlineData("Code == 124", "Code == 125", "bar_forms answer 1 expected parsed, got exhaustion")]
    [InlineData("floor(7-2)", "floor(7.0-2)", "float_type answer 1 expected computed, got large")]
    [InlineData("[97|end]), type_error", "[97,98]), type_error", "code_errors answer 2 expected tail, got range")]
    [InlineData("TooMany is Max+1", "TooMany is Max", "arity_limit answer 2 expected next, got large")]
    [InlineData("set_flag(date,", "set_flag(year,", "date_flag answer 1 expected rejected, got exhaustion")]
    [InlineData("Left \\= Right.", "Left \\== Right.", "alias_difference answer 2 expected unifiable, got exhaustion")]
    [InlineData("probe_answer(missing)", "probe_answer(first)", "negated_probe answer 2 expected propagated, got exhaustion")]
    public void FirstWrongAnswerIdentifiesTheRegression(string original, string replacement, string expected)
    {
        ArgumentNullException.ThrowIfNull(original);
        var source = Sources(false, false, Files()).Consulted;
        var index = source.IndexOf(original, StringComparison.Ordinal);
        Assert.True(index >= 0);
        var changed = source.Remove(index, original.Length).Insert(index, replacement);
        var error = Assert.Throws<InvalidOperationException>(() =>
            BehaviorRunner.Verify(
                PrologLanguageMode.StrictIso,
                false,
                false,
                null,
                changed,
                TestContext.Current.CancellationToken
            )
        );
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WrongVariableNameInOutputCannotPassOnAnswersAlone()
    {
        var source = Sources(false, false, Files()).Consulted.Replace("'X'=V", "'Z'=V", StringComparison.Ordinal);
        BehaviorRunner.Verify(PrologLanguageMode.StrictIso, false, false, null, source, TestContext.Current.CancellationToken);
        var error = Assert.Throws<InvalidOperationException>(() => VerifyFiles(Files()));
        Assert.Contains("terms.out expected", error.Message, StringComparison.Ordinal);
    }
}
