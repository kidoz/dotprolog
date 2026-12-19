using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ContractNavigationTests : IDisposable
{
    private const string Shared = "/* 😀 */ :- clr_record(item, 'Shop.Item', item, [field('Name', atom)]).";
    private const string Container = ":- clr_record(box, 'Shop.Box', box, [field('Items', array(list(record(item))))]).";
    private const string Local = ":- clr_record(local, 'Shop.Local', local, [field('In', record(item))]).";
    private const string Export = ":- clr_export(get/1, det, [out(value, list(record(item)))]).";
    private const string Import = ":- clr_import('Shop.Stock', 'Get', find/2, [in(record(item)),out(record(box))]).";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("shop nav # ");
    private readonly ProjectConfiguration _project;
    private readonly DocumentWorkspace _workspace;

    public ContractNavigationTests()
    {
        Write("a.dplmap", Container);
        Write("z.dplmap", Shared);
        Write("one.pl", "get([]).");
        Write("two.pl", "run.");
        Write("one.dpli", ":- clr_module('One').\r\n" + Local + "\r\n" + Export);
        Write("two.dpli", ":- clr_module('Two').\n" + Import);
        _project = new ProjectConfiguration(
            FilePath("shop.dplproj"),
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            [FilePath("one.pl"), FilePath("two.pl")],
            [FilePath("two.dpli"), FilePath("one.dpli")]
        )
        {
            Mappings = [FilePath("z.dplmap"), FilePath("a.dplmap")],
        };
        _workspace = new DocumentWorkspace(PrologLanguageMode.Modern, _project);
        _workspace.StartProject();
    }

    [Theory]
    [InlineData("get([it|em(tea)]).", "z.dplmap")]
    [InlineData("get([]). run :- get([|item(tea)]).", "z.dplmap")]
    [InlineData("run :- find(it|em(tea), X).", "z.dplmap")]
    [InlineData("run :- find(X, |box([[item(tea)]])).", "a.dplmap")]
    [InlineData("run :- find(X, box([[], [item(a), |item(b)]])).", "z.dplmap")]
    [InlineData("run :- call(find(|item(a), _)).", "z.dplmap")]
    [InlineData("run :- find(item(a), |item(b)).", null)]
    [InlineData("run :- find(|item(a,b), _).", null)]
    [InlineData("run :- find(|item(a)).", null)]
    [InlineData("run :- find(other(|item(a)), _).", null)]
    [InlineData("run :- write(find(|item(a), _)).", null)]
    [InlineData("find(_, _). run :- find(|item(a), _).", null)]
    [InlineData("run :- find(item(|a), _).", null)]
    [InlineData("item(a). run :- |item(a).", "one.pl")]
    public void ConstructorsRequireAnExactMappedPosition(string source, string? target)
    {
        ArgumentNullException.ThrowIfNull(source);
        var column = source.IndexOf('|', StringComparison.Ordinal);
        Edit("one.pl", source.Remove(column, 1), 1);
        var locations = _workspace.Definition(UriOf("one.pl"), 0, column, false);
        if (target is null)
            Assert.Empty(locations);
        else
            Assert.Equal(UriOf(target), Assert.Single(locations)!["uri"]!.GetValue<string>());
        var hover = _workspace.Hover(UriOf("one.pl"), 0, column, false);
        if (target is null or "one.pl")
            Assert.Null(hover);
        else
            Assert.Contains(target + ":1", hover!["contents"]!["value"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void FieldHintsUseArgumentPositionsInSourceOrderAndRespectHalfOpenRanges()
    {
        const string api = """
            :- clr_module('Two').
            :- clr_record(batch, 'Shop.Batch', pack, [field('Goods', list(record(item))), field('Count', int32)]).
            :- clr_import('Shop.Stock', 'Get', find/2, [in(record(item)),out(record(batch))]).
            """;
        Edit("two.dpli", api, 1);
        const string first = "p :- write('😀'), find('item'( /* key */ tea), pack([item(A),";
        const string second = "  item(B)], 42)).";
        Edit("one.pl", first + "\r\n" + second, 1);
        var uri = UriOf("one.pl");
        var hints = _workspace.InlayHints(uri, 0, 0, 1, second.Length);
        Assert.Equal(["Name:", "Goods:", "Name:", "Name:", "Count:"], Labels(hints));
        Assert.Equal([0, 0, 0, 1, 1], hints.Select(hint => hint!["position"]!["line"]!.GetValue<int>()));
        Assert.Equal(
            [
                first.IndexOf("tea", StringComparison.Ordinal),
                first.IndexOf('[', StringComparison.Ordinal),
                first.IndexOf('A', StringComparison.Ordinal),
                second.IndexOf('B', StringComparison.Ordinal),
                second.IndexOf("42", StringComparison.Ordinal),
            ],
            hints.Select(hint => hint!["position"]!["character"]!.GetValue<int>())
        );
        Assert.All(
            hints,
            hint =>
            {
                Assert.Equal(2, hint!["kind"]!.GetValue<int>());
                Assert.True(hint["paddingRight"]!.GetValue<bool>());
                Assert.Null(hint["textEdits"]);
            }
        );
        var start = second.IndexOf('B', StringComparison.Ordinal);
        var end = second.IndexOf("42", StringComparison.Ordinal);
        Assert.Equal(["Name:"], Labels(_workspace.InlayHints(uri, 1, start, 1, end)));
        Assert.Empty(_workspace.InlayHints(uri, 1, start, 1, start));
        Assert.Empty(_workspace.InlayHints(UriOf("two.dpli"), 0, 0, 5, 0));
    }

    [Theory]
    [InlineData("get([item(tea)]).", "Name:")]
    [InlineData("get([]). run :- get([item(tea)]).", "Name:")]
    [InlineData("run :- find(_, box([[item(tea)]])).", "Items: Name:")]
    [InlineData("run :- find(item(a,b), _).", "")]
    [InlineData("run :- find(item(a), item(b)).", "Name:")]
    [InlineData("run :- write(find(item(a), _)).", "")]
    [InlineData("find(_, _). run :- find(item(a), _).", "")]
    [InlineData("p :- find(item(a), ", "")]
    public void FieldHintsRequireResolvedConstructors(string text, string expected)
    {
        Edit("one.pl", text, 1);
        Assert.Equal(expected, string.Join(" ", Labels(_workspace.InlayHints(UriOf("one.pl"), 0, 0, 1, 0))));
    }

    private static string[] Labels(JsonArray hints) => [.. hints.Select(hint => hint!["label"]!.GetValue<string>())];

    [Fact]
    public void ConstructorUsesTheDeclaringContractEvenWithIdenticalLocalAndSharedLayouts()
    {
        const string api = """
            :- clr_module('Two').
            :- clr_record(stock, 'Shop.Item', item, [field('Name', atom)]).
            :- clr_import('Shop.Stock', 'Get', find/2, [in(record(stock)),out(record(item))]).
            """;
        Edit("two.dpli", api, 1);
        const string source = "p :- write('😀'), find('item'(a), item(b)).";
        Edit("one.pl", source, 1);
        var first = source.IndexOf("'item'", StringComparison.Ordinal);
        var link = Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, first + 2, true))!;
        var hover = _workspace.Hover(UriOf("one.pl"), 0, first + 2, true)!;
        Assert.True(JsonNode.DeepEquals(link["originSelectionRange"], hover["range"]));
        Assert.Equal(
            "```text\nLocal record stock → Shop.Item\nitem/1 · two.dpli:2\n  Name  atom → string\n```",
            hover["contents"]!["value"]!.GetValue<string>()
        );
        Assert.Null(_workspace.Hover(UriOf("one.pl"), 0, first + 6, true));
        Assert.Equal(UriOf("two.dpli"), link["targetUri"]!.GetValue<string>());
        Assert.Equal(first, link["originSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(first + 6, link["originSelectionRange"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal(1, link["targetRange"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(0, link["targetRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(":- clr_record(".Length, link["targetSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(":- clr_record(stock".Length, link["targetSelectionRange"]!["end"]!["character"]!.GetValue<int>());
        var second = source.LastIndexOf("item", StringComparison.Ordinal);
        var shared = Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, second, false))!;
        Assert.Equal(UriOf("z.dplmap"), shared["uri"]!.GetValue<string>());
        Edit("two.dpli", api.Replace("record(stock)", "record(item)", StringComparison.Ordinal), 2);
        var rebound = Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, first, false))!;
        Assert.Equal(UriOf("z.dplmap"), rebound["uri"]!.GetValue<string>());
        Assert.StartsWith(
            "Shared record item → Shop.Item\nitem/1 · z.dplmap:1",
            _workspace.Hover(UriOf("one.pl"), 0, first, false)!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void InlineConstructorHoverWorksWithoutAnyNamedMappings()
    {
        const string api = """
            :- clr_module('Two').
            :- clr_import('Shop.Stock', 'Get', find/2, [in(list(record('Shop.Pair', pair, [field('Key', atom), field('Units', int32)]))),out(integer)]).
            """;
        Edit("two.dpli", api, 1);
        _workspace.ReplaceProject(_project with { Mappings = [], Contracts = [FilePath("two.dpli")] });
        const string source = "p :- find([pair(tea, 3)], _).";
        Edit("two.pl", source, 1);
        var column = source.IndexOf("pair", StringComparison.Ordinal);
        var uri = UriOf("two.pl");
        var hover = _workspace.Hover(uri, 0, column, false)!;
        Assert.Equal(
            "Inline record → Shop.Pair\npair/2\n  Key  atom → string\n  Units  int32 → int",
            hover["contents"]!["value"]!.GetValue<string>()
        );
        Assert.Empty(_workspace.Definition(uri, 0, column, false));
        Assert.Equal(["Key:", "Units:"], Labels(_workspace.InlayHints(uri, 0, 0, 1, 0)));
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        Assert.Empty(_workspace.InlayHints(uri, 0, 0, 1, 0));
    }

    [Fact]
    public void ConstructorHoverFollowsNestedFieldsAndInvalidatesOnMappingErrors()
    {
        const string source = "p :- find(X, box([[item(tea)]])).";
        Edit("one.pl", source, 1);
        string? Read(string name) =>
            _workspace
                .Hover(UriOf("one.pl"), 0, source.IndexOf(name, StringComparison.Ordinal), false)
                ?["contents"]!["value"]!.GetValue<string>();
        var original = Read("box");
        Assert.Contains("Items  array(list(record(item))) → IReadOnlyList<Shop.Item>[]", original, StringComparison.Ordinal);
        Assert.Contains("Name  atom → string", original, StringComparison.Ordinal);
        Assert.Equal("Shared record item → Shop.Item\nitem/1 · z.dplmap:1\n  Name  atom → string", Read("item"));
        Edit("z.dplmap", Shared.Replace("atom", "integer", StringComparison.Ordinal), 1);
        Assert.Contains("Name  integer → long", Read("box"), StringComparison.Ordinal);
        Assert.Contains("Name  integer → long", Read("item"), StringComparison.Ordinal);
        Edit("z.dplmap", Shared + "\n" + Shared, 2);
        Assert.Null(Read("box"));
        Assert.Null(Read("item"));
        _workspace.Close(UriOf("z.dplmap"));
        Assert.Equal(original, Read("box"));
    }

    [Fact]
    public void InlineRecordsOnlyLinkTheirNamedChildren()
    {
        const string api = """
            :- clr_module('Two').
            :- clr_import('Shop.Stock', 'Get', find/2, [in(record('Shop.Row', item, [field('X', record(item))])),out(integer)]).
            """;
        Edit("two.dpli", api, 1);
        const string source = "p :- find(item(item(a)), _).";
        Edit("two.pl", source, 1);
        Assert.Empty(_workspace.Definition(UriOf("two.pl"), 0, source.IndexOf("item", StringComparison.Ordinal), false));
        var inner = _workspace.Definition(UriOf("two.pl"), 0, source.LastIndexOf("item", StringComparison.Ordinal), false);
        Assert.Equal(UriOf("z.dplmap"), Assert.Single(inner)!["uri"]!.GetValue<string>());
    }

    [Fact]
    public void IncludeRequiresEveryExpansionToUseTheSameImport()
    {
        const string include = ":- include('probe.pl').";
        const string call = "p :- find(item(a), _).";
        Write("probe.pl", call);
        Edit("one.pl", ":- module(one, []). get([]). " + include, 1);
        Edit("two.pl", ":- module(two, []). " + include, 1);
        var column = call.IndexOf("item", StringComparison.Ordinal);
        Assert.Single(_workspace.Definition(UriOf("probe.pl"), 0, column, true));
        Assert.NotNull(_workspace.Hover(UriOf("probe.pl"), 0, column, true));
        Assert.Equal(["Name:"], Labels(_workspace.InlayHints(UriOf("probe.pl"), 0, 0, 1, 0)));
        Edit("two.pl", ":- module(two, []). find(_, _). " + include, 2);
        Assert.Empty(_workspace.Definition(UriOf("probe.pl"), 0, column, true));
        Assert.Null(_workspace.Hover(UriOf("probe.pl"), 0, column, true));
        Assert.Empty(_workspace.InlayHints(UriOf("probe.pl"), 0, 0, 1, 0));
    }

    [Fact]
    public void MultipleExportModesDoNotAssumeOneLayout()
    {
        const string source = "get([item(a)]).";
        Edit("one.pl", source, 1);
        var column = source.IndexOf("item", StringComparison.Ordinal);
        Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, column, false));
        const string api = ":- clr_module('One').\n" + Export + "\n:- clr_export(get/1, det, [out(value, term)], 'ReadTerm').";
        Edit("one.dpli", api, 1);
        Assert.Single(_workspace.Definition(UriOf("one.dpli"), 2, ":- clr_export(".Length, false));
        Assert.Empty(_workspace.Definition(UriOf("one.pl"), 0, column, false));
        Assert.Null(_workspace.Hover(UriOf("one.pl"), 0, column, false));
        Assert.Empty(_workspace.InlayHints(UriOf("one.pl"), 0, 0, 1, 0));
    }

    [Fact]
    public void ForwardReferencesUseUtf16TokenRangesAndRespectIncludeDeclaration()
    {
        var origin = Container.IndexOf("item", StringComparison.Ordinal);
        var target = Shared.IndexOf("item", StringComparison.Ordinal);
        var link = Assert.Single(_workspace.Definition(UriOf("a.dplmap"), 0, origin, true))!;
        Assert.Equal(UriOf("z.dplmap"), link["targetUri"]!.GetValue<string>());
        Assert.Equal(origin, link["originSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(target, link["targetSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(target + 4, link["targetSelectionRange"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal(
            Shared.IndexOf(":-", StringComparison.Ordinal),
            link["targetRange"]!["start"]!["character"]!.GetValue<int>()
        );
        var uses = _workspace.References(UriOf("z.dplmap"), 0, target, false);
        Assert.Equal(
            [UriOf("a.dplmap"), UriOf("one.dpli"), UriOf("one.dpli"), UriOf("two.dpli")],
            uses.Select(location => location!["uri"]!.GetValue<string>())
        );
        Assert.Equal(2, uses[2]!["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(
            5,
            _workspace.References(UriOf("one.dpli"), 2, Export.IndexOf("item", StringComparison.Ordinal), true).Count
        );
        Assert.Empty(_workspace.References(UriOf("z.dplmap"), 0, target + 4, true));
        Assert.Empty(_workspace.Definition(UriOf("z.dplmap"), 0, Shared.LastIndexOf("item", StringComparison.Ordinal), false));
    }

    [Fact]
    public void LocalNamesArePrivateAndInlineFieldsAreReferences()
    {
        const string use = ":- clr_export(p/1, det, [out(v, record('Shop.Row', row, [field('X', record(local))]))]).";
        foreach (var file in new[] { "one.dpli", "two.dpli" })
            Edit(file, use + "\n" + Local, 1);
        var column = use.IndexOf("local", StringComparison.Ordinal);
        var target = Assert.Single(_workspace.Definition(UriOf("one.dpli"), 0, column, false))!;
        Assert.Equal(UriOf("one.dpli"), target["uri"]!.GetValue<string>());
        Assert.Equal(1, target["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Single(_workspace.References(UriOf("two.dpli"), 0, column, false));
        Assert.Empty(_workspace.Definition(UriOf("one.dpli"), 0, use.IndexOf("Shop", StringComparison.Ordinal), false));
        Assert.Empty(_workspace.References(UriOf("one.dpli"), 0, use.IndexOf("field", StringComparison.Ordinal), true));
        Assert.Null(_workspace.PrepareRename(UriOf("one.dpli"), 0, column));
    }

    [Fact]
    public void CompletionSurvivesIncompleteInputAndReplacesTheEntireWord()
    {
        const string partial = "/* 😀 */ :- clr_export(get/1, det, [out(value, list(record(itz";
        Edit("one.dpli", Local + "\n" + partial, 1);
        var item = Assert.Single(_workspace.Completion(UriOf("one.dpli"), 1, partial.Length - 1))!;
        Assert.Equal("item", item["label"]!.GetValue<string>());
        Assert.Equal("Shared record Shop.Item", item["detail"]!.GetValue<string>());
        var edit = item["textEdit"]!;
        Assert.Equal("item", edit["newText"]!.GetValue<string>());
        Assert.Equal(partial.Length - 3, edit["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(partial.Length, edit["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Equal(["box", "item", "local"], Labels("one.dpli", 1, partial.Length - 3));
        Assert.Equal(["box", "item"], Labels("two.dpli", 1, Import.IndexOf("item", StringComparison.Ordinal)));
        Assert.Equal(["item"], Labels("a.dplmap", 0, Container.IndexOf("item", StringComparison.Ordinal)));
    }

    [Fact]
    public void QuotedIdentifiersNavigateAndCompleteAsAtoms()
    {
        const string declaration = ":- clr_record('Order', 'Shop.Order', order, [field('Id', integer)]).";
        const string use = ":- clr_export(get/1, det, [out(value, record('Order'))]).";
        Edit("z.dplmap", declaration, 1);
        Edit("one.dpli", use, 1);
        var column = use.IndexOf("Order", StringComparison.Ordinal);
        var target = Assert.Single(_workspace.Definition(UriOf("one.dpli"), 0, column, false))!;
        Assert.Equal(
            7,
            target["range"]!["end"]!["character"]!.GetValue<int>() - target["range"]!["start"]!["character"]!.GetValue<int>()
        );
        Assert.Empty(Labels("one.dpli", 0, column + 1));
        Edit("one.dpli", use[..(column - 1)] + "Or", 2);
        var item = Assert.Single(_workspace.Completion(UriOf("one.dpli"), 0, column + 1))!;
        Assert.Equal("'Order'", item["textEdit"]!["newText"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("% :- clr_export(p/1, det, [out(v, record(it")]
    [InlineData(":- clr_export(p/1, det, [out(v, record(/* it")]
    [InlineData(":- clr_export(p/1, det, [out(v, record('it")]
    [InlineData(":- clr_export(p/1, det, [out(record(it")]
    [InlineData(":- clr_module(record(it")]
    [InlineData(":- clr_export(p/1, det, [out(v, record(it, row, []))]).")]
    [InlineData("p(record(it")]
    public void CommentsQuotedTextDataAndInlineTypesDoNotOfferMappings(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Edit("one.dpli", text, 1);
        Assert.Empty(Labels("one.dpli", 0, text.LastIndexOf("it", StringComparison.Ordinal) + 2));
    }

    [Fact]
    public void DirectiveChoicesReflectModeAndFileRole()
    {
        Edit("one.dpli", ":- clr_", 1);
        Edit("a.dplmap", ":- clr_", 1);
        Assert.Equal(["clr_record"], Labels("a.dplmap", 0, 7));
        Assert.Equal(["clr_module", "clr_namespace", "clr_export", "clr_import", "clr_record"], Labels("one.dpli", 0, 7));
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Empty(Labels("a.dplmap", 0, 7));
        Assert.Equal(["clr_module", "clr_namespace", "clr_export"], Labels("one.dpli", 0, 7));
        Assert.Empty(_workspace.Definition(UriOf("two.dpli"), 1, Import.IndexOf("item", StringComparison.Ordinal), false));
    }

    [Fact]
    public void ConflictsAndChangesNeverReturnStaleTargets()
    {
        var uri = UriOf("one.dpli");
        var column = Export.IndexOf("item", StringComparison.Ordinal);
        var fork = _workspace.Fork();
        Edit("a.dplmap", Shared, 1);
        Assert.Empty(_workspace.Definition(uri, 2, column, false));
        Assert.Empty(_workspace.References(uri, 2, column, true));
        Assert.DoesNotContain("item", Labels("one.dpli", 2, column));
        Assert.Single(fork.Definition(uri, 2, column, false));
        _workspace.Close(UriOf("a.dplmap"));
        Assert.Single(_workspace.Definition(uri, 2, column, false));
        Edit("one.dpli", Shared + "\n" + Export, 1);
        Assert.Empty(_workspace.Definition(uri, 1, column, false));
        Assert.Single(_workspace.Definition(UriOf("two.dpli"), 1, Import.IndexOf("item", StringComparison.Ordinal), false));
        _workspace.Close(uri);
        Write("z.dplmap", "");
        _workspace.DiskChanged([UriOf("z.dplmap")]);
        Assert.Empty(_workspace.Definition(uri, 2, column, true));
        _workspace.ReplaceProject(_project with { Mappings = [] });
        Assert.Empty(_workspace.References(UriOf("a.dplmap"), 0, Container.IndexOf("item", StringComparison.Ordinal), true));
    }

    [Fact]
    public void SharedRenameFromNestedUseIncludesOnlyNamesAndCurrentVersions()
    {
        var uri = UriOf("a.dplmap");
        var column = Container.IndexOf("item", StringComparison.Ordinal);
        var declaration = Shared.IndexOf("item", StringComparison.Ordinal);
        Edit("z.dplmap", Shared + " % record(item)", 8);
        Edit(
            "two.dpli",
            ":- clr_module('Two').\n" + Import.Replace("record(item)", "record('item')", StringComparison.Ordinal),
            3
        );
        var prepared = _workspace.PrepareRename(uri, 0, column)!;
        Assert.Equal("item", prepared["placeholder"]!.GetValue<string>());
        Assert.Equal(column, prepared["range"]!["start"]!["character"]!.GetValue<int>());

        var edit = _workspace.Rename(uri, 0, column, "OrderLine");
        Assert.True(JsonNode.DeepEquals(edit, _workspace.Rename(UriOf("z.dplmap"), 0, declaration, "OrderLine")));
        var changes = edit["documentChanges"]!.AsArray();
        Assert.Equal(
            [UriOf("a.dplmap"), UriOf("one.dpli"), UriOf("two.dpli"), UriOf("z.dplmap")],
            changes.Select(change => change!["textDocument"]!["uri"]!.GetValue<string>())
        );
        Assert.Equal(
            new int?[] { null, null, 3, 8 },
            changes.Select(change => change!["textDocument"]!["version"]?.GetValue<int>())
        );
        Assert.Equal([1, 2, 1, 1], changes.Select(change => change!["edits"]!.AsArray().Count));
        Assert.All(
            changes.SelectMany(change => change!["edits"]!.AsArray()),
            change => Assert.Equal("'OrderLine'", change!["newText"]!.GetValue<string>())
        );
        var quoted = changes[2]!["edits"]![0]!["range"]!;
        Assert.Equal(6, quoted["end"]!["character"]!.GetValue<int>() - quoted["start"]!["character"]!.GetValue<int>());
        Assert.Equal(declaration, changes[3]!["edits"]![0]!["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Null(_workspace.PrepareRename(UriOf("z.dplmap"), 0, Shared.LastIndexOf("item", StringComparison.Ordinal)));
        Assert.Null(_workspace.PrepareRename(UriOf("one.dpli"), 1, Local.IndexOf("local", StringComparison.Ordinal)));
        Assert.Empty(_workspace.Rename(uri, 0, column, "item")["documentChanges"]!.AsArray());
    }

    [Fact]
    public void RenameSkipsMatchingFunctorPropertyArgumentAndMethodNames()
    {
        const string text =
            ":- clr_module('One').\n"
            + ":- clr_export(get/1, det, [out(item, record('Shop.Row', item, [field(item, record(item))]))], item).";
        Edit("one.dpli", text, 1);
        var uri = UriOf("one.dpli");
        var line = text.Split('\n')[1];
        var column = line.IndexOf("record(item)", StringComparison.Ordinal) + "record(".Length;
        var changes = _workspace.Rename(uri, 1, column, "goods")["documentChanges"]!.AsArray();
        var contract = Assert.Single(changes, change => change!["textDocument"]!["uri"]!.GetValue<string>() == uri);
        var edit = Assert.Single(contract!["edits"]!.AsArray())!;
        Assert.Equal("goods", edit["newText"]!.GetValue<string>());
        Assert.Equal(column, edit["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 4, edit["range"]!["end"]!["character"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("box", -32803)]
    [InlineData("local", -32803)]
    [InlineData("", -32602)]
    [InlineData("1thing", -32602)]
    [InlineData("bad-name", -32602)]
    [InlineData("'quoted'", -32602)]
    [InlineData("name). injected(", -32602)]
    public void SharedRenameRefusesConflictsAndInvalidIdentifiers(string name, int code)
    {
        // Even a contract that does not use item cannot declare the new shared name.
        Edit("one.dpli", ":- clr_module('One'). " + Local.Replace("record(item)", "atom", StringComparison.Ordinal), 1);
        var uri = UriOf("z.dplmap");
        var column = Shared.IndexOf("item", StringComparison.Ordinal);
        var error = Assert.Throws<AnalysisRequestException>(() => _workspace.Rename(uri, 0, column, name));
        Assert.Equal(code, error.Code);
        Assert.Equal("item", _workspace.PrepareRename(uri, 0, column)!["placeholder"]!.GetValue<string>());
    }

    [Fact]
    public void SharedRenameRequiresACompleteCurrentProjectEvenForDirectRequests()
    {
        var uri = UriOf("z.dplmap");
        var column = Shared.IndexOf("item", StringComparison.Ordinal);
        void Refused()
        {
            Assert.Null(_workspace.PrepareRename(uri, 0, column));
            Assert.Equal(-32803, Assert.Throws<AnalysisRequestException>(() => _workspace.Rename(uri, 0, column, "goods")).Code);
        }

        _workspace.EditConfigurationCurrent = false;
        Refused();
        _workspace.EditConfigurationCurrent = true;
        Edit("one.dpli", ":- clr_module('One').\n" + Export + "\n:- clr_export(", 1);
        Refused();
        Edit(
            "one.dpli",
            ":- clr_module('One').\n" + Export.Replace("record(item)", "record(goods)", StringComparison.Ordinal),
            2
        );
        Refused();
        _workspace.Close(UriOf("one.dpli"));
        Edit("a.dplmap", Shared, 1);
        Refused();
        _workspace.Close(UriOf("a.dplmap"));
        _workspace.ReplaceProject(_project with { Contracts = [.. _project.Contracts, FilePath("missing.dpli")] });
        Refused();
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Refused();
        _workspace.ReplaceProject(_project);
        Assert.NotNull(_workspace.PrepareRename(uri, 0, column));
    }

    [Fact]
    public void RecordHoverUsesTheOriginRangeAndResolvedFieldTypes()
    {
        var uri = UriOf("two.dpli");
        var column = Import.IndexOf("box", StringComparison.Ordinal);
        var hover = _workspace.Hover(uri, 1, column + 1, false)!;
        const string expected = """
            Shared record box → Shop.Box
            box/1 · a.dplmap:1
              Items  array(list(record(item))) → IReadOnlyList<Shop.Item>[]
                item/1 · z.dplmap:1
                  Name  atom → string
            """;
        Assert.Equal("plaintext", hover["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal(expected.ReplaceLineEndings("\n"), hover["contents"]!["value"]!.GetValue<string>());
        Assert.Equal(1, hover["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(column, hover["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 3, hover["range"]!["end"]!["character"]!.GetValue<int>());
        var declaration = _workspace.Hover(UriOf("a.dplmap"), 0, Container.IndexOf("box", StringComparison.Ordinal), true)!;
        Assert.Equal("markdown", declaration["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal(
            "```text\n" + expected.ReplaceLineEndings("\n") + "\n```",
            declaration["contents"]!["value"]!.GetValue<string>()
        );
        Assert.Null(_workspace.Hover(uri, 1, column + 3, false));
        Assert.Null(_workspace.Hover(UriOf("z.dplmap"), 0, Shared.LastIndexOf("item", StringComparison.Ordinal), true));
    }

    [Fact]
    public void LocalHoverPreservesQuotedNamesInlineRecordsAndPrivateScopes()
    {
        const string local =
            ":- clr_module('One').\r\n/* 😀 */ :- clr_record('Row', 'Shop.Row', row, "
            + "[field('Slot', record('Shop.Slot', slot, [field('Qty', integer)])), field('Cost', float), field('Active', boolean)]).";
        Edit("one.dpli", local, 1);
        Edit("two.dpli", local.Replace("Shop.Row", "Other.Row", StringComparison.Ordinal), 1);
        var column = local.Split('\n')[1].IndexOf("'Row'", StringComparison.Ordinal);
        var hover = _workspace.Hover(UriOf("one.dpli"), 1, column + 1, false)!;
        var text = hover["contents"]!["value"]!.GetValue<string>();
        Assert.StartsWith("Local record 'Row' → Shop.Row\nrow/3 · one.dpli:2", text, StringComparison.Ordinal);
        Assert.Contains(
            "Slot  record → Shop.Slot\n    slot/1 · inline record\n      Qty  integer → long",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("Cost  float → double", text, StringComparison.Ordinal);
        Assert.Contains("Active  boolean → bool", text, StringComparison.Ordinal);
        Assert.Equal(column, hover["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 5, hover["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Contains(
            "Other.Row",
            _workspace.Hover(UriOf("two.dpli"), 1, column, false)!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void HoverFollowsUnsavedMappingsAndDropsInvalidOrAmbiguousLayouts()
    {
        var uri = UriOf("one.dpli");
        var column = Export.IndexOf("item", StringComparison.Ordinal);
        string? Read() => _workspace.Hover(uri, 2, column, false)?["contents"]!["value"]!.GetValue<string>();
        Edit("z.dplmap", "\n" + Shared.Replace("atom", "int32", StringComparison.Ordinal), 1);
        Assert.Contains("z.dplmap:2\n  Name  int32 → int", Read(), StringComparison.Ordinal);
        Edit("z.dplmap", Shared.Replace("atom", "record(box)", StringComparison.Ordinal), 2);
        Assert.Null(Read());
        Edit("z.dplmap", Shared + Shared, 3);
        Assert.Null(Read());
        Edit("z.dplmap", ":- clr_record(item,", 4);
        Assert.Null(Read());
        _workspace.Close(UriOf("z.dplmap"));
        Assert.Contains("Name  atom → string", Read(), StringComparison.Ordinal);
        Edit("one.dpli", Shared + "\n\n" + Export, 1);
        Assert.Null(Read());
        _workspace.Close(uri);
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Null(Read());
        _workspace.ReplaceProject(_project with { Contracts = [FilePath("two.dpli")] });
        Assert.Null(Read());
    }

    [Fact]
    public void HoverKeepsIdenticalLayoutsAtTheirOwnDeclarationSites()
    {
        const string declaration = ":- clr_record(pair, 'Shop.Pair', pair, [field(a, record(item)), field(b, record(copy))]).";
        Edit("a.dplmap", declaration + "\n" + Shared.Replace("clr_record(item", "clr_record(copy", StringComparison.Ordinal), 1);
        var hover = _workspace.Hover(UriOf("a.dplmap"), 0, declaration.IndexOf("pair", StringComparison.Ordinal), false)!;
        var text = hover["contents"]!["value"]!.GetValue<string>();
        Assert.Contains("record(item) → Shop.Item\n    item/1 · z.dplmap:1", text, StringComparison.Ordinal);
        Assert.Contains("record(copy) → Shop.Item\n    item/1 · a.dplmap:2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void HoverExpandsEachNamedLayoutOnceAndBoundsLargeRecords()
    {
        var uri = UriOf("a.dplmap");
        var column = Container.IndexOf("box", StringComparison.Ordinal);
        string Read() => _workspace.Hover(uri, 0, column, false)!["contents"]!["value"]!.GetValue<string>();
        const string prefix = ":- clr_record(box, 'Shop.Box', box, [";
        Edit("a.dplmap", prefix + "field(a, record(item)), field(b, record(item))]).", 1);
        var text = Read();
        Assert.Equal(2, text.Split("Name  atom", StringSplitOptions.None).Length);
        Assert.Contains("b  record(item) → Shop.Item", text, StringComparison.Ordinal);
        Edit("a.dplmap", prefix + string.Join(", ", Enumerable.Range(1, 100).Select(i => $"field(p{i}, int32)")) + "]).", 2);
        Assert.EndsWith("p48  int32 → int\n…", Read(), StringComparison.Ordinal);
        Edit("a.dplmap", prefix + $"field({new string('a', 5000)}, int32)]).", 3);
        Assert.True(Read().Length <= 4096);
        Assert.EndsWith("…", Read(), StringComparison.Ordinal);
    }

    private string FilePath(string name) => Path.Combine(_folder.FullName, name);

    private string UriOf(string name) => new Uri(FilePath(name)).AbsoluteUri;

    private void Write(string name, string text) => File.WriteAllText(FilePath(name), text);

    private void Edit(string name, string text, int version) =>
        _workspace.Update(new DocumentSnapshot(UriOf(name), text, version));

    private string[] Labels(string name, int line, int column) =>
        [.. _workspace.Completion(UriOf(name), line, column).Select(item => item!["label"]!.GetValue<string>())];

    public void Dispose() => _folder.Delete(recursive: true);
}
