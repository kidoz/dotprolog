using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

public sealed class ClrDiscoveryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("clr references # ");
    private readonly ProjectConfiguration _project;
    private readonly string _uri;

    public ClrDiscoveryTests()
    {
        var path = Path.Combine(_root.FullName, "App.dplproj");
        var source = Path.Combine(_root.FullName, "app.pl");
        var contract = Path.Combine(_root.FullName, "app.dpli");
        var manifest = Path.Combine(_root.FullName, "DotProlog.references.json");
        var dll = typeof(ExampleProvider).Assembly.Location;
        var stamp = File.GetLastWriteTimeUtc(dll).Ticks;
        File.WriteAllText(path, "<Project />");
        File.WriteAllText(source, "run :- total(1, X), missing(X, _).");
        File.WriteAllText(
            contract,
            ":- clr_module('Rules').\n:- clr_import('DotProlog.LanguageServer.Tests.ExampleProvider', 'Total', total/2, [in(int32),out(decimal)])."
        );
        File.WriteAllText(
            manifest,
            new JsonObject
            {
                ["version"] = 1,
                ["project"] = path,
                ["configuration"] = "Debug",
                ["framework"] = "net10.0",
                ["inputs"] = new JsonObject(),
                ["references"] = new JsonArray(
                    new JsonObject
                    {
                        ["path"] = dll,
                        ["implementation"] = dll,
                        ["stamp"] = stamp,
                        ["implementationStamp"] = stamp,
                        ["provider"] = ThisFile(),
                        ["framework"] = false,
                    }
                ),
            }.ToJsonString()
        );
        _project = new ProjectConfiguration(path, PrologLanguageMode.Modern, PrologFlagOverrides.None, [source], [contract])
        {
            Manifest = manifest,
            Configuration = "Debug",
            Framework = "net10.0",
            DefaultItems = true,
        };
        _uri = new Uri(source).AbsoluteUri;
    }

    private static string ThisFile([CallerFilePath] string file = "") => file;

    [Fact]
    public void DiscoveryPreservesOverloadsAndBothPreviewsWithoutExecutingCode()
    {
        var workspace = new DocumentWorkspace(_project.Mode, _project);
        workspace.StartProject();
        var rows = workspace.ClrMethods(_uri, "ExampleProvider.Total", false, false, false, "", "", "", []).AsArray();
        Assert.Equal(2, rows.Count);
        var selected = rows[0]!;
        Assert.EndsWith("Total(System.Int32)", selected["identity"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("int32", selected["types"]![0]![0]!.GetValue<string>());
        Assert.Equal("integer", rows[1]!["types"]![0]![0]!.GetValue<string>());
        foreach (var build in new[] { true, false })
        {
            var preview = workspace.ClrMethods(
                _uri,
                selected["identity"]!.GetValue<string>(),
                build,
                false,
                true,
                selected["assembly"]!.GetValue<string>(),
                "System.Decimal",
                "calculate",
                ["int32", "decimal"]
            );
            Assert.Contains(
                build ? "Predicate=\"calculate\"" : "calculate/2, [in(int32), out(decimal)]",
                preview["text"]!.GetValue<string>(),
                StringComparison.Ordinal
            );
        }
        workspace.Update(new DocumentSnapshot(_uri, "run :- total(1, X), missing(X, _).", 1));
        var action = Assert.Single(workspace.CodeActions(_uri, 0, 21, 0, 21));
        Assert.Equal("dotprolog.importClrMethod", action!["command"]!["command"]!.GetValue<string>());
        Assert.Empty(workspace.CodeActions(_uri, 0, 8, 0, 8));
        Assert.Empty(workspace.Implementation(_uri, 0, 21));
        workspace.Update(new DocumentSnapshot(_uri, "run :- total(1), total(1, X, extra).", 2));
        Assert.DoesNotContain(workspace.CodeActions(_uri, 0, 8, 0, 8), action => action!["command"] is not null);
        Assert.Empty(workspace.CodeActions(_uri, 0, 19, 0, 19));
        workspace.Update(new DocumentSnapshot(_uri, "run :- total(1, X), missing(X, _).", 3));
        File.Delete(_project.Manifest);
        Assert.Throws<AnalysisRequestException>(() => workspace.ClrMethods(_uri, "Total", false, false, false, "", "", "", []));
        Assert.Empty(workspace.Implementation(_uri, 0, 8));
        Assert.Single(workspace.Definition(_uri, 0, 8, false));
    }

    [Fact]
    public void BrokenManifestLeavesContractDefinitionsUsable()
    {
        File.WriteAllText(_project.Manifest, "{ invalid");
        var workspace = new DocumentWorkspace(_project.Mode, _project);
        workspace.StartProject();
        Assert.Empty(workspace.Implementation(_uri, 0, 8));
        Assert.Single(workspace.Definition(_uri, 0, 8, false));
    }

    public void Dispose() => _root.Delete(true);
}
