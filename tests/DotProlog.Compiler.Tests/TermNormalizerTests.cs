using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

public sealed class TermNormalizerTests
{
    [Fact]
    public void PublicationReusesRewrittenSyntaxOnlyForMatchingReaderSettings()
    {
        var context = new SourceLoadContext();
        var raw = new CompoundTerm("p", [new StringTerm("😀", default)], default);
        context.RegisterQuoted(raw);
        context.BeginValidation();
        var validated = context.Normalize(raw, DoubleQuotesMode.Codes, codePoints: true);
        context.UseValidatedClauses();

        Assert.Same(validated, context.Normalize(raw, DoubleQuotesMode.Codes, codePoints: true));
        var atom = Assert.IsType<CompoundTerm>(context.Normalize(raw, DoubleQuotesMode.Atom, codePoints: true));
        Assert.Equal(new AtomTerm("😀", default), Assert.Single(atom.Arguments));
        var units = Assert.IsType<CompoundTerm>(context.Normalize(raw, DoubleQuotesMode.Codes, codePoints: false));
        var list = Assert.IsType<CompoundTerm>(Assert.Single(units.Arguments));
        Assert.Equal(0xD83D, Assert.IsType<IntegerTerm>(list.Arguments[0]).Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(31)]
    public void QuotedTextIsFoundOnEitherSideOfTheLocalBufferBoundary(int index)
    {
        var span = new SourceSpan(5, 4, 1, 6);
        var sibling = new CompoundTerm("keep", [new StringValueTerm("value", default)], default);
        var arguments = new SyntaxTerm[32];
        Array.Fill(arguments, sibling);
        arguments[index] = new CompoundTerm("wrap", [new StringTerm("😀", span)], default);
        var root = new CompoundTerm("wide", arguments, default);

        var result = Assert.IsType<CompoundTerm>(TermNormalizer.Normalize(root, DoubleQuotesMode.Atom));

        var rewritten = Assert.IsType<CompoundTerm>(result.Arguments[index]);
        Assert.Equal(new AtomTerm("😀", span), Assert.Single(rewritten.Arguments));
        Assert.Same(sibling, result.Arguments[(index + 1) % arguments.Length]);
        Assert.Same(result, TermNormalizer.Normalize(result));
    }

    [Fact]
    public void DeepLeftBranchesKeepPendingSiblingsUntilTheWalkReturns()
    {
        var sibling = new CompoundTerm("keep", [new AtomTerm("a", default)], default);
        SyntaxTerm branch = sibling;
        for (var i = 0; i < 20_000; i++)
        {
            branch = new CompoundTerm("pair", [branch, sibling], default);
        }

        var last = new CompoundTerm("wrap", [new StringTerm("z", default)], default);
        var root = new CompoundTerm("pair", [branch, last], default);

        var result = Assert.IsType<CompoundTerm>(TermNormalizer.Normalize(root, DoubleQuotesMode.String));

        Assert.Same(branch, result.Arguments[0]);
        var rewritten = Assert.IsType<CompoundTerm>(result.Arguments[1]);
        Assert.Equal(new StringValueTerm("z", default), Assert.Single(rewritten.Arguments));
    }
}
