using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

public sealed class NativePredicateShadowingTests
{
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ExtensionOutputRequiresAnAvailableProcedure(PrologLanguageMode mode)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        engine.ConsultOrThrow("direct :- writeln(direct).\nmeta :- G = writeln(meta), call(G).\n", "output.pl");
        if (mode == PrologLanguageMode.StrictIso)
        {
            Assert.True(engine.Query("catch((direct, fail), error(existence_error(procedure, writeln/1), _), true)").Prove());
            Assert.True(engine.Query("catch((meta, fail), error(existence_error(procedure, writeln/1), _), true)").Prove());
            Assert.Empty(output.ToString());
        }
        else
        {
            Assert.True(engine.Query("direct, meta").Prove());
            Assert.Equal("direct\nmeta\n", output.ToString().ReplaceLineEndings("\n"));
        }
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "extension_output");
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void NativeExtensionsAcceptUserDefinitionsAcrossConsultations(PrologLanguageMode mode)
    {
        // A distinct exception proves dispatch even for native procedures that can also succeed.
        const string inventory = """
            between/3 succ/2 plus/3 rational/1 assert/1 nb_setval/2
            nb_getval/2 b_setval/2 b_getval/2 nb_current/2 print/1 print/2
            writeln/1 tab/1 current_stream/1 is_list/1 consult/1 ensure_loaded/1
            msort/2 sort/4 string/1 string_length/2 string_chars/2 string_codes/2
            string_to_atom/2 string_lower/2 string_upper/2 number_string/2 split_string/4 text_to_string/2
            setarg/3 nb_setarg/3 term_size/2 atom_number/2 atom_string/2 atomic_list_concat/2
            atomic_list_concat/3 upcase_atom/2 downcase_atom/2 char_type/2 code_type/2
            """;
        var calls = inventory
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(indicator =>
            {
                var parts = indicator.Split('/');
                var arity = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                return $"{parts[0]}({string.Join(",", Enumerable.Repeat("data", arity))})";
            })
            .ToArray();
        using var engine = new PrologEngine(mode);
        var callers = calls.Select((goal, i) => $"direct({i}) :- {goal}. meta({i}) :- G = {goal}, call(G).");
        var definitions = calls.Select((goal, i) => $"{goal} :- throw(replaced({i})).");
        engine.ConsultOrThrow(string.Join("\n", callers) + "\n", "calls.pl");
        engine.ConsultOrThrow(string.Join("\n", definitions) + "\n", "definitions.pl");
        for (var i = 0; i < calls.Length; i++)
        {
            var check = $"catch((direct({i}),fail),replaced({i}),true), catch((meta({i}),fail),replaced({i}),true)";
            Assert.True(engine.Query(check).Prove(), calls[i]);
        }
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "extension_definitions");
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void UserSoftCutLeavesDisjunctionAlternativesIntact(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            '*->'(1, first).
            '*->'(1, second).
            direct(X) :- (fail ; '*->'(1, X) ; X = other).
            meta(X) :- G = ('*->'(1, X) ; X = other), call(G).
            """ + "\n",
            "choice.pl"
        );
        Assert.True(engine.Query("findall(X,direct(X),[first,second,other])").Prove());
        Assert.True(engine.Query("findall(X,meta(X),[first,second,other])").Prove());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "user_soft_cut");
    }

    [Fact]
    public void LocalSoftCutReceivesDataInQualifiedAndConstructedGoals()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            :- module(local, [choice/1]).
            '*->'(1, selected).
            choice(X) :- (true, '*->'(1, X) ; X = other).
            """ + "\n",
            "local.pl"
        );
        Assert.True(engine.Query("findall(X,local:choice(X),[selected,other])").Prove());
        Assert.True(engine.Query("local:'*->'(1,selected)").Prove());
        Assert.True(engine.Query("G = ('*->'(1,X) ; X=other), findall(X,local:G,[selected,other])").Prove());
        Assert.True(engine.Query("findall(X,(true *-> X=ok ; X=other),[ok])").Prove());

        // Validate both occurrences before the first fail can hide the invalid control.
        Assert.True(
            engine
                .Query("G = (fail,'*->'(1,selected)), catch(call((local:G,user:G)),error(type_error(callable,_),_),true)")
                .Prove()
        );
    }

    [Fact]
    public void UserSoftCutKeepsLiveArgumentsInsideMetaCalledControls()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow("'*->'(T, ok) :- setarg(1,T,new).\n", "replacement.pl");
        Assert.True(engine.Query("T=box(old), G=(true,'*->'(T,ok)), call(G), T==box(new)").Prove());
    }

    [Fact]
    public void ConsultedSoftCutReplacesEarlierCallsAndCachedControls()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            bare(X) :- (true *-> X = original).
            choice(X) :- (true *-> X = original ; X = other).
            meta(X) :- G = (true *-> X = original ; X = other), call(G).
            """ + "\n",
            "calls.pl"
        );
        Assert.True(engine.Query("bare(original), findall(X,choice(X),[original]), findall(X,meta(X),[original])").Prove());
        engine.ConsultOrThrow("'*->'(true, X = original) :- X = replacement.\n", "replacement.pl");
        Assert.True(engine.Query("bare(replacement), findall(X,choice(X),[replacement,other])").Prove());
        Assert.True(engine.Query("findall(X,meta(X),[replacement,other])").Prove());
    }

    private const string Definitions =
        """
            msort(Value, user_sort) :- true.
            between(0, 0, zero).
            between(1, 1, one).
            writeln(Value) :- write(user_write(Value)), nl.
            """ + "\n";

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void SameUnitDefinitionsReplaceNativeCallsAndMetaCalls(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };

        var loaded = engine.ConsultText(
            Definitions
                + """

                direct :-
                    msort([b, a], user_sort),
                    between(1, 1, one),
                    writeln(direct).
                meta :-
                    call(msort([], user_sort)),
                    Goal = between(0, 0, zero),
                    call(Goal),
                    call(writeln(meta)).
                :- initialization((direct, meta)).
                """
                + "\n"
                + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("user_write(direct)\nuser_write(meta)\n", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void EarlierUnitDefinitionsReplaceNativeCallsAndMetaCalls(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };

        var definitions = engine.ConsultText(Definitions + "\n", "definitions.pl");
        var calls = engine.ConsultText(
            """
            direct :-
                msort([b, a], user_sort),
                between(1, 1, one),
                writeln(direct).
            meta :-
                call(msort([], user_sort)),
                Goal = between(0, 0, zero),
                call(Goal),
                call(writeln(meta)).
            :- initialization((direct, meta)).
            """ + "\n",
            "calls.pl"
        );

        Assert.True(definitions.Success, string.Join("; ", definitions.Diagnostics));
        Assert.True(calls.Success, string.Join("; ", calls.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("user_write(direct)\nuser_write(meta)\n", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunGoal("msort([], user_sort), call(between(0, 0, zero))", out _));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void LaterUnitDefinitionReplacesPreviouslyCompiledNativeCalls(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);

        var calls = engine.ConsultText(
            """
            direct(Sort, Value) :- msort([], Sort), between(1, 1, Value).
            meta(Sort, Value) :- call(msort([], Sort)), call(between(0, 0, Value)).
            """ + "\n",
            "calls.pl"
        );
        var definitions = engine.ConsultText(Definitions + "\n", "definitions.pl");

        Assert.True(calls.Success, string.Join("; ", calls.Diagnostics));
        Assert.True(definitions.Success, string.Join("; ", definitions.Diagnostics));
        Assert.True(engine.Query("direct(user_sort, one), meta(user_sort, zero)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void UserSoftCutIsAnOrdinaryPredicateForDirectAndMetaCalls(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };

        var loaded = engine.ConsultText(
            """
            '*->'(Left, Right) :- write(user_soft_cut).
            direct :- '*->'(1, 2).
            meta :- call('*->'(3, 4)).
            :- initialization((direct, meta)).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("user_soft_cutuser_soft_cut", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void NativeReplacementRemainsAStaticProcedure(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText("msort(a, b).\n");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch(assertz(msort(a, b)), " + "error(permission_error(modify, static_procedure, msort/2), _), true)",
                out _
            )
        );
    }

    [Fact]
    public void StrictModeTreatsAnUnreplacedNativeExtensionNameAsUndefined()
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);

        var loaded = engine.ConsultText("direct :- msort([b, a], []).\n");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal("catch(direct, error(existence_error(procedure, msort/2), _), true)", out var diagnostics)
        );
        Assert.Empty(diagnostics);

        Assert.True(engine.ConsultText("invoke(Goal) :- call(Goal).\n").Success);
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch(invoke(msort([b, a], [])), error(existence_error(procedure, msort/2), _), true)",
                out diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }
}
