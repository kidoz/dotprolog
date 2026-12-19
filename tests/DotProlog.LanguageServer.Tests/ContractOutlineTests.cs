using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ContractOutlineTests : IDisposable
{
    private const string Module = ":- clr_module('Stock').";
    private const string Space = ":- clr_namespace('Shop.Rules').";
    private const string Import = ":- clr_import('Shop.Data', 'Lookup', find/2, [in(atom), out(record(item))]).";
    private const string Export = ":- clr_export(get/1, det, [out(value, record(item))], 'ReadItem').";
    private const string Record =
        "/* 😀 */ :- clr_record('Row', 'Shop.Row', row, [field('Qty', integer), field('Items', array(list(record(item))))]).";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("outline # ");
    private readonly ProjectConfiguration _project;
    private readonly DocumentWorkspace _workspace;
    private readonly string _mapping;
    private readonly string _contract;

    public ContractOutlineTests()
    {
        var source = Path.Combine(_folder.FullName, "stock.pl");
        var contract = Path.ChangeExtension(source, ".dpli");
        var mapping = Path.Combine(_folder.FullName, "shared models.dplmap");
        File.WriteAllText(source, "get(item(4)).");
        File.WriteAllText(mapping, ":- clr_record(item, 'Shop.Item', item, [field('Count', int32)]).");
        File.WriteAllText(contract, string.Join("\r\n", Module, Space, Record, Import, Export));
        _contract = new Uri(contract).AbsoluteUri;
        _mapping = new Uri(mapping).AbsoluteUri;
        _project = new ProjectConfiguration(
            Path.Combine(_folder.FullName, "Shop.dplproj"),
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            [source],
            [contract]
        )
        {
            Mappings = [mapping],
        };
        _workspace = new DocumentWorkspace(PrologLanguageMode.Modern, _project);
        _workspace.StartProject();
    }

    [Fact]
    public void ContractGroupsLocalRecordsAndBindingsWithPhysicalNameRanges()
    {
        var space = Assert.Single(_workspace.Symbols(_contract, true))!;
        Assert.Equal("Shop.Rules", space["name"]!.GetValue<string>());
        var module = Assert.Single(space["children"]!.AsArray())!;
        Assert.Equal("Stock", module["name"]!.GetValue<string>());
        foreach (var group in new[] { space, module })
        {
            Assert.Equal(0, group["range"]!["start"]!["line"]!.GetValue<int>());
            Assert.Equal(4, group["range"]!["end"]!["line"]!.GetValue<int>());
            Assert.Equal(Export.Length - 1, group["range"]!["end"]!["character"]!.GetValue<int>());
        }
        var members = module["children"]!.AsArray();
        Assert.Equal(["Row", "find/2", "get/1"], Names(members));
        Assert.Equal("Local record · Shop.Row", members[0]!["detail"]!.GetValue<string>());
        Assert.Equal("Import · Shop.Data.Lookup", members[1]!["detail"]!.GetValue<string>());
        Assert.Equal("Export · det · ReadItem", members[2]!["detail"]!.GetValue<string>());
        AssertSelection(members[0]!, 2, Record, "'Row'");
        AssertSelection(members[1]!, 3, Import, "find");
        AssertSelection(members[2]!, 4, Export, "get");
        var fields = members[0]!["children"]!.AsArray();
        Assert.Equal(["Qty", "Items"], Names(fields));
        AssertSelection(fields[1]!, 2, Record, "'Items'");
        Assert.Equal("array(list(record(item)))", fields[1]!["detail"]!.GetValue<string>());
        Assert.Null(fields[1]!["children"]);
    }

    [Fact]
    public void FlatOutlineNamesImmediateContainersAndUsesTheRequestedUri()
    {
        var flat = _workspace.Symbols(_contract, false);
        Assert.Equal(["Shop.Rules", "Stock", "Row", "Qty", "Items", "find/2", "get/1"], Names(flat));
        Assert.Equal([3, 2, 5, 8, 8, 6, 12], flat.Select(entry => entry!["kind"]!.GetValue<int>()));
        Assert.Equal(
            ["Shop.Rules", "Stock", "Row", "Row", "Stock", "Stock"],
            flat.Skip(1).Select(entry => entry!["containerName"]!.GetValue<string>())
        );
        Assert.All(flat, entry => Assert.Equal(_contract, entry!["location"]!["uri"]!.GetValue<string>()));
        var mapping = _workspace.Symbols(_mapping, false);
        Assert.Equal(["item", "Count"], Names(mapping));
        Assert.Equal("item", mapping[1]!["containerName"]!.GetValue<string>());
        Assert.Equal(_mapping, mapping[1]!["location"]!["uri"]!.GetValue<string>());
    }

    [Fact]
    public void InlineFieldsAndOverloadsStayWithTheirDeclarations()
    {
        const string inline =
            ":- clr_export(get/1, det, [out(row, record('Shop.Box', box, [field('Item', record('Shop.Row', row, [field('Sku', atom)]))]))]).";
        _workspace.Update(new DocumentSnapshot(_contract, inline + "\n" + Export + "\n" + Module, 2));
        var root = Assert.Single(_workspace.Symbols(_contract, true))!;
        var exports = root["children"]!.AsArray();
        Assert.Equal(["get/1", "get/1"], Names(exports));
        Assert.Equal(["Stock", "get/1", "Shop.Box", "Item", "Sku", "get/1"], Names(_workspace.Symbols(_contract, false)));
        Assert.Null(exports[1]!["children"]);
        Assert.Equal(0, root["range"]!["start"]!["line"]!.GetValue<int>());
        AssertSelection(root, 2, Module, "'Stock'");
    }

    [Fact]
    public void OutlineUsesRecoveredUnsavedDeclarationsAndClearsExcludedFiles()
    {
        _workspace.Update(new DocumentSnapshot(_mapping, Module + "\n" + Record + "\n:- clr_record(broken,", 3));
        var record = Assert.Single(_workspace.Symbols(_mapping, true))!;
        Assert.Equal("Shared record · Shop.Row", record["detail"]!.GetValue<string>());
        AssertSelection(record, 1, Record, "'Row'");
        _workspace.Close(_mapping);
        Assert.Equal(["item", "Count"], Names(_workspace.Symbols(_mapping, false)));
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Empty(_workspace.Symbols(_mapping, true));
        Assert.Equal(["Shop.Rules", "Stock", "get/1"], Names(_workspace.Symbols(_contract, false)));
        _workspace.ReplaceProject(_project with { Contracts = [], Mappings = [] });
        Assert.Empty(_workspace.Symbols(_contract, false));
        Assert.Empty(_workspace.Symbols(_mapping, true));
    }

    [Fact]
    public void DuplicateModulesDoNotCaptureOtherDeclarations()
    {
        _workspace.Update(new DocumentSnapshot(_contract, Module + "\n" + Export + "\n" + Module, 1));
        Assert.Equal(["Stock", "get/1", "Stock"], Names(_workspace.Symbols(_contract, true)));
    }

    private static string[] Names(JsonArray items) => [.. items.Select(item => item!["name"]!.GetValue<string>())];

    private static void AssertSelection(JsonNode item, int line, string text, string name)
    {
        var range = item["selectionRange"]!;
        var column = text.IndexOf(name, StringComparison.Ordinal);
        Assert.Equal(line, range["start"]!["line"]!.GetValue<int>());
        Assert.Equal(column, range["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + name.Length, range["end"]!["character"]!.GetValue<int>());
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
