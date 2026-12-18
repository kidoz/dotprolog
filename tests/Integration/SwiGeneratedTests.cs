using System.Globalization;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    public static TheoryData<uint> GeneratedSeeds() => new(SeedRange());

    internal static uint[] SeedRange()
    {
        var first = Environment.GetEnvironmentVariable("DOTPROLOG_SWI_SEED");
        var length = Environment.GetEnvironmentVariable("DOTPROLOG_SWI_COUNT");
        var seed = uint.Parse(first ?? "0", NumberStyles.None, CultureInfo.InvariantCulture);
        var count = int.Parse(length ?? (first == null ? "16" : "1"), NumberStyles.None, CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 256);
        var result = new uint[count];
        for (var i = 0; i < count; i++)
            result[i] = checked(seed + (uint)i);
        return result;
    }

    internal sealed record ReplayProgram(string File, string Source, string[] Queries, string[][] Expected);

    // Offline differential check. The saved SWI tests independently check this same
    // generator. Here the VM supplies the trace and the database has its own model.
    internal static ReplayProgram VerifiedProgram(uint seed, CancellationToken token)
    {
        var (source, queries, database) = GenerateProgram(seed);
        Assert.Equal(40, queries.Length);
        Assert.Distinct(queries);
        var file = $"seed-{seed}.pl";
        var expected = SwiProgramRunner
            .Run(PrologLanguageMode.StrictIso, file, source, null, queries, token)
            .Select(ParseAnswers)
            .ToArray();
        Assert.Equal(queries.Length, expected.Length);
        foreach (var item in database)
            Assert.Equal(item.Expected, expected[Array.IndexOf(queries, item.Query)]);

        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
        foreach (var compiled in new[] { false, true })
        {
            if (!compiled && mode == PrologLanguageMode.StrictIso)
                continue;
            var route = new GeneratedRoute(seed, mode, compiled);
            var mismatch = CheckProgram(route, source, queries, expected, null, token);
            if (mismatch != null)
                throw new InvalidOperationException(
                    $"Seed {seed} {route.Name}/{mismatch.Query} expected [{string.Join(",", mismatch.Expected)}], got [{string.Join(",", mismatch.Actual)}]."
                );
        }
        return new(file, source, queries, expected);
    }

    [Fact]
    public void GeneratedProgramsReplayWithoutSwi()
    {
        var (source, queries, _) = GenerateProgram(2);
        Assert.Equal(40, queries.Length);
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

    [Fact]
    public void StructuredAnswersReplayWithoutSwi()
    {
        var source = GenerateProgram(2).Source;
        string[] queries =
        [
            "dp_alias",
            "dp_merge",
            "dp_bind",
            "dp_undo",
            "dp_copy",
            "dp_recover",
            "dp_raise",
            "dp_nested",
            "dp_error",
            "dp_collect",
        ];
        var results = SwiProgramRunner
            .Run(PrologLanguageMode.StrictIso, "seed-2.pl", source, null, queries, TestContext.Current.CancellationToken)
            .ToArray();
        Assert.Equal(["pair(A,A)", "pair(A,B)", "pair(A,A)"], results[0]);
        Assert.Equal(["link(A,A,[-4|A])"], results[1]);
        Assert.Equal(["bound(-4,[-4])"], results[2]);
        Assert.Equal(["restored(A,A)"], results[3]);
        Assert.Equal(["copies(box(A,[A,4]),box(B,[B,4]))"], results[4]);
        Assert.Equal(["recovered(-2,[A,A])"], results[5]);
        Assert.Equal(["before(-4)", "!problem(-4,[A,A])"], results[6]);
        Assert.Equal(["!outer(3)"], results[7]);
        Assert.Equal(["caught(evaluation_error(zero_divisor))"], results[8]);
        Assert.Equal(["[cell(-2,A,A),cell(4,B,B),cell(-2,C,C),cell(3,D,D),cell(3,E,E),cell(-4,F,F),cell(-2,G,G)]"], results[9]);
    }

    [Fact]
    public void ThrownTermsMustEndTheAnswerStream()
    {
        Assert.Throws<InvalidDataException>(() => ParseAnswers(["!late", "ok"]));
        Assert.Throws<InvalidDataException>(() => ParseAnswers(["ok", "!"]));
        Assert.Throws<InvalidDataException>(() => ParseAnswers(["ok", ""]));
    }

    [Fact]
    public async Task ShrinkingPreservesTheMutablePredicate()
    {
        var (source, _, database) = GenerateProgram(2);
        var item = Assert.Single(database, item => item.Query == "dp_db_snapshot");
        var result = await SwiProgramShrinker.ReduceAsync(
            source,
            item.Query,
            _ => Task.FromResult(true),
            TestContext.Current.CancellationToken
        );
        Assert.Contains(":- dynamic(dp_store_snapshot/1).", result.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("dp_store_steps", result.Source, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public void DatabaseProgramsMatchOrderedModel(uint seed)
    {
        var database = GenerateProgram(seed).Database;
        Assert.Equal(8, database.Length);
        var source = string.Concat(database.Select(item => item.Source));
        var queries = database.Select(item => item.Query).ToArray();
        var expected = database.Select(item => item.Expected).ToArray();
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
        foreach (var compiled in new[] { false, true })
        {
            var route = new GeneratedRoute(seed, mode, compiled);
            var mismatch = CheckProgram(route, source, queries, expected, null, TestContext.Current.CancellationToken);
            if (mismatch != null)
                throw new InvalidOperationException(
                    $"Seed {seed} {route.Name}/{mismatch.Query} expected [{string.Join(",", mismatch.Expected)}], got [{string.Join(",", mismatch.Actual)}]."
                );
        }
    }

    [Fact]
    public async Task ShrinkingPreservesOrderedDuplicateAnswers()
    {
        var source = GenerateProgram(2).Source;
        var result = await SwiProgramShrinker.ReduceAsync(source, "dp_branch", Reproduces, TestContext.Current.CancellationToken);
        Assert.Contains("dp_value(3).\ndp_value(3).", result.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("dp_edge", result.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("Y = 3", result.Source, StringComparison.Ordinal);
        Assert.True(await Reproduces(result.Source));

        // Model a compiler that emits a soft cut for a hard conditional.
        static Task<bool> Reproduces(string candidate) =>
            Task.FromResult(
                candidate.Contains("dp_value(3).", StringComparison.Ordinal)
                    && Answers(candidate, [3, -2])
                    && Answers(candidate.Replace(" -> ", " *-> ", StringComparison.Ordinal), [3, -2, 3, -2])
            );

        static bool Answers(string text, long[] expected)
        {
            using var engine = new PrologEngine(PrologLanguageMode.Modern);
            engine.ConsultOrThrow(text, "probe.pl");
            return engine
                .Query("dp_branch(X)")
                .Solutions()
                .Take(65)
                .Select(row => row["X"])
                .SequenceEqual(expected.Select(value => new PrologInteger(value)));
        }
    }

    [Fact]
    public async Task ShrinkingRetainsTheOriginalWhenReplayFails()
    {
        var source = GenerateProgram(2).Source;
        var result = await SwiProgramShrinker.ReduceAsync(
            source,
            "dp_cut",
            _ => Task.FromResult(false),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(source, result.Source);
        Assert.Equal(1, result.Attempts);
    }

    [Fact]
    public async Task ShrinkingStopsAtTheProbeLimitWithTheLastVerifiedSource()
    {
        var source = GenerateProgram(2).Source;
        List<string> tried = [];
        var result = await SwiProgramShrinker.ReduceAsync(
            source,
            "dp_sort",
            candidate =>
            {
                tried.Add(candidate);
                return Task.FromResult(true);
            },
            TestContext.Current.CancellationToken,
            limit: 2
        );
        Assert.Equal(2, tried.Count);
        Assert.Equal(tried[1], result.Source);
        Assert.True(result.Source.Length < source.Length);
        Assert.Contains("dp_each([X|_], X).\ndp_each([_|T], X)", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShrinkingKeepsNegatedConjunctionsGrouped()
    {
        const string source = "dp_tree0(X) :- call((\\+ (X = 0, fail), (X = 1 ; X = 2))).\n";
        var result = await SwiProgramShrinker.ReduceAsync(
            source,
            "dp_tree0",
            candidate =>
            {
                using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
                engine.ConsultOrThrow(candidate, "probe.pl");
                return Task.FromResult(
                    candidate.Contains("\\+", StringComparison.Ordinal) && engine.Query("dp_tree0(X)").Solutions().Count() == 2
                );
            },
            TestContext.Current.CancellationToken
        );
        Assert.DoesNotContain("call(", result.Source, StringComparison.Ordinal);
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
        var (source, queries, database) = GenerateProgram(seed);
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
            var (exit, log) = await RunGeneratedSwi(swipl!, directory.FullName, file, queries);
            if (!string.IsNullOrEmpty(report))
                await File.WriteAllTextAsync(Path.Combine(report, $"{id}-swi.txt"), log, token);
            Assert.True(exit == 0, $"SWI failed for {id}: {log}\n{source}");
            var reference = log.ReplaceLineEndings("\n").Split('\n');
            Assert.True(
                reference.Length == queries.Length + 1 && reference[^1].Length == 0,
                $"Incomplete SWI trace for {id}: {log}"
            );
            var expected = new string[queries.Length][];
            for (var i = 0; i < queries.Length; i++)
            {
                var fields = reference[i].Split(' ');
                Assert.Equal(queries[i], fields[0]);
                expected[i] = ParseAnswers(fields.Skip(1));
            }

            foreach (var item in database)
            {
                var index = Array.IndexOf(queries, item.Query);
                Assert.Equal(SwiProgramRunner.AnswerLine(item.Query, item.Expected), reference[index]);
            }

            foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            {
                foreach (var compiled in new[] { false, true })
                {
                    var route = new GeneratedRoute(seed, mode, compiled);
                    var trace = string.IsNullOrEmpty(report) ? null : Path.Combine(report, $"{id}-{route.Name}.txt");
                    var mismatch = CheckProgram(route, source, queries, expected, trace, token);
                    if (mismatch != null)
                    {
                        var details = await ReduceMismatch(swipl!, directory.FullName, route, mismatch, source, report, token);
                        throw new InvalidOperationException(details);
                    }
                }
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static Task<(int ExitCode, string Log)> RunGeneratedSwi(
        string swipl,
        string directory,
        string file,
        string[] queries,
        TimeSpan? timeout = null
    )
    {
        // Catch only the query, so a writer failure still fails the harness.
        // Redo undoes the variable numbering and the handler's bindings.
        const string options = "[quoted(true),numbervars(true),ignore_ops(true)]";
        var driver = string.Concat(
            queries.Select(q =>
                $"write({q}),(catch({q}(X),E,true),(var(E)->T=X,write(' ');T=E,write(' !')),"
                + $"numbervars(T,0,_),write_term(T,{options}),fail;nl),"
            )
        );
        return ChildProcess.RunAsync(
            swipl,
            ["-f", "none", "-q", "-s", file, "-g", driver + "flush_output(user_output)", "-t", "halt"],
            directory,
            timeout: timeout
        );
    }

    private sealed record GeneratedRoute(uint Seed, PrologLanguageMode Mode, bool Compiled)
    {
        internal string Name => $"{Mode}-{(Compiled ? "il" : "vm")}";
        internal string FileName => $"seed-{Seed}.pl";
    }

    private sealed record Mismatch(string Query, string[] Expected, string[] Actual);

    private static Mismatch? CheckProgram(
        GeneratedRoute route,
        string source,
        string[] queries,
        string[][] expected,
        string? trace,
        CancellationToken token
    )
    {
        if (!route.Compiled)
            return Verify(null);
        var model = CompiledProgramBuilder.Compile(
            [(route.FileName, source)],
            [],
            route.Mode,
            PrologFlagOverrides.None,
            out var diagnostics,
            indexFirstArgument: true
        );
        Assert.Empty(diagnostics);
        Assert.NotNull(model);
        return LogtalkConformanceTests.WithDirectIl(model, Verify);

        Mismatch? Verify(Func<PrologEngine, int[]>? install)
        {
            using var observed = trace == null ? null : File.CreateText(trace);
            var results = SwiProgramRunner.Run(route.Mode, route.FileName, source, install, queries, token);
            var i = 0;
            foreach (var actual in results)
            {
                var q = queries[i];
                observed?.WriteLine(SwiProgramRunner.AnswerLine(q, actual));
                if (!expected[i].SequenceEqual(actual))
                    return new(q, expected[i], actual);
                i++;
            }
            Assert.Equal(queries.Length, i);
            return null;
        }
    }

    private static string[] ParseAnswers(IEnumerable<string> fields)
    {
        var answers = fields.ToArray();
        Assert.InRange(answers.Length, 0, 64);
        for (var i = 0; i < answers.Length; i++)
        {
            var term = answers[i];
            if (term.StartsWith('!') && i == answers.Length - 1)
                term = term[1..];
            if (term.Length == 0 || !term.All(c => char.IsAsciiLetterOrDigit(c) || "_-(),[]|".Contains(c)))
                throw new InvalidDataException($"Malformed generated answer {answers[i]}.");
        }
        return answers;
    }

    private static async Task<string> ReduceMismatch(
        string swipl,
        string directory,
        GeneratedRoute route,
        Mismatch mismatch,
        string source,
        string? report,
        CancellationToken token
    )
    {
        var (query, expected, actual) = mismatch;
        var header =
            $"DOTPROLOG_SWI_SEED={route.Seed} {route.Name}/{query}(X) expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}].";
        if (actual.Length > 64)
            return $"{header}\nAnswer limit exceeded. The observed sequence was truncated.\n{source}";

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(30));
        var result = await SwiProgramShrinker.ReduceAsync(source, query, Reproduces, budget.Token);
        token.ThrowIfCancellationRequested();
        var summary = $"{result.Status} {result.Attempts} probes, {source.Length} to {result.Source.Length} characters.";
        if (result.Source.Length < source.Length)
        {
            var regression = new Regression(route.Seed, route.Name, query, expected, result.Source.ReplaceLineEndings("\n"));
            if (!string.IsNullOrEmpty(report))
                summary += "\n\n" + regression.Save(Path.Combine(report, "regressions"));
            if (Environment.GetEnvironmentVariable("DOTPROLOG_SWI_PROMOTE") == "1")
                summary += "\n\n" + regression.Save(RegressionDirectory);
        }
        var details = $"""
            ## Seed {route.Seed} · {route.Name} · `{query}(X)`

            SWI-Prolog returned `[{string.Join(",", expected)}]`. DotProlog returned `[{string.Join(",", actual)}]`.

            {summary}

            Replay with `DOTPROLOG_SWI_SEED={route.Seed} DOTPROLOG_SWI_COUNT=1 just swi-generated`.

            ```prolog
            {result.Source.TrimEnd()}
            ```
            """;
        if (!string.IsNullOrEmpty(report))
        {
            var stem = Path.Combine(report, $"seed-{route.Seed}-{route.Name}-{query}");
            await File.WriteAllTextAsync(stem + ".md", details, token);
            if (result.Source.Length < source.Length)
                await File.WriteAllTextAsync(stem + ".reduced.pl", result.Source, token);
        }
        return $"{header}\n{details}";

        async Task<bool> Reproduces(string candidate)
        {
            const string sample = "candidate.pl";
            await File.WriteAllTextAsync(Path.Combine(directory, sample), candidate, token);
            try
            {
                var (exit, log) = await RunGeneratedSwi(swipl, directory, sample, [query], TimeSpan.FromSeconds(5));
                if (exit != 0 || log.ReplaceLineEndings("\n") != SwiProgramRunner.AnswerLine(query, expected) + "\n")
                    return false;
                var replay = CheckProgram(route, candidate, [query], [expected], null, budget.Token);
                return replay != null && actual.SequenceEqual(replay.Actual);
            }
            catch (Exception e)
                when (e is PrologException or Xunit.Sdk.XunitException or TimeoutException or InvalidDataException)
            {
                // A failed load, invalid target or different kind of failure is not a reproducer.
                return false;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && budget.IsCancellationRequested)
            {
                return false;
            }
        }
    }

    private static Func<int, int> SeedSequence(uint seed)
    {
        // Fixed arithmetic keeps replay independent of System.Random versions.
        var state = seed;
        return limit =>
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (int)((state >> 8) % (uint)limit);
        };
    }

    private static (string Source, string[] Queries, SwiDatabaseCase[] Database) GenerateProgram(uint seed)
    {
        var Next = SeedSequence(seed);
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
        // Append new families after the integer trees to preserve their seed sequence.
        Query("dp_shape", $"dp_value(N), X = node(N, {Shape(3)})");
        Query("dp_open", $"dp_value(N), X = bundle([N,A,{Pick()}|T], T, A)");
        Query("dp_alias", "(X = pair(A,A) ; X = pair(_,_) ; X = pair(B,B))");
        Query("dp_merge", $"pair(A,B) = pair(C,C), X = link(A,B,[{Pick()}|C])");
        Query("dp_bind", $"dp_value(N), slot([N|T],T) = slot([K,{Pick()}],[K]), X = bound(K,T)");
        Query("dp_undo", $"(packet(A,[A]) = packet({Pick()},[99]), X = wrong ; X = restored(A,A))");
        Query("dp_copy", $"Y = box(V,[V,{Pick()}]), copy_term(Y,Z), X = copies(Y,Z)");
        Query("dp_recover", $"catch((X = discarded, throw(ball({Pick()},[A,A]))), ball(N,L), X = recovered(N,L))");
        Query("dp_raise", $"(X = before({Pick()}) ; throw(problem({Pick()},[V,V])))");
        Query("dp_nested", $"catch(catch(throw(inner({Pick()})), inner(N), throw(outer(N))), other(X), X = wrong)");
        Query("dp_error", $"catch(X is {Pick()} // 0, error(Formal,_), X = caught(Formal))");
        Query("dp_collect", "findall(cell(N,A,A), dp_value(N), X)");
        var database = SwiDatabaseCase.Generate(values, Next);
        foreach (var item in database)
        {
            source.Append(item.Source);
            queries.Add(item.Query);
        }
        return (source.ToString(), [.. queries], database);

        string Shape(int depth)
        {
            if (depth == 0)
                return Next(5) switch
                {
                    0 => "N",
                    1 => "_",
                    2 => "leaf",
                    3 => "[]",
                    _ => Pick().ToString(CultureInfo.InvariantCulture),
                };
            return Next(4) switch
            {
                0 => $"fork({Shape(depth - 1)},{Shape(depth - 1)})",
                1 => $"[{Shape(depth - 1)},{Shape(depth - 1)}]",
                2 => $"[{Shape(depth - 1)}|_]",
                _ => $"box({Shape(depth - 1)})",
            };
        }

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
