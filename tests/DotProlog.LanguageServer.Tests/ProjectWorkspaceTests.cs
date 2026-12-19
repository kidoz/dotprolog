using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ProjectWorkspaceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DotProlog project", Guid.NewGuid().ToString("N"));

    public ProjectWorkspaceTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void ProjectUsesConfiguredFlagsAndResolvesUnopenedSourceFiles()
    {
        var caller = Source("caller.pl", "run :- helper, atom_codes(_, \"abc\").");
        var helper = Source("helper.pl", "helper.");
        var workspace = new DocumentWorkspace(
            PrologLanguageMode.Modern,
            Configuration([caller, helper], PrologLanguageMode.Modern, DoubleQuotesMode.Codes)
        );
        var initial = workspace.StartProject();
        Assert.DoesNotContain(
            For(initial, caller).Diagnostics,
            item =>
                item!["code"]!.GetValue<string>()
                    is LintDiagnosticIds.UndefinedPredicate
                        or LintDiagnosticIds.DoubleQuotedListKindMismatch
        );
        var changed = workspace.Update(new DocumentSnapshot(new Uri(helper).AbsoluteUri, "other.", 1));
        Assert.Contains(
            For(changed, caller).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.UndefinedPredicate
        );
        Assert.DoesNotContain(
            For(workspace.Close(new Uri(helper).AbsoluteUri), caller).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.UndefinedPredicate
        );
    }

    [Fact]
    public void ProjectModeAppliesToMembersAndLooseFilesKeepDefaultMode()
    {
        var member = Source("member.pl", "value(`text`).");
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, Configuration([member], PrologLanguageMode.StrictIso));
        Assert.Contains(For(workspace.StartProject(), member).Diagnostics, item => item!["severity"]!.GetValue<int>() == 1);
        var loose = Path.Combine(_directory, "loose.pl");
        Assert.DoesNotContain(
            For(workspace.Update(new DocumentSnapshot(new Uri(loose).AbsoluteUri, "value(`text`).", 1)), loose).Diagnostics,
            item => item!["severity"]!.GetValue<int>() == 1
        );
    }

    [Fact]
    public void ProjectSourcesRefreshOnDiskChangesAndMissingSourcesAreReported()
    {
        var member = Source("member.pl", "value(X).");
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, Configuration([member], PrologLanguageMode.Modern));
        workspace.StartProject();
        File.Delete(member);
        Assert.Contains(
            For(workspace.DiskChanged([new Uri(member).AbsoluteUri]), member).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.UnresolvedLintSource
        );
        File.WriteAllText(member, "value(ok).");
        Assert.DoesNotContain(
            For(workspace.DiskChanged([new Uri(member).AbsoluteUri]), member).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.UnresolvedLintSource
        );
    }

    private const string ItemMapping = ":- clr_record(item, 'Shop.Item', item, [field('Units', int32)]).";
    private const string ItemContract = ":- clr_module('Stock').\n:- clr_export(stock/1, det, [out(value, record(item))]).";

    [Theory]
    [InlineData("stock.dpli")]
    [InlineData("models.dplmap")]
    public void ExcludedDeclarationsStayOutOfLooseSourceAnalysisAndKeepUnsavedText(string name)
    {
        var source = Source("stock.pl", "stock(item(1)).");
        var project = Configuration([source], PrologLanguageMode.Modern);
        var path = Source(name, name == "stock.dpli" ? ":- clr_module('Stock')." : ItemMapping);
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, project);
        workspace.StartProject();
        var uri = new Uri(path).AbsoluteUri;
        Assert.Empty(workspace.Update(new DocumentSnapshot(uri, "broken(.", 7)));
        var included = name == "stock.dpli" ? project with { Contracts = [path] } : project with { Mappings = [path] };
        var errors = For(workspace.ReplaceProject(included), path);
        Assert.Equal(7, errors.Version);
        Assert.NotEmpty(errors.Diagnostics);
        Assert.Empty(For(workspace.ReplaceProject(project), path).Diagnostics);
    }

    [Fact]
    public void OpenMappingOverridesDiskAndRefreshesContractAndSourceDiagnostics()
    {
        var source = Source("stock.pl", ":- module(stock, [stock/1]). stock(item(4)).");
        var contract = Source("stock.dpli", ItemContract);
        var mapping = Source("shop models.dplmap", ItemMapping);
        var project = Configuration([source], PrologLanguageMode.Modern) with { Contracts = [contract], Mappings = [mapping] };
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, project);
        var uri = new Uri(mapping).AbsoluteUri;
        var initial = workspace.StartProject();
        Assert.Equal(3, initial.Count);
        Assert.All(initial, publication => Assert.Empty(publication.Diagnostics));

        var renamed = workspace.Update(
            new DocumentSnapshot(uri, ItemMapping.Replace("item,", "product,", StringComparison.Ordinal), 1)
        );
        var error = Assert.Single(For(renamed, contract).Diagnostics)!;
        Assert.Equal("DPL2021", error["code"]!.GetValue<string>());
        Assert.Equal(1, error["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(
            ItemContract.Split('\n')[1].IndexOf("item", StringComparison.Ordinal),
            error["range"]!["start"]!["character"]!.GetValue<int>()
        );
        Assert.Null(For(renamed, contract).Version);
        Assert.Equal(1, For(renamed, mapping).Version);
        Assert.Equal("product", Assert.Single(workspace.Symbols(uri, hierarchical: true))!["name"]!.GetValue<string>());

        var changed = workspace.Update(
            new DocumentSnapshot(uri, ItemMapping.Replace("int32", "atom", StringComparison.Ordinal), 2)
        );
        Assert.Empty(For(changed, contract).Diagnostics);
        Assert.Contains(
            For(changed, source).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.ContractOutputTypeMismatch
        );
        File.Delete(mapping);
        Assert.Empty(workspace.DiskChanged([uri]));
        var closed = workspace.Close(uri);
        Assert.Equal(
            LintDiagnosticIds.UnresolvedLintSource,
            Assert.Single(For(closed, mapping).Diagnostics)!["code"]!.GetValue<string>()
        );
        Assert.Empty(For(closed, source).Diagnostics);
        File.WriteAllText(mapping, ItemMapping);
        Assert.Empty(For(workspace.DiskChanged([uri]), mapping).Diagnostics);
    }

    [Fact]
    public void MappingSetChangesRevalidateUnchangedContractAndClearRemovedDiagnostics()
    {
        var source = Source("stock.pl", "stock(item(1)).");
        var contract = Source("stock.dpli", ItemContract);
        var project = Configuration([source], PrologLanguageMode.Modern) with { Contracts = [contract] };
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, project);
        Assert.Equal("DPL2021", Assert.Single(For(workspace.StartProject(), contract).Diagnostics)!["code"]!.GetValue<string>());

        var mapping = Source("a.dplmap", ItemMapping);
        var valid = project with { Mappings = [mapping] };
        var added = workspace.AnalyzeSnapshot([], [], valid, CancellationToken.None);
        Assert.Empty(For(added, contract).Diagnostics);
        var duplicate = Source("b.dplmap", ItemMapping);
        var broken = valid with { Mappings = [duplicate, mapping] };
        var diagnostics = workspace.AnalyzeSnapshot([], [], broken, CancellationToken.None);
        Assert.Equal("DPL2020", Assert.Single(For(diagnostics, duplicate).Diagnostics)!["code"]!.GetValue<string>());
        Assert.DoesNotContain(diagnostics, publication => publication.Uri == new Uri(contract).AbsoluteUri);
        var repaired = workspace.AnalyzeSnapshot([], [], valid, CancellationToken.None);
        Assert.Empty(For(repaired, duplicate).Diagnostics);
        var removed = workspace.AnalyzeSnapshot([], [], project, CancellationToken.None);
        Assert.Equal("DPL2021", Assert.Single(For(removed, contract).Diagnostics)!["code"]!.GetValue<string>());
    }

    [Fact]
    public void CrossFileMappingErrorsUseTheReferringFileAndProjectMode()
    {
        var first = Source("a.dplmap", ":- clr_record(a, 'Shop.A', a, [field('Next', record(b))]).");
        const string reference = "/* 🛒 */ :- clr_record(b, 'Shop.B', b, [field('Next', record(a))]).";
        var second = Source("b.dplmap", "% comment\r\n" + reference);
        var project = Configuration([], PrologLanguageMode.Modern) with { Mappings = [first, second] };
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, project);
        var cycle = Assert.Single(For(workspace.StartProject(), second).Diagnostics)!;
        Assert.Equal("DPL2021", cycle["code"]!.GetValue<string>());
        Assert.Equal(1, cycle["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(reference.LastIndexOf('a'), cycle["range"]!["start"]!["character"]!.GetValue<int>());
        File.WriteAllText(second, ":- clr_record(b, 'Shop.B', b, [field('Units', int32)]).");
        Assert.Empty(For(workspace.DiskChanged([new Uri(second).AbsoluteUri]), second).Diagnostics);
        var strict = workspace.ReplaceProject(project with { Mode = PrologLanguageMode.StrictIso });
        Assert.Equal("DPL2022", Assert.Single(For(strict, first).Diagnostics)!["code"]!.GetValue<string>());
    }

    [Fact]
    public void ContractOverlayChangesWhichForeignPredicatesAreDefined()
    {
        var source = Source("stock.pl", "stock(Item, N) :- available(Item, N).");
        const string text =
            ":- clr_module('Stock'). :- clr_import('Shop.Stock', 'Available', available/2, [in(record(item)), out(integer)]).";
        var contract = Source("stock.dpli", text);
        var mapping = Source("models.dplmap", ItemMapping);
        var project = Configuration([source], PrologLanguageMode.Modern) with { Contracts = [contract], Mappings = [mapping] };
        var workspace = new DocumentWorkspace(PrologLanguageMode.Modern, project);
        Assert.All(workspace.StartProject(), publication => Assert.Empty(publication.Diagnostics));
        var uri = new Uri(contract).AbsoluteUri;
        var edited = workspace.Update(
            new DocumentSnapshot(uri, text.Replace("available/2", "other/2", StringComparison.Ordinal), 3)
        );
        Assert.Contains(
            For(edited, source).Diagnostics,
            item => item!["code"]!.GetValue<string>() == LintDiagnosticIds.UndefinedPredicate
        );
        var shadow = workspace.Update(new DocumentSnapshot(uri, text + "\n" + ItemMapping, 4));
        Assert.Equal("DPL2020", Assert.Single(For(shadow, contract).Diagnostics)!["code"]!.GetValue<string>());
        Assert.Equal(4, For(shadow, contract).Version);
        Assert.Empty(For(workspace.Close(uri), source).Diagnostics);
        File.Delete(contract);
        Assert.Equal(
            LintDiagnosticIds.UnresolvedLintSource,
            Assert.Single(For(workspace.DiskChanged([uri]), contract).Diagnostics)!["code"]!.GetValue<string>()
        );
        File.WriteAllText(contract, text);
        Assert.Empty(For(workspace.DiskChanged([uri]), contract).Diagnostics);
        var unpaired = workspace.ReplaceProject(project with { Sources = [] });
        Assert.Equal("DPL2001", Assert.Single(For(unpaired, contract).Diagnostics)!["code"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("nonsense", "", "")]
    [InlineData("modern", "unknown=true", "")]
    [InlineData("strict-iso", "double_quotes=string", "")]
    [InlineData("modern", "", "net9.0;net10.0")]
    public void InvalidProjectSettingsAreRejected(string mode, string flags, string frameworks)
    {
        var json = new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["DotPrologLanguageMode"] = mode,
                ["DotPrologFlags"] = flags,
                ["TargetFrameworks"] = frameworks,
                ["MSBuildProjectFullPath"] = Path.Combine(_directory, "test.dplproj"),
            },
            ["Items"] = new JsonObject
            {
                ["PrologCompile"] = new JsonArray(),
                ["PrologContract"] = new JsonArray(),
                ["PrologMapping"] = new JsonArray(),
            },
        };
        Assert.Throws<InvalidDataException>(() => ProjectConfiguration.Parse(json.ToJsonString()));
    }

    private ProjectConfiguration Configuration(string[] sources, PrologLanguageMode mode, DoubleQuotesMode? quotes = null) =>
        new(Path.Combine(_directory, "test.dplproj"), mode, new PrologFlagOverrides { DoubleQuotes = quotes }, sources, []);

    private string Source(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static DiagnosticPublication For(IReadOnlyList<DiagnosticPublication> publications, string path) =>
        Assert.Single(publications, item => item.Uri == new Uri(path).AbsoluteUri);

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
