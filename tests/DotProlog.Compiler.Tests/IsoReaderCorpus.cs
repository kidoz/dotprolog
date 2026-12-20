using System.Numerics;
using System.Text;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>Original Part 1 clause 6 cases. Expected trees never pass through the Prolog parser.</summary>
internal static class IsoReaderCorpus
{
    // Null means the input is rejected. Keep the end token separate so the exact same suffix
    // can terminate either a read-term or a fact containing that term as data.
    private sealed record Case(
        string Id,
        string Text,
        PrologValue? Strict,
        PrologValue? Modern,
        DoubleQuotesMode Quotes = DoubleQuotesMode.Chars,
        string End = " .\n",
        string Setup = "",
        string Error = "syntax_error(_)"
    );

    private static readonly Dictionary<string, Case> Corpus = Numbers()
        .Concat(QuotedText())
        .Concat(Terms())
        .Concat(Operators())
        .Concat(Layout())
        .ToDictionary(c => c.Id, StringComparer.Ordinal);

    internal static IEnumerable<string> Ids => Corpus.Keys;

    internal static void CheckInventory()
    {
        Assert.Equal(Corpus.Count, Corpus.Values.Select(c => (c.Text + c.End, c.Quotes, c.Setup)).Distinct().Count());
        Assert.Equal(600, Corpus.Count);
        Assert.Equal(180, Corpus.Values.Count(c => c.Strict is null));
        Assert.Equal(148, Corpus.Values.Count(c => c.Modern is null));
    }

    internal static void CheckSource(string id, PrologLanguageMode mode)
    {
        var item = Corpus[id];
        var expected = mode == PrologLanguageMode.StrictIso ? item.Strict : item.Modern;
        var input = item.Text + item.End;
        using var engine = new PrologEngine(mode, new PrologFlagOverrides { DoubleQuotes = item.Quotes });
        if (item.Setup.Length != 0)
        {
            engine.ConsultOrThrow(item.Setup, "operators.pl");
        }

        // Check the complete source including layout and the actual end of input.
        // The single-term host API allows an implicit terminator, unlike source text.
        var parsed = TermReader.ReadProgram(
            input,
            "reader.pl",
            engine.Program.Operators.Copy(),
            flags: engine.Program.Flags.Copy()
        );
        if (expected is null)
        {
            Assert.False(parsed.Success, $"Source accepted {input}");
            Assert.NotEmpty(parsed.Diagnostics);
        }
        else
        {
            Assert.True(parsed.Success, string.Join("\n", parsed.Diagnostics));
            Assert.Single(parsed.Clauses);
            // Quarantine operator terms, directives and variables as data during consultation.
            engine.ConsultOrThrow($"reader_value(({item.Text})){item.End}", "value.pl");
            CheckTerm(expected, Assert.Single(engine.Query("reader_value(T)").Solutions())["T"]);
        }
    }

    internal static void CheckStream(string id, PrologLanguageMode mode)
    {
        var item = Corpus[id];
        var expected = mode == PrologLanguageMode.StrictIso ? item.Strict : item.Modern;
        using var engine = new PrologEngine(mode, new PrologFlagOverrides { DoubleQuotes = item.Quotes });
        if (item.Setup.Length != 0)
            engine.ConsultOrThrow(item.Setup, "operators.pl");

        using var input = new StringReader(item.Text + item.End);
        engine.Input = input;
        if (expected is null)
        {
            var goal =
                $"catch((read_term(user_input, _, []) -> R = accepted ; R = failed), error({item.Error}, _), R = rejected), R == rejected";
            Assert.Single(engine.Query(goal).Solutions());
        }
        else
        {
            var answer = Assert.Single(engine.Query("read_term(user_input, T, [])").Solutions());
            CheckTerm(expected, answer["T"]);
            Assert.Single(engine.Query("read_term(user_input, end_of_file, [])").Solutions());
        }
    }

