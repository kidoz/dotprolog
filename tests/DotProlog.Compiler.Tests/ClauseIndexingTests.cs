using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// First-argument clause indexing must never change which solutions appear or their order — it may
/// only skip clauses head unification would reject. These tests pin hits, misses, variable
/// fallback, ordering across mixed keys, and dynamic-predicate behaviour under the logical update
/// view.
/// </summary>
public sealed class ClauseIndexingTests
{
    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void RejectedPredicateLeavesLaterIndexedAndSingleClausesIndependent(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var arguments = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        var parsed = TermReader.ReadProgram(
            $$"""
            bad(X, Y) :- too_many({{arguments}}).
            pick(a, box(pair(Y, X)), X) :- Y = yes, !.
            pick(a, _, fallback).
            swap(X, Y, pair(Y, X)).

            """
        );
        Assert.True(parsed.Success);
        var result = new ProgramLoader(engine.Program, engine.Machine).Load(parsed.Clauses, "predicates.pl");
        Assert.Equal(CompilerDiagnosticIds.ArityTooLarge, Assert.Single(result.Diagnostics).Id);

        Assert.True(engine.Query("findall(V, pick(a, box(pair(yes, value)), V), [value])").Prove());
        Assert.True(engine.Query("findall(V, pick(a, box(pair(no, value)), V), [fallback])").Prove());
        Assert.True(engine.Query("swap(left, right, pair(right, left))").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void RejectedIndexedClauseLeavesOnlySuccessfulEntriesInSourceOrder(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var arguments = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        var parsed = TermReader.ReadProgram(
            $$"""
            pick(a, first).
            pick(b, rejected) :- too_many({{arguments}}).
            pick(_, fallback).
            pick(b, last).

            """
        );
        Assert.True(parsed.Success);
        var result = new ProgramLoader(engine.Program, engine.Machine).Load(parsed.Clauses, "indexed.pl");
        Assert.Equal(CompilerDiagnosticIds.ArityTooLarge, Assert.Single(result.Diagnostics).Id);

        Assert.True(engine.Query("findall(V, pick(a, V), [first, fallback])").Prove());
        Assert.True(engine.Query("findall(V, pick(b, V), [fallback, last])").Prove());
        Assert.True(engine.Query("findall(V, pick(_, V), [first, fallback, last])").Prove());
    }

    [Fact]
    public void LargeBucketsMergeWildcardAndRepeatedKeysInSourceOrder()
    {
        var source =
            "p(_, first).\n"
            + string.Join('\n', Enumerable.Range(0, 80).Select(i => $"p({i}, {i})."))
            + "\np(79, duplicate). p(_, last).\n";
        Assert.Equal("[first,79,duplicate,last]", Run(source, "findall(V,p(79,V),Vs),write(Vs)"));
        Assert.Equal("[first,last]", Run(source, "findall(V,p(missing,V),Vs),write(Vs)"));
        Assert.Equal("83", Run(source, "findall(V,p(_,V),Vs),length(Vs,N),write(N)"));
    }

    [Fact]
    public void BoundFirstArgumentSelectsTheMatchingClause()
    {
        Assert.Equal("g", Run("colour(red, r). colour(green, g). colour(blue, b).", "colour(green, X), write(X)"));
    }

    [Fact]
    public void UnboundFirstArgumentEnumeratesEveryClauseInOrder()
    {
        Assert.Equal(
            "[r,g,b]",
            Run("colour(red, r). colour(green, g). colour(blue, b).", "findall(X, colour(_, X), Xs), write(Xs)")
        );
    }

    [Fact]
    public void UnmatchedKeyFailsWithoutSolutions()
    {
        Assert.Equal("[]", Run("colour(red, r). colour(green, g).", "findall(X, colour(yellow, X), Xs), write(Xs)"));
    }

    [Fact]
    public void VariableHeadedClausesMatchEveryKey()
    {
        const string source = "p(a, 1). p(_, 2). p(b, 3).";
        Assert.Equal("[1,2]", Run(source, "findall(V, p(a, V), Vs), write(Vs)"));
        Assert.Equal("[2,3]", Run(source, "findall(V, p(b, V), Vs), write(Vs)"));
        Assert.Equal("[2]", Run(source, "findall(V, p(c, V), Vs), write(Vs)"));
        Assert.Equal("[1,2,3]", Run(source, "findall(V, p(_, V), Vs), write(Vs)"));
    }

    [Fact]
    public void ClausesSharingAKeyKeepTheirOrder()
    {
        Assert.Equal("[1,2]", Run("m(a, 1). m(b, 9). m(a, 2).", "findall(V, m(a, V), Vs), write(Vs)"));
    }

    [Fact]
    public void IntegerAndFloatKeysStayDistinct()
    {
        const string source = "q(1, int). q(1.0, float).";
        Assert.Equal("[int]", Run(source, "findall(X, q(1, X), Xs), write(Xs)"));
        Assert.Equal("[float]", Run(source, "findall(X, q(1.0, X), Xs), write(Xs)"));
    }

    [Fact]
    public void CompoundKeysDispatchOnTheirFunctor()
    {
        const string source = "s(f(_), ff). s(g(_), gg). s(f(x), fx).";
        Assert.Equal("[ff,fx]", Run(source, "findall(X, s(f(x), X), Xs), write(Xs)"));
        Assert.Equal("[gg]", Run(source, "findall(X, s(g(9), X), Xs), write(Xs)"));
        Assert.Equal("[]", Run(source, "findall(X, s(h(1), X), Xs), write(Xs)"));
    }

    [Fact]
    public void ListAndAtomKeysAreDistinguished()
    {
        const string source = "kind([], empty). kind([_|_], cons). kind(atom, plain).";
        Assert.Equal("[empty]", Run(source, "findall(X, kind([], X), Xs), write(Xs)"));
        Assert.Equal("[cons]", Run(source, "findall(X, kind([1,2], X), Xs), write(Xs)"));
        Assert.Equal("[plain]", Run(source, "findall(X, kind(atom, X), Xs), write(Xs)"));
    }

    [Theory]
    [InlineData(DoubleQuotesMode.Atom, "a")]
    [InlineData(DoubleQuotesMode.Chars, "[a]")]
    [InlineData(DoubleQuotesMode.Codes, "[97]")]
    [InlineData(DoubleQuotesMode.String, "\"a\"")]
    public void HostMultifileClausesUseTheCompiledKeyForQuotedText(DoubleQuotesMode mode, string key)
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern, new PrologFlagOverrides { DoubleQuotes = mode });
        var modules = new ModuleTable(engine.Program.Modules);
        var predicate = new PredicateIndicator("p", 1);
        modules.DeclareMultifile(ModuleTable.UserModule, predicate);

        // A host contribution bypasses the loader's first pass and reaches the compiler as reader syntax.
        var heads = TermReader.ReadProgram("p(other). p(\"a\").").Clauses;
        modules.AppendMultifileClauses(ModuleTable.UserModule, predicate, [(heads[0], null), (heads[1], null)]);
        var loader = new ProgramLoader(engine.Program, engine.Machine, modules);
        Assert.Empty(loader.Load(TermReader.ReadProgram("p(last).").Clauses).Diagnostics);

        // Treating the literal as a wildcard would leave an extra alternative for p(other).
        Assert.True(engine.Query("'$choice_points'(Before), p(other), '$choice_points'(After), Before == After").Prove());
        Assert.True(engine.Query($"p({key})").Prove());
    }

