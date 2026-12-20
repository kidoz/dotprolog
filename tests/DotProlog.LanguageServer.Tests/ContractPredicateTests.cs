using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ContractPredicateTests : IDisposable
{
    private const string Module = ":- clr_module('Warehouse').";
    private const string Import = "/* 😀 */ :- clr_import('Shop.Stock', 'Units', units/2, [in(atom), out(integer)]).";
    private const string Export = ":- clr_export(stock/1, det, [out(value, integer)]).";
    private const string Api = Module + "\r\n" + Import + "\r\n" + Export;
    private const string Source = ":- module(inv, [stock/1]).\nstock(N) :- units(book, N).\nstock(0).\nstock(a,b).";
    private const string Client =
        ":- module(cart, [run/1]).\n:- use_module('stock.pl', [stock/1]).\nrun(N) :- stock(N), units(book,N).";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("contract predicates # ");
    private readonly DocumentWorkspace _workspace;
    private readonly ProjectConfiguration _project;
    private readonly string _source;
    private readonly string _api;
    private readonly string _client;
    private static int ImportColumn => Import.IndexOf("units", StringComparison.Ordinal);
    private static int ExportColumn => Export.IndexOf("stock", StringComparison.Ordinal);

    public ContractPredicateTests()
    {
        string Write(string name, string text)
        {
            var path = Path.Combine(_folder.FullName, name);
            File.WriteAllText(path, text);
            return path;
        }

        var source = Write("stock.pl", Source);
        var api = Write("stock.dpli", Api);
        var client = Write("cart.pl", Client);
        var other = Write("other.pl", ":- module(other, [stock/1]).\nstock(7).");
        _source = new Uri(source).AbsoluteUri;
        _api = new Uri(api).AbsoluteUri;
        _client = new Uri(client).AbsoluteUri;
        _project = new ProjectConfiguration(
            Path.Combine(_folder.FullName, "Shop.dplproj"),
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            [client, source, other],
            [api]
        );
        _workspace = Start(_project);
    }

    private static DocumentWorkspace Start(ProjectConfiguration project)
    {
        var workspace = new DocumentWorkspace(project.Mode, project);
        workspace.StartProject();
        return workspace;
    }

    private static (string Uri, int Line, int Column)[] Locations(JsonArray items) =>
        [
            .. items.Select(item =>
                (
                    item!["uri"]!.GetValue<string>(),
                    item["range"]!["start"]!["line"]!.GetValue<int>(),
                    item["range"]!["start"]!["character"]!.GetValue<int>()
                )
            ),
        ];

    [Fact]
    public void ContractLensesUseResolvedCallsAndExcludeHeadsAndDeclarations()
    {
        _workspace.Update(new DocumentSnapshot(_api, Api, 4));
        var lenses = _workspace.CodeLenses(_api);
        Assert.Equal(2, lenses.Count);
        Check(lenses[0]!, 1, ImportColumn, "units/2 · 2 Prolog calls");
        Check(lenses[1]!, 2, ExportColumn, "stock/1 · 1 Prolog call");
        Assert.Empty(_workspace.CodeLenses(_api, ReferenceLenses.Fields));
        _workspace.Update(new DocumentSnapshot(_client, "p :- write(stock(1)), units(a), missing:units(a,b).", 1));
        lenses = _workspace.CodeLenses(_api);
        Check(lenses[0]!, 1, ImportColumn, "units/2 · 1 Prolog call");
        Check(lenses[1]!, 2, ExportColumn, "stock/1 · 0 Prolog calls");
        _workspace.Update(new DocumentSnapshot(_source, "stock(a,b).", 1));
        Check(Assert.Single(_workspace.CodeLenses(_api))!, 1, ImportColumn, "units/2 · 0 Prolog calls");
        _workspace.EditConfigurationCurrent = false;
        Assert.Empty(_workspace.CodeLenses(_api));

        void Check(JsonNode lens, int line, int column, string title)
        {
            var command = lens["command"]!;
            Assert.Equal(title, command["title"]!.GetValue<string>());
            Assert.Equal("dotprolog.showPredicateReferences", command["command"]!.GetValue<string>());
            var args = command["arguments"]!;
            Assert.Equal(_api, args[0]!.GetValue<string>());
            Assert.Equal(4, args[1]!.GetValue<int>());
            Assert.True(JsonNode.DeepEquals(lens["range"]!["start"], args[2]));
            Assert.Equal(line, args[2]!["line"]!.GetValue<int>());
            Assert.Equal(column, args[2]!["character"]!.GetValue<int>());
            Assert.Equal(column + 5, lens["range"]!["end"]!["character"]!.GetValue<int>());
            var count = _workspace.References(_api, line, column, false).Count;
            Assert.Contains($"· {count} Prolog", title, StringComparison.Ordinal);
            Assert.EndsWith("\n" + title.Split(" · ")[1], Hover(_api, line, column), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PredicateLensesKeepQuotedOverloadsInPhysicalOrderAndFollowEdits()
    {
        const string api =
            Module + "\n" + Export + "\n" + Import + "\n:- clr_import('Shop.Stock', 'Count', 'units'/1, [out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        _workspace.Update(new DocumentSnapshot(_client, "p :- call(units, N), units(X), units(a, B).", 1));
        var lenses = _workspace.CodeLenses(_api);
        Assert.Equal(
            ["stock/1 · 0 Prolog calls", "units/2 · 2 Prolog calls", "'units'/1 · 2 Prolog calls"],
            lenses.Select(lens => lens!["command"]!["title"]!.GetValue<string>())
        );
        var range = lenses[2]!["range"]!;
        Assert.Equal(7, range["end"]!["character"]!.GetValue<int>() - range["start"]!["character"]!.GetValue<int>());
        _workspace.Close(_client);
        Assert.Equal("'units'/1 · 0 Prolog calls", _workspace.CodeLenses(_api)[2]!["command"]!["title"]!.GetValue<string>());
    }

    [Fact]
    public void ExportSelectsPairedClausesAndSharesReferencesWithResolvedModuleCalls()
    {
        var targets = _workspace.Definition(_api, 2, ExportColumn, false);
        Assert.Equal([(_source, 1, 0), (_source, 2, 0)], Locations(targets));
        Assert.True(JsonNode.DeepEquals(targets, _workspace.Definition(_client, 2, 10, false)));
        Assert.Equal([(_client, 2, 10)], Locations(_workspace.References(_api, 2, ExportColumn, false)));
        var all = _workspace.References(_source, 1, 0, true);
        Assert.Equal([(_client, 2, 10), (_api, 2, ExportColumn), (_source, 1, 0), (_source, 2, 0)], Locations(all));
        Assert.True(JsonNode.DeepEquals(all, _workspace.References(_api, 2, ExportColumn, true)));
        Assert.Empty(_workspace.Definition(_api, 2, ExportColumn + 5, false));
        Assert.Empty(_workspace.Definition(_api, 0, 17, false));
        Assert.Null(_workspace.PrepareRename(_api, 2, ExportColumn));
    }

    [Fact]
    public void ImportLinksSelectUtf16NamesAndReferencesOmitTheDeclarationOnRequest()
    {
        var link = Assert.Single(_workspace.Definition(_source, 1, 13, true))!;
        Assert.Equal(_api, link["targetUri"]!.GetValue<string>());
        Assert.Equal(12, link["originSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(ImportColumn, link["targetSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(ImportColumn + 5, link["targetSelectionRange"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal(
            Import.IndexOf(":-", StringComparison.Ordinal),
            link["targetRange"]!["start"]!["character"]!.GetValue<int>()
        );
        Assert.Equal(Import.Length - 1, link["targetRange"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal([(_api, 1, ImportColumn)], Locations(_workspace.Definition(_client, 2, 21, false)));
        Assert.Equal([(_client, 2, 20), (_source, 1, 12)], Locations(_workspace.References(_api, 1, ImportColumn, false)));
        Assert.Equal(
            [(_client, 2, 20), (_api, 1, ImportColumn), (_source, 1, 12)],
            Locations(_workspace.References(_source, 1, 12, true))
        );
        Assert.Empty(_workspace.Definition(_api, 1, Import.IndexOf("Units", StringComparison.Ordinal), false));
    }

    [Fact]
    public void ForeignResolutionRespectsGoalPositionArityAndUnknownQualifiers()
    {
        _workspace.Update(
            new DocumentSnapshot(
                _client,
                "p(units(a,b)).\np :- units(a), missing:units(a,b), M:units(a,b). % units(a,b)\np :- call(units, a, b).",
                1
            )
        );
        Assert.Equal([(_client, 2, 10), (_source, 1, 12)], Locations(_workspace.References(_api, 1, ImportColumn, false)));
        _workspace.Update(new DocumentSnapshot(_client, "units(a,b).\np :- units(a,b).", 2));
        Assert.Equal([(_client, 0, 0)], Locations(_workspace.Definition(_client, 1, 5, false)));
        Assert.Empty(_workspace.References(_api, 1, ImportColumn, false));
    }

    [Fact]
    public void SourceRenameCannotLeaveAnExportBehind()
    {
        _workspace.Update(new DocumentSnapshot(_source, ":- module(inv, [stock/1]).\nstock(1).\nlocal(1).", 1));
        _workspace.Update(new DocumentSnapshot(_client, ":- use_module(stock, [stock/1]).\nrun :- stock(1).", 1));
        Assert.Null(_workspace.PrepareRename(_source, 1, 0));
        Assert.Throws<AnalysisRequestException>(() => _workspace.Rename(_client, 1, 7, "renamed"));
        Assert.NotNull(_workspace.PrepareRename(_source, 2, 0));
    }

    [Fact]
    public void BuiltinsAndUnresolvedImportsDoNotFallBackToAClrName()
    {
        _workspace.Update(new DocumentSnapshot(_api, Api.Replace("units/2", "member/2", StringComparison.Ordinal), 1));
        _workspace.Update(new DocumentSnapshot(_client, "p :- member(a,[a]).", 1));
        Assert.Empty(_workspace.Definition(_client, 0, 5, false));
        _workspace.Close(_api);
        _workspace.Update(new DocumentSnapshot(_client, ":- use_module(missing).\np :- units(a,b).", 2));
        Assert.Empty(_workspace.Definition(_client, 1, 5, false));
    }

    [Fact]
    public void OverlaysRebuildBothDirectionsAndRestoreDiskTargetsOnClose()
    {
        _workspace.Update(new DocumentSnapshot(_api, Api.Replace("units/2", "read_units/2", StringComparison.Ordinal), 1));
        Assert.Empty(_workspace.Definition(_source, 1, 12, false));
        _workspace.Update(new DocumentSnapshot(_source, "stock(1,2).\np :- read_units(a,b).", 1));
        Assert.Empty(_workspace.Definition(_api, 2, ExportColumn, false));
        Assert.Equal([(_source, 1, 5)], Locations(_workspace.References(_api, 1, ImportColumn, false)));
        _workspace.Close(_source);
        _workspace.Close(_api);
        Assert.Equal([(_api, 1, ImportColumn)], Locations(_workspace.Definition(_source, 1, 12, false)));
        Assert.Equal(2, _workspace.Definition(_api, 2, ExportColumn, false).Count);
    }

    [Fact]
    public void ExportFollowsPhysicalIncludesAndMultipleClrAliases()
    {
        var path = Path.Combine(_folder.FullName, "items.pl");
        File.WriteAllText(path, "stock(2).");
        _workspace.Update(new DocumentSnapshot(_source, ":- module(inv, [stock/1]).\n:- include('items.pl').", 1));
        _workspace.Update(new DocumentSnapshot(_api, Api + "\n:- clr_export(stock/1, det, [out(value, integer)], 'Count').", 1));
        var included = new Uri(path).AbsoluteUri;
        var lenses = _workspace.CodeLenses(_api);
        Assert.Equal(3, lenses.Count);
        Assert.Equal("stock/1 · 1 Prolog call", lenses[1]!["command"]!["title"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(lenses[1]!["command"]!["title"], lenses[2]!["command"]!["title"]));
        Assert.Equal([(included, 0, 0)], Locations(_workspace.Definition(_api, 3, ExportColumn, false)));
        Assert.Equal(
            [(_client, 2, 10), (included, 0, 0), (_api, 2, ExportColumn), (_api, 3, ExportColumn)],
            Locations(_workspace.References(included, 0, 0, true))
        );
    }

    [Fact]
    public void ImportHoverUsesTheDeclaredStaticSignatureAndOriginToken()
    {
        const string expected = """
            Import units/2 · det · stock.dpli:2
            static long Shop.Stock.Units(string)
              in(atom) → string
              out(integer) → long
            2 Prolog calls
            """;
        var plain = expected.ReplaceLineEndings("\n");
        var declaration = _workspace.Hover(_api, 1, ImportColumn + 1, false)!;
        Assert.Equal("plaintext", declaration["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal(plain, declaration["contents"]!["value"]!.GetValue<string>());
        Assert.Equal(ImportColumn, declaration["range"]!["start"]!["character"]!.GetValue<int>());
        var call = _workspace.Hover(_client, 2, 22, true)!;
        Assert.Equal("markdown", call["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal("```text\n" + plain + "\n```", call["contents"]!["value"]!.GetValue<string>());
        Assert.Equal(2, call["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(20, call["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(25, call["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Null(_workspace.Hover(_api, 1, ImportColumn + 5, true));
        Assert.Null(_workspace.Hover(_api, 1, Import.IndexOf("Units", StringComparison.Ordinal), true));
    }

    [Fact]
    public void ExportHoverSharesTheFacadeSignatureOnlyWithTheSameSourcePredicate()
    {
        var text = Hover(_api, 2, ExportColumn);
        Assert.Contains("Export stock/1 · det · stock.dpli:3", text);
        Assert.Contains("DotProlog.WarehouseModule\nlong Stock()", text);
        Assert.Contains("out(value, integer) → long", text);
        Assert.EndsWith("\n1 Prolog call", text, StringComparison.Ordinal);
        Assert.Equal(text, Hover(_client, 2, 10));
        Assert.Equal(text, Hover(_source, 1, 0));
        Assert.Equal(text, Hover(_source, 2, 0));
        Assert.Null(_workspace.Hover(_source, 3, 0, false));
        Assert.Null(_workspace.Hover(new Uri(_project.Sources[2]).AbsoluteUri, 1, 0, false));
        _workspace.Update(new DocumentSnapshot(_client, "p(units(a,b)).\n% stock(1).\nunits(a,b).\np :- units(a,b).", 1));
        Assert.Null(_workspace.Hover(_client, 0, 2, false));
        Assert.Null(_workspace.Hover(_client, 1, 2, false));
        Assert.Null(_workspace.Hover(_client, 3, 5, false));
    }

    [Fact]
    public void PredicateHoverCountsFollowUnsavedCallsAndRestoreOnClose()
    {
        var import = Hover(_api, 1, ImportColumn);
        var export = Hover(_api, 2, ExportColumn);
        _workspace.Update(
            new DocumentSnapshot(_client, Client + "\nprobe :- stock(a), stock(b), call(units, tea, _), write(stock(c)).", 1)
        );
        Assert.EndsWith("\n3 Prolog calls", Hover(_source, 1, 0), StringComparison.Ordinal);
        Assert.Equal(Hover(_api, 2, ExportColumn), Hover(_client, 3, 9));
        Assert.EndsWith("\n3 Prolog calls", Hover(_source, 1, 12), StringComparison.Ordinal);
        Assert.Equal(Hover(_api, 1, ImportColumn), Hover(_client, 2, 20));
        _workspace.Update(new DocumentSnapshot(_client, "probe :- units(tea), write(stock(c)).", 2));
        Assert.EndsWith("\n0 Prolog calls", Hover(_source, 1, 0), StringComparison.Ordinal);
        Assert.EndsWith("\n1 Prolog call", Hover(_source, 1, 12), StringComparison.Ordinal);
        _workspace.Close(_client);
        Assert.Equal(import, Hover(_source, 1, 12));
        Assert.Equal(export, Hover(_source, 1, 0));
    }

    [Fact]
    public void PredicateHoverRetainsSignaturesWithoutCountsDuringIncompleteEvaluation()
    {
        var import = Hover(_api, 1, ImportColumn);
        var export = Hover(_api, 2, ExportColumn);
        void CheckSignatures()
        {
            Assert.Equal(import[..import.LastIndexOf('\n')], Hover(_api, 1, ImportColumn));
            Assert.Equal(export[..export.LastIndexOf('\n')], Hover(_source, 1, 0));
        }

        _workspace.EditConfigurationCurrent = false;
        CheckSignatures();
        _workspace.EditConfigurationCurrent = true;
        var second = Path.ChangeExtension(_project.Sources[0], ".dpli");
        File.WriteAllText(second, ":- clr_module('Cart').\ninvalid.");
        _workspace.ReplaceProject(_project with { Contracts = [.. _project.Contracts, second] });
        CheckSignatures();
        _workspace.ReplaceProject(_project);
        Assert.Equal(import, Hover(_api, 1, ImportColumn));
        Assert.Equal(export, Hover(_source, 1, 0));
    }

    [Fact]
    public void SourceHoverListsEveryModeWhileContractHoverSelectsTheCurrentAlias()
    {
        var api = Api + "\n:- clr_export(stock/1, semidet, [out(total, integer)], 'Count').";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var first = Hover(_api, 2, ExportColumn);
        var second = Hover(_api, 3, ExportColumn);
        Assert.Contains("long Stock()", first);
        Assert.DoesNotContain("Count", first);
        Assert.Contains("bool TryCount(out long total)", second);
        Assert.Contains("semidet · stock.dpli:4", second);
        Assert.DoesNotContain("long Stock()", second);
        const string count = "\n1 Prolog call";
        Assert.EndsWith(count, first, StringComparison.Ordinal);
        Assert.EndsWith(count, second, StringComparison.Ordinal);
        Assert.Equal(first[..^count.Length] + "\n\n" + second, Hover(_source, 1, 0));
        Assert.Equal(Hover(_source, 1, 0), Hover(_client, 2, 10));
        _workspace.Close(_api);
        Assert.Equal(first, Hover(_source, 1, 0));
    }

    [Theory]
    [InlineData("semidet, [in(a, atom), in(b, term)]", "bool Stock(string a, DotProlog.Runtime.PrologValue b)")]
    [InlineData(
        "multi, [out(a, atom), out(b, integer)]",
        "IEnumerable<StockResult> Stock(CancellationToken cancellationToken = default)"
    )]
    [InlineData(
        "nondet, [in(a, list(atom)), out(b, integer)]",
        "IEnumerable<long> Stock(IReadOnlyList<string> a, CancellationToken cancellationToken = default)"
    )]
    public void ExportHoverTracksTheGeneratedReturnConvention(string specification, string signature)
    {
        var api = Module + "\n:- clr_namespace('My.Shop').\n:- clr_export(stock/2, " + specification + ").";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var hover = Hover(_source, 3, 0);
        Assert.Contains("My.Shop.WarehouseModule\n" + signature, hover);
    }

    [Fact]
    public void ImportHoverFollowsUnsavedRecordNamesAndCollectionsWithoutLoadingTheProvider()
    {
        var api =
            Module
            + "\n:- clr_import('Shop.Missing', 'Read', units/2, [in(list(array(record(row)))), out(int32)])."
            + "\n:- clr_record(row, 'Model.Row', row, [field('Qty', integer)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var hover = Hover(_source, 1, 12);
        Assert.Contains("static int Shop.Missing.Read(IReadOnlyList<Model.Row[]>)", hover);
        Assert.Contains("in(list(array(record(row)))) → IReadOnlyList<Model.Row[]>", hover);
        Assert.EndsWith(
            "\n\nLocal record row → Model.Row\nrow/1 · stock.dpli:3\n  Qty  integer → long\n2 Prolog calls",
            hover,
            StringComparison.Ordinal
        );
        _workspace.Update(new DocumentSnapshot(_api, api.Replace("Model.Row", "Model.Item", StringComparison.Ordinal), 2));
        Assert.Contains("Model.Item[]", Hover(_source, 1, 12));
        _workspace.Update(new DocumentSnapshot(_api, api + "\ninvalid.", 3));
        Assert.Null(_workspace.Hover(_source, 1, 12, false));
    }

    [Fact]
    public void ImportHoverExpandsNestedRecordsOnceAcrossInputsAndResults()
    {
        const string api =
            Module
            + "\n:- clr_record(row, 'Model.Row', entry, [field('Qty', integer)])."
            + "\n:- clr_import('Shop.Stock', 'Read', units/2, "
            + "[in(record('Model.Batch', batch, [field('Rows', list(record(row)))])), out(array(record(row)))]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var text = Hover(_client, 2, 20);
        Assert.Contains("out(array(record(row))) → Model.Row[]", text);
        Assert.EndsWith(
            "Inline record → Model.Batch\nbatch/1\n  Rows  list(record(row)) → IReadOnlyList<Model.Row>"
                + "\n    entry/1 · stock.dpli:2\n      Qty  integer → long\n2 Prolog calls",
            text,
            StringComparison.Ordinal
        );
        Assert.Equal(text, Hover(_api, 2, api.Split('\n')[2].IndexOf("units", StringComparison.Ordinal)));
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(text[..text.LastIndexOf('\n')], Hover(_client, 2, 20));
    }

    [Fact]
    public void ExportHoverSharesLayoutsAcrossAliasesButKeepsDistinctDeclarations()
    {
        const string api =
            Module
            + "\n:- clr_record(row, 'Model.Row', row, [field('Qty', integer)])."
            + "\n:- clr_record(copy, 'Model.Row', row, [field('Qty', integer)])."
            + "\n:- clr_export(stock/1, det, [out(values, list(record(row)))])."
            + "\n:- clr_export(stock/1, semidet, [in(value, record(row))], 'Has')."
            + "\n:- clr_export(stock/1, det, [out(value, record(copy))], 'Copy').";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        const string row = "Local record row → Model.Row\nrow/1 · stock.dpli:2\n  Qty  integer → long";
        const string copy = "Local record copy → Model.Row\nrow/1 · stock.dpli:3\n  Qty  integer → long";
        var first = Hover(_api, 3, ExportColumn);
        Assert.EndsWith(row + "\n1 Prolog call", first, StringComparison.Ordinal);
        Assert.DoesNotContain(copy, first);
        var last = Hover(_api, 5, ExportColumn);
        Assert.EndsWith(copy + "\n1 Prolog call", last, StringComparison.Ordinal);
        Assert.DoesNotContain(row, last);
        var source = Hover(_source, 1, 0);
        Assert.Contains("bool Has(Model.Row value)", source);
        Assert.Contains("Copy()", source);
        Assert.EndsWith(row + "\n\n" + copy + "\n1 Prolog call", source, StringComparison.Ordinal);
        Assert.Equal(2, source.Split(row, StringSplitOptions.None).Length);
        Assert.Equal(source, Hover(_client, 2, 10));
    }

    [Fact]
    public void PredicateHoverLimitsFieldsAcrossInputAndResultAndReservesTheCallCount()
    {
        var fields = string.Join(", ", Enumerable.Range(1, 30).Select(i => $"field(p{i}, int32)"));
        var api =
            Module
            + $"\n:- clr_record(a, 'Model.A', a, [{fields}])."
            + $"\n:- clr_record(b, 'Model.B', b, [{fields}])."
            + "\n:- clr_import('Shop.Stock', 'Read', units/2, [in(record(a)), out(record(b))]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var text = _workspace.Hover(_source, 1, 12, true)!["contents"]!["value"]!.GetValue<string>();
        Assert.Contains("p30  int32 → int\n\nLocal record b", text);
        Assert.EndsWith("p18  int32 → int\n…\n2 Prolog calls\n```", text, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotedImportKeepsItsAtomAndZeroParameterSignature()
    {
        var api = Module + "\n:- clr_import('Shop.Stock', 'Count', 'item count'/1, [out(integer)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        _workspace.Update(new DocumentSnapshot(_source, "total(N) :- 'item count'(N).", 1));
        var text = Hover(_source, 0, 13);
        Assert.Contains("Import 'item count'/1 · det", text);
        Assert.Contains("static long Shop.Stock.Count()", text);
        Assert.DoesNotContain("in(", text);
    }

    [Fact]
    public void ManyAliasesHaveABoundedPreviewWithAClosedMarkdownFence()
    {
        var api =
            Api
            + string.Concat(
                Enumerable.Range(0, 85).Select(n => $"\n:- clr_export(stock/1, det, [out(value, integer)], 'Count{n}').")
            );
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var text = _workspace.Hover(_source, 1, 0, true)!["contents"]!["value"]!.GetValue<string>();
        Assert.EndsWith("\n…\n1 Prolog call\n```", text);
        Assert.True(text.Length <= 4096 + 12);
        Assert.Contains("Count84()", Hover(_api, 87, ExportColumn));
    }

    private string Hover(string uri, int line, int column) =>
        _workspace.Hover(uri, line, column, false)!["contents"]!["value"]!.GetValue<string>();

    [Fact]
    public void AmbiguousInvalidAndUnpairedContractsCannotSupplyForeignTargets()
    {
        var second = Path.ChangeExtension(_project.Sources[0], ".dpli");
        File.WriteAllText(second, ":- clr_module('Cart').\n" + Import);
        var duplicate = Start(_project with { Contracts = [.. _project.Contracts, second] });
        Assert.Empty(duplicate.Definition(_source, 1, 12, false));
        Assert.Empty(duplicate.References(_api, 1, ImportColumn, true));
        Assert.Null(duplicate.Hover(_source, 1, 12, false));
        Assert.Null(duplicate.Hover(_api, 1, ImportColumn, false));
        duplicate.Update(new DocumentSnapshot(_api, Api, 1));
        var export = Assert.Single(duplicate.CodeLenses(_api))!;
        Assert.Equal("stock/1 · 1 Prolog call", export["command"]!["title"]!.GetValue<string>());
        var unpaired = Start(_project with { Sources = [_project.Sources[0]] });
        Assert.Empty(unpaired.Definition(_client, 2, 20, false));
        _workspace.Update(new DocumentSnapshot(_api, Api + "\ninvalid.", 1));
        Assert.Empty(_workspace.CodeLenses(_api));
        Assert.Empty(_workspace.Definition(_source, 1, 12, false));
        Assert.Empty(_workspace.Definition(_api, 2, ExportColumn, false));
    }

    [Fact]
    public void ImportCompletionShowsTypesAndOffersFreshVariablesOnlyToSnippetClients()
    {
        const string text = "run(Arg1, Result, Result_2) :- write('😀'), uniTail";
        var start = text.IndexOf("uniTail", StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var plain = Completion(_client, 0, start + 3, snippets: false);
        Assert.Equal("CLR import · static long Shop.Stock.Units(string) · 1 Prolog call", plain["detail"]!.GetValue<string>());
        Assert.Equal(plain["documentation"]!.GetValue<string>() + "\n1 Prolog call", Hover(_api, 1, ImportColumn));
        Assert.Equal("units", plain["filterText"]!.GetValue<string>());
        Assert.Equal(1, plain["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("units", plain["textEdit"]!["newText"]!.GetValue<string>());

        var snippet = Completion(_client, 0, start + 3);
        Assert.Equal(plain["detail"]!.GetValue<string>(), snippet["detail"]!.GetValue<string>());
        var edit = snippet["textEdit"]!;
        Assert.Equal(2, snippet["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("units(${1:Arg1_2}, ${2:Result_3})$0", edit["newText"]!.GetValue<string>());
        Assert.Equal(start, edit["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(text.Length, edit["range"]!["end"]!["character"]!.GetValue<int>());
    }

    [Fact]
    public void ImportCompletionSharesNestedLayoutsWithHoverAndSignatureHelp()
    {
        const string api =
            Module
            + "\n:- clr_record(row, 'Model.Row', entry, [field('Qty', integer)])."
            + "\n:- clr_import('Shop.Stock', 'Read', units/2, "
            + "[in(list(array(record(row)))), out(record('Model.Total', total, [field('Amount', int32)]))]).";
        const string input = "Local record row → Model.Row\nentry/1 · stock.dpli:2\n  Qty  integer → long";
        const string output = "Inline record → Model.Total\ntotal/1\n  Amount  int32 → int";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        string Preview(bool snippets = true) => Completion(_source, 1, 15, snippets)["documentation"]!.GetValue<string>();
        var preview = Preview();
        Assert.EndsWith("\n\n" + input + "\n\n" + output, preview, StringComparison.Ordinal);
        Assert.Equal(preview, Preview(snippets: false));
        Assert.Equal(preview + "\n2 Prolog calls", Hover(_source, 1, 12));
        var parameters = _workspace.SignatureHelp(_source, 1, 18)!["signatures"]![0]!["parameters"]!;
        Assert.EndsWith(input, parameters[0]!["documentation"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith(output, parameters[1]!["documentation"]!.GetValue<string>(), StringComparison.Ordinal);
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(preview, Preview());
        Assert.Equal(preview, Hover(_source, 1, 12));
        _workspace.EditConfigurationCurrent = true;
        _workspace.Update(new DocumentSnapshot(_api, api.Replace("'Qty', integer", "'Id', int32", StringComparison.Ordinal), 2));
        Assert.Equal(preview.Replace("Qty  integer → long", "Id  int32 → int", StringComparison.Ordinal), Preview());
        _workspace.Close(_api);
        Assert.DoesNotContain("Model.Row", Preview());
    }

    [Fact]
    public void ImportCompletionKeepsOverloadsSeparateAndBoundsRepeatedLayouts()
    {
        var fields = string.Join(", ", Enumerable.Range(1, 51).Select(i => $"field(p{i}, int32)"));
        var api =
            Module
            + $"\n:- clr_record(row, 'Model.Row', entry, [{fields}])."
            + "\n:- clr_import('Shop.Stock', 'Read', units/2, [in(record(row)), out(record(row))])."
            + "\n:- clr_import('Shop.Stock', 'Count', units/1, [out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        string Preview(int arity) =>
            Assert.Single(_workspace.Completion(_source, 1, 15), item => item!["label"]!.GetValue<string>() == $"units/{arity}")![
                "documentation"
            ]!.GetValue<string>();
        Assert.DoesNotContain("Model.Row", Preview(1));
        Assert.EndsWith("p48  int32 → int\n…", Preview(2), StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_api, api.Replace(fields, "field(qty, int32)", StringComparison.Ordinal), 2));
        Assert.Equal(2, Preview(2).Split("entry/1", StringSplitOptions.None).Length);
        _workspace.Update(
            new DocumentSnapshot(_api, api.Replace(fields, $"field({new string('a', 5000)}, int32)", StringComparison.Ordinal), 3)
        );
        Assert.True(Preview(2).Length <= 4096);
        Assert.EndsWith("\n…", Preview(2), StringComparison.Ordinal);
        Assert.EndsWith("\n…\n2 Prolog calls", Hover(_source, 1, 12), StringComparison.Ordinal);
    }

    [Fact]
    public void LongImportSignaturesReserveSpaceForLiveCounts()
    {
        var api = Api.Replace("'Units'", $"'{new string('A', 5000)}'", StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var signature = _workspace.SignatureHelp(_source, 1, 18)!["signatures"]![0]!["documentation"]!.GetValue<string>();
        Assert.True(signature.Length <= 4096);
        Assert.EndsWith("\n…\n2 Prolog calls", signature, StringComparison.Ordinal);
    }

    [Fact]
    public void ImportCompletionCountsResolvedCallsAcrossUnsavedModulesAndOmitsStaleCounts()
    {
        const string signature = "CLR import · static long Shop.Stock.Units(string)";
        string Detail() => Completion(_source, 1, 15)["detail"]!.GetValue<string>();

        Assert.Equal(signature + " · 2 Prolog calls", Detail());
        _workspace.Update(new DocumentSnapshot(_client, Client + "\nextra :- units(tea, _), write(units(data, 0)).", 1));
        Assert.Equal(signature + " · 3 Prolog calls", Detail());
        Assert.EndsWith("\n3 Prolog calls", Hover(_api, 1, ImportColumn), StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_client, Client + "\nunits(local, 1).", 2));
        Assert.Equal(signature + " · 1 Prolog call", Detail());
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(signature, Detail());
        _workspace.EditConfigurationCurrent = true;
        _workspace.Close(_client);
        Assert.Equal(signature + " · 2 Prolog calls", Detail());
    }

    [Theory]
    [InlineData("uniTail(book, N).")]
    [InlineData("uni /* comment */ (book, N).")]
    [InlineData("uni/2.")]
    [InlineData("uni // 0.")]
    public void CompletionPreservesExistingArgumentsAndIndicators(string word)
    {
        _workspace.Update(new DocumentSnapshot(_client, "p :- " + word, 1));
        var item = Completion(_client, 0, 8);
        Assert.Equal(1, item["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("units", item["textEdit"]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public void CompletionKeepsOverloadsSeparateAndRefreshesUnsavedImportsOnClose()
    {
        const string text = "run :- inv:uni";
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var api = Api + "\n:- clr_import('Shop.Stock', 'Count', units/1, [out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var items = _workspace
            .Completion(_client, 0, text.Length, true)
            .Where(item => item!["filterText"]!.GetValue<string>() == "units")
            .ToArray();
        Assert.Equal(["units/1", "units/2"], items.Select(item => item!["label"]!.GetValue<string>()));
        Assert.Equal("units(${1:Result})$0", items[0]!["textEdit"]!["newText"]!.GetValue<string>());
        Assert.Equal("CLR import · static int Shop.Stock.Count() · 0 Prolog calls", items[0]!["detail"]!.GetValue<string>());
        Assert.EndsWith(" · 1 Prolog call", items[1]!["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("units(${1:Arg1}, ${2:Result})$0", items[1]!["textEdit"]!["newText"]!.GetValue<string>());
        _workspace.Update(new DocumentSnapshot(_api, api + "\ninvalid.", 2));
        Assert.DoesNotContain(_workspace.Completion(_client, 0, text.Length), IsUnits);
        _workspace.Close(_api);
        Assert.Equal("units/2", Completion(_client, 0, text.Length)["label"]!.GetValue<string>());
        Assert.DoesNotContain(
            _workspace.Completion(_client, 0, text.Length),
            item => item!["label"]!.GetValue<string>() == "units/1"
        );
    }

    [Fact]
    public void LocalAndBuiltinPredicatesWinWithoutAcquiringClrSnippets()
    {
        _workspace.Update(new DocumentSnapshot(_client, ":- module(cart, []). units(a,b).\np :- uni", 1));
        var local = Completion(_client, 1, 8);
        Assert.Equal("Predicate in cart", local["detail"]!.GetValue<string>());
        Assert.Equal(1, local["insertTextFormat"]!.GetValue<int>());
        _workspace.Update(new DocumentSnapshot(_api, Api.Replace("units/2", "member/2", StringComparison.Ordinal), 1));
        _workspace.Update(new DocumentSnapshot(_client, "p :- mem", 2));
        var builtin = Assert.Single(
            _workspace.Completion(_client, 0, 8, true),
            item => item!["label"]!.GetValue<string>() == "member/2"
        )!;
        Assert.Equal("Builtin predicate", builtin["detail"]!.GetValue<string>());
        Assert.Equal(1, builtin["insertTextFormat"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("p :- absent:uni")]
    [InlineData("p :- M:uni")]
    [InlineData(":- use_module(missing). p :- uni")]
    [InlineData("p :- 'uni")]
    [InlineData("p :- % uni")]
    public void UncertainOrNonWordSitesDoNotOfferImports(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        Assert.DoesNotContain(_workspace.Completion(_client, 0, text.Length, true), IsUnits);
    }

    [Fact]
    public void SharedIncludeRequiresAgreementOnTheClrBindingInEveryModule()
    {
        var path = Path.Combine(_folder.FullName, "probe.pl");
        File.WriteAllText(path, "probe :- uni.");
        var uri = new Uri(path).AbsoluteUri;
        const string include = ":- include('probe.pl').";
        _workspace.Update(new DocumentSnapshot(_source, Source + "\n" + include, 1));
        _workspace.Update(new DocumentSnapshot(_client, Client + "\n" + include, 1));
        Assert.Equal(2, Completion(uri, 0, 12)["insertTextFormat"]!.GetValue<int>());
        _workspace.Update(new DocumentSnapshot(_client, Client + "\nunits(book, 2).\n" + include, 2));
        Assert.DoesNotContain(_workspace.Completion(uri, 0, 12, true), IsUnits);
    }

    [Fact]
    public void CompletionRejectsDuplicateExcludedAndStrictIsoImportsAndUnrelatedLoosePrograms()
    {
        var second = Path.ChangeExtension(_project.Sources[0], ".dpli");
        File.WriteAllText(second, ":- clr_module('Cart').\n" + Import);
        foreach (
            var project in new[]
            {
                _project with
                {
                    Contracts = [.. _project.Contracts, second],
                },
                _project with
                {
                    Contracts = [],
                },
                _project with
                {
                    Mode = PrologLanguageMode.StrictIso,
                },
            }
        )
            Assert.DoesNotContain(Start(project).Completion(_source, 1, 15, true), IsUnits);
        const string loose = "untitled:other";
        _workspace.Update(new DocumentSnapshot(loose, "p :- uni", 1));
        Assert.DoesNotContain(_workspace.Completion(loose, 0, 8, true), IsUnits);
    }

    [Fact]
    public void SignatureHelpShowsInputAndReturnMappingsAtTheirPrologPositions()
    {
        var result = _workspace.SignatureHelp(_source, 1, 18)!;
        Assert.Equal(0, result["activeSignature"]!.GetValue<int>());
        Assert.Equal(0, result["activeParameter"]!.GetValue<int>());
        var signature = Assert.Single(result["signatures"]!.AsArray())!;
        Assert.Equal("units(in(atom), out(integer))", signature["label"]!.GetValue<string>());
        Assert.Equal("static long Shop.Stock.Units(string)\n2 Prolog calls", signature["documentation"]!.GetValue<string>());
        var args = signature["parameters"]!.AsArray();
        Assert.Equal("in(atom)", args[0]!["label"]!.GetValue<string>());
        Assert.Equal("Input · in(atom) → string", args[0]!["documentation"]!.GetValue<string>());
        Assert.Equal("Return value · out(integer) → long", args[1]!["documentation"]!.GetValue<string>());
        Assert.Equal(1, _workspace.SignatureHelp(_source, 1, 23)!["activeParameter"]!.GetValue<int>());
        Assert.Null(_workspace.SignatureHelp(_source, 1, 26));
        Assert.Null(_workspace.SignatureHelp(_api, 1, ImportColumn));
        Assert.Null(_workspace.SignatureHelp(_client, 2, 16));
    }

    [Theory]
    [InlineData("run :- units(", 0)]
    [InlineData("run :- inv:units(", 0)]
    [InlineData("run :- (units(pair(a,b), ", 1)]
    [InlineData("run :- units(foo(a,b, ", 0)]
    [InlineData("run :- units([a,b|Rest], ", 1)]
    [InlineData("run :- units({a,b}, ", 1)]
    [InlineData("run :- units('a,)b',", 1)]
    [InlineData("run :- units(\"x,(y\",", 1)]
    [InlineData("run :- units(units(a,", 0)]
    [InlineData("run :- units(book /* , ) */,", 1)]
    [InlineData("run :- units(book, % ) ,\r\n  ", 1)]
    [InlineData("run :- write('😀'), units(book, ", 1)]
    public void UnfinishedCallsCountOnlyTheirOwnCommas(string text, int expected)
    {
        ArgumentNullException.ThrowIfNull(text);
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var result = _workspace.SignatureHelp(_client, text.Count(c => c == '\n'), text.Length - text.LastIndexOf('\n') - 1);
        Assert.NotNull(result);
        Assert.Equal(expected, result["activeParameter"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("run :- units(a,b,")]
    [InlineData("run :- units(a,b)")]
    [InlineData("run :- units(a,b). next :- ")]
    [InlineData("run :- units(a, % comment")]
    [InlineData("run :- units(a, /* comment")]
    [InlineData("run :- units([a,b},")]
    [InlineData("run :- units (")]
    [InlineData("run :- write(units(a,")]
    [InlineData("run :- X = units(a,")]
    [InlineData("run :- 'units(a,")]
    [InlineData("run :- M:units(a,")]
    [InlineData("run :- absent:units(")]
    [InlineData(":- use_module(missing). run :- units(")]
    [InlineData("units(a,b). run :- units(")]
    [InlineData("units(a,")]
    public void SignatureHelpRejectsDataMalformedAndShadowedGoals(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        Assert.Null(_workspace.SignatureHelp(_client, 0, text.Length));
    }

    [Fact]
    public void SignatureHelpUsesUtf16OffsetsForRepeatedTypes()
    {
        const string api = Module + "\n:- clr_import('Shop.Stock', 'Read', '😀 count'/3, [in(atom), in(atom), out(integer)]).";
        const string text = "run :- '😀 count'(a, b, N).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var result = _workspace.SignatureHelp(_client, 0, text.IndexOf("b,", StringComparison.Ordinal), true)!;
        Assert.Equal(1, result["activeParameter"]!.GetValue<int>());
        var signature = Assert.Single(result["signatures"]!.AsArray())!;
        var label = signature["label"]!.GetValue<string>();
        var offsets = signature["parameters"]![1]!["label"]!.AsArray();
        var first = offsets[0]!.GetValue<int>();
        Assert.Equal(label.LastIndexOf("in(atom)", StringComparison.Ordinal), first);
        Assert.Equal("in(atom)", label[first..offsets[1]!.GetValue<int>()]);
    }

    [Fact]
    public void QuotedImportsSupportIncompleteCallsWithoutAppearingAsUnquotedCompletions()
    {
        const string api = Module + "\n:- clr_import('Shop.Stock', 'Read', 'item count'/2, [in(atom), out(integer)]).";
        const string text = "run :- 'item count'(a,";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var result = _workspace.SignatureHelp(_client, 0, text.Length)!;
        Assert.Equal("'item count'(in(atom), out(integer))", result["signatures"]![0]!["label"]!.GetValue<string>());
        Assert.DoesNotContain(_workspace.Completion(_client, 0, 6), item => item!["label"]!.GetValue<string>() == "item count/2");
    }

    [Fact]
    public void ParsedMetaGoalsReceiveHelpButDataTermsDoNot()
    {
        const string text = "run :- call(units(book, N)), write(units(book, N)).";
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        Assert.Equal(
            1,
            _workspace.SignatureHelp(_client, 0, text.IndexOf("N)", StringComparison.Ordinal))![
                "activeParameter"
            ]!.GetValue<int>()
        );
        Assert.Null(_workspace.SignatureHelp(_client, 0, text.LastIndexOf("N)", StringComparison.Ordinal)));
        const string data = "run(X) :- X = (a, units(book, N)).";
        _workspace.Update(new DocumentSnapshot(_client, data, 2));
        Assert.Null(_workspace.SignatureHelp(_client, 0, data.IndexOf("N)", StringComparison.Ordinal)));
    }

    [Fact]
    public void MethodHelpCountsOnlyResolvedCallsAndKeepsTheSignatureWhenCountsAreStale()
    {
        const string signature = "static long Shop.Stock.Units(string)";
        const string prefix = "p :- units(";
        string Help() =>
            _workspace.SignatureHelp(_client, 0, prefix.Length)!["signatures"]![0]!["documentation"]!.GetValue<string>();

        _workspace.Update(new DocumentSnapshot(_client, prefix, 1));
        Assert.Equal(signature + "\n1 Prolog call", Help());
        _workspace.Update(new DocumentSnapshot(_source, Source + "\nmore :- call(units(tea, _)), write(units(data, 0)).", 1));
        Assert.Equal(signature + "\n2 Prolog calls", Help());
        _workspace.Update(new DocumentSnapshot(_client, prefix + "book, N).", 2));
        Assert.Equal(signature + "\n3 Prolog calls", Help());
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(signature, Help());
        _workspace.EditConfigurationCurrent = true;
        _workspace.Close(_source);
        Assert.Equal(signature + "\n2 Prolog calls", Help());
    }

    [Fact]
    public void SignatureHelpNarrowsOverloadsAndTracksUnsavedContracts()
    {
        var api = Api + "\n:- clr_import('Shop.Stock', 'Count', units/1, [out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        const string call = "p :- units(";
        _workspace.Update(new DocumentSnapshot(_client, call, 1));
        var result = _workspace.SignatureHelp(_client, 0, call.Length)!;
        Assert.Equal(
            ["units(out(int32))", "units(in(atom), out(integer))"],
            result["signatures"]!.AsArray().Select(s => s!["label"]!.GetValue<string>())
        );
        Assert.Equal(
            ["static int Shop.Stock.Count()\n0 Prolog calls", "static long Shop.Stock.Units(string)\n1 Prolog call"],
            result["signatures"]!.AsArray().Select(s => s!["documentation"]!.GetValue<string>())
        );
        _workspace.Update(new DocumentSnapshot(_client, call + "a,", 2));
        var remaining = Assert.Single(_workspace.SignatureHelp(_client, 0, call.Length + 2)!["signatures"]!.AsArray())!;
        Assert.Equal("static long Shop.Stock.Units(string)\n1 Prolog call", remaining["documentation"]!.GetValue<string>());
        _workspace.Update(new DocumentSnapshot(_api, api + "\ninvalid.", 2));
        Assert.Null(_workspace.SignatureHelp(_client, 0, call.Length + 2));
        _workspace.Close(_api);
        Assert.Equal(1, _workspace.SignatureHelp(_client, 0, call.Length + 2)!["activeParameter"]!.GetValue<int>());
    }

    [Fact]
    public void ResultFixTargetsTheParsedClosingParenthesisAndCurrentVersion()
    {
        const string text = "/* 😀 */ probe :- 'units'(\r\n  'a)b' /* ) */), units(book).";
        var changes = _workspace.Update(new DocumentSnapshot(_client, text, 7));
        var warnings = Assert.Single(changes, c => c.Uri == _client).Diagnostics;
        var start = text.IndexOf("'units'", StringComparison.Ordinal);
        Assert.Empty(_workspace.CodeActions(_client, 0, 0, 0, start));
        Assert.Empty(_workspace.CodeActions(_client, 0, start + 7, 0, start + 7));
        var actions = _workspace.CodeActions(_client, 0, start, 0, start);
        Assert.Equal(2, actions.Count);
        var fix = actions[0]!;
        Assert.Equal("quickfix", fix["kind"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(warnings[0], Assert.Single(fix["diagnostics"]!.AsArray())));
        var change = Assert.Single(fix["edit"]!["documentChanges"]!.AsArray())!;
        Assert.Equal(_client, change["textDocument"]!["uri"]!.GetValue<string>());
        Assert.Equal(7, change["textDocument"]!["version"]!.GetValue<int>());
        var edit = Assert.Single(change["edits"]!.AsArray())!;
        Assert.Equal(", _", edit["newText"]!.GetValue<string>());
        var range = edit["range"]!;
        Assert.True(JsonNode.DeepEquals(range["start"], range["end"]));
        Assert.Equal(1, range["start"]!["line"]!.GetValue<int>());
        Assert.Equal("  'a)b' /* ) */".Length, range["start"]!["character"]!.GetValue<int>());
        var capture = actions[1]!;
        Assert.Equal("Capture CLR result in Result", capture["title"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(fix["diagnostics"], capture["diagnostics"]));
        var named = capture["edit"]!["documentChanges"]![0]!["edits"]![0]!;
        Assert.True(JsonNode.DeepEquals(range, named["range"]));
        Assert.Equal(", Result", named["newText"]!.GetValue<string>());
        Assert.Equal(4, _workspace.CodeActions(_client, 0, 0, 1, 100).Count);
        _workspace.EditConfigurationCurrent = false;
        Assert.Empty(_workspace.CodeActions(_client, 0, 0, 1, 100));
        _workspace.EditConfigurationCurrent = true;
        _workspace.Close(_client);
        Assert.Empty(_workspace.CodeActions(_client, 0, 0, 1, 100));
    }

    [Fact]
    public void ResultFixHandlesZeroInputMethodsAndWithdrawsOnContractChanges()
    {
        const string text = "probe :- count.";
        const string api = Api + "\n:- clr_import('Shop.Stock', 'Count', count/1, [out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        JsonArray Actions() => _workspace.CodeActions(_client, 0, 9, 0, 14);
        Assert.Empty(Actions());
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var actions = Actions();
        Assert.Equal(2, actions.Count);
        var edit = actions[0]!["edit"]!["documentChanges"]![0]!["edits"]![0]!;
        Assert.Equal("(_)", edit["newText"]!.GetValue<string>());
        Assert.Equal(text.Length - 1, edit["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal("(Result)", actions[1]!["edit"]!["documentChanges"]![0]!["edits"]![0]!["newText"]!.GetValue<string>());
        var overload = api + "\n:- clr_import('Shop.Stock', 'More', count/2, [in(atom), out(int32)]).";
        _workspace.Update(new DocumentSnapshot(_api, overload, 2));
        Assert.Empty(Actions());
        _workspace.Update(new DocumentSnapshot(_api, api, 3));
        Assert.Equal(2, Actions().Count);
        _workspace.Update(new DocumentSnapshot(_client, "probe :- count(_).", 2));
        Assert.Empty(Actions());
        Assert.Single(_workspace.Definition(_client, 0, 9, false));
    }

    [Theory]
    [InlineData("probe(Result) :- units(book), write([Result2, Result3]).", "Result4")]
    [InlineData("probe :- units(Result), write(pair(Result3, _Result2)).", "Result2")]
    [InlineData("other(Result). probe :- units(book), write('Result'). % Result", "Result")]
    [InlineData("probe :- /* Result */ units(book), write(\"Result\").", "Result")]
    [InlineData(":- initialization((units(book), write(Result))).", "Result2")]
    public void CaptureUsesOnlyVariablesInTheEntireEnclosingClause(string source, string expected)
    {
        ArgumentNullException.ThrowIfNull(source);
        _workspace.Update(new DocumentSnapshot(_client, source, 8));
        var start = source.IndexOf("units(", StringComparison.Ordinal);
        var actions = _workspace.CodeActions(_client, 0, start, 0, start);
        Assert.Equal(2, actions.Count);
        var action = actions[1]!;
        Assert.Equal($"Capture CLR result in {expected}", action["title"]!.GetValue<string>());
        var change = Assert.Single(action["edit"]!["documentChanges"]!.AsArray())!;
        Assert.Equal(8, change["textDocument"]!["version"]!.GetValue<int>());
        var edit = Assert.Single(change["edits"]!.AsArray())!;
        Assert.Equal($", {expected}", edit["newText"]!.GetValue<string>());
    }

    [Fact]
    public void CaptureRechecksTheClauseAfterEachUnsavedEdit()
    {
        const string text = "probe :- units(book), units(tea).";
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var actions = _workspace.CodeActions(_client, 0, 9, 0, 9);
        Assert.Equal("Capture CLR result in Result", actions[1]!["title"]!.GetValue<string>());
        const string updated = "probe :- units(book, Result), units(tea).";
        _workspace.Update(new DocumentSnapshot(_client, updated, 2));
        Assert.Empty(_workspace.CodeActions(_client, 0, 9, 0, 9));
        var next = _workspace.CodeActions(_client, 0, 0, 0, updated.Length);
        Assert.Equal("Capture CLR result in Result2", next[1]!["title"]!.GetValue<string>());
        var change = next[1]!["edit"]!["documentChanges"]![0]!;
        Assert.Equal(2, change["textDocument"]!["version"]!.GetValue<int>());
        Assert.Equal(", Result2", change["edits"]![0]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public void CaptureRequiresAgreementAcrossExpansionsOfAnOpenInclude()
    {
        var path = Path.Combine(_folder.FullName, "probe.pl");
        const string text = "probe :- units(book), write(Aesult).";
        File.WriteAllText(path, text);
        var uri = new Uri(path).AbsoluteUri;
        const string include = "\n:- include('probe.pl').";
        _workspace.Update(new DocumentSnapshot(_source, Source + include, 1));
        _workspace.Update(new DocumentSnapshot(_client, Client + include, 1));
        _workspace.Update(new DocumentSnapshot(uri, text, 7));
        JsonArray Actions() => _workspace.CodeActions(uri, 0, 9, 0, 9);
        var original = Actions();
        Assert.Equal(2, original.Count);
        Assert.Equal("Capture CLR result in Result", original[1]!["title"]!.GetValue<string>());
        var document = original[1]!["edit"]!["documentChanges"]![0]!["textDocument"]!;
        Assert.Equal(uri, document["uri"]!.GetValue<string>());
        Assert.Equal(7, document["version"]!.GetValue<int>());

        // Only the second reader sees Aesult as Result.
        const string conversion = "\n:- char_conversion('A', 'R').\n:- set_prolog_flag(char_conversion, on).";
        _workspace.Update(new DocumentSnapshot(_client, Client + conversion + include, 2));
        Assert.True(JsonNode.DeepEquals(original[0], Assert.Single(Actions())));
        _workspace.Update(new DocumentSnapshot(_client, Client + include, 3));
        Assert.True(JsonNode.DeepEquals(original, Actions()));
    }

    [Fact]
    public void ConversionOfTheInsertedVariableSuppressesOnlyCapture()
    {
        const string text =
            ":- char_conversion('R', 'X').\n:- set_prolog_flag(char_conversion, on).\nprobe(Xesult) :- units(book).";
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var action = Assert.Single(_workspace.CodeActions(_client, 2, 0, 2, 30))!;
        Assert.Equal("Add missing CLR result argument (_)", action["title"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("probe :- units.")]
    [InlineData("probe :- units(book, _, extra).")]
    [InlineData("probe :- units(42).")]
    [InlineData("probe :- units(book, _).")]
    [InlineData("probe :- units(book). units(book).")]
    [InlineData("probe :- units(book). units(book, 2).")]
    [InlineData("probe :- write(units(book)).")]
    [InlineData("probe --> units(book).")]
    [InlineData("probe :- units(book). broken(")]
    public void ResultFixNeverGuessesAtAnInputOrChangesAnUnrelatedGoal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _workspace.Update(new DocumentSnapshot(_client, text, 1));
        Assert.Empty(_workspace.CodeActions(_client, 0, 0, 0, text.Length));
    }

    [Fact]
    public void WrongArityHighlightsTheNameAndTracksUnsavedOverloadsWithoutBindingTheCall()
    {
        const string text = "/* 😀 */ probe :- units(book).";
        var changes = _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var diagnostics = Assert.Single(changes, c => c.Uri == _client).Diagnostics;
        var warning = Assert.Single(diagnostics)!;
        Assert.Equal("DPL3057", warning["code"]!.GetValue<string>());
        Assert.Equal(2, warning["severity"]!.GetValue<int>());
        Assert.Contains("units/2 as units(in(atom), out(integer))", warning["message"]!.GetValue<string>());
        var start = text.IndexOf("units", StringComparison.Ordinal);
        Assert.Equal(start, warning["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(start + 5, warning["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Empty(_workspace.Definition(_client, 0, start, false));
        Assert.Equal(2, _workspace.CodeActions(_client, 0, start, 0, start + 5).Count);

        var api = Api + "\n:- clr_import('Shop.Stock', 'Count', units/1, [out(int32)]).";
        changes = _workspace.Update(new DocumentSnapshot(_api, api, 1));
        Assert.Empty(Assert.Single(changes, c => c.Uri == _client).Diagnostics);
        Assert.Single(_workspace.Definition(_client, 0, start, false));
        Assert.Empty(_workspace.CodeActions(_client, 0, start, 0, start + 5));
        changes = _workspace.Close(_api);
        Assert.Equal(
            "DPL3057",
            Assert.Single(Assert.Single(changes, c => c.Uri == _client).Diagnostics)!["code"]!.GetValue<string>()
        );
        changes = _workspace.Update(new DocumentSnapshot(_client, "probe :- units(book, _).", 2));
        Assert.Empty(Assert.Single(changes, c => c.Uri == _client).Diagnostics);
    }

    [Fact]
    public void DuplicateImportsKeepTheOrdinaryUndefinedWarning()
    {
        var second = Path.ChangeExtension(_project.Sources[0], ".dpli");
        File.WriteAllText(second, ":- clr_module('Cart').\n" + Import);
        var duplicate = Start(_project with { Contracts = [.. _project.Contracts, second] });
        var changes = duplicate.Update(new DocumentSnapshot(_client, "probe :- units(book).", 1));
        var diagnostics = Assert.Single(changes, c => c.Uri == _client).Diagnostics;
        Assert.Equal("DPL3029", Assert.Single(diagnostics)!["code"]!.GetValue<string>());
        Assert.Empty(duplicate.CodeActions(_client, 0, 0, 0, 30));
    }

    private static JsonNode[] InputWarnings(IEnumerable<DiagnosticPublication> changes, string uri) =>
        [
            .. changes
                .Where(change => change.Uri == uri)
                .SelectMany(change => change.Diagnostics)
                .OfType<JsonNode>()
                .Where(item => item["code"]!.GetValue<string>() == "DPL3056"),
        ];

    [Fact]
    public void InputWarningsFollowUnsavedContractsAndUseUtf16ArgumentRanges()
    {
        const string text = "/* 😀 */ run :- units(42, ignored).";
        var changes = _workspace.Update(new DocumentSnapshot(_client, text, 1));
        var warning = Assert.Single(InputWarnings(changes, _client));
        Assert.Equal(2, warning["severity"]!.GetValue<int>());
        Assert.Contains("Argument 1 of units/2 expects in(atom) for Shop.Stock.Units", warning["message"]!.GetValue<string>());
        var start = text.IndexOf("42", StringComparison.Ordinal);
        Assert.Equal(start, warning["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(start + 2, warning["range"]!["end"]!["character"]!.GetValue<int>());

        changes = _workspace.Update(
            new DocumentSnapshot(_api, Api.Replace("in(atom)", "in(integer)", StringComparison.Ordinal), 1)
        );
        Assert.Empty(Assert.Single(changes, change => change.Uri == _client).Diagnostics);
        Assert.Single(InputWarnings(changes, _source));
        Assert.Single(InputWarnings(_workspace.Close(_api), _client));
        changes = _workspace.Update(new DocumentSnapshot(_api, Api + "\ninvalid.", 2));
        Assert.Empty(InputWarnings(changes, _client));
    }

    [Theory]
    [InlineData("int32", "-2147483648", "2147483648")]
    [InlineData("int32", "2147483647", "-2147483649")]
    [InlineData("integer", "9223372036854775807", "9223372036854775808")]
    [InlineData("integer", "-9223372036854775808", "-9223372036854775809")]
    [InlineData("integer", "6r2", "7r2")]
    [InlineData("float", "1.0", "1")]
    [InlineData("boolean", "false", "yes")]
    [InlineData("atom", "book", "\"book\"")]
    [InlineData("string", "\"book\"", "book")]
    [InlineData("list(integer)", "[1,X|Xs]", "[X,wrong|Xs]")]
    [InlineData("array(atom)", "[]", "[book|wrong]")]
    public void InputWarningsRespectRuntimeConversions(string type, string valid, string invalid)
    {
        var workspace = Start(_project with { Flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.String } });
        var api = Api.Replace("in(atom)", $"in({type})", StringComparison.Ordinal);
        workspace.Update(new DocumentSnapshot(_api, api, 1));
        var text = $"run :- units({valid}, _),\n units({invalid}, _).";
        var warning = Assert.Single(InputWarnings(workspace.Update(new DocumentSnapshot(_client, text, 1)), _client));
        Assert.Equal(1, warning["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Contains($"in({type})", warning["message"]!.GetValue<string>());
    }

    [Fact]
    public void InputWarningsPointAtNestedFieldsAndCheckEachKnownInputOnce()
    {
        const string api =
            Module
            + "\n:- clr_record(row, 'Model.Row', row, [field('Qty', int32)])."
            + "\n:- clr_import('Shop.Missing', 'Read', read_rows/3, [in(list(array(record(row)))), in(boolean), out(integer)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        const string text = "p :- read_rows([[row(X), row(bad), row(worse)]], off, ignored), read_rows([[other(1)]], true, _).";
        var warnings = InputWarnings(_workspace.Update(new DocumentSnapshot(_client, text, 1)), _client);
        Assert.Equal(
            ["bad", "off", "other(1)"],
            warnings.Select(w =>
                text[w["range"]!["start"]!["character"]!.GetValue<int>()..w["range"]!["end"]!["character"]!.GetValue<int>()]
            )
        );
        Assert.Contains("in(list(array(record(row))))", warnings[0]["message"]!.GetValue<string>());
        Assert.Contains("Argument 2", warnings[1]["message"]!.GetValue<string>());
        Assert.Contains("row/1", warnings[2]["message"]!.GetValue<string>());
    }

    [Fact]
    public void InputWarningsUseTheLiteralReadingOfEachClause()
    {
        const string text = "p :- units(\"book\", _).\n:- set_prolog_flag(double_quotes, atom).\nq :- units(\"book\", _).";
        var warning = Assert.Single(InputWarnings(_workspace.Update(new DocumentSnapshot(_client, text, 1)), _client));
        Assert.Equal(0, warning["range"]!["start"]!["line"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("chars", "list(atom)", "array(int32)")]
    [InlineData("codes", "array(int32)", "list(atom)")]
    public void QuotedListsUseTheSelectedElementTypeEvenInAnOpenTail(string reading, string valid, string invalid)
    {
        var api =
            Module + $"\n:- clr_import('Shop.Stock', 'Compare', compare_items/3, [in({valid}), in({invalid}), out(integer)]).";
        _workspace.Update(new DocumentSnapshot(_api, api, 1));
        var text =
            $":- set_prolog_flag(double_quotes, {reading}).\np :- compare_items([X|\"😀\"], \"abc\", _), compare_items(\"\", \"\", _).";
        var warning = Assert.Single(InputWarnings(_workspace.Update(new DocumentSnapshot(_client, text, 1)), _client));
        Assert.Contains("Argument 2", warning["message"]!.GetValue<string>());
    }

    [Fact]
    public void InputWarningsRequireUniqueResolvedGoalsAndSkipDataVariablesAndReturnValues()
    {
        const string text = "run(X) :- units(X, bad), units(book, wrong), write(units(42, _)), units(42), call(units(42, _)).";
        Assert.Single(InputWarnings(_workspace.Update(new DocumentSnapshot(_client, text, 1)), _client));
        var changes = _workspace.Update(new DocumentSnapshot(_client, text + "\nunits(_, _).", 2));
        Assert.Empty(InputWarnings(changes, _client));
        var second = Path.ChangeExtension(_project.Sources[0], ".dpli");
        File.WriteAllText(second, ":- clr_module('Cart').\n" + Import);
        var duplicate = Start(_project with { Contracts = [.. _project.Contracts, second] });
        Assert.Empty(InputWarnings(duplicate.Update(new DocumentSnapshot(_client, text, 1)), _client));
    }

    [Fact]
    public void SharedIncludeWarnsOnceAndClearsWhenOneContextShadowsTheImport()
    {
        var path = Path.Combine(_folder.FullName, "probe.pl");
        File.WriteAllText(path, "probe :- units(42, _).");
        var uri = new Uri(path).AbsoluteUri;
        const string include = "\n:- include('probe.pl').";
        _workspace.Update(new DocumentSnapshot(_source, Source + include, 1));
        _workspace.Update(new DocumentSnapshot(_client, Client + include, 1));
        var changes = _workspace.Update(new DocumentSnapshot(uri, "probe :- units(43, _).", 1));
        Assert.Single(InputWarnings(changes, uri));
        changes = _workspace.Update(new DocumentSnapshot(_client, Client + "\nunits(_, _)." + include, 2));
        Assert.Contains(changes, change => change.Uri == uri);
        Assert.Empty(InputWarnings(changes, uri));
    }

    private static bool IsUnits(JsonNode? item) => item!["label"]!.GetValue<string>() == "units/2";

    private JsonNode Completion(string uri, int line, int column, bool snippets = true) =>
        Assert.Single(_workspace.Completion(uri, line, column, snippets), IsUnits)!;

    public void Dispose() => _folder.Delete(recursive: true);
}
