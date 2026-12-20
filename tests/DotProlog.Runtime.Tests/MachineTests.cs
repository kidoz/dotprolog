using DotProlog.Runtime;

namespace DotProlog.Runtime.Tests;

/// <summary>
/// Exercises the dispatch loop against hand-assembled bytecode, so a failure here points at the
/// engine rather than at the reader or the clause compiler.
/// </summary>
public sealed class MachineTests
{
    [Theory]
    [InlineData((int)short.MinValue)]
    [InlineData((int)short.MaxValue)]
    [InlineData((int)short.MinValue - 1)]
    [InlineData((int)short.MaxValue + 1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void LibraryImagePreservesEveryOperandAcrossCopies(int operand)
    {
        var source = new BytecodeProgram();
        // Exercise complete vectors and a trailing word, including negative values.
        for (var i = 0; i < 64; i++)
            source.Emit(OpCode.Jump, i - 32);
        var last = source.Emit(OpCode.Jump, operand);
        var expected = source.Code[..source.CodeLength];
        var image = new BytecodeProgram.LibraryImage(source);
        source.Patch(last + 1, 0);

        var target = new BytecodeProgram(PrologLanguageMode.Modern, null, new int[8]);
        image.Install(target);
        Assert.Equal(expected, target.Code[..target.CodeLength]);
        target.Patch(last + 1, 0);

        var later = new BytecodeProgram();
        image.Install(later);
        Assert.Equal(expected, later.Code[..later.CodeLength]);
    }

    [Fact]
    public void LibraryImageInstallsOnlyDefinedPredicatesInSourceOrder()
    {
        var source = new BytecodeProgram();
        var user = source.Modules.User;
        var first = new ModulePredicateIndicator("a", 0);
        var last = new ModulePredicateIndicator("b", 1);
        user.Predicate(first).Defined = true;
        user.Predicate(new ModulePredicateIndicator("declaration", 1)).Exported = true;
        user.Predicate(last).Defined = true;

        var target = new BytecodeProgram();
        new BytecodeProgram.LibraryImage(source).Install(target);
        Assert.Equal(new[] { first, last }, target.Modules.User.Predicates.Select(p => p.Indicator));
        Assert.All(target.Modules.User.Predicates, p => Assert.True(p.Defined));
    }

    [Fact]
    public void LibraryImageKeepsOriginalInstructionsConstantsAndSymbolIds()
    {
        var source = new BytecodeProgram();
        var symbols = source.Symbols;
        var id = symbols.InternFunctor("number", 1);
        var big = System.Numerics.BigInteger.One << 80;
        var floating = source.AddConstant(Cell.Float(symbols.InternFloat(1.5)));
        var integer = source.AddConstant(Cell.Big(symbols.InternBig(big)));
        var rational = source.AddConstant(Cell.Rational(symbols.InternRational(2, 3)));
        var entry = source.Emit(OpCode.GetConstant, rational, 0);
        source.Emit(OpCode.Proceed);
        source.DefinePredicate(id, entry, userDefined: false);
        var image = new BytecodeProgram.LibraryImage(source);

        source.Patch(entry, (int)OpCode.Fail);
        source.Constants[rational] = Cell.Integer60(0);
        symbols.InternAtom("private");

        // Even a target that must grow during installation owns its mutable arrays.
        var target = new BytecodeProgram(PrologLanguageMode.Modern, null, new int[8]);
        image.Install(target);
        Assert.Equal(id, target.Symbols.InternFunctor("number", 1));
        Assert.Equal(symbols.AtomCount - 1, target.Symbols.AtomCount);
        Assert.Equal(1.5, target.Symbols.GetFloat(target.Constants[floating].Index));
        Assert.Equal(big, target.Symbols.GetBig(target.Constants[integer].Index));
        using var machine = new Machine(target);
        machine.BeginCall();
        Assert.Equal(RunResult.Success, machine.Call(id, [machine.CreateVariable()]));
        var answer = machine.Argument(0);
        Assert.Equal(CellTag.Rational, answer.Tag);
        var fraction = target.Symbols.GetRational(answer.Index);
        Assert.Equal(2, fraction.Numerator);
        Assert.Equal(3, fraction.Denominator);
    }

    [Theory]
    [InlineData(32, 1)]
    [InlineData(64, 8)]
    [InlineData(64, 9)]
    [InlineData(1024, 8)]
    [InlineData(1024, 9)]
    public void StaticIndexesMatchLinearSearchAcrossCollisionsAndRetries(int count, int chainLength)
    {
        var program = new BytecodeProgram();
        var addresses = Enumerable.Range(100, count).ToArray();
        var keys = Enumerable.Range(0, count).Select(i => Cell.Integer60(i)).ToArray();
        // Equal high and low halves cancel in the integer hash. Interleave
        // distinct colliding keys, duplicate answers and wildcards.
        const long stride = (1L << 32) + 1;
        for (var i = 0; i < chainLength; i++)
            keys[2 * i] = Cell.Integer60(stride * (1 + i % 3));
        keys[1] = ClauseIndexing.AnyKey;
        keys[17] = ClauseIndexing.AnyKey;
        keys[19] = Cell.Atom(21);
        var first = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        Cell[] callerKeys = [.. keys];
        var registered = program.StaticIndex(program.AddStaticIndex([.. addresses], callerKeys));
        Array.Fill(callerKeys, Cell.Integer60(-1));
        Array.Reverse(addresses);
        var second = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        Assert.True(first.Keys.Overlaps(second.Keys));
        Cell[] calls =
        [
            ClauseIndexing.AnyKey,
            Cell.Integer60(stride),
            Cell.Integer60(2 * stride),
            Cell.Integer60(3 * stride),
            Cell.Integer60(4 * stride),
            Cell.Integer60(21),
            Cell.Atom(21),
            Cell.Integer60(count - 1),
        ];
        foreach (var key in calls)
        {
            for (var from = 0; from <= count; from++)
            {
                var expected = ClauseIndexing.NextMatch(first.Keys, from, key);
                Assert.Equal(expected, first.NextMatch(from, key));
                Assert.Equal(expected, second.NextMatch(from, key));
                Assert.Equal(expected, registered.NextMatch(from, key));
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargeStaticIndexesHandleOnlyWildcardsOrDistinctCollidingKeys(bool wildcards)
    {
        var program = new BytecodeProgram();
        const long stride = (1L << 32) + 1;
        var addresses = Enumerable.Range(1, 64).ToArray();
        var keys = addresses.Select(i => wildcards ? ClauseIndexing.AnyKey : Cell.Integer60(i * stride)).ToArray();
        var registered = program.StaticIndex(program.AddStaticIndex(addresses, [.. keys]));
        var reload = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        foreach (var key in new[] { Cell.Integer60(63 * stride), Cell.Integer60(0) })
        {
            for (var from = 0; from <= keys.Length; from++)
            {
                var expected = ClauseIndexing.NextMatch(keys, from, key);
                Assert.Equal(expected, registered.NextMatch(from, key));
                Assert.Equal(expected, reload.NextMatch(from, key));
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    public void RepeatedKeysKeepSeparateRangesThroughExhaustion(int distinct)
    {
        var program = new BytecodeProgram();
        const int count = 1024;
        var addresses = Enumerable.Range(100, count).ToArray();
        var keys = Enumerable.Range(0, count).Select(i => Cell.Integer60(i % distinct)).ToArray();
        keys[0] = keys[37] = keys[^1] = ClauseIndexing.AnyKey;
        keys[1] = Cell.Atom(0);
        keys[^2] = Cell.Integer60(-1);
        var registered = program.StaticIndex(program.AddStaticIndex(addresses, keys));
        var reload = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        Cell[] calls = [Cell.Atom(0), Cell.Integer60(-1), Cell.Integer60(distinct), ClauseIndexing.AnyKey];
        foreach (var key in calls.Concat(Enumerable.Range(0, distinct).Select(i => Cell.Integer60(i))))
        {
            var from = 0;
            while (true)
            {
                var expected = ClauseIndexing.NextMatch(keys, from, key);
                Assert.Equal(expected, registered.NextMatch(from, key));
                Assert.Equal(expected, reload.NextMatch(from, key));
                if (expected < 0)
                    break;
                from = expected + 1;
            }
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void ReloadIndexesShareOnlyIdenticalOrderedKeysAndKeepSeparateAddresses(int count)
    {
        var program = new BytecodeProgram();
        var addresses = Enumerable.Range(100, count).ToArray();
        var keys = Enumerable.Range(0, count).Select(i => Cell.Integer60(i % 5)).ToArray();
        keys[1] = Cell.Reference(0);
        var first = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        (keys[0], keys[1]) = (keys[1], keys[0]);
        var reordered = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        (keys[0], keys[1]) = (keys[1], keys[0]);
        addresses[0] = 900;
        var next = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        Array.Clear(keys);
        Array.Clear(addresses);

        Assert.True(first.Keys.Overlaps(next.Keys));
        Assert.False(first.Keys.Overlaps(reordered.Keys));
        Assert.False(first.Addresses.Overlaps(next.Addresses));
        Assert.Equal(100, first.Addresses[0]);
        Assert.Equal(900, next.Addresses[0]);
        Assert.Equal(0, reordered.NextMatch(0, Cell.Integer60(99)));
        Assert.Equal(1, next.NextMatch(0, Cell.Integer60(99)));
        Assert.Equal(5, next.NextMatch(2, Cell.Integer60(0)));
    }

    [Fact]
    public void ReloadIndexesDoNotShareCallerOwnedKeys()
    {
        var program = new BytecodeProgram();
        var addresses = Enumerable.Range(100, 32).ToArray();
        var keys = Enumerable.Range(0, 32).Select(i => Cell.Integer60(i)).ToArray();
        program.AddStaticIndex(addresses, keys);
        var reload = program.StaticIndex(program.AddReloadIndex(addresses, keys));
        keys[0] = Cell.Reference(0);
        Assert.Equal(Cell.Integer60(0), reload.Keys[0]);
        Assert.Equal(-1, reload.NextMatch(0, Cell.Integer60(99)));
    }

    [Fact]
    public void ReloadIndexesKeepLocalOrdinalsAcrossPagesAndBucketThreshold()
    {
        var program = new BytecodeProgram();
        int[] sizes = [3, 31, 32, 33, 64, 7];
        List<(int Table, int First, int Count)> tables = [];
        for (var version = 0; version < 120; version++)
        {
            var count = sizes[version % sizes.Length];
            var first = version * 100;
            var addresses = Enumerable.Range(first, count).ToArray();
            var keys = Enumerable.Range(0, count).Select(Key).ToArray();
            tables.Add((program.AddReloadIndex(addresses, keys), first, count));
        }

        foreach (var (id, first, count) in tables)
        {
            var table = program.StaticIndex(id);
            Assert.Equal(Enumerable.Range(first, count), table.Addresses.ToArray());
            Assert.Equal(Enumerable.Range(0, count).Select(Key), table.Keys.ToArray());
            foreach (
                var key in new[]
                {
                    Cell.Reference(0),
                    Cell.Integer60(1),
                    Cell.Integer60(2),
                    Cell.Integer60(3),
                    Cell.Integer60(100),
                }
            )
            {
                var from = 0;
                for (var i = 0; i < count; i++)
                {
                    if (!key.IsReference && !Key(i).IsReference && Key(i) != key)
                        continue;
                    Assert.Equal(i, table.NextMatch(from, key));
                    if (from > 0)
                        Assert.Equal(i, table.NextAlternative(from - 1, key));
                    from = i + 1;
                }
                Assert.Equal(-1, table.NextMatch(from, key));
                Assert.Equal(-1, table.NextAlternative(from - 1, key));
            }
        }

        static Cell Key(int i) =>
            (i % 10) switch
            {
                0 => Cell.Reference(0),
                1 => Cell.Integer60(1),
                2 => Cell.Integer60(2),
                _ => Cell.Integer60(i),
            };
    }

    [Theory]
    [InlineData(1, false, RunResult.Success)]
    [InlineData(1, true, RunResult.Success)]
    [InlineData(2, false, RunResult.Success)]
    [InlineData(2, true, RunResult.Success)]
    [InlineData(3, false, RunResult.Failure)]
    [InlineData(3, true, RunResult.Failure)]
    public void BoundCompiledIndexDoesNotResolveUnusedFallbackTargets(int argument, bool aliased, RunResult expected)
    {
        var program = new BytecodeProgram();
        var first = program.Emit(OpCode.GetConstant, program.AddConstant(Cell.Integer60(1)), 0);
        program.Emit(OpCode.Stop);
        var last = program.Emit(OpCode.GetConstant, program.AddConstant(Cell.Integer60(2)), 0);
        program.Emit(OpCode.Stop);
        var index = program.AddStaticIndex([first, last], [Cell.Integer60(1), Cell.Integer60(2)]);
        // Deliberately omit fallback targets: a bound hit or miss must never read them.
        var compiled = new CompiledProgram([], [], [], 0, [index]);
        var entry = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram symbols) =>
                execution.EnterStatic(symbols.StaticIndex(0), symbols, 0, 1),
            compiled
        );
        var predicate = program.Symbols.InternFunctor("indexed", 1);
        program.DefinePredicate(predicate, entry);
        using var machine = new Machine(program);
        machine.BeginCall();
        var value = Cell.Integer60(argument);
        if (aliased)
        {
            value = machine.CreateVariable();
            Assert.True(machine.Unify(value, Cell.Integer60(argument)));
        }
        Assert.Equal(expected, machine.Call(predicate, [value]));
        Assert.False(machine.HasAlternatives);
    }

    [Fact]
    public void UnboundCompiledIndexResolvesRelocatedTargetsAndRestoresArgumentsOnRedo()
    {
        var program = new BytecodeProgram();
        var compiled = new CompiledProgram([], [], [], 3, [0]);
        var first = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram _) =>
                execution.GetConstant(Cell.Integer60(1), 0, BytecodeProgram.TopLevelReturnAddress),
            compiled
        );
        var last = program.Emit(OpCode.GetConstant, program.AddConstant(Cell.Integer60(2)), 0);
        program.Emit(OpCode.Stop);
        Assert.Equal(0, program.AddStaticIndex([first, last], [Cell.Integer60(1), Cell.Integer60(2)]));
        var alternative = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram symbols) => execution.TrustMe(symbols.Target(2)),
            compiled
        );
        compiled.SetTarget(0, first);
        compiled.SetTarget(1, alternative);
        compiled.SetTarget(2, last);
        var entry = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram symbols) =>
                execution.EnterStatic(symbols.StaticIndex(0), symbols, 0, 1),
            compiled
        );
        var predicate = program.Symbols.InternFunctor("indexed", 1);
        program.DefinePredicate(predicate, entry);
        using var machine = new Machine(program);
        machine.BeginCall();
        Assert.Equal(RunResult.Success, machine.Call(predicate, [machine.CreateVariable()]));
        Assert.Equal(Cell.Integer60(1), machine.Argument(0));
        Assert.True(machine.HasAlternatives);
        Assert.Equal(RunResult.Success, machine.Redo());
        Assert.Equal(Cell.Integer60(2), machine.Argument(0));
        Assert.False(machine.HasAlternatives);
        Assert.Equal(RunResult.Failure, machine.Redo());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexedRedoRestoresArgumentsAcrossCompiledAndBytecodeClauses(bool boundArgument)
    {
        var program = new BytecodeProgram();
        var compiled = new CompiledProgram([], [], [], 0);
        var one = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram _) =>
                execution.GetConstant(Cell.Integer60(1), 0, BytecodeProgram.TopLevelReturnAddress),
            compiled
        );
        var two = program.Emit(OpCode.GetConstant, program.AddConstant(Cell.Integer60(2)), 0);
        program.Emit(OpCode.Stop);
        var index = program.AddStaticIndex([one, two, one], [Cell.Integer60(1), Cell.Integer60(2), Cell.Integer60(1)]);
        var predicate = program.Symbols.InternFunctor("indexed", 1);
        program.DefinePredicate(predicate, program.Emit(OpCode.EnterStatic, index));

        using var machine = new Machine(program);
        machine.BeginCall();
        var argument = boundArgument ? Cell.Integer60(1) : machine.CreateVariable();
        Assert.Equal(RunResult.Success, machine.Call(predicate, [argument]));
        Assert.Equal(Cell.Integer60(1), machine.Argument(0));
        Assert.True(machine.HasAlternatives);
        if (!boundArgument)
        {
            Assert.Equal(RunResult.Success, machine.Redo());
            Assert.Equal(Cell.Integer60(2), machine.Argument(0));
            Assert.True(machine.HasAlternatives);
        }
        Assert.Equal(RunResult.Success, machine.Redo());
        Assert.Equal(Cell.Integer60(1), machine.Argument(0));
        Assert.False(machine.HasAlternatives);
        Assert.Equal(RunResult.Failure, machine.Redo());
    }

    private static BytecodeProgram NewProgram()
    {
        var program = new BytecodeProgram();
        CoreBuiltins.RegisterAll(program);
        return program;
    }

    private static int BuiltinId(BytecodeProgram program, string name, int arity)
    {
        Assert.True(program.Builtins.TryGetId(program.Symbols.InternFunctor(name, arity), out var id));
        return id;
    }

    [Fact]
    public void ProvesAFactAndReturnsToTheHost()
    {
        var program = NewProgram();
        var p = program.Symbols.InternFunctor("p", 0);

        program.DefinePredicate(p, program.CodeLength);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);
        Assert.Equal(RunResult.Success, machine.Solve(p));
    }

