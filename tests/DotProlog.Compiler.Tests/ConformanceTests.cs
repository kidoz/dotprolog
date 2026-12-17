using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Runs the conformance cases in <c>tests/conformance/iso_conformance.pl</c>.
/// </summary>
/// <remarks>
/// <para>
/// The cases are encoded from ISO/IEC 13211-1 clause 8 and are our own work, not a third-party
/// suite: Ulrich Neumerkel's conformity tables carry no licence, and Logtalk's suite is written for
/// its own test framework. So this measures the engine against the standard as we read it, which is
/// worth more than nothing and less than external verification. <c>COMPATIBILITY.md</c> says so.
/// </para>
/// </remarks>
public sealed class ConformanceTests
{
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void EveryConformanceCaseBehavesAsTheStandardSays(PrologLanguageMode mode)
    {
        var suite = Path.Combine(RepositoryRoot(), "tests", "conformance", "iso_conformance.pl");
        Assert.True(File.Exists(suite), $"The conformance suite is missing from {suite}.");

        try
        {
            var output = new StringWriter();
            using var engine = new PrologEngine(mode, new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes })
            {
                Output = output,
                Input = TextReader.Null,
            };
            Assert.Equal(mode, engine.Program.LanguageMode);
            Assert.Equal(DoubleQuotesMode.Codes, engine.Program.InitialDoubleQuotes);

            var loaded = engine.ConsultFile(suite);
            Assert.Empty(loaded.Diagnostics);
            Assert.Equal(RunResult.Success, engine.RunPendingGoals());
            Assert.Equal(RunResult.Success, engine.RunGoal("run_conformance", out _));

            var lines = output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

            string[] failures = [.. lines.Where(line => line.StartsWith("FAIL ", StringComparison.Ordinal))];
            var cases = lines
                .Where(line => line.StartsWith("cases ", StringComparison.Ordinal))
                .Select(line => int.Parse(line["cases ".Length..], System.Globalization.CultureInfo.InvariantCulture))
                .Single();

            Assert.Equal(604, cases);
            Assert.Equal(cases, lines.Count(line => line.StartsWith("PASS ", StringComparison.Ordinal)) + failures.Length);
            Assert.True(failures.Length == 0, $"Conformance regressed:\n{string.Join("\n", failures)}");
            if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
            {
                // Only names with a scenario suffix identify one case unambiguously.
                var ids = lines
                    .Where(line => line.StartsWith("PASS ", StringComparison.Ordinal))
                    .Select(line => line["PASS ".Length..].Trim('\''))
                    .Where(id => id.Contains('/'));
                Directory.CreateDirectory(directory);
                File.WriteAllLines(Path.Combine(directory, $"core-{mode}-managed-vm-codes.txt"), ids);
            }
        }
        finally
        {
            foreach (
                var name in new[] { "iso_conformance_input.tmp", "iso_conformance_output.tmp", "iso_conformance_capture.tmp" }
            )
            {
                File.Delete(Path.Combine(AppContext.BaseDirectory, name));
            }
        }
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DotProlog.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
