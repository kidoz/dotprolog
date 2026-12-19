namespace DotProlog.Runtime.Tests;

/// <summary>Safe array growth arithmetic and machine resource-limit enforcement.</summary>
public sealed class MachineLimitsTests
{
    [Fact]
    public void NextCapacityDoublesWithinLimitAndClampsToLimit()
    {
        Assert.Equal(131_072, MachineLimits.NextCapacity(65_536, 65_537, Array.MaxLength));
        Assert.Equal(1_000_000, MachineLimits.NextCapacity(700_000, 700_001, 1_000_000));
        Assert.Equal(700_000, MachineLimits.NextCapacity(65_536, 700_000, 1_000_000));
        Assert.Equal(1, MachineLimits.NextCapacity(0, 1, 16));
    }

    [Fact]
    public void NextCapacityNearIntMaxValueClampsToArrayMaxLengthWithoutOverflowing()
    {
        const int half = 1 << 30;

        // Doubling 2^30 overflows signed 32-bit arithmetic; NextCapacity must jump straight to
        // Array.MaxLength instead of wrapping negative and copying quadratically.
        Assert.Equal(Array.MaxLength, MachineLimits.NextCapacity(half, (long)half + 1, Array.MaxLength));
        Assert.Equal(Array.MaxLength, MachineLimits.NextCapacity(half, (long)half + 1, int.MaxValue));
        Assert.Equal(-1, MachineLimits.NextCapacity(Array.MaxLength, (long)Array.MaxLength + 1, Array.MaxLength));
        Assert.Equal(-1, MachineLimits.NextCapacity(half, (long)int.MaxValue + 10, int.MaxValue));
        Assert.Equal(-1, MachineLimits.NextCapacity(65_536, -1, Array.MaxLength));
    }

    [Fact]
    public void NextCapacityReturnsNegativeOneWhenRequestExceedsConfiguredLimit()
    {
        Assert.Equal(-1, MachineLimits.NextCapacity(1_000_000, 1_000_001, 1_000_000));
        Assert.Equal(-1, MachineLimits.NextCapacity(65_536, 1_001, 1_000));
        Assert.Equal(-1, MachineLimits.NextCapacity(16, 1, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveLimitsAreRejected(int badValue)
    {
        using var machine = new Machine(new BytecodeProgram());

        Assert.Throws<ArgumentOutOfRangeException>(() => machine.Limits = new MachineLimits { MaxHeapCells = badValue });
        Assert.Throws<ArgumentOutOfRangeException>(() => machine.Limits = new MachineLimits { MaxStackCells = badValue });
        Assert.Throws<ArgumentOutOfRangeException>(() => machine.Limits = new MachineLimits { MaxTrailEntries = badValue });
        Assert.Throws<ArgumentOutOfRangeException>(() => machine.Limits = new MachineLimits { MaxChoicePoints = badValue });
        Assert.Throws<ArgumentNullException>(() => machine.Limits = null!);
    }

    [Fact]
    public void LimitsCannotBeChangedWhileAHostCallIsActive()
    {
        var program = new BytecodeProgram();
        var item = program.Symbols.InternFunctor("item", 1);
        var entry = program.CodeLength;
        var second = entry + 12;
        var a = program.AddConstant(Cell.Atom(program.Symbols.InternAtom("a")));
        var b = program.AddConstant(Cell.Atom(program.Symbols.InternAtom("b")));
        var patch = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.GetConstant, a, 0);
        program.Emit(OpCode.Proceed);
        second = program.CodeLength;
        program.Patch(patch, second);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.GetConstant, b, 0);
        program.Emit(OpCode.Proceed);
        program.DefinePredicate(item, entry);

        using var machine = new Machine(program);
        var host = new PrologHost(machine);
        var predicate = host.Bind("item", 1);

        using var solutions = host.CallAll(predicate, PrologInput.Output).GetEnumerator();
        Assert.True(solutions.MoveNext());

        Assert.Throws<InvalidOperationException>(() => machine.Limits = new MachineLimits { MaxHeapCells = 10_000 });
    }

    [Fact]
    public void HeapLimitBelowInitialBackingArrayRaisesADetachedResourceErrorWithoutRecursing()
    {
        using var machine = new Machine(new BytecodeProgram()) { Limits = new MachineLimits { MaxHeapCells = 4 } };

        machine.BeginCall();
        _ = machine.CreateVariable();
        _ = machine.CreateVariable();
        _ = machine.CreateVariable();
        _ = machine.CreateVariable();

        var error = Assert.Throws<PrologException>(() => machine.CreateVariable());
        Assert.True(error.HasBall);
        Assert.Equal("resource_error(memory)", error.Message);
    }

    [Theory]
    [InlineData(true, 300)]
    [InlineData(true, 5000)]
    [InlineData(false, 10_000)]
    public void HeapGrowthHonorsLimitsBetweenCapacities(bool forSourceValidation, int limit)
    {
        using var machine = new Machine(new BytecodeProgram(), forSourceValidation)
        {
            Limits = new MachineLimits { MaxHeapCells = limit },
        };
        var first = machine.CreateVariable();
        for (var i = 1; i < limit; i++)
            machine.CreateVariable();

        Assert.Equal(first, machine.HeapAt(first.Index));
        var error = Assert.Throws<PrologException>(() => machine.CreateVariable());
        Assert.Equal("resource_error(memory)", error.Message);
    }
}
