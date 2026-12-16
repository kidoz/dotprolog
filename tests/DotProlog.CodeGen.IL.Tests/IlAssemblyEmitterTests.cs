using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.IL.Tests;

public sealed class IlAssemblyEmitterTests
{
    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void CompiledAndConsultedCallsPreserveFloatInputLimits(PrologLanguageMode mode)
    {
        const string program =
            """
                convert :- number_chars(_, "-2.0e500").
                check :- catch(consulted, error(representation_error(min_float), _), C = yes), C == yes.
                """ + "\n";
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        engine.ConsultOrThrow("consulted :- convert.\n", "client.pl");
        Assert.Single(engine.Query("check").Solutions());
    }

    [Fact]
    public void ModernMetaReplacementsReceiveDataThroughQualifiedAndRuntimeCalls()
    {
        const PrologLanguageMode mode = PrologLanguageMode.Modern;
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "modern_meta_replacements.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("modern_meta_replacements:verify").Prove());
    }

    [Fact]
    public void StrictIsoResolvesImportedCaretAndPreservesExistentialGoals()
    {
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_caret.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("caller:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ForwardReexportsPreserveMetaCallsAndProvenance(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_reexports.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("reexport_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void LibraryNamesRespectLocalDefinitionsAndImports(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_library_names.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("verify_library_names").Prove());
        if (mode == PrologLanguageMode.Modern)
        {
            Assert.True(engine.Query("list_observer:verify").Prove());
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void GrammarPreparationAndExpansionPreserveOrderAndContext(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_grammar_preparation.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        var dialect = mode == PrologLanguageMode.Modern ? "modern" : "strict";
        Assert.True(engine.Query($"grammar_client:verify({dialect})").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesRequireTheDefiningModule(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_updates.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("verify_updates").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesFollowBodyOrder(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_clauses.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("series_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesExtendInstalledMultifileProcedures(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_clauses.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        engine.ConsultOrThrow(
            """
            :- body(series).
            :- multifile([step_value/1, first_only/1]).
            step_value(later).
            first_only(later).
            :- end_body(series).
            """ + "\n",
            "later.pl"
        );
        Assert.True(engine.Query("findall(V, series_client:step_value(V), [old,rule,middle,later])").Prove());
        Assert.True(engine.Query("findall(V, series:first_only(V), [head])").Prove());
        Assert.True(engine.Query("findall(V, clause(series:step_value(V),true), [old,middle,later])").Prove());
        engine.ConsultOrThrow(":- body(series). :- multifile(step_value/1). step_value(end). :- end_body(series).\n", "end.pl");
        Assert.True(engine.Query("findall(V, series:step_value(V), [old,rule,middle,later,end])").Prove());
        Assert.True(
            engine.Query("catch((step_value(_), fail), error(existence_error(procedure,step_value/1), _), true)").Prove()
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleContextFollowsTheCallingModule(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_context.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        var output = new StringWriter();
        engine.Output = output;
        engine.Input = new StringReader("x joins \"ok\". x. 1_2. 1r2.\n");
        Assert.True(engine.Query("context_client:verify").Prove());
        Assert.Equal(
            "y joins ok\ny joins ok\ny joins ok\ny joins ok\njoins(y,ok)\ny joins ok\njoins(y,ok)\n",
            output.ToString().ReplaceLineEndings("\n")
        );
        Assert.True(
            engine
                .Query(
                    mode == PrologLanguageMode.StrictIso
                        ? "catch((context_source:read_term(_, []), fail), error(syntax_error(_), _), true), "
                            + "catch((context_source:read_term(_, []), fail), error(syntax_error(_), _), true)"
                        : "context_source:read_term(12, []), context_source:read_term(1r2, [])"
                )
                .Prove()
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleRetrievalDistinguishesUserAtomsFromModuleKeys(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_retrieval.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("retrieval_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DeclaredPostfixOperatorWinsOverRationalSyntax(PrologLanguageMode mode)
    {
        const string program = ":- op(200, xf, r3). compiled(1r3).\n";
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        engine.ConsultOrThrow("consulted(X) :- compiled(X).\n", "client.pl");
        Assert.True(engine.Query("consulted(r3(1))").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleVisibilityIsStableAcrossDatabaseChanges(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_visibility.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("catch((item(_), fail), error(existence_error(procedure,item/1), _), true)").Prove());
        Assert.True(engine.Query("visibility_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleUpdateErrorsPreserveTheDatabase(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_errors.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("error_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleConversionPreservesDelayedGoalsAndCuts(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_conversion.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("route_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleControlsPreserveContextAcrossExceptions(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_controls.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("control_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleMetaArgumentsKeepTheirCallingContext(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_meta.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("meta_client:verify").Prove());
        engine.ConsultOrThrow(":- body(user). :- import(meta_bridge). :- end_body(user).\n", "import.pl");
        engine.ConsultOrThrow("later(G, R) :- meta_seen(G, R). fixed(R) :- meta_seen(task, R).\n", "later.pl");
        Assert.True(engine.Query("later(task, A), A == user:task, fixed(B), B == user:task").Prove());
        Assert.True(engine.Query("later(meta_owner:task, A), A == meta_owner:task").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleExecutionUsesVisibleProceduresAndModuleFlags(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_execution.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("findall(X, exec_user(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, user:exec_pick(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, exec_pick(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, (G = exec_pick(X), call(G)), [first,second])").Prove());
        Assert.True(engine.Query("exec_client:verify").Prove());
        engine.ConsultOrThrow(
            """
            :- module(future). :- export(future_pick/1). :- end_module(future).
            :- body(future). future_pick(a). future_pick(b). :- end_body(future).
            :- body(exec_late). :- import(future, future_pick/1). :- end_body(exec_late).
            """ + "\n",
            "future.pl"
        );
        Assert.True(engine.Query("findall(X, exec_late:read_later(X), [a,b])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void AssertedRuleBodyContextFollowsTheClauseQualifier(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_assertions.pl"));
        using var compiled = new LoadedProgram(program, mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);
        Assert.True(engine.Query("caller:verify").Prove());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompiledDispatchObservesCancellation(bool fuseBlocks)
    {
        using var image = new MemoryStream();
        Assert.Empty(IlAssemblyEmitter.Emit([("loop.pl", "loop :- loop.")], "Cancellation", image, fuseBlocks));
        var context = new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true);
        try
        {
            image.Position = 0;
            var install = context
                .LoadFromStream(image)
                .GetType(IlAssemblyEmitter.ProgramTypeName)!
                .GetMethod("Install")!
                .CreateDelegate<Func<PrologEngine, int[]>>();
            using var engine = new PrologEngine();
            install(engine);
            using var cancellation = new CancellationTokenSource();
            engine.Machine.CancellationToken = cancellation.Token;
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));
            Assert.Throws<OperationCanceledException>(() => engine.Query("loop").Prove());
            Assert.False(engine.Machine.IsRunning);
        }
        finally
        {
            context.Unload();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PortablePdbPreservesDocumentsSequencePointsAndDeterminism(bool fuseBlocks)
    {
        (string Name, string Text)[] sources = [("first.pl", "p(a).\nq(X) :- p(X),\n    p(X).\n"), ("second.pl", "r(b).\n")];
        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        Assert.Empty(IlAssemblyEmitter.Emit(sources, "DebugTest", assembly, fuseBlocks, pdbOutput: symbols));
        using var secondAssembly = new MemoryStream();
        using var secondSymbols = new MemoryStream();
        Assert.Empty(IlAssemblyEmitter.Emit(sources, "DebugTest", secondAssembly, fuseBlocks, pdbOutput: secondSymbols));
        Assert.Equal(assembly.ToArray(), secondAssembly.ToArray());
        Assert.Equal(symbols.ToArray(), secondSymbols.ToArray());

        assembly.Position = 0;
        using var pe = new PEReader(assembly);
        var debugEntries = pe.ReadDebugDirectory();
        Assert.Contains(debugEntries, entry => entry.Type == DebugDirectoryEntryType.Reproducible);
        var codeViewEntry = Assert.Single(debugEntries, entry => entry.Type == DebugDirectoryEntryType.CodeView);
        Assert.Equal("DebugTest.pdb", pe.ReadCodeViewDebugDirectoryData(codeViewEntry).Path);

        using var provider = MetadataReaderProvider.FromPortablePdbImage(
            System.Collections.Immutable.ImmutableArray.Create(symbols.ToArray())
        );
        var reader = provider.GetMetadataReader();
        Assert.Equal(pe.GetMetadataReader().MethodDefinitions.Count, reader.MethodDebugInformation.Count);
        Assert.Equal(
            ["first.pl", "second.pl"],
            reader.Documents.Select(handle => reader.GetString(reader.GetDocument(handle).Name)).Order(StringComparer.Ordinal)
        );
        var points = reader
            .MethodDebugInformation.SelectMany(handle => reader.GetMethodDebugInformation(handle).GetSequencePoints())
            .ToArray();
        Assert.Contains(
            points,
            point => point.StartLine == 2 && reader.GetString(reader.GetDocument(point.Document).Name) == "first.pl"
        );
        Assert.Contains(
            points,
            point => point.StartLine == 1 && reader.GetString(reader.GetDocument(point.Document).Name) == "second.pl"
        );
        Assert.All(points, point => Assert.True(point.Offset >= 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PortablePdbPreservesNestedIncludeDocumentsThroughLowering(bool fuseBlocks)
    {
        var directory = Path.Combine(Path.GetTempPath(), "dotprolog-pdb-includes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var root = Path.Combine(directory, "root.pl");
            var first = Path.Combine(directory, "first.pl");
            var nested = Path.Combine(directory, "nested.pl");
            const string source = """
                :- module(root, [p/1, word/3]).
                :- include('first.pl').
                root_only.
                :- initialization(p(a)).
                """;
            File.WriteAllText(root, source);
            File.WriteAllText(first, "p(a).\n:- include('nested.pl').\n");
            File.WriteAllText(nested, new string('\n', 100) + "p(b).\nword --> [hello].\n:- initialization(p(b)).\n");
            using var assembly = new MemoryStream();
            using var symbols = new MemoryStream();
            Assert.Empty(IlAssemblyEmitter.Emit([(root, source)], "Includes", assembly, fuseBlocks, pdbOutput: symbols));
            using var provider = MetadataReaderProvider.FromPortablePdbImage(
                System.Collections.Immutable.ImmutableArray.Create(symbols.ToArray())
            );
            var reader = provider.GetMetadataReader();
            Assert.Equal(
                new[] { root, first, nested }.Order(StringComparer.Ordinal),
                reader.Documents.Select(handle => reader.GetString(reader.GetDocument(handle).Name)).Order(StringComparer.Ordinal)
            );
            // Enumerating every point also validates the encoding of included spans beyond the
            // length of the parent source, including translated DCGs and initialization goals.
            var points = reader
                .MethodDebugInformation.SelectMany(handle => reader.GetMethodDebugInformation(handle).GetSequencePoints())
                .Select(point => (Document: reader.GetString(reader.GetDocument(point.Document).Name), Point: point))
                .ToArray();
            Assert.Contains(points, item => item.Document == root && item.Point.StartLine == 3);
            Assert.Contains(points, item => item.Document == root && item.Point.StartLine == 4);
            Assert.Contains(points, item => item.Document == first && item.Point.StartLine == 1);
            Assert.Contains(points, item => item.Document == nested && item.Point.StartLine == 101);
            Assert.Contains(points, item => item.Document == nested && item.Point.StartLine == 102);
            Assert.Contains(points, item => item.Document == nested && item.Point.StartLine == 103);
            Assert.All(points, item => Assert.False(item.Point.IsHidden));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PrefixPriorityClashStopsIlGeneration()
    {
        using var output = new MemoryStream();
        var diagnostics = IlAssemblyEmitter.Emit([("prefix.pl", "bad(X) :- X = \\+ ;(a,b).\n")], "Prefix", output);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DPL0004", diagnostic.Id);
        Assert.Equal(15, diagnostic.Span.Column);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void DeepSourceReturnsPositionedDiagnosticsWithoutAnAssembly()
    {
        using var output = new MemoryStream();
        var source = new string('(', 20_000) + "a" + new string(')', 20_000) + ".";
        var diagnostics = IlAssemblyEmitter.Emit([("deep.pl", source)], "Deep", output);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DPL0012", diagnostic.Id);
        Assert.Equal("deep.pl", diagnostic.FileName);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void ContentHashPreservesBlobSlicesAndOrder()
    {
        byte[] expected = [0, 1, 127, 128, 255, 2];
        var storage = new BlobBuilder(256);
        storage.WriteBytes(0xcc, 7);
        var first = storage.ReserveBytes(3);
        new BlobWriter(first).WriteBytes(expected, 0, 3);
        storage.WriteBytes(0xdd, 5);
        var empty = storage.ReserveBytes(0);
        var last = storage.ReserveBytes(3);
        new BlobWriter(last).WriteBytes(expected, 3, 3);
        storage.WriteBytes(0xee, 11);
        Assert.True(first.GetBytes().Offset > 0);
        var expectedId = BlobContentId.FromHash(SHA256.HashData(expected));
        Assert.Equal(expectedId, IlAssemblyEmitter.HashContent([first, empty, last]));
        Assert.NotEqual(expectedId, IlAssemblyEmitter.HashContent([last, first]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4097)]
    public void ContentHashMatchesFlattenedBuilderBytes(int length)
    {
        var content = new BlobBuilder(16);
        for (var i = 0; i < length; i++)
        {
            content.WriteByte((byte)(i % 256));
        }
        var expected = BlobContentId.FromHash(SHA256.HashData(content.ToArray()));
        Assert.Equal(expected, IlAssemblyEmitter.HashContent(content.GetBlobs()));
        if (length == 0)
        {
            Assert.Equal(expected, IlAssemblyEmitter.HashContent([]));
        }
    }

    [Fact]
    public void SignatureLookupUsesOnlyItsSpanAndOwnsCachedParameters()
    {
        var metadata = new IlMetadata();
        Type[] scratch = [typeof(string), typeof(int), typeof(bool), typeof(object)];
        var method = metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), scratch.AsSpan(1, 2));
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int), typeof(bool)));
        scratch[0] = typeof(nint);
        scratch[^1] = typeof(int[]);
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), scratch.AsSpan(1, 2)));
        scratch[1] = typeof(string);
        Assert.NotEqual(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), scratch.AsSpan(1, 2)));
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int), typeof(bool)));
        var noParameters = metadata.Method(typeof(CompiledProgram), "M", true, typeof(int));
        Assert.Equal(noParameters, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), scratch.AsSpan(2, 0)));
        Assert.NotEqual(method, noParameters);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(4096)]
    [InlineData(8192)]
    public void ChunkedIdentityHashPreservesUtf8AcrossBoundaries(int capacity)
    {
        var identity = new StringBuilder(capacity);
        identity.Append('a', capacity - 1).Append('\ud83d').Append('\ude00');
        identity.Append("中\0é\ud800x\udc00").Append('界', 5000).Append('\ud800');
        var chunks = identity.GetChunks();
        Assert.True(chunks.MoveNext());
        Assert.Equal('\ud83d', chunks.Current.Span[^1]);
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString()));
        List<ReadOnlyMemory<char>> parts = [];
        foreach (var chunk in identity.GetChunks())
        {
            parts.Add(chunk);
        }
        Assert.Equal(new Guid(expected.AsSpan(0, 16)), IlAssemblyEmitter.HashIdentity(parts));
    }

    [Fact]
    public void EmptyIdentityHashMatchesSha256()
    {
        var expected = SHA256.HashData([]);
        Assert.Equal(new Guid(expected.AsSpan(0, 16)), IlAssemblyEmitter.HashIdentity([]));
    }

    [Fact]
    public void SignatureCachePreservesEncodingAndBuilderOwnership()
    {
        var first = new IlMetadata();
        first.Builder.AddModule(0, default, default, default, default);
        first.TypeReference(typeof(CompiledProgram));
        var firstSignature = first.Signature(false, typeof(void), typeof(BytecodeProgram));
        Assert.Equal(firstSignature, first.Signature(false, typeof(void), typeof(BytecodeProgram)));

        var second = new IlMetadata();
        second.Builder.AddModule(0, default, default, default, default);
        var secondSignature = second.Signature(false, typeof(void), typeof(BytecodeProgram));
        Assert.Equal(secondSignature, second.Signature(false, typeof(void), typeof(BytecodeProgram)));
        // The referenced type has a different row in each builder, so its encoded token differs.
        Assert.Equal(["0001011209"], ReadSignatures(first, firstSignature));

        Type[] parameters = [typeof(int[]).MakeByRefType()];
        var byReference = second.Signature(true, typeof(bool), parameters);
        parameters[0] = typeof(int[][]);
        var jaggedArray = second.Signature(true, typeof(bool), parameters);
        Assert.Equal(byReference, second.Signature(true, typeof(bool), typeof(int[]).MakeByRefType()));
        Assert.Equal(
            ["0001011205", "200102101D08", "2001021D1D08"],
            ReadSignatures(second, secondSignature, byReference, jaggedArray)
        );
    }

    private static string[] ReadSignatures(IlMetadata metadata, params BlobHandle[] signatures)
    {
        var blob = new BlobBuilder();
        new MetadataRootBuilder(metadata.Builder).Serialize(blob, methodBodyStreamRva: 0, mappedFieldDataStreamRva: 0);
        using var provider = MetadataReaderProvider.FromMetadataImage(blob.ToImmutableArray());
        var reader = provider.GetMetadataReader();
        return signatures.Select(signature => Convert.ToHexString(reader.GetBlobBytes(signature))).ToArray();
    }

    [Fact]
    public void MethodReferenceIdentityPreservesOwnerNameAndFullSignature()
    {
        var metadata = new IlMetadata();
        var method = metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int), typeof(bool));
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int), typeof(bool)));
        // Metadata distinguishes all these shapes, including overloads that C# itself forbids.
        MemberReferenceHandle[] distinct =
        [
            method,
            metadata.Method(typeof(BytecodeProgram), "M", true, typeof(int), typeof(int), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "N", true, typeof(int), typeof(int), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "M", false, typeof(int), typeof(int), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "M", true, typeof(bool), typeof(int), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(bool), typeof(int)),
            metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int).MakeByRefType(), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int[]), typeof(bool)),
            metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int)),
        ];
        Assert.Equal(distinct.Length, distinct.Distinct().Count());
        // Parameter arrays are caller-owned and may be reused or mutated after a lookup.
        Type[] parameters = [typeof(int), typeof(bool)];
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), parameters));
        parameters[0] = typeof(string);
        Assert.DoesNotContain(metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), parameters), distinct);
        Assert.Equal(method, metadata.Method(typeof(CompiledProgram), "M", true, typeof(int), typeof(int), typeof(bool)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmittedAssemblyContainsNoDuplicateMemberReferences(bool fused)
    {
        using var output = new MemoryStream();
        Assert.Empty(
            IlAssemblyEmitter.Emit([("test.pl", "p(a). p(b). q(X) :- p(X), p(X).")], "MetadataTest", output, fuseBlocks: fused)
        );
        output.Position = 0;
        using var pe = new PEReader(output);
        var metadata = pe.GetMetadataReader();
        var identities = metadata
            .MemberReferences.Select(handle =>
            {
                var member = metadata.GetMemberReference(handle);
                return (
                    member.Parent,
                    metadata.GetString(member.Name),
                    Convert.ToHexString(metadata.GetBlobBytes(member.Signature))
                );
            })
            .ToArray();
        Assert.NotEmpty(identities);
        Assert.Equal(identities.Length, identities.Distinct().Count());
    }

    [Theory]
    [InlineData(
        "p(a,1). p(_,2). p(b,3). p(a,4).",
        "findall(V,p(a,V),[1,2,4]), findall(V,p(b,V),[2,3]), findall(V,p(c,V),[2]), findall(V,p(_,V),[1,2,3,4])"
    )]
    [InlineData("p(a). p(b).", "\\+ p(c), X=b, p(X)")]
    [InlineData("p(1,int). p(1.0,float).", "findall(V,p(1,V),[int]), findall(V,p(1.0,V),[float])")]
    [InlineData(
        "p([],empty). p([_|_],list). p(f(_),f). p(f(_,_),ff). p(atom,atom).",
        "p([],empty), p([a],list), p(f(a),f), p(f(a,b),ff), p(atom,atom), \\+ p(g(a),_)"
    )]
    [InlineData("p(\"a\",string). p(a,atom).", "atom_string(a,S), findall(V,p(S,V),[string]), findall(V,p(a,V),[atom])", true)]
    [InlineData(
        "p(115292150460684697600,big). p(1r3,rational). p(a,atom).",
        "findall(V,p(115292150460684697600,V),[big]), findall(V,p(1r3,V),[rational])"
    )]
    [InlineData(
        "p(a,1) :- !. p(a,2). p(b,3).",
        "findall(V,p(a,V),[1]), findall(V,p(b,V),[3]), findall(V,(p(a,V);V=outer),[1,outer])"
    )]
    [InlineData("p(f(a),a,a). p(f(b),b,b).", "findall(X,p(f(X),X,b),[b])")]
    [InlineData("p(a) :- throw(ball). p(b).", "catch(p(a),ball,true), p(b)")]
    [InlineData(
        "p(a,T) :- b_setval(g,changed), setarg(1,T,changed), fail. p(b,T) :- arg(1,T,old), b_getval(g,old).",
        "b_setval(g,old), T=t(old), p(_,T), arg(1,T,old), b_getval(g,old)"
    )]
    [InlineData(
        "p(a). p(b). choose(X) :- (p(X) *-> true; X=else).",
        "findall(X,choose(X),[a,b]), findall(X,(choose(X);X=outer),[a,b,outer])"
    )]
    public void IndexedAndLinearIlPreserveClauseSelection(string source, string goal, bool strings = false)
    {
        var flags = strings ? new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.String } : PrologFlagOverrides.None;
        using (var table = new LoadedProgram(source, overrides: flags, linearVariableFallback: false))
        {
            using var engine = new PrologEngine(PrologLanguageMode.Modern, flags);
            table.Install(engine);
            Assert.True(engine.Query(goal).Prove());
        }
        foreach (var indexed in new[] { false, true })
        {
            foreach (var fused in new[] { false, true })
            {
                using var compiled = new LoadedProgram(source, overrides: flags, fuseBlocks: fused, indexFirstArgument: indexed);
                using var engine = new PrologEngine(PrologLanguageMode.Modern, flags);
                // Relocation must not rely on the compiling engine's symbol or table IDs.
                engine.ConsultOrThrow("unrelated(z). unrelated(y). extra(q(r)).", "existing.pl");
                compiled.Install(engine);
                Assert.True(engine.Query(goal).Prove());
            }
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(3)]
    public void LargeInstalledIndexesMergeRepeatedAnswersAndWildcards(int distinct)
    {
        var ordinals = Enumerable.Range(0, 64);
        var source = string.Join(" ", ordinals.Select(i => i % 17 == 0 ? $"p(_,{i})." : $"p({i % distinct},{i})."));
        using var compiled = new LoadedProgram(source, indexFirstArgument: true, linearVariableFallback: false);
        using var engine = new PrologEngine();
        compiled.Install(engine);
        foreach (var key in new[] { 0, 1, distinct })
        {
            var expected = string.Join(",", ordinals.Where(i => i % 17 == 0 || i % distinct == key));
            Assert.True(engine.Query($"findall(V,p({key},V),[{expected}])").Prove());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexedDeterministicCallRunsCleanupBeforeReturning(bool fused)
    {
        using var compiled = new LoadedProgram("p(a). p(b). p(c).", fuseBlocks: fused);
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.Query("setup_call_cleanup(true,p(b),Done=yes), Done==yes").Prove());
        Assert.True(
            engine
                .Query(
                    "findall(X-D,(setup_call_cleanup(true,p(X),Done=yes),(var(Done)->D=pending;D=Done)),[a-pending,b-pending,c-yes])"
                )
                .Prove()
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompiledCutRunsDeferredCleanup(bool fused)
    {
        using var compiled = new LoadedProgram(
            "p(a). p(b). commit :- setup_call_cleanup(true, p(_), nb_setval(cut_done, yes)), !.",
            fuseBlocks: fused
        );
        using var engine = new PrologEngine();
        compiled.Install(engine);

        Assert.True(engine.Query("nb_setval(cut_done, no), commit, nb_getval(cut_done, yes)").Prove());
        Assert.True(engine.Query("nb_current(cut_done, yes)").Prove());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompiledCutCleanupSharesCallerVariables(bool fused)
    {
        using var compiled = new LoadedProgram(
            "p(a). p(b). commit(Y) :- call_cleanup(p(_), Y = done), !. "
                + "late(Y) :- call_cleanup(p(_), write(Y)), Y = done, !.",
            fuseBlocks: fused
        );
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        compiled.Install(engine);

        Assert.True(engine.Query("commit(Y), Y == done").Prove());
        Assert.True(engine.Query("late(done)").Prove());
        Assert.Equal("done", output.ToString());
        Assert.True(engine.Query("freeze(Y, Z = woke), call_cleanup(p(_), Y = done), !, Z == woke").Prove());
    }

    [Fact]
    public void IndexedPreparationUsesTheSourcePositionSnapshot()
    {
        using var compiled = new LoadedProgram(
            "p(a). p(b). :- findall(X,p(X),L), write(L). p(c). :- findall(X,p(X),L), write(L)."
        );
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        compiled.Install(engine);
        Assert.Equal("[a,b][a,b,c]", output.ToString());
        Assert.True(engine.Query("findall(X,p(X),[a,b,c])").Prove());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EarlierInstallationImagesRemainReadable(int version)
    {
        using var engine = new PrologEngine();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(InstallationImage.Magic);
            writer.Write(version);
            writer.Write((int)PrologLanguageMode.Modern);
            writer.Write((int)engine.Program.InitialDoubleQuotes);
            // Version two added the static-index count before the module section.
            var sections = version == 1 ? 9 : 10;
            for (var i = 0; i < sections; i++)
            {
                writer.Write(0);
            }
        }
        var image = Convert.ToBase64String(stream.ToArray());
        Assert.Empty(IlProgramHost.Install(engine, image, []));
        Assert.Equal(0, IlProgramHost.Run(image, []));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("p(a).", 0)]
    [InlineData(":- initialization(true).", 0)]
    [InlineData(":- initialization(fail). :- initialization(halt(42)).", 1)]
    [InlineData(":- initialization(halt(7)). :- initialization(fail).", 7)]
    [InlineData(":- initialization(throw(problem)).", 70)]
    [InlineData(":- throw(problem).", 70)]
    public void EntryPointReturnsInitializationStatus(string source, int expected)
    {
        using var compiled = new LoadedProgram(source);
        Assert.Equal(expected, compiled.Run());
    }

    [Fact]
    public void ImmediateDirectiveHaltStopsDirectIlStartup()
    {
        using var compiled = new LoadedProgram(":- halt(7). :- initialization(halt(9)).");

        Assert.Equal(7, compiled.Run());
    }

    [Fact]
    public void DirectIlStartupDrainsRuntimeConsultGoals()
    {
        var directory = Directory.CreateTempSubdirectory("dotprolog-il-consult-").FullName;
        try
        {
            var dependency = Path.Combine(directory, "dependency.pl");
            File.WriteAllText(dependency, ":- initialization(halt(11)).");
            using var compiled = new LoadedProgram($":- initialization(consult('{QuotedAtomText(dependency)}')).");

            Assert.Equal(11, compiled.Run());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DirectIlRunsMainAfterOtherUnitsInitialize()
    {
        using var compiled = new LoadedProgram([
            ("first.pl", ":- initialization((initialized -> halt(0) ; halt(9)), main)."),
            ("second.pl", ":- initialization(assertz(initialized))."),
        ]);

        Assert.Equal(0, compiled.Run());
    }

    [Fact]
    public void DirectIlDefersBuildDependencyDirectivesAndInitializers()
    {
        var directory = Directory.CreateTempSubdirectory("dotprolog-il-dependency-").FullName;
        try
        {
            var dependency = Path.Combine(directory, "dependency.pl");
            File.WriteAllText(dependency, ":- assertz(directive_ready).\n:- initialization(assertz(initialization_ready)).");
            var main = Path.Combine(directory, "main.pl");
            using var compiled = new LoadedProgram([
                (main, ":- ensure_loaded(dependency). :- initialization((directive_ready, initialization_ready))."),
            ]);

            Assert.Equal(0, compiled.Run());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("multifile")]
    [InlineData("discontiguous")]
    public void DirectIlDeclarationOnlyProceduresAreDefinedEmptyAndStatic(string declaration)
    {
        using var compiled = new LoadedProgram($":- {declaration}(value/1).");
        using var engine = new PrologEngine();
        compiled.Install(engine);

        Assert.True(
            engine
                .Query(
                    "\\+ value(_), current_predicate(value/1), "
                        + "catch(assertz(value(now)), error(permission_error(modify,static_procedure,value/1), _), true)"
                )
                .Prove()
        );
    }

    [Theory]
    [InlineData("p(a). p(b). p(c).", "findall(X,p(X),[a,b,c])")]
    [InlineData("p(f(X), X).", "p(f(answer),answer)")]
    [InlineData("p(X,X).", "\\+ p(a,b), p(a,a)")]
    [InlineData("p(f(a,b)). p(f(c,d)).", "p(f(c,d))")]
    [InlineData("p([H|T],H,T).", "p([a,b],a,[b])")]
    [InlineData("p(X) :- (X=a;X=b).", "findall(X,p(X),[a,b])")]
    [InlineData("p(X) :- (X=a;X=b), !. p(c).", "findall(X,p(X),[a])")]
    [InlineData("p(X) :- (fail -> X=a; X=b).", "p(b)")]
    [InlineData("p(X) :- ((X=a;X=b) *-> true; X=c).", "findall(X,p(X),[a,b])")]
    [InlineData("p(X) :- catch(throw(ball(value)),ball(X),true).", "p(value)")]
    [InlineData("p(X) :- call(=(X,yes)).", "p(yes)")]
    [InlineData("p(X) :- X is 2+3*4.", "p(14)")]
    [InlineData("p(1.25). p(115292150460684697600). p(1r3).", "p(1.25), p(115292150460684697600), p(1r3)")]
    [InlineData("p(0). p(N) :- N>0, M is N-1, p(M).", "p(10000)")]
    [InlineData(
        "parent(a,b). parent(b,c). ancestor(X,Y):-parent(X,Y). ancestor(X,Y):-parent(X,Z),ancestor(Z,Y).",
        "findall(Y,ancestor(a,Y),[b,c])"
    )]
    [InlineData("word --> [a], [b].", "phrase(word,[a,b])")]
    public void EmittedPredicatesPreserveLanguageSemantics(string source, string goal)
    {
        using var compiled = new LoadedProgram(source);
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.Query(goal).Prove());
    }

    [Fact]
    public void InstallationRegistersNativeBlocksWithoutAppendingPredicateBytecode()
    {
        using var compiled = new LoadedProgram("p(a). p(b).");
        using var engine = new PrologEngine();
        var originalCodeLength = engine.Program.CodeLength;
        compiled.Install(engine);
        Assert.Equal(originalCodeLength, engine.Program.CodeLength);
        Assert.True(engine.Program.EntryPointOf(engine.Program.Symbols.InternFunctor("p", 1)) < -1);
        Assert.True(engine.Query("findall(X,p(X),[a,b])").Prove());
    }

    [Fact]
    public void CompiledAndConsultedPredicatesCallEachOther()
    {
        using var compiled = new LoadedProgram("compiled(a). compiled(b). bridge(X) :- consulted(X).");
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.ConsultText("consulted(X) :- compiled(X).").Success);
        Assert.True(engine.Query("findall(X,bridge(X),[a,b])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DirectIlUserDefinitionsReplaceNativeCallsAndMetaCalls(PrologLanguageMode mode)
    {
        using var compiled = new LoadedProgram(
            """
            msort(_, il_sort).
            between(0, 0, zero).
            between(1, 1, one).
            direct(Sort, Value) :- msort([], Sort), between(1, 1, Value).
            meta(Sort, Value) :- call(msort([], Sort)), call(between(0, 0, Value)).
            """ + "\n",
            mode
        );
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);

        Assert.True(engine.Query("direct(il_sort, one), meta(il_sort, zero)").Prove());
        Assert.True(
            engine
                .ConsultText(
                    "bytecode(Sort, Value) :- msort([], Sort), between(1, 1, Value).\n"
                        + "bytecode_meta(Sort, Value) :- call(msort([], Sort)), call(between(0, 0, Value)).\n"
                )
                .Success
        );
        Assert.True(engine.Query("bytecode(il_sort, one), bytecode_meta(il_sort, zero)").Prove());
    }

    [Fact]
    public void DirectIlSoftCutObservesLaterConsultedDefinition()
    {
        using var compiled = new LoadedProgram("choice(X) :- (true *-> X = original ; X = other).");
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.Query("findall(X,choice(X),[original])").Prove());
        engine.ConsultOrThrow("'*->'(true, X = original) :- X = replacement.\n", "replacement.pl");
        Assert.True(engine.Query("findall(X,choice(X),[replacement,other])").Prove());
    }

    [Fact]
    public void DynamicClausesRetainLogicalUpdateView()
    {
        using var compiled = new LoadedProgram(
            """
            :- dynamic(p/1).
            p(first).
            collect(Xs) :- findall(X, (p(X), (X=first -> assertz(p(later)); true)), Xs).
            """
        );
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.Query("collect([first]), p(later), retract(p(first)), \\+ p(first)").Prove());
    }

    [Fact]
    public void InitialDynamicRationalClausesSurviveInstallation()
    {
        using var compiled = new LoadedProgram(":- dynamic(p/1). p(1r3). p(6r4).");
        using var engine = new PrologEngine();
        compiled.Install(engine);

        PrologRational[] values =
        [
            .. engine.Query("p(X)").Solutions().Select(solution => Assert.IsType<PrologRational>(solution["X"])),
        ];
        Assert.Equal(2, values.Length);
        Assert.Equal(1, (int)values[0].Numerator);
        Assert.Equal(3, (int)values[0].Denominator);
        Assert.Equal(3, (int)values[1].Numerator);
        Assert.Equal(2, (int)values[1].Denominator);
    }

    [Fact]
    public void PreparationRunsAtItsSourcePositionAndInitializationIsDeferred()
    {
        using var output = new StringWriter();
        using var compiled = new LoadedProgram(
            """
            value(before).
            :- value(X), write(X).
            value(after).
            :- initialization(writeln(initialized)).
            """
        );
        using var engine = new PrologEngine { Output = output };
        var initializers = compiled.Install(engine);
        Assert.Equal("before", output.ToString());
        Assert.True(engine.Query("findall(X,value(X),[before,after])").Prove());
        Assert.Equal(RunResult.Success, engine.Machine.Run(Assert.Single(initializers)));
        Assert.Equal("beforeinitialized\n", output.ToString());
    }

    [Fact]
    public void ModuleMetadataAndPredicateAliasesSurviveInstallation()
    {
        using var compiled = new LoadedProgram(
            """
            :- module(colours, [colour/1]).
            colour(red).
            colour(blue).
            """
        );
        using var engine = new PrologEngine();
        compiled.Install(engine);
        Assert.True(engine.Query("findall(X,colours:colour(X),[red,blue])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void DirectIlReadsIsoNegativeNumbersInBothModes(PrologLanguageMode mode)
    {
        using var compiled = new LoadedProgram("negative(- 1). quoted('-'1). commented(- /**/ 1).\n", mode);
        using var engine = new PrologEngine(mode);
        compiled.Install(engine);

        Assert.True(engine.Query("negative(-1), quoted(-1), commented(-1)").Prove());
        Assert.True(engine.ConsultText("bytecode_negative(X) :- negative(X).\n").Success);
        Assert.Single(engine.Query("bytecode_negative(-1)").Solutions());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void LanguageModeAndInitialFlagsAreValidated(PrologLanguageMode mode)
    {
        var flags = new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Atom };
        using var compiled = new LoadedProgram("p(\"hello\").\n", mode, flags);
        using var engine = new PrologEngine(mode, flags);
        compiled.Install(engine);
        Assert.True(engine.Query("p(hello)").Prove());
        Assert.Throws<PrologException>(() => compiled.Install(new PrologEngine(mode)));
    }

    [Fact]
    public void MalformedSourceReturnsPositionedDiagnosticsAndNoAssembly()
    {
        using var stream = new MemoryStream();
        var diagnostics = IlAssemblyEmitter.Emit([("broken.pl", "p( .")], "Broken", stream);
        Assert.Contains(
            diagnostics,
            diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.FileName == "broken.pl" && diagnostic.Span.Line == 1
        );
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void EmissionIsDeterministicAndContainsExecutableBlocks()
    {
        using var first = new MemoryStream();
        using var second = new MemoryStream();
        IlAssemblyEmitter.Emit([("test.pl", "p(a). p(b).")], "Deterministic", first);
        IlAssemblyEmitter.Emit([("test.pl", "p(a). p(b).")], "Deterministic", second);
        Assert.Equal(first.ToArray(), second.ToArray());
        first.Position = 0;
        using var pe = new PEReader(first);
        var metadata = pe.GetMetadataReader();
        Assert.NotEqual(0, pe.PEHeaders.CorHeader!.EntryPointTokenOrRelativeVirtualAddress);
        Assert.Contains(
            metadata.MethodDefinitions,
            method => metadata.GetString(metadata.GetMethodDefinition(method).Name) == "Block0"
        );
        Assert.DoesNotContain(
            metadata.AssemblyReferences,
            reference =>
                metadata.GetString(metadata.GetAssemblyReference(reference).Name).Contains("CSharp", StringComparison.Ordinal)
        );
        Assert.Contains(
            metadata.MemberReferences,
            reference => metadata.GetString(metadata.GetMemberReference(reference).Name) == "GetConstant"
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictIsoReviewCorpusPassesThroughCompiledAndConsultedCalls(bool consultInvoker)
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "strict_iso_review.pl"));
        const string invoker = "iso_review_invoke(Goal) :- call(Goal).";
        if (consultInvoker)
        {
            source = source.Replace(invoker, string.Empty, StringComparison.Ordinal);
        }
        using var compiled = new LoadedProgram(source, PrologLanguageMode.StrictIso);
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        compiled.Install(engine);
        Assert.True(
            engine
                .ConsultText(
                    "bytecode_review(Name) :- run_iso_review_case(Name).\n" + (consultInvoker ? invoker + "\n" : string.Empty)
                )
                .Success
        );
        var names = engine.Query("iso_review_case(Name,_)").Solutions().Select(solution => solution["Name"].ToString()).ToArray();
        Assert.Equal(125, names.Length);
        foreach (var name in names)
        {
            Assert.True(engine.Query($"run_iso_review_case({name})").Prove(), name);
            Assert.Single(engine.Query($"bytecode_review({name})").Solutions());
        }
    }

    // A list or a sequence of goals in source is one long spine. Emitting the program and running
    // it must follow that spine without a frame per link, on the stack a new thread gets by
    // default. A compiled block is one method, so a far longer literal needs a larger stack; that
    // is a limit of compiled code rather than of the walks that read and lower it.
    [Fact]
    public void DirectIlHoldsALongListAndAChainOfGoals()
    {
        const int length = 20_000;
        var list = "[" + string.Join(",", Enumerable.Repeat("a", length)) + "]";
        var goals = string.Concat(Enumerable.Repeat("true, ", 5_000));
        var source = $"big({list}).\nchain(X) :- {goals}last(X).\nlast(done).\n";

        var proved = SmallStack.Run(() =>
        {
            using var compiled = new LoadedProgram(source);
            using var engine = new PrologEngine();
            compiled.Install(engine);
            return engine.Query($"big(L), length(L, N), N == {length}, chain(X), X == done").Prove();
        });

        Assert.True(proved);
    }

    [Fact]
    public void DirectIlObservesMachineMemoryLimitsAndUnwindsCatch()
    {
        const string source = """
            build(0, []) :- !.
            build(N, [N|Rest]) :- N1 is N - 1, build(N1, Rest).
            deep(0, 0) :- !.
            deep(N, R) :- N1 is N - 1, deep(N1, R1), R is R1 + 1.
            """;

        using var compiled = new LoadedProgram(source);
        using var engine = new PrologEngine();
        compiled.Install(engine);

        engine.Limits = new MachineLimits { MaxHeapCells = 500 };
        var heapCaught = engine.Query("catch(build(1000, _), error(resource_error(R), _), true)").Solutions().FirstOrDefault();
        Assert.NotNull(heapCaught);
        Assert.Equal(new PrologAtom("memory"), heapCaught!["R"]);

        engine.Limits = new MachineLimits { MaxStackCells = 200 };
        var stackCaught = engine.Query("catch(deep(500, _), error(resource_error(R), _), true)").Solutions().FirstOrDefault();
        Assert.NotNull(stackCaught);
        Assert.Equal(new PrologAtom("memory"), stackCaught!["R"]);
    }

    private static string QuotedAtomText(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);
}
