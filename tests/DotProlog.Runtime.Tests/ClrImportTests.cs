namespace DotProlog.Runtime.Tests;

public sealed class ClrImportTests
{
    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(Cell.MinInteger - 1)]
    [InlineData(Cell.MinInteger)]
    [InlineData(Cell.MaxInteger)]
    [InlineData(Cell.MaxInteger + 1)]
    [InlineData(long.MaxValue)]
    public void IntegerResultsRoundTripAcrossTheTaggedCellBoundary(long value)
    {
        using var machine = new Machine(new BytecodeProgram());
        machine.SetArgument(0, machine.CreateVariable());
        var context = new ClrImportContext(machine);
        Assert.True(context.Unify(0, value));
        Assert.Equal(value, context.ReadInt64(0));
        Assert.Equal(Cell.FitsInteger(value) ? CellTag.Integer : CellTag.BigInteger, machine.Argument(0).Tag);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void NarrowIntegersAreRangeCheckedBeforeConversion(int endpoint)
    {
        using var machine = new Machine(new BytecodeProgram());
        machine.SetArgument(0, Cell.Integer60(endpoint));
        Assert.Equal(endpoint, new ClrImportContext(machine).ReadInt32(0));
        machine.SetArgument(0, Cell.Integer60((long)endpoint + Math.Sign(endpoint)));
        var error = Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadInt32(0));
        Assert.True(error.HasBall);
        Assert.Equal("representation_error(int32)", error.Message);
    }

    [Fact]
    public void RecordFieldsFollowTermOrderAndDereferenceBindings()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        var units = machine.CreateVariable();
        var item = context.WriteRecord("item", [context.WriteAtom("apple"), units]);
        Assert.True(machine.Unify(units, context.WriteInteger(42)));
        var input = machine.CreateVariable();
        Assert.True(machine.Unify(input, item));
        Span<Cell> fields = stackalloc Cell[2];
        context.ReadRecord(input, "item", fields);
        Assert.Equal("apple", context.ReadAtom(fields[0]));
        Assert.Equal(42, context.ReadInt32(fields[1]));
    }

    [Fact]
    public void RecordShapeIsCheckedBeforeReadingFields()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        Assert.Equal("instantiation_error", ReadError(machine.CreateVariable()));
        Assert.Equal("type_error(compound, apple)", ReadError(context.WriteAtom("apple")));
        Assert.StartsWith(
            "domain_error(item/2,",
            ReadError(context.WriteRecord("item", [machine.CreateVariable()])),
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            "domain_error(item/2,",
            ReadError(context.WriteRecord("other", [context.WriteInteger(1), context.WriteInteger(2)])),
            StringComparison.Ordinal
        );

        string ReadError(Cell term)
        {
            var error = Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadRecord(term, "item", new Cell[2]));
            Assert.True(error.HasBall);
            return error.Message;
        }
    }

    [Fact]
    public void InvalidInputsAndResultsRaiseCatchableErrors()
    {
        using var machine = new Machine(new BytecodeProgram());
        machine.SetArgument(0, Cell.Big(machine.Symbols.InternBig(System.Numerics.BigInteger.One << 63)));
        var overflow = Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadInt64(0));
        Assert.Equal("representation_error(int64)", overflow.Message);
        machine.SetArgument(0, Cell.Atom(machine.Symbols.InternAtom("maybe")));
        var domain = Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadBoolean(0));
        Assert.Equal("domain_error(boolean, maybe)", domain.Message);
        var nan = Assert.Throws<PrologException>(() => new ClrImportContext(machine).Unify(0, double.NaN));
        Assert.Equal("evaluation_error(undefined)", nan.Message);
        Assert.True(overflow.HasBall && domain.HasBall && nan.HasBall);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("α🍎\0梨")]
    public void AtomAndStringKeepDistinctTagsForTheSameText(string text)
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        var atom = context.WriteAtom(text);
        var str = context.WriteString(text);
        Assert.Equal(text, context.ReadAtom(atom));
        Assert.Equal(text, context.ReadString(str));
        Assert.False(machine.Unify(atom, str));
        Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadAtom(str));
        Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadString(atom));
    }

    [Fact]
    public void NestedListsAreCopiedInOrderEvenWhenTheHeapGrows()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        int[][] rows =
        [
            [],
            Enumerable.Range(0, 40000).ToArray(),
            [-1],
        ];
        var term = context.WriteList<int[]>(rows, static (c, row) => c.WriteList(row, static (w, n) => w.WriteInteger(n)));
        var copy = context.ReadArray(term, static (c, row) => c.ReadArray(row, static (r, n) => r.ReadInt32(n)));
        Assert.Equal(rows, copy);
        copy[1][0] = 123;
        Assert.Equal(0, rows[1][0]);
        Assert.Equal(0, context.ReadArray(term, static (c, row) => c.ReadArray(row, static (r, n) => r.ReadInt32(n)))[1][0]);
    }

    [Fact]
    public void RejectsOpenImproperAndCyclicListsAndUnboundElements()
    {
        using var machine = new Machine(new BytecodeProgram());
        var tail = machine.CreateVariable();
        var list = machine.CreateList([Cell.Integer60(1)], tail);
        var improper = machine.CreateList([tail], Cell.Integer60(2));
        var openElement = machine.CreateList([tail], Cell.Atom(machine.Symbols.EmptyList));
        Assert.Equal("instantiation_error", ReadError(list));
        Assert.Equal("instantiation_error", ReadError(openElement));
        Assert.StartsWith("type_error(list,", ReadError(improper), StringComparison.Ordinal);
        Assert.True(machine.Unify(tail, list));
        Assert.StartsWith("type_error(list,", ReadError(list), StringComparison.Ordinal);

        string ReadError(Cell term)
        {
            var error = Assert.Throws<PrologException>(() =>
                new ClrImportContext(machine).ReadArray(term, static (c, n) => c.ReadInt32(n))
            );
            Assert.True(error.HasBall);
            return error.Message;
        }
    }

    [Fact]
    public void NullResultsAndProviderCollectionFailuresRaiseSystemErrors()
    {
        using var machine = new Machine(new BytecodeProgram());
        AssertSystemError(() => new ClrImportContext(machine).WriteString(null));
        AssertSystemError(() => new ClrImportContext(machine).WriteAtom(null));
        AssertSystemError(() => new ClrImportContext(machine).WriteList<int>(null, static (c, n) => c.WriteInteger(n)));
        AssertSystemError(() => new ClrImportContext(machine).WriteList<string?>([null], static (c, s) => c.WriteString(s)));
        AssertSystemError(() =>
            new ClrImportContext(machine).WriteList(new BrokenList(true), static (c, n) => c.WriteInteger(n))
        );
        AssertSystemError(() =>
            new ClrImportContext(machine).WriteList(new BrokenList(false), static (c, n) => c.WriteInteger(n))
        );
        var nan = Assert.Throws<PrologException>(() =>
            new ClrImportContext(machine).WriteList<double>([double.NaN], static (c, n) => c.WriteDouble(n))
        );
        Assert.Equal("evaluation_error(undefined)", nan.Message);

        static void AssertSystemError(Action action)
        {
            var error = Assert.Throws<PrologException>(action);
            Assert.True(error.HasBall);
            Assert.Equal("system_error", error.Message);
        }
    }

    private sealed class BrokenList(bool failCount) : IReadOnlyList<int>
    {
        public int Count => failCount ? throw new InvalidOperationException() : 1;
        public int this[int index] => throw new InvalidOperationException();

        public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ConflictsDoNotPartiallyInstallOrOverwriteImports()
    {
        var program = new BytecodeProgram();
        var registry = program.Builtins;
        var original = registry.Register("taken", 1, static _ => true);
        Assert.Throws<InvalidOperationException>(() =>
            registry.RegisterImports([("fresh", 1, static _ => true), ("taken", 1, static _ => false)])
        );
        Assert.False(registry.TryGetId(program.Symbols.InternFunctor("fresh", 1), out _));
        Assert.True(registry.TryGetId(program.Symbols.InternFunctor("taken", 1), out var current));
        Assert.Equal(original, current);
    }

    [Fact]
    public void SameAdapterCanBeInstalledTwiceButCannotReplaceAProgramDefinition()
    {
        var program = new BytecodeProgram();
        var registry = program.Builtins;
        PrologBuiltin adapter = static _ => true;
        registry.RegisterImports([("same", 1, adapter)]);
        registry.RegisterImports([("same", 1, adapter)]);
        Assert.Equal(program.Symbols.InternFunctor("same", 1), Assert.Single(registry.RegisteredFunctors));
        program.DefinePredicate(program.Symbols.InternFunctor("defined", 1), 0);
        Assert.Throws<InvalidOperationException>(() => registry.RegisterImports([("defined", 1, adapter)]));
    }
}
