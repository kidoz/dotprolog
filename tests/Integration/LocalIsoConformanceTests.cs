using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Execute the repository's Part 1 fixtures from emitted IL in a fresh engine for each mode.</summary>
public sealed class LocalIsoConformanceTests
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

    private static string[] CheckCore(PrologLanguageMode mode, string source)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-core-il-");
        try
        {
            // Keep the fixture's stream captures private even when the VM suite runs concurrently.
            var prefix = Path.Combine(root.FullName, "iso_conformance_")
                .Replace('\\', '/')
                .Replace("'", "''", StringComparison.Ordinal);
            source = source.Replace("'iso_conformance_", "'" + prefix, StringComparison.Ordinal);
            var flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes };
            using var output = new StringWriter();
            return RunCompiled(
                mode,
                flags,
                source,
                engine =>
                {
                    engine.Output = output;
                    RequireCompiled(engine, "iso_case", 3);
                    RequireCompiled(engine, "run_conformance", 0);
                    RequireCompiled(engine, "outcome", 2);
                    Assert.Equal(RunResult.Success, engine.RunGoal("run_conformance", out _));
                    var lines = output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    Assert.Equal(605, lines.Length);
                    Assert.Equal("cases 604", lines[^1]);
                    List<string> ids = [];
                    foreach (var line in lines.AsSpan(0, 604))
                    {
                        if (!line.StartsWith("PASS ", StringComparison.Ordinal))
                            throw new InvalidOperationException($"{mode}/direct-il: {line}");
                        var id = line["PASS ".Length..].Trim('\'');
                        if (id.Contains('/'))
                            ids.Add(id);
                    }
                    Assert.Equal(174, ids.Count);
                    Assert.Distinct(ids);
                    return [.. ids];
                }
            );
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
    )
    {
        var model = CompiledProgramBuilder.Compile(
            [("local_iso.pl", source)],
            [],
            mode,
            flags,
            out var diagnostics,
            indexFirstArgument: true
        );
        Assert.Empty(diagnostics);
        Assert.NotNull(model);
        return LogtalkConformanceTests.WithDirectIl(
            model,
            install =>
            {
                using var engine = new PrologEngine(mode, flags) { Input = TextReader.Null, Output = TextWriter.Null };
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
