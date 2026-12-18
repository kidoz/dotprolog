using System.Globalization;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    public static TheoryData<uint> GeneratedSeeds()
    {
        var first = Environment.GetEnvironmentVariable("DOTPROLOG_SWI_SEED");
        var length = Environment.GetEnvironmentVariable("DOTPROLOG_SWI_COUNT");
        var seed = uint.Parse(first ?? "0", NumberStyles.None, CultureInfo.InvariantCulture);
        var count = int.Parse(length ?? (first == null ? "16" : "1"), NumberStyles.None, CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 256);
        TheoryData<uint> result = [];
        for (var i = 0; i < count; i++)
            result.Add(checked(seed + (uint)i));
        return result;
    }

    [Fact]
    public void GeneratedProgramsReplayWithoutSwi()
    {
        var (source, queries) = GenerateProgram(2);
        Assert.Equal(20, queries.Length);
        Assert.Distinct(queries);
        Assert.Equal(source, GenerateProgram(2).Source);
        Assert.NotEqual(source, GenerateProgram(uint.MaxValue).Source);
        // The repeated successful condition must commit before the then branch.
        // These observations also guard ordinary failure and duplicate preservation.
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        engine.ConsultOrThrow(source, "seed-2.pl");
        long[] Answers(string goal) =>
            [.. engine.Query(goal).Solutions().Take(65).Select(row => Assert.IsType<PrologInteger>(row["X"]).Value)];
        Assert.Equal([-2L, 4, -2, 3, 3, -4, -2], Answers("dp_all(X)"));
        Assert.Empty(Answers("dp_none(X)"));
        Assert.Equal([3L, -2], Answers("dp_branch(X)"));
    }

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public async Task GeneratedProgramsMatchSwi(uint seed)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 for SWI comparisons."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        var (source, queries) = GenerateProgram(seed);
        var id = "seed-" + seed.ToString(CultureInfo.InvariantCulture);
        var token = TestContext.Current.CancellationToken;
        var report = Environment.GetEnvironmentVariable("DOTPROLOG_SWI_REPORT_DIRECTORY");
        var directory = Directory.CreateTempSubdirectory("dotprolog-swi-seed-");
        try
        {
            var file = id + ".pl";
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, file), source, token);
            if (!string.IsNullOrEmpty(report))
            {
                Directory.CreateDirectory(report);
                await File.WriteAllTextAsync(Path.Combine(report, file), source, token);
            }
            // One line per query. Failure after each write forces redo. A bare name
            // denotes ordinary failure, while missing or out-of-order lines are invalid.
            var driver = string.Concat(queries.Select(q => $"write({q}),({q}(X),write(' '),write(X),fail;nl),"));
            var (exit, log) = await ChildProcess.RunAsync(
                swipl!,
                ["-f", "none", "-q", "-s", file, "-g", driver + "flush_output(user_output)", "-t", "halt"],
                directory.FullName
            );
            if (!string.IsNullOrEmpty(report))
                await File.WriteAllTextAsync(Path.Combine(report, $"{id}-swi.txt"), log, token);
            Assert.True(exit == 0, $"SWI failed for {id}: {log}\n{source}");
            var reference = log.ReplaceLineEndings("\n").Split('\n');
            Assert.True(
                reference.Length == queries.Length + 1 && reference[^1].Length == 0,
                $"Incomplete SWI trace for {id}: {log}"
            );
            var expected = new long[queries.Length][];
            for (var i = 0; i < queries.Length; i++)
            {
                var fields = reference[i].Split(' ');
                Assert.Equal(queries[i], fields[0]);
                expected[i] =
                [
                    .. fields
                        .Skip(1)
                        .Select(value => long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
                ];
                Assert.InRange(expected[i].Length, 0, 64);
            }

            foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            {
                Verify(mode, null);
                var model = CompiledProgramBuilder.Compile(
                    [(file, source)],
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
                        Verify(mode, install);
                        return true;
                    }
                );
            }

            void Verify(PrologLanguageMode mode, Func<PrologEngine, int[]>? install)
            {
                var route = $"{mode}-{(install == null ? "vm" : "il")}";
                using var observed = string.IsNullOrEmpty(report)
                    ? null
                    : File.CreateText(Path.Combine(report, $"{id}-{route}.txt"));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                using var output = new StringWriter();
                using var engine = new PrologEngine(mode)
                {
                    Input = TextReader.Null,
                    Output = output,
                    Error = output,
                };
                engine.Machine.CancellationToken = deadline.Token;
                if (install == null)
                    engine.ConsultOrThrow(source, file);
                else
                    Assert.Equal(RunResult.Success, engine.RunInitializers(install(engine)));

                for (var i = 0; i < queries.Length; i++)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    var q = queries[i];
                    var target = engine.Program.Symbols.InternFunctor(q, 1);
                    Assert.True(engine.Program.IsDefined(target));
                    Assert.Equal(install != null, BytecodeProgram.IsCompiledTarget(engine.Program.EntryPointOf(target)));
                    var actual = engine
                        .Query($"{q}(X)")
                        .Solutions()
                        .Take(65)
                        .Select(row => Assert.IsType<PrologInteger>(row["X"]).Value)
                        .ToArray();
                    observed?.WriteLine(actual.Length == 0 ? q : $"{q} {string.Join(" ", actual)}");
                    if (!expected[i].SequenceEqual(actual))
                        throw new InvalidOperationException(
                            $"DOTPROLOG_SWI_SEED={seed} {route}/{q}(X) expected [{string.Join(",", expected[i])}], got [{string.Join(",", actual)}].\n{source}"
                        );
                }
                Assert.True(output.GetStringBuilder().Length == 0, $"Unexpected output for {id}/{route}: {output}");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static (string Source, string[] Queries) GenerateProgram(uint seed)
    {
        // Fixed arithmetic keeps replay independent of System.Random versions.
        var state = seed;
        int Next(int limit)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (int)((state >> 8) % (uint)limit);
        }
        var values = Enumerable.Range(0, 4 + Next(4)).Select(_ => Next(13) - 6).ToArray();
        values[^1] = values[0];
        int Pick() => values[Next(values.Length)];
        var source = new StringBuilder();
        List<string> queries = [];
        void Query(string name, string body)
        {
            queries.Add(name);
            source.AppendLine($"{name}(X) :- {body}.");
        }
        foreach (var value in values)
            source.AppendLine($"dp_value({value}).");
        foreach (var value in values)
            source.AppendLine($"dp_edge({value}, {Pick()}).");
        source.AppendLine("dp_each([X|_], X). dp_each([_|T], X) :- dp_each(T, X).");
        source.AppendLine($"dp_token({Pick()}) --> [{values[0]}].");
        source.AppendLine($"dp_token({Pick()}) --> [{Pick()}].");
        source.AppendLine("dp_token(X) --> [X].");
        var divisor = (1 + Next(6)) * (Next(2) == 0 ? 1 : -1);
        Query("dp_all", "dp_value(X)");
        Query("dp_none", "dp_value(X), X > 6");
        Query("dp_cut", "dp_value(X), !");
        source.AppendLine($"dp_cut({Pick()}).");
        Query("dp_opaque", "dp_value(X), call(!)");
        source.AppendLine($"dp_opaque({Pick()}).");
        Query("dp_branch", $"(dp_value(Y), Y = {Pick()} -> (X = Y ; X = {Pick()}) ; X = {Pick()})");
        Query("dp_redo", $"catch((dp_value(X) ; throw(late)), late, (X = {Pick()} ; X = {Pick()}))");
        Query("dp_join", $"dp_edge({Pick()}, Y), dp_edge(Y, X)");
        Query("dp_rollback", $"(pair(X,X) = pair({Pick()},99) ; var(X), dp_value(X))");
        Query("dp_div", $"dp_value(Y), (X is Y // {divisor} ; X is Y rem {divisor} ; X is Y mod {divisor})");
        Query("dp_parse", $"phrase(dp_token(X), [{values[0]},{Pick()}], [_])");
        Query("dp_sort", "findall(Y, dp_value(Y), Bag), sort(Bag, Set), dp_each(Set, X)");
        Query("dp_negate", $"dp_value(X), \\+ dp_edge(X, {Pick()})");
        for (var i = 0; i < 8; i++)
            Query("dp_tree" + i.ToString(CultureInfo.InvariantCulture), Goal(3));
        return (source.ToString(), [.. queries]);

        // Every successful path binds X to a small integer. Alternatives add
        // answer counts and a condition commits before either branch executes.
        string Goal(int depth)
        {
            if (depth == 0)
                return Next(4) switch
                {
                    0 => "dp_value(X)",
                    1 => $"dp_edge({Pick()}, X)",
                    2 => $"X = {Pick()}",
                    _ => $"(X = {Pick()}, fail)",
                };
            var child = Goal(depth - 1);
            return Next(8) switch
            {
                0 => $"({child} ; {Goal(depth - 1)})",
                1 => $"({child}, !)",
                2 => $"call(({child}))",
                3 => $"once(({child}))",
                4 => $"({child} -> {Goal(depth - 1)} ; {Goal(depth - 1)})",
                5 => $"(\\+ (X = {Pick()}, fail), {child})",
                6 => $"catch(({child} ; throw(retry)), retry, X = {Pick()})",
                _ => $"({child}, X \\= {Pick()})",
            };
        }
    }
}
