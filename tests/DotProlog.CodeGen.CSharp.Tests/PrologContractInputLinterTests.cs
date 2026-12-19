using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp.Tests;

public sealed class PrologContractInputLinterTests
{
    private static readonly IReadOnlyList<ContractImport> Imports = ContractReader
        .Read(
            """
            :- clr_module('Warehouse').
            :- clr_import('Demo.Stock', 'Read', units/2, [in(atom), out(integer)]).
            :- clr_import('Demo.Stock', 'Sum', total/3, [in(array(record('Item'))), in(boolean), out(integer)]).
            :- clr_record('Item', 'Demo.Row', row, [field('Units', int32)]).
            """,
            "Demo"
        )
        .Contract!.Imports;

    private static PrologLintSource Load(string name, string text, string? include = null) =>
        PrologLintSourceLoader
            .Load(
                Path.GetFullPath(name),
                text,
                new BytecodeProgram(PrologLanguageMode.Modern),
                _ => include ?? throw new InvalidOperationException()
            )
            .Source;

    [Fact]
    public void ChecksEachKnownInputOnceInSourceOrderAndLeavesTheResultToUnification()
    {
        const string text = "run(X) :- total([row(X),row(bad),row(also_bad)], maybe, 2), units(X, wrong), units(book, wrong).";
        var source = Load("client.pl", text);
        var warnings = PrologContractLinter.AnalyzeImports([source], Imports, TestContext.Current.CancellationToken);
        Assert.Equal(["bad", "maybe"], warnings.Select(d => text.Substring(d.Span.Start, d.Span.Length)));
        Assert.All(
            warnings,
            d =>
            {
                Assert.Equal(LintDiagnosticIds.ContractInputTypeMismatch, d.Id);
                Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
                Assert.Equal(source.FileName, d.FileName);
            }
        );
        Assert.Contains("in(array(record('Item')))", warnings[0].Message, StringComparison.Ordinal);
        Assert.Contains("Argument 2", warnings[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SharedIncludesRequireAgreementAcrossBindingsAndQuoteReadings()
    {
        const string include = "probe :- units(\"key\", _).\n";
        const string directive = ":- include('calls.inc').\n";
        var first = Load("first.pl", ":- module(first, []).\n" + directive, include);
        var second = Load("second.pl", ":- module(second, []).\n" + directive, include);
        var warning = Assert.Single(
            PrologContractLinter.AnalyzeImports([first, second], Imports, TestContext.Current.CancellationToken)
        );
        Assert.Equal(Path.GetFullPath("calls.inc"), warning.FileName);
        Assert.Equal(1, warning.Span.Line);
        Assert.Equal(16, warning.Span.Column);
        foreach (var prefix in new[] { "units(_, _).", ":- set_prolog_flag(double_quotes, atom)." })
        {
            var changed = Load("second.pl", ":- module(second, []).\n" + prefix + "\n" + directive, include);
            Assert.Empty(PrologContractLinter.AnalyzeImports([first, changed], Imports, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void OnlyResolvedCallsParticipateAndDuplicateImportsDoNotHideOtherPredicates()
    {
        var source = Load("client.pl", "run :- write(units(1,_)), units(1), call(units(2,_)), total([], no, _).");
        var warnings = PrologContractLinter.AnalyzeImports(
            [source],
            [.. Imports, Imports[0]],
            TestContext.Current.CancellationToken
        );
        Assert.Contains("total/3", Assert.Single(warnings).Message, StringComparison.Ordinal);
        var all = PrologContractLinter.AnalyzeImports([source], Imports, TestContext.Current.CancellationToken);
        Assert.Single(all, d => d.Id == LintDiagnosticIds.ContractImportArityMismatch);
        Assert.Equal(2, all.Count(d => d.Id == LintDiagnosticIds.ContractInputTypeMismatch));
        Assert.Empty(PrologContractLinter.AnalyzeImports([source], [], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ArityWarningsIncludeZeroArgumentGoalsAndOrderedVisibleSignatures()
    {
        const string text = "run :- units, call(units(book, 2, 3)), total([]).";
        var count = Imports[0] with { MethodName = "Count", Signature = [ImportType.Int32] };
        var warnings = PrologContractLinter.AnalyzeImports(
            [Load("client.pl", text)],
            [.. Imports, count],
            TestContext.Current.CancellationToken
        );
        Assert.Equal(["units", "units", "total"], warnings.Select(d => text.Substring(d.Span.Start, d.Span.Length)));
        Assert.All(warnings, d => Assert.Equal("DPL3057", d.Id));
        Assert.Contains("units/0", warnings[0].Message, StringComparison.Ordinal);
        Assert.Contains("units/3", warnings[1].Message, StringComparison.Ordinal);
        Assert.Contains(
            "units(out(int32)) or units/2 as units(in(atom), out(integer))",
            warnings[1].Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "total(in(array(record('Item'))), in(boolean), out(integer))",
            warnings[2].Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("units(_). run :- units(book).")]
    [InlineData("units(_, _). run :- units(book).")]
    [InlineData("run :- write(units(book)), call(units, book).")]
    [InlineData("run :- missing:units(book), M:units(book).")]
    [InlineData(":- use_module(missing). run :- units(book).")]
    [InlineData("run --> units(book).")]
    [InlineData("run :- units(book, _).")]
    public void AritySuggestionsRequireAnUnresolvedOrdinaryGoalAndAVisibleImport(string source)
    {
        Assert.Empty(
            PrologContractLinter.AnalyzeImports([Load("client.pl", source)], Imports, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void DuplicateArityCannotBeMistakenForAMissingOneOrSuggestedAsARepair()
    {
        var count = Imports[0] with { MethodName = "Count", Signature = [ImportType.Int32] };
        var source = Load("client.pl", "run :- units(a,b), units(a,b,c).");
        var warning = Assert.Single(
            PrologContractLinter.AnalyzeImports([source], [.. Imports, Imports[0], count], TestContext.Current.CancellationToken)
        );
        Assert.Contains("units/3", warning.Message, StringComparison.Ordinal);
        Assert.Contains("units/1", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("units/2", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SharedIncludeSuggestsOnlySignaturesVisibleInAllContexts()
    {
        const string include = "probe :- units(book).\n";
        const string directive = ":- include('calls.inc').\n";
        var first = Load("first.pl", ":- module(first, []).\n" + directive, include);
        var second = Load("second.pl", ":- module(second, []).\n" + directive, include);
        var warning = Assert.Single(
            PrologContractLinter.AnalyzeImports([first, second], Imports, TestContext.Current.CancellationToken)
        );
        Assert.Equal(Path.GetFullPath("calls.inc"), warning.FileName);
        Assert.Equal(10, warning.Span.Column);
        foreach (var prefix in new[] { "units(_).", "units(_, _)." })
        {
            var changed = Load("second.pl", ":- module(second, []).\n" + prefix + "\n" + directive, include);
            Assert.Empty(PrologContractLinter.AnalyzeImports([first, changed], Imports, TestContext.Current.CancellationToken));
        }
    }
}