    [Fact]
    public void RemovingAFileRecompilesTheRemainingHostRuleUnderTheCurrentQuoteMode()
    {
        using var engine = new PrologEngine();
        var modules = new ModuleTable(engine.Program.Modules);
        var predicate = new PredicateIndicator("p", 2);
        modules.DeclareMultifile(ModuleTable.UserModule, predicate);
        var rule = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadProgram("p(\"a\", X) :- X = \"b\".").Clauses));
        modules.AppendMultifileClauses(ModuleTable.UserModule, predicate, [(rule.Arguments[0], rule.Arguments[1])]);
        var loader = new ProgramLoader(engine.Program, engine.Machine, modules);

        // The extra fact makes the first definition indexed. Only the raw host rule remains on reload.
        Assert.True(engine.Query("set_prolog_flag(double_quotes, atom)").Prove());
        Assert.Empty(loader.Load(TermReader.ReadProgram("p(other, file).").Clauses, "extra.pl").Diagnostics);
        Assert.True(engine.Query("findall(X-Y, p(X,Y), [a-b,other-file])").Prove());

        Assert.True(engine.Query("set_prolog_flag(double_quotes, codes)").Prove());
        Assert.Empty(loader.Load([], "extra.pl").Diagnostics);
        Assert.True(engine.Query("findall(X-Y, p(X,Y), [[97]-[98]])").Prove());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuotedKeysRetainTheirSourceModeAcrossDirectivesAndReloads(bool dynamicPredicate)
    {
        var source =
            (dynamicPredicate ? ":- dynamic(p/2).\n" : "")
            + """
                :- set_prolog_flag(double_quotes, atom).
                p("a", X) :- X = "atom_key".
                p(_, fallback).
                :- set_prolog_flag(double_quotes, codes).
                p("a", codes_key) :- "b" = [98].
                p(box("a"), nested).
                """;
        using var engine = new PrologEngine();
        for (var load = 0; load < 2; load++)
        {
            Assert.Empty(engine.ConsultText(source, "quoted.pl").Diagnostics);
            Assert.True(engine.Query("findall(V,p(a,V),[atom_key,fallback])").Prove());
            Assert.True(engine.Query("findall(V,p([97],V),[fallback,codes_key])").Prove());
            Assert.True(engine.Query("findall(V,p(box([97]),V),[fallback,nested])").Prove());
        }
    }

    [Fact]
    public void CutInsideAnIndexedClauseStillPrunesAlternatives()
    {
        const string source = "first(a, 1) :- !. first(a, 2). first(b, 3).";
        Assert.Equal("[1]", Run(source, "findall(V, first(a, V), Vs), write(Vs)"));
    }

    [Fact]
    public void AssertedClausesAreIndexedByFirstArgument()
    {
        Assert.Equal(
            "[2]",
            Run(":- dynamic(d/2).", "assertz(d(a, 1)), assertz(d(b, 2)), assertz(d(c, 3)), findall(V, d(b, V), Vs), write(Vs)")
        );
    }

    [Fact]
    public void AssertaPrependsAcrossIndexedDispatch()
    {
        Assert.Equal("[0,1]", Run(":- dynamic(d/2).", "assertz(d(a, 1)), asserta(d(a, 0)), findall(V, d(a, V), Vs), write(Vs)"));
    }

    [Fact]
    public void RetractRemovesAnIndexedClause()
    {
        Assert.Equal(
            "[3]",
            Run(":- dynamic(d/2).", "assertz(d(a, 1)), assertz(d(a, 3)), retract(d(a, 1)), findall(V, d(a, V), Vs), write(Vs)")
        );
    }

    [Fact]
    public void LogicalUpdateViewIsPreservedUnderIndexing()
    {
        // A goal must see exactly the clauses that existed when it started, so asserting more
        // matching clauses while enumerating terminates instead of chasing its own additions.
        Assert.Equal(
            "[1,2]",
            Run(":- dynamic(d/2).", "assertz(d(a, 1)), assertz(d(a, 2)), findall(V, (d(a, V), assertz(d(a, 9))), Vs), write(Vs)")
        );
    }

    [Fact]
    public void RuntimeConsultedPredicatesAreIndexed()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        Assert.Empty(engine.ConsultText("speed(car, fast). speed(snail, slow).", "facts.pl").Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunGoal("speed(snail, X), write(X)", out _));
        Assert.Equal("slow", output.ToString());
    }

    private static string Run(string source, string goal)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        Assert.Empty(engine.ConsultText(source, "indexing.pl").Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunGoal(goal, out _));
        return output.ToString();
    }
}
