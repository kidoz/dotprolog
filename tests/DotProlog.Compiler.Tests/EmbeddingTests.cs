using System.Runtime.CompilerServices;
using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// The host-facing API: compiling a goal, pulling answers one at a time, and marshalling each
/// binding into plain .NET objects. This is what C#, F#, and VB callers use.
/// </summary>
public sealed class EmbeddingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuspendedEnumerationRejectsNestedCallsWithoutLosingAnswers(bool typed)
    {
        using var engine = NewEngine("p(1). p(2). p(3). q(a).");
        var host = new PrologHost(engine.Machine);
        using var cancellation = new CancellationTokenSource();
        var previous = engine.Machine.CancellationToken;
        using var outer = typed
            ? host.CallAll(host.Bind("p", 1), cancellation.Token, PrologInput.Output).Select(x => x[0].ToString()).GetEnumerator()
            : engine.Query("p(X)").Solutions().Select(x => x["X"].ToString()).GetEnumerator();
        Assert.True(outer.MoveNext());
        Assert.Throws<InvalidOperationException>(() => engine.Query("q(Y)").Prove());
        Assert.Throws<InvalidOperationException>(() => host.CallOnce(host.Bind("q", 1), PrologInput.Output));
        using var inner = host.CallAll(host.Bind("q", 1), PrologInput.Output).GetEnumerator();
        Assert.Throws<InvalidOperationException>(() => inner.MoveNext());
        Assert.Throws<InvalidOperationException>(() => engine.RunGoal("true", out _));
        Assert.Equal(typed ? cancellation.Token : previous, engine.Machine.CancellationToken);
        Assert.True(outer.MoveNext());
        Assert.Equal("2", outer.Current);
        Assert.True(outer.MoveNext());
        Assert.Equal("3", outer.Current);
        Assert.False(outer.MoveNext());
        Assert.Equal(previous, engine.Machine.CancellationToken);
        Assert.True(engine.Query("true").Prove());
    }

    [Fact]
    public void SpanHostCallsPreserveOutputsFailureAndDetachedValuesAcrossReuse()
    {
        using var engine = NewEngine("pair(1, a). pair(2, b).");
        var host = new PrologHost(engine.Machine);
        var predicate = host.Bind("pair", 2);
        PrologInput[] inputs = [PrologInput.Integer(1), PrologInput.Output];
        Assert.True(host.Prove(predicate, inputs.AsSpan()));
        var first = Assert.Single(host.CallOnce(predicate, inputs.AsSpan())!);
        inputs[0] = PrologInput.Integer(2);
        Assert.Equal("b", Assert.Single(host.CallOnce(predicate, inputs.AsSpan())!).ToString());
        Assert.Equal("a", first.ToString());
        inputs[0] = PrologInput.Integer(3);
        Assert.False(host.Prove(predicate, inputs.AsSpan()));
        Assert.Null(host.CallOnce(predicate, inputs.AsSpan()));
        Assert.Throws<PrologException>(() => host.Prove(predicate, ReadOnlySpan<PrologInput>.Empty));
        Assert.True(host.Prove(predicate, PrologInput.Integer(1), PrologInput.Atom("a")));
        Assert.Equal(2, host.CallAll(predicate, PrologInput.Output, PrologInput.Output).Count());

        var oversized = new PrologPredicate(0, "oversized", Machine.ArgumentRegisterCount);
        var tooMany = new PrologInput[Machine.ArgumentRegisterCount];
        var error = Assert.Throws<PrologException>(() => host.Prove(oversized, tooMany.AsSpan()));
        Assert.Contains("representation_error(max_arity)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IntegerMarshallingUsesValueRatherThanStorageRepresentation()
    {
        Assert.Equal(42, PrologMarshal.ToInteger(new PrologInteger(42)));
        Assert.Equal(long.MinValue, PrologMarshal.ToInteger(new PrologBigInteger(long.MinValue)));
        Assert.Equal(long.MaxValue, PrologMarshal.ToInteger(new PrologBigInteger(long.MaxValue)));
        Assert.Throws<PrologException>(() => PrologMarshal.ToInteger(new PrologBigInteger(System.Numerics.BigInteger.One << 80)));
    }

    [Fact]
    public void ConsultRejectsExcessiveSourceDepthAndRemainsUsable()
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(new string('(', 20_000) + "a" + new string(')', 20_000) + ".", "deep.pl");
        Assert.False(loaded.Success);
        Assert.Equal("DPL0012", Assert.Single(loaded.Diagnostics).Id);
        Assert.True(engine.Query("true").Prove());
    }

    [Theory]
    [InlineData("X = f(X)")]
    [InlineData("X = [a|X]")]
    [InlineData("X = f(Y), Y = g(X)")]
    public void QueryRejectsCyclicHostValuesAndCanBeReused(string goal)
    {
        using var engine = new PrologEngine();
        var first = Assert.Throws<PrologException>(() => engine.Query(goal).FirstOrDefault());
        Assert.Contains("representation_error(cyclic_term)", first.Message, StringComparison.Ordinal);
        var all = Assert.Throws<PrologException>(() => engine.Query(goal).Solutions().ToArray());
        Assert.Contains("representation_error(cyclic_term)", all.Message, StringComparison.Ordinal);
        Assert.True(engine.Query("true").Prove());
    }

    [Theory]
    [InlineData("cyclic(X) :- X = f(X).")]
    [InlineData("cyclic(X) :- X = [a|X].")]
    [InlineData("cyclic(X) :- X = f(Y), Y = g(X).")]
    public void HostRejectsCyclicOutputs(string source)
    {
        using var engine = NewEngine(source);
        var host = new PrologHost(engine.Machine);
        var predicate = host.Bind("cyclic", 1);
        var first = Assert.Throws<PrologException>(() => host.CallOnce(predicate, PrologInput.Output));
        Assert.Contains("representation_error(cyclic_term)", first.Message, StringComparison.Ordinal);
        var all = Assert.Throws<PrologException>(() => host.CallAll(predicate, PrologInput.Output).ToArray());
        Assert.Contains("representation_error(cyclic_term)", all.Message, StringComparison.Ordinal);
        Assert.True(engine.Query("true").Prove());
    }

    [Fact]
    public void MarshallingAcceptsSharedFiniteStructuresAndDeepFiniteValues()
    {
        using var engine = new PrologEngine();
        var solution = engine.Query("X = f(a), Y = pair(X,X)").FirstOrDefault()!;
        Assert.Equal("pair(f(a),f(a))", solution["Y"].ToString());
        engine.ConsultOrThrow("nest(0, a) :- !. nest(N, f(X)) :- M is N-1, nest(M, X).", "nest.pl");
        var value = engine.Query("nest(20000, X)").FirstOrDefault()!["X"];
        AssertDeepCompound(value);
    }

    [Fact]
    public void DeepDetachedCompoundRoundTripsThroughHostCall()
    {
        using var engine = NewEngine("identity(X, X). nest(0, a) :- !. nest(N, f(X)) :- M is N-1, nest(M, X).");
        var original = engine.Query("nest(20000, X)").FirstOrDefault()!["X"];
        var host = new PrologHost(engine.Machine);

        var roundTripped = Assert.Single(
            host.CallOnce(host.Bind("identity", 2), PrologInput.FromValue(original), PrologInput.Output)!
        );

        Assert.NotSame(original, roundTripped);
        AssertDeepCompound(original);
        AssertDeepCompound(roundTripped);
    }

    [Fact]
    public void DeepDetachedListRoundTripsThroughHostCall()
    {
        using var engine = NewEngine("identity(X, X). list(0, []) :- !. list(N, [a|X]) :- M is N-1, list(M, X).");
        var original = engine.Query("list(20000, X)").FirstOrDefault()!["X"];
        var host = new PrologHost(engine.Machine);

        var roundTripped = Assert.Single(
            host.CallOnce(host.Bind("identity", 2), PrologInput.FromValue(original), PrologInput.Output)!
        );

        Assert.NotSame(original, roundTripped);
        AssertDeepList(original);
        AssertDeepList(roundTripped);
    }

    [Fact]
    public void DeepNestedListInputRoundTripsThroughHostCall()
    {
        using var engine = NewEngine("identity(X, X).");
        var host = new PrologHost(engine.Machine);
        var input = PrologInput.Atom("a");
        for (var i = 0; i < 20_000; i++)
        {
            input = PrologInput.List(input);
        }

        var roundTripped = Assert.Single(host.CallOnce(host.Bind("identity", 2), input, PrologInput.Output)!);

        for (var i = 0; i < 20_000; i++)
        {
            Assert.True(roundTripped.TryGetList(out var items));
            roundTripped = Assert.Single(items);
        }
        Assert.Equal(new PrologAtom("a"), roundTripped);
    }

    private static void AssertDeepCompound(PrologValue value)
    {
        for (var i = 0; i < 20_000; i++)
        {
            var compound = Assert.IsType<PrologCompound>(value);
            Assert.Equal("f", compound.Name);
            value = Assert.Single(compound.Arguments);
        }
        Assert.Equal(new PrologAtom("a"), value);
    }

    [Fact]
    public void ADetachedCompoundRendersInFunctionalNotation() =>
        Assert.Equal(
            "f(a,g(1,2.5,x),[])",
            new PrologCompound(
                "f",
                [
                    new PrologAtom("a"),
                    new PrologCompound("g", [new PrologInteger(1), new PrologFloat(2.5), new PrologVariable("x")]),
                    new PrologAtom("[]"),
                ]
            ).ToString()
        );

    // The depth of a detached value is the length of the lists it holds, and a solution is rendered
    // by logging it and while reporting a contract mismatch. Rendering must not recurse per
    // argument: on a thread with a small stack that ended the host process.
    [Theory]
    [InlineData(5_000)]
    [InlineData(300_000)]
    public void RenderingADetachedListIsIterative(int length)
    {
        using var engine = NewEngine("list(0, []) :- !. list(N, [a|X]) :- M is N-1, list(M, X).");
        var value = engine.Query($"list({length}, X)").FirstOrDefault()!["X"];
        string? text = null;
        var worker = new Thread(() => text = value.ToString(), 512 * 1024);
        worker.Start();
        worker.Join();

        Assert.StartsWith(".(a,.(a,.(a,", text, StringComparison.Ordinal);
        Assert.Equal((5 * length) + 2, text!.Length);
        Assert.Equal("[]" + new string(')', length), text[(4 * length)..]);
    }

    [Fact]
    public void AContractMismatchOnADetachedListIsAPrologException()
    {
        using var engine = NewEngine("list(0, []) :- !. list(N, [a|X]) :- M is N-1, list(M, X).");
        var value = engine.Query("list(200000, X)").FirstOrDefault()!["X"];
        PrologException? error = null;
        var worker = new Thread(() => error = Assert.Throws<PrologException>(() => PrologMarshal.ToInteger(value)), 512 * 1024);
        worker.Start();
        worker.Join();

        Assert.StartsWith("type_error(integer, .(a,.(a,", error!.Message, StringComparison.Ordinal);
    }

    // An enumerator that is dropped without being disposed used to keep the engine owned for good,
    // with nothing left for the host to dispose. The call is given up when the enumerator is collected.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbandonedEnumerationDoesNotLockTheEngine(bool typed)
    {
        using var engine = NewEngine("p(1). p(2).");
        var abandoned = Abandon(engine, typed);

        for (var attempt = 0; abandoned.IsAlive && attempt < 5; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(abandoned.IsAlive);
        Assert.Equal("1", engine.Query("p(X)").FirstOrDefault()!["X"].ToString());
    }

    // Not inlined, so the enumerator is not kept in the caller's frame: code compiled on first use
    // reports every local of a method as reachable until the method returns.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Abandon(PrologEngine engine, bool typed)
    {
        PrologHost host = new(engine.Machine);
        IEnumerable<PrologValue[]> call = typed
            ? host.CallAll(host.Bind("p", 1), PrologInput.Output)
            : engine.Query("p(X)").Solutions().Select(solution => new PrologValue[] { solution["X"] });
        var enumerator = call.GetEnumerator();
        enumerator.MoveNext();

        // Left undisposed, and nothing keeps it but the weak reference.
        return new WeakReference(enumerator);
    }

    private static void AssertDeepList(PrologValue value)
    {
        for (var i = 0; i < 20_000; i++)
        {
            var pair = Assert.IsType<PrologCompound>(value);
            Assert.Equal(".", pair.Name);
            Assert.Equal(2, pair.Arguments.Count);
            Assert.Equal(new PrologAtom("a"), pair.Arguments[0]);
            value = pair.Arguments[1];
        }
        Assert.Equal(new PrologAtom("[]"), value);
    }

    private static PrologEngine NewEngine(string? source = null)
    {
        var engine = new PrologEngine { Output = TextWriter.Null };
        if (source is not null)
        {
            var loaded = engine.ConsultText(source, "test.pl");
            Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        }

        return engine;
    }

    [Fact]
    public void EnumeratesEverySolutionOfAPredicate()
    {
        using var engine = NewEngine("colour(red).\ncolour(green).\ncolour(blue).");

        string[] colours = [.. engine.Query("colour(C)").Solutions().Select(s => s["C"].ToString())];

        Assert.Equal(["red", "green", "blue"], colours);
    }

    [Fact]
    public void ReportsEveryVariableOfTheGoal()
    {
        using var engine = NewEngine("pair(a, 1).\npair(b, 2).");

        var query = engine.Query("pair(Name, Number)");

        Assert.Equal(["Name", "Number"], query.VariableNames);
        Assert.Equal(["a=1", "b=2"], query.Solutions().Select(s => $"{s["Name"]}={s["Number"]}"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(64)]
    public void NamedBindingsKeepTheirOrderAndValuesAfterEngineDisposal(int width)
    {
        var numbers = Enumerable.Range(1, width).ToArray();
        var names = numbers.Reverse().Select(i => $"V{i}").ToArray();
        var goal = $"row({string.Join(",", names)})";
        var source = $"row({string.Join(",", numbers)}). row({string.Join(",", numbers.Reverse())}).";
        var expected = numbers.Select(i => new PrologInteger(i)).ToArray();
        PrologSolution first;
        PrologSolution[] answers;
        using (var engine = NewEngine(source))
        {
            var query = engine.Query(goal);
            Assert.Equal(names, query.VariableNames);
            first = query.FirstOrDefault()!;
            answers = [.. query.Solutions()];
            Assert.Equal(2, answers.Length);
            Assert.True(engine.Query("true").Prove());
        }

        Assert.Equal(expected, first.Bindings.Values);
        Assert.Equal(expected.Reverse(), answers[1].Bindings.Values);
        var solution = answers[0];
        var bindings = solution.Bindings;
        Assert.Equal(width, bindings.Count);
        Assert.Equal(names, bindings.Keys);
        Assert.Equal(names, bindings.Select(pair => pair.Key));
        Assert.Equal(expected, bindings.Select(pair => pair.Value));
        for (var i = 0; i < width; i++)
        {
            var name = names[i];
            Assert.True(bindings.ContainsKey(name));
            Assert.True(bindings.TryGetValue(name, out var value));
            Assert.Equal(expected[i], value);
            Assert.Same(value, bindings[name]);
            Assert.Same(value, solution[name]);
            Assert.True(solution.TryGetValue(name, out var direct));
            Assert.Same(value, direct);
        }
        Assert.Equal(string.Join(", ", names.Select((name, i) => $"{name} = {i + 1}")), solution.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void QuerySlotsPreserveAliasesAndQuotedTextAcrossAlternatives(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode, new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes });
        var query = engine.Query(
            """pair(X, _) = pair(Y, ignored), (Y = 1 ; Y = 2), box(inner("ab"), X) = box(inner([A, B]), Z)"""
        );
        Assert.Equal(["X", "Y", "A", "B", "Z"], query.VariableNames);
        var answers = query.Solutions().ToArray();
        Assert.Equal(2, answers.Length);
        for (var i = 0; i < answers.Length; i++)
        {
            var answer = answers[i];
            Assert.Equal(new PrologInteger(i + 1), answer["X"]);
            Assert.Equal(answer["X"], answer["Y"]);
            Assert.Equal(answer["X"], answer["Z"]);
            Assert.Equal(new PrologInteger(97), answer["A"]);
            Assert.Equal(new PrologInteger(98), answer["B"]);
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(64)]
    public void WideQueriesDistinguishNamesWithIdenticalSuffixes(int collisions)
    {
        using var engine = NewEngine();
        // Four names fill one lookup window. A fifth needs the dictionary.
        var names = Enumerable.Range(1, collisions).Select(i => $"V{i}Code").Append("Other").ToArray();
        var terms = string.Join(",", names.Select((name, i) => $"{name}={i}"));
        var query = engine.Query($"({terms}, V1Code=0 ; V1Code=99)");
        Assert.Equal(names, query.VariableNames);
        var answers = query.Solutions().ToArray();
        Assert.Equal(2, answers.Length);
        Assert.Equal(new PrologInteger(99), answers[1]["V1Code"]);
        Assert.IsType<PrologVariable>(answers[1]["Other"]);
        for (var i = 0; i < names.Length; i++)
        {
            var key = new string(names[i].AsSpan());
            Assert.True(answers[0].TryGetValue(key, out var value));
            Assert.Equal(new PrologInteger(i), value);
            Assert.Same(value, answers[0].Bindings[key]);
        }
        Assert.False(answers[0].TryGetValue("MissingCode", out _));
        Assert.False(answers[0].Bindings.ContainsKey(string.Empty));
        Assert.Throws<KeyNotFoundException>(() => answers[0]["V1code"]);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("Name = 1")]
    [InlineData("Name = 1, A = 2, B = 3, C = 4, D = 5")]
    public void MissingBindingsPreserveDictionaryLookupBehavior(string goal)
    {
        using var engine = NewEngine();
        var solution = Assert.Single(engine.Query(goal).Solutions());
        Assert.False(solution.TryGetValue("NAME", out var value));
        Assert.Null(value);
        Assert.False(solution.Bindings.ContainsKey("NAME"));
        Assert.False(solution.Bindings.TryGetValue("NAME", out var other));
        Assert.Null(other);
        Assert.Throws<KeyNotFoundException>(() => solution["NAME"]);
        Assert.Throws<KeyNotFoundException>(() => solution.Bindings["NAME"]);
        Assert.Throws<ArgumentNullException>(() => solution.TryGetValue(null!, out _));
        Assert.Throws<ArgumentNullException>(() => solution.Bindings.ContainsKey(null!));
    }

    [Fact]
    public void RepeatedAndAnonymousVariablesDoNotAddBindings()
    {
        using var engine = NewEngine("pair(a,1). pair(b,2).");
        var query = engine.Query("pair(X,_), pair(X,_N)");
        Assert.Equal(["X", "_N"], query.VariableNames);
        Assert.Equal(["X = a, _N = 1", "X = b, _N = 2"], query.Solutions().Select(answer => answer.ToString()));
    }

    [Fact]
    public void SavedBindingViewsSurviveRedoAndEarlyDisposal()
    {
        using var engine = NewEngine("row(1,a). row(2,b). row(3,c).");
        var query = engine.Query("row(Key,Value)");
        IReadOnlyDictionary<string, PrologValue> saved;
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            saved = answers.Current.Bindings;
            Assert.True(answers.MoveNext());
            Assert.Equal(new PrologAtom("b"), answers.Current["Value"]);
        }
        Assert.Equal(3, query.Solutions().Count());
        Assert.Equal(new PrologInteger(1), saved["Key"]);
        Assert.Equal(new PrologAtom("a"), saved["Value"]);
    }

    [Fact]
    public void YieldsOneEmptySolutionForAGroundGoalThatSucceeds()
    {
        using var engine = NewEngine();
        var solution = Assert.Single(engine.Query("1 < 2").Solutions());

        Assert.Empty(solution.Bindings);
        Assert.Equal("true", solution.ToString());
    }

    [Fact]
    public void YieldsNothingForAGoalThatFails()
    {
        using var engine = NewEngine();
        Assert.Empty(engine.Query("1 > 2").Solutions());
    }

    [Fact]
    public void ProveReportsSuccessWithoutMarshalling()
    {
        using var engine = NewEngine("ok.");

        Assert.True(engine.Query("ok").Prove());
        Assert.False(engine.Query("fail").Prove());
    }

    [Fact]
    public void FirstOrDefaultStopsAfterOneAnswer()
    {
        using var engine = NewEngine("n(1).\nn(2).");

        Assert.Equal("1", engine.Query("n(X)").FirstOrDefault()?["X"].ToString());
        Assert.Null(engine.Query("n(99)").FirstOrDefault());
    }

    [Fact]
    public void SolutionsAreProducedLazilySoAnInfiniteGoalIsUsable()
    {
        using var engine = NewEngine();

        long[] first =
        [
            .. engine.Query("between(1, 1000000000, X)").Solutions().Take(4).Select(s => ((PrologInteger)s["X"]).Value),
        ];

        Assert.Equal([1L, 2L, 3L, 4L], first);
    }

    [Fact]
    public void AQueryCanBeRunMoreThanOnce()
    {
        using var engine = NewEngine("n(1).\nn(2).");
        var query = engine.Query("n(X)");

        Assert.Equal(2, query.Solutions().Count());
        Assert.Equal(2, query.Solutions().Count());
    }

    [Fact]
    public void MarshalsEachTermKind()
    {
        using var engine = NewEngine();

        var solution = Assert.Single(engine.Query("X = f(atom, 42, 1.5, Y, [a,b])").Solutions());
        var term = Assert.IsType<PrologCompound>(solution["X"]);

        Assert.Equal("f", term.Name);
        Assert.Equal(new PrologAtom("atom"), term.Arguments[0]);
        Assert.Equal(new PrologInteger(42), term.Arguments[1]);
        Assert.Equal(new PrologFloat(1.5), term.Arguments[2]);
        Assert.IsType<PrologVariable>(term.Arguments[3]);
    }

    [Fact]
    public void ReadsAProperListBackAsAList()
    {
        using var engine = NewEngine();

        var solution = Assert.Single(engine.Query("X = [a,b,c]").Solutions());

        Assert.True(solution["X"].TryGetList(out var items));
        Assert.Equal(["a", "b", "c"], items.Select(i => i.ToString()));
    }

    [Fact]
    public void APartialListIsNotAProperList()
    {
        using var engine = NewEngine();

        var solution = Assert.Single(engine.Query("X = [a|_]").Solutions());

        Assert.False(solution["X"].TryGetList(out _));
    }

    [Fact]
    public void SolutionsSurviveThePursuitOfLaterOnes()
    {
        // Bindings are marshalled as each answer is produced, so collecting them all is safe even
        // though backtracking discards the heap they came from.
        using var engine = NewEngine("n(1).\nn(2).\nn(3).");

        List<PrologSolution> all = [.. engine.Query("n(X)").Solutions()];

        Assert.Equal(["1", "2", "3"], all.Select(s => s["X"].ToString()));
    }

    [Fact]
    public void AnUncaughtBallReachesTheHost()
    {
        using var engine = NewEngine();

        var error = Assert.Throws<PrologException>(() => engine.Query("throw(oops)").Prove());

        Assert.Equal("oops", error.Message);
    }

    [Fact]
    public void AGoalThatDoesNotParseIsRejectedAtCompileTime()
    {
        Assert.Throws<PrologException>(() => NewEngine().Query("foo("));
    }

    [Fact]
    public void QueriesSeeClausesAssertedThroughAnEarlierQuery()
    {
        using var engine = NewEngine();

        Assert.True(engine.Query("assertz(fact(one)), assertz(fact(two))").Prove());
        Assert.Equal(["one", "two"], engine.Query("fact(X)").Solutions().Select(s => s["X"].ToString()));
    }
}
