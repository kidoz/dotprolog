using Microsoft.Build.Framework;

namespace DotProlog.CodeGen.CSharp.Tests;

/// <summary>
/// The namespace of generated code: where it comes from, what is accepted, and how a keyword
/// segment is spelled so the result still compiles.
/// </summary>
public sealed class NamespaceTests
{
    private const string Exports = ":- clr_export(p/1, semidet, [in(v, atom)]).";

    [Theory]
    [InlineData("Contoso.9rules")]
    [InlineData("Contoso..Rules")]
    [InlineData("Contoso.Class Rules")]
    [InlineData("Contoso.Class;class Injected{}")]
    [InlineData("")]
    public void ANamespaceThatIsNotDottedIdentifiersIsRejected(string name)
    {
        var result = ContractReader.Read($":- clr_module('M').\n:- clr_namespace('{name}'). {Exports}", "Fallback", "m.dpli");

        Assert.False(result.Success);
        Assert.Equal(CodeGenDiagnosticIds.InvalidNamespace, Assert.Single(result.Diagnostics).Id);
    }

    [Theory]
    [InlineData("Contoso.class.Rules", "Contoso.@class.Rules")]
    [InlineData("class", "@class")]
    [InlineData("Contoso.namespace.Event", "Contoso.@namespace.Event")]
    public void AKeywordSegmentOfADeclaredNamespaceIsEscapedInTheFacade(string declared, string emitted)
    {
        var contract = ContractReader.Read(
            $":- clr_module('M').\n:- clr_namespace('{declared}'). {Exports}",
            "Fallback",
            "m.dpli"
        );

        Assert.True(contract.Success, string.Join("; ", contract.Diagnostics));
        var source = FacadeGenerator.Generate(contract.Contract!, "p(a).", "p.pl");

        Assert.Contains($"namespace {emitted};", source, StringComparison.Ordinal);
        var assembly = GeneratedFacadeTests.CompileGenerated(source);
        Assert.NotNull(assembly.GetType($"{declared}.MModule"));
        Assert.NotNull(assembly.GetType($"{declared}.IMModule"));
    }

    [Theory]
    [InlineData("Contoso.class.Rules", "Contoso.@class.Rules")]
    [InlineData("class", "@class")]
    public void AKeywordSegmentOfTheRootNamespaceIsEscapedInApplicationAndTestHostEntryPoints(string supplied, string emitted)
    {
        // The MSBuild task hands RootNamespace to both generators as their namespace argument.
        var application = EntryPointGenerator.Generate(supplied, [("app.pl", ":- initialization(true).")]);
        Assert.Contains($"namespace {emitted};", application, StringComparison.Ordinal);
        Assert.NotNull(GeneratedFacadeTests.CompileGenerated(application).GetType($"{supplied}.PrologProgram"));

        var host = EntryPointGenerator.GenerateTestHost(supplied, [("tests.pl", "test_ok.")]);
        Assert.Contains($"namespace {emitted};", host, StringComparison.Ordinal);
        Assert.NotNull(GeneratedFacadeTests.CompileGenerated(host).GetType($"{supplied}.PrologProgram"));
    }

    [Fact]
    public void TheRootNamespaceIsTheDefaultNamespaceOfAContractWithoutADeclaredOne()
    {
        // A contract without clr_namespace/1 lands in RootNamespace, which needs the same escaping.
        var contract = ContractReader.Read($" :- clr_module('M'). {Exports}", "Contoso.class.Rules", "m.dpli");
        var source = FacadeGenerator.Generate(contract.Contract!, "p(a).", "p.pl");

        Assert.Contains("namespace Contoso.@class.Rules;", source, StringComparison.Ordinal);
        Assert.NotNull(GeneratedFacadeTests.CompileGenerated(source).GetType("Contoso.class.Rules.MModule"));
    }
}
