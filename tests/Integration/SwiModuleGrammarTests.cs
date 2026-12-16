namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    // Only dp_direct//1 bypasses the bridge. The private rule and the braced
    // helper deliberately have different answers in the two modules.
    private static readonly ModuleFixture ModuleGrammars = new(
        "[dp_word//1,dp_first//1,dp_peek//1,dp_throw//1,dp_direct//1,dp_omitted//1]",
        "[dp_word//1,dp_first//1,dp_peek//1,dp_throw//1]",
        """
        dp_word(X) --> dp_hidden(X).
        dp_hidden(a) --> [t].
        dp_hidden(b) --> [t].
        dp_hidden(a) --> [t].
        dp_helper(source).
        dp_direct(X) --> [d], {dp_helper(X)}.
        dp_omitted(other) --> [t].
        dp_first(X) --> dp_word(X), !.
        dp_peek(X), [T] --> [T], {dp_helper(X)}.
        dp_throw(first) --> [t].
        dp_throw(_) --> [T], {throw(bad(T))}.
        """,
        """
        dp_hidden(local) --> [t].
        dp_helper(client).
        dp_pair(pair(A,B)) --> dp_word(A), dp_hidden(B).
        dp_static(X) --> dp_source:dp_hidden(X).
        """,
        "phrase(dp_first(a),[t])",
        "[dp_direct//1]"
    );

    // A colon inside a grammar body is a literal nonterminal in StrictIso.
    // Qualification of phrase/2,3 itself is ordinary module syntax in both modes.
    private const string LiteralColon = "[literal_colon]";

    public static readonly TheoryData<string, string, string, string?> ModuleGrammarCases = new()
    {
        { "direct", "phrase(dp_direct(X),[d])", "[source]", null },
        { "reexport", "phrase(dp_word(X),[t])", "[a,b,a]", null },
        { "delayed", "G = dp_word(X), phrase(G,[t])", "[a,b,a]", null },
        { "remainder", "phrase(dp_word(T),[t,s],R), X = result(T,R)", "[result(a,[s]),result(b,[s]),result(a,[s])]", null },
        { "mismatch", "phrase(dp_word(X),[other])", "[]", null },
        { "omitted", "current_predicate(dp_omitted/3), X = leaked", "[]", null },
        { "client_rule", "phrase(dp_pair(X),[t,t])", "[pair(a,local),pair(b,local),pair(a,local)]", null },
        { "client_goal", "phrase((dp_direct(A),{dp_helper(B)}),[d]), X = pair(A,B)", "[pair(source,client)]", null },
        { "provider_cut", "(phrase(dp_first(X),[t]) ; X = outer)", "[a,outer]", null },
        { "client_cut", "phrase((dp_word(X),!),[t])", "[a]", null },
        { "pushback", "phrase((dp_peek(A),[B]),[t]), X = pair(A,B)", "[pair(source,t)]", null },
        { "recover", "catch(phrase(dp_throw(X),[t]),bad(T),phrase(dp_hidden(X),[T]))", "[first,local]", null },
        { "bridge", "dp_bridge:phrase(dp_word(X),[t])", "[a,b,a]", null },
        { "facade", "dp_facade:phrase(dp_word(X),[t,s],[s])", "[a,b,a]", null },
        { "private", "dp_source:phrase(dp_hidden(X),[t])", "[a,b,a]", null },
        { "qualified_omitted", "dp_source:phrase(dp_omitted(X),[t])", "[other]", null },
        { "qualified_delayed", "G = dp_hidden(X), dp_source:phrase(G,[t])", "[a,b,a]", null },
        { "restore", "dp_source:phrase(dp_hidden(b),[t]), phrase(dp_hidden(X),[t])", "[local]", null },
        { "body", "phrase(dp_source:dp_hidden(X),[t])", "[a,b,a]", LiteralColon },
        { "static", "phrase(dp_static(X),[t])", "[a,b,a]", LiteralColon },
        { "body_facade", "phrase(dp_facade:dp_word(X),[t])", "[a,b,a]", LiteralColon },
        { "body_delayed", "G = dp_hidden(X), phrase(dp_source:G,[t])", "[a,b,a]", LiteralColon },
        { "body_cut", "phrase(dp_source:(dp_hidden(X),!),[t])", "[a]", LiteralColon },
        { "body_scope", "phrase((dp_source:dp_hidden(b),dp_hidden(X)),[t,t])", "[local]", LiteralColon },
    };

    internal static (string Interfaces, string Provider, string Caller) ModuleGrammarSources(string goal, bool literalColon)
    {
        if (literalColon)
            goal = $"catch(({goal}),error(Formal,_),(Formal == existence_error(procedure,dp_client:(':')/4), X = literal_colon))";
        return ModuleGrammars.Sources(goal, mixed: true);
    }

    [Theory]
    [MemberData(nameof(ModuleGrammarCases))]
    public void DotPrologModuleGrammarAnswers(string name, string goal, string expected, string? strictExpected) =>
        LogtalkConformanceTests.CheckSwiModuleGrammarAnswers(
            name,
            goal,
            expected,
            strictExpected,
            TestContext.Current.CancellationToken
        );

    [Theory]
    [MemberData(nameof(ModuleGrammarCases))]
    public Task SwiModuleGrammarAnswers(string name, string goal, string expected, string? _) =>
        ModuleGrammars.VerifyAsync(name, goal, expected);
}
