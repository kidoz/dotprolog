using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using DotProlog.CodeGen.CSharp;
using DotProlog.CodeGen.IL;
using DotProlog.Compiler;
using DotProlog.Compiler.Cli;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed class IndexConformanceTests
{
    private static uint[] SelectedSeeds()
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_PROGRAM_SEED") is not { } seed)
            return IndexProgram.Seeds;
        return [uint.Parse(seed, NumberStyles.None, CultureInfo.InvariantCulture)];
    }

    private static CompiledProgramModel Compile(string source, PrologLanguageMode mode, bool indexed, int count)
    {
        var model = CompiledProgramBuilder.Compile(
            [("index.pl", source)],
            [],
            mode,
            PrologFlagOverrides.None,
            out var diagnostics,
            indexFirstArgument: indexed
        );
        Assert.Empty(diagnostics);
        Assert.NotNull(model);
        Assert.Equal(indexed ? count : 0, model.StaticIndexes.Count);
        return model;
    }

    [Theory]
    [InlineData("tag0", "changed", "got changed")]
    [InlineData("pair(X, X)", "pair(_, _)", "lost variable sharing")]
    [InlineData("pair(_, _)", "pair(X, X)", "merged distinct variables")]
    public void ModelRejectsCorruptedAnswers(string before, string after, string difference)
    {
        var program = Assert.Single(IndexProgram.Generate(0));
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        var source = program.Source(renamed: false).Replace(before, after, StringComparison.Ordinal);
        engine.ConsultOrThrow(source, "corrupted.pl");
        var error = Assert.Throws<InvalidOperationException>(() => program.CheckQuery(engine, "_", renamed: false, "negative"));
        Assert.Contains("read_index_0(_, Value, L, R) answer ", error.Message, StringComparison.Ordinal);
        Assert.Contains(difference, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void ManagedSolutionsMatchModel(PrologLanguageMode mode, bool indexed)
    {
        var programs = IndexProgram.Generate(SelectedSeeds());
        var token = TestContext.Current.CancellationToken;
        foreach (var renamed in new[] { false, true })
        {
            IndexProgram.Verify(programs, mode, indexed, renamed, "managed-vm", null, token);
            var source = string.Concat(programs.Select(p => p.Source(renamed)));
            var model = Compile(source, mode, indexed, programs.Length);
            LogtalkConformanceTests.WithDirectIl(
                model,
                install =>
                {
                    IndexProgram.Verify(programs, mode, indexed, renamed, "managed-il", install, token);
                    return true;
                }
            );
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratedCSharpMatchesModel(bool native)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS") == "1"
                && (!native || Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1"),
            "Enable compiled conformance tests and, for native execution, AOT tests."
        );
        var seeds = SelectedSeeds();
        var programs = IndexProgram.Generate(seeds);
        var root = Directory.CreateTempSubdirectory("dotprolog-index-");
        try
        {
            var path = Path.Combine(root.FullName, "Index.g.cs");
            var classes = new StringBuilder();
            var calls = new StringBuilder();
            var host = native ? "nativeaot" : "managed";
            var literals = seeds.Select(seed => seed.ToString(CultureInfo.InvariantCulture) + "u");
            calls.AppendLine($"var programs = IndexProgram.Generate({string.Join(", ", literals)});");
            List<string> markers = [];
            foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
            foreach (var renamed in new[] { false, true })
            {
                var source = string.Concat(programs.Select(p => p.Source(renamed)));
                var rename = renamed ? "true" : "false";
                var name = $"Generated{mode}{rename}";
                var generated = CompiledProgramEmitter.Generate([("index.pl", source)], name, [], mode, out var diagnostics);
                Assert.Empty(diagnostics);
                Assert.NotEmpty(generated);
                classes.AppendLine(generated);
                calls.AppendLine(
                    $"IndexProgram.Verify(programs, PrologLanguageMode.{mode}, true, {rename}, \"{host}-csharp\", {name}.Install);"
                );
                markers.Add($"index/{name}");
                calls.AppendLine($"global::System.Console.WriteLine(\"index/{name}\");");
            }

            var runner = $$"""
                // <auto-generated />
                #nullable enable
                using DotProlog.Runtime;
                namespace Integration.Tests;
                internal static class CompiledConformanceGenerated
                {
                    internal static int Run()
                    {
                        {{calls}}
                        return 0;
                    }
                    {{classes}}
                }
                """;
            await File.WriteAllTextAsync(path, runner, TestContext.Current.CancellationToken);
            var log = await LogtalkConformanceTests.RunCompiledRunnerAsync(root.FullName, path, native);
            Assert.Equal(
                markers,
                log.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("index/", StringComparison.Ordinal))
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public async Task NativeDirectIlMatchesModel(PrologLanguageMode mode, bool indexed)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1", "Enable NativeAOT tests.");
        var programs = IndexProgram.Generate(SelectedSeeds());
        foreach (var renamed in new[] { false, true })
        {
            var root = Directory.CreateTempSubdirectory("dotprolog-index-il-");
            try
            {
                var driver = new StringBuilder(
                    """
                    trace_answer(Tag, L, R) :-
                        (atom(Tag), var(L), var(R) ->
                            write(Tag), (L == R -> write(' shared') ; write(' distinct'))
                        ; write(invalid)), nl.
                    :- initialization(main).
                    main :-

                    """
                );
                var expected = new StringBuilder();
                foreach (var program in programs)
                    program.AppendTrace(driver, expected, renamed);
                driver.AppendLine("    true.");
                var source = string.Concat(programs.Select(p => p.Source(renamed))) + driver;
                var model = Compile(source, mode, indexed, programs.Length);
                using (var image = File.Create(Path.Combine(root.FullName, "PrologProgram.dll")))
                using (var pdb = File.Create(Path.Combine(root.FullName, "PrologProgram.pdb")))
                    IlAssemblyEmitter.WriteAssembly(model, "PrologProgram", image, pdbOutput: pdb);
                PublishingProject.Write(root.FullName);
                var (exit, log) = await ChildProcess.RunAsync(
                    "dotnet",
                    [
                        "publish",
                        "PrologProgram.csproj",
                        "-c",
                        "Release",
                        "-r",
                        RuntimeInformation.RuntimeIdentifier,
                        "-o",
                        "native",
                        "-nodereuse:false",
                        "--nologo",
                    ],
                    root.FullName
                );
                Assert.True(exit == 0, log);
                Assert.DoesNotContain("warning IL", log, StringComparison.Ordinal);
                var folder = Path.Combine(root.FullName, "native");
                Assert.Empty(Directory.GetFiles(folder, "*.dll"));
                var executable = Path.Combine(folder, OperatingSystem.IsWindows() ? "PrologProgram.exe" : "PrologProgram");
                var (code, trace) = await ChildProcess.RunAsync(executable, [], folder);
                Assert.True(code == 0, trace);
                Assert.Equal(expected.ToString(), trace.ReplaceLineEndings());
                IndexProgram.Record(programs, mode, IndexProgram.Route("nativeaot-il", indexed, renamed));
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }
    }
}