    [Fact]
    public void BacktracksFromAFailedClauseIntoTheNextAlternative()
    {
        var program = NewProgram();
        var p = program.Symbols.InternFunctor("p", 0);
        var fail = BuiltinId(program, "fail", 0);

        program.DefinePredicate(p, program.CodeLength);
        var alternative = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.CallBuiltin, fail, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        program.Patch(alternative, program.CodeLength);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);
        Assert.Equal(RunResult.Success, machine.Solve(p));
    }

    [Fact]
    public void FailsWhenEveryAlternativeIsExhausted()
    {
        var program = NewProgram();
        var p = program.Symbols.InternFunctor("p", 0);
        var fail = BuiltinId(program, "fail", 0);

        program.DefinePredicate(p, program.CodeLength);
        var alternative = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.CallBuiltin, fail, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        program.Patch(alternative, program.CodeLength);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.CallBuiltin, fail, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);
        Assert.Equal(RunResult.Failure, machine.Solve(p));
    }

    [Fact]
    public void CallReturnsToItsContinuation()
    {
        var program = NewProgram();
        var p = program.Symbols.InternFunctor("p", 0);
        var q = program.Symbols.InternFunctor("q", 0);
        var write = BuiltinId(program, "write", 1);
        var done = program.AddConstant(Cell.Atom(program.Symbols.InternAtom("done")));

        program.DefinePredicate(q, program.CodeLength);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        program.DefinePredicate(p, program.CodeLength);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.Call, q, 0);
        program.Emit(OpCode.PutConstant, done, 0);
        program.Emit(OpCode.CallBuiltin, write, 1);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        var output = new StringWriter();
        using var machine = new Machine(program) { Output = output };

        Assert.Equal(RunResult.Success, machine.Solve(p));
        Assert.Equal("done", output.ToString());
    }

    [Fact]
    public void HaltStopsTheRunAndReportsItsExitCode()
    {
        var program = NewProgram();
        var p = program.Symbols.InternFunctor("p", 0);
        var halt = BuiltinId(program, "halt", 1);
        var seven = program.AddConstant(Cell.Integer60(7));

        program.DefinePredicate(p, program.CodeLength);
        program.Emit(OpCode.Allocate, 0);
        program.Emit(OpCode.PutConstant, seven, 0);
        program.Emit(OpCode.CallBuiltin, halt, 1);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);

        Assert.Equal(RunResult.Halted, machine.Solve(p));
        Assert.Equal(7, machine.ExitCode);
    }

    private static (int Definitions, int EstimatedNames) MeasureValidationSignatures(
        BytecodeProgram program,
        ReadOnlySpan<int> builtins
    )
    {
        using var snapshot = new BytecodeProgram.DefinitionRanges(
            program,
            stackalloc int[BytecodeProgram.DefinitionRanges.StackCapacity]
        );
        return (snapshot.DefinitionCount, program.EstimatePredicateNameCount(builtins, snapshot));
    }

    private static (int Start, int End)[] DefinitionRanges(BytecodeProgram program)
    {
        using var snapshot = new BytecodeProgram.DefinitionRanges(
            program,
            stackalloc int[BytecodeProgram.DefinitionRanges.StackCapacity]
        );
        return CollectRanges(snapshot);
    }

    private static (int Start, int End)[] CollectRanges(BytecodeProgram.DefinitionRanges snapshot)
    {
        var ranges = new List<(int, int)>();
        foreach (var range in snapshot)
            ranges.Add(range);
        return ranges.ToArray();
    }

    [Fact]
    public void ValidationCountsSharedNamesAcrossBuiltinsAndDefinitions()
    {
        var program = new BytecodeProgram();
        var symbols = program.Symbols;
        var first = symbols.InternFunctor("shared", 1);
        symbols.InternFunctor("unused", 1);
        var last = symbols.InternFunctor("other", 0);
        Assert.Equal((0, 0), MeasureValidationSignatures(program, []));

        program.Builtins.Register("other", 0, static _ => true);
        program.Builtins.Register("shared", 1, static _ => true);
        program.Builtins.Register("shared", 1, static _ => false);
        program.DefinePredicate(first, BytecodeProgram.TopLevelReturnAddress);
        program.DefinePredicate(symbols.InternFunctor("shared", 2), BytecodeProgram.TopLevelReturnAddress);
        var extra = symbols.InternFunctor("extra", 1);
        program.DefinePredicate(extra, BytecodeProgram.TopLevelReturnAddress);
        var builtins = new int[program.Builtins.DistinctFunctorCount];
        program.Builtins.CopySortedFunctors(builtins);
        Assert.Equal(new[] { first, last }, builtins);
        Assert.Equal((3, 3), MeasureValidationSignatures(program, builtins));

        program.RemoveStaticDefinition(extra);
        Assert.Equal((2, 2), MeasureValidationSignatures(program, builtins));

        program.RemoveStaticDefinition(first);
        Assert.Equal((1, 2), MeasureValidationSignatures(program, builtins));
    }

    [Fact]
    public void ValidationNeverMergesDifferentNamesWhenTheSameBitIsReused()
    {
        var program = new BytecodeProgram();
        var symbols = program.Symbols;
        // Two full passes through the name bitmap, with a different name at each position.
        for (var i = 0; i < 8192; i++)
            program.DefinePredicate(symbols.InternFunctor($"p_{i}", 1), BytecodeProgram.TopLevelReturnAddress);

        Assert.Equal((8192, 8192), MeasureValidationSignatures(program, []));
        program.DefinePredicate(symbols.InternFunctor("p_0", 2), BytecodeProgram.TopLevelReturnAddress);
        var measured = MeasureValidationSignatures(program, []);
        Assert.Equal(8193, measured.Definitions);
        Assert.InRange(measured.EstimatedNames, 8192, 8193);
    }

    [Fact]
    public void PredicateScanSkipsGapsAndRemovedDefinitionsInFunctorOrder()
    {
        var program = new BytecodeProgram();
        var symbols = program.Symbols;
        Assert.Empty(DefinitionRanges(program));

        var first = symbols.InternFunctor("first", 1);
        program.DefinePredicate(first, BytecodeProgram.TopLevelReturnAddress);
        var removed = symbols.InternFunctor("removed", 1);
        program.DefinePredicate(removed, BytecodeProgram.TopLevelReturnAddress);
        for (var i = 0; i < 4096; i++)
            symbols.InternFunctor($"unused_{i}", 1);
        var last = symbols.InternFunctor("last", 1);
        program.DeclareDynamic(last);

        Assert.Equal(new[] { (first, removed + 1), (last, last + 1) }, DefinitionRanges(program));
        program.RemoveStaticDefinition(removed);
        Assert.Equal((2, 2), MeasureValidationSignatures(program, []));
        Assert.Equal(new[] { (first, first + 1), (last, last + 1) }, DefinitionRanges(program));
        Assert.True(program.AbolishDynamic(last));
        Assert.Equal(new[] { (first, first + 1) }, DefinitionRanges(program));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ValidationReplaysMixedRangesWhenTheNextRunDoesNotFit(int capacity)
    {
        var program = new BytecodeProgram();
        var symbols = program.Symbols;
        var first = symbols.ListFunctor;
        program.DefinePredicate(first, BytecodeProgram.TopLevelReturnAddress);
        symbols.InternFunctor("gap", 0);
        var pair = symbols.InternFunctor("pair", 1);
        program.DefinePredicate(pair, BytecodeProgram.TopLevelReturnAddress);
        program.DefinePredicate(symbols.InternFunctor("pair", 2), BytecodeProgram.TopLevelReturnAddress);
        symbols.InternFunctor("gap", 1);
        var last = symbols.InternFunctor("last", 0);
        program.DeclareDynamic(last);

        // A two-word range must stay together even with one slot left.
        using var snapshot = new BytecodeProgram.DefinitionRanges(program, stackalloc int[capacity]);
        Assert.Equal(4, snapshot.DefinitionCount);
        Assert.Equal(3, program.EstimatePredicateNameCount([], snapshot));
        Assert.Equal(new[] { (first, first + 1), (pair, pair + 2), (last, last + 1) }, CollectRanges(snapshot));
    }

    [Theory]
    [InlineData(0b11111)]
    [InlineData(0b10101)]
    [InlineData(0b01010)]
    [InlineData(0b00000)]
    public void ValidationSkipsUnusedWordsAtTheEndsOfPooledBlocks(int shortBlocks)
    {
        var program = new BytecodeProgram();
        var expected = new List<(int, int)>();

        // Start directly in the pool. Fill each block exactly or leave one
        // word free, then start the next block with a two-word run.
        for (var block = 0; block < 5; block++)
        {
            var capacity = 16 << block;
            var unused = (shortBlocks >> block) & 1;
            var used = block == 0 ? 0 : 2;
            for (var i = used; i < capacity - unused; i++)
                AddRun(1);
            AddRun(2);
        }

        using var snapshot = new BytecodeProgram.DefinitionRanges(program, []);
        Assert.Equal(expected.Count + 5, snapshot.DefinitionCount);
        Assert.Equal(expected.Count, program.EstimatePredicateNameCount([], snapshot));
        Assert.Equal(expected, CollectRanges(snapshot));

        void AddRun(int length)
        {
            var name = $"p_{expected.Count}";
            program.Symbols.InternFunctor(name, 0);
            var first = program.Symbols.InternFunctor(name, 1);
            program.DefinePredicate(first, BytecodeProgram.TopLevelReturnAddress);
            if (length == 2)
                program.DefinePredicate(program.Symbols.InternFunctor(name, 2), BytecodeProgram.TopLevelReturnAddress);
            expected.Add((first, first + length));
        }
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(72)]
    [InlineData(73)]
    [InlineData(80)]
    [InlineData(81)]
    [InlineData(257)]
    public void ValidationRetainsEveryRangeAcrossBufferGrowth(int count)
    {
        var program = new BytecodeProgram();
        var expected = new (int, int)[count];
        for (var i = 0; i < count; i++)
        {
            program.Symbols.InternFunctor($"unused_{i}", 1);
            var first = program.Symbols.InternFunctor($"p_{i}", 1);
            program.DefinePredicate(first, BytecodeProgram.TopLevelReturnAddress);
            program.DefinePredicate(program.Symbols.InternFunctor($"p_{i}", 2), BytecodeProgram.TopLevelReturnAddress);
            expected[i] = (first, first + 2);
        }

        Assert.Equal(expected, DefinitionRanges(program));
        Assert.Equal((2 * count, count), MeasureValidationSignatures(program, []));
    }

    [Fact]
    public void ExecuteTracksMissingCompiledAndBytecodeDefinitionsAcrossTableGrowth()
    {
        var program = new BytecodeProgram();
        program.Flags.Unknown = UnknownProcedureAction.Fail;
        using var machine = new Machine(program);
        for (var i = 0; i < 128; i++)
            program.Symbols.InternFunctor($"padding{i}", 0);
        var target = program.Symbols.InternFunctor("target", 0);
        var caller = program.Emit(OpCode.Execute, target, 0);
        Assert.Equal(0, MeasureValidationSignatures(program, []).Definitions);
        Assert.Equal(RunResult.Failure, machine.Run(caller));

        // Compiled targets also have negative addresses. Only the undefined sentinel means missing.
        var compiled = program.RegisterCompiledBlock(
            static (ref Machine.CompiledExecution execution, CompiledProgram _) => execution.Proceed(),
            new CompiledProgram([], [], [], 0)
        );
        program.DefinePredicate(target, compiled);
        Assert.Equal((1, 1), MeasureValidationSignatures(program, []));
        Assert.Equal(new[] { (target, target + 1) }, DefinitionRanges(program));
        Assert.Equal(RunResult.Success, machine.Run(caller));
        program.DefinePredicate(target, program.Emit(OpCode.Fail));
        Assert.Equal(RunResult.Failure, machine.Run(caller));
        program.DefinePredicate(target, program.Emit(OpCode.Proceed));
        Assert.Equal(1, MeasureValidationSignatures(program, []).Definitions);
        Assert.Equal(RunResult.Success, machine.Run(caller));

        program.RemoveStaticDefinition(target);
        Assert.Equal(0, MeasureValidationSignatures(program, []).Definitions);
        Assert.Equal(RunResult.Failure, machine.Run(caller));
        Assert.Equal(-1, program.EntryPointOf(-1));
        Assert.Equal(-1, program.EntryPointOf(int.MaxValue));
    }

    [Fact]
    public void CallingAnUndefinedPredicateRaisesAnExistenceError()
    {
        var program = NewProgram();
        var missing = program.Symbols.InternFunctor("missing", 2);

        var exception = Assert.Throws<PrologException>(() => new Machine(program).Solve(missing));

        Assert.Contains("existence_error(procedure, missing/2)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OccursCheckRejectsADirectCycleAndRestoresTheVariable()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var variable = machine.CreateVariable();
        var recursive = machine.CreateStructure(program.Symbols.InternFunctor("f", 1), [variable]);

        Assert.False(machine.UnifyWithOccursCheck(variable, recursive));
        Assert.Equal(variable, machine.Dereference(variable));
    }

    [Fact]
    public void OccursCheckRetainsFiniteBindings()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var variable = machine.CreateVariable();
        var value = machine.CreateStructure(program.Symbols.InternFunctor("point", 2), [Cell.Integer60(2), Cell.Integer60(3)]);

        Assert.True(machine.UnifyWithOccursCheck(variable, value));
        Assert.Equal(value, machine.Dereference(variable));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OccursCheckHandlesHeapGrowthBeforeAndAfterItsFirstUse(bool checkBeforeGrowth)
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var functor = program.Symbols.InternFunctor("f", 1);
        var earlyVariable = machine.CreateVariable();
        var earlyTerm = machine.CreateStructure(functor, [earlyVariable]);
        if (checkBeforeGrowth)
        {
            Assert.False(machine.UnifyWithOccursCheck(earlyVariable, earlyTerm));
        }

        // Cross the initial heap capacity before constructing the terms to inspect.
        for (var i = 0; i < 70_000; i++)
        {
            machine.CreateVariable();
        }

        var variable = machine.CreateVariable();
        var recursive = machine.CreateStructure(functor, [variable]);
        Assert.False(machine.UnifyWithOccursCheck(variable, recursive));
        Assert.Equal(variable, machine.Dereference(variable));

        // A later traversal must revisit both old and new heap addresses under a fresh epoch.
        Assert.False(machine.UnifyWithOccursCheck(earlyVariable, earlyTerm));
        Assert.Equal(earlyVariable, machine.Dereference(earlyVariable));
        Assert.True(machine.Unify(variable, recursive));
        var independent = machine.CreateVariable();
        Assert.True(machine.UnifyWithOccursCheck(independent, recursive));
        Assert.Equal(recursive, machine.Dereference(independent));
    }

    [Fact]
    public void DeepUnificationPreservesPendingPairsAcrossGrowthAndRollsBackOnMismatch()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var pair = program.Symbols.InternFunctor("pair", 2);
        var left = Cell.Integer60(0);
        var right = left;
        var variables = new Cell[256];
        for (var i = 0; i < variables.Length; i++)
        {
            variables[i] = machine.CreateVariable();
            left = machine.CreateStructure(pair, [left, variables[i]]);
            right = machine.CreateStructure(pair, [right, Cell.Integer60(i + 1)]);
        }

        // The outer mismatch runs after every pending pair has bound its variable.
        var mismatchLeft = machine.CreateStructure(pair, [left, Cell.Integer60(0)]);
        var mismatchRight = machine.CreateStructure(pair, [right, Cell.Integer60(1)]);
        Assert.False(machine.UnifyWithOccursCheck(mismatchLeft, mismatchRight));
        Assert.Equal(0, machine.TrailMark);
        Assert.All(variables, variable => Assert.Equal(variable, machine.Dereference(variable)));

        Assert.True(machine.Unify(left, right));
        for (var i = 0; i < variables.Length; i++)
        {
            Assert.Equal(Cell.Integer60(i + 1), machine.Dereference(variables[i]));
        }
    }

    [Fact]
    public void FirstDeepOccursCheckRollsBackEarlierBindingsAndReusesItsStack()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var pair = program.Symbols.InternFunctor("pair", 2);
        var first = machine.CreateVariable();
        var second = machine.CreateVariable();
        var nested = second;
        // Each descent leaves another argument pending on the traversal stack.
        for (var i = 0; i < 512; i++)
            nested = machine.CreateStructure(pair, [nested, Cell.Integer60(i)]);

        var left = machine.CreateStructure(pair, [first, second]);
        var right = machine.CreateStructure(pair, [Cell.Integer60(1), nested]);
        Assert.False(machine.UnifyWithOccursCheck(left, right));
        Assert.Equal(first, machine.Dereference(first));
        Assert.Equal(second, machine.Dereference(second));
        Assert.True(machine.UnifyWithOccursCheck(first, nested));
        Assert.False(machine.UnifyWithOccursCheck(second, first));
        Assert.Equal(second, machine.Dereference(second));
    }

    [Fact]
    public void FirstHeapReservationCanMaterializeMoreThanTheInitialCapacity()
    {
        using var machine = new Machine(NewProgram());
        var cells = new Cell[70_000];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i] = Cell.Integer60(i);
        }

        var buffer = TermBuffer.FromCells(cells);
        var origin = buffer.Materialize(machine);
        Assert.Equal(0, origin);
        var variable = machine.CreateVariable();
        Assert.True(machine.Unify(variable, machine.HeapAt(origin + cells.Length - 1)));
        Assert.Equal(cells[0], machine.HeapAt(origin));
        Assert.Equal(cells[^1], machine.Dereference(variable));
    }

    [Fact]
    public void OccursCheckRestoresBindingsAfterALaterMismatch()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var variable = machine.CreateVariable();
        var pair = program.Symbols.InternFunctor("pair", 2);
        var left = machine.CreateStructure(pair, [variable, variable]);
        var right = machine.CreateStructure(
            pair,
            [Cell.Atom(program.Symbols.InternAtom("a")), Cell.Atom(program.Symbols.InternAtom("b"))]
        );

        Assert.False(machine.UnifyWithOccursCheck(left, right));
        Assert.Equal(variable, machine.Dereference(variable));
    }

    [Fact]
    public void OccursCheckTerminatesWhenTheCandidateContainsAnExistingCycle()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var cyclicVariable = machine.CreateVariable();
        var cyclicTerm = machine.CreateStructure(program.Symbols.InternFunctor("cycle", 1), [cyclicVariable]);
        Assert.True(machine.Unify(cyclicVariable, cyclicTerm));

        var variable = machine.CreateVariable();
        var wrapper = machine.CreateStructure(program.Symbols.InternFunctor("wrapper", 1), [cyclicTerm]);

        Assert.True(machine.UnifyWithOccursCheck(variable, wrapper));
        Assert.Equal(wrapper, machine.Dereference(variable));
    }

    [Fact]
    public void OrdinaryUnificationTerminatesWhenCyclicIntermediateBindingsPrecedeAMismatch()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var a = program.Symbols.InternFunctor("a", 1);
        var f = program.Symbols.InternFunctor("f", 4);
        var x = machine.CreateVariable();
        var y = machine.CreateVariable();
        var left = machine.CreateStructure(f, [x, y, x, Cell.Integer60(1)]);
        var right = machine.CreateStructure(
            f,
            [machine.CreateStructure(a, [x]), machine.CreateStructure(a, [y]), y, Cell.Integer60(2)]
        );

        Assert.False(machine.Unify(left, right));
    }

    [Fact]
    public void TermIdentityTerminatesForEquivalentRationalTreesWithDifferentPeriods()
    {
        var program = NewProgram();
        using var machine = new Machine(program);
        var shortTail = machine.CreateVariable();
        var shortCycle = machine.CreateList([Cell.Integer60(1), Cell.Integer60(2), Cell.Integer60(3)], shortTail);
        Assert.True(machine.Unify(shortTail, shortCycle));

        var longTail = machine.CreateVariable();
        var longCycle = machine.CreateList(
            [Cell.Integer60(1), Cell.Integer60(2), Cell.Integer60(3), Cell.Integer60(1), Cell.Integer60(2), Cell.Integer60(3)],
            longTail
        );
        Assert.True(machine.Unify(longTail, longCycle));

        Assert.True(TermOrder.AreIdentical(machine, shortCycle, longCycle));
    }

    [Fact]
    public void ProgramDistinguishesUserPredicatesFromBuiltinsAndInternalBytecode()
    {
        var program = NewProgram();
        var user = program.Symbols.InternFunctor("user_predicate", 0);
        var write = program.Symbols.InternFunctor("write", 1);
        var catchFunctor = program.Symbols.InternFunctor("catch", 3);

        program.DefinePredicate(user, program.CodeLength);

        Assert.True(program.IsUserPredicate(user));
        Assert.False(program.IsUserPredicate(write));
        Assert.False(program.IsUserPredicate(catchFunctor));
    }

    [Fact]
    public void AbolishingADynamicPredicateRemovesEveryAlias()
    {
        var program = NewProgram();
        var target = program.Symbols.InternFunctor("module:entry", 1);
        var alias = program.Symbols.InternFunctor("entry", 1);
        program.DeclareDynamic(target);
        Assert.True(program.AliasPredicate(alias, target));

        Assert.True(program.AbolishDynamic(alias));
        Assert.False(program.IsDefined(target));
        Assert.False(program.IsDefined(alias));
        Assert.False(program.IsUserPredicate(target));
        Assert.False(program.IsUserPredicate(alias));
    }

    [Theory]
    [InlineData("solve")]
    [InlineData("run")]
    [InlineData("begin")]
    [InlineData("call")]
    [InlineData("redo")]
    public void PublicExecutionEntriesRejectReentrancyBeforeMutation(string operation)
    {
        var program = NewProgram();
        var predicate = program.Symbols.InternFunctor("outer", 1);
        var item = program.Symbols.InternFunctor("item", 1);
        var entry = 0;
        var builtin = program.Builtins.Register(
            "reenter",
            1,
            machine =>
            {
                var before = machine.Argument(0);
                var header = machine.HeapAt(before.Index);

                Assert.Throws<InvalidOperationException>(() =>
                {
                    switch (operation)
                    {
                        case "solve":
                            machine.Solve(predicate);
                            break;
                        case "run":
                            machine.Run(entry);
                            break;
                        case "begin":
                            machine.BeginCall();
                            break;
                        case "call":
                            machine.Call(predicate, [Cell.Atom(program.Symbols.InternAtom("replacement"))]);
                            break;
                        case "redo":
                            machine.Redo();
                            break;
                    }
                });

                Assert.True(machine.IsRunning);
                Assert.Equal(before, machine.Argument(0));
                Assert.Equal(header, machine.HeapAt(before.Index));
                return true;
            }
        );

        entry = program.CodeLength;
        program.DefinePredicate(predicate, entry);
        program.Emit(OpCode.CallBuiltin, builtin, 1);
        program.Emit(OpCode.Stop);

        using var machine = new Machine(program);
        machine.BeginCall();
        var original = machine.CreateStructure(item, [Cell.Atom(program.Symbols.InternAtom("original"))]);
        Assert.Equal(RunResult.Success, machine.Call(predicate, [original]));
    }

    [Theory]
    [InlineData(UnknownProcedureAction.Fail)]
    [InlineData(UnknownProcedureAction.Error)]
    public void FailedSolveLookupDiscardsThePreviousResumableGoal(UnknownProcedureAction unknown)
    {
        var program = NewProgram();
        program.Flags.Unknown = unknown;
        var predicate = program.Symbols.InternFunctor("choice", 0);
        var missing = program.Symbols.InternFunctor("missing", 0);

        program.DefinePredicate(predicate, program.CodeLength);
        var alternative = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.Stop);
        program.Patch(alternative, program.CodeLength);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.Stop);

        using var machine = new Machine(program);
        Assert.Equal(RunResult.Success, machine.Solve(predicate));
        Assert.True(machine.HasAlternatives);

        if (unknown == UnknownProcedureAction.Fail)
        {
            Assert.Equal(RunResult.Failure, machine.Solve(missing));
        }
        else
        {
            Assert.Throws<PrologException>(() => machine.Solve(missing));
        }

        Assert.False(machine.HasAlternatives);
        Assert.Equal(RunResult.Failure, machine.Redo());
    }
}
