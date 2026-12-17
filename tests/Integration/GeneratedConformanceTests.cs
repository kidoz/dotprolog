using System.Text.Json;

namespace Integration.Tests;

public sealed partial class LogtalkConformanceTests
{
    [Fact]
    public void QualifiedReplayPreservesSourceSetupAndRejectsAmbiguousNames()
    {
        var tests = ReplayFixtures();
        Assert.Throws<InvalidOperationException>(() => SelectCasesToExecute(tests, "shared"));
        Assert.Throws<InvalidOperationException>(() => SelectCasesToExecute(tests, "unknown"));
        Assert.Equal([tests[0]], SelectCasesToExecute(tests, "setup"));
        Assert.Equal([tests[0], tests[2]], SelectCasesToExecute(tests, "first/tests.lgt#shared"));
        Assert.Equal([tests[1]], SelectCasesToExecute(tests, "second/tests.lgt#shared"));
    }

    private static LogtalkTestDeclaration[] ReplayFixtures() =>
        [
            new("first/tests.lgt", "setup", "true", null, "{true}", false, null),
            new("second/tests.lgt", "shared", "false", null, "{fail}", false, null),
            new("first/tests.lgt", "shared", "true", null, "{true}", false, null),
            new("first/tests.lgt", "later", "true", null, "{true}", false, null),
        ];

    [Theory]
    [InlineData("complete")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("failed")]
    [InlineData("expectation")]
    [InlineData("deployment")]
    public void GeneratedReportsCheckEveryRouteAndDeclaration(string scenario)
    {
        var tests = ReplayFixtures();
        var report = new GeneratedConformanceReport();
        foreach (var route in new[] { "generated-csharp", "generated-to-consulted", "consulted-to-generated" })
        foreach (var test in tests)
        {
            var change = test == tests[2] && route == "consulted-to-generated";
            if (change && scenario == "missing")
                continue;

            report.Record(
                route,
                change && scenario == "duplicate" ? tests[1].SourcePath : test.SourcePath,
                test.Id,
                change && scenario == "expectation" ? "false" : test.Outcome,
                change && scenario == "failed" ? "wrong answer" : null
            );
        }

        var path = Path.GetTempFileName();
        try
        {
            var exitCode = report.Finish(path, tests.Length * 3);
            Assert.Equal(scenario is "failed" or "missing" ? 1 : 0, exitCode);
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            void Validate() => ValidateGeneratedReport(document.RootElement, tests, scenario == "deployment");
            if (scenario == "complete")
                Validate();
            else
                Assert.Throws<InvalidOperationException>(Validate);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void ValidateGeneratedReport(JsonElement report, LogtalkTestDeclaration[] tests, bool nativeAot)
    {
        var deployment = nativeAot ? "nativeaot" : "managed";
        Require(
            report.GetProperty("backend").GetString() == "generated-csharp"
                && report.GetProperty("deployment").GetString() == deployment
                && report.GetProperty("commit").GetString() == Commit
                && report.GetProperty("mode").GetString() == "strict-iso"
                && report.GetProperty("double_quotes").GetString() == "codes",
            $"Unexpected generated conformance report for {deployment}."
        );

        // Build the expected inventory from the independent declarations, never from emitted code.
        Dictionary<(string Route, string Source, string Id), string> remaining = [];
        foreach (var test in tests)
        {
            remaining.Add(("generated-csharp", test.SourcePath, test.Id), test.Outcome);
            remaining.Add(("generated-to-consulted", test.SourcePath, test.Id), test.Outcome);
            remaining.Add(("consulted-to-generated", test.SourcePath, test.Id), test.Outcome);
        }

        var expected = remaining.Count;
        Require(expected > 0, "Empty generated conformance inventory.");
        foreach (var row in report.GetProperty("cases").EnumerateArray())
        {
            var route = row.GetProperty("route").GetString()!;
            var source = row.GetProperty("source").GetString()!;
            var id = row.GetProperty("id").GetString()!;
            var label = $"{deployment} | {route} | {source}#{id}";
            Require(remaining.Remove((route, source, id), out var outcome), $"Unexpected or duplicate result: {label}");
            Require(row.GetProperty("expectation").GetString() == outcome, $"Changed expectation: {label}");
            if (row.GetProperty("status").GetString() != "passed" || row.TryGetProperty("failure", out _))
                throw new InvalidOperationException($"{label} | {row}");
        }
        if (remaining.Count > 0)
            throw new InvalidOperationException($"Missing {deployment} result: {remaining.Keys.First()}");

        var summary = report.GetProperty("summary");
        Require(
            summary.GetProperty("total").GetInt32() == expected
                && summary.GetProperty("passed").GetInt32() == expected
                && summary.GetProperty("failed").GetInt32() == 0,
            $"Incorrect {deployment} summary: {summary}"
        );
    }
}
