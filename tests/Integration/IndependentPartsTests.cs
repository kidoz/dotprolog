using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class LogtalkConformanceTests
{
    private const string TreallaCommit = "f42247432cc3217d7d302688efd2d087aac9cc1c";
    private const string SwiCommit = "04a900ba3785a706092703f3572ebee53b064cae";
    private const string LogtalkRoot = $"https://raw.githubusercontent.com/LogtalkDotOrg/logtalk3/{Commit}/tests/logtalk/";
    private const string SwiRoot = $"https://raw.githubusercontent.com/SWI-Prolog/swipl-devel/{SwiCommit}/tests/";

    private sealed record Example(int Part, string Id, string Source, string? Exclusion = null, bool? AcceptRule = null);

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
            "logtalk/phrase_3_11" or "logtalk/phrase_3_13" => "Result = threw(error(existence_error(procedure,foo/2),_))",
            "logtalk/phrase_3_15" => "Result = threw(error(existence_error(procedure,{}/2),_))",
            _ => null,
        };

    // Name the actual variables in first-occurrence order. Identity then checks
    // the whole expansion without binding its variables to fit the expectation.
    private static string ExpandedCulprit(string variables, string goal) =>
        $"Result = threw(error(type_error(callable,Expansion),_)), term_variables(Expansion,{variables}), Expansion == {goal}";

    [Theory]
    [InlineData("consulted")]
    [InlineData("direct-il")]
    public void IndependentExamplesCheckOutcomesAndAllAnswers(string path)
    {
        const string fixture = """
            test(sequence, all(X == [one,two])) :- (X=one ; X=two).
            test(missing, all(X == [one])) :- (X=one ; X=two).
            test(wrong_ball, error(instantiation_error)) :- throw(error(other,ctx)).
            test(unexpected, fail) :- throw(unexpected).
            """;
        var tests = ReadTests(fixture, "fixture", 4);
        void Run(LogtalkTestDeclaration test) =>
            CheckExample(new Example(3, test.Id, Assertion(test)), path, TestContext.Current.CancellationToken);

        Run(tests[0]);
        foreach (var test in tests.Skip(1))
            Assert.Throws<InvalidOperationException>(() => Run(test));
    }

    [Theory]
    [InlineData("consulted")]
    [InlineData("direct-il")]
    public void IndependentGrammarDifferencesCheckVariableSharing(string path)
    {
        // These malformed expansions unify with the expected goals. They bind
        // a fresh variable, split a shared tail, or change which token is shared.
        const string fixture = """
            test(phrase_3_06, error(type_error(callable,1))) :- throw(error(type_error(callable,(1,X=[])),ctx)).
            test(phrase_3_07, error(type_error(callable,1))) :- throw(error(type_error(callable,([]=[_|T],1,U=_)),ctx)).
            test(phrase_3_08, error(type_error(callable,1))) :- throw(error(type_error(callable,([A]=[B|T];1,[B]=T)),ctx)).
            """;
        foreach (var test in ReadTests(fixture, "fixture", 3))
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
        var results = new List<object>();
        var failures = new List<string>();
        foreach (var example in cases)
        {
            token.ThrowIfCancellationRequested();
            string[] paths =
                example.Exclusion != null ? ["excluded"]
                : example.AcceptRule != null ? ["preparation"]
                : ["consulted", "direct-il"];
            foreach (var path in paths)
            {
                string? failure = null;
                if (example.Exclusion == null)
                {
                    try
                    {
                        CheckExample(example, path, token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        failure = ex.Message;
                        failures.Add($"{example.Id} ({path}): {failure}");
                    }
                }
                results.Add(
                    new
                    {
                        example.Part,
                        example.Id,
                        path,
                        status = failure != null ? "failed"
                        : example.Exclusion != null ? "excluded"
                        : ExpectedDifference(example.Id) != null ? "different"
                        : "passed",
                        difference = ExpectedDifference(example.Id),
                        example.Exclusion,
                        failure,
                    }
                );
            }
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
                    },
                    JsonSerializerOptions.Web
                ),
                token
            );
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static void CheckExample(Example example, string path, CancellationToken token)
    {
        if (example.AcceptRule is { } accept)
        {
            using var engine = new PrologEngine(PrologLanguageMode.StrictIso, ExampleFlags);
            var loaded = engine.ConsultText(example.Source, example.Id);
            var invalidRule = loaded.Diagnostics.FirstOrDefault(d => d.Id == CompilerDiagnosticIds.InvalidGrammarRule);
            Require(loaded.Success || invalidRule != null, string.Join("; ", loaded.Diagnostics));
            var difference = ExpectedDifference(example.Id);
            Require(
                (loaded.Success == accept) == (difference == null),
                $"Unexpected grammar preparation result. {string.Join("; ", loaded.Diagnostics)}"
            );
            if (difference != null && !loaded.Success)
                Require(invalidRule!.Message.Contains("predefined procedure", StringComparison.Ordinal), invalidRule.Message);
            return;
        }

        var output = RunStrictExample(example.Id, example.Source, path == "direct-il", token);
        Require(output == (ExpectedDifference(example.Id) == null ? "passed" : "different"), $"Unexpected output '{output}'.");
    }

    private static PrologFlagOverrides ExampleFlags => new() { DoubleQuotes = DoubleQuotesMode.Codes };

    internal static string RunStrictExample(string id, string source, bool directIl, CancellationToken token)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso, ExampleFlags)
        {
            Input = TextReader.Null,
            Output = output,
        };
        engine.Machine.CancellationToken = token;
        RunResult result;
        if (directIl)
        {
            var model = CompiledProgramBuilder.Compile(
                [(id, source)],
                [],
                PrologLanguageMode.StrictIso,
                ExampleFlags,
                out var diagnostics,
                indexFirstArgument: true
            );
            Require(model != null, string.Join("; ", diagnostics));
            result = WithDirectIl(model!, install => engine.RunInitializers(install(engine)));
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
                    new(
                        2,
                        id,
                        $"""
                        :- module(module).
                        :- export([p/1,q/1,r/1,s/2,t/2]).
                        :- end_module(module).
                        :- body(module).
                        {Lines(module, 43, 53)}
                        :- end_body(module).
                        :- import(module,p/1).
                        {Assertion(test)}
                        """ + "\n"
                    )
                );
            else if (test.Id == "use_module_2_06")
                cases.Add(
                    new(
                        2,
                        id,
                        $"""
                        :- module(user).
                        :- metapredicate(bar(:)).
                        :- end_module(user).
                        {plain.Split(":- meta_predicate(bar(0)).")[1]}
                        :- module(client).
                        :- end_module(client).
                        :- body(client).
                        :- import(user,bar/1).
                        {Lines(use, 61, 61)}
                        {Assertion(test)}
                        :- end_body(client).
                        """ + "\n"
                    )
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
                cases.Add(new(3, id, Assertion(test with { Body = test.Body[prefix.Length..^1] }, ExpectedDifference(id))));
            }
        }

        // SWI's plunit module becomes an explicit caller. ISO uses * for ordinary arguments.
        foreach (var (start, end) in new[] { (107, 109), (110, 111), (112, 114), (118, 119), (122, 123), (124, 125) })
        {
            var test = SwiTest(meta, start, end);
            var id = $"swi/meta_predicate/{test.Id}/{start}";
            cases.Add(
                new(
                    2,
                    id,
                    $"""
                    :- module(provider).
                    :- metapredicate(m(:,*)).
                    :- metapredicate(m(:,*,*)).
                    :- metapredicate(m2(*,:,*)).
                    :- end_module(provider).
                    :- module(client).
                    :- end_module(client).
                    :- body(provider).
                    {Lines(meta, 53, 56)}
                    :- end_body(provider).
                    :- body(client).
                    :- import(provider).
                    this(client).
                    {Lines(meta, 67, 67)}
                    {Assertion(test, ExpectedDifference(id))}
                    :- end_body(client).
                    """ + "\n"
                )
            );
        }
        cases.Add(
            new(
                2,
                "swi/module/qcontrol",
                $"""
                :- module(test_module).
                :- end_module(test_module).
                :- body(test_module).
                {Lines(control, 61, 62)}
                {Assertion(SwiTest(control, 84, 85))}
                :- end_body(test_module).
                """ + "\n"
            )
        );

        void Grammar(int first, int last, string rules = "")
        {
            var test = SwiTest(grammar, first, last);
            cases.Add(new(3, $"swi/dcg/{test.Id}/{first}", rules + "\n" + Assertion(test)));
        }
        foreach (var line in new[] { 84, 86, 88, 90, 92, 101, 103, 109 })
            Grammar(line, line + 1);
        Grammar(94, 98);
        Grammar(161, 162, Lines(grammar, 158, 159));
        Grammar(163, 165, Lines(grammar, 158, 159));
        Grammar(170, 171, Lines(grammar, 167, 168));
        Grammar(172, 174, Lines(grammar, 167, 168));
        Grammar(178, 179, Lines(grammar, 176, 176));
        Grammar(180, 182, Lines(grammar, 176, 176));
        Grammar(198, 199, Lines(grammar, 196, 197));
        // The generator only uses a finite ascending range and lists of a known length.
        // Neither helper is predefined in StrictIso.
        Grammar(
            241,
            252,
            """
            between(L,H,L) :- L =< H.
            between(L,H,N) :- L < H, Next is L+1, between(Next,H,N).
            length([],0).
            length([_|T],N) :- N > 0, M is N-1, length(T,M).

            """ + Lines(grammar, 226, 238)
        );
        Grammar(278, 281, Lines(grammar, 257, 276));
        const string database =
            $"https://raw.githubusercontent.com/trealla-prolog/trealla-prolog/{TreallaCommit}/tests/sundry/clause_retract_module";
        var clauses = await Fetch(database + ".pl", "33c131d3a125a24598df70f5725173875b91d9adc4339d00936792a389ad8082");
        var answers = await Fetch(database + ".expected", "d1606a08d3dbb4a26615fc411d4ac5e92794166d01d906dd91288347d5775e66");
        cases.AddRange(TreallaDatabaseExamples(clauses, answers));
        return cases;
    }

    private static IEnumerable<Example> TreallaDatabaseExamples(string source, string answers)
    {
        // Each case starts in a fresh engine. Declare the module and its empty dynamic
        // predicates up front instead of creating the module implicitly on first assertion.
        var setup = $"""
            :- module(crm).
            :- end_module(crm).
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
            yield return new(
                2,
                id,
                $"""
                {setup}
                {predicate}
                :- initialization(check).
                check :- {name}(R), (({check}) -> write(passed) ; writeq(R)).
                """ + "\n"
            );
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
            _ when expected.StartsWith("error(", StringComparison.Ordinal) => $"Result = threw(error({expected[6..^1]},_))",
            _ when expected.StartsWith("throws(", StringComparison.Ordinal) => $"Result = threw({expected[7..^1]})",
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