    private static void CheckTerm(PrologValue expected, PrologValue actual)
    {
        Dictionary<string, string> variables = new(StringComparer.Ordinal);
        Check(expected, actual);

        void Check(PrologValue pattern, PrologValue value)
        {
            if (pattern is PrologVariable variable)
            {
                var name = Assert.IsType<PrologVariable>(value).Name;
                if (variables.TryGetValue(variable.Name, out var previous))
                {
                    Assert.Equal(previous, name);
                }
                else
                {
                    Assert.DoesNotContain(name, variables.Values);
                    variables.Add(variable.Name, name);
                }
            }
            else if (pattern is PrologCompound compound)
            {
                var term = Assert.IsType<PrologCompound>(value);
                Assert.Equal(compound.Name, term.Name);
                Assert.Equal(compound.Arguments.Count, term.Arguments.Count);
                for (var i = 0; i < compound.Arguments.Count; i++)
                {
                    Check(compound.Arguments[i], term.Arguments[i]);
                }
            }
            else
            {
                Assert.Equal(pattern, value);
            }
        }
    }

    private static Case Both(string id, string text, PrologValue? value, string end = " .\n") =>
        new(id, text, value, value, End: end);

    private static PrologAtom Atom(string name) => new(name);

    private static PrologInteger Int(long value) => new(value);

    private static PrologCompound Term(string name, params PrologValue[] args) => new(name, args);

    private static PrologValue ListOf(params PrologValue[] values) =>
        values.Reverse().Aggregate<PrologValue, PrologValue>(Atom("[]"), (tail, head) => Term(".", head, tail));

    private static IEnumerable<Case> Numbers()
    {
        // 6.1.2 c, 6.3.1.2, 6.4.4. Cross radix and sign with representation boundaries.
        foreach (var value in new long[] { 0, 1, 7, 8, 15, 16, 255, 256, 65535, 65536, 2147483648, 9007199254740993 })
        {
            foreach (var (prefix, radix) in new[] { ("", 10), ("0b", 2), ("0o", 8), ("0x", 16) })
            {
                var literal = prefix + Convert.ToString(value, radix);
                yield return Both("integer." + literal, literal, Int(value));
                yield return Both("negative." + literal, "- " + literal, Int(-value));
            }
        }
        var huge = new PrologBigInteger(BigInteger.One << 80);
        yield return Both("integer.big-decimal", "1208925819614629174706176", huge);
        yield return Both("integer.big-hex", "0x100000000000000000000", huge);
        yield return Both("integer.leading-zero", "00083", Int(83));
        yield return Both("integer.quoted-minus", "'-'23", Int(-23));
        yield return Both("integer.comment-minus", "- /* gap */ 23", Int(-23));
        yield return Both("integer.minus-compound", "-(23)", Term("-", Int(23)));
        yield return Both("integer.plus", "+23", Term("+", Int(23)));
        yield return Both("integer.plus-quoted", "'+'23", Term("+", Int(23)));
        yield return new("integer.rational", "5r7", null, new PrologRational(5, 7));
        yield return new("integer.xor", "0xor 3", null, Term("xor", Int(0), Int(3)));
        foreach (
            var spelling in new[]
            {
                "0b",
                "0b2",
                "0b102",
                "0o",
                "0o8",
                "0o78",
                "0x",
                "0xG",
                "0x2g",
                "0X10",
                "0B11",
                "0O17",
                "12abc",
                "0''",
            }
        )
        {
            yield return Both("bad-integer." + spelling, spelling, null);
        }

        foreach (var c in "Az0 ,.;%()[]{}/!|\"`λ😀".EnumerateRunes())
        {
            yield return Both($"character.U{c.Value:X}", "0'" + c, Int(c.Value));
        }
        yield return Both("character.apostrophe", "0'''", Int(39));
        yield return Both("character.escape-quote", @"0'\'", Int(39));
        yield return Both("character.backslash", @"0'\\", Int(92));
        yield return Both("character.raw-tab", "0'\t", null);
        yield return Both("character.raw-newline", "0'\n", null);

        // 6.1.2 d and 6.4.5. Assert a float even when its value is integral.
        foreach (
            var (literal, value) in new (string, double)[]
            {
                ("0.0", 0),
                ("-0.0", 0),
                ("01.250", 1.25),
                ("- 2.5", -2.5),
                ("1.5e2", 150),
                ("1.5E+2", 150),
                ("1.5E-2", 0.015),
                ("0001.0e00", 1),
                ("0.1", 0.1),
                ("1.0e-500", 0),
                ("5.0e-324", double.Epsilon),
                ("1.7976931348623157e308", double.MaxValue),
                ("9007199254740993.0", 9007199254740992.0),
            }
        )
        {
            yield return Both("float." + literal, literal, new PrologFloat(value));
        }
        foreach (var spelling in new[] { ".5", "1e3", "1E+3", "1.0e", "1.0e+", "1.0E-", "1.2e 3" })
        {
            yield return Both("bad-float." + spelling, spelling, null);
        }
        yield return new("bad-float.1.0e400", "1.0e400", null, null, Error: "representation_error(max_float)");
        yield return new("float.dot-after-fraction", "1.2.3", null, Term(".", new PrologFloat(1.2), Int(3)));
        yield return new("float.dot-operator", "1.e3", null, Term(".", Int(1), Atom("e3")));
    }

