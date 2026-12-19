using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>Initial flag overrides layered over a language mode's defaults.</summary>
public sealed class FlagOverrideTests
{
    private static PrologEngine Engine(PrologLanguageMode languageMode, DoubleQuotesMode doubleQuotes) =>
        new(languageMode, new PrologFlagOverrides { DoubleQuotes = doubleQuotes }) { Output = new StringWriter() };

    [Fact]
    public void OverrideSeedsTheInitialValueInModernMode()
    {
        using var engine = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Atom);

        Assert.Equal(DoubleQuotesMode.Atom, engine.Program.InitialDoubleQuotes);
        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, atom)", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("\"hi\" == hi", out _));
    }

    [Fact]
    public void OverrideAppliesInStrictIsoMode()
    {
        using var engine = Engine(PrologLanguageMode.StrictIso, DoubleQuotesMode.Atom);

        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, atom)", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("\"hi\" == hi", out _));
    }

    [Fact]
    public void OverrideWinsOverTheModeDefault()
    {
        using var engine = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Codes);

        Assert.Equal(DoubleQuotesMode.Codes, engine.Program.InitialDoubleQuotes);
        Assert.Equal(RunResult.Success, engine.RunGoal("\"hi\" == [104,105]", out _));
    }

    [Fact]
    public void DirectiveStillOverridesLocallyAndRestoresToTheOverride()
    {
        using var engine = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Codes);

        var loaded = engine.ConsultText(
            """
            :- set_prolog_flag(double_quotes, atom).
            atom_text("ab").

            codes_text("cd").
            """,
            "override.pl"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("atom_text(ab)", out _));
        // The directive governed the rest of its own file only; the next unit re-enters at the
        // project override, not at the mode default.
        Assert.Equal(DoubleQuotesMode.Codes, engine.Program.Flags.DoubleQuotes);
        Assert.Equal(RunResult.Success, engine.RunGoal("\"ef\" == [101,102]", out _));
    }

    [Fact]
    public void RedundantOverrideIsANoOp()
    {
        using var engine = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Chars);

        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, chars)", out _));
    }

    [Fact]
    public void BundledClausesKeepDefinitionsAndReaderSettingsLocalToEachEngine()
    {
        using var first = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Atom);
        Assert.True(first.ConsultText("member(mine, _).\n", "replacement.pl").Success);

        using var strict = Engine(PrologLanguageMode.StrictIso, DoubleQuotesMode.Codes);
        using var second = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Chars);

        Assert.True(strict.Query("findall(X, (X = a ; X = b), [a,b]), \"ab\" == [97,98]").Prove());
        Assert.True(strict.Query("catch(call(member(_, [])), error(existence_error(procedure, member/2), _), true)").Prove());
        Assert.True(second.Query("findall(X, member(X, \"aba\"), [a,b,a])").Prove());
        Assert.True(first.Query("findall(X, member(X, [a,b]), [mine]), \"ab\" == ab").Prove());
    }

    [Fact]
    public void BundledLibrariesAreUnaffectedByAnOverride()
    {
        // Constructing the engine consults the bootstrap and standard libraries; a misread there
        // fails construction, and library predicates keep working under the override.
        using var engine = Engine(PrologLanguageMode.Modern, DoubleQuotesMode.Atom);

        Assert.Equal(RunResult.Success, engine.RunGoal("atom_length(abc, 3), msort([b,a], [a,b])", out _));
    }
}
