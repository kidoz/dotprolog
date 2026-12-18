using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    private static string RegressionDirectory => Path.Combine(RepositoryLayout.Root, "tests", "conformance", "swi-regressions");

    internal sealed record Regression(uint Seed, string Origin, string Query, string[] Expected, string Source)
    {
        // Identical programs from different seeds and routes share one fixture.
        // An oracle change must be visible as a conflict, never a new expectation.
        private string FileName =>
            $"{Query}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Source)))[..16]}.pl";

        internal string Save(string directory)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, FileName);
            var body = $"% SWI-Prolog {SwiProgramRunner.AnswerLine(Query, Expected)}\n{Source}";
            var temporary = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temporary, $"% seed {Seed} {Origin}\n{body}");
                File.Move(temporary, path);
                return $"Saved regression at {path}.";
            }
            catch (IOException) when (File.Exists(path))
            {
                using var existing = File.OpenText(path);
                existing.ReadLine(); // The first seed and route remain the provenance.
                return existing.ReadToEnd().ReplaceLineEndings("\n") == body
                    ? $"Regression already exists at {path}."
                    : $"Regression conflict at {path}. Kept the existing file.";
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        internal static Regression Load(string path)
        {
            using var reader = File.OpenText(path);
            if (
                reader.ReadLine()?.Split(' ') is not ["%", "seed", var seed, var origin]
                || !uint.TryParse(seed, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || reader.ReadLine()?.Split(' ') is not ["%", "SWI-Prolog", var query, .. var fields]
                || !query.StartsWith("dp_", StringComparison.Ordinal)
                || !query.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            )
                throw new InvalidDataException($"Invalid regression header in {path}.");
            var source = reader.ReadToEnd().ReplaceLineEndings("\n");
            var item = new Regression(number, origin, query, ParseAnswers(fields), source);
            if (item.FileName != Path.GetFileName(path))
                throw new InvalidDataException($"Regression source in {path} does not match its file name.");
            return item;
        }
    }

    internal static string[] RegressionFiles()
    {
        var files = Directory.GetFiles(RegressionDirectory, "*.pl").Order(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(files);
        return files;
    }

    public static TheoryData<string, PrologLanguageMode, bool> RegressionRoutes()
    {
        TheoryData<string, PrologLanguageMode, bool> rows = [];
        foreach (var path in RegressionFiles())
        {
            foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            {
                rows.Add(Path.GetFileName(path), mode, false);
                rows.Add(Path.GetFileName(path), mode, true);
            }
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(RegressionRoutes))]
    public void ReplaySwiRegression(string file, PrologLanguageMode mode, bool compiled)
    {
        var item = Regression.Load(Path.Combine(RegressionDirectory, file));
        var route = new GeneratedRoute(item.Seed, mode, compiled);
        var mismatch = CheckProgram(
            route,
            item.Source,
            [item.Query],
            [item.Expected],
            null,
            TestContext.Current.CancellationToken
        );
        if (mismatch != null)
            throw new InvalidOperationException(
                $"{file} {route.Name}/{item.Query}(X) expected [{string.Join(",", item.Expected)}], got [{string.Join(",", mismatch.Actual)}]."
            );
    }

    [Fact]
    public async Task RegressionAnswersMatchSwi()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 for SWI comparisons."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        foreach (var path in RegressionFiles())
        {
            var item = Regression.Load(path);
            var (exit, log) = await RunGeneratedSwi(
                swipl!,
                RegressionDirectory,
                Path.GetFileName(path),
                [item.Query],
                TimeSpan.FromSeconds(5)
            );
            Assert.True(exit == 0, $"{path} failed under SWI-Prolog. {log}");
            Assert.Equal(SwiProgramRunner.AnswerLine(item.Query, item.Expected) + "\n", log.ReplaceLineEndings("\n"));
        }
    }

    [Fact]
    public void RegressionPromotionPreservesTheFirstOracle()
    {
        var directory = Directory.CreateTempSubdirectory("dotprolog-swi-regression-");
        try
        {
            var item = new Regression(
                1,
                "Modern-vm",
                "dp_tree0",
                ["-2", "1", "-2"],
                "dp_tree0(X) :- (X = -2 ; X = 1 ; X = -2).\n"
            );
            item.Save(directory.FullName);
            var path = Assert.Single(Directory.GetFiles(directory.FullName));
            var original = File.ReadAllText(path);
            var duplicate = item with { Seed = 2, Origin = "StrictIso-il" };
            Assert.Contains("already exists", duplicate.Save(directory.FullName), StringComparison.Ordinal);
            var conflict = item with { Expected = ["-2", "1"] };
            Assert.Contains("conflict", conflict.Save(directory.FullName), StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(directory.FullName));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal(item.Expected, Regression.Load(path).Expected);

            var failure = item with { Query = "dp_none", Expected = [], Source = "dp_none(_) :- fail.\n" };
            failure.Save(directory.FullName);
            Assert.Empty(Regression.Load(Assert.Single(Directory.GetFiles(directory.FullName, "dp_none-*.pl"))).Expected);
            File.AppendAllText(path, "dp_tree0(99).\n");
            Assert.Throws<InvalidDataException>(() => Regression.Load(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
