using DotProlog.Compiler;
using DotProlog.Compiler.Tests;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Execute the repository's Part 1 fixtures in fresh VM or direct IL engines.</summary>
public sealed partial class LocalIsoConformanceTests
{
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void CoreCasesThroughDirectIl(PrologLanguageMode mode)
    {
        var ids = CheckCore(mode, Read("iso_conformance.pl"));
        Record("core", mode, "managed-il-codes", ids);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReviewCasesThroughDirectIl(PrologLanguageMode mode)
    {
        var ids = CheckNamed(mode, "review");
        Record("review", mode, "managed-il", ids);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void BoundaryCasesThroughDirectIl(PrologLanguageMode mode)
    {
        var ids = CheckNamed(mode, "boundary");
        Record("boundary", mode, "managed-il", ids);
    }

    [Fact]
    public void CoreMismatchIdentifiesTheScenario()
    {
        var source = Read("iso_conformance.pl").Replace("atom(atom), success", "atom(atom), failure", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() => CheckCore(PrologLanguageMode.StrictIso, source));
        Assert.Contains("FAIL '8.3.2/atom'", error.Message, StringComparison.Ordinal);
        Assert.Contains("expected failure | got success", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewRejectsMissingAnswer()
    {
        var source = Read("strict_iso_review.pl").Replace("xor(9,5), X == 12", "xor(9,5), X == 13", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckNamed(PrologLanguageMode.StrictIso, "review", source: source)
        );
        Assert.Equal("StrictIso/direct-il/xor_value: expected one answer and exhaustion, observed 0.", error.Message);
    }

    [Fact]
    public void BoundaryRejectsExtraAnswer()
    {
        var source = Read("iso_builtin_boundaries.pl")
            .Replace("A is 4294967296 *", "(true ; true), A is 4294967296 *", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckNamed(PrologLanguageMode.Modern, "boundary", source: source)
        );
        Assert.Equal("Modern/direct-il/integer_product: expected one answer and exhaustion, observed 2.", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedReplaySkipsOtherGoalsAndChecksExhaustion(bool directIl)
    {
        const string source = """
            boundary_case(before, assertz(leaked)).
            boundary_case(selected, \+ current_predicate(leaked/0)).
            boundary_case(missing, fail).
            boundary_case(extra, (true ; true)).

            """;
        string[] Replay(string name) => CheckNamed(PrologLanguageMode.Modern, "boundary", directIl, name, source);
        Assert.Equal("selected", Assert.Single(Replay("selected")));
        var missing = Assert.Throws<InvalidOperationException>(() => Replay("missing"));
        Assert.Contains("observed 0.", missing.Message, StringComparison.Ordinal);
        var extra = Assert.Throws<InvalidOperationException>(() => Replay("extra"));
        Assert.Contains("observed 2.", extra.Message, StringComparison.Ordinal);
    }

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "conformance", file));

    private static string[] ReplayRoutes(string id, bool includeMatrix = false) =>
        id.Split('#')[0] switch
        {
            "reader" => ["source", "stream"],
            "differential" or "property" => includeMatrix ? ["vm-il", "matrix"] : ["vm-il"],
            _ => ["vm", "il"],
        };

    private static IEnumerable<(string Id, PrologLanguageMode Mode, string Route)> ReplayRows(IEnumerable<string> defaults)
    {
        var id = Environment.GetEnvironmentVariable("DOTPROLOG_ISO_CASE_ID");
        if (id is null && Environment.GetEnvironmentVariable("DOTPROLOG_ISO_GROUP") is { } path)
        {
            foreach (var line in File.ReadLines(path))
            {
                if (
                    line.Split('\t') is not [var name, var mode, var route]
                    || mode is not ("StrictIso" or "Modern")
                    || !ReplayRoutes(name, includeMatrix: true).Contains(route, StringComparer.Ordinal)
                )
                    throw new InvalidDataException($"Invalid ISO replay row in {path}.");
                yield return (name, mode == "StrictIso" ? PrologLanguageMode.StrictIso : PrologLanguageMode.Modern, route);
            }
            yield break;
        }

        foreach (var name in id is null ? defaults : [id])
        foreach (var route in ReplayRoutes(name))
        {
            yield return (name, PrologLanguageMode.StrictIso, route);
            yield return (name, PrologLanguageMode.Modern, route);
        }
    }

    public static TheoryData<string, PrologLanguageMode, bool> CoreReplayCases()
    {
        TheoryData<string, PrologLanguageMode, bool> rows = [];
        foreach (var (id, mode, route) in ReplayRows(["8.14.5/enable_disable"]))
            if (route is "vm" or "il")
                rows.Add(id, mode, route == "il");
        return rows;
    }

    public static TheoryData<string, PrologLanguageMode, string> ReaderReplayCases()
    {
        TheoryData<string, PrologLanguageMode, string> rows = [];
        foreach (var (id, mode, route) in ReplayRows(["reader#integer.rational"]))
            if (route is "source" or "stream")
                // xUnit truncates string arguments after 50 characters. These labels must be lossless in XML.
                rows.Add(
                    new TheoryDataRow<string, PrologLanguageMode, string>(id, mode, route) { Label = $"{id} {mode} {route}" }
                );
        return rows;
    }

    [Fact]
    public void ReaderReplayInventoryMatchesCorpus()
    {
        var mapped = Read("evidence.tsv")
            .Split('\n')
            .Select(line => line.Split('\t'))
            .Where(fields => fields is [_, _, _, "reader", _])
            .SelectMany(fields => fields[4].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal);
        Assert.Equal(
            IsoReaderCorpus.Ids.Select(Uri.EscapeDataString).Order(StringComparer.Ordinal),
            mapped.Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [MemberData(nameof(ReaderReplayCases))]
    public void ReplayReaderCase(string id, PrologLanguageMode mode, string route)
    {
        ArgumentNullException.ThrowIfNull(id);
        // Keep escaped IDs in plans and test names. Decode once, only for the corpus lookup.
        Assert.StartsWith("reader#", id, StringComparison.Ordinal);
        var key = Uri.UnescapeDataString(id["reader#".Length..]);
        Assert.Equal(id, "reader#" + Uri.EscapeDataString(key));
        if (route == "source")
            IsoReaderCorpus.CheckSource(key, mode);
        else
        {
            Assert.Equal("stream", route);
            IsoReaderCorpus.CheckStream(key, mode);
        }
    }

    [Theory]
    [MemberData(nameof(CoreReplayCases))]
    public void ReplayCoreCase(string id, PrologLanguageMode mode, bool directIl)
    {
        ArgumentNullException.ThrowIfNull(id);
        // Keep the method name and unqualified core IDs compatible with saved xUnit reports.
        // Only full-suite entry points call Record.
        if (id.Split('#') is not [var suite, var name])
        {
            CheckReplay(mode, Read("iso_conformance.pl"), id, directIl);
            return;
        }

        Assert.Matches(@"\A[a-z][a-z0-9_]*\z", name);
        var executed = suite switch
        {
            "review" or "boundary" => CheckNamed(mode, suite, directIl, name),
            "host" => CheckHost(mode, directIl, name),
            "profile" => CheckProfile(mode, directIl, name),
            _ => throw new InvalidDataException($"Unknown ISO replay suite {suite}."),
        };
        Assert.Equal(name, Assert.Single(executed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplayExecutesOnlyTheRequestedGoalAndChecksItsOutcome(bool directIl)
    {
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var source =
            Read("iso_conformance.pl")
            + """

                iso_case('1.1/before', assertz(replay_leak), success).
                iso_case('1.1/selected', \+ current_predicate(replay_leak/0), success).
                iso_case('1.1/wrong', fail, success).

                """;
        CheckReplay(mode, source, "1.1/selected", directIl);
        var error = Assert.Throws<InvalidOperationException>(() => CheckReplay(mode, source, "1.1/wrong", directIl));
        Assert.Contains("FAIL '1.1/wrong'", error.Message, StringComparison.Ordinal);
        Assert.Contains("expected success | got failure", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("8.2.1/unknown", 0)]
    [InlineData("8.2.1/bind", 2)]
    public void ReplayRequiresExactlyOneDeclaration(string id, int expected)
    {
        var source = Read("iso_conformance.pl") + "\niso_case('8.2.1/bind', true, success).\n";
        var error = Assert.Throws<InvalidOperationException>(() => CheckReplay(PrologLanguageMode.Modern, source, id, true));
        Assert.Contains($"Expected one declaration for '{id}', found {expected}", error.Message, StringComparison.Ordinal);
    }

    private static void CheckReplay(PrologLanguageMode mode, string source, string id, bool directIl)
    {
        // Only a literal clause/scenario ID may be interpolated into the Prolog query.
        Assert.Matches(@"\A[0-9]+(?:\.[0-9]+)+/[a-z][a-z0-9_]*\z", id);
        var lines = RunCore(mode, source, directIl, id);
        var line = Assert.Single(lines);
        if (line != $"PASS '{id}'")
            throw new InvalidOperationException($"{mode}/{(directIl ? "direct-il" : "vm")}: {line}");
    }

    private static string[] CheckCore(PrologLanguageMode mode, string source)
    {
        var lines = RunCore(mode, source, directIl: true);
        Assert.Equal(605, lines.Length);
        Assert.Equal("cases 604", lines[^1]);
        List<string> ids = [];
        foreach (var line in lines.AsSpan(0, 604))
        {
            if (!line.StartsWith("PASS ", StringComparison.Ordinal))
                throw new InvalidOperationException($"{mode}/direct-il: {line}");
            ids.Add(line["PASS ".Length..].Trim('\''));
        }
        Assert.All(ids, id => Assert.Contains("/", id, StringComparison.Ordinal));
        Assert.Distinct(ids);
        return [.. ids];
    }

    private static string[] RunCore(PrologLanguageMode mode, string source, bool directIl, string? id = null)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-core-");
        try
        {
            // Keep the fixture's stream captures private even when the VM suite runs concurrently.
            var prefix = Path.Combine(root.FullName, "iso_conformance_")
                .Replace('\\', '/')
                .Replace("'", "''", StringComparison.Ordinal);
            source = source.Replace("'iso_conformance_", "'" + prefix, StringComparison.Ordinal);
            var flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes };
            using var output = new StringWriter();
            if (directIl)
                return RunCompiled(mode, flags, source, Execute);

            using var vm = new PrologEngine(mode, flags) { Input = TextReader.Null };
            vm.Machine.CancellationToken = TestContext.Current.CancellationToken;
            Assert.Empty(vm.ConsultText(source, "iso_conformance.pl").Diagnostics);
            Assert.Equal(RunResult.Success, vm.RunPendingGoals());
            return Execute(vm);

            string[] Execute(PrologEngine engine)
            {
                engine.Output = output;
                if (directIl)
                {
                    RequireTarget(engine, "iso_case", 3);
                    RequireTarget(engine, "run_conformance", id is null ? 0 : 1);
                    RequireTarget(engine, "run_case", 3);
                    RequireTarget(engine, "outcome", 2);
                }
                var goal = id is null ? "run_conformance" : $"run_conformance('{id}')";
                var result = engine.RunGoal(goal, out var diagnostics);
                Assert.Empty(diagnostics);
                if (result != RunResult.Success)
                    throw new InvalidOperationException(
                        $"{mode}/{(directIl ? "direct-il" : "vm")}: {goal} returned {result}. {output}"
                    );
                return output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static string[] CheckNamed(
        PrologLanguageMode mode,
        string suite,
        bool directIl = true,
        string? selected = null,
        string? source = null
    )
    {
        var (file, cases, runner, expected) = suite switch
        {
            "review" => ("strict_iso_review.pl", "iso_review_case", "run_iso_review_case", 125),
            "boundary" => ("iso_builtin_boundaries.pl", "boundary_case", "run_boundary_case", 30),
            _ => throw new ArgumentOutOfRangeException(nameof(suite)),
        };
        source ??= Read(file);
        // Preserve the host query on the VM and emit the call as a clause on IL.
        var boundary = suite == "boundary";
        if (boundary && directIl)
            source += "\nrun_boundary_case(Name) :- boundary_case(Name, Goal), call(Goal).\n";
        return RunFixture(
            mode,
            directIl,
            [(file, source)],
            TextWriter.Null,
            engine =>
            {
                RequireTarget(engine, cases, 2, directIl);
                if (!boundary || directIl)
                    RequireTarget(engine, runner, 1, directIl);
                string[] ids;
                if (selected is null)
                {
                    ids = engine
                        .Query($"{cases}(Name, _)")
                        .Solutions()
                        .Select(s => Assert.IsType<PrologAtom>(s["Name"]).Name)
                        .ToArray();
                    Assert.Equal(expected, ids.Length);
                    Assert.Distinct(ids);
                }
                else
                {
                    // Resolve exactly one declaration without enumerating every unrelated goal.
                    Assert.Single(engine.Query($"{cases}({selected}, _)").Solutions().Take(2));
                    ids = [selected];
                }
                foreach (var id in ids)
                {
                    var goal = boundary && !directIl ? $"boundary_case({id}, Goal), call(Goal)" : $"{runner}({id})";
                    var count = engine.Query(goal).Solutions().Take(2).Count();
                    if (count != 1)
                        throw new InvalidOperationException(
                            $"{mode}/{(directIl ? "direct-il" : "vm")}/{id}: expected one answer and exhaustion, observed {count}."
                        );
                }
                return ids;
            }
        );
    }

    private static T RunFixture<T>(
        PrologLanguageMode mode,
        bool directIl,
        IReadOnlyList<(string Name, string Text)> sources,
        TextWriter output,
        Func<PrologEngine, T> check
    )
    {
        if (directIl)
            return RunCompiled(mode, PrologFlagOverrides.None, sources, output, check);

        using var engine = new PrologEngine(mode) { Input = TextReader.Null, Output = output };
        engine.Machine.CancellationToken = TestContext.Current.CancellationToken;
        foreach (var (name, text) in sources)
            Assert.Empty(engine.ConsultText(text, name).Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        return check(engine);
    }

    private static string[] RunCompiled(
        PrologLanguageMode mode,
        PrologFlagOverrides flags,
        string source,
        Func<PrologEngine, string[]> check
    ) => RunCompiled(mode, flags, [("local_iso.pl", source)], TextWriter.Null, check);

    private static T RunCompiled<T>(
        PrologLanguageMode mode,
        PrologFlagOverrides flags,
        IReadOnlyList<(string Name, string Text)> sources,
        TextWriter output,
        Func<PrologEngine, T> check
    )
    {
        var model = CompiledProgramBuilder.Compile(sources, [], mode, flags, out var diagnostics, indexFirstArgument: true);
        Assert.Empty(diagnostics);
        Assert.NotNull(model);
        return LogtalkConformanceTests.WithDirectIl(
            model,
            install =>
            {
                using var engine = new PrologEngine(mode, flags) { Input = TextReader.Null, Output = output };
                engine.Machine.CancellationToken = TestContext.Current.CancellationToken;
                Assert.Equal(RunResult.Success, engine.RunInitializers(install(engine)));
                return check(engine);
            }
        );
    }

    private static void RequireTarget(PrologEngine engine, string name, int arity, bool directIl = true)
    {
        var program = engine.Program;
        var id = program.Symbols.InternFunctor(name, arity);
        Assert.True(
            program.IsDefined(id) && BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)) == directIl,
            $"Expected {(directIl ? "direct IL" : "bytecode")} for {name}/{arity}."
        );
    }

    private static void Record(string suite, PrologLanguageMode mode, string route, string[] ids)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory)
            return;
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, $"{suite}-{mode}-{route}.txt"), ids);
    }
}
