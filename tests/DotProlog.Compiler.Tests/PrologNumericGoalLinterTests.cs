using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

public sealed class PrologNumericGoalLinterTests
{
    private static readonly PrologLintOptions Enabled = new() { EnabledRules = ["dpl3055", LintDiagnosticIds.NumericGoal] };

    [Fact]
    public void BothProfilesLeaveTheRuleDisabled()
    {
        var source = Load("p :- 42, call(42), once(42), catch(1, 2, 3), call_cleanup(4, 5).\ng --> {42}, call(42).\n");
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

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ExplicitCallsInspectGoalsAndNumericClosuresOnly(PrologLanguageMode mode)
    {
        const string text = """
            p :- call(42), call(call(-7)), call((fail, 8.5)), call((integer(9) -> 10 ; 11)).
            q :- call(12, 13), call(999999999999999999999999, 1, 2, 3, 4, 5, 6, 7).
            g --> [14], {call(15)}, call(16), {call(17, 18)}.

            """;
        var source = Load(text, mode);
        var single = PrologLinter.AnalyzeSource(text, source.Clauses, options: Enabled);
        var program = PrologLinter.AnalyzeProgram([source], Enabled);
        string[] literals = ["42", "-7", "8.5", "10", "11", "12", "999999999999999999999999", "15", "16", "17"];

        foreach (var diagnostics in new[] { single, program })
        {
            var warnings = diagnostics.Where(IsNumericGoal);
            Assert.Equal(literals, warnings.Select(w => text.Substring(w.Span.Start, w.Span.Length)));
        }
        Assert.All(single.Where(IsNumericGoal), warning => Assert.Null(warning.FileName));
    }

    [Theory]
    [InlineData("call(42, a).")]
    [InlineData(":- dynamic(call/2).")]
    [InlineData(":- multifile(call/2).")]
    public void SuppliedCallDefinitionsTakePrecedenceByArity(string declaration)
    {
        var source = Load($"p :- call(42, a), call(7). {declaration}");
        var single = PrologLinter.AnalyzeSource(source.Source, source.Clauses, options: Enabled);
        var program = PrologLinter.AnalyzeProgram([source], Enabled);

        foreach (var diagnostics in new[] { single, program })
        {
            var warning = Assert.Single(diagnostics, IsNumericGoal);
            Assert.Equal(source.Source.IndexOf('7'), warning.Span.Start);
        }
    }

    [Fact]
    public void ImportedCallAndGrammarCallUseTheirResolvedArity()
    {
        var source = Load(":- module(m, []). :- import(other, [call/1, call/3]). p :- call(1), call(2, a). g --> call(3).");
        var other = Load(":- module(other, [call/1, call/3]). call(1). call(3, _, _).") with { FileName = "other.pl" };

        var diagnostics = PrologLinter.AnalyzeProgram([source, other], Enabled);

        var warning = Assert.Single(diagnostics, IsNumericGoal);
        Assert.Equal(source.Source.IndexOf("2, a", StringComparison.Ordinal), warning.Span.Start);
    }

    [Fact]
    public void UnresolvedImportsLeaveCallTargetsUnknownWithoutHidingDirectNumbers()
    {
        var source = Load(":- use_module('missing.pl'). p :- call(1), call(2, a), 3.");
        var warning = Assert.Single(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);

        Assert.Equal(source.Source.IndexOf('3'), warning.Span.Start);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void OnceAndCatchInspectGoalsButLeaveTheCatcherAlone(PrologLanguageMode mode)
    {
        const string text = """
            p :- once(1), catch(2, 3, 4), catch(throw(5), 5, once(-6)).
            q :- call(catch((fail, 7.5), call(8), call(9))).
            g --> {once(call(10))}, {catch(11, error(12, _), (true -> 13 ; 14))}.

            """;
        var source = Load(text, mode);
        var single = PrologLinter.AnalyzeSource(text, source.Clauses, options: Enabled);
        var program = PrologLinter.AnalyzeProgram([source], Enabled);

        foreach (var diagnostics in new[] { single, program })
        {
            Assert.Equal(["1", "2", "4", "-6", "7.5", "9", "10", "11", "13", "14"], Literals(text, diagnostics));
        }
    }

    [Fact]
    public void CleanupChecksEveryGoalInModernOnly()
    {
        const string text = """
            p :- call_cleanup(1, 2), setup_call_cleanup(3, 4, 5).
            g --> {call_cleanup(once(6), catch(7, 8, 9))}.
            q :- once(10).

            """;
        var modern = Load(text);
        var strict = Load(text, PrologLanguageMode.StrictIso);
        string[] expected = ["1", "2", "3", "4", "5", "6", "7", "9", "10"];

        Assert.Equal(expected, Literals(text, PrologLinter.AnalyzeSource(text, modern.Clauses, options: Enabled)));
        Assert.Equal(expected, Literals(text, PrologLinter.AnalyzeProgram([modern], Enabled)));
        Assert.Equal(["10"], Literals(text, PrologLinter.AnalyzeProgram([strict], Enabled)));

        var strictOptions = Enabled with { DefaultLanguageMode = PrologLanguageMode.StrictIso };
        Assert.Equal(["10"], Literals(text, PrologLinter.AnalyzeSource(text, strict.Clauses, options: strictOptions)));
        Assert.Equal(expected, Literals(text, PrologLinter.AnalyzeProgram([modern], strictOptions)));
        var manual = new PrologLintSource("manual.pl", text, strict.Clauses, strict.InitialDoubleQuotes, strict.CodePoints);
        Assert.Equal(["10"], Literals(text, PrologLinter.AnalyzeProgram([manual], strictOptions)));
    }

    [Fact]
    public void UserProceduresAndUnknownImportsDoNotAcquirePredefinedGoalPositions()
    {
        var source = Load(
            """
            :- module(m, []).
            :- import(other, [once/1]).
            :- dynamic(call_cleanup/2).
            :- multifile(setup_call_cleanup/3).
            catch(_, _, _).
            p :- once(1), catch(2, 3, 4), call_cleanup(5, 6), setup_call_cleanup(7, 8, 9).
            """
        );
        var other = Load(":- module(other, [once/1]). once(_).") with { FileName = "other.pl" };
        var unknown = Load(":- use_module('missing.pl'). p :- once(1), catch(2, 3, 4), call_cleanup(5, 6).");

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source, other], Enabled), IsNumericGoal);
        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([unknown], Enabled), IsNumericGoal);
    }

    [Fact]
    public void GoalShapedDataWrongAritiesAndUnbracedNonterminalsStayOpaque()
    {
        var source = Load(
            """
            p :- once(write(42)), catch(true, once(42), true), call_cleanup(write(42), throw(42)).
            q :- once(1, 2), catch(3, 4), call_cleanup(5), setup_call_cleanup(6, 7).
            r :- data(once(8)), m:catch(9, 10, 11), call(once(12), 13).
            g --> once(1), catch(2, 3, 4), call_cleanup(5, 6), setup_call_cleanup(7, 8, 9).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void OrdinaryArgumentsAndOpaqueGoalsAreOutsideTheRule()
    {
        var source = Load(
            """
            :- initialization(42).
            value(42).
            p(G) :- G, X = 42, write(X), throw(42), catch(throw(42), 42, true), m:42.
            calls(G) :- call(G), call(write(42)), call(integer, 42), call(f(42), 42), call(42,a,b,c,d,e,f,g,h).
            opaque :- m:call(42), call(m:42), call((fail, 42), extra), data(call(42)), call('42').
            q :- assertz((late :- 42)), phrase({42}, []), '42'.
            g(G) --> [42], nt(42), {G}, {write(42)}, {call(write(42))}, call(nt(42)), nt(call(42)).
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

    private static IEnumerable<string> Literals(string text, IReadOnlyList<Diagnostic> diagnostics) =>
        diagnostics.Where(IsNumericGoal).Select(w => text.Substring(w.Span.Start, w.Span.Length));

    private static bool IsNumericGoal(Diagnostic diagnostic) => diagnostic.Id == "DPL3055";

    private static PrologLintSource Load(string text, PrologLanguageMode mode = PrologLanguageMode.Modern)
    {
        var result = PrologLintSourceLoader.Load(Path.Combine(Path.GetTempPath(), "numeric.pl"), text, new BytecodeProgram(mode));
        Assert.Empty(result.Diagnostics);
        return result.Source;
    }
}
