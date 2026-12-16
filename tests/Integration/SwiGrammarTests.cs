namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    // Each goal binds X to a ground observation. Keep the whole sequence, including
    // duplicates and the empty list, independent of either engine's variable printer.
    public static readonly TheoryData<string, string, string, string> GrammarCases = new()
    {
        // Backtracking, exhaustion and generation.
        { "duplicates", "dp_rule(a) --> [t]. dp_rule(b) --> [t]. dp_rule(a) --> [t].", "phrase(dp_rule(X),[t])", "[a,b,a]" },
        {
            "prefixes",
            "dp_rule(empty) --> []. dp_rule(one) --> [a]. dp_rule(two) --> [a,b].",
            "phrase(dp_rule(Tag),[a,b],Rest), X = result(Tag,Rest)",
            "[result(empty,[a,b]),result(one,[b]),result(two,[])]"
        },
        {
            "retry_tail",
            "dp_rule(short) --> [a]. dp_rule(long) --> [a,b].",
            "phrase(dp_rule(X),[a,b],Rest), Rest = []",
            "[long]"
        },
        { "generate", "dp_rule(word) --> ([red];[blue]), [bird].", "phrase(dp_rule(word),X)", "[[red,bird],[blue,bird]]" },
        { "shared_token", "dp_rule(T) --> [T,T].", "phrase(dp_rule(X),[a,b])", "[]" },
        {
            "recursive",
            "dp_rule([]) --> []. dp_rule([T|Ts]) --> [T], dp_rule(Ts).",
            "phrase(dp_rule(X),[a,b],_)",
            "[[],[a],[a,b]]"
        },
        // Cuts in a rule must leave the caller's own alternatives alone.
        { "cut_clauses", "dp_rule(first) --> [a], !. dp_rule(second) --> [a].", "phrase(dp_rule(X),[a])", "[first]" },
        { "braced_cut", "dp_rule(X) --> ([X];[X]), {!}. dp_rule(other) --> [a].", "phrase(dp_rule(X),[a])", "[a]" },
        { "cut_fail", "dp_rule(first) --> [a], !, {fail}. dp_rule(second) --> [a].", "phrase(dp_rule(X),[a])", "[]" },
        { "before_cut", "dp_rule(first) --> [b], !. dp_rule(second) --> [a].", "phrase(dp_rule(X),[a])", "[second]" },
        {
            "cut_scope",
            "dp_rule(inner) --> !. dp_rule(unreachable) --> [].",
            "(phrase(dp_rule(X),[]) ; X = outer)",
            "[inner,outer]"
        },
        {
            "nested_cut",
            "dp_rule(X) --> pick(X). dp_rule(outer) --> []. pick(first) --> !. pick(second) --> [].",
            "phrase(dp_rule(X),[])",
            "[first,outer]"
        },
        // Semicontexts expose consumption and pushback through the remainder.
        { "lookahead", "dp_rule(T), [T] --> [T].", "phrase(dp_rule(T),[a,b],R), X = result(T,R)", "[result(a,[a,b])]" },
        { "push_pair", "dp_rule(pair), [a,b] --> [t].", "phrase(dp_rule(pair),[t,c],X)", "[[a,b,c]]" },
        { "insert", "dp_rule(insert), [new] --> [].", "phrase(dp_rule(insert),[tail],X)", "[[new,tail]]" },
        {
            "reread",
            "dp_rule(X) --> peek, [X]. peek, [replacement] --> [original].",
            "phrase(dp_rule(X),[original])",
            "[replacement]"
        },
        {
            "push_redo",
            "dp_rule(push), [x] --> [a]. dp_rule(push), [y] --> [a].",
            "phrase(dp_rule(push),[a,b],X)",
            "[[x,b],[y,b]]"
        },
        { "push_mismatch", "dp_rule(push), [x] --> [a]. dp_rule(plain) --> [a].", "phrase(dp_rule(X),[a],[])", "[plain]" },
        // Catch outside phrase so throws must unwind the grammar invocation.
        {
            "throw_token",
            "dp_rule(_) --> [T], {throw(bad(T))}.",
            "catch(phrase(dp_rule(X),[a]),bad(T),X = rejected(T))",
            "[rejected(a)]"
        },
        {
            "throw_redo",
            "dp_rule(first) --> []. dp_rule(_) --> {throw(later)}. dp_rule(last) --> [].",
            "catch(phrase(dp_rule(X),[]),later,X = recovered)",
            "[first,recovered]"
        },
        {
            "throw_after_cut",
            "dp_rule(_) --> !, {throw(committed)}. dp_rule(last) --> [].",
            "catch(phrase(dp_rule(X),[]),committed,X = caught)",
            "[caught]"
        },
        {
            "throw_unwind",
            "dp_rule(bound) --> [a], {throw(undo)}.",
            "catch(phrase(dp_rule(X),[a]),undo,(var(X),X = free))",
            "[free]"
        },
        {
            "throw_unreached",
            "dp_rule(_) --> [b], {throw(wrong)}. dp_rule(ok) --> [a].",
            "catch(phrase(dp_rule(X),[a]),wrong,X = caught)",
            "[ok]"
        },
        {
            "throw_recover",
            "dp_rule(primary) --> {throw(retry)}. dp_rule(recover(X)) --> [X].",
            "catch(phrase(dp_rule(primary),[a]),retry,phrase(dp_rule(recover(X)),[a]))",
            "[a]"
        },
    };

    internal static string GrammarProbe(string goal) => $"check :- findall(X, ({goal}), Answers), writeq(Answers).";

    [Theory]
    [MemberData(nameof(GrammarCases))]
    public void DotPrologGrammarAnswers(string name, string rules, string goal, string expected) =>
        LogtalkConformanceTests.CheckSwiGrammarAnswers(name, rules, goal, expected, TestContext.Current.CancellationToken);

    [Theory]
    [MemberData(nameof(GrammarCases))]
    public async Task SwiGrammarAnswers(string name, string rules, string goal, string expected)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to verify grammar answers with SWI-Prolog."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        var directory = Directory.CreateTempSubdirectory("dotprolog-grammar-");
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, "grammar.pl"),
                $"{rules}\n{GrammarProbe(goal)}\n",
                TestContext.Current.CancellationToken
            );
            var (exit, log) = await ChildProcess.RunAsync(
                swipl!,
                ["-f", "none", "-q", "-s", "grammar.pl", "-g", "check,flush_output", "-t", "halt"],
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
