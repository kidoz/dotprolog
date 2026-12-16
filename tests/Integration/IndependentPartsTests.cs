using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

public sealed partial class LogtalkConformanceTests
{
    private const string TreallaCommit = "f42247432cc3217d7d302688efd2d087aac9cc1c";
    private const string SwiCommit = "04a900ba3785a706092703f3572ebee53b064cae";
    private const string LogtalkRoot = $"https://raw.githubusercontent.com/LogtalkDotOrg/logtalk3/{Commit}/tests/logtalk/";
    private const string SwiRoot = $"https://raw.githubusercontent.com/SWI-Prolog/swipl-devel/{SwiCommit}/tests/";

    private sealed record Example(
        int Part,
        string Id,
        string Source,
        string? Exclusion = null,
        bool? AcceptRule = null,
        MixedSource? Mixed = null,
        string? ExpectedAnswers = null
    );

    // Keep interfaces with the generated half so imports and meta-argument templates
    // are available before either body is prepared.
    private sealed record MixedSource(
        string Interfaces,
        string Provider,
        string Caller,
        string CallerModule,
        string ProviderModule,
        string Predicate,
        int Arity,
        bool Reconsult = false
    )
    {
        internal Example ToModuleExample(string id) => new(2, id, $"{Interfaces}\n{Provider}\n{Caller}\n", Mixed: this);

        internal (string Compiled, IndependentPartsRunner.MixedCall Call) Split(bool generatedCaller)
        {
            var compiled = Interfaces + "\n" + (generatedCaller ? Caller : Provider) + "\n";
            var consulted = (generatedCaller ? Provider : Caller) + "\n";
            var check = ModuleProcedureName.For(CallerModule, "check");
            var target = ModuleProcedureName.For(ProviderModule, Predicate);
            return (compiled, new(consulted, check, target, Arity, generatedCaller, Reconsult));
        }
    }

    private const string GeneratedCaller = "generated-to-consulted";
    private const string ConsultedCaller = "consulted-to-generated";

    private sealed record RunnerCheck(Example Example, PrologLanguageMode Mode, string? Direction = null)
    {
        internal string Key => Direction == null ? $"{Mode}/{Example.Id}" : $"{Mode}/{Direction}/{Example.Id}";
    }

    // A difference is reported separately from an upstream pass. Check both the original
    // assertion and the specific observed alternative so an unrelated failure cannot satisfy it.
    private static string? ExpectedDifference(string id) =>
        id switch
        {
            "swi/meta_predicate/qualify/118" => "Result == success, X == m2:m1:x",
            "logtalk/dcgs_graphic_02" => "predefined predicate",
            "logtalk/dcgs_bypass_02" => "accepted at preparation",
            "logtalk/phrase_3_06" => ExpandedCulprit("[Input,Rest]", "(1,Input=Rest)"),
            "logtalk/phrase_3_07" => ExpandedCulprit("[Token,Mid,Rest]", "([]=[Token|Mid],1,Mid=Rest)"),
            "logtalk/phrase_3_08" or "logtalk/phrase_3_09" => ExpandedCulprit(
                "[Input,Token,Rest]",
                "([Input]=[Token|Rest];1,[Input]=Rest)"
            ),
            "logtalk/phrase_3_11" or "logtalk/phrase_3_13" => ErrorOutcome("existence_error(procedure,foo/2)"),
            "logtalk/phrase_3_15" => ErrorOutcome("existence_error(procedure,{}/2)"),
            _ => null,
        };

    // A pattern may ignore context or a wildcard field, but must never fill in a
    // missing part of the observed exception.
    private static string ErrorOutcome(string formal) => $"subsumes_term(threw(error({formal},_)), Result)";

    // Name the actual variables in first-occurrence order. Identity then checks
    // the whole expansion without binding its variables to fit the expectation.
    private static string ExpandedCulprit(string variables, string goal) =>
        ErrorOutcome("type_error(callable,_)")
        + $", Result = threw(error(type_error(callable,Expansion),_)), term_variables(Expansion,{variables}), Expansion == {goal}";

