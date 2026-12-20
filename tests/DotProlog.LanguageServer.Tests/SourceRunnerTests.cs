using System.Globalization;
using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class SourceRunnerTests
{
    [Fact]
    public void ReplEnumeratesAcceptsAndReloadsWithoutRunningMain()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, ":- initialization(halt(17)).\np(a).\np(b).\n");
            using var input = new StringReader("p(X).\n;\n\n:reload\np(c).\ntrue.\n:quit\n");
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            Assert.Equal(0, SourceRunner.Repl(input, output, PrologLanguageMode.Modern, null, path));
            var text = output.ToString();
            Assert.Contains("X = a", text);
            Assert.Contains("X = b", text);
            Assert.Contains("false.", text);
            Assert.Contains("true.", text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("test_sample.", 0)]
    [InlineData("test_sample :- fail.", 66)]
    [InlineData("test_sample :- halt.", 66)]
    [InlineData(":- initialization(fail).\ntest_sample.", 66)]
    [InlineData("test_sample :- throw(oops).", 70)]
    [InlineData("test_sample(_).", 65)]
    public void TestRunChecksInitializationAndTheRequestedArity(string source, int expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, source);
            using var engine = new PrologEngine { Error = TextWriter.Null };
            Assert.Equal(expected, SourceRunner.Run(engine, [path], "test_sample"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HitCountsConditionsAndLogpointsNeverExecuteGoals()
    {
        var rule = new DebugBreakpoint(
            1,
            new JsonObject
            {
                ["condition"] = "N >= 2",
                ["hitCondition"] = "% 2",
                ["logMessage"] = "hit {N}",
            }
        );
        List<string> log = [];
        for (var i = 1; i <= 5; i++)
            Assert.False(rule.Stops(_ => i.ToString(CultureInfo.InvariantCulture), log.Add));
        Assert.Equal(["hit 2", "hit 4"], log);
        var invalid = new DebugBreakpoint(2, new JsonObject { ["condition"] = "assertz(bad)" });
        Assert.NotNull(invalid.Error);
        Assert.False(invalid.Stops(_ => "true", log.Add));
        var match = new DebugBreakpoint(3, new JsonObject { ["condition"] = "X == talk(reeve)" });
        Assert.True(match.Stops(_ => "talk(reeve)", log.Add));
        Assert.False(match.Stops(_ => "talk(mayor)", log.Add));
    }
}
