using System.Globalization;
using System.Text;
using DotProlog.CodeGen.CSharp;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class LocalIsoConformanceTests
{
    private static Dictionary<string, string[]> DifferentialCases()
    {
        Dictionary<string, string[]> cases = new(StringComparer.Ordinal);
        using var rows = new StringReader(Read("differential.tsv"));
        Assert.Equal("case\tclause\tpredicate\tevents", rows.ReadLine());
        while (rows.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            Assert.Matches(@"\A[a-z][a-z0-9_]*\z", fields[0]);
            var expected = fields[3..];
            Assert.Single(expected, item => item == "end");
            cases.Add("differential#" + fields[0], expected);
        }
        Assert.NotEmpty(cases);
        return cases;
    }

    public static TheoryData<string, PrologLanguageMode, string> DifferentialReplayCases()
    {
        TheoryData<string, PrologLanguageMode, string> rows = [];
        foreach (var (id, mode, route) in ReplayRows(DifferentialCases().Keys))
            if (route is "vm-il" or "matrix")
                rows.Add(
                    new TheoryDataRow<string, PrologLanguageMode, string>(id, mode, route) { Label = $"{id} {mode} {route}" }
                );
        return rows;
    }

    [Theory]
    [MemberData(nameof(DifferentialReplayCases))]
    public async Task ReplayDifferentialCase(string id, PrologLanguageMode mode, string route)
    {
        ArgumentNullException.ThrowIfNull(id);
        var expected = DifferentialCases()[id];
        var source = Read("differential.pl");
        var predicate = id["differential#".Length..];
        var vm = Observe(mode, predicate, source, false, expected.Length);
        var il = Observe(mode, predicate, source, true, expected.Length);
        var traces = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["vm"] = vm, ["il"] = il };
        if (route == "matrix")
        {
            var generated = await Generated.Value;
            traces.Add("csharp", generated[("csharp", mode, id)]);
            traces.Add("nativeaot", generated[("nativeaot", mode, id)]);
        }
        var log = TestContext.Current.TestOutputHelper;
        // xUnit escapes tabs in XML. Use a labeled line for each event instead.
        foreach (var item in expected)
            log?.WriteLine("expected " + item);
        foreach (var (backend, trace) in traces)
        foreach (var item in trace)
            log?.WriteLine(backend + " " + item);
        CheckTrace(id, mode, expected, traces);
    }

    [Theory]
    [InlineData("ordered", "colour(red).", "", 2)]
    [InlineData("alias", "X = Y.", "var(X), var(Y).", 1)]
    [InlineData("typed", "typed(1, 1.0).", "typed(1, 1).", 1)]
    [InlineData("throw_late", "throw(late(42))", "throw(late(43))", 2)]
    [InlineData("failed_effect", "write(failed)", "write(other)", 1)]
    [InlineData("throw_effect", "assertz(journal(before))", "true", 4)]
    public void DifferentialDetectsChangedIl(string name, string before, string after, int index)
    {
        ArgumentNullException.ThrowIfNull(before);
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var id = "differential#" + name;
        var expected = DifferentialCases()[id];
        var source = Read("differential.pl");
        var offset = source.IndexOf(before, StringComparison.Ordinal);
        Assert.True(offset >= 0);
        var changed = source.Remove(offset, before.Length).Insert(offset, after);
        var vm = Observe(mode, name, source, false, expected.Length);
        Assert.Equal(expected, vm);
        var il = Observe(mode, name, changed, true, expected.Length);
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckTrace(id, mode, expected, new() { ["vm"] = vm, ["il"] = il })
        );
        Assert.Contains($"{id} {mode} event {index} (backend mismatch)", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("nativeaot")]
    public void DifferentialDetectsGeneratedBackendMismatch(string backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        const string id = "differential#throw_late";
        var expected = DifferentialCases()[id];
        var traces = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["vm"] = expected,
            ["il"] = expected,
            ["csharp"] = expected,
            ["nativeaot"] = expected,
        };
        traces[backend] = [expected[0], "throw late(43)", "end"];
        var error = Assert.Throws<InvalidOperationException>(() => CheckTrace(id, PrologLanguageMode.Modern, expected, traces));
        Assert.Contains("event 2 (backend mismatch)", error.Message, StringComparison.Ordinal);
        Assert.Contains($"{backend} throw late(43)", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Build succeeded.")]
    [InlineData("matrix\tcsharp\tModern\tnone\tend")]
    [InlineData("matrix\tnativeaot\tStrictIso\tnone\tend")]
    [InlineData("matrix\tnativeaot\tModern\tnone\tend\nmatrix\tnativeaot\tModern\tnone\tend")]
    public void DifferentialRejectsInvalidHostOutput(string log)
    {
        Assert.Throws<InvalidDataException>(() =>
            ReadGeneratedTraces("nativeaot", log, [("differential#none", PrologLanguageMode.Modern, "matrix")], [])
        );
    }

    [Fact]
    public void DifferentialRejectsSharedExtraAnswer()
    {
        string[] actual = ["X=a Y=b", "end"];
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckTrace("differential#none", PrologLanguageMode.Modern, ["end"], new() { ["vm"] = actual, ["il"] = actual })
        );
        Assert.Contains("event 1 (shared mismatch)", error.Message, StringComparison.Ordinal);
    }

    private static string[] Observe(PrologLanguageMode mode, string predicate, string source, bool directIl, int limit)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        return RunFixture(
            mode,
            directIl,
            [("differential.pl", source)],
            output,
            engine =>
                DifferentialRunner.Observe(engine, predicate, directIl, limit, output, TestContext.Current.CancellationToken)
        );
    }

    private static void CheckTrace(string id, PrologLanguageMode mode, string[] expected, Dictionary<string, string[]> traces)
    {
        var count = Math.Max(expected.Length, traces.Values.Max(trace => trace.Length));
        for (var index = 0; index < count; index++)
        {
            var wanted = expected.ElementAtOrDefault(index);
            if (traces.Values.All(trace => trace.ElementAtOrDefault(index) == wanted))
                continue;
            var shared =
                traces.Values.Select(trace => trace.ElementAtOrDefault(index)).Distinct(StringComparer.Ordinal).Count() == 1;
            var observations = traces.Select(pair => $"{pair.Key} {pair.Value.ElementAtOrDefault(index) ?? "<missing>"}");
            throw new InvalidOperationException(
                $"{id} {mode} event {index + 1} ({(shared ? "shared mismatch" : "backend mismatch")})"
                    + $" | expected {wanted ?? "<missing>"} | {string.Join(" | ", observations)}"
            );
        }
    }

    // One test process owns one plan. Build and publish once, even when xUnit schedules rows concurrently.
    private static readonly Lazy<Task<Dictionary<(string Host, PrologLanguageMode Mode, string Id), string[]>>> Generated = new(
        BuildGeneratedAsync
    );

    private static async Task<Dictionary<(string Host, PrologLanguageMode Mode, string Id), string[]>> BuildGeneratedAsync()
    {
        var cases = DifferentialCases();
        var selected = ReplayRows([]).Where(row => row.Route == "matrix").ToArray();
        Assert.NotEmpty(selected);
        var source = Read("differential.pl");
        var classes = new StringBuilder();
        var calls = new StringBuilder();
        foreach (var group in selected.GroupBy(row => row.Mode))
        {
            var name = $"Fixture{group.Key}";
            var generated = CompiledProgramEmitter.Generate(
                [("differential.pl", source)],
                name,
                [],
                group.Key,
                out var diagnostics
            );
            Assert.Empty(diagnostics);
            Assert.NotEmpty(generated);
            classes.AppendLine(generated);
            foreach (var (id, _, _) in group)
            {
                var limit = cases[id].Length;
                var predicate = SyntaxFacts.Literal(id["differential#".Length..]);
                calls.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"DifferentialRunner.RunGenerated(PrologLanguageMode.{group.Key}, {predicate}, {limit}, {name}.Install);"
                );
            }
        }

        var runner = $$"""
            // <auto-generated />
            #nullable enable
            using DotProlog.Runtime;
            namespace Integration.Tests;
            internal static class CompiledConformanceGenerated
            {
                internal static int Run()
                {
                    {{calls}}
                    return 0;
                }
                {{classes}}
            }
            """;
        var root = Directory.CreateTempSubdirectory("dotprolog-differential-");
        try
        {
            var path = Path.Combine(root.FullName, "Differential.g.cs");
            await File.WriteAllTextAsync(path, runner, TestContext.Current.CancellationToken);
            Dictionary<(string, PrologLanguageMode, string), string[]> results = [];
            foreach (var host in new[] { "csharp", "nativeaot" })
            {
                var log = await LogtalkConformanceTests.RunCompiledRunnerAsync(root.FullName, path, host == "nativeaot");
                ReadGeneratedTraces(host, log, selected, results);
            }
            return results;
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void ReadGeneratedTraces(
        string host,
        string log,
        IEnumerable<(string Id, PrologLanguageMode Mode, string Route)> selected,
        Dictionary<(string Host, PrologLanguageMode Mode, string Id), string[]> results
    )
    {
        var pending = selected.ToDictionary(row => (row.Mode.ToString(), row.Id), row => row.Mode);
        foreach (var line in log.ReplaceLineEndings("\n").Split('\n'))
        {
            if (!line.StartsWith("matrix\t", StringComparison.Ordinal))
                continue;
            var parts = line.Split('\t');
            if (parts.Length < 5 || parts[1] != host || !pending.Remove((parts[2], "differential#" + parts[3]), out var mode))
                throw new InvalidDataException($"Unexpected or duplicate {host} trace: {line}");
            results.Add((host, mode, "differential#" + parts[3]), parts[4..]);
        }
        if (pending.Count != 0)
            throw new InvalidDataException($"Missing {host} trace for {pending.Keys.First()}.");
    }
}
