using System.Runtime.Loader;
using DotProlog.CodeGen.IL;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class LogtalkConformanceTests
{
    [Fact]
    public void DirectIlChecksEachExpectationAndContinuesAfterFailures()
    {
        const string source = """
            test(iso_setup, true) :- {ready, current_prolog_flag(double_quotes, codes), current_prolog_flag(char_conversion, on)}.
            test(iso_wrong, true) :- {fail}.
            test(iso_choice, deterministic) :- {choice(_)}.
            test(iso_throw, true) :- {throw(unexpected)}.
            test(iso_after, ball(expected)) :- {throw(expected)}.
            """;
        const string support = """
            :- dynamic(ready/0).
            :- initialization(assertz(ready)).
            choice(a).
            choice(b).
            """;
        var root = Directory.CreateTempSubdirectory("dotprolog-iso-il-");
        try
        {
            var tests = LogtalkTestAdapter.ReadDeclarations(source, "fixture.lgt");
            var group = BuildCompiledGroup([.. tests], support, root.FullName);
            var results = ExecuteDirectIl(group, root.FullName, TestContext.Current.CancellationToken);
            Assert.Collection(
                results,
                Assert.Null,
                error => Assert.Contains("failed", error),
                error => Assert.Contains("choice point", error),
                error => Assert.Contains("unexpected", error),
                Assert.Null
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PinnedIsoCorpusExecutesThroughDirectIl()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to run the pinned independent suite through direct IL."
        );

        await RunPinnedIsoCorpusAsync(
            Environment.GetEnvironmentVariable(CaseVariable),
            Environment.GetEnvironmentVariable("DOTPROLOG_LOGTALK_IL_REPORT_PATH"),
            TestContext.Current.CancellationToken,
            directIl: ExecuteDirectIl
        );
    }

    /// <summary>Managed test host for the emitted assembly of one independent ISO fixture.</summary>
    private static IReadOnlyList<string?> ExecuteDirectIl(
        CompiledConformanceSourceGenerator.SourceGroup group,
        string filesRoot,
        CancellationToken cancellationToken
    )
    {
        var adapter = AdapterSupport(filesRoot) + "\n" + LogtalkTestAdapter.AdditionalSupport;
        var flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes };
        // As in the generated C# suite, only the harness may define reserved helper names.
        var model = CompiledProgramBuilder.Compile(
            [
                .. group
                    .AllSources(adapter)
                    .Select(unit => (unit.Name, CompiledConformanceSourceGenerator.WithFinalLayout(unit.Text))),
            ],
            [],
            PrologLanguageMode.StrictIso,
            flags,
            out var diagnostics,
            indexFirstArgument: true,
            allowReservedSourceNames: true
        );
        if (model is null)
        {
            throw new InvalidOperationException($"{group.SourcePath}: {string.Join("; ", diagnostics)}");
        }

        return WithDirectIl<IReadOnlyList<string?>>(
            model,
            install =>
            {
                using var engine = new PrologEngine(PrologLanguageMode.StrictIso, flags)
                {
                    Input = TextReader.Null,
                    Output = TextWriter.Null,
                };
                engine.Machine.CancellationToken = cancellationToken;
                RequireStrictIso(engine);
                AllowAdapterExecution(engine);
                if (engine.RunInitializers(install(engine)) != RunResult.Success)
                {
                    throw new InvalidOperationException($"{group.SourcePath}: direct IL initialization failed.");
                }

                var failures = new List<string?>(group.CasePredicates.Count);
                foreach (var (name, test) in group.CasePredicates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    failures.Add(CheckCase(engine, name, test.OutcomeKind == "deterministic", compiled: true));
                }

                return failures;
            }
        );
    }

    internal static T WithDirectIl<T>(
        CompiledProgramModel model,
        Func<Func<PrologEngine, int[]>, T> run,
        bool fuseBlocks = true,
        bool linearVariableFallback = true
    )
    {
        using var image = new MemoryStream();
        IlAssemblyEmitter.WriteAssembly(model, "IsoFixture", image, fuseBlocks, linearVariableFallback);
        image.Position = 0;
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(image);
            var program = assembly.GetType(IlAssemblyEmitter.ProgramTypeName, throwOnError: true)!;
            var install = program.GetMethod("Install")!.CreateDelegate<Func<PrologEngine, int[]>>();
            return run(install);
        }
        finally
        {
            context.Unload();
        }
    }
}
