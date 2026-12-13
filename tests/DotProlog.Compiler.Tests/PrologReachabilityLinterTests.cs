using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

public sealed class PrologReachabilityLinterTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "dotprolog-lint-reachability-" + Guid.NewGuid().ToString("N")
    );

    public PrologReachabilityLinterTests() => Directory.CreateDirectory(_directory);

    [Theory]
    [InlineData("tag^payload")]
    [InlineData("findall(ok, tag^payload, _)")]
    [InlineData("aggregate_all(count, tag^payload, _)")]
    [InlineData("bagof(ok, (true, tag^payload), _)")]
    [InlineData("m:(tag^payload)")]
    public void OrdinaryCaretReferencesItsDefinitionAndLeavesTheRightOperandAsData(string goal)
    {
        var diagnostics = Lint($":- module(m, [go/0]). go :- {goal}, tag^missing. '^'(_, _). payload.");

        AssertUnreferenced(diagnostics, "payload/0");
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.UndefinedPredicate));
    }

    [Theory]
    [InlineData("phrase(_, _). go :- phrase({payload}, []).")]
    [InlineData("phrase(_, _, _). go :- phrase({payload}, [], []).")]
    [InlineData("phrase(_, _, _). go :- rule([], []). rule(A, B) :- phrase({payload}, A, B).")]
    [InlineData("assertz(_). go :- assertz(payload).")]
    [InlineData("retract(_). go :- retract(payload).")]
    public void MetaReplacementsKeepDataOutOfReachability(string clauses)
    {
        AssertUnreferenced(Lint(":- module(m, [go/0]). payload. " + clauses), "payload/0");
    }

    [Theory]
    [InlineData("phrase(_, _, _). go --> phrase({payload}).")]
    [InlineData("call(_, _, _). go --> call(payload).")]
    [InlineData("phrase(_) --> []. go --> phrase({payload}).")]
    public void GrammarMetaReplacementsReachTheExpandedPredicate(string clauses)
    {
        var diagnostics = Lint(":- module(m, [go//0]). payload. " + clauses);
        AssertUnreferenced(diagnostics, "payload/0");
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void StrictIsoDoesNotApplyTheModernCaretTemplate()
    {
        var diagnostics = Lint(
            PrologLanguageMode.StrictIso,
            ":- module(m). :- export(go/0). :- end_module(m). "
                + ":- body(m). go :- tag^payload, tag^missing. payload. :- end_body(m)."
        );

        AssertUnreferenced(diagnostics, "payload/0");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("missing/0", StringComparison.Ordinal));
    }

    [Fact]
    public void StrictIsoCaretFollowsItsDeclaredGoalPosition()
    {
        var diagnostics = Lint(
            PrologLanguageMode.StrictIso,
            ":- module(m). :- export(go/0). :- metapredicate('^'(:, *)). :- end_module(m). "
                + ":- body(m). go :- helper^payload. '^'(_, _). helper. payload. :- end_body(m)."
        );

        AssertUnreferenced(diagnostics, "payload/0");
    }

    [Fact]
    public void PredefinedCaretReachesTheRightOperand()
    {
        AssertUnreferenced(Lint(":- module(m, [go/0]). go :- tag^helper. helper. unused."), "unused/0");
    }

    [Theory]
    [InlineData("bagof(X, A^B^row(A,B,X), _)")]
    [InlineData("setof(X, m:(A^B^row(A,B,X)), _)")]
    [InlineData("aggregate(count, A^B^row(A,B,_), _)")]
    [InlineData("aggregate(count, X, A^B^row(A,B,X), _)")]
    public void LeadingCaretQuantifiersReachOnlyTheGroupedGoal(string goal)
    {
        var diagnostics = Lint($":- module(m, [go/0]). go :- {goal}. '^'(_, _). row(a,b,c).");

        AssertUnreferenced(diagnostics, "^/2");
    }

    [Fact]
    public void ReportsAnUnreferencedPredicateOnceAtItsFirstHead()
    {
        var diagnostics = Lint(":- module(m, [go/0]).\ngo.\nunused.\nunused.\n");

        var warning = Assert.Single(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
        Assert.Equal(3, warning.Span.Line);
        Assert.Equal(1, warning.Span.Column);
        Assert.Contains("m:unused/0", warning.Message, StringComparison.Ordinal);
        Assert.Contains("may be unreferenced", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FollowsDirectAndIndirectCallsFromAnExport()
    {
        var diagnostics = Lint(":- module(m, [go/0]). go :- middle. middle :- leaf. leaf. unused.");

        AssertUnreferenced(diagnostics, "unused/0");
    }

    [Fact]
    public void RecursiveAndMutuallyRecursivePredicatesCanBeUnreachable()
    {
        var diagnostics = Lint(":- module(m, [go/0]). go. dead :- dead. left :- right. right :- left.");

        AssertUnreferenced(diagnostics, "dead/0", "left/0", "right/0");
    }

    [Fact]
    public void NonModulePredicatesAreExternalEntryPoints()
    {
        var diagnostics = Lint("unused :- helper. helper.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void InitializationGoalsRootTheirCallTreesWithoutExecuting()
    {
        var diagnostics = Lint(":- module(m, []). :- initialization((go, halt(9))). go :- helper. helper. unused.");

        AssertUnreferenced(diagnostics, "unused/0");
    }

    [Fact]
    public void DiscoveredTestPredicatesAreEntryPoints()
    {
        var diagnostics = Lint(":- module(m, []). test_example :- helper. helper. test_helper(_). unused.");

        AssertUnreferenced(diagnostics, "test_helper/1", "unused/0");
    }

    [Fact]
    public void DynamicAndMultifilePredicatesAreEntryPoints()
    {
        var diagnostics = Lint(
            ":- module(m, []). :- dynamic(dynamic_p/0). :- multifile(multi_p/0). "
                + "dynamic_p :- dynamic_helper. multi_p :- multi_helper. dynamic_helper. multi_helper. unused."
        );

        AssertUnreferenced(diagnostics, "unused/0");
    }

    [Fact]
    public void MetaClosuresContributeTheirExpandedArity()
    {
        var diagnostics = Lint(
            ":- module(m, [go/2]). go(X, Y) :- maplist(prefix(a), X, Y). prefix(_, _, _). prefix(_, _). unused."
        );

        AssertUnreferenced(diagnostics, "prefix/2", "unused/0");
    }

    [Fact]
    public void ExportedNonterminalsRootGrammarCallsAndOrdinaryGoals()
    {
        var diagnostics = Lint(
            ":- module(m, [grammar//0]). grammar --> child, { helper }. child --> [a]. helper. dead_grammar --> [a]."
        );

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
        AssertUnreferencedNonterminals(diagnostics, "dead_grammar//0");
    }

    [Fact]
    public void ReportsAnUnreferencedNonterminalOnceAtItsFirstGrammarHead()
    {
        var diagnostics = Lint(":- module(m, []).\ndead_grammar --> [a].\ndead_grammar --> [b].\n");

        var warning = Assert.Single(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
        Assert.Equal(2, warning.Span.Line);
        Assert.Equal(1, warning.Span.Column);
        Assert.Contains("m:dead_grammar//0", warning.Message, StringComparison.Ordinal);
        Assert.Contains("may be unreferenced", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void PhraseRootsTheReferencedNonterminal()
    {
        var diagnostics = Lint(":- module(m, [go/1]). go(X) :- phrase(grammar, X). grammar --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void PhraseReachesBracedGoalsAndNonterminalsWithinASequence()
    {
        var diagnostics = Lint(":- module(m, [go/0]). go :- phrase(m:({call(helper)}, token), []). helper. token --> []. dead.");

        AssertUnreferenced(diagnostics, "dead/0");
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void DcgCallRootsTheReferencedNonterminal()
    {
        var diagnostics = Lint(":- module(m, [go//0]). go --> call(helper). helper --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void RecursiveAndMutuallyRecursiveNonterminalsCanBeUnreachable()
    {
        var diagnostics = Lint(":- module(m, []). dead --> dead. left --> right. right --> left.");

        AssertUnreferencedNonterminals(diagnostics, "dead//0", "left//0", "right//0");
    }

    [Fact]
    public void NonModuleNonterminalsAreExternalEntryPoints()
    {
        var diagnostics = Lint("dead_grammar --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void DynamicAndMultifileNonterminalsAreEntryPoints()
    {
        var diagnostics = Lint(
            ":- module(m, []). :- dynamic(dynamic_grammar//0). :- multifile(multi_grammar//0). "
                + "dynamic_grammar --> [a]. multi_grammar --> [b]."
        );

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void TestDiscoveryDoesNotRootANonterminal()
    {
        var diagnostics = Lint(":- module(m, []). test_grammar --> [a].");

        AssertUnreferencedNonterminals(diagnostics, "test_grammar//0");
    }

    [Fact]
    public void MixedLoweredIdentitySuppressesOnlyTheNonterminalFinding()
    {
        var diagnostics = Lint(":- module(m, []). p(_, _, _). p(_) --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
        AssertUnreferenced(diagnostics, "p/3");
    }

    [Fact]
    public void SourceKindConfusionStillMakesTheLoweredIdentityReachable()
    {
        var diagnostics = Lint(":- module(m, [go/2]). go(A, B) :- p(A, B). p --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
        Assert.Contains(diagnostics, Id(LintDiagnosticIds.PredicateNonterminalMismatch));
    }

    [Fact]
    public void IncludedNonterminalRetainsItsPhysicalSourceOwner()
    {
        Source("parts.pl", "dead_grammar --> [a].\n");
        Source("main.pl", ":- module(m, []). :- include('parts.pl').\n");

        var diagnostics = Load("main.pl");

        var warning = Assert.Single(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
        Assert.Equal(Path.Combine(_directory, "parts.pl"), warning.FileName);
        Assert.Equal(1, warning.Span.Line);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void BothLanguageModesReportUnreferencedNonterminals(PrologLanguageMode mode)
    {
        var source =
            mode == PrologLanguageMode.Modern
                ? ":- module(m, []). dead_grammar --> [a]."
                : ":- module(m). :- end_module(m). :- body(m). dead_grammar --> [a]. :- end_body(m).";

        var diagnostics = Lint(mode, source);

        AssertUnreferencedNonterminals(diagnostics, "dead_grammar//0");
    }

    [Fact]
    public void IncompleteAnalysisSuppressesNonterminalFindings()
    {
        var diagnostics = Lint(":- module(m, []). go(G) :- G. dead_grammar --> [a].");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void BothLanguageModesUseTheSameReachabilityRules(PrologLanguageMode mode)
    {
        var source =
            mode == PrologLanguageMode.Modern
                ? ":- module(m, [go/0]). go :- helper. helper. unused."
                : ":- module(m). :- export(go/0). :- end_module(m). :- body(m). go :- helper. helper. unused. :- end_body(m).";

        var diagnostics = Lint(mode, source);

        AssertUnreferenced(diagnostics, "unused/0");
    }

    [Fact]
    public void UnresolvedImportsSuppressOnlyReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). :- use_module('missing.pl'). dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void MissingIncludesSuppressOnlyReachabilityFindings()
    {
        Source("main.pl", ":- module(m, []). :- include('missing.pl'). dead.\n");

        var diagnostics = Load("main.pl");

        Assert.Contains(diagnostics, Id(LintDiagnosticIds.UnresolvedLintSource));
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void IncludedPredicateRetainsItsPhysicalSourceOwner()
    {
        Source("parts.pl", "dead.\n");
        Source("main.pl", ":- module(m, [go/0]). :- include('parts.pl'). go.\n");

        var diagnostics = Load("main.pl");

        var warning = Assert.Single(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
        Assert.Equal(Path.Combine(_directory, "parts.pl"), warning.FileName);
        Assert.Equal(1, warning.Span.Line);
    }

    [Fact]
    public void VariableGoalsSuppressReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). go(G) :- G. dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void UnknownModulesSuppressReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). go :- unknown:helper. dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void UndefinedCallsRemainVisibleWhileReachabilityIsSuppressed()
    {
        var diagnostics = Lint(":- module(m, []). go :- missing. dead.");

        Assert.Contains(diagnostics, Id(LintDiagnosticIds.UndefinedPredicate));
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void RuntimeDatabaseMutationSuppressesReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). go :- assertz(fact). dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void RuntimeSourceLoadingSuppressesReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). go :- consult('other.pl'). dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void ConditionalCompilationSuppressesReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). :- if(condition). dead. :- endif.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void SourceExpansionDefinitionsSuppressReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). goal_expansion(_, _). dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void QualifiedClauseHeadsSuppressReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). :- multifile(host:hook/0). host:hook :- helper. helper. dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    [Fact]
    public void QualifiedGrammarHeadsSuppressReachabilityFindings()
    {
        var diagnostics = Lint(
            ":- module(m, []). :- multifile(host:grammar//0). host:grammar --> [a]. dead. dead_grammar --> [b]."
        );

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedNonterminal));
    }

    [Fact]
    public void UnsupportedMetaClosuresSuppressReachabilityFindings()
    {
        var diagnostics = Lint(":- module(m, []). go(X) :- maplist(42, X). dead.");

        Assert.DoesNotContain(diagnostics, Id(LintDiagnosticIds.PossibleUnreferencedPredicate));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static void AssertUnreferenced(IReadOnlyList<Diagnostic> diagnostics, params string[] expected)
    {
        string[] actual =
        [
            .. diagnostics
                .Where(diagnostic => diagnostic.Id == LintDiagnosticIds.PossibleUnreferencedPredicate)
                .Select(warning => warning.Message)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expected.Length, actual.Length);
        foreach (var indicator in expected)
        {
            Assert.Contains(actual, message => message.Contains(indicator, StringComparison.Ordinal));
        }
    }

    private static void AssertUnreferencedNonterminals(IReadOnlyList<Diagnostic> diagnostics, params string[] expected)
    {
        string[] actual =
        [
            .. diagnostics
                .Where(diagnostic => diagnostic.Id == LintDiagnosticIds.PossibleUnreferencedNonterminal)
                .Select(warning => warning.Message)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expected.Length, actual.Length);
        foreach (var indicator in expected)
        {
            Assert.Contains(actual, message => message.Contains(indicator, StringComparison.Ordinal));
        }
    }

    private IReadOnlyList<Diagnostic> Load(string name)
    {
        var path = Path.Combine(_directory, name);
        var loaded = PrologLintSourceLoader.Load(path, File.ReadAllText(path), new BytecodeProgram());
        return [.. loaded.Diagnostics, .. PrologLinter.AnalyzeProgram([loaded.Source])];
    }

    private IReadOnlyList<Diagnostic> Lint(string source) => Lint(PrologLanguageMode.Modern, source);

    private IReadOnlyList<Diagnostic> Lint(PrologLanguageMode mode, string source)
    {
        var loaded = PrologLintSourceLoader.Load(Path.Combine(_directory, "main.pl"), source + "\n", new BytecodeProgram(mode));
        return [.. loaded.Diagnostics, .. PrologLinter.AnalyzeProgram([loaded.Source])];
    }

    private void Source(string name, string text) => File.WriteAllText(Path.Combine(_directory, name), text);

    private static Predicate<Diagnostic> Id(string id) => diagnostic => diagnostic.Id == id;
}
