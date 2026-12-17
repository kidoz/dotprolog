using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>
/// Pins the Logtalk ISO inventory and runs the same applicable cases on each execution path.
/// </summary>
public sealed partial class LogtalkConformanceTests
{
    private const string OptInVariable = "DOTPROLOG_RUN_EXTERNAL_CONFORMANCE_TESTS";
    private const string CompiledOptInVariable = "DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS";
    private const string AotOptInVariable = "DOTPROLOG_RUN_AOT_TESTS";
    private const string CaseVariable = "DOTPROLOG_LOGTALK_CASE_ID";
    private const string ReportVariable = "DOTPROLOG_LOGTALK_REPORT_PATH";
    private const string Repository = "https://github.com/LogtalkDotOrg/logtalk3.git";
    private const string Tag = "lgt31010stable";
    private const string Commit = "11dfd24eb6673250be996012489e65c0f9370a7c";

    private static readonly Dictionary<string, string> StrictAuditOnlyCases = new(StringComparer.Ordinal)
    {
        ["iso_open_4_03"] =
            "The open/4 example (8.11.5.4) succeeds. The additional read/2 uses 'foo.' at EOF without the layout or '%' required by 6.4.8.",
    };

    [Fact]
    public void AdapterPreservesDeclarationsExpectationsAndCharacterCodeSyntax()
    {
        const string source = """
            % A dot and comma inside terms are not declaration boundaries.
            :- dynamic(state/1).
            :- discontiguous(helper/1).

            helper(X) :-
                {atom(X)}.

            cleanup :-
                ^^clean_text_input.

            test(iso_fixture_01, true(X == 1.0)) :-
                {X = 1.0},
                {Y = pair(a, b)}.

            test(iso_fixture_02, error(type_error(character,0'.))) :-
                {char_code(0'., _)}.

            - test(iso_fixture_03, false, [note('upstream disabled')]) :-
                {fail}.

            quick_check(iso_fixture_04, round_trip(+integer)).
            """;

        var declarations = LogtalkTestAdapter.ReadDeclarations(source, "fixture.lgt");

        Assert.Collection(
            declarations,
            first =>
            {
                Assert.Equal("iso_fixture_01", first.Id);
                Assert.Equal("true(X == 1.0)", first.Outcome);
                Assert.Equal(
                    """
                    {X = 1.0},
                        {Y = pair(a, b)}
                    """,
                    first.Body
                );
                Assert.False(first.Disabled);
            },
            second =>
            {
                Assert.Equal("error(type_error(character,0'.))", second.Outcome);
                Assert.Equal("{char_code(0'., _)}", second.Body);
                Assert.False(second.Disabled);
            },
            third =>
            {
                Assert.Equal("false", third.Outcome);
                Assert.Equal("[note('upstream disabled')]", third.Options);
                Assert.True(third.Disabled);
            },
            fourth =>
            {
                Assert.Equal("iso_fixture_04", fourth.Id);
                Assert.Equal("quick_check(round_trip(+integer))", fourth.Outcome);
                Assert.Equal("quick_check", fourth.OutcomeKind);
                Assert.Null(fourth.Body);
                Assert.False(fourth.Disabled);
            }
        );

        Assert.True(LogtalkTestAdapter.TryUnwrapBackendGoal(declarations[0], out var firstGoal));
        Assert.Equal("(X = 1.0), (Y = pair(a, b))", firstGoal);
        Assert.True(LogtalkTestAdapter.TryReadSupportProgram(source, out var supportProgram));
        Assert.Equal(
            """
            :- dynamic(state/1).
            helper(X) :-
                (atom(X)).
            """,
            supportProgram
        );

        const string operatorSupportSource = """
            :- op(100, fx, fx).
            :- object(tests).
            test(iso_operator, true) :-
                {true}.
            :- end_object.
            """;
        Assert.True(LogtalkTestAdapter.TryReadSupportProgram(operatorSupportSource, out var operatorSupport));
        Assert.Equal(":- op(100, fx, fx).", operatorSupport);

        const string osHelperSource = """
            portability_helper :-
                os::operating_system_type(unix).
            test(iso_without_portability_helper, true) :-
                {true}.
            """;
        Assert.True(LogtalkTestAdapter.TryReadSupportProgram(osHelperSource, out var osHelperSupport));
        Assert.Empty(osHelperSupport);

        Assert.Equal(
            "((abs((X) - (3.1415927)) < 0.0000000001) -> true ; (abs((X) - (3.1415927)) < (0.00001 * max(abs(X), abs(3.1415927)))))",
            LogtalkTestAdapter.TranslateAssertion("X =~= 3.1415927")
        );
        Assert.Equal("(current_predicate(foo/1))", LogtalkTestAdapter.TranslateAssertion("{current_predicate(foo/1)}"));

        const string conditionalSource = """
            :- if(catch({1^true}, _, fail)).
                test(iso_conditional, true) :-
                    {true}.
            :- else.
                test(iso_conditional, false) :-
                    {fail}.
            :- endif.
            """;
        var conditional = LogtalkTestAdapter.ReadDeclarations(conditionalSource, "conditional.lgt");
        Assert.Equal("catch({1^true}, _, fail)", conditional[0].ConditionalGoal);
        Assert.Equal("\\+ (catch({1^true}, _, fail))", conditional[1].ConditionalGoal);
        Assert.Equal("catch((1^true), _, fail)", LogtalkTestAdapter.TranslateConditionalGoal(conditional[0].ConditionalGoal!));
        Assert.Equal(
            "(current_logtalk_flag(prolog_dialect, Dialect), '$logtalk_is_windows')",
            LogtalkTestAdapter.TranslateConditionalGoal(
                "(current_logtalk_flag(prolog_dialect, Dialect), os::operating_system_type(windows))"
            )
        );
        Assert.Equal(
            "[error((type_error(callable, 1)), _), error((type_error(callable, ':'(user, 1))), _)]",
            LogtalkTestAdapter.TranslateErrorAlternatives("[type_error(callable, 1), type_error(callable, ':'(user, 1))]")
        );

        const string findallSource = """
            test(iso_findall_escape, variant(L, [1, 2])) :-
                findall(X, {between(1, 2, X)}, L).
            """;
        var findall = Assert.Single(LogtalkTestAdapter.ReadDeclarations(findallSource, "findall.lgt"));
        Assert.True(LogtalkTestAdapter.TryUnwrapBackendGoal(findall, out var findallGoal));
        Assert.Equal("findall(X, ((between(1, 2, X))), L)", findallGoal);

        const string mixedSource = """
            helper(a).
            test(iso_mixed_escape, true) :-
                helper(X),
                {atom(X)}.
            """;
        var mixed = Assert.Single(LogtalkTestAdapter.ReadDeclarations(mixedSource, "mixed.lgt"));
        Assert.True(LogtalkTestAdapter.TryUnwrapBackendGoal(mixed, out var mixedGoal));
        Assert.Equal(
            """
            helper(X),
                (atom(X))
            """,
            mixedGoal
        );

        const string directiveFixtureSource = """
            test(include_1_01, true(L == [1,2,3])) :-
                findall(X, {a(X)}, L).
            """;
        Assert.Single(LogtalkTestAdapter.ReadDeclarations(directiveFixtureSource, "directives/include_1/tests.lgt"));
        Assert.Empty(LogtalkTestAdapter.ReadDeclarations(directiveFixtureSource, "ordinary/tests.lgt"));

        const string helperSource = """
            test(iso_helpers, true) :-
                {term_variables(A+B+B, [B|Vars])},
                ^^assertion(A == B),
                assertion(Vars == [B]),
                (variant(Pair, pair(_, _)) -> true; fail).
            """;
        var helper = Assert.Single(LogtalkTestAdapter.ReadDeclarations(helperSource, "helpers.lgt"));
        Assert.True(LogtalkTestAdapter.TryUnwrapBackendGoal(helper, out var helperGoal));
        Assert.Equal(
            """
            (term_variables(A+B+B, [B|Vars])),
                (A == B),
                (Vars == [B]),
                ((subsumes_term((Pair), (pair(_, _))), subsumes_term((pair(_, _)), (Pair))) -> true; fail)
            """,
            helperGoal
        );

        const string unrelatedDispatchSource = """
            test(iso_dispatch, true) :-
                ^^unsupported_helper(output),
                {write(a)}.
            """;
        var unrelatedDispatch = Assert.Single(LogtalkTestAdapter.ReadDeclarations(unrelatedDispatchSource, "dispatch.lgt"));
        Assert.False(LogtalkTestAdapter.TryUnwrapBackendGoal(unrelatedDispatch, out _));

        using var textInputEngine = CreateAdapterEngine(Path.GetTempPath(), PrologLanguageMode.Modern);
        Assert.Equal(
            RunResult.Success,
            textInputEngine.RunGoal(
                "'$logtalk_set_text_input'(['a. ', 'b.']), read(A), read(B), A == a, B == b",
                out var textInputDiagnostics
            )
        );
        Assert.Empty(textInputDiagnostics);

        Assert.Equal(
            RunResult.Success,
            textInputEngine.RunGoal(
                "'$logtalk_set_text_input'(input_alias, 'a.'), read(input_alias, a), "
                    + "close(input_alias), '$logtalk_delete_text_input'(input_alias)",
                out var namedTextInputDiagnostics
            )
        );
        Assert.Empty(namedTextInputDiagnostics);

        Assert.Equal(
            RunResult.Success,
            textInputEngine.RunGoal(
                "'$logtalk_set_text_output'(q), write(w), " + "'$logtalk_text_output_assertion'(qw, Assertion), call(Assertion)",
                out var textOutputDiagnostics
            )
        );
        Assert.Empty(textOutputDiagnostics);

        Assert.Equal(
            RunResult.Success,
            textInputEngine.RunGoal(
                "'$logtalk_set_text_output'(out, q), write(out, w), "
                    + "'$logtalk_text_output_assertion'(out, qw, Assertion), call(Assertion)",
                out var namedTextOutputDiagnostics
            )
        );
        Assert.Empty(namedTextOutputDiagnostics);

        using var adapterEngine = CreateAdapterEngine(Path.GetTempPath());
        Assert.Equal(PrologLanguageMode.StrictIso, adapterEngine.Program.LanguageMode);
        var errors = new LogtalkTestDeclaration(
            "fixture.lgt",
            "iso_errors",
            "errors([type_error(atom,1), type_error(integer,1)])",
            null,
            "{throw(error(type_error(integer,1),context))}",
            false,
            null
        );
        Assert.True(Execute(errors, adapterEngine, out var errorsFailure), errorsFailure);

        var ball = new LogtalkTestDeclaration("fixture.lgt", "iso_ball", "ball(bla)", null, "{throw(bla)}", false, null);
        Assert.True(Execute(ball, adapterEngine, out var ballFailure), ballFailure);

        const string quickCheckSource = """
            twice(T) :-
                {term_variables(T, Vs1), term_variables(T, Vs2), Vs1 == Vs2}.
            quick_check(iso_quick_fixture, twice(+term)).
            """;
        Assert.True(LogtalkTestAdapter.TryReadSupportProgram(quickCheckSource, out var quickCheckSupport));
        using var quickCheckEngine = CreateAdapterEngine(Path.GetTempPath());
        quickCheckEngine.ConsultOrThrow(quickCheckSupport + "\n", "quick-check-fixture.lgt");
        var quickCheck = Assert.Single(LogtalkTestAdapter.ReadDeclarations(quickCheckSource, "quick-check-fixture.lgt"));
        Assert.True(ExecuteQuickCheck(quickCheck, quickCheckEngine, out var quickCheckFailure), quickCheckFailure);
    }

