using System.Globalization;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Syntax.Tests;

public sealed class TermReaderTests
{
    [Fact]
    public void BundledReaderSplitsOnlyTheOuterRuleAndPreservesSourceSpans()
    {
        const string source = """
            fact.
            p(X) :- q((inner :- "x")), (X = a ; X = b).
            last(X) :- X = ":-".
            """;
        var parsed = TermReader.ReadProgram(source);
        Assert.True(parsed.Success);
        var index = 0;
        Assert.True(
            TermReader.TryReadBundledClauses(
                source,
                "library",
                (head, body, hasString) =>
                {
                    var clause = parsed.Clauses[index++];
                    if (clause is CompoundTerm { Name: ":-", Arity: 2 } rule)
                    {
                        Assert.True(hasString);
                        Assert.Equal(Canonical(rule.Arguments[0]), Canonical(head));
                        Assert.Equal(rule.Arguments[0].Span, head.Span);
                        Assert.NotNull(body);
                        Assert.Equal(Canonical(rule.Arguments[1]), Canonical(body));
                        Assert.Equal(rule.Arguments[1].Span, body.Span);
                    }
                    else
                    {
                        Assert.False(hasString);
                        Assert.Null(body);
                        Assert.Equal(clause, head);
                    }
                    return true;
                }
            )
        );
        Assert.Equal(3, index);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SplitRulesCountTheOmittedLevelInTheDepthLimit(bool inHead)
    {
        foreach (var length in new[] { TermReader.MaxTermDepth - 1, TermReader.MaxTermDepth })
        {
            var chain = string.Join("^", Enumerable.Repeat("a", length));
            var source = inHead ? $"{chain} :- ok." : $"ok :- {chain}.";
            var ordinary = TermReader.ReadProgram(source);
            Assert.Equal(length < TermReader.MaxTermDepth, ordinary.Success);
            Assert.Equal(ordinary.Success, TermReader.TryReadBundledClauses(source, "library", (_, _, _) => true));
        }
    }

    [Theory]
    [InlineData(",")]
    [InlineData(";")]
    public void ContinuationDepthChargesOnlyTheHead(string separator)
    {
        var chain = string.Join("^", Enumerable.Repeat("a", TermReader.MaxTermDepth));
        var prefix = string.Concat(Enumerable.Repeat("a" + separator, 1024));
        var tail = TermReader.ReadTerm(prefix + chain);
        Assert.True(tail.Success);

        var head = TermReader.ReadTerm(prefix + chain + separator + "b");
        var diagnostic = Assert.Single(head.Diagnostics);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, diagnostic.Id);
        Assert.Equal(prefix.Length + chain.Length - 1, diagnostic.Span.Start);
    }

