using System.Globalization;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    private const string ReaderOperators = """
        :- op(450, yfx, dp_left).
        :- op(600, xfy, dp_right).
        :- op(300, fy, dp_pre).
        :- op(250, yf, dp_post).

        """;

    private sealed record ReaderExample(string Name, string Text, string Tree)
    {
        internal string Source => Text + " .\n";
    }

    // Expected trees are constructed with the inputs. No DotProlog parser or
    // writer decides the grouping, decoded atom contents or variable identity.
    private static ReaderExample[] ReaderExamples(uint seed)
    {
        var next = SeedSequence(seed);
        var a = AtomText();
        var b = AtomText();
        var c = AtomText();
        var n = next(1000);
        var x = Atom(a);
        var y = Atom(b);
        var z = Atom(c);
        var digit = 65 + next(26);
        var decoded = Atom(a + (char)digit + b);
        var weak = next(2) == 0 ? "+" : "-";
        var strong = next(2) == 0 ? "*" : "//";
        const string invalid = "syntax_error";
        List<ReaderExample> cases =
        [
            new("precedence", $"{a} {weak} {b} {strong} {c}", Fun(weak, x, Fun(strong, y, z))),
            new("grouping", $"({a} {weak} {b}) {strong} {c}", Fun(strong, Fun(weak, x, y), z)),
            new("left", $"{a} dp_left {b} dp_left {c}", Fun("dp_left", Fun("dp_left", x, y), z)),
            new("right", $"{a} dp_right {b} dp_right {c}", Fun("dp_right", x, Fun("dp_right", y, z))),
            new(
                "prefix_postfix",
                $"dp_pre dp_pre {a} dp_post dp_post",
                Fun("dp_pre", Fun("dp_pre", Fun("dp_post", Fun("dp_post", x))))
            ),
            new("control", $"{a}, {b} ; {c}", Fun(";", Fun(",", x, y), z)),
            new("layout", $"{a}/* {b} */ + % {c}\n {n}", Fun("+", x, $"i({n})")),
            new(
                "sharing",
                $"f(X,_,[{a},X|T],_,T)",
                Fun("f", "v(0)", "v(1)", Fun(".", x, Fun(".", "v(0)", "v(2)")), "v(3)", "v(2)")
            ),
            new("quoted_functor", $"'A {a}.'({b},'')", Fun($"A {a}.", y, Atom(""))),
            new("doubled_quote", $"'{a}''{b}'", Atom($"{a}'{b}")),
            new("escaped_quote", $"'{a}\\'{b}'", Atom($"{a}'{b}")),
            new("backslash", $"'{a}\\\\{b}'", Atom($"{a}\\{b}")),
            new("control_chars", $"'{a}\\n\\t{b}'", Atom($"{a}\n\t{b}")),
            new("hex", $"'{a}\\x{digit:X}\\{b}'", decoded),
            new("octal", $"'{a}\\{Convert.ToString(digit, 8)}\\{b}'", decoded),
            new("quoted_data", $"'% {a} /* {b} */ .'", Atom($"% {a} /* {b} */ .")),
            new("nonassociative", $"{a} = {b} = {c}", invalid),
            new("adjacent", $"{a} {b}", invalid),
            new("trailing_comma", $"f({a},)", invalid),
            new("list_tail", $"[{a}|{b},{c}]", invalid),
            new("missing_argument", $"f(,{a})", invalid),
            new("mismatched", $"f({a}]", invalid),
            new("bad_escape", $"'{a}\\q{b}'", invalid),
            new("unterminated", $"'{a} {b}", invalid),
        ];

        for (var i = 0; i < 4; i++)
        {
            var (text, tree) = Expression(3, 1200);
            cases.Add(new($"tree{i}", text, tree));
        }
        return [.. cases];

        string AtomText() => "a" + next(10000).ToString(CultureInfo.InvariantCulture);

        // Generate the tree first. Only the x side of xfy/yfx forbids an
        // equal-priority operand. Parenthesize precisely when grouping needs it.
        (string Text, string Tree) Expression(int depth, int limit)
        {
            if (depth == 0)
            {
                var name = AtomText();
                return (name, Atom(name));
            }
            var kind = next(4);
            var (left, l) = Expression(
                depth - 1,
                kind switch
                {
                    0 => 450,
                    1 => 599,
                    _ => 999,
                }
            );
            var (right, r) = Expression(
                depth - 1,
                kind switch
                {
                    0 => 449,
                    1 => 600,
                    _ => 999,
                }
            );
            return kind switch
            {
                0 => (Group($"{left} dp_left {right}", 450), Fun("dp_left", l, r)),
                1 => (Group($"{left} dp_right {right}", 600), Fun("dp_right", l, r)),
                2 => ($"pair({left},{right})", Fun("pair", l, r)),
                _ => ($"[{left},{right}]", Fun(".", l, Fun(".", r, Atom("[]")))),
            };

            string Group(string text, int priority) => priority > limit ? $"({text})" : text;
        }
    }

    // Code points make quotes, controls and operator names unambiguous in a
    // single-line trace. Variable indices restart at zero for every read.
    private static string Codes(string text) => $"[{string.Join(",", text.EnumerateRunes().Select(r => r.Value))}]";

    private static string Atom(string name) => $"a({Codes(name)})";

    private static string Fun(string name, params string[] arguments) => $"c({Codes(name)},[{string.Join(",", arguments)}])";

    private static string ReaderTree(object term)
    {
        Dictionary<string, int> variables = new(StringComparer.Ordinal);
        return Walk(term);

        string Variable(string name)
        {
            if (!variables.TryGetValue(name, out var id))
                variables.Add(name, id = variables.Count);
            return $"v({id})";
        }
        string Walk(object node) =>
            node switch
            {
                AtomTerm atom => Atom(atom.Name),
                PrologAtom atom => Atom(atom.Name),
                IntegerTerm number => $"i({number.Value})",
                PrologInteger number => $"i({number.Value})",
                VariableTerm v => Variable(v.IsAnonymous ? $"#{v.Span.Start}" : v.Name),
                PrologVariable v => Variable(v.Name),
                CompoundTerm f => Fun(f.Name, f.Arguments.Select(Walk).ToArray()),
                PrologCompound f => Fun(f.Name, f.Arguments.Select(Walk).ToArray()),
                _ => throw new InvalidDataException($"Unsupported reader term {node}."),
            };
    }

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public void SeededReaderMatchesModel(uint seed)
    {
        var cases = ReaderExamples(seed);
        Assert.Equal(28, cases.Length);
        Assert.Distinct(cases.Select(item => item.Name));
        SaveReaderInputs(seed, cases);
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
        {
            using var errors = new StringWriter();
            using var engine = new PrologEngine(mode) { Error = errors };
            engine.Machine.CancellationToken = TestContext.Current.CancellationToken;
            engine.ConsultOrThrow(ReaderOperators, "operators.pl");
            using var trace = ReaderReport(seed, mode.ToString());
            foreach (var item in cases)
                CheckReaderCase(engine, item, trace, $"seed {seed}/{mode}/{item.Name} input {item.Text}");
            Assert.Empty(errors.ToString());
        }
    }

    private static void CheckReaderCase(PrologEngine engine, ReaderExample item, TextWriter? trace, string label)
    {
        var parsed = TermReader.ReadProgram(
            item.Source,
            "reader.pl",
            engine.Program.Operators.Copy(),
            flags: engine.Program.Flags.Copy()
        );
        if (item.Tree == "syntax_error")
        {
            Assert.True(
                !parsed.Success
                    && parsed.Diagnostics.Any(d => d.FileName == "reader.pl" && d.Severity == DiagnosticSeverity.Error),
                label
            );
            // An open quote consumes the rest of the file, including the sentinel.
            var recover = item.Name != "unterminated";
            var text = recover ? item.Source + "reader_next.\n" : item.Source;
            using var input = new StringReader(text);
            engine.Input = input;
            Assert.True(
                engine
                    .Query(
                        "catch((read_term(user_input,_,[]), R = accepted),error(syntax_error(_),_),R = rejected), R == rejected"
                    )
                    .Prove(),
                label
            );
            if (recover)
            {
                Assert.True(engine.Query("read_term(user_input,reader_next,[])").Prove(), label);
                var recovered = TermReader.ReadProgram(
                    text,
                    "reader.pl",
                    engine.Program.Operators.Copy(),
                    flags: engine.Program.Flags.Copy()
                );
                Assert.True(
                    !recovered.Success
                        && recovered.Clauses.Count > 0
                        && recovered.Clauses[^1] is AtomTerm { Name: "reader_next" },
                    label
                );
            }
            trace?.WriteLine($"{item.Name} syntax_error");
            return;
        }

        var sourceTree = CheckParsed(parsed, "source");
        trace?.WriteLine($"{item.Name} {sourceTree}");
        foreach (var writer in new[] { "writeq", "write_canonical" })
        {
            using var input = new StringReader(item.Source);
            using var output = new StringWriter();
            engine.Input = input;
            engine.Output = output;
            var row = Assert.Single(engine.Query($"read_term(user_input,T,[]), {writer}(T)").Solutions());
            var observed = ReaderTree(row["T"]);
            Assert.True(observed == item.Tree, $"{label} stream expected {item.Tree}, got {observed}");
            Assert.True(engine.Query("read_term(user_input,end_of_file,[])").Prove(), label);
            var printed = output.ToString();
            trace?.WriteLine($"  {writer} {printed}");
            CheckParsed(
                TermReader.ReadTerm(printed, "roundtrip.pl", engine.Program.Operators.Copy(), flags: engine.Program.Flags.Copy()),
                $"{writer} printed {printed}"
            );
            using var roundtrip = new StringReader(printed + " .\n");
            engine.Input = roundtrip;
            var reread = Assert.Single(engine.Query("read_term(user_input,T,[])").Solutions());
            Assert.True(ReaderTree(reread["T"]) == item.Tree, $"{label} rereading {writer} output {printed}");
        }
        string CheckParsed(ParseResult result, string route)
        {
            Assert.True(result.Success && result.Clauses.Count == 1, $"{label} {route} {string.Join("\n", result.Diagnostics)}");
            var observed = ReaderTree(result.Clauses[0]);
            Assert.True(observed == item.Tree, $"{label} {route} expected {item.Tree}, got {observed}");
            return observed;
        }
    }

    // Only the input codes cross the oracle boundary. SWI reads the data in
    // separate streams so that malformed input cannot consume another sample.
    private const string ReaderDriver = """
        tree('$VAR'(N), v(N)) :- !.
        tree([], a([91,93])) :- !.
        tree([H|T], c([46],[A,B])) :- !, tree(H,A), tree(T,B).
        tree(A, a(Cs)) :- atom(A), !, atom_codes(A,Cs).
        tree(I, i(I)) :- integer(I), !.
        tree(T, c(Cs,Args)) :- T =.. [F|Xs], atom_codes(F,Cs), maplist(tree,Xs,Args).
        probe(S, Result) :-
            catch((read_term(S,T,[syntax_errors(error)]), read_term(S,end_of_file,[]),
                   numbervars(T,0,_), tree(T,Result)),
                  error(syntax_error(_),_), Result = syntax_error).
        run :-
            forall(sample(Name,Codes),
                   (string_codes(Text,Codes),
                    setup_call_cleanup(open_string(Text,S),probe(S,R),close(S)),
                    write(Name), write(' '), write_canonical(R), nl)).
        """;

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public async Task SeededReaderMatchesSwi(uint seed)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 for SWI comparisons."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        var cases = ReaderExamples(seed);
        var source = new StringBuilder(ReaderOperators).AppendLine(ReaderDriver);
        foreach (var item in cases)
            source.AppendLine($"sample({item.Name},{Codes(item.Source)}).");
        var directory = Directory.CreateTempSubdirectory("dotprolog-reader-");
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, "reader.pl"),
                source.ToString(),
                TestContext.Current.CancellationToken
            );
            var (exit, log) = await ChildProcess.RunAsync(
                swipl!,
                ["-f", "none", "-q", "-s", "reader.pl", "-g", "run", "-t", "halt"],
                directory.FullName,
                timeout: TimeSpan.FromSeconds(15)
            );
            using var trace = ReaderReport(seed, "swi");
            if (trace != null)
                await trace.WriteAsync(log);
            Assert.True(exit == 0, $"SWI reader seed {seed} failed. {log}");
            var lines = log.ReplaceLineEndings("\n").Split('\n');
            Assert.True(
                lines.Length == cases.Length + 1 && lines[^1].Length == 0,
                $"Invalid SWI reader trace for seed {seed}. {log}"
            );
            for (var i = 0; i < cases.Length; i++)
            {
                var item = cases[i];
                var expected = $"{item.Name} {item.Tree}";
                Assert.True(
                    lines[i] == expected,
                    $"SWI reader seed {seed} input {item.Text}\nExpected {expected}\nGot {lines[i]}"
                );
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static StreamWriter? ReaderReport(uint seed, string name)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_SWI_REPORT_DIRECTORY") is not { Length: > 0 } directory)
            return null;
        Directory.CreateDirectory(directory);
        return File.CreateText(Path.Combine(directory, $"reader-{seed}-{name}.txt"));
    }

    private static void SaveReaderInputs(uint seed, ReaderExample[] cases)
    {
        using var report = ReaderReport(seed, "inputs");
        report?.Write(ReaderOperators);
        foreach (var item in cases)
            report?.Write($"% {item.Name}\n{item.Source}");
    }
}