    private static IEnumerable<Case> QuotedText()
    {
        // 6.4.2.1, 6.4.4, 6.4.6. A symbolic control escape ends at its letter.
        foreach (var (letter, c) in "abfnrtv".Zip("\a\b\f\n\r\t\v"))
        {
            var escape = "\\" + letter;
            yield return Both("control.atom." + letter, $"'{escape}'", Atom(c.ToString()));
            yield return Both("control.code." + letter, "0'" + escape, Int(c));
            yield return Both("control.list." + letter, $"\"{escape}\"", ListOf(Atom(c.ToString())));
            yield return Both("control.escaped-quote." + letter, $"'{escape}\\''", Atom(c + "'"));
            yield return Both("control.escaped-double." + letter, $"\"{escape}\\\"\"", ListOf(Atom(c.ToString()), Atom("\"")));
            yield return Both("control.invalid-next." + letter, $"\"{escape}\\|b\"", null);
            yield return Both("control.trailing-slash." + letter, $"'{escape}\\'", null);
            yield return Both("control.bad-code." + letter, "0'" + escape + "\\", null);
        }
        foreach (var code in new[] { 0, 7, 10, 32, 39, 65, 92, 255, 256, 0xD7FF, 0xE000, 0xFFFF, 0x10000, 0x1F642, 0x10FFFF })
        {
            var character = char.ConvertFromUtf32(code);
            foreach (var radix in new[] { 8, 16 })
            {
                var digits = Convert.ToString(code, radix);
                var escape = (radix == 8 ? "\\" : "\\x") + digits;
                var key = $"base{radix}.{digits}";
                yield return Both("escape." + key, $"'{escape}\\'", Atom(character));
                yield return Both("escape-code." + key, "0'" + escape + "\\", Int(code));
                yield return Both("unclosed." + key, $"'{escape}'", null);
            }
        }
        foreach (
            var escape in new[]
            {
                @"\x\",
                @"\xg\",
                @"\xd800\",
                @"\xdfff\",
                @"\x110000\",
                @"\8\",
                @"\o",
                @"\s",
                @"\d",
                @"\z",
                @"\ ",
            }
        )
        {
            yield return Both("bad-escape." + escape, "'" + escape + "'", null);
        }
        yield return Both("quote.doubled", "'we''re'", Atom("we're"));
        yield return Both("quote.adjacent-controls", @"'\t\n'", Atom("\t\n"));
        yield return Both("quote.control-then-slash", @"'p\n\\q'", Atom("p\n\\q"));
        yield return Both("quote.control-then-hex", @"'\n\x41\'", Atom("\nA"));
        yield return Both("quote.continuation", "'ab\\\ncd'", Atom("abcd"));
        yield return Both("quote.raw-newline", "'ab\ncd'", null);
        yield return Both("quote.raw-tab", "'ab\tcd'", null);
        yield return Both("quote.unclosed", "'open", null);
        yield return Both("quote.unclosed-double", "\"open", null);
        yield return new("extension.escape", @"'\e'", null, Atom("\u001b"));
        yield return new("extension.short-unicode", @"'\u03bb'", null, Atom("λ"));
        yield return new("extension.long-unicode", @"'\U0001F642'", null, Atom("🙂"));
        yield return new("extension.backquote", "`key`", null, Atom("key"));
        yield return new("extension.backquote-doubled", "`a``b`", null, Atom("a`b"));

        // 6.3.7 and Cor.1. Lists use Unicode scalar values, including supplementary characters.
        foreach (
            var (id, literal, value) in new[]
            {
                ("empty", "\"\"", ""),
                ("ascii", "\"cat\"", "cat"),
                ("doubled", "\"a\"\"b\"", "a\"b"),
                ("continuation", "\"a\\\nb\"", "ab"),
                ("scalar", "\"a🙂\"", "a🙂"),
                ("control", "\"\\tA\"", "\tA"),
                ("hex", "\"\\x3bb\\\"", "λ"),
                ("slash", "\"\\\\\"", "\\"),
            }
        )
        {
            foreach (var quotes in new[] { DoubleQuotesMode.Chars, DoubleQuotesMode.Codes, DoubleQuotesMode.Atom })
            {
                var expected = quotes switch
                {
                    DoubleQuotesMode.Atom => Atom(value),
                    DoubleQuotesMode.Codes => ListOf(value.EnumerateRunes().Select(c => Int(c.Value)).ToArray()),
                    _ => ListOf(value.EnumerateRunes().Select(c => Atom(c.ToString())).ToArray()),
                };
                yield return new($"double-quote.{quotes}.{id}", literal, expected, expected, quotes);
            }
        }
        yield return new("double-quote.minus", "\"-\"1", null, Term("-", Int(1)), DoubleQuotesMode.Atom);
        var plus = Term("+", Int(1), Int(2));
        yield return new("double-quote.infix", "1 \"+\" 2", plus, plus, DoubleQuotesMode.Atom);
    }

