namespace DotProlog.Syntax.Tests;

public sealed class NameSpanTests
{
    [Fact]
    public void RightAssociativeChainRetainsEachOperatorSpan()
    {
        const string source = "a^ b ^\n c^d";
        var parsed = TermReader.ReadTerm(source);
        Assert.Empty(parsed.Diagnostics);
        var current = Assert.Single(parsed.Clauses);
        SourceSpan[] operators = [new(1, 1, 1, 2), new(5, 1, 1, 6), new(9, 1, 2, 3)];
        foreach (var span in operators)
        {
            var link = Assert.IsType<CompoundTerm>(current);
            Assert.Equal("^", link.Name);
            Assert.Equal(span, link.NameSpan);
            Assert.Equal(link.Arguments[0].Span.To(link.Arguments[1].Span), link.Span);
            current = link.Arguments[1];
        }
        Assert.Equal("d", Assert.IsType<AtomTerm>(current).Name);
    }

    [Theory]
    [InlineData("'two words'(a).", "two words", "'two words'")]
    [InlineData("'a\\'b'(x).", "a'b", "'a\\'b'")]
    [InlineData(":- op(500, xfy, likes). a likes b.", "likes", "likes")]
    [InlineData(":- op(500, fy, before). before a.", "before", "before")]
    [InlineData(":- op(500, yf, after). a after.", "after", "after")]
    [InlineData("{value}.", "{}", "{")]
    public void ReaderRetainsOriginalFunctorToken(string source, string name, string token)
    {
        ArgumentNullException.ThrowIfNull(source);
        var parsed = TermReader.ReadProgram(source);
        Assert.Empty(parsed.Diagnostics);
        var term = Assert.IsType<CompoundTerm>(parsed.Clauses[^1]);
        Assert.Equal(name, term.Name);
        var span = Assert.IsType<SourceSpan>(term.NameSpan);
        Assert.Equal(token, source.Substring(span.Start, span.Length));
        Assert.InRange(span.Start, term.Span.Start, term.Span.Start + term.Span.Length);
        Assert.True(span.Start + span.Length <= term.Span.Start + term.Span.Length);
    }
}
