using System.Text;
using DotProlog.CodeGen.CSharp;
using DotProlog.CodeGen.IL;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

public sealed class ModuleConformanceTests
{
    private static readonly PrologLanguageMode[] Modes = [PrologLanguageMode.StrictIso, PrologLanguageMode.Modern];

    private static (string Name, string Text) Fixture(string id)
    {
        var file = id + ".pl";
        return (file, File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "conformance", file)));
    }

    private static void Record(PrologLanguageMode mode, string route)
    {
        foreach (var group in ModuleRunner.Cases.GroupBy(c => c.Suite))
            RecordCases(group.Key, mode, route, group.Select(c => c.Id));
    }

    private static void RecordCases(string suite, PrologLanguageMode mode, string route, IEnumerable<string> ids)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory)
            return;
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, $"{suite}-{mode}-{route}.txt"), ids);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InvalidModuleTextIsRejectedBeforeEmission(PrologLanguageMode mode)
    {
        const string header = ":- module(m). :- end_module(m).\n";
        const string body = header + ":- body(m).\n";
        const string end = "\n:- end_body(m).\n";
        List<string> rejected = [];
        Check("late_user", "first.\n:- module(user). :- end_module(user).\n");
        Check("duplicate", header + header);
        Check("wrong_interface_end", ":- module(m).\n:- end_module(other).\n");
        Check("missing_interface", ":- body(m).\nfact.\n:- end_body(m).\n");
        Check("wrong_body_end", body + "fact.\n:- end_body(other).\n");
        Check("body_export", body + ":- export(fact/0)." + end);
        Check("bad_selection", body + ":- import(user, [p/0|q/0])." + end);
        if (mode == PrologLanguageMode.StrictIso)
        {
            Check("compat_module", ":- module(compatibility, []).\n", CompilerDiagnosticIds.StrictIsoViolation);
            Check("compat_import", ":- use_module(compatibility).\n", CompilerDiagnosticIds.StrictIsoViolation);
            Check("compat_meta", ":- meta_predicate(run(0)).\n", CompilerDiagnosticIds.StrictIsoViolation);
        }
        foreach (var route in new[] { "consult", "csharp", "il" })
            RecordCases("moduleReject", mode, route, rejected);

        void Check(string id, string text, string expected = CompilerDiagnosticIds.InvalidIsoModuleText)
        {
            CheckRejection(mode, id, text, expected);
            rejected.Add(id);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InvalidGrammarTextIsRejectedBeforeEmission(PrologLanguageMode mode)
    {
        List<string> rejected = [];
        Grammar("no_head", "--> a.", DiagnosticIds.MissingEndToken);
        Grammar("control_head", "call(X) --> [X].");
        Grammar("predefined_head", "('=') --> [].");
        Grammar("numeric_body", "bad --> 42.");
        Grammar("variable_pushback", "bad, _ --> [].");
        Grammar("open_pushback", "bad, [a|_] --> [].");
        Grammar("improper_pushback", "bad, [a|tail] --> [].");
        Grammar("invalid_pushback", "bad, mark --> [].");
        Grammar("negative_arity", ":- dynamic([ok//0, bad//(-1)]).", CompilerDiagnosticIds.InvalidDynamicDeclaration);
        Grammar("expanded_arity", ":- multifile([ok//0, bad//254]).", CompilerDiagnosticIds.InvalidMultifileDeclaration);
        Grammar(
            "invalid_indicator",
            ":- discontiguous([ok//0, bad//0.5]).",
            CompilerDiagnosticIds.InvalidDiscontiguousDeclaration
        );
        foreach (var route in new[] { "consult", "csharp", "il" })
            RecordCases("grammarReject", mode, route, rejected);

        void Grammar(string id, string text, string expected = CompilerDiagnosticIds.InvalidGrammarRule)
        {
            CheckRejection(mode, id, text + "\n", expected);
            rejected.Add(id);
        }
    }

    private static void CheckRejection(PrologLanguageMode mode, string id, string text, string expected)
    {
        var file = id + ".pl";
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(text, file);
        Assert.False(loaded.Success, file);
        var errors = loaded.Diagnostics;
        Assert.NotEmpty(errors);
        Assert.All(
            errors,
            error =>
            {
                Assert.Equal(file, error.FileName);
                Assert.Equal(DiagnosticSeverity.Error, error.Severity);
                Assert.Equal(expected, error.Id);
            }
        );
        var generated = CompiledProgramEmitter.Generate([(file, text)], "Invalid", [], mode, out var diagnostics);
        Assert.Empty(generated);
        Assert.Equal(errors, diagnostics);
        using var image = new MemoryStream();
        Assert.Equal(errors, IlAssemblyEmitter.Emit([(file, text)], "Invalid", image, mode));
        Assert.Equal(0, image.Length);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    public void ConsultedAndDirectIlPrograms(PrologLanguageMode mode, bool compiled)
    {
        var token = TestContext.Current.CancellationToken;
        foreach (var (_, id, _, _) in ModuleRunner.Cases)
        {
            var fixture = Fixture(id);
            if (!compiled)
            {
                ModuleRunner.Verify(id, mode, null, fixture.Text, token);
                continue;
            }

            var model = CompiledProgramBuilder.Compile(
                [fixture],
                [],
                mode,
                PrologFlagOverrides.None,
                out var diagnostics,
                indexFirstArgument: true
            );
            Assert.Empty(diagnostics);
            Assert.NotNull(model);
            LogtalkConformanceTests.WithDirectIl(
                model,
                install =>
                {
                    ModuleRunner.Verify(id, mode, install, token: token);
                    return true;
                }
            );
        }
        Record(mode, compiled ? "direct-il" : "consulted");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratedPrograms(bool nativeAot)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS") == "1"
                && (!nativeAot || Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1"),
            "Enable compiled conformance tests and, for native execution, AOT tests."
        );
        var root = Directory.CreateTempSubdirectory("dotprolog-modules-");
        try
        {
            var source = new StringBuilder(
                """
                // <auto-generated />
                #nullable enable
                using DotProlog.Runtime;
                namespace Integration.Tests;
                internal static class CompiledConformanceGenerated
                {
                    internal static int Run()
                    {
                """
            );
            var fixtures = new StringBuilder();
            List<string> expected = [];
            foreach (var mode in Modes)
            {
                foreach (var (_, id, _, _) in ModuleRunner.Cases)
                {
                    var name = $"ModuleFixture{expected.Count}";
                    var generated = CompiledProgramEmitter.Generate([Fixture(id)], name, [], mode, out var diagnostics);
                    Assert.Empty(diagnostics);
                    Assert.NotEmpty(generated);
                    fixtures.AppendLine(generated);
                    var label = $"modules/{mode}/{id}";
                    expected.Add(label);
                    source.AppendLine(
                        $$"""
                        ModuleRunner.Verify({{SyntaxFacts.Literal(id)}}, PrologLanguageMode.{{mode}}, {{name}}.Install);
                        global::System.Console.WriteLine({{SyntaxFacts.Literal(label)}});
                        """
                    );
                }
            }
            source.AppendLine("return 0; }").Append(fixtures).AppendLine("}");
            var path = Path.Combine(root.FullName, "Modules.g.cs");
            await File.WriteAllTextAsync(path, source.ToString(), TestContext.Current.CancellationToken);
            var log = await LogtalkConformanceTests.RunCompiledRunnerAsync(root.FullName, path, nativeAot);
            var markers = log.ReplaceLineEndings("\n")
                .Split('\n')
                .Where(line => line.StartsWith("modules/", StringComparison.Ordinal));
            Assert.Equal(expected, markers);
            foreach (var mode in Modes)
                Record(mode, nativeAot ? "nativeaot" : "generated-csharp");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