    [Theory]
    [InlineData("consulted")]
    [InlineData("direct-il")]
    public void IndependentExamplesCheckOutcomesAndAllAnswers(string path)
    {
        const string matches = """
            test(sequence, all(X == [one,two])) :- (X=one ; X=two).
            test(any_culprit, error(type_error(callable,_))) :- throw(error(type_error(callable,1),ctx)).
            test(any_tag, throws(tag(_))) :- throw(tag(1)).
            """;
        const string mismatches = """
            test(missing, all(X == [one])) :- (X=one ; X=two).
            test(wrong_ball, error(instantiation_error)) :- throw(error(other,ctx)).
            test(missing_culprit, error(type_error(callable,1))) :- throw(error(type_error(callable,_),ctx)).
            test(missing_tag, throws(tag(1))) :- throw(tag(_)).
            test(unexpected, fail) :- throw(unexpected).
            """;
        void Run(LogtalkTestDeclaration test) =>
            CheckExample(
                new Example(3, test.Id, Assertion(test)),
                path,
                PrologLanguageMode.StrictIso,
                TestContext.Current.CancellationToken
            );

        foreach (var test in ReadTests(matches, "fixture", 3))
            Run(test);
        foreach (var test in ReadTests(mismatches, "fixture", 5))
        {
            var error = Assert.Throws<InvalidOperationException>(() => Run(test));
            Assert.StartsWith("Unexpected output '", error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("consulted")]
    [InlineData("direct-il")]
    public void IndependentGrammarDifferencesCheckVariableSharing(string path)
    {
        // Unification alone could fill in a missing error field or make a
        // malformed expansion appear to have the expected variable sharing.
        const string fixture = """
            test(phrase_3_06, error(type_error(callable,1))) :- throw(error(type_error(callable,(1,X=[])),ctx)).
            test(phrase_3_07, error(type_error(callable,1))) :- throw(error(type_error(callable,([]=[_|T],1,U=_)),ctx)).
            test(phrase_3_08, error(type_error(callable,1))) :- throw(error(type_error(callable,([A]=[B|T];1,[B]=T)),ctx)).
            test(phrase_3_09, error(type_error(callable,1))) :- throw(error(type_error(_,([A]=[B|T];1,[A]=T)),ctx)).
            test(phrase_3_11, error(type_error(list,1))) :- throw(error(existence_error(procedure,_),ctx)).
            test(phrase_3_13, error(type_error(list,[1|2]))) :- throw(error(existence_error(_,foo/2),ctx)).
            test(phrase_3_15, true(Input == Rest)) :- throw(error(existence_error(procedure,{}/_),ctx)).
            """;
        foreach (var test in ReadTests(fixture, "fixture", 7))
        {
            var id = "logtalk/" + test.Id;
            var expected = ExpectedDifference(id);
            Assert.NotNull(expected);
            var output = RunStrictExample(
                id,
                Assertion(test, expected),
                path == "direct-il",
                TestContext.Current.CancellationToken
            );
            Assert.StartsWith("threw(", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void IndependentRunnerRequiresOneOutcomePerModeAndCase()
    {
        var example = new Example(3, "logtalk/dcgs_graphic_02", "", AcceptRule: true);
        RunnerCheck[] checks = [new(example, PrologLanguageMode.StrictIso)];
        const string key = "StrictIso/logtalk/dcgs_graphic_02";
        const string row = $"parts/{key}=predefined procedure";
        var results = ReadPartsOutput($"Build succeeded.\n{row}\r\n", checks);
        CheckOutput(example, results[key]);
        Assert.Throws<InvalidOperationException>(() => CheckOutput(example, "rejected"));
        Assert.Throws<InvalidOperationException>(() => ReadPartsOutput("", checks));
        Assert.Throws<InvalidOperationException>(() => ReadPartsOutput($"{row}\n{row}", checks));
        Assert.Throws<InvalidOperationException>(() =>
            ReadPartsOutput("parts/Modern/logtalk/dcgs_graphic_02=predefined procedure", checks)
        );
        Assert.Throws<InvalidOperationException>(() => ReadPartsOutput($"{row}\nparts/{key}_extra=passed", checks));
    }

    [Fact]
    public void IndependentRunnerRejectsAnEntirelyConsultedModulePair()
    {
        // The query alone would print "passed" in either direction.
        const string source = """
            :- module(provider).
            :- export(ok/0).
            :- end_module(provider).
            :- body(provider).
            ok.
            :- end_body(provider).
            :- import(provider, ok/0).
            check :- ok, write(passed).
            :- initialization(check).

            """;
        var call = new IndependentPartsRunner.MixedCall(source, "check", ModuleProcedureName.For("provider", "ok"), 0, true);
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("passed", RunStrictExample("fixture", source, false, token));
        Assert.Equal("Wrong or missing check/0 entry point", IndependentPartsRunner.Execute(mode, _ => [], call, token));
        Assert.Equal(
            "Wrong or missing provider entry point",
            IndependentPartsRunner.Execute(mode, _ => [], call with { GeneratedCaller = false }, token)
        );
    }

    // Exercise the same source split without downloading fixtures or building a child project.
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void IndependentRunnerChecksGrammarAnswersCutsAndThrowsOnRedo(PrologLanguageMode mode, bool compiledCaller)
    {
        const string fixture = """
            test(answers, all(X-R == [a-[b,c],b-[],a-[b,c]])) :- phrase(([X];[_,X,_];[X]),[a,b,c],R).
            test(cut, all(X == [first])) :- phrase(token,[X]).
            test(redo, throws(on_redo)) :- findall(X,phrase(token,[X]),_).
            """;
        var tests = ReadTests(fixture, "fixture", 3);
        Run(GrammarExample("answers", tests[0]));
        Run(GrammarExample("cut", tests[1], "token", "token --> [first], !. token --> [second]."));
        Run(GrammarExample("redo", tests[2], "token", "token --> [first]. token --> {throw(on_redo)}."));

        void Run(Example example) =>
            CheckOutput(example, RunMixedDirectIl(example, mode, compiledCaller, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void IndependentRunnerChecksImportedCallbacksAcrossDirectIl(PrologLanguageMode mode, bool compiledCaller)
    {
        var example = new MixedSource(
            """
            :- module(provider).
            :- metapredicate(invoke(:)).
            :- end_module(provider).
            :- module(client).
            :- end_module(client).
            """,
            """
            :- body(provider).
            invoke(G) :- call(G).
            item(wrong_module).
            :- end_body(provider).
            """,
            """
            :- body(client).
            :- import(provider).
            item(a).
            item(b).
            item(a).
            check :- findall(X, invoke(item(X)), Xs), Xs == [a,b,a], write(passed).
            :- initialization(check).
            :- end_body(client).
            """,
            "client",
            "provider",
            "invoke",
            1
        ).ToModuleExample("callback");
        CheckOutput(example, RunMixedDirectIl(example, mode, compiledCaller, TestContext.Current.CancellationToken));
    }

    private static string RunMixedDirectIl(Example example, PrologLanguageMode mode, bool compiledCaller, CancellationToken token)
    {
        var (compiled, call) = example.Mixed!.Split(compiledCaller);
        var model = CompileExample(example.Id, compiled, mode);
        return WithDirectIl(model, install => IndependentPartsRunner.Execute(mode, install, call, token));
    }

    private static Example SwiModuleExample(string name, string goal, string expected)
    {
        var (interfaces, provider, caller) = SwiDifferentialTests.ModuleSources(goal, mixed: true);
        var split = new MixedSource(interfaces, provider, caller, "dp_client", "dp_source", "dp_read", 1);
        return split.ToModuleExample("swi-query/" + name) with { ExpectedAnswers = expected };
    }

    private static Example SwiGrammarExample(string name, string rules, string goal, string expected)
    {
        var probe = SwiDifferentialTests.GrammarProbe(goal) + "\n:- initialization(check).";
        var split = new MixedSource("", rules, probe, "user", "user", "dp_rule", 3);
        return new(3, "swi-grammar/" + name, $"{rules}\n{probe}\n", Mixed: split, ExpectedAnswers: expected);
    }

    private static Example SwiModuleGrammarExample(
        string name,
        string goal,
        string expected,
        string? strictExpected,
        PrologLanguageMode mode
    )
    {
        var strict = mode == PrologLanguageMode.StrictIso && strictExpected != null;
        var (interfaces, provider, caller) = SwiDifferentialTests.ModuleGrammarSources(goal, strict);
        var split = new MixedSource(interfaces, provider, caller, "dp_client", "dp_source", "dp_first", 3);
        return new(
            3,
            "swi-module-grammar/" + name,
            $"{interfaces}\n{provider}\n{caller}\n",
            Mixed: split,
            ExpectedAnswers: strict ? strictExpected : expected
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultKeepsOnlyCurrentStaticClausesWhileAnOldReaderIsSuspended(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(store). :- end_module(store).\n", "interface.pl");
        const string file = "clauses.pl";
        engine.ConsultOrThrow(":- body(store). p(a). p(b). p(b). :- end_body(store).\n", file);
        var predicate = engine.Program.Modules.Declare("store").Predicate(new("p", 1));
        using var answers = engine.Query("clause(store:p(X),_)").Solutions().GetEnumerator();
        Assert.True(answers.MoveNext());
        Assert.Equal("a", answers.Current["X"].ToString());
        const string text = ":- body(store). p(c). p(d). :- end_body(store).\n";
        engine.ConsultOrThrow(text, file);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 32; i++)
            engine.ConsultOrThrow(text, file);
        Assert.Equal(2, predicate.StaticClauses.Count);
        Assert.Equal(code, engine.Program.CodeLength);
        Assert.Equal(constants, engine.Program.ConstantCount);
        Assert.True(answers.MoveNext());
        Assert.Equal("b", answers.Current["X"].ToString());
        Assert.True(answers.MoveNext());
        Assert.Equal("b", answers.Current["X"].ToString());
        Assert.False(answers.MoveNext());
        Assert.True(engine.Query("findall(X,store:p(X),[c,d]), findall(X,clause(store:p(X),_),[c,d])").Prove());
        engine.ConsultOrThrow(":- body(store). p(d). p(c). :- end_body(store).\n", file);
        Assert.True(engine.Query("store:p(c), findall(X,store:p(X),[d,c])").Prove());
    }

    private static Example GrammarReconsultation()
    {
        const string interfaces = """
            :- module(store). :- export([part//1,entry//1,read_entry//1,word//1]). :- end_module(store).
            :- module(bridge). :- reexport(store). :- end_module(bridge).
            :- module(client). :- end_module(client).
            """;
        const string provider = """
            :- body(store).
            :- multifile(part//1).
            :- dynamic(entry//1).
            part(base) --> [t].
            entry(base) --> [t].
            read_entry(X) --> entry(X).
            word(seed) --> [t].
            :- end_body(store).
            """;
        const string caller = """
            :- body(client).
            :- import(bridge).
            gather(X) :- phrase(read_entry(X),[t]).
            check :- findall(X, (gather(X) ; phrase(part(X),[t]) ; phrase(word(X),[t])), Xs), writeq(Xs).
            :- initialization(check).
            :- end_body(client).
            """;
        var mixed = new MixedSource(interfaces, provider, caller, "client", "store", "read_entry", 3, Reconsult: true);
        return new(
            3,
            "reconsult/grammar",
            $"{interfaces}\n{provider}\n{caller}\n",
            Mixed: mixed,
            ExpectedAnswers: "[base,asserted,new,base,extra,replaced]"
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void ReconsultGrammarAcrossMixedCalls(PrologLanguageMode mode, bool compiledCaller)
    {
        var example = GrammarReconsultation();
        CheckOutput(example, RunMixedDirectIl(example, mode, compiledCaller, TestContext.Current.CancellationToken));
    }

    private static Example DynamicGrammarExample(string name, string goal, string expected)
    {
        var (interfaces, provider, caller) = SwiDifferentialTests.DynamicGrammarSources(goal);
        var split = new MixedSource(interfaces, provider, caller, "dp_client", "dp_source", "dp_read", 3);
        return new(3, name, $"{interfaces}\n{provider}\n{caller}\n", Mixed: split, ExpectedAnswers: expected);
    }

    internal static void CheckDynamicGrammarAnswers(string name, string goal, string expected, CancellationToken token)
    {
        var example = DynamicGrammarExample(name, goal, expected);
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            CheckGrammarAnswers(example, mode, token);
    }

    internal static void CheckSwiModuleGrammarAnswers(
        string name,
        string goal,
        string expected,
        string? strictExpected,
        CancellationToken token
    )
    {
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            CheckGrammarAnswers(SwiModuleGrammarExample(name, goal, expected, strictExpected, mode), mode, token);
    }

    internal static void CheckSwiModuleAnswers(string name, string goal, string expected, CancellationToken token)
    {
        var example = SwiModuleExample(name, goal, expected);
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            CheckMixedAnswers(example, mode, token);
    }

    internal static void CheckSwiGrammarAnswers(string name, string rules, string goal, string expected, CancellationToken token)
    {
        var example = SwiGrammarExample(name, rules, goal, expected);
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            CheckGrammarAnswers(example, mode, token);
    }

    private static void CheckGrammarAnswers(Example example, PrologLanguageMode mode, CancellationToken token)
    {
        Assert.Equal(example.ExpectedAnswers, RunExample(example.Id, example.Source, false, mode, token));
        Assert.Equal(example.ExpectedAnswers, RunExample(example.Id, example.Source, true, mode, token));
        CheckMixedAnswers(example, mode, token);
    }

    private static void CheckMixedAnswers(Example example, PrologLanguageMode mode, CancellationToken token)
    {
        Assert.Equal(example.ExpectedAnswers, RunMixedDirectIl(example, mode, true, token));
        Assert.Equal(example.ExpectedAnswers, RunMixedDirectIl(example, mode, false, token));
    }

    [Fact]
    public async Task IndependentModuleAndGrammarExamples()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to download pinned module and grammar examples."
        );
        var token = TestContext.Current.CancellationToken;
        using var client = new HttpClient();
        var cases = await ReadExamples(client, token);
        Require(
            cases.Count == 126 && cases.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() == 126,
            "Independent inventory changed."
        );
        Require(
            cases.Count(c => c.Exclusion != null) == 8 && cases.Count(c => ExpectedDifference(c.Id) != null) == 10,
            "Review exclusions and differences."
        );
        var updates = SwiDifferentialTests
            .DynamicGrammarCases.Select(row =>
            {
                var (name, goal, expected) = row.Data;
                return DynamicGrammarExample("swi-dynamic-grammar/" + name, goal, expected);
            })
            .Concat(
                SwiDifferentialTests.ImplicitGrammarCases.Select(row =>
                {
                    var (name, goal, expected) = row.Data;
                    return DynamicGrammarExample("implicit-grammar/" + name, goal, expected);
                })
            )
            .Append(GrammarReconsultation())
            .ToArray();
        var updateIds = updates.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        Require(
            SwiDifferentialTests.DynamicGrammarCases.Count == 24
                && SwiDifferentialTests.ImplicitGrammarCases.Count == 5
                && updateIds.Count == 30,
            "Review dynamic grammar comparisons and implicit update coverage."
        );

        var results = new List<object>();
        var modernRecheck = new List<object>();
        var mixedModules = new { strictIso = new List<object>(), modern = new List<object>() };
        var mixedGrammars = new { strictIso = new List<object>(), modern = new List<object>() };
        var mixedSwiModules = new { strictIso = new List<object>(), modern = new List<object>() };
        var mixedSwiGrammars = new { strictIso = new List<object>(), modern = new List<object>() };
        var mixedGrammarUpdates = new { strictIso = new List<object>(), modern = new List<object>() };
        var failures = new List<string>();
        foreach (var example in cases)
        {
            string[] paths =
                example.Exclusion != null ? ["excluded"]
                : example.AcceptRule != null ? ["preparation"]
                : ["consulted", "direct-il"];
            foreach (var path in paths)
            {
                Record(new(example, PrologLanguageMode.StrictIso), path);
                // Keep the 126-case upstream baseline independent of mode parity checks.
                if (ExpectedDifference(example.Id) != null)
                    Record(new(example, PrologLanguageMode.Modern), path);
            }
        }

        var runtime = cases.Where(c => c.Exclusion == null && c.AcceptRule == null).ToArray();
        Require(
            runtime.Count(c => c.Part == 2) == 16 && runtime.Count(c => c.Part == 3) == 43 && runtime.All(c => c.Mixed != null),
            "Review mixed module and grammar coverage."
        );
        // These repository queries use the same fixed answer lists as the separate SWI oracle.
        var swiQueries = SwiDifferentialTests
            .ModuleCases.Select(row =>
            {
                var (name, goal, expected) = row.Data;
                return SwiModuleExample(name, goal, expected);
            })
            .ToArray();
        Require(
            swiQueries.Length == 24 && swiQueries.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() == 24,
            "Review SWI module query coverage."
        );
        var swiGrammars = SwiDifferentialTests
            .GrammarCases.Select(row =>
            {
                var (name, rules, goal, expected) = row.Data;
                return SwiGrammarExample(name, rules, goal, expected);
            })
            .ToArray();
        Require(
            swiGrammars.Length == 24 && swiGrammars.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() == 24,
            "Review SWI grammar query coverage."
        );
        var moduleGrammars = SwiDifferentialTests.ModuleGrammarCases;
        Require(
            moduleGrammars.Count == 24
                && moduleGrammars.Select(row => row.Data.Item1).Distinct(StringComparer.Ordinal).Count() == 24
                && moduleGrammars.Count(row => row.Data.Item4 != null) == 6,
            "Review SWI module grammar query coverage and StrictIso expectations."
        );
        var mixedChecks = new List<RunnerCheck>();
        foreach (var example in runtime.Concat(swiQueries).Concat(swiGrammars).Concat(updates))
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            AddMixed(example, mode);

        foreach (var row in moduleGrammars)
        {
            var (name, goal, expected, strictExpected) = row.Data;
            foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
                AddMixed(SwiModuleGrammarExample(name, goal, expected, strictExpected, mode), mode);
        }

        void AddMixed(Example example, PrologLanguageMode mode)
        {
            mixedChecks.Add(new(example, mode, GeneratedCaller));
            mixedChecks.Add(new(example, mode, ConsultedCaller));
        }

        // Direct IL runs inside the managed test host, independently of the child builds.
        foreach (var check in mixedChecks)
            Record(check, "direct-il");

        if (Environment.GetEnvironmentVariable(CompiledOptInVariable) == "1")
        {
            var checks = cases
                .Where(c => c.Exclusion == null)
                .Select(c => new RunnerCheck(c, PrologLanguageMode.StrictIso))
                .Concat(
                    cases.Where(c => ExpectedDifference(c.Id) != null).Select(c => new RunnerCheck(c, PrologLanguageMode.Modern))
                )
                .Concat(mixedChecks)
                .ToArray();
            var root = Directory.CreateTempSubdirectory("dotprolog-parts-");
            try
            {
                var source = Path.Combine(root.FullName, "Parts.g.cs");
                await File.WriteAllTextAsync(source, GeneratePartsRunner(checks), token);
                await CheckRunner(false);
                if (Environment.GetEnvironmentVariable(AotOptInVariable) == "1")
                    await CheckRunner(true);

                async Task CheckRunner(bool nativeAot)
                {
                    token.ThrowIfCancellationRequested();
                    var log = await RunCompiledRunnerAsync(root.FullName, source, nativeAot);
                    var observations = ReadPartsOutput(log, checks);
                    foreach (var check in checks)
                        Record(check, nativeAot ? "nativeaot" : "generated-csharp", observations[check.Key]);
                }
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }

        void Record(RunnerCheck check, string path, string? output = null)
        {
            token.ThrowIfCancellationRequested();
            var (example, mode, direction) = check;
            var rows = mode == PrologLanguageMode.StrictIso ? results : modernRecheck;
            if (direction != null)
            {
                path += "/" + direction;
                var mixed = (example.Part, example.ExpectedAnswers != null) switch
                {
                    (2, false) => mixedModules,
                    (3, false) => mixedGrammars,
                    (2, true) => mixedSwiModules,
                    (3, true) when updateIds.Contains(example.Id) => mixedGrammarUpdates,
                    (3, true) => mixedSwiGrammars,
                    _ => throw new InvalidOperationException(example.Id),
                };
                rows = mode == PrologLanguageMode.StrictIso ? mixed.strictIso : mixed.modern;
            }
            else if (example.AcceptRule != null && output != null)
                path += "-preparation";

            string? failure = null;
            if (example.Exclusion == null)
            {
                try
                {
                    if (direction != null)
                        output ??= RunMixedDirectIl(example, mode, direction == GeneratedCaller, token);
                    if (output == null)
                        CheckExample(example, path, mode, token);
                    else
                        CheckOutput(example, output);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failure = ex.Message;
                    failures.Add($"{example.Id} ({mode}, {path}): {failure}");
                }
            }

            if (example.ExpectedAnswers is { } expected)
            {
                rows.Add(
                    new
                    {
                        example.Id,
                        path,
                        expected,
                        actual = output,
                        status = failure == null ? "passed" : "failed",
                        failure,
                    }
                );
                return;
            }

            var difference = ExpectedDifference(example.Id);
            rows.Add(
                new
                {
                    example.Part,
                    example.Id,
                    path,
                    status = failure != null ? "failed"
                    : example.Exclusion != null ? "excluded"
                    : difference != null ? "different"
                    : "passed",
                    difference,
                    example.Exclusion,
                    failure,
                }
            );
        }

        if (Environment.GetEnvironmentVariable("DOTPROLOG_PARTS_REPORT_PATH") is { Length: > 0 } report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            await File.WriteAllTextAsync(
                report,
                JsonSerializer.Serialize(
                    new
                    {
                        logtalk = Commit,
                        swi = SwiCommit,
                        trealla = TreallaCommit,
                        results,
                        modernRecheck,
                        mixedModules,
                        mixedGrammars,
                        mixedSwiModules,
                        mixedSwiGrammars,
                        mixedGrammarUpdates,
                    },
                    JsonSerializerOptions.Web
                ),
                token
            );
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static void CheckExample(Example example, string path, PrologLanguageMode mode, CancellationToken token)
    {
        var output =
            example.AcceptRule != null
                ? IndependentPartsRunner.Prepare(mode, example.Id, example.Source)
                : RunExample(example.Id, example.Source, path == "direct-il", mode, token);
        CheckOutput(example, output);
    }

    private static void CheckOutput(Example example, string output)
    {
        var different = ExpectedDifference(example.Id) != null;
        var expected =
            example.ExpectedAnswers
            ?? example.AcceptRule switch
            {
                true => different ? "predefined procedure" : "accepted",
                false => different ? "accepted" : "rejected",
                null => different ? "different" : "passed",
            };
        Require(output == expected, $"Unexpected output '{output}', expected '{expected}'.");
    }

    // Compile each runnable fixture separately to preserve its own modules, operators and database.
    // Preparation cases include invalid rules, so the child consults those sources at runtime.
    private static string GeneratePartsRunner(IReadOnlyList<RunnerCheck> checks)
    {
        var source = new StringBuilder(
            """
            // <auto-generated />
            #nullable enable
            using DotProlog.Runtime;
            namespace Integration.Tests;
            internal static class CompiledConformanceGenerated
            {
                internal static int Run()
                {
            """
        );
        var fixtures = new StringBuilder();
        for (var index = 0; index < checks.Count; index++)
        {
            var (example, mode, direction) = checks[index];
            var id = SyntaxFacts.Literal(example.Id);
            var key = SyntaxFacts.Literal($"parts/{checks[index].Key}=");
            string call;
            if (example.AcceptRule != null)
            {
                call = $"IndependentPartsRunner.Prepare(PrologLanguageMode.{mode}, {id}, {SyntaxFacts.Literal(example.Source)})";
            }
            else
            {
                var name = $"Fixture{index.ToString(CultureInfo.InvariantCulture)}";
                var compiled = example.Source;
                var extra = "";
                if (direction != null)
                {
                    var (sourceText, mixed) = example.Mixed!.Split(direction == GeneratedCaller);
                    compiled = sourceText;
                    extra = string.Create(
                        CultureInfo.InvariantCulture,
                        $", new({SyntaxFacts.Literal(mixed.Source)}, {SyntaxFacts.Literal(mixed.Caller)}, {SyntaxFacts.Literal(mixed.Provider)}, {mixed.Arity}, {(mixed.GeneratedCaller ? "true" : "false")}, {(mixed.Reconsult ? "true" : "false")})"
                    );
                }
                var generated = CompiledProgramEmitter.Generate(
                    [(example.Id, compiled)],
                    name,
                    [],
                    mode,
                    IndependentPartsRunner.Flags,
                    out var diagnostics
                );
                Require(generated.Length > 0, $"{example.Id} ({mode}) {string.Join("; ", diagnostics)}");
                fixtures.AppendLine(generated);
                call = $"IndependentPartsRunner.Execute(PrologLanguageMode.{mode}, {name}.Install{extra})";
            }
            source.AppendLine(CultureInfo.InvariantCulture, $"global::System.Console.WriteLine({key} + {call});");
        }
        return source.AppendLine("return 0; }").Append(fixtures).AppendLine("}").ToString();
    }

    private static Dictionary<string, string> ReadPartsOutput(string output, IReadOnlyList<RunnerCheck> checks)
    {
        var observations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith("parts/", StringComparison.Ordinal))
                continue;
            var pair = line[6..].Split('=', 2);
            Require(pair.Length == 2 && observations.TryAdd(pair[0], pair[1]), $"Invalid or duplicate result '{line}'.");
        }
        foreach (var check in checks)
            Require(observations.ContainsKey(check.Key), $"Missing result for {check.Key}.");
        Require(observations.Count == checks.Count, $"Expected {checks.Count} results, received {observations.Count}.");
        return observations;
    }

    internal static string RunStrictExample(string id, string source, bool directIl, CancellationToken token) =>
        RunExample(id, source, directIl, PrologLanguageMode.StrictIso, token);

    private static CompiledProgramModel CompileExample(string id, string source, PrologLanguageMode mode)
    {
        var model = CompiledProgramBuilder.Compile(
            [(id, source)],
            [],
            mode,
            IndependentPartsRunner.Flags,
            out var diagnostics,
            indexFirstArgument: true
        );
        return model ?? throw new InvalidOperationException(string.Join("; ", diagnostics));
    }

    private static string RunExample(string id, string source, bool directIl, PrologLanguageMode mode, CancellationToken token)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode, IndependentPartsRunner.Flags) { Input = TextReader.Null, Output = output };
        engine.Machine.CancellationToken = token;
        RunResult result;
        if (directIl)
        {
            var model = CompileExample(id, source, mode);
            result = WithDirectIl(model, install => engine.RunInitializers(install(engine)));
        }
        else
        {
            var loaded = engine.ConsultText(source, id);
            Require(loaded.Success, string.Join("; ", loaded.Diagnostics));
            result = engine.RunPendingGoals();
        }
        Require(result == RunResult.Success, $"Initialization returned {result}, output '{output}'.");
        return output.ToString();
    }

    // Only process reviewed bytes. Line ranges below refer to these revisions, including comments.
    private static async Task<List<Example>> ReadExamples(HttpClient client, CancellationToken token)
    {
        async Task<string> Fetch(string url, string hash)
        {
            var bytes = await client.GetByteArrayAsync(new Uri(url), token);
            Require(Convert.ToHexStringLower(SHA256.HashData(bytes)) == hash, $"Unexpected contents at {url}");
            return Encoding.UTF8.GetString(bytes);
        }

        const string imports = LogtalkRoot + "directives/use_module_2/";
        var module = await Fetch(imports + "module.pl", "fa4daa349c71b0b82da9b6c48daaea6902f6ddce1a8941f0f706e402b4f066a0");
        var plain = await Fetch(imports + "plain.pl", "776314c56aa04495be559c88f730ab6b9889c9abc57750c34d538a8b669ab2a2");
        var use = await Fetch(imports + "tests.lgt", "924859912f85e501ab0bd07e7936a9db98ee6dcfb967c46f72a2a68e5f83034d");
        var dcgs = await Fetch(
            LogtalkRoot + "dcgs/tests.lgt",
            "45587684b53603f27e17727efc5888f27d8ba9a15e1b2bc19ea7a817c11bdda1"
        );
        var phrase = await Fetch(
            LogtalkRoot + "methods/phrase_2_3/tests.lgt",
            "1f24934a17ef563a1e64fadac50f1a6de165a987cfe591212d05b3f528e51a3e"
        );
        var meta = await Fetch(
            SwiRoot + "core_lang/test_meta_predicate.pl",
            "6c6d4a2ab10db3f82e14bbba11c053141572a7656e705122f0210a3f6131b1fd"
        );
        var control = await Fetch(
            SwiRoot + "db/test_module.pl",
            "8f450d8e3becbe045bbf1924035d1b56c96c301deb0c29a5e953d460d65a47fe"
        );
        var grammar = await Fetch(
            SwiRoot + "core_lang/test_dcg.pl",
            "2753af8a59d574dd6f52ea595dc98536eb723efe2148cc678b342573a2cd57fc"
        );

        List<Example> cases = [];
        foreach (var test in ReadTests(use, "use_module_2", 6))
        {
            var id = "logtalk/" + test.Id;
            if (test.Id == "use_module_2_01")
                cases.Add(
                    new MixedSource(
                        """
                        :- module(module).
                        :- export([p/1,q/1,r/1,s/2,t/2]).
                        :- end_module(module).
                        """,
                        $"""
                        :- body(module).
                        {Lines(module, 43, 53)}
                        :- end_body(module).
                        """,
                        $"""
                        :- import(module,p/1).
                        {Assertion(test)}
                        """,
                        "user",
                        "module",
                        "p",
                        1
                    ).ToModuleExample(id)
                );
            else if (test.Id == "use_module_2_06")
                cases.Add(
                    new MixedSource(
                        """
                        :- module(user).
                        :- metapredicate(bar(:)).
                        :- end_module(user).
                        """,
                        plain.Split(":- meta_predicate(bar(0)).")[1],
                        $"""
                        :- module(client).
                        :- end_module(client).
                        :- body(client).
                        :- import(user,bar/1).
                        {Lines(use, 61, 61)}
                        {Assertion(test)}
                        :- end_body(client).
                        """,
                        "client",
                        "user",
                        "bar",
                        1
                    ).ToModuleExample(id)
                );
            else
                cases.Add(new(2, id, "", "Logtalk import aliases or argument templates"));
        }

        foreach (var test in ReadTests(dcgs, "dcgs", 59))
        {
            // expand_term/2 is a Logtalk API. These expectations only test acceptance of a rule.
            const string opening = "expand_term((";
            const string closing = "), _)";
            var body = test.Body!;
            Require(body.StartsWith(opening, StringComparison.Ordinal) && body.EndsWith(closing, StringComparison.Ordinal), body);
            Require(test.Outcome is "true" or "error(_)", test.Outcome);
            cases.Add(
                new(3, "logtalk/" + test.Id, body[opening.Length..^closing.Length] + ".\n", AcceptRule: test.Outcome == "true")
            );
        }
        foreach (var test in ReadTests(phrase, "phrase_2_3", 27))
        {
            var id = "logtalk/" + test.Id;
            if (test.Id is "phrase_2_01" or "phrase_3_01")
                cases.Add(new(3, id, "", "Logtalk object privacy"));
            else
            {
                const string prefix = "{logtalk << ";
                Require(test.Body!.StartsWith(prefix, StringComparison.Ordinal) && test.Body.EndsWith('}'), test.Body);
                cases.Add(GrammarExample(id, test with { Body = test.Body[prefix.Length..^1] }));
            }
        }

        // SWI's plunit module becomes an explicit caller. ISO uses * for ordinary arguments.
        foreach (var (start, end) in new[] { (107, 109), (110, 111), (112, 114), (118, 119), (122, 123), (124, 125) })
        {
            var test = SwiTest(meta, start, end);
            var id = $"swi/meta_predicate/{test.Id}/{start}";
            cases.Add(
                new MixedSource(
                    """
                    :- module(provider).
                    :- metapredicate(m(:,*)).
                    :- metapredicate(m(:,*,*)).
                    :- metapredicate(m2(*,:,*)).
                    :- end_module(provider).
                    :- module(client).
                    :- end_module(client).
                    """,
                    $"""
                    :- body(provider).
                    {Lines(meta, 53, 56)}
                    :- end_body(provider).
                    """,
                    $"""
                    :- body(client).
                    :- import(provider).
                    this(client).
                    {Lines(meta, 67, 67)}
                    {Assertion(test, ExpectedDifference(id))}
                    :- end_body(client).
                    """,
                    "client",
                    "provider",
                    start == 124 ? "m2" : "m",
                    start >= 122 ? 3 : 2
                ).ToModuleExample(id)
            );
        }
        cases.Add(
            new MixedSource(
                """
                :- module(test_module).
                :- end_module(test_module).
                """,
                $"""
                :- body(test_module).
                {Lines(control, 61, 62)}
                :- end_body(test_module).
                """,
                $"""
                :- body(test_module).
                {Assertion(SwiTest(control, 84, 85))}
                :- end_body(test_module).
                """,
                "test_module",
                "test_module",
                "t",
                1
            ).ToModuleExample("swi/module/qcontrol")
        );

        void Grammar(int first, int last, string? predicate = null, string rules = "")
        {
            var test = SwiTest(grammar, first, last);
            cases.Add(GrammarExample($"swi/dcg/{test.Id}/{first}", test, predicate, rules));
        }
        foreach (var line in new[] { 84, 86, 88, 90, 92, 101, 103, 109 })
            Grammar(line, line + 1);
        Grammar(94, 98);
        Grammar(161, 162, "a", Lines(grammar, 158, 159));
        Grammar(163, 165, "a", Lines(grammar, 158, 159));
        Grammar(170, 171, "ac", Lines(grammar, 167, 168));
        Grammar(172, 174, "ac", Lines(grammar, 167, 168));
        Grammar(178, 179, "bx", Lines(grammar, 176, 176));
        Grammar(180, 182, "bx", Lines(grammar, 176, 176));
        Grammar(198, 199, "a", Lines(grammar, 196, 197));
        // The generator only uses a finite ascending range and lists of a known length.
        // Neither helper is predefined in StrictIso.
        Grammar(
            241,
            252,
            "s",
            """
            between(L,H,L) :- L =< H.
            between(L,H,N) :- L < H, Next is L+1, between(Next,H,N).
            length([],0).
            length([_|T],N) :- N > 0, M is N-1, length(T,M).

            """ + Lines(grammar, 226, 238)
        );
        Grammar(278, 281, "zeroes", Lines(grammar, 257, 276));
        const string database =
            $"https://raw.githubusercontent.com/trealla-prolog/trealla-prolog/{TreallaCommit}/tests/sundry/clause_retract_module";
        var clauses = await Fetch(database + ".pl", "33c131d3a125a24598df70f5725173875b91d9adc4339d00936792a389ad8082");
        var answers = await Fetch(database + ".expected", "d1606a08d3dbb4a26615fc411d4ac5e92794166d01d906dd91288347d5775e66");
        cases.AddRange(TreallaDatabaseExamples(clauses, answers));
        return cases;
    }

    private static Example GrammarExample(string id, LogtalkTestDeclaration test, string? predicate = null, string rules = "")
    {
        var difference = ExpectedDifference(id);
        var assertion = Assertion(test, difference);
        var source = rules.Length == 0 ? assertion : rules + "\n" + assertion;
        if (predicate != null)
        {
            // The named nonterminals in this selection all have two implicit list arguments.
            return new(3, id, source, Mixed: new MixedSource("", rules, assertion, "user", "user", predicate, 2));
        }

        // A standalone phrase call has no user rule to split off. Keep the original
        // goal intact and pass its named variables back to the caller's assertion.
        var parsed = TermReader.ReadTerm(test.Body!, id);
        Require(parsed.Success && parsed.Clauses.Count == 1, $"{id}: {string.Join("; ", parsed.Diagnostics)}");
        var names = LintSyntax
            .Variables(parsed.Clauses[0])
            .Where(variable => !variable.IsAnonymous)
            .Select(variable => variable.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        const string helper = "dcg_probe";
        var call = names.Length == 0 ? helper : $"{helper}({string.Join(",", names)})";
        var provider = $"{call} :- ({test.Body}).";
        var caller = Assertion(test with { Body = call }, difference);
        return new(3, id, source, Mixed: new MixedSource("", provider, caller, "user", "user", helper, names.Length));
    }

    private static IEnumerable<Example> TreallaDatabaseExamples(string source, string answers)
    {
        // Each case starts in a fresh engine. Declare the module and its empty dynamic
        // predicates up front instead of creating the module implicitly on first assertion.
        const string declarations = ":- module(crm).\n:- end_module(crm).";
        var setup = $"""
            :- body(crm).
            :- dynamic(d/1).
            :- dynamic(r/1).
            :- end_body(crm).
            {Lines(source, 7, 10)}
            {Lines(source, 12, 13)}
            """;
        var line = 15;
        foreach (var answer in answers.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = answer.Split(": ", 2);
            var name = fields[0];
            var expected = fields[1];
            var predicate = Lines(source, line, line);
            line++;
            Require(predicate.StartsWith(name + "(R) :-", StringComparison.Ordinal), $"Missing Trealla definition for {name}");
            var id = "trealla/clause_retract_module/" + name;
            if (name is "t_clause_ref" or "t_missing")
            {
                yield return new(
                    2,
                    id,
                    "",
                    name == "t_clause_ref" ? "Requires clause/3 references" : "Missing module fails in Trealla and raises in ISO"
                );
                continue;
            }

            // Trealla numbers the shared variable in its printed rule. Compare the
            // actual variable identities without relying on a particular printer.
            var check = name == "t_retract_rule" ? $"R = A-_, var(A), R == {expected}" : $"R == {expected}";
            yield return new MixedSource(
                declarations,
                setup,
                $"""
                {predicate}
                :- initialization(check).
                check :- {name}(R), (({check}) -> write(passed) ; writeq(R)).
                """,
                "user",
                "user",
                "setup",
                0
            ).ToModuleExample(id);
        }
    }

    private static string Lines(string source, int first, int last) => string.Join("\n", source.Split('\n')[(first - 1)..last]);

    private static LogtalkTestDeclaration SwiTest(string source, int first, int last)
    {
        var text = string.Join("\n", Lines(source, first, last).Split('\n').Select(line => line.Split('%')[0]));
        return ReadTests(text, "plunit", 1).Single();
    }

    private static IReadOnlyList<LogtalkTestDeclaration> ReadTests(string source, string suite, int count)
    {
        var tests = LogtalkTestAdapter.ReadDeclarations(source, suite, includeUnprefixed: true);
        Require(
            tests.Count == count && tests.All(t => !t.Disabled && t.Options == null && t.Body != null),
            $"Unexpected inventory for {suite}: {tests.Count}"
        );
        return tests;
    }

    private static string Assertion(LogtalkTestDeclaration test, string? difference = null)
    {
        var goal = test.Body!;
        var expected = test.Outcome.Trim();
        if (expected.StartsWith('[') && expected.EndsWith(']'))
            expected = expected[1..^1].Trim();
        if (expected.StartsWith("all(", StringComparison.Ordinal))
        {
            var pair = expected[4..^1].Split("==");
            goal = $"findall({pair[0]}, ({goal}), Answers)";
            expected = $"Answers == {pair[1]}";
        }
        var check = expected switch
        {
            "" or "true" => "Result == success",
            "false" or "fail" => "Result == failure",
            _ when expected.StartsWith("true(", StringComparison.Ordinal) => $"Result == success, ({expected[5..^1]})",
            _ when expected.StartsWith("error(", StringComparison.Ordinal) => ErrorOutcome(expected[6..^1]),
            _ when expected.StartsWith("throws(", StringComparison.Ordinal) => $"subsumes_term(threw({expected[7..^1]}), Result)",
            _ when expected.Contains("==", StringComparison.Ordinal) => $"Result == success, ({expected})",
            _ => throw new InvalidDataException(expected),
        };
        var alternate = difference == null ? "" : $"({difference}) -> write(different) ;";
        return $"""
                :- initialization(check).
                check :-
                    catch((({goal}) -> Result = success ; Result = failure), Ball, Result = threw(Ball)),
                    (({check}) -> write(passed) ; {alternate} writeq(Result)).
                """ + "\n";
    }
}
