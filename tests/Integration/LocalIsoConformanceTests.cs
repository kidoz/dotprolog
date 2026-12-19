using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Execute the repository's Part 1 fixtures from emitted IL in a fresh engine for each mode.</summary>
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
        var ids = CheckNamed(mode, Read("strict_iso_review.pl"), "iso_review_case", "run_iso_review_case", 125);
        Record("review", mode, "managed-il", ids);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void BoundaryCasesThroughDirectIl(PrologLanguageMode mode)
    {
        var ids = CheckNamed(mode, Read("iso_builtin_boundaries.pl"), "boundary_case", "run_boundary_case", 30);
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
            CheckNamed(PrologLanguageMode.StrictIso, source, "iso_review_case", "run_iso_review_case", 125)
        );
        Assert.Equal("StrictIso/direct-il/xor_value: expected one answer and exhaustion, observed 0.", error.Message);
    }

    [Fact]
    public void BoundaryRejectsExtraAnswer()
    {
        var source = Read("iso_builtin_boundaries.pl")
            .Replace("A is 4294967296 *", "(true ; true), A is 4294967296 *", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckNamed(PrologLanguageMode.Modern, source, "boundary_case", "run_boundary_case", 30)
        );
        Assert.Equal("Modern/direct-il/integer_product: expected one answer and exhaustion, observed 2.", error.Message);
    }

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "conformance", file));

    public static TheoryData<string, PrologLanguageMode, bool> CoreReplayCases()
    {
        var id = Environment.GetEnvironmentVariable("DOTPROLOG_ISO_CASE_ID");
        if (id is null && Environment.GetEnvironmentVariable("DOTPROLOG_ISO_GROUP") is { } path)
        {
            TheoryData<string, PrologLanguageMode, bool> rows = [];
            foreach (var line in File.ReadLines(path))
            {
                if (
                    line.Split('\t') is not [var name, var mode, var engine]
                    || mode is not ("StrictIso" or "Modern")
                    || engine is not ("vm" or "il")
                )
                    throw new InvalidDataException($"Invalid ISO replay row in {path}.");
                rows.Add(name, mode == "StrictIso" ? PrologLanguageMode.StrictIso : PrologLanguageMode.Modern, engine == "il");
            }
            return rows;
        }

        // Exercise a state-dependent case when no replay was requested.
        id ??= "8.14.5/enable_disable";
        return new()
        {
            { id, PrologLanguageMode.StrictIso, false },
            { id, PrologLanguageMode.StrictIso, true },
            { id, PrologLanguageMode.Modern, false },
            { id, PrologLanguageMode.Modern, true },
        };
    }

    [Theory]
    [MemberData(nameof(CoreReplayCases))]
    public void ReplayCoreCase(string id, PrologLanguageMode mode, bool directIl)
    {
        // A replay never calls Record, even when an evidence directory is configured.
        CheckReplay(mode, Read("iso_conformance.pl"), id, directIl);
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
                    RequireCompiled(engine, "iso_case", 3);
                    RequireCompiled(engine, "run_conformance", id is null ? 0 : 1);
                    RequireCompiled(engine, "run_case", 3);
                    RequireCompiled(engine, "outcome", 2);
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

    private static string[] CheckNamed(PrologLanguageMode mode, string source, string cases, string runner, int expected)
    {
        // The VM boundary suite supplies the call from C#. Emit that call as a clause here.
        if (cases == "boundary_case")
            source += "\nrun_boundary_case(Name) :- boundary_case(Name, Goal), call(Goal).\n";
        return RunCompiled(
            mode,
            PrologFlagOverrides.None,
            source,
            engine =>
            {
                RequireCompiled(engine, cases, 2);
                RequireCompiled(engine, runner, 1);
                var ids = engine
                    .Query($"{cases}(Name, _)")
                    .Solutions()
                    .Select(s => Assert.IsType<PrologAtom>(s["Name"]).Name)
                    .ToArray();
                Assert.Equal(expected, ids.Length);
                Assert.Distinct(ids);
                foreach (var id in ids)
                {
                    var count = engine.Query($"{runner}({id})").Solutions().Take(2).Count();
                    if (count != 1)
                        throw new InvalidOperationException(
                            $"{mode}/direct-il/{id}: expected one answer and exhaustion, observed {count}."
                        );
                }
                return ids;
            }
        );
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

    private static void RequireCompiled(PrologEngine engine, string name, int arity)
    {
        var program = engine.Program;
        var id = program.Symbols.InternFunctor(name, arity);
        Assert.True(
            program.IsDefined(id) && BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)),
            $"Expected direct IL for {name}/{arity}."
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