    private static IEnumerable<Case> Terms()
    {
        // 6.1.2 a-b, 6.3.2, 6.4.2-3. Variable labels in the oracle identify sharing only.
        foreach (
            var name in new[]
            {
                "p",
                "a0",
                "a_B",
                "a__",
                "π",
                "中文",
                "𝑎bc",
                "!",
                ";",
                "[]",
                "{}",
                "#",
                "++",
                "...",
                "@",
                "$&",
                "=:=",
            }
        )
        {
            yield return Both("name." + name, name, Atom(name));
        }
        foreach (var name in new[] { "", "0", "_", "X", "a.b", "a b", "a,b", "/*text*/", "%", "|", "[]", "{}", "😀", "𝑎bc" })
        {
            yield return Both("quoted-name." + name, "'" + name + "'", Atom(name));
        }
        foreach (var name in new[] { "a١", "e\u0301", "a²", "😀" })
        {
            yield return new("extended-name." + name, name, null, Atom(name));
        }
        var a = Atom("a");
        var b = Atom("b");
        var x = new PrologVariable("first");
        var y = new PrologVariable("second");
        foreach (var name in new[] { "X", "_X", "X0", "A_b", "_0", "__", "Σ" })
        {
            yield return Both("variable." + name, $"pair({name},{name})", Term("pair", x, x));
        }
        yield return Both("variable.anonymous", "pair(_,_)", Term("pair", x, y));
        yield return Both("variable.case", "pair(X,x)", Term("pair", x, Atom("x")));
        yield return Both("variable.shared-tail", "f(X,[Y,X|Y])", Term("f", x, Term(".", y, Term(".", x, y))));

        // 6.3.3, 6.3.5 and 6.3.6. Distinguish list tails, comma terms and argument separators.
        yield return Both("functor.quoted", "'two words'(a,b)", Term("two words", a, b));
        yield return Both("functor.empty-list", "[ ](a)", Term("[]", a));
        yield return Both("functor.empty-braces", "{ }(b)", Term("{}", b));
        yield return Both("functor.spaced-braces", "{ }(a)", Term("{}", a));
        yield return Both("functor.adjacent-braces", "{}(a)", Term("{}", a));
        yield return Both("functor.detached-braces", "{ } (a)", null);
        yield return Both("functor.detached-list", "[ ] (a)", null);
        yield return Both("functor.comma", "f((a,b),c)", Term("f", Term(",", a, b), Atom("c")));
        yield return Both("functor.operator", "- '->'(a,b)", Term("-", Term("->", a, b)));
        yield return Both("functor.graphic", "++(a,b)", Term("++", a, b));
        yield return Both("list.layout", "[ /* empty */ ]", Atom("[]"));
        yield return Both("list.one", "[a]", ListOf(a));
        yield return Both("list.two", "[a,b]", ListOf(a, b));
        yield return Both("list.tail", "[a|b]", Term(".", a, b));
        yield return Both("list.nested", "[[a],b|[]]", ListOf(ListOf(a), b));
        yield return Both("list.comma", "[(a,b)]", ListOf(Term(",", a, b)));
        yield return Both("list.quoted-bar", "['|']", ListOf(Atom("|")));
        yield return Both("braces.layout", "{ /*empty*/ }", Atom("{}"));
        yield return Both("braces.comma", "{a,b}", Term("{}", Term(",", a, b)));
        yield return Both("braces.nested", "{{a}}", Term("{}", Term("{}", a)));
        foreach (
            var bad in new[]
            {
                "()",
                "(a",
                "a)",
                "a b",
                "f()",
                "f (a)",
                "f/**/(a)",
                "f(a,)",
                "f(,a)",
                "f(a,,b)",
                "f(a;b)",
                "f(a|b)",
                "f(X)(b)",
                "X(a)",
                "1(a)",
                "[",
                "[a",
                "[a,]",
                "[,a]",
                "[a,,b]",
                "[|a]",
                "[a|]",
                "[a|b,c]",
                "[a|b|c]",
                "[a;b]",
                "[a)",
                "{a",
                "{,}",
                "{a,}",
                "{a]",
                "|",
                ",",
            }
        )
        {
            yield return Both("bad-term." + bad, bad, null);
        }
    }

