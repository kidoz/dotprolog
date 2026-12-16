using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>Finite floating-point limits raised while runtime terms are read.</summary>
public sealed class FloatRepresentationTests
{
    [Theory]
    [InlineData("1.0e9999", "max_float")]
    [InlineData("-1.0e9999", "min_float")]
    [InlineData("f(- /* layout */ 1.0e9999)", "min_float")]
    [InlineData("-(1.0e9999)", "max_float")]
    public void RuntimeTermInputReportsTheLiteralLimit(string source, string limit) =>
        Assert.Equal(
            $"representation_error({limit})",
            PrologTestHost.RunGoal($"catch(read_term_from_atom('{source}', _, []), error(E, _), write(E))")
        );

    [Fact]
    public void MaximumFiniteFloatStillReadsSuccessfully() =>
        Assert.Equal(
            "yes",
            PrologTestHost.RunGoal("read_term_from_atom('1.7976931348623157e308', Value, []), float(Value), write(yes)")
        );

    [Theory]
    [InlineData("1.0e-9999")]
    [InlineData("-1.0e-9999")]
    public void FloatUnderflowRoundsToZero(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Assert.Equal("yes", PrologTestHost.RunGoal($"read_term_from_atom('{source}', Value, []), Value =:= 0.0, write(yes)"));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void FloatOverflowConsumesOnlyTheRejectedStreamTerm(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode) { Input = new StringReader("f('-'1.0e9999). 1.0e9999. next.\n") };
        Assert.True(
            engine
                .Query(
                    "catch(read(X), error(representation_error(min_float), _), A = yes), A == yes, var(X), "
                        + "catch(read_term(Y, []), error(representation_error(max_float), _), B = yes), B == yes, var(Y), "
                        + "read(next), read(end_of_file)"
                )
                .Prove()
        );
    }

    [Fact]
    public void ExponentRequiresAFractionAcrossTermAndNumberConversion()
    {
        Assert.Equal(
            "yes",
            PrologTestHost.RunGoal(
                "catch(read_term_from_atom('1e2', _, []), error(syntax_error(_), _), ReadCaught = true), "
                    + "ReadCaught == true, "
                    + "\\+ atom_number('1e2', _), "
                    + "catch(number_chars(_, ['1',e,'2']), "
                    + "error(syntax_error(illegal_number), _), NumberCaught = true), "
                    + "NumberCaught == true, write(yes)"
            )
        );
    }
}
