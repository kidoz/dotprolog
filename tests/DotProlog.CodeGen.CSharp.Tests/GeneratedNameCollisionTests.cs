using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp.Tests;

/// <summary>
/// A name the contract supplies must never equal one the generator or the C# compiler already uses
/// in the generated facade, or the contract fails inside code its author never wrote.
/// </summary>
public sealed class GeneratedNameCollisionTests
{
    private const string Program = "p(a, b). q(a, b, c). s. s(a). s(a, b). s(a, b, c).";

    private const string Exports =
        ":- clr_module('M'). :- clr_export(p/2, det, [in(a, atom), out(b, atom)]). "
        + ":- clr_export(q/3, det, [in(a, atom), out(b, atom), out(c, atom)]).";

    private static string ErrorId(string contract)
    {
        var result = ContractReader.Read(contract, "Generated.M", "m.dpli");
        Assert.False(result.Success, contract);
        return Assert.Single(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Id;
    }

    private static void Compiles(string contract)
    {
        var result = ContractReader.Read(contract, "Generated.M", "m.dpli");
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        GeneratedFacadeTests.CompileGenerated(FacadeGenerator.Generate(result.Contract!, Program, "p.pl"));
    }

    [Theory]
    [InlineData("__CompiledModule")]
    [InlineData("_host")]
    [InlineData("_ownedEngine")]
    [InlineData("_p2")]
    [InlineData("_s0")]
    [InlineData("MModule")]
    public void AMethodNameThatNamesSomethingElseTheFacadeClassHoldsIsRejected(string alias)
    {
        // A clr_export/4 name is emitted verbatim, so it can be the nested class holding the
        // compiled program, a field every facade has, another predicate's backing field, its own
        // backing field, or the name of the class itself. Each is a C# error.
        var contract = $"{Exports} :- clr_export(s/0, semidet, [], '{alias}').";

        Assert.Equal(CodeGenDiagnosticIds.EmittedNameCollision, ErrorId(contract));
    }

    [Fact]
    public void APredicateWhoseOwnNameBecomesTheFacadeClassNameIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.EmittedNameCollision,
            ErrorId(":- clr_module('Foo'). :- clr_export(foo_module/1, det, [out(v, atom)]).")
        );
    }

    [Theory]
    [InlineData("__CompiledModule")]
    [InlineData("_host")]
    [InlineData("_ownedEngine")]
    [InlineData("_s0")]
    [InlineData("MModule")]
    public void ACollisionIsCheckedAgainstTheNameAsEmitted(string alias)
    {
        // A semidet export with outputs emits TryX, which none of the class's other members use.
        Compiles($"{Exports} :- clr_export(s/2, semidet, [in(a, atom), out(b, atom)], '{alias}').");
    }

    [Theory]
    [InlineData("__compiled_module")]
    [InlineData("_Host")]
    [InlineData("host")]
    public void AMethodNameThatDiffersFromAFacadeMemberOnlyInCaseOrUnderscoresIsAccepted(string alias) =>
        Compiles($"{Exports} :- clr_export(s/0, semidet, [], '{alias}').");

    [Theory]
    [InlineData("Equals")]
    [InlineData("GetHashCode")]
    [InlineData("ToString")]
    [InlineData("GetType")]
    [InlineData("MemberwiseClone")]
    [InlineData("Deconstruct")]
    [InlineData("PrintMembers")]
    [InlineData("Clone")]
    public void AnOutputThatNamesAMemberEveryRecordHasIsRejected(string name)
    {
        // Several outputs become a positional record struct, and C# rejects a positional
        // parameter that clashes with a member every record has.
        var contract = $"{Exports} :- clr_export(s/3, det, [in(a, atom), out('{name}', atom), out(c, atom)]).";

        Assert.Equal(CodeGenDiagnosticIds.EmittedNameCollision, ErrorId(contract));
        Assert.Equal(
            CodeGenDiagnosticIds.EmittedNameCollision,
            ErrorId($"{Exports} :- clr_export(s/3, semidet, [in(a, atom), out('{name}', atom), out(c, atom)]).")
        );
    }

    [Theory]
    [InlineData("equal_s")]
    [InlineData("to_strin_g")]
    public void AnOutputThatDiffersFromARecordMemberOnlyInCaseAfterFoldingIsAccepted(string name) =>
        Compiles($"{Exports} :- clr_export(s/3, det, [in(a, atom), out('{name}', atom), out(c, atom)]).");

    [Theory]
    [InlineData("Equals")]
    [InlineData("Clone")]
    [InlineData("PrintMembers")]
    public void ASingleOutputKeepsItsNameBecauseNoRecordIsGenerated(string name)
    {
        Compiles($"{Exports} :- clr_export(s/1, det, [out('{name}', atom)]).");
        Compiles($"{Exports} :- clr_export(s/1, semidet, [out('{name}', atom)]).");
    }

    [Theory]
    [InlineData("s/1, det, [out('__outputs', atom)]")]
    [InlineData("s/2, det, [in('__outputs', list(atom)), out(b, atom)]")]
    [InlineData("s/2, det, [in('__item', list(list(atom))), out(b, list(atom))]")]
    [InlineData("s/2, semidet, [in('__item', list(atom)), out('__outputs', atom)]")]
    [InlineData("s/2, multi, [in('__outputs', list(atom)), out(b, atom)]")]
    [InlineData("s/1, nondet, [out('__item', atom)]")]
    [InlineData("s/3, det, [in(a, atom), out('__outputs', atom), out(c, atom)]")]
    [InlineData("s/2, det, [in('__OUTPUTS', atom), out('_item_', atom)]")]
    public void AnArgumentNamedLikeAGeneratedLocalCompilesBecauseItsUnderscoresFoldAway(string export)
    {
        // The facade uses __outputs for call results and __item in list conversions. An argument
        // of that name cannot collide: folding turns it into the parameter outputs or item.
        Compiles($"{Exports} :- clr_export({export}).");
    }

    [Fact]
    public void TheNamesReservedForTheFacadeClassAreOnesTheGeneratorReallyEmits()
    {
        var contract = ContractReader.Read(Exports, "Generated.M");
        var source = FacadeGenerator.Generate(contract.Contract!, Program, "p.pl");

        Assert.Contains(" class __CompiledModule", source, StringComparison.Ordinal);
        Assert.Contains(" _host;", source, StringComparison.Ordinal);
        Assert.Contains(" _ownedEngine;", source, StringComparison.Ordinal);
        Assert.Contains(" _p2;", source, StringComparison.Ordinal);
        Assert.Contains("class MModule :", source, StringComparison.Ordinal);
    }
}
