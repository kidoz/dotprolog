using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ContractNavigationTests : IDisposable
{
    private const string Shared = "/* 😀 */ :- clr_record(item, 'Shop.Item', item, [field('Name', atom)]).";
    private const string Container = ":- clr_record(box, 'Shop.Box', box, [field('Items', array(list(record(item))))]).";
    private const string ItemsPreview =
        "Shop.Box.Items · array(list(record(item))) → IReadOnlyList<Shop.Item>[]\n\n"
        + "Shared record item → Shop.Item\nitem/1 · z.dplmap:1\n  Name  atom → string";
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
    [InlineData("run :- find(item(a|), _).", null)]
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
    public void ArgumentDefinitionsSelectTheInnermostPropertyAndKeepFunctorTargets()
    {
        const string first = "p :- write('😀'), find(item('two words'), box([[item(tea),";
        const string second = "  item(Units)]])).";
        var uri = UriOf("one.pl");
        Edit("one.pl", first + "\r\n" + second, 1);
        var column = first.IndexOf("'two words'", StringComparison.Ordinal);
        var link = Assert.Single(_workspace.Definition(uri, 0, column + 4, true))!;
        var name = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        var declaration = Assert.Single(_workspace.Definition(UriOf("z.dplmap"), 0, name, true))!;
        Assert.Equal(UriOf("z.dplmap"), link["targetUri"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(declaration["targetSelectionRange"], link["targetSelectionRange"]));
        Assert.True(JsonNode.DeepEquals(declaration["targetRange"], link["targetRange"]));
        var uses = _workspace.References(UriOf("z.dplmap"), 0, name, false);
        Assert.True(JsonNode.DeepEquals(uses[0]!["range"], link["originSelectionRange"]));
        Assert.Empty(_workspace.Definition(uri, 0, column + "'two words'".Length, true));

        var list = Assert.Single(_workspace.Definition(uri, 0, first.IndexOf('[', StringComparison.Ordinal), true))!;
        var items = Container.IndexOf("'Items'", StringComparison.Ordinal);
        var collection = Assert.Single(_workspace.References(UriOf("a.dplmap"), 0, items, false))!;
        Assert.True(JsonNode.DeepEquals(collection["range"], list["originSelectionRange"]));
        Assert.Equal(UriOf("a.dplmap"), list["targetUri"]!.GetValue<string>());
        Assert.Equal(items, list["targetSelectionRange"]!["start"]!["character"]!.GetValue<int>());
        var nested = Assert.Single(_workspace.Definition(uri, 1, second.IndexOf("Units", StringComparison.Ordinal) + 2, false))!;
        CheckRange(nested, "z.dplmap", Shared, "'Name'");
        var functor = Assert.Single(_workspace.Definition(uri, 1, second.IndexOf("item", StringComparison.Ordinal), false))!;
        CheckRange(functor, "z.dplmap", Shared, "item");
    }

    [Fact]
    public void ArgumentDefinitionsFollowUnsavedMappingsAndRejectUnboundTerms()
    {
        const string source = "p :- find(item(a), _), write(item(decoy)), find(item(b,c), _).";
        var uri = UriOf("two.pl");
        Edit("two.pl", source, 1);
        JsonArray At(string value) => _workspace.Definition(uri, 0, source.IndexOf(value, StringComparison.Ordinal), false);
        CheckRange(Assert.Single(At("a)"))!, "z.dplmap", Shared, "'Name'");
        Assert.Empty(At("decoy"));
        Assert.Empty(At("b,c"));
        Assert.Empty(At("_"));
        var edited = "% moved\r\n" + Shared.Replace("'Name'", "'Label'", StringComparison.Ordinal);
        Edit("z.dplmap", edited, 1);
        CheckRange(Assert.Single(At("a)"))!, "z.dplmap", edited, "'Label'");
        Edit("z.dplmap", edited + edited, 2);
        Assert.Empty(At("a)"));
        _workspace.Close(UriOf("z.dplmap"));
        CheckRange(Assert.Single(At("a)"))!, "z.dplmap", Shared, "'Name'");
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Empty(At("a)"));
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
    public void FieldLensesCountOnlyBoundArgumentsAndFollowOpenVersions()
    {
        var uri = UriOf("z.dplmap");
        Edit("z.dplmap", Shared, 7);
        void Check(string title, int version, int line)
        {
            var lens = Assert.Single(_workspace.CodeLenses(uri, ReferenceLenses.Fields))!;
            var command = lens["command"]!;
            Assert.Equal(title, command["title"]!.GetValue<string>());
            Assert.Equal("dotprolog.showFieldReferences", command["command"]!.GetValue<string>());
            var args = command["arguments"]!;
            Assert.Equal(uri, args[0]!.GetValue<string>());
            Assert.Equal(version, args[1]!.GetValue<int>());
            Assert.True(JsonNode.DeepEquals(lens["range"]!["start"], args[2]));
            var column = Shared.IndexOf("'Name'", StringComparison.Ordinal);
            Assert.Equal(line, args[2]!["line"]!.GetValue<int>());
            Assert.Equal(column, args[2]!["character"]!.GetValue<int>());
            Assert.Equal(column + 6, lens["range"]!["end"]!["character"]!.GetValue<int>());
        }

        Check("Name · 0 references", 7, 0);
        Edit("one.pl", "get([item(book)]).", 1);
        Check("Name · 1 reference", 7, 0);
        Assert.Empty(_workspace.CodeLenses(UriOf("one.pl")));
        Edit("two.pl", "p :- find(item(a), _), write(item(decoy)), find(item(b,c), _).", 1);
        Edit("z.dplmap", "% moved\r\n" + Shared, 8);
        Check("Name · 2 references", 8, 1);
        Edit("z.dplmap", Shared + "\n" + Shared, 9);
        Assert.Empty(_workspace.CodeLenses(uri));
        _workspace.Close(uri);
        Assert.Empty(_workspace.CodeLenses(uri));
    }

    [Fact]
    public void FieldHoverUsesTheQuotedTokenAndTracksSourcesWithoutAnOpenMapping()
    {
        var uri = UriOf("z.dplmap");
        var column = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        var hover = _workspace.Hover(uri, 0, column + 1, false)!;
        Assert.Equal("plaintext", hover["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal("Shop.Item.Name · atom → string\n0 references", hover["contents"]!["value"]!.GetValue<string>());
        Assert.Equal(column, hover["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 6, hover["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.Null(_workspace.Hover(uri, 0, column - 1, false));
        Assert.Null(_workspace.Hover(uri, 0, column + 6, false));

        Edit("one.pl", "get([item(book)]).", 1);
        var current = _workspace.Hover(uri, 0, column, true)!;
        Assert.Equal("markdown", current["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal(
            "```text\nShop.Item.Name · atom → string\n1 reference\n```",
            current["contents"]!["value"]!.GetValue<string>()
        );
        Edit("two.pl", "p :- find(item(a), box([[item(b)]])), write(item(decoy)).", 1);
        Assert.Equal(
            "Shop.Item.Name · atom → string\n3 references",
            _workspace.Hover(uri, 0, column, false)!["contents"]!["value"]!.GetValue<string>()
        );
        var items = _workspace.Hover(UriOf("a.dplmap"), 0, Container.IndexOf("Items", StringComparison.Ordinal), false)!;
        Assert.Equal(ItemsPreview + "\n1 reference", items["contents"]!["value"]!.GetValue<string>());
        _workspace.Close(UriOf("two.pl"));
        Assert.True(JsonNode.DeepEquals(current, _workspace.Hover(uri, 0, column, true)));
    }

    [Fact]
    public void ArgumentHoverMatchesThePropertyAndTracksUnsavedSourcesAndMappings()
    {
        const string head = "get([item('😀 tea')]).";
        const string call = "p :- find(item(Key), box([[item(a),\r\n  item(b)]])), write(item(decoy)).";
        Edit("one.pl", head, 1);
        var uri = UriOf("one.pl");
        var column = head.IndexOf("tea", StringComparison.Ordinal);
        JsonNode? Read() => _workspace.Hover(uri, 0, column, true);
        var initial = Read()!;
        Assert.Equal("markdown", initial["contents"]!["kind"]!.GetValue<string>());
        Assert.Equal(
            "```text\nShop.Item.Name · atom → string\n1 reference\n```",
            initial["contents"]!["value"]!.GetValue<string>()
        );
        var uses = _workspace.References(uri, 0, column, false);
        Assert.True(JsonNode.DeepEquals(Assert.Single(uses)!["range"], initial["range"]));
        Assert.Null(_workspace.Hover(uri, 0, column + "tea'".Length, false));

        Edit("two.pl", call, 1);
        var property = _workspace.Hover(UriOf("z.dplmap"), 0, Shared.IndexOf("Name", StringComparison.Ordinal), true)!;
        Assert.True(JsonNode.DeepEquals(property["contents"], Read()!["contents"]));
        Assert.Contains("4 references", property["contents"]!["value"]!.GetValue<string>(), StringComparison.Ordinal);
        var key = _workspace.Hover(UriOf("two.pl"), 0, call.IndexOf("Key", StringComparison.Ordinal), true)!;
        Assert.True(JsonNode.DeepEquals(property["contents"], key["contents"]));
        Assert.Null(_workspace.Hover(UriOf("two.pl"), 1, call.Split('\n')[1].IndexOf("decoy", StringComparison.Ordinal), false));
        var list = _workspace.Hover(UriOf("two.pl"), 0, call.IndexOf("[[", StringComparison.Ordinal), false)!;
        Assert.Equal(ItemsPreview + "\n1 reference", list["contents"]!["value"]!.GetValue<string>());
        Assert.Equal(1, list["range"]!["end"]!["line"]!.GetValue<int>());

        _workspace.Close(UriOf("two.pl"));
        Assert.True(JsonNode.DeepEquals(initial, Read()));
        Edit("z.dplmap", Shared.Replace("'Name', atom", "'Id', int32", StringComparison.Ordinal), 1);
        Assert.Contains(
            "Shop.Item.Id · int32 → int\n1 reference",
            Read()!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        _workspace.EditConfigurationCurrent = false;
        Assert.Null(Read());
        _workspace.EditConfigurationCurrent = true;
        Edit("z.dplmap", Shared + Shared, 2);
        Assert.Null(Read());
        _workspace.Close(UriOf("z.dplmap"));
        Assert.True(JsonNode.DeepEquals(initial, Read()));
    }

    [Fact]
    public void FieldHoverRequiresCurrentValidDeclarationsAndFollowsTypeChanges()
    {
        var uri = UriOf("z.dplmap");
        var column = Shared.IndexOf("Name", StringComparison.Ordinal);
        Edit("z.dplmap", "\r\n" + Shared.Replace("atom", "int32", StringComparison.Ordinal), 1);
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        Assert.Equal(
            "Shop.Item.Name · int32 → int\n0 references",
            _workspace.Hover(uri, 1, column, false)!["contents"]!["value"]!.GetValue<string>()
        );
        Edit("z.dplmap", Shared + Shared, 2);
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        _workspace.Close(uri);
        Assert.NotNull(_workspace.Hover(uri, 0, column, false));
        _workspace.EditConfigurationCurrent = false;
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        _workspace.EditConfigurationCurrent = true;
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Null(_workspace.Hover(uri, 0, column, false));
    }

    [Fact]
    public void FieldLensesSeparateRepeatedInlinePropertiesOnOneLine()
    {
        const string shape = "record('Shop.Item', item, [field('Name', atom)])";
        const string export = ":- clr_export(get/2, det, [in(a, " + shape + "), out(b, " + shape + ")]).";
        Edit("one.dpli", ":- clr_module('One').\r\n" + export, 1);
        Edit("one.pl", "get(item(a), X).", 1);
        var uri = UriOf("one.dpli");
        var all = _workspace.CodeLenses(uri);
        Assert.Equal(3, all.Count);
        Assert.Equal("get/2 · 0 Prolog calls", all[0]!["command"]!["title"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(all[0], Assert.Single(_workspace.CodeLenses(uri, ReferenceLenses.Predicates))));
        var lenses = _workspace.CodeLenses(uri, ReferenceLenses.Fields);
        Assert.Equal(2, lenses.Count);
        Assert.True(JsonNode.DeepEquals(all[1], lenses[0]));
        Assert.True(JsonNode.DeepEquals(all[2], lenses[1]));
        Assert.Equal("Name · 1 reference", lenses[0]!["command"]!["title"]!.GetValue<string>());
        Assert.Equal("Name · 0 references", lenses[1]!["command"]!["title"]!.GetValue<string>());
        for (var index = 0; index < lenses.Count; index++)
        {
            var column = lenses[index]!["range"]!["start"]!["character"]!.GetValue<int>();
            var hover = _workspace.Hover(UriOf("one.dpli"), 1, column, false)!;
            Assert.True(JsonNode.DeepEquals(lenses[index]!["range"], hover["range"]));
            Assert.Equal(
                "Shop.Item.Name · atom → string\n" + (index == 0 ? "1 reference" : "0 references"),
                hover["contents"]!["value"]!.GetValue<string>()
            );
        }
        Assert.Equal(
            export.LastIndexOf("'Name'", StringComparison.Ordinal),
            lenses[1]!["range"]!["start"]!["character"]!.GetValue<int>()
        );
    }

    [Fact]
    public void ConstructorLensesSelectBoundFunctorsInPhysicalOrderAndFollowLiveEdits()
    {
        var uri = UriOf("z.dplmap");
        const string mapping = "/* 😀 */ :- clr_record(item, 'Shop.Item', 'item', [field('Name', atom)]).";
        Edit("z.dplmap", mapping, 7);
        var column = mapping.IndexOf("'item'", StringComparison.Ordinal);
        JsonArray Uses(bool declaration = false) => _workspace.References(uri, 0, column + 1, declaration);
        void Check(string title)
        {
            var lens = Assert.Single(_workspace.CodeLenses(uri, ReferenceLenses.Constructors))!;
            var command = lens["command"]!;
            Assert.Equal(title, command["title"]!.GetValue<string>());
            Assert.Equal("dotprolog.showConstructorReferences", command["command"]!.GetValue<string>());
            Assert.Equal(uri, command["arguments"]![0]!.GetValue<string>());
            Assert.Equal(7, command["arguments"]![1]!.GetValue<int>());
            Assert.True(JsonNode.DeepEquals(lens["range"]!["start"], command["arguments"]![2]));
            Assert.Equal(column, lens["range"]!["start"]!["character"]!.GetValue<int>());
            Assert.Equal(column + 6, lens["range"]!["end"]!["character"]!.GetValue<int>());
        }

        Check("'item'/1 · 0 constructor uses");
        Assert.Empty(Uses());
        CheckRange(Assert.Single(Uses(true))!, "z.dplmap", mapping, "'item'");
        const string first = "get([item(book)]).";
        const string second =
            "p :- write('😀'), find('item'(X), box([[item(a),\r\nitem(b)]])), write(item(decoy)), find(item(a,b), _).";
        Edit("one.pl", first, 1);
        Check("'item'/1 · 1 constructor use");
        Edit("two.pl", second, 1);
        Check("'item'/1 · 4 constructor uses");
        var sites = Uses();
        Assert.Equal(4, sites.Count);
        CheckRange(sites[0]!, "one.pl", first, "item");
        CheckRange(sites[1]!, "two.pl", second, "'item'");
        CheckRange(sites[2]!, "two.pl", second, "item", second.IndexOf("item(a)", StringComparison.Ordinal));
        CheckRange(sites[3]!, "two.pl", second, "item", second.IndexOf("item(b)", StringComparison.Ordinal));
        CheckRange(Uses(true)[4]!, "z.dplmap", mapping, "'item'");
        Assert.Empty(_workspace.References(uri, 0, column + 6, true));
        var box = _workspace.References(UriOf("a.dplmap"), 0, Container.LastIndexOf("box", StringComparison.Ordinal), true);
        Assert.Equal(2, box.Count);
        CheckRange(box[0]!, "a.dplmap", Container, "box", Container.LastIndexOf("box", StringComparison.Ordinal));
        CheckRange(box[1]!, "two.pl", second, "box");
        _workspace.Close(UriOf("two.pl"));
        Check("'item'/1 · 1 constructor use");
        Edit("z.dplmap", mapping + mapping, 8);
        Assert.Empty(_workspace.CodeLenses(uri, ReferenceLenses.Constructors));
        Assert.Empty(Uses(true));
    }

    [Fact]
    public void ConstructorReferencesFromSourceMatchTheDeclaredFunctorAndExcludeSameNamedPredicates()
    {
        const string mapping = "/* 😀 */ :- clr_record(item, 'Shop.Item', 'item', [field('Name', atom)]).";
        const string head = "get([item(book)]).";
        const string call = "p :- write('😀'), find('item'(X), box([[item(a),\r\nitem(b)]])), write(item(decoy)), item(X).";
        var uri = UriOf("two.pl");
        Edit("z.dplmap", mapping, 1);
        Edit("one.pl", head, 1);
        Edit("two.pl", call + "\nitem(a).", 1);
        var quoted = call.IndexOf("'item'", StringComparison.Ordinal);
        var functor = mapping.IndexOf("'item'", StringComparison.Ordinal);
        JsonArray FromSource(bool declaration) => _workspace.References(uri, 0, quoted + 1, declaration);
        foreach (var include in new[] { false, true })
        {
            var expected = _workspace.References(UriOf("z.dplmap"), 0, functor, include);
            Assert.Equal(include ? 5 : 4, expected.Count);
            Assert.True(JsonNode.DeepEquals(expected, FromSource(include)));
            Assert.True(JsonNode.DeepEquals(expected, _workspace.References(uri, 1, 0, include)));
            Assert.True(
                JsonNode.DeepEquals(
                    expected,
                    _workspace.References(UriOf("one.pl"), 0, head.IndexOf("item", StringComparison.Ordinal), include)
                )
            );
        }
        CheckRange(FromSource(true)[4]!, "z.dplmap", mapping, "'item'");
        var outer = _workspace.References(uri, 0, call.IndexOf("box", StringComparison.Ordinal), true);
        Assert.Equal(2, outer.Count);
        CheckRange(outer[0]!, "a.dplmap", Container, "box", Container.LastIndexOf("box", StringComparison.Ordinal));
        CheckRange(outer[1]!, "two.pl", call, "box");
        Assert.Empty(_workspace.References(uri, 0, quoted + 6, true));
        Assert.Empty(_workspace.References(uri, 1, "item(b)]])), write(".Length, true));
        var predicate = _workspace.References(uri, 2, 0, false);
        CheckRange(Assert.Single(predicate)!, "two.pl", call, "item", call.LastIndexOf("item", StringComparison.Ordinal));
        _workspace.Close(UriOf("one.pl"));
        Assert.Equal(3, FromSource(false).Count);
        Edit("z.dplmap", mapping + mapping, 2);
        Assert.Empty(FromSource(true));
    }

    [Fact]
    public void ArgumentReferencesFollowFieldPositionsEvenWhenValuesRepeat()
    {
        const string mapping = ":- clr_record(item, 'Shop.Item', item, [field('Key', atom), field('Other', atom)]).";
        const string head = "get([item(book, book)]).";
        const string call = "p :- find(item(X, X), _), write(item(decoy, X)).";
        Edit("z.dplmap", mapping, 1);
        Edit("one.pl", head, 1);
        Edit("two.pl", call, 1);
        var uri = UriOf("two.pl");
        var first = call.IndexOf('X');
        var second = call.IndexOf('X', first + 1);
        var keys = _workspace.References(uri, 0, first, false);
        Assert.Equal(2, keys.Count);
        CheckRange(keys[0]!, "one.pl", head, "book");
        CheckRange(keys[1]!, "two.pl", call, "X");
        var others = _workspace.References(uri, 0, second, true);
        Assert.Equal(3, others.Count);
        CheckRange(others[0]!, "one.pl", head, "book", head.LastIndexOf("book", StringComparison.Ordinal));
        CheckRange(others[1]!, "two.pl", call, "X", second);
        CheckRange(others[2]!, "z.dplmap", mapping, "'Other'");
        Assert.Empty(_workspace.References(uri, 0, first + 1, true));
        Assert.Empty(_workspace.References(uri, 0, call.LastIndexOf('X'), true));
        Assert.Empty(_workspace.References(uri, 0, call.IndexOf('_'), true));
        _workspace.Close(UriOf("one.pl"));
        Assert.Single(_workspace.References(uri, 0, first, false));
        _workspace.Close(UriOf("z.dplmap"));
        Assert.Empty(_workspace.References(uri, 0, first, true));
    }

    [Fact]
    public void FieldReferencesSelectWholeArgumentsAcrossHeadsCallsAndCollections()
    {
        const string first = "get([item('😀 tea')]).";
        const string second = "p :- get([item(Key)]), find(item(coffee), box([[item(a),\r\n  item(b)]])).";
        Edit("two.pl", second, 1);
        Edit("one.pl", first, 1);
        var column = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        var uri = UriOf("z.dplmap");
        var uses = _workspace.References(uri, 0, column + 1, false);
        Assert.Equal(5, uses.Count);
        CheckRange(uses[0]!, "one.pl", first, "'😀 tea'");
        CheckRange(uses[1]!, "two.pl", second, "Key");
        CheckRange(uses[2]!, "two.pl", second, "coffee");
        CheckRange(uses[3]!, "two.pl", second, "a");
        CheckRange(uses[4]!, "two.pl", second, "b", second.LastIndexOf('b'));
        var all = _workspace.References(uri, 0, column, true);
        Assert.Equal(6, all.Count);
        CheckRange(all[5]!, "z.dplmap", Shared, "'Name'");
        Assert.Empty(_workspace.References(uri, 0, column + "'Name'".Length, true));
        var tea = first.IndexOf("tea", StringComparison.Ordinal);
        Assert.True(JsonNode.DeepEquals(all, _workspace.References(UriOf("one.pl"), 0, tea, true)));
        Assert.True(JsonNode.DeepEquals(uses, _workspace.References(UriOf("two.pl"), 1, "  item(".Length, false)));

        var items = _workspace.References(UriOf("a.dplmap"), 0, Container.IndexOf("Items", StringComparison.Ordinal), true);
        Assert.Equal(2, items.Count);
        CheckRange(items[0]!, "a.dplmap", Container, "'Items'");
        CheckRange(items[1]!, "two.pl", second, "[[item(a),\r\n  item(b)]]");
        var list = second.IndexOf("[[", StringComparison.Ordinal);
        Assert.True(JsonNode.DeepEquals(items, _workspace.References(UriOf("two.pl"), 0, list, true)));
        var constructors = _workspace.References(UriOf("two.pl"), 1, 2, false);
        CheckRange(constructors[0]!, "one.pl", first, "item");
    }

    private void CheckRange(JsonNode location, string file, string text, string expected, int start = -1)
    {
        if (start < 0)
            start = text.IndexOf(expected, StringComparison.Ordinal);
        Assert.True(start >= 0);
        Assert.Equal(UriOf(file), location["uri"]!.GetValue<string>());
        CheckPosition("start", start);
        CheckPosition("end", start + expected.Length);

        void CheckPosition(string side, int offset)
        {
            var lines = text[..offset].Split('\n');
            Assert.Equal(lines.Length - 1, location["range"]![side]!["line"]!.GetValue<int>());
            Assert.Equal(lines[^1].Length, location["range"]![side]!["character"]!.GetValue<int>());
        }
    }

    [Fact]
    public void FieldReferencesFollowLivePositionsAndDropStaleOrUnboundUses()
    {
        var column = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        var mapping = UriOf("z.dplmap");
        JsonArray Uses(int line = 0) => _workspace.References(mapping, line, column, false);
        Assert.Empty(Uses());
        Assert.Single(_workspace.References(mapping, 0, column, true));
        const string source = "p :- find(item(a), _), write(item(decoy)), find(item(b,c), _).";
        Write("two.pl", source);
        _workspace.DiskChanged([UriOf("two.pl")]);
        CheckRange(Assert.Single(Uses())!, "two.pl", source, "a");
        const string edited = "p :- find(item('two words'), _).";
        Edit("two.pl", edited, 1);
        CheckRange(Assert.Single(Uses())!, "two.pl", edited, "'two words'");
        Edit("z.dplmap", "% moved\n" + Shared, 1);
        Assert.Empty(Uses());
        Assert.Single(Uses(1));
        Edit("z.dplmap", Shared + "\n" + Shared, 2);
        Assert.Empty(Uses());
        _workspace.Close(mapping);
        _workspace.Close(UriOf("two.pl"));
        CheckRange(Assert.Single(Uses())!, "two.pl", source, "a");
        _workspace.ReplaceProject(_project with { Contracts = [FilePath("one.dpli")] });
        Assert.Empty(Uses());
    }

    [Fact]
    public void HintLinksFollowNestedRecordsAcrossFilesWithUtf16Ranges()
    {
        Edit("one.pl", "p :- find(item(a), box([[item(b)]])).", 1);
        var uri = UriOf("one.pl");
        var hints = _workspace.InlayHints(uri, 0, 0, 1, 0, interactive: true);
        Assert.Equal(3, hints.Count);
        var first = Assert.Single(hints[0]!["label"]!.AsArray())!;
        Assert.Equal("Name:", first["value"]!.GetValue<string>());
        Assert.Equal("Shop.Item.Name · atom → string\n2 references", first["tooltip"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(hints[0]!["label"], hints[2]!["label"]));
        var location = first["location"]!;
        Assert.Equal(UriOf("z.dplmap"), location["uri"]!.GetValue<string>());
        var column = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        Assert.Equal(column, location["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 6, location["range"]!["end"]!["character"]!.GetValue<int>());
        var definition = Assert.Single(_workspace.Definition(UriOf("z.dplmap"), 0, column, true))!;
        Assert.True(JsonNode.DeepEquals(location["range"], definition["targetSelectionRange"]));
        Assert.Equal(
            Shared.IndexOf("field(", StringComparison.Ordinal),
            definition["targetRange"]!["start"]!["character"]!.GetValue<int>()
        );
        var items = hints[1]!["label"]![0]!;
        Assert.Equal(ItemsPreview + "\n1 reference", items["tooltip"]!.GetValue<string>());
        Assert.Equal(UriOf("a.dplmap"), items["location"]!["uri"]!.GetValue<string>());
        Assert.Null(items["command"]);
        var plain = _workspace.InlayHints(uri, 0, 0, 1, 0);
        Assert.Equal("Items:", plain[1]!["label"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(items["tooltip"], plain[1]!["tooltip"]));
    }

    [Fact]
    public void NestedFieldPreviewsRefreshForLayoutEditsEvenWhenTheArgumentIsAVariable()
    {
        const string source = "p :- find(_, box(Items)).";
        Edit("one.pl", source, 1);
        var uri = UriOf("one.pl");
        var column = source.IndexOf("Items", StringComparison.Ordinal);
        string Tooltip() => Assert.Single(_workspace.InlayHints(uri, 0, 0, 1, 0))!["tooltip"]!.GetValue<string>();
        string? Argument() => _workspace.Hover(uri, 0, column, false)?["contents"]!["value"]!.GetValue<string>();

        var initial = _workspace.Fork();
        Assert.Equal(ItemsPreview + "\n1 reference", Tooltip());
        Assert.Equal(Tooltip(), Argument());
        Edit("z.dplmap", "\n" + Shared.Replace("atom", "integer", StringComparison.Ordinal), 1);
        var changed = ItemsPreview
            .Replace("z.dplmap:1", "z.dplmap:2", StringComparison.Ordinal)
            .Replace("atom → string", "integer → long", StringComparison.Ordinal);
        Assert.True(_workspace.NeedsInlayHintRefresh(initial));
        Assert.Equal(changed + "\n1 reference", Tooltip());
        Assert.Equal(Tooltip(), Argument());
        _workspace.EditConfigurationCurrent = false;
        Assert.Null(Argument());
        Assert.Equal(changed, Tooltip());
        _workspace.EditConfigurationCurrent = true;
        _workspace.Close(UriOf("z.dplmap"));
        Assert.False(_workspace.NeedsInlayHintRefresh(initial));
        Assert.Equal(ItemsPreview + "\n1 reference", Tooltip());
    }

    [Fact]
    public void NestedFieldPreviewsKeepThePropertyCountAfterTruncation()
    {
        const string source = "p :- find(_, box([])), find(_, box([])).";
        Edit("one.pl", source, 1);
        var field = new string('a', 5000);
        Edit("z.dplmap", Shared.Replace("Name", field, StringComparison.Ordinal), 1);
        var uri = UriOf("one.pl");
        var hover = _workspace.Hover(uri, 0, source.IndexOf('[', StringComparison.Ordinal), false)!;
        var text = hover["contents"]!["value"]!.GetValue<string>();
        Assert.True(text.Length <= 4096);
        Assert.EndsWith("\n…\n2 references", text, StringComparison.Ordinal);
        var hints = _workspace.InlayHints(uri, 0, 0, 1, 0, interactive: true);
        Assert.Equal(2, hints.Count);
        Assert.All(hints, hint => Assert.Equal(text, hint!["label"]![0]!["tooltip"]!.GetValue<string>()));
    }

    [Fact]
    public void HintTooltipsRefreshOnlyWhenAnotherSourceChangesTheDisplayedCount()
    {
        const string head = "get([item(book)]).";
        const string description = "Shop.Item.Name · atom → string";
        var uri = UriOf("one.pl");
        Edit("one.pl", head, 1);
        string Tooltip(bool interactive = false)
        {
            var hint = Assert.Single(_workspace.InlayHints(uri, 0, 0, 1, 0, interactive))!;
            return (interactive ? hint["label"]![0]! : hint)["tooltip"]!.GetValue<string>();
        }
        void Check(string count)
        {
            var hover = _workspace.Hover(uri, 0, head.IndexOf("book", StringComparison.Ordinal), false)!;
            Assert.Equal(description + "\n" + count, Tooltip());
            Assert.Equal(hover["contents"]!["value"]!.GetValue<string>(), Tooltip(true));
        }

        Check("1 reference");
        var initial = _workspace.Fork();
        Edit("two.pl", "p :- find(item(a), box([[item(b)]])).", 1);
        Assert.True(_workspace.NeedsInlayHintRefresh(initial));
        Check("3 references");
        var added = _workspace.Fork();
        Edit("two.pl", "p :- find(item(tea), box([[item(coffee)]])).", 2);
        Assert.False(_workspace.NeedsInlayHintRefresh(added));
        Check("3 references");
        _workspace.Close(UriOf("two.pl"));
        Assert.True(_workspace.NeedsInlayHintRefresh(added));
        Assert.False(_workspace.NeedsInlayHintRefresh(initial));
        Check("1 reference");

        _workspace.EditConfigurationCurrent = false;
        Assert.True(_workspace.NeedsInlayHintRefresh(initial));
        Assert.Equal(description, Tooltip());
        Assert.Equal(description, Tooltip(true));
        var stale = _workspace.Fork();
        _workspace.EditConfigurationCurrent = true;
        Assert.True(_workspace.NeedsInlayHintRefresh(stale));
        Check("1 reference");
        Edit("two.dpli", ":- clr_module('Two').\ninvalid.", 1);
        Assert.True(_workspace.NeedsInlayHintRefresh(initial));
        Assert.Equal(description, Tooltip(true));
    }

    [Fact]
    public void HintTargetsDistinguishRepeatedInlineLayoutsInAnExport()
    {
        const string shape = "record('Shop.Item', item, [field('Name', atom)])";
        const string export = ":- clr_export(get/2, det, [in(a, " + shape + "), out(b, " + shape + ")]).";
        Edit("one.dpli", ":- clr_module('One').\r\n" + export, 1);
        const string source = "get(item(a), item(b)).";
        Edit("one.pl", source, 1);
        var hints = _workspace.InlayHints(UriOf("one.pl"), 0, 0, 1, 0, interactive: true);
        Assert.Equal(2, hints.Count);
        var columns = new[]
        {
            export.IndexOf("'Name'", StringComparison.Ordinal),
            export.LastIndexOf("'Name'", StringComparison.Ordinal),
        };
        for (var index = 0; index < hints.Count; index++)
        {
            var link = hints[index]!["label"]![0]!["location"]!;
            Assert.Equal(
                "Shop.Item.Name · atom → string\n1 reference",
                hints[index]!["label"]![0]!["tooltip"]!.GetValue<string>()
            );
            Assert.Equal(UriOf("one.dpli"), link["uri"]!.GetValue<string>());
            Assert.Equal(1, link["range"]!["start"]!["line"]!.GetValue<int>());
            Assert.Equal(columns[index], link["range"]!["start"]!["character"]!.GetValue<int>());
            var value = index == 0 ? "a" : "b";
            var target = Assert.Single(
                _workspace.Definition(UriOf("one.pl"), 0, source.IndexOf(value, StringComparison.Ordinal), false)
            );
            Assert.True(JsonNode.DeepEquals(link, target));
            var uses = _workspace.References(UriOf("one.dpli"), 1, columns[index], false);
            CheckRange(Assert.Single(uses)!, "one.pl", source, value);
            var fromSource = _workspace.References(UriOf("one.pl"), 0, source.IndexOf(value, StringComparison.Ordinal), true);
            Assert.Equal(2, fromSource.Count);
            Assert.True(JsonNode.DeepEquals(link, fromSource[0]));
            Assert.True(JsonNode.DeepEquals(uses[0], fromSource[1]));
        }
    }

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
            "```text\nLocal record stock → Shop.Item\nitem/1 · two.dpli:2\n  Name  atom → string\n1 reference\n1 constructor use\n```",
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
        var localFunctor = api.Split('\n')[1].IndexOf("item", StringComparison.Ordinal);
        var sharedFunctor = Shared.LastIndexOf("item", StringComparison.Ordinal);
        var localHover = _workspace.Hover(UriOf("two.dpli"), 1, localFunctor, true)!;
        Assert.True(JsonNode.DeepEquals(hover["contents"], localHover["contents"]));
        JsonArray LocalUses() => _workspace.References(UriOf("two.dpli"), 1, localFunctor, false);
        JsonArray SharedUses() => _workspace.References(UriOf("z.dplmap"), 0, sharedFunctor, false);
        CheckRange(Assert.Single(LocalUses())!, "one.pl", source, "'item'");
        CheckRange(Assert.Single(SharedUses())!, "one.pl", source, "item", second);
        Assert.True(JsonNode.DeepEquals(LocalUses(), _workspace.References(UriOf("one.pl"), 0, first, false)));
        Assert.True(JsonNode.DeepEquals(SharedUses(), _workspace.References(UriOf("one.pl"), 0, second, false)));
        var localSites = _workspace.References(UriOf("one.pl"), 0, first, true);
        Assert.Equal(2, localSites.Count);
        CheckRange(localSites[1]!, "two.dpli", api, "item");
        var lens = Assert.Single(_workspace.CodeLenses(UriOf("two.dpli"), ReferenceLenses.Constructors))!;
        Assert.Equal("item/1 · 1 constructor use", lens["command"]!["title"]!.GetValue<string>());
        var parts = _workspace.InlayHints(UriOf("one.pl"), 0, 0, 1, 0, interactive: true);
        Assert.Equal(UriOf("two.dpli"), parts[0]!["label"]![0]!["location"]!["uri"]!.GetValue<string>());
        Assert.Equal(UriOf("z.dplmap"), parts[1]!["label"]![0]!["location"]!["uri"]!.GetValue<string>());
        var localField = api.Split('\n')[1].IndexOf("'Name'", StringComparison.Ordinal);
        var sharedField = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        CheckRange(Assert.Single(_workspace.References(UriOf("two.dpli"), 1, localField, false))!, "one.pl", source, "a");
        CheckRange(Assert.Single(_workspace.References(UriOf("z.dplmap"), 0, sharedField, false))!, "one.pl", source, "b");
        JsonArray FromLocalArgument() =>
            _workspace.References(UriOf("one.pl"), 0, source.IndexOf("a)", StringComparison.Ordinal), false);
        CheckRange(Assert.Single(FromLocalArgument())!, "one.pl", source, "a");
        var shared = Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, second, false))!;
        Assert.Equal(UriOf("z.dplmap"), shared["uri"]!.GetValue<string>());
        Assert.EndsWith(
            "\n4 references\n1 constructor use",
            _workspace.Hover(UriOf("one.pl"), 0, second, false)!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Edit("two.dpli", api.Replace("record(stock)", "record(item)", StringComparison.Ordinal), 2);
        var rebound = Assert.Single(_workspace.Definition(UriOf("one.pl"), 0, first, false))!;
        Assert.Empty(LocalUses());
        Assert.Equal(2, SharedUses().Count);
        Assert.True(JsonNode.DeepEquals(SharedUses(), _workspace.References(UriOf("one.pl"), 0, first, false)));
        Assert.EndsWith(
            "\n0 references\n0 constructor uses",
            _workspace.Hover(UriOf("two.dpli"), 1, localFunctor, false)!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.Empty(_workspace.References(UriOf("two.dpli"), 1, localField, false));
        Assert.Equal(2, _workspace.References(UriOf("z.dplmap"), 0, sharedField, false).Count);
        Assert.True(JsonNode.DeepEquals(_workspace.References(UriOf("z.dplmap"), 0, sharedField, false), FromLocalArgument()));
        Assert.Equal(UriOf("z.dplmap"), rebound["uri"]!.GetValue<string>());
        Assert.EndsWith(
            "\n5 references\n2 constructor uses",
            _workspace.Hover(UriOf("one.pl"), 0, first, false)!["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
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
        var units = source.IndexOf('3');
        Assert.Equal(
            "Shop.Pair.Units · int32 → int\n1 reference",
            _workspace.Hover(uri, 0, units, false)!["contents"]!["value"]!.GetValue<string>()
        );
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        Assert.Null(_workspace.Hover(uri, 0, units, false));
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
        Assert.EndsWith("\n1 reference\n1 constructor use", original, StringComparison.Ordinal);
        Assert.Equal(
            "Shared record item → Shop.Item\nitem/1 · z.dplmap:1\n  Name  atom → string\n4 references\n1 constructor use",
            Read("item")
        );
        Edit("z.dplmap", Shared.Replace("atom", "integer", StringComparison.Ordinal), 1);
        Assert.Contains("Name  integer → long", Read("box"), StringComparison.Ordinal);
        Assert.Contains("Name  integer → long", Read("item"), StringComparison.Ordinal);
        Assert.Equal("Shop.Item.Name · integer → long\n1 reference", Read("tea"));
        Edit("z.dplmap", Shared + "\n" + Shared, 2);
        Assert.Null(Read("box"));
        Assert.Null(Read("item"));
        Assert.Null(Read("tea"));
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
        var uses = _workspace.References(UriOf("z.dplmap"), 0, Shared.LastIndexOf("item", StringComparison.Ordinal), false);
        CheckRange(Assert.Single(uses)!, "two.pl", source, "item", source.LastIndexOf("item", StringComparison.Ordinal));
        Assert.Empty(_workspace.References(UriOf("two.pl"), 0, source.IndexOf("item", StringComparison.Ordinal), true));
        Assert.True(
            JsonNode.DeepEquals(
                uses,
                _workspace.References(UriOf("two.pl"), 0, source.LastIndexOf("item", StringComparison.Ordinal), false)
            )
        );
        Assert.Empty(_workspace.CodeLenses(UriOf("two.dpli"), ReferenceLenses.Constructors));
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
        var field = Shared.IndexOf("'Name'", StringComparison.Ordinal);
        Assert.Single(_workspace.References(UriOf("z.dplmap"), 0, field, false));
        var functor = Shared.LastIndexOf("item", StringComparison.Ordinal);
        CheckRange(Assert.Single(_workspace.References(UriOf("z.dplmap"), 0, functor, false))!, "probe.pl", call, "item");
        Assert.Single(_workspace.References(UriOf("probe.pl"), 0, column, false));
        var argument = call.IndexOf("a)", StringComparison.Ordinal);
        CheckRange(Assert.Single(_workspace.Definition(UriOf("probe.pl"), 0, argument, false))!, "z.dplmap", Shared, "'Name'");
        CheckRange(Assert.Single(_workspace.References(UriOf("probe.pl"), 0, argument, false))!, "probe.pl", call, "a");
        Edit("two.pl", ":- module(two, []). find(_, _). " + include, 2);
        Assert.Empty(_workspace.Definition(UriOf("probe.pl"), 0, column, true));
        Assert.Null(_workspace.Hover(UriOf("probe.pl"), 0, column, true));
        Assert.Empty(_workspace.InlayHints(UriOf("probe.pl"), 0, 0, 1, 0));
        Assert.Empty(_workspace.References(UriOf("z.dplmap"), 0, field, false));
        Assert.Empty(_workspace.References(UriOf("z.dplmap"), 0, functor, false));
        Assert.Empty(_workspace.References(UriOf("probe.pl"), 0, column, true));
        Assert.Empty(_workspace.Definition(UriOf("probe.pl"), 0, argument, true));
        Assert.Empty(_workspace.References(UriOf("probe.pl"), 0, argument, true));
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
    public void RecordLensesFollowSharedReferencesWithoutCountingConstructorsOrDeclarations()
    {
        var uri = UriOf("z.dplmap");
        var column = Shared.IndexOf("item", StringComparison.Ordinal);
        Edit("z.dplmap", Shared, 7);
        void Check(int count)
        {
            var lens = Assert.Single(_workspace.CodeLenses(uri, ReferenceLenses.Records))!;
            var command = lens["command"]!;
            Assert.Equal($"record(item) · {count} references", command["title"]!.GetValue<string>());
            Assert.Equal("dotprolog.showRecordReferences", command["command"]!.GetValue<string>());
            var args = command["arguments"]!;
            Assert.Equal(uri, args[0]!.GetValue<string>());
            Assert.Equal(7, args[1]!.GetValue<int>());
            Assert.True(JsonNode.DeepEquals(lens["range"]!["start"], args[2]));
            Assert.Equal(0, args[2]!["line"]!.GetValue<int>());
            Assert.Equal(column, args[2]!["character"]!.GetValue<int>());
            Assert.Equal(column + 4, lens["range"]!["end"]!["character"]!.GetValue<int>());
            Assert.Equal(count, _workspace.References(uri, 0, column, false).Count);
            Assert.Equal(count + 1, _workspace.References(uri, 0, column, true).Count);
        }

        Check(4);
        Edit("one.pl", "get([item(book),item(tea)]).", 1);
        Check(4);
        var all = _workspace.CodeLenses(uri);
        Assert.Equal(
            ["record(item) · 4 references", "item/1 · 2 constructor uses", "Name · 2 references"],
            all.Select(lens => lens!["command"]!["title"]!.GetValue<string>())
        );
        Edit("two.dpli", ":- clr_module('Two').\n" + Import.Replace("record(item)", "integer", StringComparison.Ordinal), 1);
        Check(3);
        _workspace.Close(UriOf("two.dpli"));
        Check(4);
        _workspace.EditConfigurationCurrent = false;
        Assert.Empty(_workspace.CodeLenses(uri));
        _workspace.EditConfigurationCurrent = true;
        Edit("a.dplmap", Shared, 1);
        Assert.Empty(_workspace.CodeLenses(uri));
        _workspace.Close(UriOf("a.dplmap"));
        Check(4);
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Empty(_workspace.CodeLenses(uri));
    }

    [Fact]
    public void RecordLensesKeepQuotedLocalMappingsPrivateAndCountNestedInlineUses()
    {
        const string local = "/* 😀 */ :- clr_record('Row', 'Shop.Row', row, [field('Qty', integer)]).";
        const string use = ":- clr_export(get/1, det, [out(v, record('Shop.Box', box, [field('X', list(record('Row')))]))]).";
        Edit("one.dpli", ":- clr_module('One').\r\n" + use + "\r\n" + local, 1);
        Edit("two.dpli", ":- clr_module('Two').\n" + local + "\n" + Import, 1);
        var first = Assert.Single(_workspace.CodeLenses(UriOf("one.dpli"), ReferenceLenses.Records))!;
        var second = Assert.Single(_workspace.CodeLenses(UriOf("two.dpli"), ReferenceLenses.Records))!;
        Assert.Equal("record('Row') · 1 reference", first["command"]!["title"]!.GetValue<string>());
        Assert.Equal("record('Row') · 0 references", second["command"]!["title"]!.GetValue<string>());
        var column = local.IndexOf("'Row'", StringComparison.Ordinal);
        var localHover = _workspace.Hover(UriOf("one.dpli"), 2, column, false)!;
        var unusedHover = _workspace.Hover(UriOf("two.dpli"), 1, column, false)!;
        Assert.EndsWith(
            "\n1 reference\n0 constructor uses",
            localHover["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "\n0 references\n0 constructor uses",
            unusedHover["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.True(JsonNode.DeepEquals(first["range"], localHover["range"]));
        Assert.True(JsonNode.DeepEquals(second["range"], unusedHover["range"]));
        Assert.Equal(2, first["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(column, first["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + 5, first["range"]!["end"]!["character"]!.GetValue<int>());
        var reference = Assert.Single(_workspace.References(UriOf("one.dpli"), 2, column, false))!;
        Assert.Equal(UriOf("one.dpli"), reference["uri"]!.GetValue<string>());
        Assert.Equal(1, reference["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Empty(_workspace.References(UriOf("two.dpli"), 1, column, false));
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
    public void RecordSuggestionsTrackMappingAndConstructorEditsIndependently()
    {
        const string type = "Shared record Shop.Item";
        const string initial = type + " · 4 references · 0 constructor uses";
        var contractColumn = Export.IndexOf("item", StringComparison.Ordinal) + 2;
        var mappingColumn = Container.IndexOf("item", StringComparison.Ordinal) + 2;
        void Check(string expected)
        {
            foreach (var (name, line, column) in new[] { ("one.dpli", 2, contractColumn), ("a.dplmap", 0, mappingColumn) })
            {
                var suggestion = Assert.Single(_workspace.Completion(UriOf(name), line, column))!;
                Assert.Equal(expected, suggestion["detail"]!.GetValue<string>());
                Assert.Equal("item", suggestion["textEdit"]!["newText"]!.GetValue<string>());
            }
        }

        Check(initial);
        Edit("one.pl", "get([item(tea)]).", 1);
        Check(type + " · 4 references · 1 constructor use");
        Edit("two.pl", "run :- find(item(a), box([[item(b)]])).", 1);
        Check(type + " · 4 references · 3 constructor uses");
        Edit("two.dpli", ":- clr_module('Two').\n" + Import.Replace("in(record(item))", "in(atom)", StringComparison.Ordinal), 1);
        Check(type + " · 3 references · 2 constructor uses");
        _workspace.EditConfigurationCurrent = false;
        Check(type);
        _workspace.EditConfigurationCurrent = true;
        _workspace.Close(UriOf("two.dpli"));
        Check(type + " · 4 references · 3 constructor uses");
        _workspace.Close(UriOf("one.pl"));
        _workspace.Close(UriOf("two.pl"));
        Check(initial);
    }

    [Fact]
    public void LocalRecordSuggestionsSeparateIdenticalDeclarationsByContract()
    {
        var export = Export.Replace("record(item)", "record(local)", StringComparison.Ordinal);
        var import = Import.Replace("record(item)", "record(local)", StringComparison.Ordinal);
        Edit("one.dpli", ":- clr_module('One').\n" + Local + "\n" + export, 1);
        Edit("two.dpli", ":- clr_module('Two').\n" + Local + "\n" + import, 1);
        Edit("one.pl", "get([local(item(tea))]).", 1);
        string Detail(string file, string directive)
        {
            var column = directive.IndexOf("local", StringComparison.Ordinal) + 1;
            return Assert.Single(_workspace.Completion(UriOf(file), 2, column))!["detail"]!.GetValue<string>();
        }
        Assert.Equal("Local record Shop.Local · 1 reference · 1 constructor use", Detail("one.dpli", export));
        Assert.Equal("Local record Shop.Local · 1 reference · 0 constructor uses", Detail("two.dpli", import));
    }

    [Fact]
    public void RecordCompletionPreviewsFollowNestedMappingEditsAndRecovery()
    {
        var column = Import.IndexOf("box", StringComparison.Ordinal) + 2;
        JsonNode Box() => Assert.Single(_workspace.Completion(UriOf("two.dpli"), 1, column))!;
        const string layout = """
            Shared record box → Shop.Box
            box/1 · a.dplmap:1
              Items  array(list(record(item))) → IReadOnlyList<Shop.Item>[]
                item/1 · z.dplmap:1
                  Name  atom → string
            """;
        var expected = layout.ReplaceLineEndings("\n");
        var suggestion = Box();
        Assert.Equal(expected, suggestion["documentation"]!.GetValue<string>());
        Assert.Equal("box", suggestion["textEdit"]!["newText"]!.GetValue<string>());
        Edit("z.dplmap", Shared.Replace("atom", "int32", StringComparison.Ordinal), 1);
        Assert.Equal(
            expected.Replace("atom → string", "int32 → int", StringComparison.Ordinal),
            Box()["documentation"]!.GetValue<string>()
        );
        Edit("z.dplmap", ":- clr_record(item,", 2);
        Assert.Null(Box()["documentation"]);
        _workspace.Close(UriOf("z.dplmap"));
        Assert.True(JsonNode.DeepEquals(suggestion, Box()));
    }

    [Fact]
    public void LocalRecordPreviewsKeepInlineFieldsInDeclarationOrder()
    {
        const string local =
            ":- clr_record(row, 'Shop.Row', entry, [field('Slot', record('Shop.Slot', slot, [field('Qty', integer)])), field('Cost', float), field('Active', boolean)]).";
        var export = Export.Replace("record(item)", "record(row)", StringComparison.Ordinal);
        Edit("one.dpli", ":- clr_module('One').\n" + local + "\n" + export, 1);
        var column = export.IndexOf("row", StringComparison.Ordinal) + 1;
        var item = Assert.Single(_workspace.Completion(UriOf("one.dpli"), 2, column))!;
        const string layout = """
            Local record row → Shop.Row
            entry/3 · one.dpli:2
              Slot  record → Shop.Slot
                slot/1 · inline record
                  Qty  integer → long
              Cost  float → double
              Active  boolean → bool
            """;
        Assert.Equal(layout.ReplaceLineEndings("\n"), item["documentation"]!.GetValue<string>());
        Assert.Equal("row", item["textEdit"]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public void CompletionSurvivesIncompleteInputAndReplacesTheEntireWord()
    {
        const string partial = "/* 😀 */ :- clr_export(get/1, det, [out(value, list(record(itz";
        Edit("one.dpli", Local + "\n" + partial, 1);
        var item = Assert.Single(_workspace.Completion(UriOf("one.dpli"), 1, partial.Length - 1))!;
        Assert.Equal("item", item["label"]!.GetValue<string>());
        Assert.Equal("Shared record Shop.Item", item["detail"]!.GetValue<string>());
        Assert.Equal(
            "Shared record item → Shop.Item\nitem/1 · z.dplmap:1\n  Name  atom → string",
            item["documentation"]!.GetValue<string>()
        );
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
    public void RecordHoverCountsOnlyResolvedConstructorsAcrossUnsavedSources()
    {
        string Read(string file, int line, int column) =>
            _workspace.Hover(UriOf(file), line, column, false)!["contents"]!["value"]!.GetValue<string>();
        void Check(string constructors)
        {
            var text = Read("z.dplmap", 0, Shared.IndexOf("item", StringComparison.Ordinal));
            Assert.EndsWith($"\n4 references\n{constructors}", text, StringComparison.Ordinal);
            Assert.Equal(text, Read("two.dpli", 1, Import.IndexOf("item", StringComparison.Ordinal)));
        }

        Check("0 constructor uses");
        Edit("one.pl", "get([item(book)]).", 1);
        Check("1 constructor use");
        const string call = "p :- find(item(a), box([[item(b)]])), write(item(decoy)).";
        Edit("two.pl", call, 1);
        Check("3 constructor uses");
        var nested = Read("two.pl", 0, call.IndexOf("item(b)", StringComparison.Ordinal));
        Assert.EndsWith("\n4 references\n3 constructor uses", nested, StringComparison.Ordinal);
        var outer = Read("two.pl", 0, call.IndexOf("box", StringComparison.Ordinal));
        Assert.EndsWith("\n1 reference\n1 constructor use", outer, StringComparison.Ordinal);
        Edit("two.pl", "p :- find(Item, _), write(item(decoy)).", 2);
        Check("1 constructor use");
        _workspace.Close(UriOf("one.pl"));
        Check("0 constructor uses");
    }

    [Fact]
    public void RecordHoverCountsFollowContractEditsAcrossDeclarationsUsesAndConstructors()
    {
        const string source = "get([item(book), item(tea)]).";
        Edit("one.pl", source, 1);
        Edit("z.dplmap", Shared, 1);
        void Check(string? count)
        {
            string Read(string file, int line, int column) =>
                _workspace.Hover(UriOf(file), line, column, false)!["contents"]!["value"]!.GetValue<string>();
            var text = Read("z.dplmap", 0, Shared.IndexOf("item", StringComparison.Ordinal));
            Assert.Equal(text, Read("z.dplmap", 0, Shared.LastIndexOf("item", StringComparison.Ordinal)));
            Assert.Equal(text, Read("a.dplmap", 0, Container.IndexOf("item", StringComparison.Ordinal)));
            Assert.Equal(text, Read("one.dpli", 2, Export.IndexOf("item", StringComparison.Ordinal)));
            Assert.Equal(text, Read("one.pl", 0, source.IndexOf("item", StringComparison.Ordinal)));
            var lenses = _workspace.CodeLenses(UriOf("z.dplmap"), ReferenceLenses.Records);
            if (count is null)
            {
                Assert.Empty(lenses);
                Assert.EndsWith("Name  atom → string", text, StringComparison.Ordinal);
                return;
            }
            Assert.EndsWith($"\n{count}\n2 constructor uses", text, StringComparison.Ordinal);
            Assert.Equal("record(item) · " + count, Assert.Single(lenses)!["command"]!["title"]!.GetValue<string>());
        }

        Check("4 references");
        Edit("two.dpli", ":- clr_module('Two').\n" + Import.Replace("record(item)", "integer", StringComparison.Ordinal), 1);
        Check("3 references");
        Edit("two.dpli", ":- clr_module('Two').\ninvalid.", 2);
        Check(null);
        _workspace.Close(UriOf("two.dpli"));
        Check("4 references");
        _workspace.EditConfigurationCurrent = false;
        Check(null);
        _workspace.EditConfigurationCurrent = true;
        Check("4 references");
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
            1 reference
            0 constructor uses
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
        var functor = _workspace.Hover(UriOf("a.dplmap"), 0, Container.LastIndexOf("box", StringComparison.Ordinal), true)!;
        Assert.True(JsonNode.DeepEquals(declaration["contents"], functor["contents"]));
    }

    [Fact]
    public void DeclaredFunctorHoverSelectsTheQuotedAtomAndTracksItsMapping()
    {
        var uri = UriOf("z.dplmap");
        const string line = "/* 😀 */ :- clr_record(item, 'Shop.Item', 'box', [field('Name', atom)]).";
        const string token = "'box'";
        var column = line.IndexOf(token, StringComparison.Ordinal);
        Edit("z.dplmap", "% unsaved\r\n" + line, 1);
        var declaration = _workspace.Hover(uri, 1, line.IndexOf("item", StringComparison.Ordinal), false)!;
        var hover = _workspace.Hover(uri, 1, column, false)!;
        Assert.True(JsonNode.DeepEquals(declaration["contents"], hover["contents"]));
        Assert.Contains(
            "Shared record item → Shop.Item\nbox/1 · z.dplmap:2",
            hover["contents"]!["value"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.Equal(1, hover["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(column, hover["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(column + token.Length, hover["range"]!["end"]!["character"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(hover, _workspace.Hover(uri, 1, column + token.Length - 1, false)));
        Assert.Null(_workspace.Hover(uri, 1, column - 1, false));
        Assert.Null(_workspace.Hover(uri, 1, column + token.Length, false));
        Assert.Null(_workspace.Hover(uri, 1, line.IndexOf("Shop.Item", StringComparison.Ordinal), false));
        Assert.Null(_workspace.PrepareRename(uri, 1, column));
        Edit("z.dplmap", line + "\n" + line, 2);
        Assert.Null(_workspace.Hover(uri, 0, column, false));
        _workspace.Close(uri);
        var restored = Shared.LastIndexOf("item", StringComparison.Ordinal);
        Assert.NotNull(_workspace.Hover(uri, 0, restored, false));
        _workspace.ReplaceProject(_project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Null(_workspace.Hover(uri, 0, restored, false));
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
        var slot = local.Split('\n')[1].IndexOf("Slot'", StringComparison.Ordinal);
        var qty = local.Split('\n')[1].IndexOf("Qty", StringComparison.Ordinal);
        Assert.Equal(
            "Shop.Row.Slot · record → Shop.Slot\n\nInline record → Shop.Slot\nslot/1\n  Qty  integer → long\n0 references",
            _workspace.Hover(UriOf("one.dpli"), 1, slot, false)!["contents"]!["value"]!.GetValue<string>()
        );
        Assert.Equal(
            "Other.Row.Slot · record → Shop.Slot\n\nInline record → Shop.Slot\nslot/1\n  Qty  integer → long\n0 references",
            _workspace.Hover(UriOf("two.dpli"), 1, slot, false)!["contents"]!["value"]!.GetValue<string>()
        );
        Assert.Equal(
            "Shop.Slot.Qty · integer → long\n0 references",
            _workspace.Hover(UriOf("one.dpli"), 1, qty, false)!["contents"]!["value"]!.GetValue<string>()
        );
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
    public void HoverAndCompletionExpandEachNamedLayoutOnceAndBoundLargeRecords()
    {
        var uri = UriOf("a.dplmap");
        var column = Container.IndexOf("box", StringComparison.Ordinal);
        string Read() => _workspace.Hover(uri, 0, column, false)!["contents"]!["value"]!.GetValue<string>();
        string Preview() =>
            Assert.Single(_workspace.Completion(UriOf("two.dpli"), 1, Import.IndexOf("box", StringComparison.Ordinal) + 1))![
                "documentation"
            ]!.GetValue<string>();
        const string prefix = ":- clr_record(box, 'Shop.Box', box, [";
        Edit("a.dplmap", prefix + "field(a, record(item)), field(b, record(item))]).", 1);
        var text = Read();
        Assert.Equal(2, text.Split("Name  atom", StringSplitOptions.None).Length);
        Assert.Equal(2, Preview().Split("Name  atom", StringSplitOptions.None).Length);
        Assert.Contains("b  record(item) → Shop.Item", text, StringComparison.Ordinal);
        Edit("a.dplmap", prefix + string.Join(", ", Enumerable.Range(1, 100).Select(i => $"field(p{i}, int32)")) + "]).", 2);
        Assert.EndsWith("p48  int32 → int\n…\n1 reference\n0 constructor uses", Read(), StringComparison.Ordinal);
        Assert.EndsWith("p48  int32 → int\n…", Preview(), StringComparison.Ordinal);
        Edit("a.dplmap", prefix + $"field({new string('a', 5000)}, int32)]).", 3);
        Assert.True(Read().Length <= 4096);
        Assert.True(Preview().Length <= 4096);
        Assert.EndsWith("\n…", Preview(), StringComparison.Ordinal);
        Assert.EndsWith("…\n1 reference\n0 constructor uses", Read(), StringComparison.Ordinal);
        var field = _workspace.Hover(uri, 0, prefix.Length + "field(".Length, false)!["contents"]!["value"]!.GetValue<string>();
        Assert.True(field.Length <= 4096);
        Assert.EndsWith("…\n0 references", field, StringComparison.Ordinal);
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