    private static IEnumerable<Case> Operators()
    {
        // 6.3.1.3, 6.3.4 and Cor.2. Test tree shape, including association at equal priority.
        var a = Atom("a");
        var b = Atom("b");
        var c = Atom("c");
        foreach (var op in new[] { "+", "-", "*", "/", "//", "mod", "rem", "<<", ">>", "/\\", "\\/" })
        {
            yield return Both("left." + op, $"a {op} b {op} c", Term(op, Term(op, a, b), c));
        }
        foreach (var op in new[] { "^", ":", ",", ";", "->", "|" })
        {
            yield return Both("right." + op, $"a {op} b {op} c", Term(op, a, Term(op, b, c)));
        }
        foreach (var op in new[] { "=", "==", "\\=", "@<", "=:=", "=\\=", "<", "=<", ">", ">=", "is", "=..", "**", ":-", "-->" })
        {
            yield return Both("nonassoc." + op, $"a {op} b {op} c", null);
            yield return Both("bracketed." + op, $"(a {op} b) {op} c", Term(op, Term(op, a, b), c));
        }
        foreach (var op in new[] { "+", "-", "*", "=", ";", ":-", "mod" })
        {
            yield return new("operand." + op, $"a = {op}", null, Term("=", a, Atom(op)));
            yield return Both("grouped." + op, $"a = ({op})", Term("=", a, Atom(op)));
            yield return Both("argument." + op, $"f({op})", Term("f", Atom(op)));
        }
        yield return Both("precedence.product", "a+b*c", Term("+", a, Term("*", b, c)));
        yield return Both("precedence.sum", "(a+b)*c", Term("*", Term("+", a, b), c));
        yield return Both("precedence.control", "a,b;c", Term(";", Term(",", a, b), c));
        yield return Both("precedence.conditional", "a->b;c", Term(";", Term("->", a, b), c));
        yield return Both("bar.grouped", "(a | b) | c", Term("|", Term("|", a, b), c));
        yield return Both("precedence.prefix", @"a = \+ ;(a,b)", null);
        yield return Both("precedence.bracketed-prefix", @"a = (\+ ;(a,b))", Term("=", a, Term(@"\+", Term(";", a, b))));
        yield return new("extension.soft-cut", "a *-> b", null, Term("*->", a, b));
        yield return new("extension.dot", "a.b", null, Term(".", a, b));

        // A declared operator may also be the functor immediately after a prefix.
        var variable = new PrologVariable("left");
        yield return Both("prefix.arrow", "X = - '->'(a,b)", Term("=", variable, Term("-", Term("->", a, b))));
        yield return Both("prefix.semicolon", "f(- ;(a,b))", Term("f", Term("-", Term(";", a, b))));
        yield return Both("prefix.mod", "- mod(a,b)", Term("-", Term("mod", a, b)));
        yield return Both("prefix.equal", @"\+ =(a,b)", Term(@"\+", Term("=", a, b)));
        yield return Both("prefix.comma", "- ','(a,b)", Term("-", Term(",", a, b)));
        yield return Both("prefix.minus", "- '-'(a)", Term("-", Term("-", a)));
        yield return Both("prefix.rule", "- :-(a)", Term("-", Term(":-", a)));
        yield return Both("infix.mod", "a - mod(a,b)", Term("-", a, Term("mod", a, b)));

        // Operator declarations affect token boundaries and the resulting functor.
        yield return Both("operand.xor", "X = xor", Term("=", variable, Atom("xor")));
        yield return new("operand.module", "module - 1", Term("-", Atom("module"), Int(1)), Term("module", Int(-1)));
        var postfix = Term("r3", Int(1));
        yield return new("postfix.r3", "1r3", postfix, postfix, Setup: ":- op(200,xf,r3).\n");
        var bar = Term("=", variable, Term("|", a, b));
        foreach (var priority in new[] { 1001, 1100, 1105 })
        {
            yield return new($"bar.{priority}", "X = (a|b)", bar, bar, Setup: $":- op({priority},xfy,'|').\n");
        }

        // An x operand at priority 1 can only be a term of priority 0.
        const string tight = ":- op(1, xfx, joins).\n";
        var numbers = Term("joins", Int(1), Int(2));
        var x = new PrologVariable("shared");
        var variables = Term("joins", x, x);
        yield return new("tight.numbers", "1 joins 2", numbers, numbers, Setup: tight);
        yield return new("tight.variables", "X joins X", variables, variables, Setup: tight);
        var anonymous = Term("joins", new PrologVariable("left"), new PrologVariable("right"));
        yield return new("tight.anonymous", "_ joins _", anonymous, anonymous, Setup: tight);
        yield return new("tight.chain", "1 joins 2 joins 3", null, null, Setup: tight);

        const string prefix = ":- op(500, fy, pre).\n";
        var binary = Term("pre", a, b);
        var unary = Term("pre", Term(",", a, b));
        yield return new("prefix.adjacent", "pre(a,b)", binary, binary, Setup: prefix);
        yield return new("prefix.separated", "pre (a,b)", unary, unary, Setup: prefix);
        var argument = Term("f", Term("joins", a, b));
        yield return new("argument.999", "f(a joins b)", argument, argument, Setup: ":- op(999, xfx, joins).\n");
        yield return new("argument.1000", "f(a joins b)", null, null, Setup: ":- op(1000, xfx, joins).\n");
        yield return Both("graphic.longest", "a**b", Term("**", a, b));

        foreach (
            var (spec, text, tree) in new (string, string, PrologValue?)[]
            {
                ("fx", "opx opx a", null),
                ("fy", "opx opx a", Term("opx", Term("opx", a))),
                ("xf", "a opx opx", null),
                ("yf", "a opx opx", Term("opx", Term("opx", a))),
                ("xfx", "a opx b opx c", null),
                ("xfy", "a opx b opx c", Term("opx", a, Term("opx", b, c))),
                ("yfx", "a opx b opx c", Term("opx", Term("opx", a, b), c)),
            }
        )
        {
            yield return new("declared." + spec, text, tree, tree, Setup: $":- op(500,{spec},opx).\n");
        }
    }

