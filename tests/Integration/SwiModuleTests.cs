namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    // One provider, a selective re-export, a full re-export and a consumer.
    // Only the module declarations and loading syntax differ between engines.
    private const string Provider = """
        :- dynamic(dp_item/1).
        dp_item(a).
        dp_item(b).
        dp_item(a).
        dp_omitted(other).
        dp_private(secret).
        dp_read(X) :- dp_private(X).
        """;

    private const string Exports = "[dp_item/1,dp_read/1,dp_omitted/1]";
    private const string Selected = "[dp_item/1,dp_read/1]";

    public static readonly TheoryData<string, string, string> ModuleCases = new()
    {
        { "chain", "dp_item(X)", "[a,b,a]" },
        { "late_call", "G = dp_item(X), call(G)", "[a,b,a]" },
        { "qualified", "dp_facade:dp_item(X)", "[a,b,a]" },
        { "private_hidden", "current_predicate(dp_facade:dp_private/1), X = leaked", "[]" },
        { "private_dependency", "dp_read(X)", "[secret]" },
        { "local_isolation", "dp_private(X)", "[local]" },
        { "qualified_private", "dp_source:dp_private(X)", "[secret]" },
        { "omitted", "current_predicate(dp_omitted/1), X = leaked", "[]" },
        { "selective", "current_predicate(dp_bridge:dp_omitted/1), X = leaked", "[]" },
        { "visible", "current_predicate(dp_item/1), X = visible", "[visible]" },
        { "module", "current_module(dp_facade), X = present", "[present]" },
        { "exported", "predicate_property(dp_source:dp_item(_), exported), X = public_name", "[public_name]" },
        { "private", "predicate_property(dp_source:dp_private(_), exported), X = leaked", "[]" },
        { "direct_import", "predicate_property(dp_bridge:dp_item(_), imported_from(X))", "[dp_source]" },
        { "dynamic", "predicate_property(dp_item(_), dynamic), X = mutable", "[mutable]" },
        { "inspect", "clause(dp_source:dp_item(X), true)", "[a,b,a]" },
        { "prepend", "asserta(dp_source:dp_item(first)), dp_item(X)", "[first,a,b,a]" },
        { "append", "dp_source:assertz(dp_item(last)), dp_item(X)", "[a,b,a,last]" },
        { "retract", "retract(dp_source:dp_item(X))", "[a,b,a]" },
        { "after_cut", "once(retract(dp_source:dp_item(a))), dp_item(X)", "[b,a]" },
        { "snapshot", "dp_item(X), (X == b -> assertz(dp_source:dp_item(later)) ; true)", "[a,b,a]" },
        {
            "abolish",
            "abolish(dp_source:dp_item/1), (current_predicate(dp_source:dp_item/1) -> X = present ; X = gone)",
            "[gone]"
        },
        { "assert_context", "assertz((dp_source:dp_copy(Y) :- dp_private(Y))), dp_source:dp_copy(X)", "[local]" },
        { "whole_clause", "assertz(dp_source:(dp_copy(Y) :- dp_private(Y))), dp_source:dp_copy(X)", "[secret]" },
    };

    private static string Probe(string goal) =>
        $"""
            dp_private(local).
            dp_probe :- findall(X, ({goal}), Answers), writeq(Answers).
            """;

    [Theory]
    [MemberData(nameof(ModuleCases))]
    public void StrictModuleAnswers(string name, string goal, string expected)
    {
        var source =
            $"""
                :- module(dp_source).
                :- export({Exports}).
                :- end_module(dp_source).
                :- module(dp_bridge).
                :- reexport(dp_source, {Selected}).
                :- end_module(dp_bridge).
                :- module(dp_facade).
                :- reexport(dp_bridge).
                :- end_module(dp_facade).
                :- module(dp_client).
                :- end_module(dp_client).
                :- body(dp_source).
                {Provider}
                :- end_body(dp_source).
                :- body(dp_bridge).
                :- end_body(dp_bridge).
                :- body(dp_facade).
                :- end_body(dp_facade).
                :- body(dp_client).
                :- import(dp_facade).
                {Probe(goal)}
                :- initialization(dp_probe).
                :- end_body(dp_client).
                """ + "\n";
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(expected, LogtalkConformanceTests.RunStrictExample(name, source, false, token));
        Assert.Equal(expected, LogtalkConformanceTests.RunStrictExample(name, source, true, token));
    }

    [Theory]
    [MemberData(nameof(ModuleCases))]
    public async Task SwiModuleAnswers(string name, string goal, string expected)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to verify module answers with SWI-Prolog."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        var directory = Directory.CreateTempSubdirectory("dotprolog-module-");
        try
        {
            void WriteModule(string module, string exports, string body) =>
                File.WriteAllText(Path.Combine(directory.FullName, module + ".pl"), $":- module({module}, {exports}).\n{body}\n");

            WriteModule("dp_source", Exports, Provider);
            WriteModule("dp_bridge", "[]", $":- reexport(dp_source, {Selected}).");
            WriteModule("dp_facade", "[]", ":- reexport(dp_bridge).");
            WriteModule("dp_client", "[dp_probe/0]", ":- use_module(dp_facade).\n" + Probe(goal));
            var (exit, log) = await ChildProcess.RunAsync(
                swipl!,
                ["-f", "none", "-q", "-s", "dp_client.pl", "-g", "dp_client:dp_probe,flush_output", "-t", "halt"],
                directory.FullName
            );
            Assert.True(exit == 0, $"{name}: {log}");
            Assert.Equal(expected, log.Trim());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
