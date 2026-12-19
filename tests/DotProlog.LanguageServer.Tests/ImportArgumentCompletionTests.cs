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
    public void ConstructorUsesOrderedFreshFieldNamesAndFullUtf16Replacement()
    {
        const string text = "probe(Key) :- write('😀'), read_row(ro|Tail, 1, _).";
        var item = Item(Items(text), "row/2");
        Assert.Equal(2, item["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("row(${1:Key2}, ${2:Active})$0", item["textEdit"]!["newText"]!.GetValue<string>());
        Assert.Contains("Active · boolean", item["documentation"]!.GetValue<string>());
        var start = text.IndexOf("ro|Tail", StringComparison.Ordinal);
        Assert.Equal(start, item["textEdit"]!["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(start + 6, item["textEdit"]!["range"]!["end"]!["character"]!.GetValue<int>());
        var plain = Item(Items(text, false), "row/2");
        Assert.Equal(1, plain["insertTextFormat"]!.GetValue<int>());
        Assert.Equal("row(Key2, Active)", plain["textEdit"]!["newText"]!.GetValue<string>());
        var repair = Item(Items("p :- read_row(ro|w(a,true), 1, _)."), "row/2");
        Assert.Equal("row", repair["textEdit"]!["newText"]!.GetValue<string>());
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
