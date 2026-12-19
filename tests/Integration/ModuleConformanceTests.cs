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
        var root = Path.Combine(RepositoryLayout.Root, "tests", "conformance");
        if (id.StartsWith("iso_load_", StringComparison.Ordinal))
            file = Path.Combine(root, "loading", file);
        else if (id.StartsWith("iso_profile_", StringComparison.Ordinal) || id.StartsWith("iso_ext_", StringComparison.Ordinal))
            root = Path.Combine(root, "profiles");
        return (file, File.ReadAllText(Path.Combine(root, file)));
    }

    private static IEnumerable<(string Suite, string Id, string Module, string Predicate)> Programs(PrologLanguageMode mode) =>
        ModuleRunner.Cases.Where(c => c.Suite != "extensions" || mode == PrologLanguageMode.Modern);

    // Every rejected source is also executed unchanged through all four Modern paths.
    [Fact]
    public void StrictIsoRejectsModernExtensionsBeforeEmission()
    {
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        const string violation = CompilerDiagnosticIds.StrictIsoViolation;
        (string Id, string Offending, string Diagnostic)[] cases =
        [
            ("iso_ext_backquotes", "`abc`", DiagnosticIds.UnexpectedToken),
            ("iso_ext_control", "'*->'((X=a ; X=b),true)", violation),
            ("iso_ext_digits", "_234", DiagnosticIds.UnexpectedToken),
            ("iso_ext_directive", "write(loaded)", violation),
            ("iso_ext_dynamic", "'$profile_slot'/1", violation),
            ("iso_ext_escape", @"\u", DiagnosticIds.InvalidEscape),
            ("iso_ext_operator", "xor", DiagnosticIds.UnexpectedToken),
            ("iso_ext_rational", "r9", DiagnosticIds.UnexpectedToken),
            ("iso_ext_reserved", "'$profile_value'(ok)", violation),
        ];
        var ids = cases.Select(c => c.Id).ToArray();
        Assert.Equal(ModuleRunner.Cases.Where(c => c.Suite == "extensions").Select(c => c.Id).Order(), ids.Order());
        Assert.All(
            cases,
            item =>
            {
                var (file, text) = Fixture(item.Id);
                var offset = text.IndexOf(item.Offending, StringComparison.Ordinal);
                Assert.True(offset >= 0);
                var span = new SourceSpan(offset, item.Offending.Length, 1, offset + 1);
                CheckRejection(mode, file, text, item.Diagnostic, span: span);
            }
        );
        foreach (var route in new[] { "reject-consult", "reject-csharp", "reject-il" })
            RecordCases("extensions", mode, route, ids);
    }

    private static void Record(PrologLanguageMode mode, string route)
    {
        foreach (var group in Programs(mode).GroupBy(c => c.Suite))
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
            CheckRejection(mode, id + ".pl", text, expected);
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
            CheckRejection(mode, id + ".pl", text + "\n", expected);
            rejected.Add(id);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InvalidSourceIsRejectedBeforeEmission(PrologLanguageMode mode)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-invalid-source-");
        try
        {
            List<string> rejected = [];
            Reject("dynamic_tail", ":- dynamic([ok/1|bad]).", "bad", CompilerDiagnosticIds.InvalidDynamicDeclaration);
            Reject("dynamic_arity", ":- dynamic(p/256).", "p/256", CompilerDiagnosticIds.InvalidDynamicDeclaration);
            Reject("multifile_name", ":- multifile([ok/1,bad]).", "bad", CompilerDiagnosticIds.InvalidMultifileDeclaration);
            Reject("multifile_arity", ":- multifile(p/256).", "p/256", CompilerDiagnosticIds.InvalidMultifileDeclaration);
            Reject("discontiguous_name", ":- discontiguous(bad).", "bad", CompilerDiagnosticIds.InvalidDiscontiguousDeclaration);
            Reject(
                "discontiguous_tail",
                ":- discontiguous([ok/1|bad]).",
                "bad",
                CompilerDiagnosticIds.InvalidDiscontiguousDeclaration
            );
            Reject("include_type", ":- include(42).", "42", CompilerDiagnosticIds.InvalidIncludeDeclaration);
            Reject("include_missing", ":- include(absent).", "absent", CompilerDiagnosticIds.IncludeNotFound);
            Reject("include_cycle", ":- include('include_cycle.pl').", "'include_cycle.pl'", CompilerDiagnosticIds.IncludeCycle);
            Reject("ensure_type", ":- ensure_loaded(42).", "42", CompilerDiagnosticIds.InvalidEnsureLoadedDeclaration);
            Reject("ensure_missing", ":- ensure_loaded(absent).", "absent", CompilerDiagnosticIds.EnsureLoadedNotFound);
            Reject("included_syntax", "broken(,).", ",", DiagnosticIds.UnexpectedToken, "include");
            Reject("ensured_syntax", "broken(,).", ",", DiagnosticIds.UnexpectedToken, "ensure_loaded");
            foreach (var route in new[] { "consult", "csharp", "il" })
                RecordCases("sourceReject", mode, route, rejected);

            void Reject(string id, string line, string offending, string expected, string? directive = null)
            {
                const string prefix = "ready.\n";
                var offset = line.IndexOf(offending, StringComparison.Ordinal);
                Assert.True(offset >= 0);
                var span = new SourceSpan(prefix.Length + offset, offending.Length, 2, offset + 1);
                var file = Path.Combine(root.FullName, id + ".pl");
                var origin = file;
                var text = prefix + line + "\n";
                if (directive != null)
                {
                    origin = Path.Combine(root.FullName, "child.pl");
                    File.WriteAllText(origin, text);
                    text = $":- {directive}('child.pl').\n";
                }
                File.WriteAllText(file, text);
                CheckRejection(mode, file, text, expected, origin, span);
                rejected.Add(id);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void CheckRejection(
        PrologLanguageMode mode,
        string file,
        string text,
        string expected,
        string? origin = null,
        SourceSpan? span = null
    )
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        var loaded = origin == null ? engine.ConsultText(text, file) : engine.ConsultFile(file);
        Assert.False(loaded.Success, file);
        Assert.Empty(output.ToString());
        var errors = loaded.Diagnostics;
        Assert.NotEmpty(errors);
        if (span is { } location)
            Assert.Equal(location, Assert.Single(errors).Span);
        Assert.All(
            errors,
            error =>
            {
                Assert.Equal(origin ?? file, error.FileName);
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
        foreach (var (_, id, _, _) in Programs(mode))
        {
            var fixture = Fixture(id);
            if (!compiled)
            {
                ModuleRunner.Verify(id, mode, null, fixture, token);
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
    [InlineData("iso_module_user", "entry(explicit).", "entry(implicit).")]
    [InlineData("iso_module_selection", "length([], none).", "length([], zero).")]
    [InlineData("iso_module_readers", "op(550, xfy, links)", "op(550, yfx, links)")]
    [InlineData("iso_module_trace", "pick(blue).", "pick(red).")]
    [InlineData("iso_module_recovery", "packet(X,A,A)", "packet(X,A,_)")]
    [InlineData("iso_grammar_routes", "stop(west) --> [west].", "stop(west) --> [west]. stop(west) --> [extra].")]
    public void ChangedProgramFailsItsVerificationGoal(string id, string original, string replacement)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(original);
        var (name, text) = Fixture(id);
        var changed = text.Replace(original, replacement, StringComparison.Ordinal);
        Assert.NotEqual(text, changed);
        var error = Assert.Throws<InvalidOperationException>(() =>
            ModuleRunner.Verify(id, PrologLanguageMode.StrictIso, null, (name, changed), TestContext.Current.CancellationToken)
        );
        Assert.StartsWith($"StrictIso/{id} failed in ", error.Message, StringComparison.Ordinal);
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
                foreach (var (_, id, _, _) in Programs(mode))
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
