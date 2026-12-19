using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

public sealed class DynamicCodeReclamationTests
{
    private const string Churn = """
        :- dynamic item/1.
        item(live).
        churn(0, _) :- !.
        churn(N, I) :- assertz(item(I)), retract(item(I)), M is N-1, J is I+1, churn(M, J).
        """;

    [Theory]
    [InlineData("throw(interrupted(42))")]
    [InlineData("halt(17)")]
    [InlineData("initialization(throw(interrupted(42)))")]
    [InlineData("initialization(halt(17))")]
    public void ReconsultRepeatedInterruptionReusesCodeAndRemovesAbandonedClauses(string stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        using var engine = new PrologEngine();
        const string file = "churn.pl";
        const string declaration = ":- dynamic(item/1). ";
        const string repaired = declaration + "item(0).";
        engine.ConsultOrThrow(repaired, file);
        var check = engine.CompileGoal("findall(X,item(X),[0]), \\+ current_predicate(temporary/1)", out var diagnostics);
        Assert.Empty(diagnostics);
        var interrupted = declaration + $"item(1). temporary(3). :- {stop}. item(2).";
        void Cycle()
        {
            if (stop.Contains("throw", StringComparison.Ordinal))
            {
                var error = Assert.Throws<PrologException>(() =>
                {
                    engine.ConsultOrThrow(interrupted, file);
                    engine.RunPendingGoals();
                });
                Assert.True(error.HasBall);
                Assert.Contains("interrupted(42)", error.Message, StringComparison.Ordinal);
            }
            else
            {
                engine.ConsultOrThrow(interrupted, file);
                Assert.Equal(RunResult.Halted, engine.RunPendingGoals());
                Assert.Equal(17, engine.Machine.ExitCode);
            }
            engine.ConsultOrThrow(repaired, file);
            Assert.Equal(RunResult.Success, engine.RunPendingGoals());
            Assert.Equal(RunResult.Success, engine.Machine.Run(check));
        }

        for (var i = 0; i < 4; i++)
            Cycle();
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 64; i++)
            Cycle();
        Assert.Equal(code, engine.Program.CodeLength);
        Assert.Equal(constants, engine.Program.ConstantCount);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultDetachedClauseTermsDoNotFillTheCallersHeap(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode) { Limits = new MachineLimits { MaxHeapCells = 256 } };
        engine.ConsultOrThrow(":- module(data). :- end_module(data).\n", "interface.pl");
        const string text = """
            :- body(data).
            :- dynamic(item/1).
            item(pair(X,X)).
            same(A,A).
            :- end_body(data).

            """;
        const string file = "rules.pl";
        for (var i = 0; i < 64; i++)
        {
            engine.ConsultOrThrow(text, file);
            Assert.False(engine.ConsultText(text + "'unterminated", file).Success);
        }
        Assert.True(engine.Query("data:item(pair(a,a)), \\+ data:item(pair(a,b)), data:same(b,b)").Prove());
    }

    [Fact]
    public void ReconsultChangingDirectiveErrorsDoNotRetainPrivateCode()
    {
        using var engine = new PrologEngine();
        const string file = "throws.pl";
        engine.ConsultOrThrow("ready.", file);
        var old = engine.CompileGoal("ready", out var diagnostics);
        Assert.Empty(diagnostics);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 32; i++)
        {
            var error = Assert.Throws<PrologException>(() => engine.ConsultText($":- (fail ; throw(stopped({i}))).", file));
            Assert.Contains($"stopped({i})", error.Message, StringComparison.Ordinal);
            Assert.Equal(RunResult.Success, engine.Machine.Run(old));
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
        }
    }

    [Fact]
    public void ReconsultKeepsPublishedInitializationAndChangesConstantsAndCalls()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string file = "published.pl";
        engine.ConsultOrThrow("first(a). other(b).", "facts.pl");
        engine.ConsultOrThrow("", file);
        const string text = "p(X) :- (fail ; first(X)). :- initialization((fail ; write(1))).";
        var saved = Assert.Single(engine.ConsultText(text, file).InitializationAddresses);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        engine.ConsultOrThrow(text, file);
        Assert.Equal(code, engine.Program.CodeLength);
        Assert.Equal(constants, engine.Program.ConstantCount);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.True(engine.Query("findall(X,p(X),[a])").Prove());
        engine.ConsultOrThrow("p(X) :- (fail ; other(X)). :- initialization((fail ; write(2))).", file);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.True(engine.Query("findall(X,p(X),[b])").Prove());
        Assert.Equal(RunResult.Success, engine.Machine.Run(saved));
        Assert.Equal("1121", output.ToString());
    }

    [Fact]
    public void ReconsultAlternatingDefinitionsReusePinnedCodeAndKeepOldEntryPoints()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string file = "versions.pl";
        engine.ConsultOrThrow("a(1). b(2). c(3).", "facts.pl");
        engine.ConsultOrThrow("", file);
        string[] versions =
        [
            "p(1). p(2). p(2). q(X) :- (fail ; a(X)). :- initialization(write(a)).",
            "p(2). p(3). p(3). q(X) :- (fail ; b(X)). :- initialization(write(b)).",
            "p(3). p(1). p(1). q(X) :- (fail ; c(X)). :- initialization(write(c)).",
        ];
        string[] checks = ["p(2), q(1)", "p(3), q(2)", "p(1), q(3)"];
        var goals = checks.Select(goal => engine.CompileGoal(goal, out _)).ToArray();
        var saved = new int[versions.Length];
        for (var i = 0; i < versions.Length; i++)
            saved[i] = Assert.Single(engine.ConsultText(versions[i], file).InitializationAddresses);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 36; i++)
        {
            var version = i % versions.Length;
            engine.ConsultOrThrow(versions[version], file);
            Assert.Equal(RunResult.Success, engine.Machine.Run(goals[version]));
        }
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(string.Concat(Enumerable.Repeat("abc", 13)), output.ToString());
        Assert.Equal(code, engine.Program.CodeLength);
        Assert.Equal(constants, engine.Program.ConstantCount);
        foreach (var address in saved.Reverse())
            Assert.Equal(RunResult.Success, engine.Machine.Run(address));
        Assert.EndsWith("cba", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ReconsultReusesPublishedCodeAcrossMoreThanAThousandVersions()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string file = "many-versions.pl";
        engine.ConsultOrThrow("item(0).", file);
        var host = new PrologHost(engine.Machine);
        var item = host.Bind("item", 1);
        int Load(int value)
        {
            var result = engine.ConsultText($"item({value}). item(0). :- initialization(write(v({value}))).", file);
            Assert.True(result.Success);
            return Assert.Single(result.InitializationAddresses);
        }

        var saved = Enumerable.Range(1, 1025).Select(Load).ToArray();
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        output.GetStringBuilder().Clear();
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        foreach (var value in new[] { 1, 1024, 512, 1025 })
        {
            Assert.Equal(saved[value - 1], Load(value));
            Assert.True(host.Prove(item, PrologInput.Integer(value)));
            Assert.False(host.Prove(item, PrologInput.Integer(value + 1)));
        }
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(RunResult.Success, engine.Machine.Run(saved[0]));
        Assert.Equal("v(1)v(1024)v(512)v(1025)v(1)", output.ToString());
        Assert.Equal(code, engine.Program.CodeLength);
        Assert.Equal(constants, engine.Program.ConstantCount);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultKeepsSavedIndexedEntryAndSuspendedReaderAcrossPageChanges(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "tables.pl";
        engine.ConsultOrThrow("item(0,0).\n", file);
        var program = engine.Program;
        var predicate = program.Symbols.InternFunctor("item", 2);
        var host = new PrologHost(engine.Machine);
        void Load(int version) =>
            engine.ConsultOrThrow($"item(1,{version}). item(2,skip). item(_,any). item(1,{version}).\n", file);

        Load(0);
        Load(1);
        var saved = program.EntryPointOf(predicate);
        using var reader = new Machine(program);
        var other = new PrologHost(reader);
        using var answers = other.CallAll(other.Bind("item", 2), PrologInput.Integer(1), PrologInput.Output).GetEnumerator();
        Assert.True(answers.MoveNext());
        Assert.Equal("1", Assert.Single(answers.Current).ToString());

        for (var version = 2; version <= 140; version++)
            Load(version);

        Assert.True(answers.MoveNext());
        Assert.Equal("any", Assert.Single(answers.Current).ToString());
        Assert.True(answers.MoveNext());
        Assert.Equal("1", Assert.Single(answers.Current).ToString());
        Assert.False(answers.MoveNext());
        program.DefinePredicate(program.Symbols.InternFunctor("saved", 2), saved);
        Assert.Equal(["1", "any", "1"], Values("saved"));
        Assert.Equal(["140", "any", "140"], Values("item"));
        var code = program.CodeLength;
        Load(1);
        Assert.Equal(saved, program.EntryPointOf(predicate));
        Assert.Equal(code, program.CodeLength);

        IEnumerable<string> Values(string name) =>
            host.CallAll(host.Bind(name, 2), PrologInput.Integer(1), PrologInput.Output)
                .Select(row => Assert.Single(row).ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultLargeIndexKeepsSavedAddressesAndSuspendedRetriesWhenOnlyBodiesChange(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "large-index.pl";
        engine.ConsultOrThrow("item(0,0).\n", file);
        var program = engine.Program;
        var item = program.Symbols.InternFunctor("item", 2);
        void Load(int version, int offset)
        {
            var source = string.Join(
                ' ',
                Enumerable.Range(0, 64).Select(i => i == 1 ? $"item(_,{version})." : $"item({i % 32 + offset},{version + i}).")
            );
            engine.ConsultOrThrow(source + "\n", file);
        }

        Load(100, 0);
        var saved = program.EntryPointOf(item);
        using var reader = new Machine(program);
        var host = new PrologHost(reader);
        using var answers = host.CallAll(host.Bind("item", 2), PrologInput.Integer(0), PrologInput.Output).GetEnumerator();
        Assert.True(answers.MoveNext());
        Assert.Equal("100", Assert.Single(answers.Current).ToString());

        Load(200, 0);
        Assert.True(engine.Query("findall(X,item(0,X),[200,200,232])").Prove());
        // Cycle through enough different key sequences to evict the original.
        for (var i = 1; i <= 12; i++)
            Load(300 + i, i);
        Assert.True(answers.MoveNext());
        Assert.Equal("100", Assert.Single(answers.Current).ToString());
        Assert.True(answers.MoveNext());
        Assert.Equal("132", Assert.Single(answers.Current).ToString());
        Assert.False(answers.MoveNext());
        program.DefinePredicate(program.Symbols.InternFunctor("saved_item", 2), saved);
        Assert.True(engine.Query("findall(X,saved_item(0,X),[100,100,132]), findall(X,item(0,X),[312])").Prove());
        Load(100, 0);
        Assert.Equal(saved, program.EntryPointOf(item));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void FirstReloadReusesTheInitialIndexAndKeepsSuspendedAlternatives(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "original.pl";
        const string first = "pick(X) :- (X = a ; X = b). pick(X) :- X = c.\n";
        const string changed = "pick(X) :- (X = a ; X = b). pick(X) :- X = d.\n";
        engine.ConsultOrThrow(first, file);
        var program = engine.Program;
        var pick = program.Symbols.InternFunctor("pick", 1);
        var saved = program.EntryPointOf(pick);
        var code = program.CodeLength;
        var constants = program.ConstantCount;

        engine.ConsultOrThrow(first, file);
        Assert.Equal(saved, program.EntryPointOf(pick));
        Assert.Equal(code, program.CodeLength);
        Assert.Equal(constants, program.ConstantCount);

        using var reader = new Machine(program);
        var host = new PrologHost(reader);
        using var answers = host.CallAll(host.Bind("pick", 1), PrologInput.Output).GetEnumerator();
        Assert.True(answers.MoveNext());
        Assert.Equal("a", Assert.Single(answers.Current).ToString());

        engine.ConsultOrThrow(changed, file);
        Assert.NotEqual(saved, program.EntryPointOf(pick));
        Assert.True(engine.Query("findall(X,pick(X),[a,b,d])").Prove());
        foreach (var expected in new[] { "b", "c" })
        {
            Assert.True(answers.MoveNext());
            Assert.Equal(expected, Assert.Single(answers.Current).ToString());
        }
        Assert.False(answers.MoveNext());

        engine.ConsultOrThrow(first, file);
        Assert.Equal(saved, program.EntryPointOf(pick));
        Assert.True(engine.Query("findall(X,pick(X),[a,b,c])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void FirstReloadComparesResolvedCallsAndPreservesDuplicateAnswers(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "partial.pl";
        engine.ConsultOrThrow("left(a). right(b).\n", "facts.pl");
        engine.ConsultOrThrow("pick(X) :- left(X). pick(X) :- (fail ; X = c).\n", file);
        var program = engine.Program;
        var saved = program.EntryPointOf(program.Symbols.InternFunctor("pick", 1));
        const string replacement = "pick(X) :- right(X). pick(X) :- (fail ; X = c). pick(X) :- right(X).\n";
        engine.ConsultOrThrow(replacement, file);
        program.DefinePredicate(program.Symbols.InternFunctor("saved_pick", 1), saved);
        Assert.True(engine.Query("findall(X,pick(X),[b,c,b]), findall(X,saved_pick(X),[a,c])").Prove());
        var length = program.CodeLength;
        engine.ConsultOrThrow(replacement, file);
        Assert.Equal(length, program.CodeLength);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultReordersSharedClausesWithoutCopyingTheirBodies(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "shared.pl";
        engine.ConsultOrThrow("item(0).\n", file);
        const string branch = "item(X) :- (X = 1 ; X = 2). ";
        const string first = branch + "item(3). " + branch + "\n";
        const string second = "item(3). " + branch + "item(3).\n";
        var program = engine.Program;
        var item = program.Symbols.InternFunctor("item", 1);
        engine.ConsultOrThrow(first, file);
        var saved = program.EntryPointOf(item);
        using var reader = new Machine(program);
        reader.BeginCall();
        var result = reader.CreateVariable();
        Assert.Equal(RunResult.Success, reader.Call(item, [result]));
        Assert.Equal(Cell.Integer60(1), reader.Dereference(result));
        var code = program.CodeLength;
        var constants = program.ConstantCount;

        engine.ConsultOrThrow(second, file);
        // Only the EnterStatic instruction and its table identifier are new.
        Assert.Equal(code + 2, program.CodeLength);
        Assert.Equal(constants, program.ConstantCount);
        var host = new PrologHost(engine.Machine);
        var current = host.Bind("item", 1);
        IEnumerable<string> Values() => host.CallAll(current, PrologInput.Output).Select(row => Assert.Single(row).ToString());
        Assert.Equal(["3", "1", "2", "3"], Values());
        foreach (var value in new[] { 2, 3, 1, 2 })
        {
            Assert.Equal(RunResult.Success, reader.Redo());
            Assert.Equal(Cell.Integer60(value), reader.Dereference(result));
        }
        Assert.Equal(RunResult.Failure, reader.Redo());

        engine.ConsultOrThrow(first, file);
        Assert.Equal(saved, program.EntryPointOf(item));
        Assert.Equal(["1", "2", "3", "1", "2"], Values());
        Assert.Equal(code + 2, program.CodeLength);
        Assert.Equal(constants, program.ConstantCount);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultConstantFactsUseOnlyHeadChecksAndReturn(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "constant-facts.pl";
        engine.ConsultOrThrow("pair(0,zero).\n", file);
        var program = engine.Program;
        var start = program.CodeLength;
        engine.ConsultOrThrow("pair(1,one).\n", file);
        // Two three-word GetConstant instructions and one Proceed.
        Assert.Equal(start + 7, program.CodeLength);
        var saved = program.EntryPointOf(program.Symbols.InternFunctor("pair", 2));
        engine.ConsultOrThrow("pair(1,one). pair(2,two). pair(1,one).\n", file);
        Assert.Equal(start + 14 + 2, program.CodeLength);
        program.DefinePredicate(program.Symbols.InternFunctor("saved_pair", 2), saved);
        Assert.True(engine.Query("findall(X-Y, saved_pair(X,Y), [1-one])").Prove());
        Assert.True(engine.Query("findall(X-Y, pair(X,Y), [1-one,2-two,1-one])").Prove());
    }

    [Fact]
    public void ReconsultConstantFactsRestoreBindingsAndWakeBeforeReturningToCaller()
    {
        using var engine = new PrologEngine();
        const string file = "wake.pl";
        engine.ConsultOrThrow("pair(seed,ok).", file);
        engine.ConsultOrThrow(
            """
            pair(partial,miss). pair(rejected,ok). pair(first,ok). pair(last,ok).
            choose(X) :- freeze(X, check(X)), pair(X,ok), !.
            check(partial) :- throw(too_early).
            check(first).
            check(last).
            """,
            file
        );
        Assert.True(engine.Query("findall(X, choose(X), [first])").Prove());
        Assert.True(engine.Query("findall(X, pair(X,ok), [rejected,first,last])").Prove());
    }

    [Fact]
    public void ReconsultMixedHeadsPreserveCallerSlotsAndCutScope()
    {
        using var engine = new PrologEngine();
        const string file = "mixed-heads.pl";
        engine.ConsultOrThrow("ready.", file);
        engine.ConsultOrThrow(
            """
            :- set_prolog_flag(double_quotes, codes).
            ready. ready.
            pick(a,1). pick(b,2).
            same(X,X).
            wrapped(f(g(X)),X).
            codes("abc").
            first(X) :- ready, pick(X,N), same(N,1), !, wrapped(f(g(X)),X).
            """,
            file
        );
        Assert.True(engine.Query("findall(X, (first(X) ; X = fallback), [a,fallback])").Prove());
        Assert.True(engine.Query("codes([97,98,99]), \\+ same(1,2), \\+ wrapped(f(g(a)),b)").Prove());
    }

    [Fact]
    public void ReconsultChangingOneIndexedFactAddsOnlyOneBodyAndOneEntry()
    {
        using var engine = new PrologEngine();
        const string file = "facts.pl";
        engine.ConsultOrThrow("p(0).", file);
        var program = engine.Program;
        var start = program.CodeLength;
        engine.ConsultOrThrow("p(100).", file);
        var factSize = program.CodeLength - start;
        var prefix = string.Join(' ', Enumerable.Range(1, 63).Select(i => $"p({i})."));
        engine.ConsultOrThrow(prefix + " p(100).", file);
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        engine.ConsultOrThrow(prefix + " p(101).", file);
        Assert.Equal(code + factSize + 2, program.CodeLength);
        Assert.Equal(constants + 1, program.ConstantCount);
        var host = new PrologHost(engine.Machine);
        var p = host.Bind("p", 1);
        Assert.False(host.Prove(p, PrologInput.Integer(100)));
        Assert.True(host.Prove(p, PrologInput.Integer(101)));
        var answers = host.CallAll(p, PrologInput.Output).Select(row => Assert.Single(row).ToString());
        Assert.Equal(Enumerable.Range(1, 63).Append(101).Select(i => $"{i}"), answers);
    }

    [Fact]
    public void ReconsultSharesPublishedConstantsWithNewIndexedClauses()
    {
        using var engine = new PrologEngine();
        const string file = "constants.pl";
        engine.ConsultOrThrow("p(0,0).", file);
        engine.ConsultOrThrow("p(1,2). p(2,3).", file);
        var constants = engine.Program.ConstantCount;
        engine.ConsultOrThrow("p(4,5). p(1,2). p(5,1). p(4,2). p(2,3).", file);
        Assert.Equal(constants + 2, engine.Program.ConstantCount);
        Assert.True(engine.Query("findall(X-Y,p(X,Y),[4-5,1-2,5-1,4-2,2-3])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultSharesConstantsAcrossDefinitionsAndQueuedGoals(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        const string file = "published.pl";
        engine.ConsultOrThrow("accept(fixed,N) :- write(N).\n", "accept.pl");
        engine.ConsultOrThrow("item(0,seed).\n", file);
        var program = engine.Program;
        var initial = program.ConstantCount;
        int Load(int value)
        {
            engine.ConsultOrThrow(
                $"item({value},fixed). other(fixed,{value}). :- initialization(accept(fixed,{value})).\n",
                file
            );
            return program.EntryPointOf(program.Symbols.InternFunctor("item", 2));
        }

        var saved = Load(1);
        for (var i = 2; i <= 32; i++)
            Load(i);
        Assert.Equal(initial + 33, program.ConstantCount);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(string.Concat(Enumerable.Range(1, 32)), output.ToString());
        program.DefinePredicate(program.Symbols.InternFunctor("saved_item", 2), saved);
        Assert.True(engine.Query("saved_item(1,fixed), item(32,fixed), other(fixed,32)").Prove());
    }

    [Fact]
    public void ReconsultReusedClauseDoesNotLeaveStaleConstantsForItsSiblings()
    {
        using var engine = new PrologEngine();
        const string file = "evicted.pl";
        // All these values have the same cell hash. Push the first value out
        // of the constant lookup, then discard a copy of its original clause.
        const long stride = (1L << 32) + 1;
        engine.ConsultOrThrow("p(0,0).", file);
        engine.ConsultOrThrow($"p({stride},{stride}).", file);
        engine.ConsultOrThrow($"p({2 * stride},{3 * stride}).", file);
        engine.ConsultOrThrow($"p({stride},{stride}). p({4 * stride},{5 * stride}). p({stride},{4 * stride}).", file);
        Assert.True(
            engine.Query($"findall(X-Y,p(X,Y),[{stride}-{stride},{4 * stride}-{5 * stride},{stride}-{4 * stride}])").Prove()
        );
    }

    [Fact]
    public void ReconsultPublishedConstantsSurviveReuseOfADiscardedTailByDynamicCode()
    {
        using var engine = new PrologEngine();
        const long stride = (1L << 32) + 1;
        engine.ConsultOrThrow("p(0).", "p.pl");
        engine.ConsultOrThrow("q(0).", "q.pl");
        engine.ConsultOrThrow(":- dynamic(d/1).", "d.pl");
        engine.ConsultOrThrow($"p({stride}).", "p.pl");
        engine.ConsultOrThrow($"p({2 * stride}). p({3 * stride}).", "p.pl");
        // The discarded copy and the next private allocation have the same
        // value at the same slot. A value check alone cannot prove ownership.
        engine.ConsultOrThrow($"p({stride}).", "p.pl");
        engine.ConsultOrThrow($":- dynamic(d/1). d({stride}).", "d.pl");
        engine.ConsultOrThrow($"q({stride}).", "q.pl");
        for (var i = 1; i <= 8; i++)
            engine.ConsultOrThrow($":- dynamic(d/1). d({i}).", "d.pl");
        Assert.True(engine.Query($"p({stride}), q({stride}), d(8)").Prove());
    }

    [Fact]
    public void ReconsultKeepsCollidingClausesAndIndexesAcrossLookupGrowth()
    {
        using var engine = new PrologEngine();
        const string file = "collision.pl";
        // The equal upper and lower halves cancel in the integer cell's hash.
        const long stride = (1L << 32) + 1;
        engine.ConsultOrThrow("item(1).", file);
        var program = engine.Program;
        var predicate = program.Symbols.InternFunctor("item", 1);
        var host = new PrologHost(engine.Machine);
        var item = host.Bind("item", 1);
        int Load(int version)
        {
            var value = stride * version;
            engine.ConsultOrThrow($"item({value}). item(1). item({value}).", file);
            var answers = host.CallAll(item, PrologInput.Output).Select(row => Assert.Single(row).ToString());
            Assert.Equal([$"{value}", "1", $"{value}"], answers);
            return program.EntryPointOf(predicate);
        }

        var saved = new int[128];
        for (var i = 0; i < saved.Length; i++)
        {
            saved[i] = Load(i);
            // Revisit an older collision before the next insertion can resize the group.
            var words = program.CodeLength;
            var values = program.ConstantCount;
            Assert.Equal(saved[i / 2], Load(i / 2));
            Assert.Equal(words, program.CodeLength);
            Assert.Equal(values, program.ConstantCount);
        }
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        for (var i = saved.Length - 1; i >= 0; i--)
            Assert.Equal(saved[i], Load(i));
        Assert.Equal(code, program.CodeLength);
        Assert.Equal(constants, program.ConstantCount);
    }

    [Fact]
    public void ReconsultIdenticalInstructionsStayScopedToTheirFileAndDefinition()
    {
        using var engine = new PrologEngine();
        var program = engine.Program;
        var p = program.Symbols.InternFunctor("p", 1);
        var q = program.Symbols.InternFunctor("q", 1);
        engine.ConsultOrThrow("", "first.pl");
        engine.ConsultOrThrow("", "second.pl");
        (int P, int Q) Load(string file)
        {
            engine.ConsultOrThrow("p(1). q(1).", file);
            return (program.EntryPointOf(p), program.EntryPointOf(q));
        }

        var first = Load("first.pl");
        var second = Load("second.pl");
        Assert.Distinct(new[] { first.P, first.Q, second.P, second.Q });
        engine.ConsultOrThrow("p(1). p(2). q(1) :- (fail ; true).", "first.pl");
        Assert.True(engine.Query("findall(X,p(X),[1,2]), q(1)").Prove());
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        Assert.Equal(first, Load("first.pl"));
        Assert.Equal(second, Load("second.pl"));
        Assert.Equal(code, program.CodeLength);
        Assert.Equal(constants, program.ConstantCount);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultSuspendedReadersRetainOnlyTheVersionsTheyCanSee(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var program = engine.Program;
        using var first = new Machine(program);
        using var second = new Machine(program);
        var predicate = program.Symbols.InternFunctor("item", 1);
        var host = new PrologHost(engine.Machine);
        void Load(int value) =>
            engine.ConsultOrThrow($":- dynamic(item/1). item({value}). item({value + 1}). item({value + 1}).\n", "versions.pl");
        void Start(Machine reader, int value)
        {
            Load(value);
            reader.BeginCall();
            Assert.Equal(RunResult.Success, reader.Call(predicate, [reader.CreateVariable()]));
            Assert.Equal(Cell.Integer60(value), reader.Argument(0));
        }
        static void Finish(Machine reader, int value)
        {
            for (var i = 0; i < 2; i++)
            {
                Assert.Equal(RunResult.Success, reader.Redo());
                Assert.Equal(Cell.Integer60(value + 1), reader.Argument(0));
            }
            Assert.Equal(RunResult.Failure, reader.Redo());
        }
        Start(first, 1);
        Load(10);
        Start(second, 2);
        var current = host.Bind("item", 1);
        void Churn(int start)
        {
            for (var value = start; value < start + 32; value++)
            {
                Load(value);
                var answers = host.CallAll(current, PrologInput.Output).Select(row => Assert.Single(row).ToString());
                Assert.Equal([$"{value}", $"{value + 1}", $"{value + 1}"], answers);
            }
        }
        Churn(100);
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        Churn(200);
        Assert.True(program.CodeLength <= code, $"Code grew from {code} to {program.CodeLength}.");
        Assert.True(program.ConstantCount <= constants);
        Finish(second, 2);
        Churn(300);
        Finish(first, 1);
        Churn(400);
        Assert.True(program.CodeLength <= code);
        Assert.True(program.ConstantCount <= constants);
    }

    [Fact]
    public void ReconsultRedoCanEnterANewerDefinitionAndKeepItsAlternatives()
    {
        using var engine = new PrologEngine();
        using var reader = new Machine(engine.Program);
        const string file = "values.pl";
        void Load(string values) => engine.ConsultOrThrow(":- dynamic(item/1). " + values, file);
        Load("item(a). item(b).");
        engine.ConsultOrThrow("pair(X,Y) :- item(X), item(Y).", "pair.pl");
        var host = new PrologHost(reader);
        using var answers = host.CallAll(host.Bind("pair", 2), PrologInput.Output, PrologInput.Output).GetEnumerator();
        void Expect(string left, string right)
        {
            Assert.True(answers.MoveNext());
            Assert.Equal([left, right], answers.Current.Select(value => value.ToString()));
        }

        Expect("a", "a");
        Load("item(c). item(d).");
        engine.Machine.BeginCall();
        Expect("a", "b");
        Expect("b", "c");
        Load("item(e). item(f).");
        engine.Machine.BeginCall();
        Load("item(g). item(h).");
        Expect("b", "d");
        Assert.False(answers.MoveNext());
        Assert.True(engine.Query("findall(X,item(X),[g,h])").Prove());
    }

    [Fact]
    public void CodeAndConstantHighWaterPlateauAcrossBatchesOfUniqueFixnums()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(Churn, "churn.pl");
        var host = new PrologHost(engine.Machine);
        var churn = host.Bind("churn", 2);
        var live = host.Bind("item", 1);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var batch = 0; batch < 20; batch++)
        {
            Assert.True(host.Prove(churn, PrologInput.Integer(256), PrologInput.Integer(batch * 256 + 1)));
            Assert.True(host.Prove(live, PrologInput.Atom("live")));
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
        }
    }

    [Fact]
    public void HostCompiledGoalsAndPublicClauseCompilationKeepStableAddressesAndConstants()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(Churn + "\nmarker(314159).", "pinned.pl");
        var goal = engine.CompileGoal("item(live), marker(314159)", out var diagnostics);
        Assert.Empty(diagnostics);
        engine.Machine.BeginCall();
        var clause = PrologInput
            .Compound(":-", PrologInput.Atom("raw"), PrologInput.Compound("marker", PrologInput.Integer(314159)))
            .Build(engine.Machine);
        var raw = engine.CompileClause(engine.Machine, clause, out _);
        var host = new PrologHost(engine.Machine);
        var churn = host.Bind("churn", 2);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var batch = 0; batch < 10; batch++)
        {
            Assert.True(host.Prove(churn, PrologInput.Integer(128), PrologInput.Integer(batch * 128 + 1)));
            Assert.Equal(RunResult.Success, engine.Machine.Run(goal));
            Assert.Equal(RunResult.Success, engine.Machine.Run(raw));
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
        }
    }

    [Fact]
    public void DisposingHostEnumerationEarlyReleasesDynamicClausesAndPermitsReuse()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            :- dynamic p/1.
            p(first). p(second).
            replace :- retractall(p(_)), assertz(p(new)).
            """,
            "reader.pl"
        );
        var host = new PrologHost(engine.Machine);
        var p = host.Bind("p", 1);
        var reader = host.CallAll(p, PrologInput.Output).GetEnumerator();
        Assert.True(reader.MoveNext());
        Assert.Equal("first", Assert.Single(reader.Current).ToString());

        reader.Dispose();

        Assert.False(engine.Machine.HasAlternatives);
        Assert.True(host.Prove(host.Bind("replace", 0)));
        Assert.Equal("new", Assert.Single(host.CallOnce(p, PrologInput.Output)!).ToString());
        Assert.True(host.Prove(host.Bind("replace", 0)));
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 10; i++)
        {
            Assert.True(host.Prove(host.Bind("replace", 0)));
            Assert.True(
                engine.Program.CodeLength <= code,
                $"Code grew from {code} to {engine.Program.CodeLength} after the abandoned reader was disposed."
            );
            Assert.True(
                engine.Program.ConstantCount <= constants,
                $"Constants grew from {constants} to {engine.Program.ConstantCount} after the abandoned reader was disposed."
            );
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DynamicRetryAndNewCallsSeeTheirOwnClausesAcrossBytecodeGrowth(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- dynamic(item/1).
            :- dynamic(data/1).
            item(first).
            item(old).
            grow(0) :- !.
            grow(N) :- assertz(data(N)), M is N - 1, grow(M).
            replace :- retract(item(old)), grow(1536), assertz((item(new) :- data(1))), item(new).
            visit(X) :- item(X), (X == first -> replace ; true).

            """,
            "bytecode_growth.pl"
        );

        // The new rule runs from the grown buffer before retrying the retired clause.
        Assert.True(engine.Query("findall(X, visit(X), [first,old]), findall(Y, item(Y), [first,new])").Prove());
    }

    [Fact]
    public void SuspendedReaderProtectsSourceClauseCodeAndConstantsAcrossRetractionAndReplacement()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            :- dynamic p/2.
            p(1, first). p(2, second). p(3, third).
            replace :- retractall(p(_,_)), assertz(p(99,new)).
            """,
            "reader.pl"
        );
        using var reader = new Machine(engine.Program);
        var p = engine.Program.Symbols.InternFunctor("p", 2);
        reader.BeginCall();
        Assert.Equal(RunResult.Success, reader.Call(p, [reader.CreateVariable(), reader.CreateVariable()]));
        var host = new PrologHost(engine.Machine);
        Assert.True(host.Prove(host.Bind("replace", 0)));
        Assert.Equal(RunResult.Success, reader.Redo());
        Assert.Equal("second", reader.Symbols.AtomName(reader.Argument(1).Index));
        Assert.Equal(RunResult.Success, reader.Redo());
        Assert.Equal("third", reader.Symbols.AtomName(reader.Argument(1).Index));
        Assert.Equal(RunResult.Failure, reader.Redo());
        Assert.True(host.Prove(host.Bind("p", 2), PrologInput.Integer(99), PrologInput.Atom("new")));
        // The first replacement can now move into the released source-clause holes.
        Assert.True(host.Prove(host.Bind("replace", 0)));
        Assert.True(host.Prove(host.Bind("p", 2), PrologInput.Integer(99), PrologInput.Atom("new")));
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 10; i++)
        {
            Assert.True(host.Prove(host.Bind("replace", 0)));
            Assert.True(host.Prove(host.Bind("p", 2), PrologInput.Integer(99), PrologInput.Atom("new")));
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, "assertz((broken(X) :- (true,4)))")]
    [InlineData(PrologLanguageMode.Modern, "assertz(fixed(2))")]
    public void FailedCompilationOrPublicationDoesNotConsumePrivateCodeOrConstants(PrologLanguageMode mode, string assertion)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow($"fixed(1). attempt :- catch({assertion}, error(_, _), true).\n", "failure.pl");
        var host = new PrologHost(engine.Machine);
        var attempt = host.Bind("attempt", 0);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 20; i++)
        {
            Assert.True(host.Prove(attempt));
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
            Assert.True(host.Prove(host.Bind("fixed", 1), PrologInput.Integer(1)));
        }
    }

    [Fact]
    public void SelfRetractingClauseKeepsItsContinuationAndConstantsUntilItReturns()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            Churn
                + "\n"
                + """
                :- dynamic self/1.
                self(Result) :-
                    retractall(self(_)), churn(128,1),
                    (fail -> Result=wrong ; Result=old),
                    catch(throw(ball(old)), ball(Result), true).
                """,
            "self.pl"
        );
        var host = new PrologHost(engine.Machine);
        var result = Assert.Single(host.CallOnce(host.Bind("self", 1), PrologInput.Output)!);
        Assert.Equal("old", result.ToString());
        Assert.False(host.Prove(host.Bind("self", 1), PrologInput.Output));
        Assert.Equal("old", result.ToString());
    }

    [Fact]
    public void AbolishAndRedeclareReuseTheTrampolineForTheSamePredicate()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow("make :- assertz(transient(42)). drop :- abolish(transient/1).", "abolish.pl");
        var host = new PrologHost(engine.Machine);
        var make = host.Bind("make", 0);
        var drop = host.Bind("drop", 0);
        Assert.True(host.Prove(make));
        Assert.True(host.Prove(drop));
        engine.Machine.BeginCall();
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var i = 0; i < 50; i++)
        {
            Assert.True(host.Prove(make));
            Assert.True(host.Prove(drop));
            engine.Machine.BeginCall();
            Assert.Equal(code, engine.Program.CodeLength);
            Assert.Equal(constants, engine.Program.ConstantCount);
        }
    }

    [Theory]
    [InlineData("(fail ; X = branch)", "branch")]
    [InlineData("(fail -> X=wrong ; X=conditional)", "conditional")]
    [InlineData("(X=soft *-> true ; fail)", "soft")]
    [InlineData("(\\+ fail, X=negation)", "negation")]
    [InlineData("catch(throw(ball(caught)), ball(X), true)", "caught")]
    [InlineData("(freeze(Y, X=woken), Y=bound)", "woken")]
    public void ReusedRulesKeepBranchesCatchAndWakeContinuations(string body, string expected)
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            $"""
            :- dynamic p/1.
            make :- assertz((p(X) :- {body})).
            drop :- retractall(p(_)).
            """,
            "rules.pl"
        );
        var host = new PrologHost(engine.Machine);
        var make = host.Bind("make", 0);
        var drop = host.Bind("drop", 0);
        var p = host.Bind("p", 1);
        for (var i = 0; i < 10; i++)
        {
            Assert.True(host.Prove(make));
            Assert.Equal(expected, Assert.Single(host.CallOnce(p, PrologInput.Output)!).ToString());
            Assert.True(host.Prove(drop));
            engine.Machine.BeginCall();
        }
    }

    [Fact]
    public void CustomCompilerForwardingThePublicContractKeepsItsCodePinned()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(Churn, "custom.pl");
        engine.Program.RuntimeCompiler = new PinnedCompiler(engine);
        var host = new PrologHost(engine.Machine);
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        Assert.True(host.Prove(host.Bind("churn", 2), PrologInput.Integer(128), PrologInput.Integer(1)));
        Assert.True(host.Prove(host.Bind("item", 1), PrologInput.Atom("live")));
        Assert.True(engine.Program.CodeLength > code);
        Assert.True(engine.Program.ConstantCount > constants);
    }

    private sealed class PinnedCompiler(IRuntimeCompiler inner) : IRuntimeCompiler
    {
        public int CompileClause(Machine machine, Cell clause, out int functorId) =>
            inner.CompileClause(machine, clause, out functorId);

        public int CompileControlGoal(
            Machine machine,
            Cell goal,
            Span<Cell> arguments,
            out int argumentCount,
            bool implementationResolved = false
        ) => inner.CompileControlGoal(machine, goal, arguments, out argumentCount, implementationResolved);

        public void ConsultFile(Machine machine, string path) => inner.ConsultFile(machine, path);

        public void EnsureLoadedFile(Machine machine, string path) => inner.EnsureLoadedFile(machine, path);

        public bool TryReadTerm(
            Machine machine,
            TextReader input,
            ref string buffer,
            out Cell term,
            out Cell variableNames,
            out Cell variables,
            out Cell singletons
        ) => inner.TryReadTerm(machine, input, ref buffer, out term, out variableNames, out variables, out singletons);
    }
}
