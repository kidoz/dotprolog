using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ImportArgumentCompletionTests : IDisposable
{
    private const string Api = """
        :- clr_module('Stock').
        :- clr_record(row, 'Model.Row', row, [field('Key', atom), field('Active', boolean)]).
        :- clr_import('Shop.Stock', 'Read', read_row/3, [in(record(row)), in(int32), out(boolean)]).
        :- clr_import('Shop.Stock', 'Scan', scan/2, [in(list(array(record(row)))), out(integer)]).
        :- clr_import('Shop.Stock', 'Rate', rate/2, [in(float), out(integer)]).
        :- clr_export(probe/3, det, [in(item, record(row)), in(n, integer), out(flag, atom)]).
        """;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("typed arguments ");
    private readonly DocumentWorkspace _workspace;
    private readonly ProjectConfiguration _project;
    private readonly string _source;
    private readonly string _contract;
    private int _version;

    public ImportArgumentCompletionTests()
    {
        var path = Path.Combine(_folder.FullName, "stock.pl");
        var api = Path.ChangeExtension(path, ".dpli");
        File.WriteAllText(path, "probe(_, _, true).");
        File.WriteAllText(api, Api);
        _source = new Uri(path).AbsoluteUri;
        _contract = new Uri(api).AbsoluteUri;
        _project = new ProjectConfiguration(
            Path.Combine(_folder.FullName, "Shop.dplproj"),
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            [path],
            [api]
        );
        _workspace = new DocumentWorkspace(_project.Mode, _project);
        var declarations = Assert.Single(_workspace.StartProject(), item => item.Uri == _contract);
        Assert.Empty(declarations.Diagnostics.Select(d => d!["message"]!.GetValue<string>()));
    }

    private JsonArray Items(string text, bool snippets = true, bool trigger = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        var offset = text.IndexOf('|', StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_source, text.Remove(offset, 1), ++_version));
        return _workspace.Completion(_source, 0, offset, snippets, trigger);
    }

    private static JsonNode Item(JsonArray items, string label) =>
        Assert.Single(items, item => item!["label"]!.GetValue<string>() == label)!;

    private static string[] Labels(JsonArray items) => [.. items.Select(item => item!["label"]!.GetValue<string>())];

    private JsonObject? Help(string source, bool offsets = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        var cursor = source.IndexOf('|', StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_source, source.Remove(cursor, 1), ++_version));
        return _workspace.SignatureHelp(_source, 0, cursor, offsets);
    }

    [Theory]
    [InlineData("p :- read_row(row(|", 0, 0)]
    [InlineData("p :- read_row(row('a,b', /* ) */ |", 1, 0)]
    [InlineData("p :- read_row(row(key, |true), 3, Flag).", 1, 1)]
    [InlineData("p :- scan([[row(a,true), row(b, |", 1, 0)]
    [InlineData("p :- read_row(row(f('x,y', |", 0, 0)]
    public void RecordHelpHighlightsTheMappedProperty(string source, int active, int uses)
    {
        var help = Help(source)!;
        Assert.Equal(active, help["activeParameter"]!.GetValue<int>());
        var signature = Assert.Single(help["signatures"]!.AsArray())!;
        Assert.Equal("row(Key: atom, Active: boolean)", signature["label"]!.GetValue<string>());
        var constructors = uses == 1 ? "1 constructor use" : "0 constructor uses";
        Assert.Equal("Input · record(row) → Model.Row\n" + constructors, signature["documentation"]!.GetValue<string>());
        var field = signature["parameters"]![active]!;
        Assert.Equal(active == 0 ? "Key: atom" : "Active: boolean", field["label"]!.GetValue<string>());
        var references = uses == 1 ? "1 reference" : "0 references";
        Assert.Equal(
            (active == 0 ? "Model.Row.Key · atom → string" : "Model.Row.Active · boolean → bool") + "\n" + references,
            field["documentation"]!.GetValue<string>()
        );
    }

    [Fact]
    public void MethodHelpPreviewsNamedInputsAndNestedReturnsFromTheCurrentContract()
    {
        const string api =
            Api
            + """

                :- clr_record(batch, 'Model.Batch', pack, [field('Rows', list(record(row)))]).
                :- clr_import('Shop.Stock', 'Batch', fetch/2, [in(record(row)), out(record(batch))]).
                """;
        const string expected = """
            Return value · out(record(batch)) → Model.Batch

            Local record batch → Model.Batch
            pack/1 · stock.dpli:7
              Rows  list(record(row)) → IReadOnlyList<Model.Row>
                row/2 · stock.dpli:2
                  Key  atom → string
                  Active  boolean → bool
            """;
        const string call = "p :- fetch(Item, |Result).";
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var help = Help(call, offsets: true)!;
        Assert.Equal(1, help["activeParameter"]!.GetValue<int>());
        var signature = Assert.Single(help["signatures"]!.AsArray())!;
        var parameters = signature["parameters"]!;
        Assert.Equal("fetch(in(record(row)), out(record(batch)))", signature["label"]!.GetValue<string>());
        Assert.Equal(
            "Input · in(record(row)) → Model.Row\n\nLocal record row → Model.Row\nrow/2 · stock.dpli:2\n  Key  atom → string\n  Active  boolean → bool",
            parameters[0]!["documentation"]!.GetValue<string>()
        );
        Assert.Equal(expected.ReplaceLineEndings("\n"), parameters[1]!["documentation"]!.GetValue<string>());
        _workspace.Update(
            new DocumentSnapshot(_contract, api.Replace("'Key', atom", "'Id', int32", StringComparison.Ordinal), 2)
        );
        var updated = Help(call)!["signatures"]![0]!["parameters"]!;
        Assert.Contains("Id  int32 → int", updated[0]!["documentation"]!.GetValue<string>());
        Assert.Equal(
            expected.ReplaceLineEndings("\n").Replace("Key  atom → string", "Id  int32 → int", StringComparison.Ordinal),
            updated[1]!["documentation"]!.GetValue<string>()
        );
        _workspace.Close(_contract);
        Assert.Null(Help(call));
    }

    [Fact]
    public void MethodHelpKeepsCollectionTypesAndPreviewsInlineResults()
    {
        const string api =
            Api
            + "\n:- clr_import('Shop.Stock', 'Locate', locate/2, [in(list(array(record(row)))), out(record('Geo.Point', point, [field('X', int32), field('Y', int32)]))]).";
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var parameters = Help("p :- locate(Rows, |")!["signatures"]![0]!["parameters"]!;
        Assert.StartsWith(
            "Input · in(list(array(record(row)))) → IReadOnlyList<Model.Row[]>\n\nLocal record row → Model.Row",
            parameters[0]!["documentation"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.Equal(
            "Return value · out(record) → Geo.Point\n\nInline record → Geo.Point\npoint/2\n  X  int32 → int\n  Y  int32 → int",
            parameters[1]!["documentation"]!.GetValue<string>()
        );
    }

    [Fact]
    public void ParameterPreviewBoundsIncludeTheHeadingAndPreserveOtherArguments()
    {
        var api = Api.Replace("'Key'", $"'{new string('x', 5000)}'", StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var signature = Help("p :- read_row(|")!["signatures"]![0]!;
        var parameters = signature["parameters"]!;
        var first = parameters[0]!["documentation"]!.GetValue<string>();
        Assert.StartsWith("Input · in(record(row)) → Model.Row\n\nLocal record row", first, StringComparison.Ordinal);
        Assert.EndsWith("\n…", first, StringComparison.Ordinal);
        Assert.True(first.Length <= 4096);
        Assert.Equal("Input · in(int32) → int", parameters[1]!["documentation"]!.GetValue<string>());
        Assert.Equal("Return value · out(boolean) → bool", parameters[2]!["documentation"]!.GetValue<string>());
    }

    [Fact]
    public void SignatureCountsFollowParsedUsesAndOmitStaleReferences()
    {
        const string prefix = "probe(row(a, true), 1, ok). p :- read_row(row(";
        const string complete = prefix + "|b, false), 1, Flag).";
        const string description = "Model.Row.Key · atom → string";
        const string record = "Input · record(row) → Model.Row";
        void Check(string source, string constructors, string references)
        {
            var signature = Help(source)!["signatures"]![0]!;
            Assert.Equal(record + constructors, signature["documentation"]!.GetValue<string>());
            Assert.Equal(description + references, signature["parameters"]![0]!["documentation"]!.GetValue<string>());
        }

        Check(prefix + "|", "\n1 constructor use", "\n1 reference");
        Check(complete, "\n2 constructor uses", "\n2 references");
        _workspace.EditConfigurationCurrent = false;
        Check(complete, "", "");
        _workspace.EditConfigurationCurrent = true;
        Check(prefix + "|", "\n1 constructor use", "\n1 reference");
    }

    [Fact]
    public void IdenticalRecordLayoutsCountOnlyUsesOfTheSelectedDeclaration()
    {
        const string api =
            Api
            + """

                :- clr_record(copy, 'Model.Row', row, [field('Key', atom), field('Active', boolean)]).
                :- clr_import('Shop.Stock', 'Copy', copy_row/2, [in(record(copy)), out(boolean)]).
                """;
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        const string prefix = "p :- read_row(row(a, true), 1, _). q :- ";
        var original = Help(prefix + "read_row(row(|")!;
        var copy = Help(prefix + "copy_row(row(|")!;
        Assert.EndsWith(
            "\n1 constructor use",
            original["signatures"]![0]!["documentation"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "\n0 constructor uses",
            copy["signatures"]![0]!["documentation"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        const string key = "Model.Row.Key · atom → string\n";
        Assert.Equal(key + "1 reference", original["signatures"]![0]!["parameters"]![0]!["documentation"]!.GetValue<string>());
        Assert.Equal(key + "0 references", copy["signatures"]![0]!["parameters"]![0]!["documentation"]!.GetValue<string>());
        var first = Item(Items(prefix + "read_row(|"), "row/2");
        var second = Item(Items(prefix + "copy_row(|"), "row/2");
        Assert.EndsWith(" · 1 constructor use", first["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith(" · 0 constructor uses", second["detail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void OneImportCallCanContainSeveralConstructorUses()
    {
        const string prefix = "p :- write(row(data, true)), scan([[row(a, true), row(b, false)";
        var record = Help(prefix + ", row(|c, true)]], N).")!["signatures"]![0]!;
        Assert.Equal("Input · record(row) → Model.Row\n3 constructor uses", record["documentation"]!.GetValue<string>());
        Assert.Equal(
            "Model.Row.Key · atom → string\n3 references",
            record["parameters"]![0]!["documentation"]!.GetValue<string>()
        );
        var method = Help(prefix + ", row(c, true)]], |N).")!["signatures"]![0]!;
        Assert.EndsWith("\n1 Prolog call", method["documentation"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void NestedResultConstructorsRestoreTheEnclosingRecordAndMethod()
    {
        const string api =
            Api
            + """

                :- clr_record(batch, 'Model.Batch', pack, [field('Count', int32), field('Rows', list(record(row)))]).
                :- clr_import('Shop.Stock', 'Batch', fetch/2, [in(atom), out(record(batch))]).
                """;
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        const string call = "probe(row(a, true), 1, ok). p :- fetch(k, pack(1, [row('😀', true";
        var inner = Help(call + "|")!;
        Assert.Equal(
            "Return value · record(row) → Model.Row\n1 constructor use",
            inner["signatures"]![0]!["documentation"]!.GetValue<string>()
        );
        var outer = Help(call + ")|")!;
        Assert.Equal(1, outer["activeParameter"]!.GetValue<int>());
        var signature = outer["signatures"]![0]!;
        Assert.Equal("pack(Count: int32, Rows: list(record(row)))", signature["label"]!.GetValue<string>());
        Assert.Equal(
            "Return value · record(batch) → Model.Batch\n0 constructor uses",
            signature["documentation"]!.GetValue<string>()
        );
        const string rows = """
            Model.Batch.Rows · list(record(row)) → IReadOnlyList<Model.Row>

            Local record row → Model.Row
            row/2 · stock.dpli:2
              Key  atom → string
              Active  boolean → bool
            """;
        var preview = rows.ReplaceLineEndings("\n");
        Assert.Equal(preview + "\n0 references", signature["parameters"]![1]!["documentation"]!.GetValue<string>());
        const string finished = call + ")|])).";
        string Rows() => Help(finished)!["signatures"]![0]!["parameters"]![1]!["documentation"]!.GetValue<string>();
        Assert.Equal(preview + "\n1 reference", Rows());
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(preview, Rows());
        _workspace.EditConfigurationCurrent = true;
        Assert.Equal(preview + "\n1 reference", Rows());
        var method = Help(call + ")])|")!;
        Assert.Equal("fetch(in(atom), out(record(batch)))", method["signatures"]![0]!["label"]!.GetValue<string>());
        Assert.EndsWith(
            "\n0 Prolog calls",
            method["signatures"]![0]!["documentation"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
        Assert.Equal(1, method["activeParameter"]!.GetValue<int>());
        Assert.Null(Help(call + ")]))|"));
    }

    [Fact]
    public void ConstructorFieldHelpPreviewsInlineArrayElementsAndPreservesOffsets()
    {
        const string api =
            Api
            + """

                :- clr_record(route, 'Geo.Route', path, [field('Name', atom), field('Points', array(record('Geo.Point', point, [field('X', int32), field('Y', int32)])))]).
                :- clr_import('Shop.Stock', 'Trace', trace_route/2, [in(record(route)), out(integer)]).
                """;
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        const string call = "p :- trace_route(path('😀', [|point(1,2), point(3,4)]), _).";
        var help = Help(call, offsets: true)!;
        Assert.Equal(1, help["activeParameter"]!.GetValue<int>());
        var signature = help["signatures"]![0]!;
        var label = signature["label"]!.GetValue<string>();
        var field = signature["parameters"]![1]!;
        var range = field["label"]!;
        Assert.Equal("Points: array(record)", label[range[0]!.GetValue<int>()..range[1]!.GetValue<int>()]);
        const string expected = """
            Geo.Route.Points · array(record) → Geo.Point[]

            Inline record → Geo.Point
            point/2
              X  int32 → int
              Y  int32 → int
            1 reference
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), field["documentation"]!.GetValue<string>());
        Assert.Equal(
            "Geo.Route.Name · atom → string\n1 reference",
            signature["parameters"]![0]!["documentation"]!.GetValue<string>()
        );
        _workspace.Update(
            new DocumentSnapshot(_contract, api.Replace("'X', int32", "'East', integer", StringComparison.Ordinal), 2)
        );
        var updated = Help(call)!["signatures"]![0]!["parameters"]![1]!["documentation"]!.GetValue<string>();
        Assert.Equal(
            expected.ReplaceLineEndings("\n").Replace("X  int32 → int", "East  integer → long", StringComparison.Ordinal),
            updated
        );
    }

    [Fact]
    public void TruncatedNestedFieldPreviewsKeepTheParentPropertyCount()
    {
        var api =
            Api.Replace("'Key'", $"'{new string('x', 5000)}'", StringComparison.Ordinal)
            + """

                :- clr_record(batch, 'Model.Batch', pack, [field('First', record(row))]).
                :- clr_import('Shop.Stock', 'Store', store/2, [in(record(batch)), out(integer)]).
                """;
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var help = Help("p :- store(pack(|X), _), store(pack(Y), _).")!;
        var text = help["signatures"]![0]!["parameters"]![0]!["documentation"]!.GetValue<string>();
        Assert.StartsWith("Model.Batch.First · record(row) → Model.Row\n\nLocal record row", text, StringComparison.Ordinal);
        Assert.True(text.Length <= 4096);
        Assert.EndsWith("\n…\n2 references", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InlineRecordsPreserveSourceSpellingAndFieldOffsets()
    {
        const string api =
            Api
            + "\n:- clr_import('Shop.Stock', 'Locate', locate/2, [in(record('Geo.Point', point, [field('X', int32), field('Y', int32)])), out(integer)]).";
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var help = Help("p :- write('😀'), locate('point'(3, |", offsets: true)!;
        var signature = help["signatures"]![0]!;
        var label = signature["label"]!.GetValue<string>();
        Assert.Equal("'point'(X: int32, Y: int32)", label);
        Assert.EndsWith("→ Geo.Point", signature["documentation"]!.GetValue<string>(), StringComparison.Ordinal);
        var range = signature["parameters"]![1]!["label"]!;
        Assert.Equal("Y: int32", label[range[0]!.GetValue<int>()..range[1]!.GetValue<int>()]);
        Assert.Equal(
            "Geo.Point.Y · int32 → int\n0 references",
            signature["parameters"]![1]!["documentation"]!.GetValue<string>()
        );
        var inline = Item(Items("p :- locate(point(1,2), _). q :- locate(|"), "point/2");
        Assert.Contains("Geo.Point", inline["detail"]!.GetValue<string>());
        Assert.DoesNotContain("constructor use", inline["detail"]!.GetValue<string>());
        Assert.Equal(
            "Inline record → Geo.Point\npoint/2\n  X  int32 → int\n  Y  int32 → int",
            inline["documentation"]!.GetValue<string>()
        );
    }

    [Fact]
    public void ConstructorHelpRequiresOneKnownMappingAtTheCorrectPosition()
    {
        Assert.Null(Help("p :- write(row(a, |"));
        Assert.Null(Help("p :- read_row(row(a, % |"));
        Assert.Null(Help("read_row(_,_,_). p :- read_row(row(a, |"));
        foreach (var source in new[] { "p :- read_row(other(a, |", "p :- read_row(row(a, b, |", "p :- read_row(X, row(a, |" })
            Assert.StartsWith(
                "read_row(",
                Help(source)!["signatures"]![0]!["label"]!.GetValue<string>(),
                StringComparison.Ordinal
            );

        const string overload = Api + "\n:- clr_import('Shop.Stock', 'Short', read_row/2, [in(atom), out(integer)]).";
        _workspace.Update(new DocumentSnapshot(_contract, overload, 1));
        Assert.Equal(2, Help("p :- read_row(row(a, |")!["signatures"]!.AsArray().Count);
        Assert.StartsWith(
            "row(",
            Help("p :- read_row(row(a, |true), 1, _).")!["signatures"]![0]!["label"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void PairedHeadHintsSeparateRecordIntegerAndReturnPositions()
    {
        const string prefix = "probe(Item, Count, Flag) :- read_row(";
        var items = Items(prefix + "|");
        Assert.Equal(["Item", "row/2"], Labels(items));
        Assert.Contains("Matching clause variable", Item(items, "Item")["detail"]!.GetValue<string>());
        Assert.DoesNotContain("Count", Labels(items));
        Assert.Equal(["Count", "0"], Labels(Items(prefix + "Item, |")));
        Assert.Equal(["Flag", "_", "Result"], Labels(Items(prefix + "Item, Count, |")));
        Assert.Equal(["Flag"], Labels(Items(prefix + "Item, Count, Fl|ag).")));
    }

    [Fact]
    public void RecordVariablesAndCollectionLiteralsPreviewTheExpectedLayout()
    {
        const string layout =
            "Local record row → Model.Row\nrow/2 · stock.dpli:2\n  Key  atom → string\n  Active  boolean → bool";
        var matches = Items("probe(Item, Count, Flag) :- read_row(It|em, Count, Flag).", snippets: false, trigger: false);
        var item = Item(matches, "Item");
        Assert.Equal(layout, item["documentation"]!.GetValue<string>());
        Assert.Equal("Item", item["textEdit"]!["newText"]!.GetValue<string>());
        foreach (var prefix in new[] { "scan(", "scan([", "scan([[" })
        {
            var choices = Items("p(Unknown) :- " + prefix + "|");
            Assert.Equal(layout, Item(choices, "Unknown")["documentation"]!.GetValue<string>());
            Assert.Equal(layout, Item(choices, prefix == "scan([[" ? "row/2" : "[]")["documentation"]!.GetValue<string>());
        }
        Assert.All(Items("p(Other) :- scan([[row(a, |"), choice => Assert.Null(choice!["documentation"]));
        Assert.All(Items("p(Other) :- scan(Rows, |"), choice => Assert.Null(choice!["documentation"]));
    }

    [Fact]
    public void ResultSuggestionsFollowInlineAndNestedFieldLayoutsWithoutInsertingConstructors()
    {
        const string api =
            Api
            + "\n:- clr_import('Shop.Stock', 'Batch', fetch/2, [in(atom), out(record('Model.Batch', pack, [field('Rows', array(record(row)))]))]).";
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        const string call = "p(Result) :- fetch(key, |";
        var results = Items(call);
        Assert.Equal(["Result", "_", "Result2"], Labels(results));
        var expected = Item(results, "Result")["documentation"]!.GetValue<string>();
        Assert.StartsWith(
            "Inline record → Model.Batch\npack/1\n  Rows  array(record(row)) → Model.Row[]",
            expected,
            StringComparison.Ordinal
        );
        Assert.Contains("    row/2 · stock.dpli:2\n      Key  atom → string", expected);
        Assert.All(results, item => Assert.Equal(expected, item!["documentation"]!.GetValue<string>()));
        Assert.EndsWith(
            expected,
            Help(call)!["signatures"]![0]!["parameters"]![1]!["documentation"]!.GetValue<string>(),
            StringComparison.Ordinal
        );

        const string field = "p :- fetch(key, pack(|";
        var nested = Item(Items(field), "_")["documentation"]!.GetValue<string>();
        Assert.StartsWith("Local record row → Model.Row", nested, StringComparison.Ordinal);
        Assert.Contains(nested, Help(field)!["signatures"]![0]!["parameters"]![0]!["documentation"]!.GetValue<string>());
        _workspace.Update(
            new DocumentSnapshot(_contract, api.Replace("'Key', atom", "'Id', int32", StringComparison.Ordinal), 2)
        );
        Assert.Contains("Id  int32 → int", Item(Items(call), "_")["documentation"]!.GetValue<string>());
        _workspace.Close(_contract);
        Assert.Empty(Items(call));
    }

    [Fact]
    public void EarlierArgumentsOfTheCurrentCallInformLaterSlots()
    {
        Assert.Equal(["0"], Labels(Items("p :- read_row(Item, |")));
        Assert.Equal(["_", "Result"], Labels(Items("p :- (read_row(Item, Number, |")));
        Assert.Equal(["0"], Labels(Items("p :- read_row(row(a, true), |")));
    }

    [Fact]
    public void PriorImportPositionsRankMatchesAndKeepUnknownVariables()
    {
        var items = Items("probe(Other) :- read_row(Item, Count, Flag), read_row(|");
        Assert.Equal(["Item", "Other", "row/2"], Labels(items));
        Assert.StartsWith("0", Item(items, "Item")["sortText"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("2", Item(items, "Other")["sortText"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("Result2", Labels(Items("probe(Result) :- read_row(X, N, |")));
    }

    [Fact]
    public void ConstructorSuggestionsCountParsedUsesAndOmitStaleCounts()
    {
        const string detail = "Record constructor · in(record(row)) → Model.Row";
        const string head = "probe(row(a, true), 1, ok). ";
        const string call = "p :- read_row(row(b, false), 2, _). ";
        const string edit = "q :- read_row(|";
        string Describe(string source) => Item(Items(source), "row/2")["detail"]!.GetValue<string>();

        Assert.Equal(detail + " · 0 constructor uses", Describe("q :- write(row(a, true)), read_row(|"));
        Assert.Equal(detail + " · 1 constructor use", Describe(head + edit));
        Assert.Equal(detail + " · 2 constructor uses", Describe(head + call + "q :- scan([[|"));
        _workspace.EditConfigurationCurrent = false;
        Assert.Equal(detail, Describe(head + call + edit));
        _workspace.EditConfigurationCurrent = true;
        Assert.Equal(detail + " · 0 constructor uses", Describe(edit));
    }

    [Fact]
    public void ConstructorPreviewFollowsNestedLayoutsAndUnsavedContractChanges()
    {
        const string api =
            Api
            + """

                :- clr_record(batch, 'Model.Batch', pack, [field('Rows', list(record(row))), field('First', record(row))]).
                :- clr_import('Shop.Stock', 'Store', store/2, [in(record(batch)), out(integer)]).
                """;
        const string expected = """
            Local record batch → Model.Batch
            pack/2 · stock.dpli:7
              Rows  list(record(row)) → IReadOnlyList<Model.Row>
                row/2 · stock.dpli:2
                  Key  atom → string
                  Active  boolean → bool
              First  record(row) → Model.Row
            """;
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var pack = Item(Items("p :- store(|"), "pack/2");
        Assert.Equal(expected.ReplaceLineEndings("\n"), pack["documentation"]!.GetValue<string>());
        Assert.Equal("pack(${1:Rows}, ${2:First})$0", pack["textEdit"]!["newText"]!.GetValue<string>());
        var nested = Item(Items("p :- store(pack([|"), "row/2");
        Assert.Equal(
            Item(Items("p :- read_row(|"), "row/2")["documentation"]!.GetValue<string>(),
            nested["documentation"]!.GetValue<string>()
        );
        _workspace.Update(
            new DocumentSnapshot(_contract, api.Replace("'Key', atom", "'Id', int32", StringComparison.Ordinal), 2)
        );
        var updated = Item(Items("p :- store(|"), "pack/2");
        Assert.Equal(
            expected.ReplaceLineEndings("\n").Replace("Key  atom → string", "Id  int32 → int", StringComparison.Ordinal),
            updated["documentation"]!.GetValue<string>()
        );
        Assert.Equal(pack["textEdit"]!["newText"]!.GetValue<string>(), updated["textEdit"]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public void LargeConstructorPreviewsDoNotTruncateSnippetFields()
    {
        var fields = string.Join(", ", Enumerable.Range(1, 50).Select(i => $"field('Key{i}', int32)"));
        var api = Api.Replace("field('Key', atom), field('Active', boolean)", fields, StringComparison.Ordinal);
        _workspace.Update(new DocumentSnapshot(_contract, api, 1));
        var item = Item(Items("p :- read_row(|"), "row/50");
        Assert.EndsWith("Key48  int32 → int\n…", item["documentation"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith("${50:Key50})$0", item["textEdit"]!["newText"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void ConstructorUsesOrderedFreshFieldNamesAndFullUtf16Replacement()
    {
        const string text = "probe(Key) :- write('😀'), read_row(ro|Tail, 1, _).";
        var item = Item(Items(text), "row/2");
        Assert.Equal(2, item["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("row(${1:Key2}, ${2:Active})$0", item["textEdit"]!["newText"]!.GetValue<string>());
        const string layout =
            "Local record row → Model.Row\nrow/2 · stock.dpli:2\n  Key  atom → string\n  Active  boolean → bool";
        Assert.Equal(layout, item["documentation"]!.GetValue<string>());
        var start = text.IndexOf("ro|Tail", StringComparison.Ordinal);
        Assert.Equal(start, item["textEdit"]!["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(start + 6, item["textEdit"]!["range"]!["end"]!["character"]!.GetValue<int>());
        var plain = Item(Items(text, false), "row/2");
        Assert.Equal(layout, plain["documentation"]!.GetValue<string>());
        Assert.Equal(1, plain["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("row(Key2, Active)", plain["textEdit"]!["newText"]!.GetValue<string>());
        var repair = Item(Items("p :- read_row(ro|w(a,true), 1, _)."), "row/2");
        Assert.Equal(layout, repair["documentation"]!.GetValue<string>());
        Assert.Equal("row", repair["textEdit"]!["newText"]!.GetValue<string>());
        Assert.EndsWith(" · 1 constructor use", repair["detail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("p :- scan(|", "[]")]
    [InlineData("p :- scan([|", "[]")]
    [InlineData("p :- scan([[|", "row/2")]
    [InlineData("p :- scan([[row(|", "''")]
    [InlineData("p :- scan([[row('a,b',t|", "true")]
    [InlineData("p :- read_row(row(a, /* ) */ f|", "false")]
    [InlineData("p :- read_row(row(a, true), |", "0")]
    [InlineData("p :- rate(|", "0.0")]
    public void NestedArgumentsFollowTheirDeclaredShapes(string source, string label)
    {
        Assert.Equal([label], Labels(Items(source)));
    }

    [Theory]
    [InlineData("p :- write(read_row(|")]
    [InlineData("p :- X = read_row(|")]
    [InlineData("p :- read_row(other(|")]
    [InlineData("p :- read_row(X, % |")]
    [InlineData("p :- read_row('abc|")]
    [InlineData("p :- read_row(A,B,C, |")]
    [InlineData("read_row(_,_,_). p :- read_row(|")]
    [InlineData("p :- M:read_row(|")]
    [InlineData("p :- read_row(X, 2 + |")]
    [InlineData("p :- write(a), |")]
    public void ArgumentTriggersStayQuietOutsideAnUnambiguousSlot(string source) => Assert.Empty(Items(source));

    [Fact]
    public void OverloadsAndUnsavedContractsAreReevaluated()
    {
        const string source = "p :- read_row(|";
        _workspace.Update(
            new DocumentSnapshot(
                _contract,
                Api + "\n:- clr_import('Shop.Stock', 'Short', read_row/2, [in(boolean), out(integer)]).",
                1
            )
        );
        Assert.Empty(Items(source));
        Assert.Contains("row/2", Labels(Items("p :- read_row(|X, 2, _).")));
        _workspace.Update(
            new DocumentSnapshot(_contract, Api.Replace("in(record(row))", "in(boolean)", StringComparison.Ordinal), 2)
        );
        Assert.Equal(["true", "false"], Labels(Items(source)));
        _workspace.Close(_contract);
        Assert.Equal(["row/2"], Labels(Items(source, trigger: false)));
    }

    [Fact]
    public void StringLiteralsRequireStringReading()
    {
        var config = _project with { Flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.String } };
        var workspace = new DocumentWorkspace(config.Mode, config);
        workspace.StartProject();
        workspace.Update(new DocumentSnapshot(_contract, Api.Replace("in(float)", "in(string)", StringComparison.Ordinal), 1));
        const string call = "p :- rate(";
        workspace.Update(new DocumentSnapshot(_source, call, 1));
        Assert.Equal(["\"\""], Labels(workspace.Completion(_source, 0, call.Length)));
        const string changed = ":- set_prolog_flag(double_quotes, chars). " + call;
        workspace.Update(new DocumentSnapshot(_source, changed, 2));
        Assert.Empty(workspace.Completion(_source, 0, changed.Length));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
