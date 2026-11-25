using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary><c>format/1</c>, <c>format/2</c>, and <c>format/3</c>, directive by directive.</summary>
public sealed class FormatTests
{
    [Theory]
    [InlineData("format(\"plain\")", "plain")]
    [InlineData("format(\"~w\", [foo(X)])", "foo(_G7)")]
    [InlineData("format(\"~w\", hello)", "hello")]
    [InlineData("format(\"~a\", ['a b'])", "a b")]
    [InlineData("format(\"~q\", ['a b'])", "'a b'")]
    [InlineData("format(\"~w and ~w\", [1, 2])", "1 and 2")]
    [InlineData("format(\"~d\", [42])", "42")]
    [InlineData("format(\"~2d\", [1234])", "12.34")]
    [InlineData("format(\"~2d\", [-1234])", "-12.34")]
    [InlineData("format(\"~2d\", [7])", "0.07")]
    [InlineData("format(\"~*d\", [2, 1234])", "12.34")]
    [InlineData("format(\"~D\", [1234567])", "1,234,567")]
    [InlineData("format(\"~2f\", [3.14159])", "3.14")]
    [InlineData("format(\"~*f\", [2, 3.14159])", "3.14")]
    [InlineData("format(\"~0f\", [3.7])", "4")]
    [InlineData("format(\"~e\", [1234.5])", "1.234500e+03")]
    [InlineData("format(\"~s\", [[104, 105]])", "hi")]
    [InlineData("format(\"~s\", [[h, i]])", "hi")]
    [InlineData("format(\"~c\", [0'x])", "x")]
    [InlineData("format(\"~3c\", [0'x])", "xxx")]
    [InlineData("format(\"~*c\", [3, 0'y])", "yyy")]
    [InlineData("format(\"~~\")", "~")]
    [InlineData("format(\"~i~w\", [skipped, kept])", "kept")]
    [InlineData("format(\"a~nb\")", "a\nb")]
    [InlineData("format(\"~2n\")", "\n\n")]
    [InlineData("format(\"~*n\", [2])", "\n\n")]
    public void WritesDirectives(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("format(\"[~w~t~10|]\", [left])", "[left     ]")]
    [InlineData("format(\"[~t~w~10|]\", [right])", "[    right]")]
    [InlineData("format(\"[~t~w~t~11|]\", [mid])", "[   mid    ]")]
    [InlineData("format(\"~`-t~10|\")", "----------")]
    [InlineData("format(\"~w~t~8|~w\", [name, value])", "name    value")]
    [InlineData("format(\"~w~t~4+~w\", [ab, cd])", "ab  cd")]
    [InlineData("format(\"~w~t~2|~w\", [toolong, x])", "toolongx")]
    // A column is counted from the start of the line, so the leading '[' occupies column 0 and
    // ~10| leaves ten characters before the ']'.
    public void AlignsColumns(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void ColumnStopsRestartOnEachLine() =>
        Assert.Equal(
            "a    1\nbb   2\n",
            PrologTestHost.RunGoal("forall(member(R-N, [a-1, bb-2]), format(\"~w~t~5|~w~n\", [R, N]))")
        );

    [Theory]
    [InlineData("format(atom(A), \"~w-~w\", [a, b]), write(A)", "a-b")]
    [InlineData("format(codes(C), \"hi\", []), write(C)", "[104,105]")]
    [InlineData("format(chars(C), \"hi\", []), write(C)", "[h,i]")]
    [InlineData("format(user_output, \"out\", [])", "out")]
    [InlineData("current_output(S), format(S, \"handle\", [])", "handle")]
    public void WritesToASink(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void UserErrorTargetsTheErrorStream()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        using var engine = new PrologEngine { Output = output, Error = error };

        Assert.True(engine.ConsultText(":- initialization(with_output_to(atom(A), format(user_error, \"oops\", []))).").Success);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());

        // The error text bypasses the capture instead of being folded into the current output.
        Assert.Equal("oops", error.ToString());
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void TheFormatStringMayBeAnAtom() => Assert.Equal("hi", PrologTestHost.RunGoal("format('~w', [hi])"));

    [Fact]
    public void AnUnsupportedDirectiveIsReportedRatherThanWrittenThrough() =>
        Assert.Equal(
            "domain_error(format_directive,z)",
            PrologTestHost.RunGoal("catch(format(\"~z\", []), error(E, _), write(E))")
        );

    [Fact]
    public void RunningOutOfArgumentsIsReported() =>
        Assert.Equal(
            "domain_error(format_arguments,[only])",
            PrologTestHost.RunGoal("catch(format(\"~w~w\", [only]), error(E, _), write(E))")
        );

    [Fact]
    public void LeftoverArgumentsAreReported() =>
        Assert.Equal(
            "domain_error(format_arguments,[a,b])",
            PrologTestHost.RunGoal("catch(format(\"~w\", [a, b]), error(E, _), write(E))")
        );

    [Theory]
    [InlineData("w")]
    [InlineData("p")]
    [InlineData("q")]
    [InlineData("a")]
    [InlineData("d")]
    [InlineData("D")]
    [InlineData("e")]
    [InlineData("f")]
    [InlineData("g")]
    [InlineData("r")]
    [InlineData("R")]
    [InlineData("s")]
    [InlineData("W")]
    [InlineData("c")]
    [InlineData("n")]
    [InlineData("i")]
    [InlineData("t")]
    [InlineData("|")]
    [InlineData("+")]
    [InlineData("~")]
    public void NegativeDynamicCountsAreCatchableFormatErrors(string directive) =>
        Assert.Equal(
            $"format_argument_type({directive},-1)",
            PrologTestHost.RunGoal($"catch(format(\"~*{directive}\", [-1]), error(E, _), write(E))")
        );

    [Theory]
    [InlineData("n", "2147483648")]
    [InlineData("n", "4294967296")]
    [InlineData("d", "2147483648")]
    [InlineData("f", "2147483648")]
    [InlineData("n", "999999999999999999999999999999999999999999")]
    [InlineData("d", "999999999999999999999999999999999999999999")]
    [InlineData("f", "999999999999999999999999999999999999999999")]
    public void OversizedDynamicCountsAreCatchableFormatErrors(string directive, string count) =>
        Assert.Equal(
            $"format_argument_type({directive},{count})",
            PrologTestHost.RunGoal($"catch(format(\"~*{directive}\", [{count}]), error(E, _), write(E))")
        );

    [Theory]
    [InlineData("atom(_)", "-1")]
    [InlineData("user_output", "2147483648")]
    public void InvalidDynamicCountsAreCatchableForCaptureAndStreamSinks(string sink, string count) =>
        Assert.Equal(
            $"format_argument_type(n,{count})",
            PrologTestHost.RunGoal($"catch(format({sink}, \"prefix~*n\", [{count}]), error(E, _), write(E))")
        );

    [Fact]
    public void TabWritesSpaces() => Assert.Equal("a  b", PrologTestHost.RunGoal("write(a), tab(1 + 1), write(b)"));

    [Fact]
    public void TabRejectsAFloatCount() =>
        Assert.Equal("type_error(integer,1.5)", PrologTestHost.RunGoal("catch(tab(1.5), error(E, _), write(E))"));

    // A count is a width, a precision or a number of repetitions. One the formatter could not
    // honour used to escape as an unhandled CLR exception; it is a catchable format error now.
    [Theory]
    [InlineData("~99999999999d", "[5]")]
    [InlineData("~2147483647d", "[5]")]
    [InlineData("~a~99999999999~", "[x]")]
    [InlineData("~67108865n", "[]")]
    [InlineData("~67108865t", "[]")]
    public void OversizedLiteralCountsAreCatchableFormatErrors(string format, string arguments) =>
        Assert.Equal(
            "format_string",
            PrologTestHost.RunGoal($"catch(format(\"{format}\", {arguments}), error(domain_error(D, _), _), write(D))")
        );

    [Theory]
    [InlineData("d", "2147483647")]
    [InlineData("d", "2147483646")]
    [InlineData("n", "67108865")]
    [InlineData("c", "67108865")]
    [InlineData("|", "67108865")]
    [InlineData("+", "67108865")]
    public void DynamicCountsPastTheSizingBoundAreCatchableFormatErrors(string directive, string count) =>
        Assert.Equal(
            $"format_argument_type({directive},{count})",
            PrologTestHost.RunGoal($"catch(format(\"~*{directive}\", [{count}]), error(E, _), write(E))")
        );

    [Fact]
    public void TheLargestCountAFormatDirectiveAcceptsIsHonoured() =>
        Assert.Equal("", PrologTestHost.RunGoal("format(atom(A), \"~67108864t\", []), write(A)"));

    [Fact]
    public void TabWritesACountLargerThanOneBlock() =>
        Assert.Equal("70000", PrologTestHost.RunGoal("with_output_to(atom(A), tab(70000)), atom_length(A, N), write(N)"));

    [Theory]
    [InlineData("format(nowhere, \"x\", [])", "existence_error(stream,nowhere)")]
    [InlineData("format(7, \"x\", [])", "type_error(output,7)")]
    [InlineData("format(user_input, \"x\", [])", "permission_error(output,stream,user_input)")]
    public void FormatToABadStreamIsReported(string goal, string expected)
    {
        (var result, var output, _) = PrologTestHost.Execute($":- initialization(catch({goal}, error(E, _), write(E))).");

        Assert.Equal(RunResult.Success, result);
        Assert.Equal(expected, output);
    }

    // ~@ runs its goal once and splices the goal's output in place; the goal's
    // failure fails the whole format, and its ball propagates.
    [Theory]
    [InlineData("format(\"a~@b\", [write(mid)])", "amidb")]
    [InlineData("format(\"~@~@\", [write(1), write(2)])", "12")]
    [InlineData("format(\"~w~@~w\", [l, write(m), r])", "lmr")]
    [InlineData("format(\"~@\", [member(X, [1, 2])]), format(\"~w\", [X])", "1")]
    [InlineData("format(atom(A), \"x~@y\", [write(q)]), write(A)", "xqy")]
    public void FormatAtRunsTheGoalInPlace(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    // SWI streams directives, so the text before the failing goal has already been written.
    [Fact]
    public void FormatAtGoalFailureFailsTheFormatAfterItsPrefix() =>
        Assert.Equal("xno", PrologTestHost.RunGoal("( format(\"x~@\", [fail]) -> write(yes) ; write(no) )"));

    [Fact]
    public void FormatAtGoalBallPropagates() =>
        Assert.Equal("caught(ball)", PrologTestHost.RunGoal("catch(format(\"~@\", [throw(ball)]), B, write(caught(B)))"));

    // ~W writes its first argument under its second argument's write_term options.
    [Theory]
    [InlineData("format(\"~W\", [f('A b'), []])", "f(A b)")]
    [InlineData("format(\"~W\", [f('A b'), [quoted(true)]])", "f('A b')")]
    [InlineData("format(\"~W\", [[1, 2], [spacing(next_argument)]])", "[1, 2]")]
    [InlineData("format(\"~W\", [1 + 2, [ignore_ops(true)]])", "+(1,2)")]
    [InlineData("format(\"~W\", ['$VAR'(0), [numbervars(true)]])", "A")]
    public void FormatWWritesUnderOptions(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void FormatWRejectsABadOption() =>
        Assert.Equal(
            "domain_error(write_option,bogus(true))",
            PrologTestHost.RunGoal("catch(format(\"~W\", [x, [bogus(true)]]), error(E, _), true), write(E)")
        );

    // portray_clause/1,2 emit SWI's listing layout; the outputs are byte-identical
    // to SWI-Prolog 10 for every case here.
    [Theory]
    [InlineData("portray_clause(foo)", "foo.\n")]
    [InlineData("portray_clause((p :- true))", "p.\n")]
    [InlineData("portray_clause(f('A b', [1, 2]))", "f('A b', [1, 2]).\n")]
    [InlineData("portray_clause((a = b))", "a=b.\n")]
    [InlineData("portray_clause((foo(V, W) :- bar(V), baz(W)))", "foo(A, B) :-\n    bar(A),\n    baz(B).\n")]
    [InlineData("portray_clause((p(Q) :- q(Q)))", "p(A) :-\n    q(A).\n")]
    [InlineData("portray_clause(p(Q))", "p(_).\n")]
    [InlineData("portray_clause((p :- (a ; b)))", "p :-\n    (   a\n    ;   b\n    ).\n")]
    [InlineData("portray_clause((p :- (a -> b ; c)))", "p :-\n    (   a\n    ->  b\n    ;   c\n    ).\n")]
    [InlineData("portray_clause((p :- q, (a, b ; c)))", "p :-\n    q,\n    (   a,\n        b\n    ;   c\n    ).\n")]
    [InlineData(
        "portray_clause((p :- (a -> b ; c -> d ; e)))",
        "p :-\n    (   a\n    ->  b\n    ;   c\n    ->  d\n    ;   e\n    ).\n"
    )]
    [InlineData("portray_clause((p :- \\+ q(Z), r(Z)))", "p :-\n    \\+ q(A),\n    r(A).\n")]
    [InlineData("portray_clause((p :- (a ; b), c))", "p :-\n    (   a\n    ;   b\n    ),\n    c.\n")]
    public void PortrayClauseEmitsSwiListingLayout(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void PortrayClauseWritesToAnExplicitStream() =>
        Assert.Equal("ok.\n", PrologTestHost.RunGoal("current_output(S), portray_clause(S, ok)"));
}
