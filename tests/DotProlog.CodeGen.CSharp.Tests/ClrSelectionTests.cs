using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp.Tests;

public sealed class ClrSelectionTests
{
    [Fact]
    public void ExactSelectionMatchesHandwrittenContractAndReportsProjectLocation()
    {
        var selection = new ClrSelection(
            "Business.Pricing.Discount(System.Double,System.Int32)",
            "Business",
            "System.Double",
            "discount",
            "",
            "App.dplproj"
        );
        var text = $"<ItemGroup>\n  <PrologClrImport Include=\"{selection.Identity}\" />\n</ItemGroup>";
        var mappings = SharedRecordMappings.Read([]);
        List<Diagnostic> errors = [];
        var method = selection.Resolve(text, mappings, PrologLanguageMode.Modern, errors.Add);
        Assert.NotNull(method);
        Assert.Empty(errors);
        Assert.Equal(2, method.Span.Line);
        Assert.Equal("Business", method.AssemblyName);
        Assert.Equal([ImportType.Double, ImportType.Int32, ImportType.Double], method.Signature);
        Assert.Null(selection.Resolve(text, mappings, PrologLanguageMode.StrictIso, errors.Add));
        Assert.Equal("DPL2018", Assert.Single(errors).Id);
    }

    [Fact]
    public void AliasesOfTheSameMethodSelectTheirOwnItem()
    {
        var selection = new ClrSelection(
            "Business.Pricing.Copy(System.String)",
            "Business",
            "System.String",
            "copy_text",
            "string,string",
            "App.dplproj"
        );
        var text = $"""
            <ItemGroup>
              <PrologClrImport Include="{selection.Identity}" Predicate="copy_atom" Types="atom,atom" />
              <PrologClrImport Predicate="copy_text" Include="{selection.Identity}" Types="string,string" />
            </ItemGroup>
            """;
        Assert.Equal(3, selection.Position(text).Line);
        Assert.Equal(2, (selection with { Predicate = "copy_atom" }).Position(text).Line);
    }

    [Fact]
    public void TextNeedsAnExplicitMappingAndRecordsUseSharedNames()
    {
        var selection = new ClrSelection(
            "Business.Pricing.List(System.String[])",
            "Business",
            "Shop.Item",
            "items",
            "",
            "App.dplproj"
        );
        var mappings = SharedRecordMappings.Read([
            ("items.dplmap", ":- clr_record(item, 'Shop.Item', item, [field('Price', decimal)])."),
        ]);
        List<Diagnostic> errors = [];
        Assert.Null(selection.Resolve("", mappings, PrologLanguageMode.Modern, errors.Add));
        Assert.Equal("DPL2017", Assert.Single(errors).Id);
        var selected = selection with { Types = "array(atom),record(item)" };
        var import = selected.Resolve("", mappings, PrologLanguageMode.Modern, errors.Add);
        Assert.NotNull(import);
        Assert.Equal("Array:Atom", import.Signature[0].ToString());
        Assert.Equal("Record:Shop.Item:item:1:Price:Decimal", import.Signature[1].ToString());
    }

    [Fact]
    public void LintChecksNestedNumericLiteralsButLeavesVariablesAlone()
    {
        var contract = ContractReader.Read(
            ":- clr_module('Rules'). :- clr_import('Shop.Stock','Check',check/4,[in(list(byte)),in(decimal),in(uint64),out(single)]).",
            "Shop"
        );
        var source = PrologLintSourceLoader
            .Load(
                Path.GetFullPath("test.pl"),
                "p :- check([0,256],decimal(1,29),-1,X),check([255],decimal(X,2),18446744073709551615,0).",
                new BytecodeProgram()
            )
            .Source;
        var findings = PrologContractLinter.AnalyzeImports(
            [source],
            contract.Contract!.Imports,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Equal("DPL3056", f.Id));
    }
}
