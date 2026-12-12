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

    [Theory]
    [InlineData("use_module('missing.pl', [greet/1])")]
    [InlineData("use_module(library(absent), [greet/1])")]
    [InlineData("import(absent, [greet/1])")]
    [InlineData("reexport(absent, [greet/1])")]
    [InlineData("import(absent, [])")]
    public void UnavailableSelectiveSourcesLeaveUnrelatedPredefinedGoalsVisible(string directive)
    {
        var text = $":- {directive}. p :- catch(call(42), 8, once(9)), call_cleanup(10, 11).";
        var source = Load(text);
        var single = PrologLinter.AnalyzeSource(text, source.Clauses, options: Enabled);
        var program = PrologLinter.AnalyzeProgram([source], Enabled);

        foreach (var diagnostics in new[] { single, program })
        {
            Assert.Equal(["42", "9", "10", "11"], Literals(text, diagnostics));
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void UnresolvedSelectionsCombineByLoweredIdentityInTheImportingModule(PrologLanguageMode mode)
    {
        const string text = """
            :- module(m).
            :- end_module(m).
            :- body(m).
            :- import(absent, [call//1, call//1]).
            p :- call(1), call(2, a), call(3, a, b), once(4), catch(5, 6, 7).
            g --> call(8), {call(9)}.
            :- import(other, [once/1]).
            :- end_body(m).
            q :- once(10).

            """;
        var source = Load(text, mode);

        var diagnostics = PrologLinter.AnalyzeProgram([source], Enabled);
        Assert.Equal(["1", "2", "5", "7", "9", "10"], Literals(text, diagnostics));
    }

    [Theory]
    [InlineData("use_module('missing.pl', [call/1, broken])")]
    [InlineData("import(absent, [call/1|Tail])")]
    [InlineData("reexport(absent, Unknown)")]
    [InlineData("import(absent)")]
    public void UnboundedImportsStillMaskAllPotentialReplacements(string directive)
    {
        var text = $":- {directive}. :- import(other, [unrelated/1]). p :- call(1), once(2), 3.";
        var diagnostics = PrologLinter.AnalyzeProgram([Load(text)], Enabled);

        Assert.Equal(["3"], Literals(text, diagnostics));
    }

    [Fact]
    public void UnresolvedSelectedBindingsStillBlockTheirOwnGoalsAndKeepOtherRulesConservative()
    {
        const string text = ":- use_module('missing.pl',[catch/3]). p :- catch(call(1), 2, once(3)), call(4), missing.";
        var source = Load(text);
        var diagnostics = PrologLinter.AnalyzeProgram([source], Enabled);

        Assert.Equal(["4"], Literals(text, diagnostics));
        Assert.DoesNotContain(diagnostics, d => d.Id == LintDiagnosticIds.UndefinedPredicate);
        Assert.Equal(PrologLinter.AnalyzeProgram([source]), diagnostics.Where(d => !IsNumericGoal(d)));
    }

    [Theory]
    [InlineData("reexport(absent, [once/1])", "reexport(bridge)", "2")]
    [InlineData("reexport(absent)", "reexport(bridge, [call/1])", "1")]
    [InlineData("import(absent)", "reexport(bridge)", "12")]
    [InlineData("reexport(absent)", "reexport(bridge)", "")]
    [InlineData("reexport(absent, [once/1]). :- reexport(relay)", "reexport(bridge)", "2")]
    public void OnlyPotentialReexportsReachWholeModuleClients(string first, string second, string expected)
    {
        var bridge = Load($":- module(bridge, []). :- {first}.") with { FileName = "bridge.pl" };
        var relay = Load($":- module(relay, []). :- {second}.") with { FileName = "relay.pl" };
        var client = Load(":- module(client, []). :- import(relay). p :- once(1), call(2), 3.");

        var diagnostics = PrologLinter.AnalyzeProgram([client, relay, bridge], Enabled);
        Assert.Equal(expected + "3", string.Concat(Literals(client.Source, diagnostics)));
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

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void AllSolutionsInspectOnlyTheGeneratorInTheSelectedMode(PrologLanguageMode mode)
    {
        const string text = """
            p :- findall(1, 2, [3]), findall(4, 5, [6], 7).
            q :- bagof(8, 9^10^11, [12]), setof(13, call(14)^once(15), [16]).
            g --> {findall(17, call(18), [19])}.
            r :- once(bagof(X, Y^Z^(X = Y, Z = 20, -21), _)).
            s :- setof(22, _^findall(23, (fail, 24.5), _), _).

            """;
        var source = Load(text, mode);
        var options = Enabled with { DefaultLanguageMode = mode };
        var single = PrologLinter.AnalyzeSource(text, source.Clauses, options: options);
        var program = PrologLinter.AnalyzeProgram([source], Enabled);
        string[] expected =
            mode == PrologLanguageMode.Modern
                ? ["2", "5", "11", "15", "18", "-21", "24.5"]
                : ["2", "11", "15", "18", "-21", "24.5"];

        Assert.Equal(expected, Literals(text, single));
        Assert.Equal(expected, Literals(text, program));
        Assert.Equal(PrologLinter.AnalyzeProgram([source]), program.Where(d => !IsNumericGoal(d)));
    }

    [Fact]
    public void AllSolutionsKeepDataAndNonGeneratorPositionsOpaque()
    {
        var source = Load(
            """
            p :- findall(call(1), true, once(2), call(3)), bagof(4, once(5)^true, 6).
            q :- setof(7, 8^write(9), call(10)), findall(11, integer(12), [13]).
            r(G) :- setof(14, _^G, _), m:bagof(15, 16, _), findall(17, m:18, _).
            s :- bagof(19, 20, _, _), setof(21, 22), findall(23, 24).
            g --> findall(25, 26, _), bagof(27, 28, _), setof(29, 30, _).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void BothApisDistinguishPredefinedCaretCallsFromExistentialQualifiers()
    {
        const string text = """
            p :- 1^2, call(3)^4^once(5).
            q :- findall(6, 7^8, _), bagof(9, 10^11, _), setof(12, 13^14, _).
            r :- aggregate(count, 15^16, _), aggregate_all(count, 17^18, _).
            s :- bagof(19, (true, 20^21), _).
            t :- call(22^23), 24^(fail, -25.5).
            g --> {26^27}, [28].

            """;

        AssertNumericGoalsByMode(text, ["2", "5", "8", "11", "14", "16", "18", "21", "23", "-25.5", "27"], ["11", "14"]);
    }

    [Fact]
    public void CaretSkipsArithmeticDataAndNonterminals()
    {
        var source = Load(
            """
            p(X) :- X is 2^3, 4^5 =:= 6, write(7^8), call(9^10, extra).
            q(G) :- call(11)^G, 12^write(13), 14^(m:15), m:(16^17).
            r :- '^'(18), '^'(19, 20, 21), phrase((22^23), []).
            g --> (24^25).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Theory]
    [InlineData("'^'(_, _).")]
    [InlineData(":- dynamic((^)/2).")]
    [InlineData(":- use_module('missing.pl', [(^)/2]).")]
    public void ReplacingCaretLeavesLeadingExistentialQualifiersIntact(string declaration)
    {
        var text =
            declaration
            + """

                p :- 1^2, call(3^4), findall(5, 6^7, _), bagof(8, 9^10, _).
                q :- setof(11, 12^13, _), aggregate(count, 14^15, _), aggregate_all(count, 16^17, _).
                """;

        Assert.Equal(["10", "13", "15"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void OnlyPredefinedCollectorsGiveCaretsExistentialMeaning()
    {
        const string text = """
            '^'(_, _).
            p :- findall(1, 2^3, _), call(4^5), bagof(6, 7^8, _), setof(9, 10^11, _).
            """;
        var diagnostics = PrologLinter.AnalyzeProgram([Load(text)], Enabled);

        Assert.Equal(["8", "11"], Literals(text, diagnostics));
    }

    [Fact]
    public void AllSolutionsRespectReplacementsAndUnresolvedSelectionsByArity()
    {
        const string text = """
            :- use_module('missing.pl', [findall/3]).
            :- dynamic(bagof/3).
            setof(_, _, _).
            p :- findall(1, 2, _), findall(3, 4, _, []), bagof(5, 6^7, _), setof(8, 9, _).
            """;
        var diagnostics = PrologLinter.AnalyzeProgram([Load(text)], Enabled);

        Assert.Equal(["4"], Literals(text, diagnostics));
    }

    [Fact]
    public void BothApisFollowAggregateGeneratorsOnlyInModern()
    {
        const string text = """
            p :- aggregate(sum(1), 2, 3), aggregate(count, 4, once(5), 6).
            q :- aggregate_all(count, 7, 8), aggregate_all(sum(9), 10, (fail, -11), 12).
            g --> {aggregate(count, X^Y^(X = Y, aggregate_all(count, call(13), _)), _)}.

            """;

        AssertModernOnlyNumericGoals(text, ["2", "5", "7", "-11", "13"]);
    }

    [Fact]
    public void OnlyGroupedAggregatesStripLeadingExistentialQualifiers()
    {
        const string text = """
            '^'(_, _).
            p :- aggregate(count, 1^2^3, _), aggregate(count, 4, call(5)^once(6), _).
            q :- aggregate_all(count, 7^8, _), aggregate_all(count, 9, 10^11, _).
            r :- aggregate(count, (true, 12^13), _).
            """;

        Assert.Equal(["3", "6"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void AggregateTemplatesDiscriminatorsAndResultsStayOpaque()
    {
        var source = Load(
            """
            p :- aggregate(bag(call(1)), once(2), true, call(3)), aggregate_all(count, 4, integer(5), 6).
            q :- aggregate(call(7), true, once(8)), aggregate_all(call(9), call(10), true, call(11)).
            r(G) :- aggregate(count, G, 12), m:aggregate_all(count, 13, _), aggregate(count, m:14, _).
            s :- aggregate(count, 15), aggregate_all(count, 16, 17, 18, _).
            g --> aggregate(count, 19, _), aggregate_all(count, 20, 21, _).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void AggregateReplacementsAndMissingImportsOnlyHideTheSelectedArity()
    {
        const string text = """
            :- use_module('missing.pl', [aggregate_all/4]).
            aggregate(_, _, _).
            p :- aggregate(count, 1, _), aggregate(count, 2, 3, _).
            q :- aggregate_all(count, 4, _), aggregate_all(count, 5, 6, _).
            """;

        Assert.Equal(["3", "4"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisCheckForallAndCountingGoalsOnlyInModern()
    {
        const string text = """
            p :- forall(1, 2), call_nth(3, 4), countall(5, 6).
            q :- forall(call_nth(7, 8), countall(once(9), 10)).
            r :- forall(fail, 11), call_nth(12, 0).
            g --> {countall((true, -13.5), 14)}.

            """;

        AssertModernOnlyNumericGoals(text, ["1", "2", "3", "5", "7", "9", "11", "12", "-13.5"]);
    }

    [Fact]
    public void SolutionIndicesCountsAndOpaqueCallsAreSkipped()
    {
        var source = Load(
            """
            p :- call_nth(true, 1), countall(fail, 0), call_nth(true, call(2)), countall(true, once(3)).
            q(G) :- forall(G, write(4)), m:forall(5, 6), countall(m:7, 8), m:call_nth(9, 10).
            r :- forall(11), call_nth(12), countall(13, 14, 15).
            g --> forall(16, 17), call_nth(18, 19), countall(20, 21).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void ReplacedSolutionPredicatesDoNotHideOtherPredefinedGoals()
    {
        const string text = """
            :- use_module('missing.pl', [call_nth/2]).
            forall(_, _).
            p :- forall(1, 2), call_nth(3, 4), countall(5, 6).
            """;

        Assert.Equal(["5"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisFollowIgnoreNotAndOutputGoalsOnlyInModern()
    {
        const string text = """
            p :- ignore(1), not(2), with_output_to(atom(_), 3).
            q :- with_output_to(4, 5), with_output_to(call(6), (ignore(7), not(8))).
            r :- not(ignore(with_output_to(atom(_), call(9)))).
            g --> {with_output_to(atom(_), (write(10), -11.5))}.

            """;

        AssertModernOnlyNumericGoals(text, ["1", "2", "3", "5", "7", "8", "9", "-11.5"]);
    }

    [Fact]
    public void OutputDestinationsAndNonGoalArgumentsAreSkipped()
    {
        var source = Load(
            """
            p :- with_output_to(1, true), with_output_to(ignore(2), write(3)), ignore(write(4)), not(write(5)).
            q(G) :- with_output_to(atom(_), G), m:ignore(6), not(m:7), m:with_output_to(atom(_), 8).
            r :- ignore(9, 10), not(11, 12), with_output_to(13), data(not(14)).
            g --> ignore(15), not(16), with_output_to(17, 18).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void ReplacingNotLeavesBuiltInNegationVisible()
    {
        const string text = """
            :- use_module('missing.pl', [with_output_to/2]).
            :- dynamic(ignore/1).
            not(_).
            p :- ignore(1), not(2), with_output_to(atom(_), 3), \+ 4.
            """;

        Assert.Equal(["4"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisCheckImmediateAndDelayedFreezeGoalsOnlyInModern()
    {
        const string text = """
            p :- freeze(1, 2), freeze(_, 3).
            q :- freeze(X, 4), X = 5.
            r :- freeze(call(6), once(7)), freeze(_, (fail, -8.5)).
            s :- freeze(X, freeze(X, 9)).
            g --> {freeze(_, call(10))}.

            """;

        AssertModernOnlyNumericGoals(text, ["2", "3", "4", "7", "-8.5", "9", "10"]);
    }

    [Fact]
    public void FreezeSkipsWatchedTermsAndFrozenGoalData()
    {
        var source = Load(
            """
            p(G) :- freeze(1, G), freeze(once(2), write(3)), frozen(4, freeze(_, 5)).
            q :- m:freeze(_, 6), freeze(_, m:7), freeze(8), freeze(9, 10, 11).
            g --> freeze(12, 13).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Theory]
    [InlineData("freeze(_, _).")]
    [InlineData(":- use_module('missing.pl', [freeze/2]).")]
    public void ReplacedOrUnresolvedFreezeCallsStayOpaque(string declaration)
    {
        var text = declaration + "\np :- freeze(_, call(1)), call(2).";
        Assert.Equal(["2"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisCheckEveryMaplistAndFoldlClosureArityOnlyInModern()
    {
        const string text = """
            p :- maplist(1, [42]), maplist(2, A, B), maplist(3, A, B, C),
                 maplist(4, A, B, C, D), maplist(5, A, B, C, D, E),
                 maplist(6, A, B, C, D, E, F), maplist(7, A, B, C, D, E, F, _).
            q :- foldl(8, [42], 0, 1), foldl(9, A, B, 0, 2), foldl(10, A, B, _, 0, 3).
            r :- maplist(11, []), foldl(12, [], 0, 0).
            g --> {once(maplist(-13.5, [14])), foldl(15, [16], 17, 18)}.

            """;

        AssertModernOnlyNumericGoals(text, ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "-13.5", "15"]);
    }

    [Fact]
    public void ListPredicatesSkipCompoundClosuresListsAndAccumulators()
    {
        var source = Load(
            """
            p(G) :- maplist(integer, [1]), maplist(G, [call(2)]), foldl(plus, [3], 4, 7).
            q :- maplist(call(5), [6]), foldl(once(7), [8], call(9), once(10)).
            r :- maplist(11), maplist(12, A, B, C, D, E, F, G, H), foldl(13, A, B), foldl(14, C, D, E, F, G, H).
            s :- m:maplist(15, [16]), foldl(m:17, [18], 19, 20).
            g --> maplist(21, [22]), foldl(23, [24], 25, 26).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void ListPredicateReplacementsOnlyHideTheSelectedArity()
    {
        const string text = """
            :- use_module('missing.pl', [foldl/4]).
            maplist(_, _).
            p :- maplist(1, [2]), foldl(3, [4], 5, 6), maplist(7, [8], [9]), foldl(10, [11], [12], 13, 14).
            """;

        Assert.Equal(["7", "10"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisCheckListFilterClosuresOnlyInModern()
    {
        const string text = """
            p :- include(1, [2], _), exclude(3, [4], _), partition(5, [6], _, _).
            q :- include(7, [], []), exclude(8, [], []), partition(9, [], [], []).
            r :- once(include(-10.5, [11], _)), catch(exclude(12, [13], _), 14, true).
            g --> {partition(15, [16], [17], [18])}.

            """;

        AssertModernOnlyNumericGoals(text, ["1", "3", "5", "7", "8", "9", "-10.5", "12", "15"]);
    }

    [Fact]
    public void ListFiltersSkipCompoundClosuresInputAndOutputLists()
    {
        var source = Load(
            """
            p(G) :- include(integer, [1,a], [1]), exclude(G, [call(2)], [3]), partition(integer, [4,a], [4], [a]).
            q :- include(call(5), 6, 7), exclude(once(8), call(9), once(10)), partition(call(11), 12, 13, 14).
            r :- include(15), exclude(16, _), partition(17, _, _), partition(18, _, _, _, _).
            s :- m:include(19, _, _), exclude(m:20, _, _), m:partition(21, _, _, _).
            g --> include(22, _, _), exclude(23, _, _), partition(24, _, _, _).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void ReplacedListFiltersDoNotHideOtherPredefinedClosures()
    {
        const string text = """
            :- use_module('missing.pl', [partition/4]).
            include(_, _, _).
            p :- include(1, [2], _), exclude(3, [4], _), partition(5, [6], _, _).
            """;

        Assert.Equal(["3"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisCheckPredsortAndMapAssocClosuresOnlyInModern()
    {
        const string text = """
            p(A) :- predsort(1, [2,3], _), map_assoc(4, A), map_assoc(5, A, _).
            q :- predsort(6, [], []), predsort(7, [8], [8]), map_assoc(9, t), map_assoc(10, t, t).
            r :- once(predsort(-11.5, [12,13], _)), map_assoc(call(14), t(k,15,1,t,t)).
            g --> {map_assoc(16, t(k,17,1,t,t), _)}.

            """;

        AssertModernOnlyNumericGoals(text, ["1", "4", "5", "6", "7", "9", "10", "-11.5", "16"]);
    }

    [Fact]
    public void PredsortAndMapAssocSkipCompoundClosuresListsAndTrees()
    {
        var source = Load(
            """
            p(G) :- predsort(compare, [3,2], [2,3]), map_assoc(G, t(k,4,1,t,t)).
            q :- map_assoc(plus(1), t(k,5,1,t,t), t(k,6,1,t,t)).
            r :- predsort(call(7), 8, 9), map_assoc(once(10), call(11)), map_assoc(call(12), 13, once(14)).
            s :- predsort(15, _), map_assoc(16), map_assoc(17, _, _, _).
            v :- m:predsort(18, _, _), map_assoc(m:19, _), m:map_assoc(20, _, _).
            g --> predsort(21, _, _), map_assoc(22, _), map_assoc(23, _, _).
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void ReplacingMapAssocLeavesItsOtherArityVisible()
    {
        const string text = """
            :- use_module('missing.pl', [predsort/3]).
            map_assoc(_, _).
            p(A) :- predsort(1, [2,3], _), map_assoc(4, A), map_assoc(5, A, _).
            """;

        Assert.Equal(["5"], Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
    }

    [Fact]
    public void BothApisDistinguishPhraseGoalsFromTerminalsInBothModes()
    {
        const string text = """
            p :- phrase(1, [2]), phrase(3, [4,5], [5]).
            q :- phrase(([6], {7}, 8), [6], []).
            r :- phrase(([] -> 9 ; 10), []), phrase(([] | 11), []).
            s :- phrase(\+ 12, []), phrase(call(13), []).
            t :- phrase(phrase(14), []), phrase({phrase(15, [])}, []).
            u :- phrase([16], [16]), phrase([17], [17,18], [18]).
            v --> phrase(19), {phrase(20, [])}.
            w :- once(phrase({42}, [])), phrase({once(-21.5)}, []).

            """;

        string[] expected = ["1", "3", "7", "8", "9", "10", "11", "12", "13", "14", "15", "19", "20", "42", "-21.5"];
        AssertNumericGoalsByMode(text, expected, expected);
    }

    [Fact]
    public void PhraseSkipsNonterminalArgumentsListsAndQualifiedCalls()
    {
        var source = Load(
            """
            p(G) :- phrase(G, 1, 2), phrase([3, {4}, call(5)], [6], [7]).
            q :- phrase(once(8), []), phrase(nt(9), call(10), once(11)), phrase(call(nt(12)), []).
            r :- phrase(13), phrase(14, _, _, _), m:phrase(15, []), phrase(m:16, []).
            s :- phrase(phrase(17, []), []), phrase({write(18)}, []), data(phrase(19, [])).
            g --> phrase(20, []), [21].
            """
        );

        Assert.DoesNotContain(PrologLinter.AnalyzeProgram([source], Enabled), IsNumericGoal);
    }

    [Fact]
    public void PhraseTreatsSoftCutAsGrammarControlOnlyInModern()
    {
        AssertModernOnlyNumericGoals("p :- phrase('*->'([], 42), []).\n", ["42"]);
    }

    [Theory]
    [InlineData("phrase(_, _).", "2", "3")]
    [InlineData(":- use_module('missing.pl', [phrase//1]).", "1")]
    public void PhraseRespectsReplacementsByLoweredArity(string declaration, params string[] expected)
    {
        var text = declaration + "\np :- phrase(1, []), phrase(2, [], []).\ng --> phrase(3).";
        Assert.Equal(expected, Literals(text, PrologLinter.AnalyzeProgram([Load(text)], Enabled)));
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
            q :- assertz((late :- 42)), phrase([42], [42]), '42'.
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

    private static void AssertModernOnlyNumericGoals(string text, string[] modernLiterals) =>
        AssertNumericGoalsByMode(text, modernLiterals, []);

    private static void AssertNumericGoalsByMode(string text, string[] modernLiterals, string[] strictLiterals)
    {
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            var source = Load(text, mode);
            var options = Enabled with { DefaultLanguageMode = mode };
            var expected = mode == PrologLanguageMode.Modern ? modernLiterals : strictLiterals;
            var single = PrologLinter.AnalyzeSource(text, source.Clauses, options: options);
            var program = PrologLinter.AnalyzeProgram([source], Enabled);

            Assert.Equal(expected, Literals(text, single));
            Assert.Equal(expected, Literals(text, program));
            Assert.Equal(PrologLinter.AnalyzeProgram([source]), program.Where(d => !IsNumericGoal(d)));
        }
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
