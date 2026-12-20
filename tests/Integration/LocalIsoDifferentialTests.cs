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

    private static bool IsPropertyName(string name) =>
        name.Split("_v1_", StringSplitOptions.None)
            is [
                "walk"
                or "unification"
                or "sharing"
                or "backtracking"
                or "arithmetic"
                or "database"
                or "control"
                or "collection"
                or "terms"
                or "roundtrip"
                or "syntax"
                or "exceptions"
                or "streams"
                or "positions"
                or "redirection"
                or "fileterms"
                or "operators"
                or "readerflags"
                or "atoms"
                or "numbers"
                or "floats"
                or "bits"
                or "ordering"
                or "updates"
                or "modules"
                or "dcg",
                var digits,
            ]
        && uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)
        && digits == seed.ToString(CultureInfo.InvariantCulture);

    private static bool IsRegression(string id) =>
        id.StartsWith("differential#", StringComparison.Ordinal) && IsPropertyName(PredicateName(id));

    private static string RegressionDirectory => Path.Combine(RepositoryLayout.Root, "tests", "conformance", "iso-regressions");

    private static IEnumerable<string> RegressionIds()
    {
        if (!Directory.Exists(RegressionDirectory))
            yield break;
        foreach (var path in Directory.EnumerateFiles(RegressionDirectory, "*.pl").Order(StringComparer.Ordinal))
        {
            var id = "differential#" + Path.GetFileNameWithoutExtension(path);
            Assert.True(IsRegression(id), $"Invalid regression ID {id}.");
            yield return id;
        }
    }

    private static bool SeparateFixture(string id) => id.StartsWith("property#", StringComparison.Ordinal) || IsRegression(id);

    private static string PredicateName(string id) => id[(id.IndexOf('#', StringComparison.Ordinal) + 1)..];

    private static string[] ModeEvents(string name, PrologLanguageMode mode, string[] events)
    {
        var probe = name.Split("_v1_", StringSplitOptions.None)[0] switch
        {
            "collection" => "msort",
            "readerflags" => "escapes",
            _ => null,
        };
        if (probe is null)
            return events;

        // A single frozen program carries both expectations, even on a single-mode retry.
        Assert.True(events.Length >= 3);
        Assert.Equal("end", events[^1]);
        Assert.StartsWith($"StrictIso X={probe} Y=", events[^3], StringComparison.Ordinal);
        Assert.StartsWith($"Modern X={probe} Y=", events[^2], StringComparison.Ordinal);
        var selected = mode == PrologLanguageMode.StrictIso ? events[^3]["StrictIso ".Length..] : events[^2]["Modern ".Length..];
        return [.. events[..^3], selected, "end"];
    }

    private static string[] RegressionEvents(string name, string fixture)
    {
        using var reader = new StringReader(fixture);
        Assert.StartsWith($"% property#{name} ", reader.ReadLine(), StringComparison.Ordinal);
        Assert.StartsWith("% group ", reader.ReadLine(), StringComparison.Ordinal);
        List<string> expected = [];
        while (reader.ReadLine() is { } line && line.StartsWith("% expect ", StringComparison.Ordinal))
            expected.Add(line["% expect ".Length..]);
        Assert.Single(expected, item => item == "end");
        var end = expected.IndexOf("end");
        Assert.DoesNotContain(expected.Take(end), item => item.StartsWith("db ", StringComparison.Ordinal));
        if (name.Split("_v1_", StringSplitOptions.None)[0] is "database" or "updates")
        {
            Assert.True(end + 1 < expected.Count);
            foreach (var item in expected.Skip(end + 1))
            {
                Assert.StartsWith("db ", item, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(item[3..]));
            }
        }
        else
            Assert.Equal("end", expected[^1]);
        return [.. expected];
    }

    [Theory]
    [InlineData("database_v1_0", "8.9.3 retract")]
    [InlineData("updates_v1_0", "8.9.5 retractall")]
    public void FrozenDatabaseRegressionRetainsJournalAfterExhaustion(string name, string group)
    {
        ArgumentNullException.ThrowIfNull(name);
        var fixture = $"% property#{name} Modern vm-il\n% group {group}\n% expect end\n% expect db keep(3)\n";
        Assert.Equal(["end", "db keep(3)"], RegressionEvents(name, fixture));
    }

    private static (string Source, Dictionary<string, string[]> Cases) DifferentialFixture(string id, PrologLanguageMode mode)
    {
        if (!SeparateFixture(id))
            return (Read("differential.pl"), DifferentialCases());

        var name = PredicateName(id);
        if (!IsPropertyName(name))
            throw new InvalidDataException($"Invalid property case {id}.");
        if (IsRegression(id))
        {
            // Frozen answers and source travel together. No generator or replay directory is required.
            var fixture = File.ReadAllText(Path.Combine(RegressionDirectory, name + ".pl"));
            var expected = RegressionEvents(name, fixture);
            return (fixture, new(StringComparer.Ordinal) { [id] = ModeEvents(name, mode, expected) });
        }
        var plan =
            Environment.GetEnvironmentVariable("DOTPROLOG_ISO_GROUP")
            ?? throw new InvalidDataException("A generated property needs a replay plan.");
        var directory = Path.GetDirectoryName(Path.GetFullPath(plan))!;
        var source = File.ReadAllText(Path.Combine(directory, name + ".pl"));
        var events = File.ReadAllLines(Path.Combine(directory, name + ".events"));
        Assert.Single(events, item => item == "end");
        return (source, new(StringComparer.Ordinal) { [id] = ModeEvents(name, mode, events) });
    }

    public static TheoryData<string, PrologLanguageMode, string> DifferentialReplayCases()
    {
        TheoryData<string, PrologLanguageMode, string> rows = [];
        foreach (var (id, mode, route) in ReplayRows(DifferentialCases().Keys.Concat(RegressionIds())))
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
        var (source, cases) = DifferentialFixture(id, mode);
        var expected = cases[id];
        var predicate = PredicateName(id);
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
        var selected = ReplayRows([]).Where(row => row.Route == "matrix").ToArray();
        Assert.NotEmpty(selected);
        var classes = new StringBuilder();
        var calls = new StringBuilder();
        // Handwritten cases share one program. Each generated or promoted case retains its own predicates.
        foreach (var group in selected.GroupBy(row => (row.Mode, Fixture: SeparateFixture(row.Id) ? row.Id : "differential")))
        {
            var (source, cases) = DifferentialFixture(group.Key.Fixture, group.Key.Mode);
            var name = $"Fixture{group.Key.Mode}_{PredicateName(group.Key.Fixture)}";
            var generated = CompiledProgramEmitter.Generate(
                [("differential.pl", source)],
                name,
                [],
                group.Key.Mode,
                out var diagnostics
            );
            Assert.Empty(diagnostics);
            Assert.NotEmpty(generated);
            classes.AppendLine(generated);
            foreach (var (id, _, _) in group)
            {
                var limit = cases[id].Length;
                var predicate = SyntaxFacts.Literal(PredicateName(id));
                calls.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"DifferentialRunner.RunGenerated(PrologLanguageMode.{group.Key.Mode}, {predicate}, {limit}, {name}.Install);"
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
        var pending = selected.ToDictionary(row => (row.Mode.ToString(), PredicateName(row.Id)));
        foreach (var line in log.ReplaceLineEndings("\n").Split('\n'))
        {
            if (!line.StartsWith("matrix\t", StringComparison.Ordinal))
                continue;
            var parts = line.Split('\t');
            if (parts.Length < 5 || parts[1] != host || !pending.Remove((parts[2], parts[3]), out var row))
                throw new InvalidDataException($"Unexpected or duplicate {host} trace: {line}");
            results.Add((host, row.Mode, row.Id), parts[4..]);
        }
        if (pending.Count != 0)
            throw new InvalidDataException($"Missing {host} trace for {pending.Keys.First()}.");
    }
}
