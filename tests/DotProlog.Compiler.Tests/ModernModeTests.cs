using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// The default mode that starts <c>double_quotes</c> at <c>chars</c>, and the load-unit scoping that
/// keeps one file's choice of convention out of the next one.
/// </summary>
public sealed class ModernModeTests
{
    [Theory]
    [InlineData("atom_string('a b', T)", "a b", "\"a b\"")]
    [InlineData("T = -2r6", "-1r3", "-1r3")]
    public void ExtensionValuesSurviveClauseConversionAsData(string setup, string plain, string quoted)
    {
        using var engine = new PrologEngine { Output = new StringWriter() };
        Assert.True(
            engine
                .Query(
                    $"{setup}, assertz(kept(T)), assertz((copy(T) :- kept(T))), "
                        + "clause(kept(A), true), A == T, clause(copy(B), Body), B == T, Body == kept(T), "
                        + "write(A), nl, writeq(B), nl, write_canonical(B)"
                )
                .Prove()
        );
        Assert.Equal($"{plain}\n{quoted}\n{quoted}", engine.Output.ToString());

        foreach (var goal in new[] { "assertz(T)", "assertz((T :- true))", "assertz((bad :- T))", "call(T)" })
        {
            Assert.True(engine.Query($"{setup}, catch(({goal}, fail), error(type_error(callable,T),_), true)").Prove(), goal);
        }
    }

    [Fact]
    public void ArithmeticAcceptsRationalsAndRejectsStrings() =>
        Assert.Equal(
            "1r3",
            PrologTestHost.RunGoal(
                "atom_string('1', S), catch((X is S, fail), error(type_error(evaluable,S),_), true), X is 2r6, writeq(X)"
            )
        );

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DefaultReadingPreservesConversionsAndDeclaredOperators(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- char_conversion(z, y).
            converted(z).
            :- op(200, xf, r3).
            :- op(200, xf, r0).
            :- op(200, xfx, r34).
            example(1r3, 1r0, 1r34 2).
            """ + "\n",
            "reading.pl"
        );
        Assert.True(engine.Query("current_prolog_flag(char_conversion,on), converted(y), example(r3(1),r0(1),r34(1,2))").Prove());
        Assert.True(engine.Query("example(1r3,1r0,1r34 2)").Prove());
    }

    [Fact]
    public void RemovingThePostfixOperatorRestoresModernRationalSyntax()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(":- op(200, xf, r3). before(1r3). :- op(0, xf, r3). after(1r3).\n", "numbers.pl");
        Assert.True(engine.Query("before(r3(1)), after(R), R =:= 1 rdiv 3").Prove());
    }

    [Fact]
    public void ModernModeStartsDoubleQuotesAtChars()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern) { Output = new StringWriter() };

        Assert.Equal(DoubleQuotesMode.Chars, engine.Program.InitialDoubleQuotes);
        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, chars)", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("\"abc\" == [a,b,c]", out _));
    }

    [Fact]
    public void ModernModeDecomposesAStringAsAListOfChars()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern) { Output = new StringWriter() };

        Assert.True(engine.ConsultText("head(L, Ls) :- \"abc\" = [L|Ls].").Success);
        Assert.Equal(RunResult.Success, engine.RunGoal("head(a, [b,c])", out _));
    }

    [Fact]
    public void ModernIsTheDefaultMode()
    {
        using var engine = new PrologEngine { Output = new StringWriter() };

        Assert.Equal(PrologLanguageMode.Modern, engine.Program.LanguageMode);
        Assert.Equal(PrologLanguageMode.Modern, new BytecodeProgram().LanguageMode);
        Assert.Equal(DoubleQuotesMode.Chars, engine.Program.InitialDoubleQuotes);
        Assert.Equal(RunResult.Success, engine.RunGoal("\"abc\" == [a,b,c]", out _));
    }

    [Fact]
    public void StrictIsoSharesTheDefaultDoubleQuotesValue()
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        Assert.Equal(DoubleQuotesMode.Chars, engine.Program.InitialDoubleQuotes);
    }

    [Fact]
    public void ModernWithACodesOverrideReadsCodeLists()
    {
        using var engine = new PrologEngine(
            PrologLanguageMode.Modern,
            new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes }
        )
        {
            Output = new StringWriter(),
        };

        // A program written for code lists keeps the extension surface and its reading of text.
        Assert.Equal(RunResult.Success, engine.RunGoal("\"ab\" == [97,98], member(a, [a])", out _));
    }

    [Fact]
    public void ModernModeKeepsTheExtensionSurface()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern) { Output = new StringWriter() };

        // A bundled extension that StrictIso would reject stays available here.
        Assert.True(engine.ConsultText("p :- member(a, [a]).").Success);
        Assert.Equal(RunResult.Success, engine.RunGoal("p", out _));
    }

    [Fact]
    public void ModernModeReadsTheBundledLibrariesUnderCodes()
    {
        // The libraries are processor implementation. If they were re-read as chars the engine would
        // not construct, but assert on behavior rather than on construction alone.
        using var engine = new PrologEngine(PrologLanguageMode.Modern) { Output = new StringWriter() };

        Assert.Equal(RunResult.Success, engine.RunGoal("append([1], [2], [1,2]), msort([b,a], [a,b])", out _));
    }

    [Fact]
    public void DoubleQuotesDirectiveDoesNotEscapeItsLoadUnit()
    {
        using var engine = new PrologEngine(
            PrologLanguageMode.StrictIso,
            new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes }
        )
        {
            Output = new StringWriter(),
        };

        Assert.True(
            engine
                .ConsultText(
                    """
                    :- set_prolog_flag(double_quotes, chars).
                    declared("ab").
                    """ + "\n"
                )
                .Success
        );

        // The directive governed the rest of its own file...
        Assert.Equal(RunResult.Success, engine.RunGoal("declared([a,b])", out _));

        // ...but the entering value came back, so the next unit reads under the mode's convention.
        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, codes)", out _));
        Assert.True(engine.ConsultText("later(\"ab\").\n").Success);
        Assert.Equal(RunResult.Success, engine.RunGoal("later([0'a, 0'b])", out _));
    }

    [Fact]
    public void ModernModeRestoresCharsAfterALoadUnitOptsOut()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern) { Output = new StringWriter() };

        Assert.True(
            engine
                .ConsultText(
                    """
                    :- set_prolog_flag(double_quotes, codes).
                    iso_style("ab").
                    """
                )
                .Success
        );

        Assert.Equal(RunResult.Success, engine.RunGoal("iso_style([0'a, 0'b])", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, chars)", out _));
    }

    [Theory]
    [InlineData("strict-iso", PrologLanguageMode.StrictIso)]
    [InlineData("StrictIso", PrologLanguageMode.StrictIso)]
    [InlineData("modern", PrologLanguageMode.Modern)]
    [InlineData("  Modern  ", PrologLanguageMode.Modern)]
    public void ModeNamesParseCaseInsensitively(string text, PrologLanguageMode expected)
    {
        Assert.True(PrologLanguageModes.TryParse(text, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("extended")]
    [InlineData("chars")]
    [InlineData("iso")]
    public void UnknownModeNamesAreRejected(string? text)
    {
        Assert.False(PrologLanguageModes.TryParse(text, out _));
    }
}
