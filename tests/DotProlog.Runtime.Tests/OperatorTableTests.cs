namespace DotProlog.Runtime.Tests;

/// <summary>Reader state snapshots used by consultation and current_op/3 retries.</summary>
public sealed class OperatorTableTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultsAndCopiesHaveOnlyOneCompleteVersion(bool includeExtensions)
    {
        var table = new OperatorTable(includeExtensions);
        Assert.False(table.TryEntries(table.Version - 1, out _));

        table.Define(0, OperatorType.Fy, "+");
        table.Define(301, OperatorType.Yf, "after");
        var copy = table.Copy();
        Assert.False(copy.TryEntries(copy.Version - 1, out _));
        Assert.Equal(table.All(), copy.All());
        Assert.NotSame(table.All(), copy.All());
        Assert.False(copy.TryGetPrefix("+", out _));
        Assert.True(copy.TryGetInfixOrPostfix("+", out _));
        Assert.Equal(includeExtensions, copy.IsOperator("*->"));
        Assert.True(copy.TryGetReadableInfixOrPostfix("*->", isoReading: false, out _));

        table.Clear();
        Assert.True(copy.TryGetInfixOrPostfix("after", out var postfix));
        Assert.Equal(new PrologOperator(301, OperatorType.Yf, "after"), postfix);
    }

    [Fact]
    public void ReplacementDropsRetriesAndLaterEditsKeepTheNewSnapshot()
    {
        var table = new OperatorTable();
        var original = table.Version;
        var source = new OperatorTable(includeExtensions: false);
        source.Define(350, OperatorType.Fy, "custom");
        table.ReplaceWith(source);
        var replacement = table.Version;
        Assert.False(table.TryEntries(original, out _));
        Assert.False(table.TryEntries(replacement - 1, out _));
        Assert.False(table.IsOperator("*->"));
        Assert.False(table.TryGetReadableInfixOrPostfix("*->", isoReading: false, out _));

        table.Define(0, OperatorType.Fy, "custom");
        Assert.False(table.IsOperator("custom"));
        Assert.True(table.TryEntries(replacement, out var saved));
        Assert.True(saved.SequenceEqual(source.All()));
        Assert.True(source.IsOperator("custom"));
    }
}