    // Characterize the fixture separately from the pinned suite. The ISO 8.11.5.4 example
    // ends after open/4. The upstream test additionally reads a term and checks immediate EOF.
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, "foo.", "catch((read(S, foo), fail), error(syntax_error(_), _), true)")]
    [InlineData(PrologLanguageMode.Modern, "foo.", "read(S, foo), at_end_of_stream(S)")]
    [InlineData(
        PrologLanguageMode.StrictIso,
        "foo. ",
        "read(S, foo), \\+ at_end_of_stream(S), get_char(S, ' '), at_end_of_stream(S)"
    )]
    public void OpenFixtureSeparatesOpeningReadingAndEndOfStream(PrologLanguageMode mode, string contents, string check)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-open-");
        try
        {
            using var engine = CreateAdapterEngine(root.FullName, mode);
            var result = engine.RunImplementationGoal(
                $"""
                '$logtalk_file_path'(dave, Path),
                '$logtalk_create_text_file'(Path, '{contents}'),
                open(Path, read, S, []), stream_property(S, mode(read)),
                {check}, close(S)
                """,
                out var diagnostics
            );
            Assert.Empty(diagnostics);
            Assert.Equal(RunResult.Success, result);
            Assert.Equal(Encoding.UTF8.GetBytes(contents), File.ReadAllBytes(Assert.Single(root.GetFiles()).FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PinnedIsoCorpusIsCompleteAndDirectCasesExecute()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to run the pinned independent conformance suite."
        );

        await RunPinnedIsoCorpusAsync(
            Environment.GetEnvironmentVariable(CaseVariable),
            Environment.GetEnvironmentVariable(ReportVariable),
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task PinnedIsoCorpusExecutesThroughGeneratedCSharpAndBothBoundaries()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(CompiledOptInVariable) == "1",
            $"Set {CompiledOptInVariable}=1 to run the generated-C# conformance matrix."
        );

        await RunPinnedIsoCorpusAsync(
            Environment.GetEnvironmentVariable(CaseVariable),
            Environment.GetEnvironmentVariable("DOTPROLOG_LOGTALK_GENERATED_REPORT_PATH"),
            TestContext.Current.CancellationToken,
            generatedMatrix: true
        );
    }

    [Fact]
    public async Task PinnedGeneratedCSharpMatrixExecutesUnderNativeAot()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(CompiledOptInVariable) == "1"
                && Environment.GetEnvironmentVariable(AotOptInVariable) == "1",
            $"Set {CompiledOptInVariable}=1 and {AotOptInVariable}=1 to run the generated NativeAOT matrix."
        );

        await RunPinnedIsoCorpusAsync(
            Environment.GetEnvironmentVariable(CaseVariable),
            Environment.GetEnvironmentVariable("DOTPROLOG_LOGTALK_GENERATED_AOT_REPORT_PATH"),
            TestContext.Current.CancellationToken,
            generatedMatrix: true,
            generatedNativeAot: true
        );
    }

    // Only the managed test passes the assembly loader. NativeAOT runners never reference it.
    internal delegate IReadOnlyList<string?> DirectIlRunner(
        CompiledConformanceSourceGenerator.SourceGroup group,
        string filesRoot,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Runs the pinned corpus without a test-framework dependency in the execution path, allowing
    /// the same implementation to be used by the direct NativeAOT entry point.
    /// </summary>
    internal static async Task RunPinnedIsoCorpusAsync(
        string? selectedId,
        string? reportPath,
        CancellationToken cancellationToken,
        bool generatedMatrix = false,
        bool generatedNativeAot = false,
        DirectIlRunner? directIl = null
    )
    {
        Require(selectedId is null || reportPath is null, "A full report cannot be combined with a selected case.");
        var checkout = Path.Combine(Path.GetTempPath(), $"dotprolog-logtalk-{Environment.ProcessId}");
        var adapterFilesRoot = Path.Combine(checkout, ".dotprolog-adapter");
        var engines = new Dictionary<string, PrologEngine>(StringComparer.Ordinal);
        Directory.CreateDirectory(checkout);

        try
        {
            // The corpus must be byte-identical on every platform: Windows git defaults to
            // autocrlf, and a CRLF working tree breaks ISO '\'-newline continuations in quoted
            // atoms.
            (var cloneExit, var cloneLog) = await ChildProcess.RunAsync(
                "git",
                [
                    "clone",
                    "--config",
                    "core.autocrlf=false",
                    "--depth",
                    "1",
                    "--branch",
                    Tag,
                    "--filter=blob:none",
                    "--sparse",
                    Repository,
                    checkout,
                ],
                RepositoryLayout.Root
            );
            Require(cloneExit == 0, $"Could not clone the pinned Logtalk suite:\n{cloneLog}");

            (var sparseExit, var sparseLog) = await ChildProcess.RunAsync(
                "git",
                ["-C", checkout, "sparse-checkout", "set", "tests/prolog"],
                RepositoryLayout.Root
            );
            Require(sparseExit == 0, $"Could not select the Logtalk Prolog tests:\n{sparseLog}");

            (var revisionExit, var revisionLog) = await ChildProcess.RunAsync(
                "git",
                ["-C", checkout, "rev-parse", "HEAD"],
                RepositoryLayout.Root
            );
            Require(revisionExit == 0, $"Could not read the Logtalk revision:\n{revisionLog}");
            Require(revisionLog.Trim() == Commit, $"Expected Logtalk commit {Commit}, got {revisionLog.Trim()}.");

            var testsRoot = Path.Combine(checkout, "tests", "prolog");
            var files = Directory.GetFiles(testsRoot, "tests.lgt", SearchOption.AllDirectories);
            Require(files.Length == 192, $"Expected 192 test files, got {files.Length}.");

            var sourceByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            LogtalkTestDeclaration[] declarations =
            [
                .. files.SelectMany(file =>
                {
                    var relativePath = Path.GetRelativePath(testsRoot, file).Replace('\\', '/');
                    var source = File.ReadAllText(file);
                    sourceByPath.Add(relativePath, source);
                    return LogtalkTestAdapter.ReadDeclarations(source, relativePath);
                }),
            ];

            Require(declarations.Length == 802, $"Expected 802 declarations, got {declarations.Length}.");
            Require(declarations.Count(test => !test.Disabled) == 773, "The enabled declaration inventory changed.");
            Require(declarations.Count(test => test.Disabled) == 29, "The disabled declaration inventory changed.");

            var outcomeKinds = declarations
                .Where(test => !test.Disabled)
                .GroupBy(test => test.OutcomeKind, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            Dictionary<string, int> expectedOutcomeKinds = new(StringComparer.Ordinal)
            {
                ["ball"] = 1,
                ["deterministic"] = 1,
                ["error"] = 154,
                ["errors"] = 17,
                ["exists"] = 41,
                ["fail"] = 3,
                ["false"] = 74,
                ["quick_check"] = 6,
                ["subsumes"] = 3,
                ["true"] = 460,
                ["variant"] = 13,
            };
            Require(
                expectedOutcomeKinds.Count == outcomeKinds.Count
                    && expectedOutcomeKinds.All(item => outcomeKinds.TryGetValue(item.Key, out var count) && count == item.Value),
                "The enabled outcome-kind inventory changed."
            );

            var supportByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((var path, var source) in sourceByPath)
            {
                if (LogtalkTestAdapter.TryReadSupportProgram(source, out var support))
                {
                    supportByPath.Add(path, support);
                }
            }

            HashSet<(string SourcePath, string Id)> conditionalAlternates =
            [
                .. declarations
                    .Where(test => !test.Disabled)
                    .GroupBy(test => (test.SourcePath, test.Id))
                    .Where(group => group.Count() > 1)
                    .Select(group => group.Key),
            ];
            HashSet<LogtalkTestDeclaration> applicableConditionalCases =
            [
                .. declarations.Where(test =>
                    !test.Disabled
                    && conditionalAlternates.Contains((test.SourcePath, test.Id))
                    && IsApplicableConditionalBranch(test)
                ),
            ];
            HashSet<LogtalkTestDeclaration> nonApplicableCases =
            [
                .. declarations.Where(test =>
                    !test.Disabled
                    && conditionalAlternates.Contains((test.SourcePath, test.Id))
                    && !applicableConditionalCases.Contains(test)
                ),
            ];
            Require(
                nonApplicableCases.Count == 5,
                $"The conditional-branch inventory changed: {nonApplicableCases.Count}: "
                    + string.Join("; ", nonApplicableCases.Select(test => $"{test.SourcePath} {test.Id} {test.ConditionalGoal}"))
            );

            LogtalkTestDeclaration[] directCases =
            [
                .. declarations.Where(test =>
                    !test.Disabled
                    && test.OutcomeKind
                        is "true"
                            or "false"
                            or "fail"
                            or "error"
                            or "errors"
                            or "ball"
                            or "exists"
                            or "subsumes"
                            or "variant"
                            or "deterministic"
                            or "quick_check"
                    && supportByPath.ContainsKey(test.SourcePath)
                    && (test.OutcomeKind == "quick_check" || LogtalkTestAdapter.TryUnwrapBackendGoal(test, out _))
                    && (!conditionalAlternates.Contains((test.SourcePath, test.Id)) || applicableConditionalCases.Contains(test))
                ),
            ];

            // lgtunit condition/1 options gate a test on a backend capability. The corpus guards
            // its bounded-arithmetic cases with condition(current_prolog_flag(bounded, true)),
            // which stopped holding when integers became unbounded.
            LogtalkTestDeclaration[] conditionExcludedCases = [.. directCases.Where(test => !ConditionOptionApplies(test))];
            Require(conditionExcludedCases.Length == 5, "The condition-option inventory changed.");
            Require(
                conditionExcludedCases.All(test => test.OutcomeKind == "error"),
                "A non-error case was excluded by a condition option."
            );
            directCases = [.. directCases.Where(ConditionOptionApplies)];
            nonApplicableCases.UnionWith(conditionExcludedCases);
            directCases = [.. directCases.Where(test => !StrictAuditOnlyCases.ContainsKey(test.Id))];

            Require(directCases.Length == 762, "The executable direct-case inventory changed.");
            Require(
                directCases.Count(test => test.OutcomeKind == "true") == 456,
                $"The true-case inventory changed: {directCases.Count(test => test.OutcomeKind == "true")}."
            );
            Require(directCases.Count(test => test.OutcomeKind == "false") == 74, "The false-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "fail") == 3, "The fail-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "error") == 149, "The error-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "variant") == 11, "The variant-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "exists") == 41, "The exists-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "subsumes") == 3, "The subsumes-case inventory changed.");
            Require(
                directCases.Count(test => test.OutcomeKind == "deterministic") == 1,
                "The deterministic-case inventory changed."
            );
            Require(directCases.Count(test => test.OutcomeKind == "errors") == 17, "The errors-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "ball") == 1, "The ball-case inventory changed.");
            Require(directCases.Count(test => test.OutcomeKind == "quick_check") == 6, "The QuickCheck inventory changed.");

            var casesToExecute = SelectCasesToExecute(directCases, selectedId);

            if (generatedMatrix)
            {
                await RunGeneratedMatrixAsync(
                    casesToExecute,
                    reportPath,
                    supportByPath,
                    testsRoot,
                    checkout,
                    generatedNativeAot,
                    cancellationToken
                );
                return;
            }

            var executionResults = new Dictionary<LogtalkTestDeclaration, string>();
            if (directIl is not null)
            {
                foreach (var group in casesToExecute.GroupBy(test => test.SourcePath, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    LogtalkTestDeclaration[] tests = [.. group];
                    var fixture = BuildCompiledGroup(tests, supportByPath[group.Key], testsRoot);
                    var results = directIl(fixture, adapterFilesRoot, cancellationToken);
                    Require(results.Count == tests.Length, $"Direct IL result count mismatch for {group.Key}.");
                    for (var index = 0; index < tests.Length; index++)
                    {
                        executionResults.Add(tests[index], results[index] is string error ? $"failed: {error}" : "passed");
                    }
                }
            }
            else
            {
                foreach (var test in casesToExecute)
                {
                    if (
                        !TryGetSourceEngine(
                            test,
                            supportByPath[test.SourcePath],
                            testsRoot,
                            adapterFilesRoot,
                            engines,
                            out var engine,
                            out var failure
                        ) || !Execute(test, engine, out failure)
                    )
                    {
                        executionResults.Add(test, $"failed: {failure}");
                    }
                    else
                    {
                        executionResults.Add(test, "passed");
                    }

                    // A case that leaks an open stream must not hold a file lock into the next case;
                    // Windows enforces sharing, so leaked writers make later opens fail.
                    engine?.Machine.Streams.CloseAll();
                }
            }

            Require(executionResults.Count == casesToExecute.Length, "Not all selected ISO cases ran.");
            if (reportPath is not null)
            {
                await WriteReportAsync(
                    reportPath,
                    directIl is null ? "consulted" : "direct-il",
                    declarations,
                    directCases,
                    nonApplicableCases,
                    executionResults,
                    cancellationToken
                );
            }

            var failures = executionResults
                .Where(pair => pair.Value != "passed")
                .Select(pair => $"{pair.Key.SourcePath} | {pair.Key.Id} | {pair.Value}")
                .ToArray();
            Require(failures.Length == 0, $"Independent ISO cases failed:\n{string.Join('\n', failures)}");
        }
        finally
        {
            foreach (var engine in engines.Values)
            {
                engine.Dispose();
            }

            DeleteCheckout(checkout);
        }
    }

    /// <summary>
    /// Deletes the cloned checkout. Git pack files are read-only, which Windows refuses to delete
    /// until the attribute is cleared.
    /// </summary>
    private static void DeleteCheckout(string checkout)
    {
        var root = new DirectoryInfo(checkout);
        if (!root.Exists)
        {
            return;
        }

        foreach (var entry in root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        root.Delete(recursive: true);
    }

    private static bool IsApplicableConditionalBranch(LogtalkTestDeclaration declaration)
    {
        if (declaration.ConditionalGoal is null)
        {
            throw new InvalidDataException(
                $"{declaration.SourcePath}: duplicate declaration {declaration.Id} is not conditional."
            );
        }

        return BackendConditionHolds(LogtalkTestAdapter.TranslateConditionalGoal(declaration.ConditionalGoal));
    }

    /// <summary>Whether a declaration's lgtunit <c>condition(Goal)</c> option, if any, holds here.</summary>
    private static bool ConditionOptionApplies(LogtalkTestDeclaration declaration) =>
        !LogtalkTestAdapter.TryReadConditionOption(declaration.Options, out var condition) || BackendConditionHolds(condition);

    private static bool BackendConditionHolds(string condition)
    {
        using var engine = new PrologEngine(
            PrologLanguageMode.StrictIso,
            new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes }
        )
        {
            Input = TextReader.Null,
            Output = TextWriter.Null,
        };
        RequireStrictIso(engine);
        condition = condition.Replace("current_logtalk_flag", "'$logtalk_current_flag'", StringComparison.Ordinal);
        var adapter = engine.ConsultImplementationText(
            "'$logtalk_current_flag'(prolog_dialect, dotprolog).\n'$logtalk_is_windows' :- fail.\n",
            "logtalk-conditions.pl"
        );
        Require(adapter.Success, string.Join("; ", adapter.Diagnostics));
        // The corpus's operating-system conditionals select newline expectations. DotProlog's text
        // convention is '\n' on every platform — nl/0 writes a bare line feed — so the unix branch
        // is the applicable one everywhere, including Windows hosts.
        try
        {
            var result = engine.RunImplementationGoal(condition, out var diagnostics);
            if (diagnostics.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Strict condition did not compile: {condition}: {string.Join("; ", diagnostics)}"
                );
            }

            return result == RunResult.Success;
        }
        catch (PrologException)
        {
            // A Logtalk flag or other wrapper-only condition cannot select a backend branch.
            return false;
        }
    }

    private static bool CurrentLogtalkFlag(Machine machine)
    {
        var flag = machine.Argument(0);
        if (flag.Tag != CellTag.Atom || machine.Symbols.AtomName(flag.Index) != "prolog_dialect")
        {
            return false;
        }

        return machine.Unify(machine.Argument(1), Cell.Atom(machine.Symbols.InternAtom("dotprolog")));
    }

    private static LogtalkTestDeclaration[] SelectCasesToExecute(LogtalkTestDeclaration[] directCases, string? selectedId)
    {
        if (selectedId is null)
        {
            return directCases;
        }

        LogtalkTestDeclaration[] selected =
        [
            .. directCases.Where(test => test.Id == selectedId || $"{test.SourcePath}#{test.Id}" == selectedId),
        ];
        Require(
            selected.Length == 1,
            $"Case identifier '{selectedId}' selected {selected.Length} cases; use source/path/tests.lgt#id."
        );

        var target = selected[0];
        LogtalkTestDeclaration[] sourceCases = [.. directCases.Where(test => test.SourcePath == target.SourcePath)];
        var targetIndex = Array.IndexOf(sourceCases, target);
        return sourceCases[..(targetIndex + 1)];
    }

    private static bool TryGetSourceEngine(
        LogtalkTestDeclaration test,
        string supportProgram,
        string testsRoot,
        string adapterFilesRoot,
        Dictionary<string, PrologEngine> engines,
        out PrologEngine engine,
        out string failure
    )
    {
        if (engines.TryGetValue(test.SourcePath, out engine!))
        {
            failure = string.Empty;
            return true;
        }

        engine = CreateAdapterEngine(adapterFilesRoot);
        if (
            LogtalkTestAdapter.IsIsoDirectiveFixture(test.SourcePath)
            && !TryLoadDirectiveFixture(test.SourcePath, testsRoot, engine, out failure)
        )
        {
            engine.Dispose();
            return false;
        }

        if (supportProgram.Length > 0)
        {
            var loaded = engine.ConsultText(supportProgram + "\n", test.SourcePath);
            if (!loaded.Success)
            {
                failure = $"support program did not compile: {string.Join("; ", loaded.Diagnostics)}";
                engine.Dispose();
                return false;
            }

            engine.RunPendingGoals();
        }

        engines.Add(test.SourcePath, engine);
        failure = string.Empty;
        return true;
    }

    internal static void LoadAdapterSupport(PrologEngine engine, string sourcePath, string supportProgram, string testsRoot)
    {
        if (LogtalkTestAdapter.IsIsoDirectiveFixture(sourcePath))
        {
            if (!TryLoadDirectiveFixture(sourcePath, testsRoot, engine, out var fixtureFailure))
            {
                throw new InvalidOperationException(fixtureFailure);
            }

            return;
        }

        if (supportProgram.Length == 0)
        {
            return;
        }

        var loaded = engine.ConsultText(supportProgram + "\n", sourcePath);
        if (!loaded.Success)
        {
            throw new InvalidOperationException($"support program did not compile: {string.Join("; ", loaded.Diagnostics)}");
        }

        if (engine.RunPendingGoals() is not RunResult.Success)
        {
            throw new InvalidOperationException("support program initialization failed");
        }
    }

    private static bool TryLoadDirectiveFixture(string sourcePath, string testsRoot, PrologEngine engine, out string failure)
    {
        foreach (var path in DirectiveFixturePaths(sourcePath, testsRoot))
        {
            var loaded = engine.ConsultFile(path);
            if (!loaded.Success)
            {
                failure = $"directive fixture {Path.GetFileName(path)} did not compile: {string.Join("; ", loaded.Diagnostics)}";
                return false;
            }
        }

        var initialized = engine.RunPendingGoals();
        if (initialized != RunResult.Success)
        {
            failure = $"directive fixture initialization returned {initialized}.";
            return false;
        }

        failure = string.Empty;
        return true;
    }

    private static string[] DirectiveFixturePaths(string sourcePath, string testsRoot)
    {
        var directory = Path.Combine(testsRoot, Path.GetDirectoryName(sourcePath)!);
        string[] files = sourcePath switch
        {
            "directives/discontiguous_1/tests.lgt" => ["file.pl"],
            "directives/ensure_loaded_1/tests.lgt" => ["main.pl"],
            "directives/include_1/tests.lgt" => ["main.pl"],
            "directives/initialization_1/tests.lgt" => ["main.pl"],
            "directives/multifile_1/tests.lgt" => ["file_1.pl", "file_2.pl"],
            "directives/op_3/tests.lgt" => ["file.pl"],
            _ => [],
        };
        return [.. files.Select(file => Path.Combine(directory, file))];
    }

    internal static PrologEngine CreateAdapterEngine(
        string filesRoot,
        PrologLanguageMode languageMode = PrologLanguageMode.StrictIso
    )
    {
        var engine = new PrologEngine(
            languageMode,
            languageMode == PrologLanguageMode.StrictIso
                ? new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes }
                : null
        )
        {
            Input = TextReader.Null,
            Output = TextWriter.Null,
        };
        if (languageMode == PrologLanguageMode.StrictIso)
        {
            RequireStrictIso(engine);
        }
        var loaded = engine.ConsultImplementationText(
            AdapterSupport(filesRoot) + "\n" + LogtalkTestAdapter.AdditionalSupport + "\n",
            "logtalk_adapter.pl"
        );
        Require(loaded.Success, $"Strict adapter did not compile: {string.Join("; ", loaded.Diagnostics)}");
        return engine;
    }

    internal static void AllowAdapterExecution(PrologEngine engine) => engine.Machine.AllowImplementationGoals = true;

    internal static string AdapterSupport(string filesRoot)
    {
        Directory.CreateDirectory(filesRoot);
        var root = filesRoot.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);
        var source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "conformance", "logtalk_adapter.pl"));
        return $"'$logtalk_root'('{root}').\n{source}";
    }

    private static void RequireStrictIso(PrologEngine engine)
    {
        Require(engine.Program.LanguageMode == PrologLanguageMode.StrictIso, "The ISO corpus requires a StrictIso engine.");
        var result = engine.RunGoal(
            "current_prolog_flag(double_quotes, codes), current_prolog_flag(char_conversion, on)",
            out var diagnostics
        );
        Require(
            result == RunResult.Success && diagnostics.Count == 0,
            $"The ISO corpus did not start with its explicit StrictIso reader configuration: {result}; {string.Join("; ", diagnostics)}"
        );
    }

    private static bool SetTextInput(Machine machine)
    {
        if (!TryReadTextContents(machine, machine.Argument(0), out var input))
        {
            return false;
        }

        machine.Input = new StringReader(input);
        return true;
    }

    private static bool SetNamedTextInput(Machine machine, Dictionary<string, string> paths)
    {
        var alias = machine.Argument(0);
        if (alias.Tag != CellTag.Atom || !TryReadTextContents(machine, machine.Argument(1), out var input))
        {
            return false;
        }

        var aliasName = machine.Symbols.AtomName(alias.Index);
        var path = Path.GetTempFileName();
        File.WriteAllText(path, input);
        _ = machine.Streams.Open(path, "read", aliasName, "text", reposition: false);
        paths.Add(aliasName, path);
        return true;
    }

    private static bool DeleteNamedTextInput(Machine machine, Dictionary<string, string> paths)
    {
        var alias = machine.Argument(0);
        if (alias.Tag != CellTag.Atom || !paths.Remove(machine.Symbols.AtomName(alias.Index), out var path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private static bool SetTextOutput(Machine machine)
    {
        if (!TryReadTextContents(machine, machine.Argument(0), out var initial))
        {
            return false;
        }

        machine.Output = new StringWriter(new StringBuilder(initial));
        return true;
    }

    private static bool SetNamedTextOutput(Machine machine)
    {
        var alias = machine.Argument(0);
        if (alias.Tag != CellTag.Atom || !TryReadTextContents(machine, machine.Argument(1), out var initial))
        {
            return false;
        }

        var path = Path.GetTempFileName();
        var stream = machine.Streams.Open(path, "write", machine.Symbols.AtomName(alias.Index), "text", reposition: false);
        stream.Writer!.Write(initial);
        return true;
    }

    private static bool TextOutputAssertion(Machine machine)
    {
        if (machine.Output is not StringWriter output)
        {
            return false;
        }

        var assertion = EqualityAssertion(machine, machine.Argument(0), output.ToString().ReplaceLineEndings("\n"));
        machine.Output = TextWriter.Null;
        return machine.Unify(machine.Argument(1), assertion);
    }

    private static bool NamedTextOutputAssertion(Machine machine)
    {
        if (!TryTakeNamedTextOutput(machine, machine.Argument(0), out var output))
        {
            return false;
        }

        var assertion = EqualityAssertion(machine, machine.Argument(1), output);
        return machine.Unify(machine.Argument(2), assertion);
    }

    private static bool TextOutputContents(Machine machine)
    {
        if (machine.Output is not StringWriter output)
        {
            return false;
        }

        var contents = CharacterList(machine, output.ToString().ReplaceLineEndings("\n"));
        machine.Output = TextWriter.Null;
        return machine.Unify(machine.Argument(0), contents);
    }

    private static bool NamedTextOutputContents(Machine machine)
    {
        if (!TryTakeNamedTextOutput(machine, machine.Argument(0), out var output))
        {
            return false;
        }

        return machine.Unify(machine.Argument(1), CharacterList(machine, output));
    }

    private static bool CheckNamedTextOutput(Machine machine)
    {
        if (
            !TryTakeNamedTextOutput(machine, machine.Argument(0), out var output)
            || !TryReadTextContents(machine, machine.Argument(1), out var expected)
        )
        {
            return false;
        }

        return output == expected;
    }

    private static bool FilePath(Machine machine, string filesRoot, Dictionary<string, string> fixturePaths)
    {
        var name = machine.Argument(0);
        if (name.Tag != CellTag.Atom)
        {
            return false;
        }

        var fixture = machine.Symbols.AtomName(name.Index);
        if (!fixturePaths.TryGetValue(fixture, out var path))
        {
            Directory.CreateDirectory(filesRoot);
            path = Path.Combine(filesRoot, $"{Guid.NewGuid():N}.tmp");
            fixturePaths.Add(fixture, path);
        }

        return machine.Unify(machine.Argument(1), Cell.Atom(machine.Symbols.InternAtom(path.Replace('\\', '/'))));
    }

    private static bool CreateTextFile(Machine machine)
    {
        var path = machine.Argument(0);
        if (path.Tag != CellTag.Atom || !TryReadTextContents(machine, machine.Argument(1), out var contents))
        {
            return false;
        }

        File.WriteAllText(machine.Symbols.AtomName(path.Index), contents);
        return true;
    }

    private static bool CreateBinaryFile(Machine machine)
    {
        var path = machine.Argument(0);
        if (path.Tag != CellTag.Atom || !TryReadBytes(machine, machine.Argument(1), out var contents))
        {
            return false;
        }

        File.WriteAllBytes(machine.Symbols.AtomName(path.Index), contents);
        return true;
    }

    private static bool ClosedStream(Machine machine, bool input)
    {
        var options = machine.Argument(1);
        if (options.Tag != CellTag.Atom || options.Index != machine.Symbols.EmptyList)
        {
            return false;
        }

        var path = Path.GetTempFileName();
        var stream = machine.Streams.Open(path, input ? "read" : "write", alias: null, "text", reposition: false);
        var handle = machine.CreateStructure(machine.Symbols.InternFunctor("$stream", 1), [Cell.Integer60(stream.Id)]);
        machine.Streams.Close(stream);
        File.Delete(path);
        return machine.Unify(machine.Argument(0), handle);
    }

    private static bool CreateBinaryOutput(Machine machine, string filesRoot)
    {
        if (
            !TryReadBytes(machine, machine.Argument(0), out var initial)
            || !TryOpenBinaryOutput(machine, filesRoot, alias: null, initial, out var stream)
        )
        {
            return false;
        }

        var handle = machine.CreateStructure(machine.Symbols.InternFunctor("$stream", 1), [Cell.Integer60(stream.Id)]);
        return machine.Unify(machine.Argument(1), handle);
    }

    private static bool SetNamedBinaryOutput(Machine machine, string filesRoot)
    {
        var alias = machine.Argument(0);
        return alias.Tag == CellTag.Atom
            && TryReadBytes(machine, machine.Argument(1), out var initial)
            && TryOpenBinaryOutput(machine, filesRoot, machine.Symbols.AtomName(alias.Index), initial, out _);
    }

    private static bool TryOpenBinaryOutput(
        Machine machine,
        string filesRoot,
        string? alias,
        byte[] initial,
        out PrologStream stream
    )
    {
        Directory.CreateDirectory(filesRoot);
        var path = Path.Combine(filesRoot, $"{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, initial);
        stream = machine.Streams.Open(path, "append", alias, "binary", reposition: false);
        return true;
    }

    private static bool BinaryOutputAssertion(Machine machine)
    {
        if (!TryTakeBinaryOutput(machine, machine.Streams.CurrentOutput, out var output))
        {
            return false;
        }

        return machine.Unify(machine.Argument(1), EqualityAssertion(machine, machine.Argument(0), ByteList(machine, output)));
    }

    private static bool NamedBinaryOutputAssertion(Machine machine)
    {
        var alias = machine.Argument(0);
        if (
            alias.Tag != CellTag.Atom
            || !TryTakeBinaryOutput(machine, machine.Streams.ByAlias(machine.Symbols.AtomName(alias.Index)), out var output)
        )
        {
            return false;
        }

        return machine.Unify(machine.Argument(2), EqualityAssertion(machine, machine.Argument(1), ByteList(machine, output)));
    }

    private static bool TryTakeBinaryOutput(Machine machine, PrologStream? stream, out byte[] output)
    {
        if (stream is null || stream.IsPermanent)
        {
            output = [];
            return false;
        }

        var path = stream.Name;
        machine.Streams.Close(stream);
        output = File.ReadAllBytes(path);
        File.Delete(path);
        return true;
    }

    private static Cell ByteList(Machine machine, byte[] bytes)
    {
        Cell[] items = [.. bytes.Select(value => Cell.Integer60(value))];
        return machine.CreateList(items, Cell.Atom(machine.Symbols.EmptyList));
    }

    private static Cell EqualityAssertion(Machine machine, Cell expected, Cell actual) =>
        machine.CreateStructure(machine.Symbols.InternFunctor("==", 2), [expected, actual]);

    private static bool TryReadBytes(Machine machine, Cell item, out byte[] contents)
    {
        var bytes = new List<byte>();

        while (item.Tag == CellTag.Structure && machine.HeapAt(item.Index).Index == machine.Symbols.ListFunctor)
        {
            var head = machine.Dereference(machine.HeapAt(item.Index + 1));
            if (head.Tag != CellTag.Integer || head.Integer is < byte.MinValue or > byte.MaxValue)
            {
                contents = [];
                return false;
            }

            bytes.Add((byte)head.Integer);
            item = machine.Dereference(machine.HeapAt(item.Index + 2));
        }

        if (item.Tag != CellTag.Atom || item.Index != machine.Symbols.EmptyList)
        {
            contents = [];
            return false;
        }

        contents = [.. bytes];
        return true;
    }

    private static bool TryTakeNamedTextOutput(Machine machine, Cell alias, out string output)
    {
        if (alias.Tag != CellTag.Atom)
        {
            output = string.Empty;
            return false;
        }

        var stream = machine.Streams.ByAlias(machine.Symbols.AtomName(alias.Index));
        if (stream?.Writer is null)
        {
            output = string.Empty;
            return false;
        }

        var path = stream.Name;
        machine.Streams.Close(stream);

        // The corpus states its expectations with '\n'; the platform newline the writer produced
        // is not what these cases measure.
        output = File.ReadAllText(path).ReplaceLineEndings("\n");
        File.Delete(path);
        return true;
    }

    private static Cell EqualityAssertion(Machine machine, Cell expected, string actual) =>
        machine.CreateStructure(
            machine.Symbols.InternFunctor("==", 2),
            [expected, Cell.Atom(machine.Symbols.InternAtom(actual))]
        );

    private static Cell CharacterList(Machine machine, string text)
    {
        Cell[] characters = [.. text.Select(character => Cell.Atom(machine.Symbols.InternAtom(character.ToString())))];
        return machine.CreateList(characters, Cell.Atom(machine.Symbols.EmptyList));
    }

    private static bool TryReadTextContents(Machine machine, Cell item, out string contents)
    {
        var text = new StringBuilder();

        if (item.Tag == CellTag.Atom)
        {
            text.Append(machine.Symbols.AtomName(item.Index));
        }
        else
        {
            while (item.Tag == CellTag.Structure && machine.HeapAt(item.Index).Index == machine.Symbols.ListFunctor)
            {
                var head = machine.Dereference(machine.HeapAt(item.Index + 1));
                if (head.Tag != CellTag.Atom)
                {
                    contents = string.Empty;
                    return false;
                }

                text.Append(machine.Symbols.AtomName(head.Index));
                item = machine.Dereference(machine.HeapAt(item.Index + 2));
            }

            if (item.Tag != CellTag.Atom || item.Index != machine.Symbols.EmptyList)
            {
                contents = string.Empty;
                return false;
            }
        }

        contents = text.ToString();
        return true;
    }

    internal static void WriteReportHeader(Utf8JsonWriter writer, string backend)
    {
        writer.WriteStartObject();
        writer.WriteString("backend", backend);
        writer.WriteString("repository", Repository);
        writer.WriteString("tag", Tag);
        writer.WriteString("commit", Commit);
    }

    private static async Task WriteReportAsync(
        string path,
        string backend,
        LogtalkTestDeclaration[] declarations,
        LogtalkTestDeclaration[] directCases,
        HashSet<LogtalkTestDeclaration> nonApplicableCases,
        Dictionary<LogtalkTestDeclaration, string> executionResults,
        CancellationToken cancellationToken
    )
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var output = File.Create(path);
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        WriteReportHeader(writer, backend);
        writer.WriteStartObject("summary");
        writer.WriteNumber("total", declarations.Length);
        writer.WriteNumber("enabled", declarations.Count(test => !test.Disabled));
        writer.WriteNumber("applicable", declarations.Count(test => !test.Disabled && !nonApplicableCases.Contains(test)));
        writer.WriteNumber("disabled", declarations.Count(test => test.Disabled));
        writer.WriteNumber("not_applicable", nonApplicableCases.Count);
        writer.WriteNumber(
            "audit_only",
            declarations.Count(test =>
                !test.Disabled && !nonApplicableCases.Contains(test) && StrictAuditOnlyCases.ContainsKey(test.Id)
            )
        );
        writer.WriteNumber("passed", executionResults.Count(result => result.Value == "passed"));
        writer.WriteNumber(
            "failed",
            executionResults.Count(result => result.Value.StartsWith("failed:", StringComparison.Ordinal))
        );
        writer.WriteNumber(
            "unsupported",
            declarations.Count(test =>
                !test.Disabled
                && !nonApplicableCases.Contains(test)
                && !StrictAuditOnlyCases.ContainsKey(test.Id)
                && !directCases.Contains(test)
            )
        );
        writer.WriteEndObject();
        writer.WriteStartArray("cases");

        foreach (var test in declarations)
        {
            var status =
                test.Disabled ? "upstream-disabled"
                : nonApplicableCases.Contains(test) ? "not-applicable"
                : StrictAuditOnlyCases.ContainsKey(test.Id) ? "audit-only"
                : executionResults.TryGetValue(test, out var result) ? result
                : "unsupported";
            writer.WriteStartObject();
            writer.WriteString("source", test.SourcePath);
            writer.WriteString("id", test.Id);
            writer.WriteString("expectation", test.Outcome);
            writer.WriteString("status", status);
            if (StrictAuditOnlyCases.TryGetValue(test.Id, out var auditReason))
            {
                writer.WriteString("audit_reason", auditReason);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken);
    }

    internal static string? CheckCase(PrologEngine engine, string name, bool deterministic, bool compiled)
    {
        try
        {
            var id = engine.Program.Symbols.InternFunctor(name, 0);
            if (!engine.Program.IsDefined(id) || BytecodeProgram.IsCompiledTarget(engine.Program.EntryPointOf(id)) != compiled)
            {
                return $"{name}/0 has no {(compiled ? "compiled" : "bytecode")} entry point";
            }

            // PrologHost.Prove releases the call and clears its alternatives before returning.
            // Inspect the machine's first solution while its choice points are still live.
            var result = engine.Machine.Solve(id);
            if (result != RunResult.Success)
            {
                return $"{name}/0 failed ({result})";
            }

            return deterministic && engine.Machine.HasAlternatives ? $"{name}/0 left a choice point" : null;
        }
        catch (PrologException error)
        {
            return $"uncaught {error.Message}";
        }
        finally
        {
            // Leaked streams can lock a fixture file for the next case on Windows.
            engine.Machine.Streams.CloseAll();
        }
    }

    private static CompiledConformanceSourceGenerator.SourceGroup BuildCompiledGroup(
        LogtalkTestDeclaration[] tests,
        string support,
        string testsRoot
    )
    {
        var path = tests[0].SourcePath;
        var cases = BuildCompiledCases(tests, out var names);
        IReadOnlyList<(string Name, string Text)> compiledSupport =
            LogtalkTestAdapter.IsIsoDirectiveFixture(path)
                ? [.. DirectiveFixturePaths(path, testsRoot).Select(file => (file, File.ReadAllText(file)))]
            : support.Length == 0 ? []
            : [(path, support)];

        return new(path, support, compiledSupport, cases, names);
    }

    private static async Task RunGeneratedMatrixAsync(
        LogtalkTestDeclaration[] directCases,
        string? reportPath,
        Dictionary<string, string> supportByPath,
        string testsRoot,
        string checkout,
        bool nativeAot,
        CancellationToken cancellationToken
    )
    {
        var groups = directCases
            .GroupBy(test => test.SourcePath, StringComparer.Ordinal)
            .Select(group => BuildCompiledGroup([.. group], supportByPath[group.Key], testsRoot))
            .ToArray();

        var results = Path.Combine(checkout, "generated-results.json");
        var generatedPath = Path.Combine(checkout, "CompiledConformance.g.cs");
        await File.WriteAllTextAsync(
            generatedPath,
            CompiledConformanceSourceGenerator.Generate(groups, testsRoot, Path.Combine(checkout, "generated-adapter"), results),
            cancellationToken
        );
        string log;
        try
        {
            log = await RunCompiledRunnerAsync(checkout, generatedPath, nativeAot);
        }
        finally
        {
            // Preserve the actual outcomes even when an assertion failed.
            if (reportPath is not null && File.Exists(results))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
                File.Copy(results, reportPath, overwrite: true);
            }
        }

        using var report = JsonDocument.Parse(await File.ReadAllBytesAsync(results, cancellationToken));
        ValidateGeneratedReport(report.RootElement, directCases, nativeAot);
        var expected = directCases.Length * 3;
        Require(log.Contains($"compiled-conformance: {expected}/{expected}, failed=0", StringComparison.Ordinal), log);
    }

    internal static async Task<string> RunCompiledRunnerAsync(string checkout, string generatedPath, bool nativeAot)
    {
        var project = Path.Combine(RepositoryLayout.Root, "tests", "Integration", "Integration.Tests.csproj");
        if (!nativeAot)
        {
            (var exitCode, var log) = await ChildProcess.RunAsync(
                "dotnet",
                [
                    "run",
                    "-nodereuse:false",
                    "--project",
                    project,
                    "--configuration",
                    "Release",
                    $"-p:CompiledConformanceSource={generatedPath}",
                    "-p:CompiledConformanceRunner=true",
                    $"-p:RunnerIsolationRoot={Path.Combine(checkout, "out-managed")}{Path.DirectorySeparatorChar}",
                ],
                RepositoryLayout.Root
            );
            Require(exitCode == 0, $"Generated-C# conformance matrix failed:\n{log}");
            return log;
        }

        var publish = Path.Combine(checkout, "publish");
        (var publishExit, var publishLog) = await ChildProcess.RunAsync(
            "dotnet",
            [
                "publish",
                "-nodereuse:false",
                project,
                "--configuration",
                "Release",
                "--runtime",
                RuntimeInformation.RuntimeIdentifier,
                "-p:NativeConformanceRunner=true",
                "-p:CompiledConformanceRunner=true",
                $"-p:CompiledConformanceSource={generatedPath}",
                $"-p:RunnerIsolationRoot={Path.Combine(checkout, "out-native")}{Path.DirectorySeparatorChar}",
                "--output",
                publish,
                "--nologo",
            ],
            RepositoryLayout.Root
        );
        Require(publishExit == 0, $"Generated-C# NativeAOT publish failed:\n{publishLog}");
        Require(!publishLog.Contains("warning IL", StringComparison.Ordinal), publishLog);
        Require(!Directory.EnumerateFiles(publish, "*.dll").Any(), "Managed assemblies in NativeAOT output.");
        var executable = Path.Combine(publish, OperatingSystem.IsWindows() ? "Integration.Tests.exe" : "Integration.Tests");
        (var runExit, var runLog) = await ChildProcess.RunAsync(executable, [], RepositoryLayout.Root);
        Require(runExit == 0, $"Generated-C# NativeAOT matrix failed:\n{runLog}");
        return runLog;
    }

    private static string BuildCompiledCases(
        LogtalkTestDeclaration[] tests,
        out IReadOnlyList<(string Name, LogtalkTestDeclaration Test)> names
    )
    {
        var source = new StringBuilder();
        List<(string Name, LogtalkTestDeclaration Test)> predicates = [];

        for (var index = 0; index < tests.Length; index++)
        {
            var test = tests[index];
            var name = $"$dotprolog_iso_case_{index.ToString(CultureInfo.InvariantCulture)}";
            var sourceName = $"'{name}'";
            predicates.Add((name, test));

            if (test.OutcomeKind != "quick_check")
            {
                source.Append(sourceName).Append(" :- ").Append(BuildAssertion(test)).AppendLine(".");
                continue;
            }

            (var property, var inputs) = QuickCheckInputs(test);
            List<string> trials = [];
            for (var trial = 0; trial < inputs.Count; trial++)
            {
                var trialName = $"{name}_trial_{trial.ToString(CultureInfo.InvariantCulture)}";
                trials.Add($"'{trialName}'");
                source
                    .Append('\'')
                    .Append(trialName)
                    .Append("' :- ")
                    .Append(property)
                    .Append('(')
                    .Append(inputs[trial])
                    .AppendLine(").");
            }

            source.Append(sourceName).Append(" :- ").Append(string.Join(", ", trials)).AppendLine(".");
        }

        names = predicates;
        return source.ToString();
    }

    private static bool Execute(LogtalkTestDeclaration test, PrologEngine engine, out string failure)
    {
        if (test.OutcomeKind == "quick_check")
        {
            return ExecuteQuickCheck(test, engine, out failure);
        }

        var assertion = BuildAssertion(test);

        try
        {
            var loaded = engine.ConsultImplementationText(
                $"'dotprolog_iso_case' :- {assertion}.\n",
                $"{test.SourcePath}.assertion.pl"
            );
            if (!loaded.Success)
            {
                failure = $"adapter goal did not compile: {string.Join("; ", loaded.Diagnostics)} | {assertion}";
                return false;
            }

            var result = engine.RunImplementationGoal("dotprolog_iso_case", out _);
            if (result != RunResult.Success)
            {
                failure = $"expected {test.Outcome}, got {result} | {assertion}";
                return false;
            }

            if (test.OutcomeKind == "deterministic" && engine.Machine.HasAlternatives)
            {
                failure = $"expected deterministic success, but the goal left a choice point | {assertion}";
                return false;
            }
        }
        catch (PrologException exception)
        {
            failure = $"uncaught {exception.Message} | {assertion}";
            return false;
        }

        failure = string.Empty;
        return true;
    }

    private static string BuildAssertion(LogtalkTestDeclaration test)
    {
        if (!LogtalkTestAdapter.TryUnwrapBackendGoal(test, out var goal))
        {
            throw new InvalidOperationException($"{test.Id}: adapter did not find one backend goal");
        }

        return test.OutcomeKind switch
        {
            "true" when test.Outcome == "true" => $"({goal})",
            "true" => $"(({goal}), ({LogtalkTestAdapter.TranslateAssertion(ArgumentOf(test.Outcome, "true"))}))",
            "exists" => $"(({goal}), ({LogtalkTestAdapter.TranslateAssertion(ArgumentOf(test.Outcome, "exists"))}))",
            "false" or "fail" => $"\\+ ({goal})",
            "error" => $"catch((({goal}), fail), error(ExternalError, _), ExternalError = ({ArgumentOf(test.Outcome, "error")}))",
            "errors" => $"catch((({goal}), fail), ExternalBall, "
                + $"'$logtalk_member'(ExternalBall, {LogtalkTestAdapter.TranslateErrorAlternatives(ArgumentOf(test.Outcome, "errors"))}))",
            "ball" => $"catch((({goal}), fail), ExternalBall, ExternalBall = ({ArgumentOf(test.Outcome, "ball")}))",
            "subsumes" => SubsumesAssertion(goal, test.Outcome),
            "variant" => VariantAssertion(goal, test.Outcome),
            "deterministic" when test.Outcome == "deterministic" => $"({goal})",
            _ => throw new InvalidOperationException($"Unsupported direct expectation: {test.Outcome}"),
        };
    }

    private static bool ExecuteQuickCheck(LogtalkTestDeclaration test, PrologEngine engine, out string failure)
    {
        (var property, var inputs) = QuickCheckInputs(test);

        for (var trial = 0; trial < inputs.Count; trial++)
        {
            var goal = $"{property}({inputs[trial]})";
            try
            {
                var result = engine.RunImplementationGoal(goal, out var diagnostics);
                if (diagnostics.Count > 0)
                {
                    failure = $"QuickCheck trial {trial + 1} did not compile: " + $"{string.Join("; ", diagnostics)} | {goal}";
                    return false;
                }

                if (result != RunResult.Success)
                {
                    failure = $"QuickCheck trial {trial + 1} failed | {goal}";
                    return false;
                }
            }
            catch (PrologException exception)
            {
                failure = $"QuickCheck trial {trial + 1} raised {exception.Message} | {goal}";
                return false;
            }
        }

        failure = string.Empty;
        return true;
    }

    private static (string Property, IReadOnlyList<string> Inputs) QuickCheckInputs(LogtalkTestDeclaration test) =>
        test.Id switch
        {
            "iso_term_variables_2_01" or "iso_quick_fixture" => ("twice", GenerateTermInputs(seed: 13211)),
            "iso_term_variables_2_02" => ("chain", GenerateTermInputs(seed: 13212)),
            "iso_number_chars_2_14" => ("round_trip", GenerateIntegerInputs(seed: 16714)),
            "iso_number_chars_2_15" => ("round_trip", GenerateFloatInputs(seed: 16715)),
            "iso_number_codes_2_12" => ("round_trip", GenerateIntegerInputs(seed: 16812)),
            "iso_number_codes_2_13" => ("round_trip", GenerateFloatInputs(seed: 16813)),
            _ => throw new InvalidOperationException($"Unsupported QuickCheck declaration: {test.Id}"),
        };

    private static IReadOnlyList<string> GenerateIntegerInputs(int seed)
    {
        string[] edgeCases =
        [
            "0",
            "1",
            "-1",
            Cell.MinInteger.ToString(CultureInfo.InvariantCulture),
            Cell.MaxInteger.ToString(CultureInfo.InvariantCulture),
        ];
        var random = new DeterministicRandom(seed);
        return
        [
            .. edgeCases,
            .. Enumerable
                .Range(0, 100 - edgeCases.Length)
                .Select(_ => random.Next(-1000, 1001).ToString(CultureInfo.InvariantCulture)),
        ];
    }

    private static IReadOnlyList<string> GenerateFloatInputs(int seed)
    {
        string[] edgeCases = ["0.0", "1.0", "-1.0", "0.000000000001"];
        var random = new DeterministicRandom(seed);
        return
        [
            .. edgeCases,
            .. Enumerable
                .Range(0, 100 - edgeCases.Length)
                .Select(_ => FloatLiteral(random.Next(-1000, 1001) * random.NextDouble())),
        ];
    }

    private static IReadOnlyList<string> GenerateTermInputs(int seed)
    {
        var random = new DeterministicRandom(seed);
        return [.. Enumerable.Range(0, 100).Select(_ => GenerateTerm(random, depth: 3))];
    }

    private static string GenerateTerm(DeterministicRandom random, int depth)
    {
        string[] variables = ["A", "B", "C", "_"];
        string[] atoms = ["a", "z", "[]", "{}", "'a b'", "'\\\\'"];

        var shape = depth == 0 ? random.Next(4) : random.Next(9);
        return shape switch
        {
            0 => variables[random.Next(variables.Length)],
            1 => atoms[random.Next(atoms.Length)],
            2 => random.Next(-1000, 1001).ToString(CultureInfo.InvariantCulture),
            3 => FloatLiteral(random.Next(-1000, 1001) * random.NextDouble()),
            4 => $"f({GenerateTerm(random, depth - 1)})",
            5 => $"pair({GenerateTerm(random, depth - 1)},{GenerateTerm(random, depth - 1)})",
            6 => $"[{GenerateTerm(random, depth - 1)},{GenerateTerm(random, depth - 1)}]",
            7 => $"[{GenerateTerm(random, depth - 1)}|{GenerateTerm(random, depth - 1)}]",
            _ => $"node({GenerateTerm(random, depth - 1)},"
                + $"{GenerateTerm(random, depth - 1)},"
                + $"{GenerateTerm(random, depth - 1)})",
        };
    }

    private static string FloatLiteral(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        if (text.Contains('.'))
        {
            return text;
        }

        var exponent = text.IndexOf('E', StringComparison.Ordinal);
        if (exponent < 0)
        {
            exponent = text.IndexOf('e', StringComparison.Ordinal);
        }

        return exponent >= 0 ? text.Insert(exponent, ".0") : $"{text}.0";
    }

    private sealed class DeterministicRandom(int seed)
    {
        private uint state = unchecked((uint)seed);

        public int Next(int maximum)
        {
            return Next(0, maximum);
        }

        public int Next(int minimum, int maximum)
        {
            var range = checked((uint)(maximum - minimum));
            return minimum + (int)(NextUInt32() % range);
        }

        public double NextDouble()
        {
            return NextUInt32() / ((double)uint.MaxValue + 1.0);
        }

        private uint NextUInt32()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
    }

    private static string VariantAssertion(string goal, string outcome)
    {
        var arguments = ArgumentOf(outcome, "variant");
        var separator = LogtalkTestAdapter.FindArgumentSeparator(arguments);
        if (separator < 0)
        {
            throw new InvalidDataException($"Malformed variant expectation: {outcome}");
        }

        var left = arguments[..separator].Trim();
        var right = arguments[(separator + 1)..].Trim();
        return $"(({goal}), subsumes_term(({left}), ({right})), subsumes_term(({right}), ({left})))";
    }

    private static string SubsumesAssertion(string goal, string outcome)
    {
        var arguments = ArgumentOf(outcome, "subsumes");
        var separator = LogtalkTestAdapter.FindArgumentSeparator(arguments);
        if (separator < 0)
        {
            throw new InvalidDataException($"Malformed subsumes expectation: {outcome}");
        }

        var expected = arguments[..separator].Trim();
        var actual = arguments[(separator + 1)..].Trim();
        return $"(({goal}), subsumes_term(({expected}), ({actual})))";
    }

    private static string ArgumentOf(string outcome, string functor)
    {
        var prefix = $"{functor}(";
        if (!outcome.StartsWith(prefix, StringComparison.Ordinal) || !outcome.EndsWith(')'))
        {
            throw new InvalidDataException($"Malformed {functor} expectation: {outcome}");
        }

        return outcome[prefix.Length..^1];
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