    private static IEnumerable<Case> Layout()
    {
        // 6.2.1-2, 6.4.1, 6.4.8, 6.5.4 and Cor.3. No implicit newline in EOF cases.
        var atom = Atom("node");
        foreach (var space in " \t\n\v\f\r")
        {
            yield return Both($"layout.U{(int)space:X4}", space + "node", atom);
            yield return Both($"end.U{(int)space:X4}", "node", atom, "." + space);
        }
        foreach (var space in "\u0085\u00a0\u2003\u2028")
        {
            yield return new($"extra-layout.U{(int)space:X4}", space + "node", null, atom);
            yield return new($"extra-end.U{(int)space:X4}", "node", null, atom, End: "." + space);
        }
        yield return Both("layout.before", "/*head*/node", atom);
        yield return Both("layout.line", "% comment\nnode", atom);
        yield return Both("layout.after", "node", atom, ". /*tail*/");
        yield return Both("layout.comment", "node", atom, ".%tail");
        yield return Both("layout.empty-comment", "node", atom, ".%");
        yield return Both("layout.no-nesting", "/* one /* two */ node", atom);
        yield return Both("layout.unclosed", "/* broken", null);
        yield return Both("layout.trailing-graphic", "node", null, "./*tail*/");
        yield return Both("end.absent", "node", null, "");
        yield return new("end.eof", "node", null, atom, End: ".");
    }
}