    [Fact]
    public void DepthFailureKeepsTheRightmostOffendingSpanAndRecovers()
    {
        var chain = string.Join("^", Enumerable.Repeat("a", TermReader.MaxTermDepth));
        var goal = $"f({chain},\n{chain})";
        var result = TermReader.ReadProgram(goal + ". recovered.", "depth.pl");
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, diagnostic.Id);
        Assert.Equal(new SourceSpan(goal.Length - 2, 1, 2, chain.Length), diagnostic.Span);
        Assert.Equal(diagnostic, Assert.Single(TermReader.ReadTerm(goal, "depth.pl").Diagnostics));
        Assert.Equal("recovered", Assert.IsType<AtomTerm>(Assert.Single(result.Clauses)).Name);
    }

    [Theory]
    [InlineData(4, 3)]
    [InlineData(5, 1)]
    [InlineData(84, 79)]
    [InlineData(85, 1)]
    [InlineData(341, 256)]
    [InlineData(2048, 1024)]
    [InlineData(7509, 1025)]
    public void WideTermChecksEveryBranchAndRecoversAtTheNextClause(int width, int offendingIndex)
    {
        var arguments = Enumerable.Repeat("g(h(a),h(b))", width).ToArray();
        var valid = $"f({string.Join(',', arguments)})";
        var chain = string.Concat(Enumerable.Repeat("a^", TermReader.MaxTermDepth - 1));
        arguments[0] = chain + "x";
        arguments[offendingIndex] = chain + "z";
        var invalid = $"f({string.Join(',', arguments)})";

        var parsed = TermReader.ReadProgram($"{invalid}. {valid}.");

        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, diagnostic.Id);
        Assert.Equal(invalid.IndexOf('z'), diagnostic.Span.Start);
        Assert.Equal(width, Assert.IsType<CompoundTerm>(Assert.Single(parsed.Clauses)).Arity);
    }

    [Theory]
    [InlineData("f(a)", 2)]
    [InlineData("+(a)", 2)]
    [InlineData("+ a", 2)]
    [InlineData("{a}", 1)]
    public void UnaryArgumentsPreserveTheOperandAndSupportReadOnlyCopies(string source, int start)
    {
        var term = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadTerm(source).Clauses));
        var argument = Assert.IsType<AtomTerm>(Assert.Single(term.Arguments));
        Assert.Equal("a", argument.Name);
        Assert.Equal(new SourceSpan(start, 1, 1, start + 1), argument.Span);
        Assert.Same(argument, term.Arguments[0]);

        var items = Assert.IsAssignableFrom<ICollection<SyntaxTerm>>(term.Arguments);
        SyntaxTerm[] target = [term, term];
        items.CopyTo(target, 1);
        Assert.Same(term, target[0]);
        Assert.Same(argument, target[1]);
        Assert.True(items.IsReadOnly);
        if (items is IList<SyntaxTerm> list)
            Assert.Throws<NotSupportedException>(() => list[0] = term);
    }

    [Theory]
    [InlineData("pair(a,b)", "pair", "a", "b")]
    [InlineData("+(a,b)", "+", "a", "b")]
    [InlineData("a+b", "+", "a", "b")]
    [InlineData("a^b", "^", "a", "b")]
    [InlineData("[a|b]", ".", "a", "b")]
    public void BinaryArgumentsKeepIndexedAndEnumeratedOrder(string source, string name, string first, string second)
    {
        var term = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadTerm(source).Clauses));
        Assert.Equal(name, term.Name);
        var arguments = term.Arguments;
        Assert.Equal(2, arguments.Count);
        Assert.Equal(first, Assert.IsType<AtomTerm>(arguments[0]).Name);
        Assert.Equal(second, Assert.IsType<AtomTerm>(arguments[1]).Name);
        Assert.Equal([arguments[0], arguments[1]], arguments.ToArray());
        Assert.Equal(arguments.ToArray(), ((System.Collections.IEnumerable)arguments).Cast<object>().ToArray());
        Assert.False(arguments is IList<SyntaxTerm> { IsReadOnly: false });
    }

    [Theory]
    [InlineData("pair(a,b)")]
    [InlineData("a+b")]
    [InlineData("[a|b]")]
    public void BinaryArgumentsSupportReadOnlyBulkCopies(string source)
    {
        var term = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadTerm(source).Clauses));
        var pair = Assert.IsAssignableFrom<ICollection<SyntaxTerm>>(term.Arguments);
        Assert.True(pair.IsReadOnly);
        Assert.True(pair.Contains(term.Arguments[1]));
        Assert.False(pair.Contains(term));

        SyntaxTerm[] target = [term, term, term];
        pair.CopyTo(target, 1);
        Assert.Same(term, target[0]);
        Assert.Same(term.Arguments[0], target[1]);
        Assert.Same(term.Arguments[1], target[2]);
        Assert.Throws<ArgumentNullException>(() => pair.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => pair.CopyTo(target, -1));
        Assert.Throws<ArgumentException>(() => pair.CopyTo(target, 2));
        Assert.Throws<NotSupportedException>(() => pair.Add(term));
        Assert.Throws<NotSupportedException>(() => pair.Remove(term.Arguments[0]));
        Assert.Throws<NotSupportedException>(pair.Clear);
    }

    [Theory]
    [InlineData("parentheses")]
    [InlineData("braces")]
    [InlineData("arguments")]
    [InlineData("lists")]
    [InlineData("prefix")]
    [InlineData("right")]
    [InlineData("left")]
    public void ExcessiveDepthProducesOnePositionedDiagnosticAndRecovers(string shape)
    {
        const int depth = 20_000;
        var source = shape switch
        {
            "parentheses" => new string('(', depth) + "a" + new string(')', depth),
            "braces" => new string('{', depth) + "a" + new string('}', depth),
            "arguments" => string.Concat(Enumerable.Repeat("f(", depth)) + "a" + new string(')', depth),
            "lists" => new string('[', depth) + "a" + new string(']', depth),
            "prefix" => string.Concat(Enumerable.Repeat("+ ", depth)) + "a",
            "right" => string.Concat(Enumerable.Repeat("a ^ ", depth)) + "a",
            "left" => string.Concat(Enumerable.Repeat("a + ", depth)) + "a",
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        var parsed = TermReader.ReadProgram("\n" + source + ". recovered.", "deep.pl");
        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.False(parsed.Success);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, diagnostic.Id);
        Assert.Equal("deep.pl", diagnostic.FileName);
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.True(diagnostic.Span.Column > 0);
        Assert.Equal("recovered", Assert.IsType<AtomTerm>(Assert.Single(parsed.Clauses)).Name);

        var single = TermReader.ReadTerm(source, "deep.pl");
        Assert.Empty(single.Clauses);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, Assert.Single(single.Diagnostics).Id);
    }

    [Theory]
    [InlineData(DoubleQuotesMode.Atom)]
    [InlineData(DoubleQuotesMode.String)]
    public void LongAtomicTextDoesNotConsumeTermDepth(DoubleQuotesMode mode)
    {
        var flags = new PrologFlags();
        flags.SetDoubleQuotes(mode);
        var parsed = TermReader.ReadTerm("\"" + new string('a', 20_000) + "\"", flags: flags);
        Assert.True(parsed.Success, string.Join("; ", parsed.Diagnostics));
        Assert.Single(parsed.Clauses);
    }

    [Theory]
    [InlineData(DoubleQuotesMode.Codes)]
    [InlineData(DoubleQuotesMode.Chars)]
    public void LongListsAndListValuedQuotedTextDoNotConsumeTermDepth(DoubleQuotesMode mode)
    {
        const int length = 100_000;
        var flags = new PrologFlags();
        flags.SetDoubleQuotes(mode);

        var list = TermReader.ReadTerm("[" + string.Join(",", Enumerable.Repeat("a", length)) + "]", flags: flags);
        Assert.True(list.Success, string.Join("; ", list.Diagnostics));
        Assert.Single(list.Clauses);

        var text = TermReader.ReadTerm("\"" + new string('a', length) + "\"", flags: flags);
        Assert.True(text.Success, string.Join("; ", text.Diagnostics));
        Assert.Single(text.Clauses);
    }

    [Theory]
    [InlineData(",")]
    [InlineData(";")]
    public void ALongChainOfGoalsOrAlternativesDoesNotConsumeTermDepth(string separator)
    {
        const int length = 20_000;

        var chain = TermReader.ReadTerm(string.Join(separator, Enumerable.Repeat("a", length)));
        Assert.True(chain.Success, string.Join("; ", chain.Diagnostics));
        Assert.Single(chain.Clauses);
    }

    [Fact]
    public void SmallHostThreadStackStillProducesADiagnostic()
    {
        var source = string.Concat(Enumerable.Repeat("f(", 20_000)) + "a" + new string(')', 20_000) + ".";
        ParseResult? parsed = null;
        var worker = new Thread(() => parsed = TermReader.ReadProgram(source, "small-stack.pl"), 128 * 1024);
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.NotNull(parsed);
        Assert.Equal(DiagnosticIds.NestingLimitExceeded, Assert.Single(parsed.Diagnostics).Id);
    }

    [Fact]
    public void DepthBudgetResetsBetweenClausesAndSiblingArguments()
    {
        var term = new string('(', 128) + "a" + new string(')', 128);
        Assert.True(TermReader.ReadProgram($"p({term},{term}). p({term},{term}).").Success);
        Assert.True(TermReader.ReadTerm(new string('(', 128) + "a" + new string(')', 128)).Success);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(112)]
    [InlineData(113)]
    [InlineData(368)]
    [InlineData(369)]
    [InlineData(880)]
    [InlineData(881)]
    [InlineData(1392)]
    [InlineData(1393)]
    [InlineData(2049)]
    [InlineData(2416)]
    [InlineData(2417)]
    [InlineData(3072)]
    [InlineData(6512)]
    [InlineData(6513)]
    public void ProgramKeepsClauseOrderAndPositionsAfterAnotherRead(int count)
    {
        var source = string.Concat(Enumerable.Range(0, count).Select(i => $"p({i}).\n"));
        var result = TermReader.ReadProgram(source);
        Assert.Empty(result.Diagnostics);
        Assert.True(TermReader.ReadProgram(string.Concat(Enumerable.Repeat("q(x).\n", count))).Success);

        Assert.Equal(count, result.Clauses.Count);
        for (var i = 0; i < count; i++)
        {
            var clause = Assert.IsType<CompoundTerm>(result.Clauses[i]);
            Assert.Equal("p", clause.Name);
            Assert.Equal(i, Assert.IsType<IntegerTerm>(Assert.Single(clause.Arguments)).Value);
            Assert.Equal(i + 1, clause.Span.Line);
        }
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(112)]
    [InlineData(3072)]
    public void NestedExpansionPreservesClauseIdentityAndRecoversAfterErrors(int prefixLength)
    {
        var prefix = string.Concat(Enumerable.Repeat("before.\n", prefixLength));
        var nested = string.Concat(Enumerable.Repeat("inside.\n", 416)) + "broken(a b).\nlast.\n";
        ParseResult? included = null;
        var result = TermReader.ReadProgram(
            prefix + "expand.\nafter([a,b,c,d,e]).\n",
            directiveExpansion: clause =>
                clause is AtomTerm { Name: "expand" } ? included = TermReader.ReadProgram(nested, "nested.pl") : null
        );

        Assert.NotNull(included);
        Assert.Equal("nested.pl", Assert.Single(result.Diagnostics).FileName);
        Assert.Equal(417, included.Clauses.Count);
        Assert.Equal(prefixLength + included.Clauses.Count + 1, result.Clauses.Count);
        Assert.Equal("before", Canonical(result.Clauses[prefixLength - 1]));
        for (var i = 0; i < included.Clauses.Count; i++)
            Assert.Same(included.Clauses[i], result.Clauses[prefixLength + i]);
        Assert.Equal("last", Canonical(result.Clauses[^2]));
        Assert.Equal("after(.(a,.(b,.(c,.(d,.(e,[]))))))", Canonical(result.Clauses[^1]));
    }

    [Fact]
    public void InterruptedExpansionReleasesFullBlocksBeforeTheNextRead()
    {
        var prefix = string.Concat(Enumerable.Repeat("before.\n", 3072));
        Assert.Throws<InvalidOperationException>(() =>
            TermReader.ReadProgram(
                prefix + "stop.",
                directiveExpansion: clause => clause is AtomTerm { Name: "stop" } ? throw new InvalidOperationException() : null
            )
        );

        var result = TermReader.ReadProgram(string.Concat(Enumerable.Repeat("after.\n", 113)));
        Assert.Empty(result.Diagnostics);
        Assert.Equal(113, result.Clauses.Count);
        Assert.All(result.Clauses, clause => Assert.Equal("after", Assert.IsType<AtomTerm>(clause).Name));
    }

    private static string Canonical(SyntaxTerm term) =>
        term switch
        {
            AtomTerm atom => atom.Name,
            IntegerTerm integer => integer.Value.ToString(CultureInfo.InvariantCulture),
            FloatTerm number => number.Value.ToString("R", CultureInfo.InvariantCulture),
            VariableTerm variable => variable.Name,
            StringTerm text => $"\"{text.Value}\"",
            CompoundTerm compound => $"{compound.Name}({string.Join(",", compound.Arguments.Select(Canonical))})",
            _ => throw new InvalidOperationException($"Unhandled term {term.GetType().Name}."),
        };

    private static string ReadSingle(string text)
    {
        var result = TermReader.ReadProgram(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        return Canonical(Assert.Single(result.Clauses));
    }

    [Fact]
    public void ReadsFactWithQuotedAtom()
    {
        Assert.Equal("greeting(Hello! World!)", ReadSingle("greeting('Hello! World!')."));
    }

    [Fact]
    public void StringFlagTracksConsumedLiteralsAndResetsAfterRecovery()
    {
        var flags = new PrologFlags();
        List<bool> marked = [];
        var parsed = TermReader.ReadProgramCore(
            """
            plain('a"b'). % "comment"
            nested([a, f("x")]).
            broken("discard" b).
            recovered.
            "".
            atom_text("atom").
            """,
            fileName: null,
            operators: null,
            characterConversions: null,
            flags,
            directiveExpansion: null,
            clauseBoundary: (clause, hasString) =>
            {
                marked.Add(hasString);
                if (clause is StringTerm)
                    flags.SetDoubleQuotes(DoubleQuotesMode.Atom);
            },
            readerDirectiveApplied: null
        );

        Assert.Single(parsed.Diagnostics);
        Assert.Equal([false, true, false, true, false], marked);
        Assert.Equal("atom_text(atom)", Canonical(parsed.Clauses[^1]));
    }

    [Theory]
    [InlineData("1 \"+\" 2 * 3", "+(1,*(2,3))")]
    [InlineData("\"-\"7", "-(7)")]
    [InlineData("\"pair\"(a,b)", "pair(a,b)")]
    public void AtomValuedDoubleQuotesUseAtomGrammar(string source, string expected)
    {
        ArgumentNullException.ThrowIfNull(source);
        var flags = new PrologFlags();
        flags.SetDoubleQuotes(DoubleQuotesMode.Atom);
        var parsed = TermReader.ReadTerm(source, flags: flags);

        Assert.Empty(parsed.Diagnostics);
        var term = Assert.Single(parsed.Clauses);
        Assert.Equal(expected, Canonical(term));
        Assert.Equal(0, term.Span.Start);
        Assert.Equal(source.Length, term.Span.Length);
    }

    [Fact]
    public void AtomValuedDoubleQuotedOperatorsStillEnforceAssociativity()
    {
        var flags = new PrologFlags();
        flags.SetDoubleQuotes(DoubleQuotesMode.Atom);
        var parsed = TermReader.ReadTerm("a \"=\" b \"=\" c", "quoted.pl", flags: flags);

        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Equal(DiagnosticIds.UnexpectedToken, diagnostic.Id);
        Assert.Equal("quoted.pl", diagnostic.FileName);
        Assert.Equal(8, diagnostic.Span.Start);
        Assert.Equal(3, diagnostic.Span.Length);
    }

    [Fact]
    public void ReadsBackquotedAtom()
    {
        Assert.Equal("greeting(Hello! World!)", ReadSingle("greeting(`Hello! World!`)."));
    }

    [Fact]
    public void ReadsRuleWithConjunctiveBody()
    {
        Assert.Equal(":-(main,,(write(hi),nl))", ReadSingle("main :- write(hi), nl."));
    }

    [Theory]
    [InlineData("X is 1 + 2 * 3.", "is(X,+(1,*(2,3)))")]
    [InlineData("X is 1 - 2 - 3.", "is(X,-(-(1,2),3))")]
    [InlineData("X is 2 ^ 3 ^ 2.", "is(X,^(2,^(3,2)))")]
    [InlineData("a :- b ; c.", ":-(a,;(b,c))")]
    [InlineData("a :- b -> c ; d.", ":-(a,;(->(b,c),d))")]
    [InlineData("a :- \\+ b.", ":-(a,\\+(b))")]
    public void AppliesOperatorPrioritiesAndAssociativity(string source, string expected)
    {
        Assert.Equal(expected, ReadSingle(source));
    }

    [Theory]
    [InlineData("p([]).", "p([])")]
    [InlineData("p([a]).", "p(.(a,[]))")]
    [InlineData("p([a,b]).", "p(.(a,.(b,[])))")]
    [InlineData("p([a,b|T]).", "p(.(a,.(b,T)))")]
    public void ReadsListsAsRightNestedPairs(string source, string expected)
    {
        Assert.Equal(expected, ReadSingle(source));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(84)]
    [InlineData(85)]
    [InlineData(340)]
    [InlineData(341)]
    [InlineData(2049)]
    [InlineData(7508)]
    [InlineData(7509)]
    public void LongListKeepsOrderAndExplicitTailAfterAnotherRead(int length)
    {
        var source = "[" + string.Join(',', Enumerable.Range(1, length)) + "|Tail]";
        var current = Assert.Single(TermReader.ReadTerm(source).Clauses);
        Assert.True(TermReader.ReadTerm("[" + string.Join(',', Enumerable.Repeat("x", length)) + "]").Success);

        for (var i = 1; i <= length; i++)
        {
            var pair = Assert.IsType<CompoundTerm>(current);
            Assert.Equal(TermReader.ListFunctor, pair.Name);
            Assert.Equal(new SourceSpan(0, source.Length, 1, 1), pair.Span);
            Assert.Equal(i, Assert.IsType<IntegerTerm>(pair.Arguments[0]).Value);
            current = pair.Arguments[1];
        }
        Assert.Equal("Tail", Assert.IsType<VariableTerm>(current).Name);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void NestedListsKeepOuterOperandsAcrossFailureAndReuse(PrologLanguageMode mode)
    {
        var flags = new BytecodeProgram(mode).Flags;
        var outer = string.Join(',', Enumerable.Repeat("a", 64));
        var inner = string.Join(',', Enumerable.Repeat("b", 96));
        var source = $"[{outer},[{inner}|]].\n[{outer},[{inner}|T],last].\n[{inner}].\n";
        var result = TermReader.ReadProgram(source, flags: flags);
        Assert.Equal(DiagnosticIds.UnexpectedToken, Assert.Single(result.Diagnostics).Id);
        Assert.Equal(2, result.Clauses.Count);
        var pair = Assert.IsType<CompoundTerm>(SkipAtoms(result.Clauses[0], "a", 64));
        Assert.Equal("T", Assert.IsType<VariableTerm>(SkipAtoms(pair.Arguments[0], "b", 96)).Name);
        Assert.Equal(".(last,[])", Canonical(pair.Arguments[1]));
        Assert.Equal("[]", Assert.IsType<AtomTerm>(SkipAtoms(result.Clauses[1], "b", 96)).Name);

        static SyntaxTerm SkipAtoms(SyntaxTerm list, string name, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var cell = Assert.IsType<CompoundTerm>(list);
                Assert.Equal(TermReader.ListFunctor, cell.Name);
                Assert.Equal(name, Assert.IsType<AtomTerm>(cell.Arguments[0]).Name);
                list = cell.Arguments[1];
            }
            return list;
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void NestedLongChainsRetainOperandsAndOperatorPositions(PrologLanguageMode mode)
    {
        var flags = new BytecodeProgram(mode).Flags;
        const int length = 2049;
        var inner = string.Join(';', Enumerable.Repeat("b", length));
        var source = string.Concat(Enumerable.Repeat("a,", length)) + $"({inner}),end";
        var current = Assert.Single(TermReader.ReadTerm(source, flags: flags).Clauses);
        for (var i = 0; i < length; i++)
        {
            var link = Assert.IsType<CompoundTerm>(current);
            Assert.Equal(",", link.Name);
            Assert.Equal("a", Assert.IsType<AtomTerm>(link.Arguments[0]).Name);
            Assert.Equal(2 * i + 1, link.NameSpan?.Start);
            current = link.Arguments[1];
        }
        var last = Assert.IsType<CompoundTerm>(current);
        Assert.Equal("end", Assert.IsType<AtomTerm>(last.Arguments[1]).Name);
        current = last.Arguments[0];
        for (var i = 0; i < length - 1; i++)
        {
            var link = Assert.IsType<CompoundTerm>(current);
            Assert.Equal(";", link.Name);
            Assert.Equal(2 * (length + i + 1), link.NameSpan?.Start);
            current = link.Arguments[1];
        }
        Assert.Equal("b", Assert.IsType<AtomTerm>(current).Name);
    }

    [Theory]
    [InlineData("[", "|]")]
    [InlineData("[", ",]")]
    [InlineData("(", ",)")]
    public void MalformedLongSequenceRecoversAtFollowingClause(string open, string ending)
    {
        var broken = open + string.Join(',', Enumerable.Repeat("a", 2049)) + ending;
        var result = TermReader.ReadProgram(broken + ".\ngood([x,y|Z], a^b^c).");
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticIds.UnexpectedToken, diagnostic.Id);
        Assert.Equal(broken.Length - 1, diagnostic.Span.Start);
        Assert.Equal("good(.(x,.(y,Z)),^(a,^(b,c)))", Canonical(Assert.Single(result.Clauses)));
    }

    [Fact]
    public void BareAtomTakesTheHigherPriorityOfItsOperatorDefinitions()
    {
        var operators = new OperatorTable();
        operators.Define(600, OperatorType.Xf, "post");
        operators.Define(700, OperatorType.Fy, "dual");
        operators.Define(500, OperatorType.Xfy, "dual");
        Assert.False(TermReader.ReadTerm("dual post", operators: operators).Success);

        operators.Define(400, OperatorType.Fy, "dual");
        var parsed = TermReader.ReadTerm("dual post", operators: operators);
        Assert.True(parsed.Success);
        Assert.Equal("post(dual)", Canonical(Assert.Single(parsed.Clauses)));

        operators.Define(700, OperatorType.Xfy, "dual");
        Assert.False(TermReader.ReadTerm("dual post", operators: operators).Success);
    }

    [Fact]
    public void RejectsChainedNonAssociativeOperator()
    {
        // '**' is xfx, so neither argument may itself be a '**' term.
        var result = TermReader.ReadProgram("X is 2 ** 3 ** 2.");

        Assert.False(result.Success);
    }

    [Fact]
    public void ReadsCurlyTermAsCompound()
    {
        Assert.Equal("p({}(,(a,b)))", ReadSingle("p({a, b})."));
    }

    [Fact]
    public void TreatsSignBeforeLiteralAsPartOfTheNumber()
    {
        Assert.Equal("p(-1,-2.5)", ReadSingle("p(-1, -2.5)."));
    }

    [Fact]
    public void TreatsSignBeforeNonLiteralAsPrefixOperator()
    {
        Assert.Equal("p(-(a))", ReadSingle("p(- a)."));
    }

    [Fact]
    public void CommaSeparatesArgumentsRatherThanOperating()
    {
        Assert.Equal("p(a,b)", ReadSingle("p(a, b)."));
        Assert.Equal("p(,(a,b))", ReadSingle("p((a, b))."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(255)]
    [InlineData(256)]
    public void CompoundArgumentsKeepTheirOrderAndSpansAcrossNestedTerms(int arity)
    {
        var arguments = Enumerable.Range(0, arity).Select(i => $"quad({i},X,triple({i},Y,Z),pair({i},X))").ToArray();
        var termText = $"outer({string.Join(',', arguments)})";
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            var result = TermReader.ReadProgram($"{termText}.\nnext(ok).\n", flags: new BytecodeProgram(mode).Flags);

            Assert.Empty(result.Diagnostics);
            Assert.Equal(2, result.Clauses.Count);
            var term = Assert.IsType<CompoundTerm>(result.Clauses[0]);
            Assert.Equal("outer", term.Name);
            Assert.Equal(arity, term.Arity);
            Assert.Equal(new SourceSpan(0, termText.Length, 1, 1), term.Span);
            for (var i = 0; i < arity; i++)
            {
                Assert.Equal(arguments[i], Canonical(term.Arguments[i]));
                var start = termText.IndexOf(arguments[i], StringComparison.Ordinal);
                Assert.Equal(new SourceSpan(start, arguments[i].Length, 1, start + 1), term.Arguments[i].Span);
            }

            Assert.Equal("next(ok)", Canonical(result.Clauses[1]));
            Assert.Equal(new SourceSpan(termText.Length + 2, 8, 2, 1), result.Clauses[1].Span);
        }
    }

    [Theory]
    [InlineData("broken().", 7)]
    [InlineData("broken(a,).", 9)]
    [InlineData("broken(a,b,).", 11)]
    [InlineData("broken(a,b,c,).", 13)]
    [InlineData("broken(a,b,c,d,).", 15)]
    [InlineData("broken(a,b,c,d,e,).", 17)]
    [InlineData("broken(a b).", 9)]
    [InlineData("broken(a,b c).", 11)]
    [InlineData("broken(a,b,c d).", 13)]
    [InlineData("broken(a,b,c,d e).", 15)]
    [InlineData("broken(a,b,c,d,e f).", 17)]
    public void MalformedArgumentsKeepTheDiagnosticAndFollowingClause(string broken, int errorStart)
    {
        ArgumentNullException.ThrowIfNull(broken);
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            var result = TermReader.ReadProgram($"{broken}\ngood(z).\n", "arguments.pl", flags: new BytecodeProgram(mode).Flags);

            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(DiagnosticIds.UnexpectedToken, diagnostic.Id);
            Assert.Equal(new SourceSpan(errorStart, 1, 1, errorStart + 1), diagnostic.Span);
            Assert.Equal("arguments.pl", diagnostic.FileName);
            var following = Assert.Single(result.Clauses);
            Assert.Equal("good(z)", Canonical(following));
            Assert.Equal(new SourceSpan(broken.Length + 1, 7, 2, 1), following.Span);
        }
    }

    [Theory]
    [InlineData("left 'is' right.", "is(left,right)")]
    [InlineData("left `is` right.", "is(left,right)")]
    [InlineData("'dynamic' predicate.", "dynamic(predicate)")]
    [InlineData("p('+', q).", "p(+,q)")]
    public void QuotedOperatorNamesRetainTheirOperatorMeaning(string source, string expected)
    {
        Assert.Equal(expected, ReadSingle(source));
    }

    [Fact]
    public void RecoversAtTheNextClauseAfterAnError()
    {
        var result = TermReader.ReadProgram("broken(a b).\ngood(c).");

        Assert.False(result.Success);
        Assert.Equal(DiagnosticIds.UnexpectedToken, result.Diagnostics[0].Id);
        Assert.Equal("good(c)", Canonical(Assert.Single(result.Clauses)));
    }

    [Fact]
    public void ReportsAMissingClauseTerminator()
    {
        var result = TermReader.ReadProgram("a\nb.");

        Assert.Equal(DiagnosticIds.MissingEndToken, Assert.Single(result.Diagnostics).Id);
    }

    [Theory]
    [InlineData("a", DiagnosticIds.MissingEndToken, 1, 2)]
    [InlineData("p('🪐')", DiagnosticIds.MissingEndToken, 1, 8)]
    [InlineData("p(\r\n  ", DiagnosticIds.UnexpectedToken, 2, 3)]
    [InlineData("item(a) % trailing comment\n", DiagnosticIds.MissingEndToken, 2, 1)]
    public void EndOfInputDiagnosticsPointToAnEmptyRange(string source, string id, int line, int column)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = TermReader.ReadProgram(source);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(source.Length, diagnostic.Span.Start);
        Assert.Equal(0, diagnostic.Span.Length);
        Assert.Equal((line, column), (diagnostic.Span.Line, diagnostic.Span.Column));
    }

    [Fact]
    public void DiagnosticCarriesLineAndColumn()
    {
        var result = TermReader.ReadProgram("p(a).\nq(b c).", "test.pl");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.Equal("test.pl", diagnostic.FileName);
        Assert.StartsWith("test.pl(2,", diagnostic.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadTermAcceptsAGoalWithoutATerminator()
    {
        var result = TermReader.ReadTerm("write(hi), nl");

        Assert.True(result.Success);
        Assert.Equal(",(write(hi),nl)", Canonical(Assert.Single(result.Clauses)));
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("1e2")]
    public void ReadTermRejectsTrailingTokens(string source)
    {
        var result = TermReader.ReadTerm(source);

        Assert.False(result.Success);
        Assert.Equal(DiagnosticIds.UnexpectedToken, Assert.Single(result.Diagnostics).Id);
    }

    // Integers are unbounded: a literal past the long range parses to a
    // BigIntegerTerm carrying the exact value.
    [Theory]
    [InlineData("999999999999999999999999999999", "999999999999999999999999999999")]
    [InlineData("-999999999999999999999999999999", "-999999999999999999999999999999")]
    [InlineData("0xffffffffffffffffffffffffffffffff", "340282366920938463463374607431768211455")]
    [InlineData("-0xffffffffffffffffffffffffffffffff", "-340282366920938463463374607431768211455")]
    public void ReadsIntegerLiteralsBeyondTheLongRange(string source, string expected)
    {
        ArgumentNullException.ThrowIfNull(source);

        var result = TermReader.ReadTerm(source, "limit.pl");

        Assert.Empty(result.Diagnostics);
        var big = Assert.IsType<BigIntegerTerm>(Assert.Single(result.Clauses));
        Assert.Equal(System.Numerics.BigInteger.Parse(expected, CultureInfo.InvariantCulture), big.Value);
    }

    // Cor.2: a plus is never part of a number, so +1 is +(1) and + is a prefix operator there.
    [Theory]
    [InlineData("+1", "+", 1.0)]
    [InlineData("+ 1", "+", 1.0)]
    [InlineData("+1.5", "+", 1.5)]
    public void ReadsAPlusBeforeANumberAsAPrefixOperator(string source, string name, double operand)
    {
        var result = TermReader.ReadTerm(source);

        Assert.Empty(result.Diagnostics);
        var term = Assert.IsType<CompoundTerm>(Assert.Single(result.Clauses));
        Assert.Equal(name, term.Name);
        var value = Assert.Single(term.Arguments) switch
        {
            IntegerTerm integer => integer.Value,
            FloatTerm number => number.Value,
            SyntaxTerm other => throw new InvalidOperationException($"Unexpected operand {other}."),
        };
        Assert.Equal(operand, value);
    }

    [Theory]
    [InlineData("- 1", -1)]
    [InlineData("'-'1", -1)]
    [InlineData("- /**/ 1", -1)]
    public void ReadsAMinusBeforeANumberAsANegativeNumber(string source, long expected)
    {
        var result = TermReader.ReadTerm(source);

        Assert.Empty(result.Diagnostics);
        var term = Assert.IsType<IntegerTerm>(Assert.Single(result.Clauses));
        Assert.Equal(expected, term.Value);
    }

    [Fact]
    public void ReadsTheEmptyListNameWithASpaceAsAFunctor()
    {
        var result = TermReader.ReadTerm("[ ](1)");
        Assert.Empty(result.Diagnostics);
        var term = Assert.IsType<CompoundTerm>(Assert.Single(result.Clauses));
        Assert.Equal("[]", term.Name);
        Assert.Equal(1, term.Arity);

        Assert.NotEmpty(TermReader.ReadTerm("[ ] (1)").Diagnostics);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReadsTheEmptyBraceNameWithASpaceAsAFunctor(PrologLanguageMode mode)
    {
        var result = TermReader.ReadTerm("{ }(a)", flags: new BytecodeProgram(mode).Flags);

        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal("{}(a)", Canonical(Assert.Single(result.Clauses)));
        Assert.NotEmpty(TermReader.ReadTerm("{ } (a)", flags: new BytecodeProgram(mode).Flags).Diagnostics);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void RedefinedBarKeepsItsOwnFunctor(PrologLanguageMode mode)
    {
        var result = TermReader.ReadProgram(":- op(1100, xfy, '|').\nX = (a|b).\n", flags: new BytecodeProgram(mode).Flags);

        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal("=(X,|(a,b))", Canonical(result.Clauses[^1]));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void OperatorLookaheadPreservesNamesAndResumesAtTheNextClause(PrologLanguageMode mode)
    {
        const string source = "- mod(a,b). X = \\+ ;(a,b).\n- mod(c,d). [ ](x).\n";
        var result = TermReader.ReadProgram(source, "operators.pl", flags: new BytecodeProgram(mode).Flags);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticIds.OperatorPriorityClash, diagnostic.Id);
        Assert.Equal(new SourceSpan(16, 2, 1, 17), diagnostic.Span);
        Assert.Equal(["-(mod(a,b))", "-(mod(c,d))", "[](x)"], result.Clauses.Select(Canonical));
        var prefix = Assert.IsType<CompoundTerm>(result.Clauses[1]);
        var operand = Assert.IsType<CompoundTerm>(Assert.Single(prefix.Arguments));
        var start = source.IndexOf("- mod(c", StringComparison.Ordinal);
        Assert.Equal(new SourceSpan(start, 1, 2, 1), prefix.NameSpan);
        Assert.Equal(new SourceSpan(start + 2, 3, 2, 3), operand.NameSpan);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void RemovingTheLastConversionRestoresUnconvertedNamesWithinTheSameRead(PrologLanguageMode mode)
    {
        const string source =
            """
                zed(z).
                :- char_conversion(z, x).
                zed(z).
                :- char_conversion('z', 'z').
                zed(z).
                """ + "\n";
        var flags = new BytecodeProgram(mode).Flags;
        flags.SetCharConversion(true);
        var result = TermReader.ReadProgram(source, characterConversions: new CharacterConversionTable(), flags: flags);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal("zed(z)", Canonical(result.Clauses[0]));
        Assert.Equal("xed(x)", Canonical(result.Clauses[2]));
        Assert.Equal("zed(z)", Canonical(result.Clauses[4]));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern, "X = - '.'(a,[])", "=(X,-(.(a,[])))")]
    [InlineData(PrologLanguageMode.StrictIso, "X = - '.'(a,[])", "=(X,-(.(a,[])))")]
    [InlineData(PrologLanguageMode.Modern, "- '->'(a,b)", "-(->(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "- '->'(a,b)", "-(->(a,b))")]
    [InlineData(PrologLanguageMode.Modern, "- ;(a,b)", "-(;(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "- ;(a,b)", "-(;(a,b))")]
    [InlineData(PrologLanguageMode.Modern, "- ','(a,b)", "-(,(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "- ','(a,b)", "-(,(a,b))")]
    [InlineData(PrologLanguageMode.Modern, "- '|'(a,b)", "-(|(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "- '|'(a,b)", "-(|(a,b))")]
    [InlineData(PrologLanguageMode.Modern, "- mod(a,b)", "-(mod(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "- mod(a,b)", "-(mod(a,b))")]
    [InlineData(PrologLanguageMode.Modern, "\\+ =(a,b)", "\\+(=(a,b))")]
    [InlineData(PrologLanguageMode.StrictIso, "\\+ =(a,b)", "\\+(=(a,b))")]
    public void PrefixOperatorsAcceptOperatorFunctorsAsOperands(PrologLanguageMode mode, string source, string expected)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = TermReader.ReadTerm(source, "operators.pl", flags: new BytecodeProgram(mode).Flags);

        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var term = Assert.Single(result.Clauses);
        Assert.Equal(expected, Canonical(term));
        Assert.Equal(new SourceSpan(0, source.Length, 1, 1), term.Span);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void PrefixPriorityClashBeforeOperatorFunctorRecoversAtNextClause(PrologLanguageMode mode)
    {
        var result = TermReader.ReadProgram("X = \\+ ;(a,b). ok.\n", "operators.pl", flags: new BytecodeProgram(mode).Flags);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticIds.OperatorPriorityClash, diagnostic.Id);
        Assert.Equal(new SourceSpan(4, 2, 1, 5), diagnostic.Span);
        Assert.Equal("ok", Canonical(Assert.Single(result.Clauses)));
    }

    [Theory]
    [InlineData("fy", 699, true)]
    [InlineData("fy", 700, false)]
    [InlineData("fx", 699, true)]
    [InlineData("fx", 700, false)]
    public void PrefixPriorityUsesTheCurrentOperatorTable(string type, int priority, bool accepted)
    {
        var result = TermReader.ReadProgram($":- op({priority}, {type}, pre).\nX = pre '->'(a,b).\n");
        if (accepted)
        {
            Assert.True(result.Success);
            Assert.Equal("=(X,pre(->(a,b)))", Canonical(result.Clauses[^1]));
        }
        else
        {
            Assert.Equal(DiagnosticIds.OperatorPriorityClash, Assert.Single(result.Diagnostics).Id);
        }
    }

    [Theory]
    [InlineData(@"X = (\+ ;(a,b)).", @"=(X,\+(;(a,b)))")]
    [InlineData(@"X = \+ ; (a,b).", @";(=(X,\+),,(a,b))")]
    [InlineData(@"X = \+ ;/**/(a,b).", @";(=(X,\+),,(a,b))")]
    [InlineData(@"X = (\+) ;(a,b).", @";(=(X,\+),,(a,b))")]
    [InlineData(@"X = \+ .", @"=(X,\+)")]
    public void PrefixPriorityPreservesGroupingAndBareOperatorAtomsInModern(string source, string expected) =>
        Assert.Equal(expected, ReadSingle(source));

    [Fact]
    public void PublicReaderDefaultsFollowTheSuppliedReadingFlags()
    {
        var strictAtom = TermReader.ReadTerm("X = xor", flags: new BytecodeProgram(PrologLanguageMode.StrictIso).Flags);
        var strictInfix = TermReader.ReadTerm("module - 1", flags: new BytecodeProgram(PrologLanguageMode.StrictIso).Flags);
        var modernAtom = TermReader.ReadTerm("X = xor", flags: new BytecodeProgram(PrologLanguageMode.Modern).Flags);
        var modernPrefix = TermReader.ReadTerm("module - 1", flags: new BytecodeProgram(PrologLanguageMode.Modern).Flags);

        Assert.Equal("=(X,xor)", Canonical(Assert.Single(strictAtom.Clauses)));
        Assert.Equal("-(module,1)", Canonical(Assert.Single(strictInfix.Clauses)));
        Assert.Equal("=(X,xor)", Canonical(Assert.Single(modernAtom.Clauses)));
        Assert.Equal("module(-1)", Canonical(Assert.Single(modernPrefix.Clauses)));
    }

    [Fact]
    public void StrictIsoRejectsAnAdjacentNumberAfterADoubleQuotedMinusAtom()
    {
        var strict = new BytecodeProgram(PrologLanguageMode.StrictIso).Flags;
        strict.SetDoubleQuotes(DoubleQuotesMode.Atom);
        var rejected = TermReader.ReadTerm("\"-\"1", "quoted.pl", flags: strict);

        Assert.False(rejected.Success);
        var diagnostic = Assert.Single(rejected.Diagnostics);
        Assert.Equal(DiagnosticIds.UnexpectedToken, diagnostic.Id);
        Assert.Equal(new SourceSpan(3, 1, 1, 4), diagnostic.Span);

        var modern = new BytecodeProgram(PrologLanguageMode.Modern).Flags;
        modern.SetDoubleQuotes(DoubleQuotesMode.Atom);
        var accepted = TermReader.ReadTerm("\"-\"1", flags: modern);
        Assert.Equal("-(1)", Canonical(Assert.Single(accepted.Clauses)));
    }

    [Fact]
    public void StrictIsoRequiresLayoutOrACommentAfterTheEndChar()
    {
        var strict = TermReader.ReadProgram("a.", flags: new BytecodeProgram(PrologLanguageMode.StrictIso).Flags);
        var modern = TermReader.ReadProgram("a.", flags: new BytecodeProgram(PrologLanguageMode.Modern).Flags);

        Assert.Equal(DiagnosticIds.MissingEndToken, Assert.Single(strict.Diagnostics).Id);
        Assert.True(modern.Success, string.Join("; ", modern.Diagnostics));
        Assert.Equal("a", Canonical(Assert.Single(modern.Clauses)));
        Assert.True(TermReader.ReadProgram("a.%", flags: new BytecodeProgram(PrologLanguageMode.StrictIso).Flags).Success);
    }

    [Theory]
    [InlineData("1.0e9999", 0, 8)]
    [InlineData("+1.0e9999", 1, 8)]
    [InlineData("-1.0e9999", 0, 9)]
    [InlineData("f(1.0e9999)", 2, 8)]
    public void ReportsFloatOverflowWithItsSourceSpan(string source, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(source);

        var result = TermReader.ReadTerm(source, "limit.pl");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticIds.FloatOverflow, diagnostic.Id);
        Assert.Equal(new SourceSpan(start, length, 1, start + 1), diagnostic.Span);
        Assert.Equal("limit.pl", diagnostic.FileName);
    }

    [Fact]
    public void CharacterConversionChangesOnlyUnquotedTokenText()
    {
        var conversions = new CharacterConversionTable();
        var flags = new PrologFlags();
        conversions.Set('z', 'x');
        flags.SetCharConversion(enabled: true);

        var result = TermReader.ReadTerm("fizz('fizz', \"fizz\")", characterConversions: conversions, flags: flags);

        Assert.True(result.Success);
        Assert.Equal("fixx(fizz,\"fizz\")", Canonical(Assert.Single(result.Clauses)));
    }

    [Fact]
    public void RepeatedNamesRespectConversionChangesAndQuoting()
    {
        const string fact = "fizz(fizz, 'fizz').\n";
        var source =
            string.Concat(Enumerable.Repeat(fact, 64))
            + ":- char_conversion(z, x).\n:- set_prolog_flag(char_conversion, on).\n"
            + fact
            + ":- set_prolog_flag(char_conversion, off).\n"
            + fact;
        var result = TermReader.ReadProgram(
            source,
            characterConversions: new CharacterConversionTable(),
            flags: new PrologFlags()
        );

        Assert.True(result.Success);
        Assert.Equal("fizz(fizz,fizz)", Canonical(result.Clauses[0]));
        Assert.Equal("fixx(fixx,fizz)", Canonical(result.Clauses[^3]));
        Assert.Equal("fizz(fizz,fizz)", Canonical(result.Clauses[^1]));
    }

    [Fact]
    public void CharacterConversionDirectivesAffectTheNextClauseFirstToken()
    {
        var conversions = new CharacterConversionTable();
        var flags = new PrologFlags();

        var result = TermReader.ReadProgram(
            """
            :- char_conversion(z, x).
            :- set_prolog_flag(char_conversion, on).
            fizz.
            """,
            characterConversions: conversions,
            flags: flags
        );

        Assert.True(result.Success);
        Assert.Equal("fixx", Canonical(result.Clauses[^1]));
    }

    [Fact]
    public void ARejectedOperatorDirectiveDoesNotPartiallyChangeTheReaderTable()
    {
        var operators = new OperatorTable();

        var result = TermReader.ReadProgram(":- op(100, xfx, [temporary_operator, ',']).", operators: operators);

        Assert.True(result.Success);
        Assert.False(operators.IsOperator("temporary_operator"));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void PunctuationConversionChangesAtClauseBoundaries(PrologLanguageMode mode)
    {
        var conversions = new CharacterConversionTable();
        var flags = new BytecodeProgram(mode).Flags;
        var result = TermReader.ReadProgram(
            """
            :- char_conversion('#', ',').
            :- set_prolog_flag(char_conversion, on).
            pair(a#b).
            :- char_conversion('#', '|').
            list([a#Tail]).
            :- set_prolog_flag(char_conversion, off).
            atom(#).
            """ + "\n",
            characterConversions: conversions,
            flags: flags
        );

        Assert.True(result.Success);
        Assert.Equal("pair(a,b)", Canonical(result.Clauses[2]));
        Assert.Equal("list(.(a,Tail))", Canonical(result.Clauses[4]));
        Assert.Equal("atom(#)", Canonical(result.Clauses[6]));
    }
}
