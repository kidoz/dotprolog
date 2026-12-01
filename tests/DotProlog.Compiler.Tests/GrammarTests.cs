using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Definite clause grammars: the translation of <c>--&gt;/2</c> into ordinary clauses, and
/// <c>phrase/2,3</c>.
/// </summary>
public sealed class GrammarTests
{
    [Theory]
    [InlineData("phrase(({B=[a]}, B), [a])", true)]
    [InlineData("phrase(({fail}, _), [])", false)]
    [InlineData("phrase(([] -> [] ; _), [])", true)]
    [InlineData("phrase(({B=[a]}, (B ; [b])), [a])", true)]
    [InlineData("phrase(({B=[a]}, (B | [b])), [a])", true)]
    [InlineData("phrase(({B=[a]}, \\+ B), [])", true)]
    public void RuntimeGrammarVariablesAreCalledAtTheirExecutionPoint(string goal, bool succeeds)
    {
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
        {
            using var engine = new PrologEngine(mode);
            Assert.Equal(succeeds, engine.Query(goal).Prove());
        }
    }

    private const string Grammar = """
        % The digit rules compare character codes, so this unit reads double-quoted text as codes.
        :- set_prolog_flag(double_quotes, codes).

        greeting --> [hello], name.
        name --> [world].
        name --> [prolog].

        digits([D|T]) --> digit(D), digits(T).
        digits([D])   --> digit(D).
        digit(D)      --> [D], { D >= 0'0, D =< 0'9 }.

        number(N) --> digits(Ds), { number_codes(N, Ds) }.

        nothing --> [].
        two --> [a, b].
        either --> [a] ; [b].
        barred --> [a] | [b].
        optional(X) --> ( [X] -> [] ; { X = none } ).
        not_x --> \+ [x], [_].
        greedy([H|T]) --> [H], !, greedy(T).
        greedy([]) --> [].

        """;

    private static string Run(string goal) => PrologTestHost.Run($"{Grammar}:- initialization(({goal})).\n");

    [Fact]
    public void GrammarAlternativeOperatorUsesThePartThreePriority() =>
        Assert.Equal("yes", Run("( current_op(1105, xfy, '|') -> write(yes) ; write(no) )"));

    [Theory]
    [InlineData("phrase(greeting, [hello, world])")]
    [InlineData("phrase(greeting, [hello, prolog])")]
    [InlineData("phrase(nothing, [])")]
    [InlineData("phrase(two, [a, b])")]
    [InlineData("phrase(either, [a])")]
    [InlineData("phrase(either, [b])")]
    [InlineData("phrase(barred, [a])")]
    [InlineData("phrase(barred, [b])")]
    [InlineData("phrase(not_x, [y])")]
    public void Accepts(string goal) => Assert.Equal("yes", Run($"( {goal} -> write(yes) ; write(no) )"));

    [Theory]
    [InlineData("phrase(greeting, [hello, there])")]
    [InlineData("phrase(greeting, [hello])")]
    [InlineData("phrase(greeting, [hello, world, extra])")]
    [InlineData("phrase(nothing, [a])")]
    [InlineData("phrase(two, [a])")]
    [InlineData("phrase(either, [c])")]
    [InlineData("phrase(not_x, [x])")]
    public void Rejects(string goal) => Assert.Equal("no", Run($"( {goal} -> write(yes) ; write(no) )"));

    [Fact]
    public void ANonTerminalEnumeratesItsAlternatives() =>
        Assert.Equal("[world,prolog]", Run("findall(N, phrase(name, [N]), L), write(L)"));

    [Fact]
    public void ABracedGoalRunsWithoutConsuming() => Assert.Equal("427", Run("phrase(number(N), \"427\"), write(N)"));

    [Fact]
    public void TerminalsAreMatchedAgainstCodeLists() =>
        Assert.Equal("[52,50,55]-[]", Run("phrase(digits(D), \"427\", R), write(D-R)"));

    [Fact]
    public void PhraseThreeReportsWhatIsLeft() =>
        Assert.Equal("[hello,world]-[extra]", Run("phrase(greeting, [hello, world, extra], R), write([hello,world]-R)"));

    [Fact]
    public void ARuleLeavesEveryRemainderOnBacktracking() =>
        Assert.Equal("[[],[50]]", Run("findall(S, phrase(digits(_), \"12\", S), L), write(L)"));

    [Fact]
    public void AnIfThenElseChoosesWithoutConsumingOnTheElseBranch() =>
        Assert.Equal("none", Run("phrase(optional(X), [], _), write(X)"));

