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
    public void BytecodeGrowthPreservesASplitJumpAndRejoinsPowerOfTwoCapacities()
    {
        var program = new BytecodeProgram(PrologLanguageMode.Modern, null, new int[63]);
        while (program.CodeLength < 62)
            program.Emit(OpCode.Fail);

        // The opcode occupies the last slot and its operand triggers the first resize.
        var entry = program.Emit(OpCode.Jump, 0);
        var grown = program.Code;
        while (program.CodeLength < 127)
            program.Emit(OpCode.Fail);
        var target = program.Emit(OpCode.Proceed);
        program.Patch(entry + 1, target);

        Assert.Same(grown, program.Code);
        using var machine = new Machine(program);
        Assert.Equal(RunResult.Success, machine.Run(entry));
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

    [Theory]
    [InlineData(2)]
    [InlineData(513)]
    [InlineData(8193)]
    public void RejectedFirstReservationLeavesTheHeapEmpty(int count)
    {
        using var machine = new Machine(new BytecodeProgram()) { Limits = new MachineLimits { MaxHeapCells = count - 1 } };
        var buffer = TermBuffer.FromCells(Enumerable.Repeat(Cell.Integer60(42), count).ToArray());

        var error = Assert.Throws<PrologException>(() => buffer.Materialize(machine));
        Assert.True(error.HasBall);
        Assert.Equal("resource_error(memory)", error.Message);

        machine.Limits = new MachineLimits { MaxHeapCells = count };
        Assert.Equal(0, buffer.Materialize(machine));
        Assert.Equal(Cell.Integer60(42), machine.HeapAt(count - 1));
        Assert.Throws<PrologException>(() => machine.CreateVariable());
    }

    [Fact]
    public void FullHeapRaisesADetachedResourceErrorWithoutRecursing()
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
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(257)]
    [InlineData(1025)]
    [InlineData(8193)]
    public void StackGrowthPreservesADeallocatedFrameProtectedByAnAlternative(int required)
    {
        var program = new BytecodeProgram();
        var saved = program.AddConstant(Cell.Integer60(42));
        var other = program.AddConstant(Cell.Integer60(7));
        var entry = program.Emit(OpCode.Allocate, 1);
        program.Emit(OpCode.PutConstant, saved, 0);
        program.Emit(OpCode.GetVariable, 0, 0);
        var retry = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.Deallocate);

        // The first frame still occupies five cells. The next frame needs its own
        // four-cell header even though deallocation lowered the stack top to zero.
        program.Emit(OpCode.Allocate, required - 5 - 4);
        program.Emit(OpCode.PutConstant, other, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);
        program.Patch(retry, program.CodeLength);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.PutValue, 0, 0);
        program.Emit(OpCode.Deallocate);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);
        AssertLimitAndReset();
        machine.Limits = new MachineLimits { MaxStackCells = required };
        Assert.Equal(RunResult.Success, machine.Run(entry));
        Assert.Equal(Cell.Integer60(7), machine.Argument(0));
        Assert.Equal(RunResult.Success, machine.Redo());
        Assert.Equal(Cell.Integer60(42), machine.Argument(0));
        Assert.Equal(RunResult.Failure, machine.Redo());

        // Lowering the limit must still work when the retained array is large enough.
        AssertLimitAndReset();

        void AssertLimitAndReset()
        {
            machine.Limits = new MachineLimits { MaxStackCells = required - 1 };
            var error = Assert.Throws<PrologException>(() => machine.Run(entry));
            Assert.True(error.HasBall);
            Assert.Equal("resource_error(memory)", error.Message);
            Assert.Equal(0, machine.ChoicePointDepth);
            Assert.Equal(RunResult.Failure, machine.Redo());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(513)]
    public void ChoicePointGrowthHonorsChangedLimitsAndPreservesEveryRedo(int limit)
    {
        var program = new BytecodeProgram();
        var entry = program.CodeLength;
        var depth = limit + 1;
        var retries = new int[depth];
        for (var i = 0; i < depth; i++)
            retries[i] = program.Emit(OpCode.TryMeElse, 0) + 1;
        program.Emit(OpCode.Proceed);
        foreach (var retry in retries)
            program.Patch(retry, program.CodeLength);
        program.Emit(OpCode.TrustMe);
        program.Emit(OpCode.Proceed);

        using var machine = new Machine(program);
        AssertLimitAndReset();
        machine.Limits = new MachineLimits { MaxChoicePoints = depth };
        Assert.Equal(RunResult.Success, machine.Run(entry));
        for (var remaining = depth; remaining > 0; remaining--)
        {
            Assert.Equal(remaining, machine.ChoicePointDepth);
            Assert.Equal(RunResult.Success, machine.Redo());
        }
        Assert.False(machine.HasAlternatives);
        Assert.Equal(RunResult.Failure, machine.Redo());

        // A smaller limit still applies when the machine reuses the larger array.
        AssertLimitAndReset();

        void AssertLimitAndReset()
        {
            machine.Limits = new MachineLimits { MaxChoicePoints = limit };
            var error = Assert.Throws<PrologException>(() => machine.Run(entry));
            Assert.True(error.HasBall);
            Assert.Equal("resource_error(memory)", error.Message);
            Assert.Equal(0, machine.ChoicePointDepth);
            Assert.Equal(RunResult.Failure, machine.Redo());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(257)]
    [InlineData(4097)]
    public void ForcedTrailHonorsChangedLimitsAndRollsBackEveryBinding(int limit)
    {
        var program = new BytecodeProgram();
        using var machine = new Machine(program) { Limits = new MachineLimits { MaxTrailEntries = limit } };
        var variables = Enumerable.Range(0, limit + 1).Select(_ => machine.CreateVariable()).ToArray();
        var nil = Cell.Atom(program.Symbols.EmptyList);
        var left = machine.CreateList(variables, nil);
        var right = machine.CreateList(Enumerable.Repeat(Cell.Integer60(42), variables.Length).ToArray(), nil);

        AssertLimitAndRollback();
        machine.Limits = new MachineLimits { MaxTrailEntries = variables.Length };
        Assert.True(machine.CanUnify(left, right));
        Assert.Equal(0, machine.TrailMark);
        Assert.All(variables, variable => Assert.Equal(variable, machine.Dereference(variable)));

        // The retained array now has enough room, but the lowered limit still applies.
        machine.Limits = new MachineLimits { MaxTrailEntries = limit };
        AssertLimitAndRollback();

        void AssertLimitAndRollback()
        {
            var error = Assert.Throws<PrologException>(() => machine.CanUnify(left, right));
            Assert.True(error.HasBall);
            Assert.Equal("resource_error(memory)", error.Message);
            Assert.Equal(0, machine.TrailMark);
            Assert.All(variables, variable => Assert.Equal(variable, machine.Dereference(variable)));
        }
    }

    [Theory]
    [InlineData(false, 129)]
    [InlineData(false, 513)]
    [InlineData(false, 3073)]
    [InlineData(false, 8193)]
    [InlineData(true, 257)]
    [InlineData(true, 4097)]
    public void HeapGrowthPreservesSharedVariablesAndOccursChecksAtTheLimit(bool forSourceValidation, int required)
    {
        var program = new BytecodeProgram();
        using var machine = new Machine(program, forSourceValidation)
        {
            Limits = new MachineLimits { MaxHeapCells = required - 1 },
        };
        var pair = program.Symbols.InternFunctor("pair", 2);
        var variable = machine.CreateVariable();
        var early = machine.CreateStructure(pair, [variable, variable]);
        Assert.False(machine.UnifyWithOccursCheck(variable, early));

        // Leave two cells free. A failed three-cell reservation must not consume either.
        for (var i = 4; i < required - 3; i++)
            machine.CreateVariable();
        var error = Assert.Throws<PrologException>(() => machine.CreateStructure(pair, [early, variable]));
        Assert.Equal("resource_error(memory)", error.Message);

        machine.Limits = new MachineLimits { MaxHeapCells = required };
        var late = machine.CreateStructure(pair, [early, variable]);
        Assert.Equal(required - 3, late.Index);
        Assert.False(machine.UnifyWithOccursCheck(variable, late));
        Assert.Equal(variable, machine.Dereference(variable));
        Assert.True(machine.Unify(variable, Cell.Integer60(42)));
        Assert.Equal(early, machine.HeapAt(late.Index + 1));
        Assert.Equal(Cell.Integer60(42), machine.Dereference(machine.HeapAt(early.Index + 1)));
        Assert.Equal(Cell.Integer60(42), machine.Dereference(machine.HeapAt(late.Index + 2)));
        Assert.Throws<PrologException>(() => machine.CreateVariable());
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 300)]
    [InlineData(false, 10_000)]
    public void FirstOccursCheckCanTraverseAFullHeap(bool forSourceValidation, int limit)
    {
        var program = new BytecodeProgram();
        using var machine = new Machine(program, forSourceValidation) { Limits = new MachineLimits { MaxHeapCells = limit } };
        for (var i = 0; i < limit - 4; i++)
            machine.CreateVariable();

        var variable = machine.CreateVariable();
        var independent = machine.CreateVariable();
        var term = machine.CreateStructure(program.Symbols.InternFunctor("f", 1), [variable]);

        Assert.False(machine.UnifyWithOccursCheck(term, variable));
        Assert.Equal(variable, machine.Dereference(variable));
        Assert.True(machine.UnifyWithOccursCheck(independent, term));
        Assert.Equal(term, machine.Dereference(independent));
        Assert.Throws<PrologException>(() => machine.CreateVariable());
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
