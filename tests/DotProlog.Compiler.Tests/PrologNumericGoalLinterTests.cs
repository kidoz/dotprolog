using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

public sealed class PrologNumericGoalLinterTests
{
    private static readonly PrologLintOptions Enabled = new() { EnabledRules = ["dpl3055", LintDiagnosticIds.NumericGoal] };

    [Fact]
    public void BothProfilesLeaveTheRuleDisabled()
    {
        var source = Load("p :- 42.\ng --> {42}.\n");
        foreach (var options in new[] { PrologLintOptions.SemanticOnly, PrologLintOptions.Covington })
        {
            Assert.DoesNotContain(PrologLinter.AnalyzeSource(source.Source, source.Clauses, options: options), IsNumericGoal);
            Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], options), IsNumericGoal);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void BothApisLocateNumericGoalsEvenWhenAnEarlierGoalFails(PrologLanguageMode mode)
    {
        const string text = """
            p :- 42.
            q :- fail, (1.25 -> -7 ; 999999999999999999999999).
            g --> [12], ({fail, 13} ; {14}).
            h --> {(\+ 15, 16)}.

            """;
        var source = Load(text, mode);
        var single = PrologLinter.AnalyzeSource(text, source.Clauses, source.FileName, Enabled);
        var program = PrologLinter.AnalyzeProgram([source, source], Enabled);

        string[] literals = ["42", "1.25", "-7", "999999999999999999999999", "13", "14", "15", "16"];
        foreach (var diagnostics in new[] { single, program })
        {
            var warnings = diagnostics.Where(IsNumericGoal).ToArray();
            Assert.Equal(literals, warnings.Select(w => text.Substring(w.Span.Start, w.Span.Length)));
            Assert.All(
                warnings,
                warning =>
                {
                    Assert.Equal(source.FileName, warning.FileName);
                    Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
                    Assert.Contains("if reached", warning.Message, StringComparison.Ordinal);
                }
            );
        }
    }

    [Fact]
    public void ModernRationalsAndSoftConditionalsAreInspected()
    {
        var source = Load("p :- (1r2 *-> 3 ; 4).");
        var warnings = PrologLinter.AnalyzeProgram([source], Enabled).Where(IsNumericGoal);

        Assert.Equal(["1r2", "3", "4"], warnings.Select(w => source.Source.Substring(w.Span.Start, w.Span.Length)));
    }

    [Fact]
    public void DataMetaCallsAndBareGrammarTermsAreOutsideTheRule()
    {
        var source = Load(
            """
            :- initialization(42).
            value(42).
            p(G) :- G, X = 42, write(X), throw(42), call(42), catch(42, _, true), m:42.
            q :- assertz((late :- 42)), phrase({42}, []), '42'.
            g(G) --> [42], nt(42), {G}, {write(42)}, {call(42)}.
            bare --> 42.
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void LongConjunctionFindsTheLastGoal()
    {
        var source = Load("p :- " + string.Concat(Enumerable.Repeat("a, ", 5000)) + "42.");
        var warning = Assert.Single(PrologLinter.AnalyzeSource(source.Source, source.Clauses, options: Enabled), IsNumericGoal);

        Assert.Equal(source.Source.Length - 3, warning.Span.Start);
    }

    private static bool IsNumericGoal(Diagnostic diagnostic) => diagnostic.Id == "DPL3055";

    private static PrologLintSource Load(string text, PrologLanguageMode mode = PrologLanguageMode.Modern)
    {
        var result = PrologLintSourceLoader.Load(Path.Combine(Path.GetTempPath(), "numeric.pl"), text, new BytecodeProgram(mode));
        Assert.Empty(result.Diagnostics);
        return result.Source;
    }
}