    [Fact]
    public void AStaticGrammarSoftCutRetainsEveryConditionSolution()
    {
        Assert.Equal(
            "[a,b]-[else]",
            PrologTestHost.Run(
                """
                soft(X) --> ({member(X, [a, b])} *-> [] ; {X = else}).
                fallback(X) --> ({fail} *-> {X = then} ; {X = else}).
                :- initialization((
                    findall(X, phrase(soft(X), []), Xs),
                    findall(Y, phrase(fallback(Y), []), Ys),
                    write(Xs-Ys)
                )).
                """
            )
        );
    }

    [Fact]
    public void ACutInARuleCommitsToIt() => Assert.Equal("[1,2,3]", Run("phrase(greedy(G), [1, 2, 3]), write(G)"));

    [Fact]
    public void APushbackListPutsTerminalsBackOntoTheInput()
    {
        // a, [b] --> [x] consumes an x and leaves a b in its place, which is what a pushback list is
        // for: rewriting the input the rules that follow will see.
        Assert.Equal(
            "[b,y]",
            PrologTestHost.Run(
                """
                a, [b] --> [x].
                :- initialization((phrase(a, [x, y], R), write(R))).
                """
            )
        );
    }

    [Fact]
    public void ASemicontextCanLookAheadWithoutConsuming()
    {
        Assert.Equal(
            "a-[a,b]",
            PrologTestHost.Run(
                """
                look_ahead(X), [X] --> [X].
                :- initialization((phrase(look_ahead(X), [a, b], R), write(X-R))).
                """
            )
        );
    }

    [Fact]
    public void AnEmptyBodyCanConstrainTheRemainderWithASemicontext()
    {
        Assert.Equal(
            "[word,tail]",
            PrologTestHost.Run(
                """
                next_word, [word] --> [].
                :- initialization((phrase(next_word, [tail], R), write(R))).
                """
            )
        );
    }

    [Fact]
    public void ANonListSemicontextIsReported()
    {
        (var result, _, var diagnostics) = PrologTestHost.Execute("invalid, not_a_list --> [].\n");

        Assert.NotEqual(RunResult.Success, result);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }

    [Fact]
    public void AnImproperSemicontextIsReported()
    {
        (var result, _, var diagnostics) = PrologTestHost.Execute("invalid, [a|tail] --> [].\n");

        Assert.NotEqual(RunResult.Success, result);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }

    [Fact]
    public void AVariableBodyGoesThroughPhrase() =>
        Assert.Equal("yes", Run("X = [a], ( phrase(X, [a]) -> write(yes) ; write(no) )"));

    [Fact]
    public void PhraseWalksControlConstructsInABodyBuiltAtRunTime() =>
        Assert.Equal("yes", Run("Body = ([hello], name), ( phrase(Body, [hello, world]) -> write(yes) ; write(no) )"));

    [Fact]
    public void PhraseWalksBarredAlternativesInABodyBuiltAtRunTime() =>
        Assert.Equal("[[a],[b]]", Run("Body = ([a] | [b]), findall(Input, phrase(Body, Input), Inputs), write(Inputs)"));

    [Fact]
    public void RunTimeTerminalExpansionDoesNotDependOnAUserAppendPredicate() =>
        Assert.Equal(
            "yes",
            PrologTestHost.Run(
                """
                append(_, _, broken).
                :- initialization(( phrase([a], [a]) -> write(yes) ; write(no) )).
                """
            )
        );

    [Theory]
    [InlineData("!", "grammar")]
    [InlineData("{ ! }", "embedded")]
    public void ARunTimeGrammarCutCommitsWithinTheExpandedBody(string cut, string expected) =>
        Assert.Equal(
            $"[{expected}]",
            Run(
                $"Body = (([a], {cut}, {{X = {expected}}}) ; ([a], {{X = fallback}})), "
                    + "findall(X, phrase(Body, [a]), Xs), write(Xs)"
            )
        );

    [Fact]
    public void PhraseTreatsARunTimeIfThenElseAsOneConstruct() =>
        // A disjunction reading would offer the else branch as a second solution.
        Assert.Equal("[then]", Run("findall(Y, phrase(({member(_, [1])} -> {Y = then} ; {Y = else}), [], []), L), write(L)"));

    [Fact]
    public void PhraseTakesTheElseBranchWhenTheConditionFails() =>
        Assert.Equal("else", Run("phrase(({fail} -> {Y = then} ; {Y = else}), [], []), write(Y)"));

