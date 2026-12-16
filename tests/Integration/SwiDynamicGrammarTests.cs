namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    // Keep a static reader on the provider side of the mixed call. The dynamic
    // procedure it calls can disappear and acquire a new definition at run time.
    private const string DynamicClient = """
        dp_private(client) --> [s].
        dp_snapshot(Update, seen(Active,Fresh)) :-
            findall(Y, (phrase(dp_read(Y),[t]), (Y == b -> call(Update) ; true)), Active),
            findall(Z, phrase(dp_item(Z),[t]), Fresh).
        """;

    private static readonly ModuleFixture DynamicGrammars = new(
        "[dp_item//1,dp_read//1]",
        "[dp_item//1,dp_read//1]",
        """
        :- dynamic(dp_item//1).
        dp_item(a) --> [t].
        dp_item(b) --> [t].
        dp_item(a) --> [t].
        dp_read(X) --> dp_item(X).
        dp_private(source) --> [s].
        """,
        DynamicClient
            + "\n"
            + """
            dp_front(Rule) :- asserta(dp_source:Rule).
            dp_back(Rule) :- assertz(dp_source:Rule).
            """,
        "phrase(dp_read(b),[t])"
    );

    // SWI asserts a raw -->/2 term literally. Translate only on the SWI side
    // so the DotProlog tests still exercise runtime grammar expansion.
    private static readonly ModuleFixture SwiDynamicGrammars = DynamicGrammars with
    {
        Client =
            DynamicClient
            + "\n"
            + """
                dp_front(Rule) :- dcg_translate_rule(Rule, Clause), asserta(dp_source:Clause).
                dp_back(Rule) :- dcg_translate_rule(Rule, Clause), assertz(dp_source:Clause).
                """,
    };

    public static readonly TheoryData<string, string, string> DynamicGrammarCases = new()
    {
        // Assertions must expand into the provider's existing procedure.
        { "prepend", "dp_front((dp_item(first) --> [t])), phrase(dp_item(X),[t])", "[first,a,b,a]" },
        { "append", "dp_back((dp_item(last) --> [t])), phrase(dp_read(X),[t])", "[a,b,a,last]" },
        { "private", "dp_back((dp_item(Y) --> dp_private(Y))), phrase(dp_item(X),[s])", "[source]" },
        { "shared", "dp_back((dp_item(Y) --> [Y,Y])), phrase(dp_item(X),[x,x]), \\+ phrase(dp_item(_),[x,y])", "[x]" },
        { "pushback", "dp_front((dp_item(Y), [Y,mark] --> [Y])), phrase(dp_item(k),[k,z],X)", "[[k,mark,z]]" },
        { "cut", "dp_front((dp_item(first) --> [t], !)), (phrase(dp_item(X),[t]) ; X = outer)", "[first,outer]" },
        // Inspection and removal use the expanded indicator.
        { "inspect", "dp_back((dp_item(last) --> [t])), clause(dp_source:dp_item(X,_,_),_)", "[a,b,a,last]" },
        { "retract", "retract((dp_source:dp_item(X,_,_) :- _))", "[a,b,a]" },
        { "remove_one", "once(retract((dp_source:dp_item(a,_,_) :- _))), phrase(dp_read(X),[t])", "[b,a]" },
        { "remove_all", "retractall(dp_source:dp_item(a,_,_)), phrase(dp_item(X),[t])", "[b]" },
        {
            "empty",
            "retractall(dp_source:dp_item(_,_,_)), predicate_property(dp_item(_,_,_),dynamic), findall(Y,phrase(dp_read(Y),[t]),X)",
            "[[]]"
        },
        {
            "remove_added",
            "dp_front((dp_item(first) --> [t])), once(retract((dp_source:dp_item(first,_,_) :- _))), phrase(dp_item(X),[t])",
            "[a,b,a]"
        },
        // Abolition removes the definition. Recreate it before a fresh call.
        {
            "abolish",
            "abolish(dp_source:dp_item/3), (current_predicate(dp_source:dp_item/3) -> X = present ; X = gone)",
            "[gone]"
        },
        { "recreate", "abolish(dp_source:dp_item/3), dp_back((dp_item(new) --> [t])), phrase(dp_item(X),[t])", "[new]" },
        { "reader", "abolish(dp_source:dp_item/3), dp_front((dp_item(new) --> [t])), phrase(dp_read(X),[t])", "[new]" },
        { "facade", "abolish(dp_source:dp_item/3), dp_back((dp_item(new) --> [t])), dp_facade:phrase(dp_item(X),[t])", "[new]" },
        {
            "reorder",
            "abolish(dp_source:dp_item/3), dp_back((dp_item(last) --> [t])), dp_front((dp_item(first) --> [t])), phrase(dp_item(X),[t])",
            "[first,last]"
        },
        {
            "retract_replacement",
            "abolish(dp_source:dp_item/3), dp_back((dp_item(new) --> [t])), retract((dp_source:dp_item(X,_,_) :- _))",
            "[new]"
        },
        // Update after the second answer. The active call still has a duplicate
        // left, while the subsequent import must see the new clause sequence.
        { "active_append", "dp_snapshot(dp_back((dp_item(last) --> [t])),X)", "[seen([a,b,a],[a,b,a,last])]" },
        { "active_prepend", "dp_snapshot(dp_front((dp_item(first) --> [t])),X)", "[seen([a,b,a],[first,a,b,a])]" },
        { "active_retract", "dp_snapshot(retract((dp_source:dp_item(b,_,_) :- _)),X)", "[seen([a,b,a],[a,a])]" },
        { "active_remove_all", "dp_snapshot(retractall(dp_source:dp_item(a,_,_)),X)", "[seen([a,b,a],[b])]" },
        { "active_clear", "dp_snapshot(retractall(dp_source:dp_item(_,_,_)),X)", "[seen([a,b,a],[])]" },
        {
            "active_replace",
            "dp_snapshot((abolish(dp_source:dp_item/3),dp_back((dp_item(new) --> [t]))),X)",
            "[seen([a,b,a],[new])]"
        },
    };

    internal static (string Interfaces, string Provider, string Caller) DynamicGrammarSources(string goal) =>
        DynamicGrammars.Sources(goal, mixed: true);

    [Theory]
    [MemberData(nameof(DynamicGrammarCases))]
    public void DotPrologDynamicGrammarAnswers(string name, string goal, string expected) =>
        LogtalkConformanceTests.CheckDynamicGrammarAnswers(
            "swi-dynamic-grammar/" + name,
            goal,
            expected,
            TestContext.Current.CancellationToken
        );

    [Theory]
    [MemberData(nameof(DynamicGrammarCases))]
    public Task SwiDynamicGrammarAnswers(string name, string goal, string expected) =>
        SwiDynamicGrammars.VerifyAsync(name, goal, expected);

    // The implicit-update restriction belongs to DotProlog's ISO module model.
    public static readonly TheoryData<string, string, string> ImplicitGrammarCases = new()
    {
        { "asserta", RejectedUpdate("asserta((dp_item(first) --> [t]))"), "[a,b,a]" },
        { "assertz", RejectedUpdate("assertz((dp_item(last) --> [t]))"), "[a,b,a]" },
        { "retract", RejectedUpdate("retract((dp_item(_,_,_) :- _))"), "[a,b,a]" },
        { "retractall", RejectedUpdate("retractall(dp_item(_,_,_))"), "[a,b,a]" },
        { "abolish", RejectedUpdate("abolish(dp_item/3)"), "[a,b,a]" },
    };

    private static string RejectedUpdate(string update) =>
        $"catch(({update},fail),error(Formal,_),Formal == permission_error(modify,implicit,dp_item/3)), phrase(dp_item(X),[t])";

    [Theory]
    [MemberData(nameof(ImplicitGrammarCases))]
    public void ImplicitGrammarUpdates(string name, string goal, string expected) =>
        LogtalkConformanceTests.CheckDynamicGrammarAnswers(
            "implicit-grammar/" + name,
            goal,
            expected,
            TestContext.Current.CancellationToken
        );
}