    [Fact]
    public void PhraseSupportsARunTimeSoftCut() =>
        Assert.Equal(
            "[then(1),then(2)]-[else]",
            Run(
                "findall(Y, phrase(({member(N, [1, 2])} *-> {Y = then(N)} ; {Y = else}), [], []), L), "
                    + "findall(Z, phrase(({fail} *-> {Z = then} ; {Z = else}), [], []), M), write(L-M)"
            )
        );

    [Fact]
    public void AnAssertedGrammarRuleIsTranslatedToo() =>
        Assert.Equal("yes", PrologTestHost.RunGoal("assertz((late --> [z])), ( phrase(late, [z]) -> write(yes) ; write(no) )"));

    [Fact]
    public void PhraseOnAnUnboundBodyIsReported() =>
        Assert.Equal("instantiation_error", PrologTestHost.RunGoal("catch(phrase(_, []), error(E, _), write(E))"));

    [Theory]
    [InlineData("phrase(1, [])", "type_error(callable,1)")]
    [InlineData("phrase(1, [], _)", "type_error(callable,1)")]
    public void PhraseRejectsANonCallableBody(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal($"catch({goal}, error(E, _), write(E))"));

    [Theory]
    [InlineData("phrase([a|_], [a])", "instantiation_error")]
    [InlineData("phrase([a|tail], [a])", "type_error(list,[a|tail])")]
    [InlineData("phrase([], not_a_list)", "type_error(list,not_a_list)")]
    public void PhraseReportsGrammarBodyAndPhraseTwoListErrors(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal($"catch({goal}, error(E, _), write(E))"));

    [Fact]
    public void PhraseThreeIsSteadfastInItsRemainder() =>
        Assert.Equal(
            "no",
            PrologTestHost.Run(
                """
                remainder_probe(_, Rest) :- ( Rest = wrong, ! ; Rest = [] ).
                :- initialization((
                    ( phrase(call(remainder_probe), [], []) -> write(yes) ; write(no) )
                )).
                """
            )
        );

    [Fact]
    public void GeneratedVariablesCannotCollideWithTheGrammarsOwn()
    {
        // The translator's variables are named so that no lexer can produce them. A clause's
        // variables are keyed by name, so a rule whose own variables are called S0 and S would
        // otherwise have them merged with the two the translation adds.
        Assert.Equal(
            "a-seen(a)-[]",
            PrologTestHost.Run(
                """
                keep(S0, S) --> [S0], { S = seen(S0) }.
                :- initialization((phrase(keep(A, B), [a], R), write(A-B-R))).
                """
            )
        );
    }

    [Fact]
    public void StrictPhraseAndStaticRulesTreatQualificationAsAnOrdinaryNonTerminal()
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        var loaded = engine.ConsultText("a --> m:b.\n", "strict-qualified-nonterminal.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.True(
            engine
                .Query(
                    "catch(phrase(a, [x]), error(existence_error(procedure, _), _), true), "
                        + "catch(phrase(m:b, [x]), error(existence_error(procedure, _), _), true)"
                )
                .Prove()
        );
    }

    [Fact]
    public void ModernPhraseAndStaticRulesRetainQualifiedNonTerminals()
    {
        const string source = """
            :- module(m).
            :- export(b//0).
            :- end_module(m).
            :- body(m).
            b --> [x].
            :- end_body(m).

            a --> m:b.
            :- initialization((phrase(a, [x]), phrase(m:b, [x]), write(ok))).
            """;
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };
        var loaded = engine.ConsultText(source + "\n", "modern-qualified-nonterminal.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Fact]
    public void ARuleHeadThatIsNotANonTerminalIsReported()
    {
        (var result, _, var diagnostics) = PrologTestHost.Execute("1 --> [a].\n");

        Assert.NotEqual(RunResult.Success, result);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }

    [Fact]
    public void ANumberInARuleBodyIsReported()
    {
        (_, _, var diagnostics) = PrologTestHost.Execute("a --> 1.\n");

        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }

    [Theory]
    [InlineData("[] --> [].")]
    [InlineData("! --> [].")]
    [InlineData("(a, b) --> [].")]
    [InlineData("call(G) --> [].")]
    public void AGrammarControlConstructCannotBeDefinedAsARuleHead(string source)
    {
        (var result, _, var diagnostics) = PrologTestHost.Execute(source);

        Assert.NotEqual(RunResult.Success, result);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }

    [Fact]
    public void AGrammarRuleCannotExpandToAPredefinedProcedure()
    {
        (var result, _, var diagnostics) = PrologTestHost.Execute("phrase(Body) --> [Body].");

        Assert.NotEqual(RunResult.Success, result);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidGrammarRule);
    }
}
