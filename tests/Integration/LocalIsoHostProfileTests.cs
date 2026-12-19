using DotProlog.CodeGen.IL;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class LocalIsoConformanceTests
{
    private static readonly string[] InvalidInputs = ["f(,).\n", "unfinished("];

    [Fact]
    public void HaltWithWrongExitCodeFailsEvenWhenOutputMatches()
    {
        var source = Read("host/effects.pl").Replace("halt(37)", "halt(38)", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() =>
            RunCompiled(
                PrologLanguageMode.StrictIso,
                PrologFlagOverrides.None,
                source,
                engine =>
                {
                    CheckHalt(engine, true, "halt_status", 37);
                    return [];
                }
            )
        );
        Assert.Equal("halt_status: expected exit code 37, got 38.", error.Message);
    }

    [Fact]
    public void UserSoftCutRequiresTheDisjunctionAlternative()
    {
        var source = Read("host/soft_cut.pl").Replace("X = other", "fail", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() =>
            RunCompiled(
                PrologLanguageMode.Modern,
                PrologFlagOverrides.None,
                source,
                engine =>
                {
                    One(engine, true, "user_soft_cut");
                    return [];
                }
            )
        );
        Assert.Equal("Modern/direct-il/user_soft_cut: expected one answer and exhaustion, observed 0.", error.Message);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void HostCasesThroughDirectIl(PrologLanguageMode mode) => Record("host", mode, "managed-il", CheckHost(mode, true));

    private static string[] CheckHost(PrologLanguageMode mode, bool directIl, string? selected = null)
    {
        List<string> passed = [];
        Check("halt_zero", engine => CheckHalt(engine, directIl, "halt_zero", 0));
        Check("halt_status", engine => CheckHalt(engine, directIl, "halt_status", 37));
        Check("flush", engine => CheckFlush(engine, directIl));
        Check("text_position", engine => CheckStream(engine, directIl, binary: false));
        Check("binary_bytes", engine => CheckStream(engine, directIl, binary: true));
        Check(
            "read_variables",
            engine =>
            {
                using var input = new StringReader("f(B,A,_C,B,_,_D,A).\n");
                engine.Input = input;
                One(engine, directIl, "read_variables");
            }
        );
        Check(
            "write_variables",
            engine =>
            {
                using var output = new StringWriter();
                engine.Output = output;
                One(engine, directIl, "write_variables");
                Assert.Equal("[f(A,A),B1]\n'$VAR'(27)\n'.'(1,'.'(2,'.'(3,[])))", output.ToString().ReplaceLineEndings("\n"));
            }
        );
        Check(
            "syntax_error",
            engine =>
            {
                foreach (var text in InvalidInputs)
                {
                    using var input = new StringReader(text);
                    engine.Input = input;
                    One(engine, directIl, "syntax_error");
                }
            }
        );
        Check(
            "call_conversion",
            engine =>
            {
                using var output = new StringWriter();
                engine.Output = output;
                One(engine, directIl, "call_conversion");
                Assert.Empty(output.ToString());
            }
        );
        Check(
            "memory_limit",
            engine =>
            {
                engine.Limits = new MachineLimits { MaxHeapCells = 500 };
                One(engine, directIl, "memory_limit");
                One(engine, directIl, "after_limit");
            }
        );
        Check("prepare_files", engine => One(engine, directIl, "prepare_files"), "prepare.pl");
        Check("reader_directives", engine => One(engine, directIl, "reader_directives"), "reader.pl");
        return [.. passed];

        void Check(string id, Action<PrologEngine> check, string file = "effects.pl")
        {
            if (selected is not null && id != selected)
                return;
            var path = Path.Combine(RepositoryLayout.Root, "tests", "conformance", "host", file);
            RunFixture(
                mode,
                directIl,
                [(path, File.ReadAllText(path))],
                TextWriter.Null,
                engine =>
                {
                    check(engine);
                    return true;
                }
            );
            passed.Add(id);
        }
    }

    private static void One(PrologEngine engine, bool directIl, string name, string? argument = null)
    {
        RequireTarget(engine, name, argument is null ? 0 : 1, directIl);
        var goal = argument is null ? name : $"{name}({argument})";
        var count = engine.Query(goal).Solutions().Take(2).Count();
        if (count != 1)
            throw new InvalidOperationException(
                $"{engine.Program.LanguageMode}/{(directIl ? "direct-il" : "vm")}/{name}: expected one answer and exhaustion, observed {count}."
            );
    }

    private static void CheckHalt(PrologEngine engine, bool directIl, string name, int status)
    {
        using var output = new StringWriter();
        engine.Output = output;
        RequireTarget(engine, name, 0, directIl);
        var result = engine.RunGoal(name, out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(RunResult.Halted, result);
        Assert.Equal("before", output.ToString());
        if (engine.Machine.ExitCode != status)
            throw new InvalidOperationException($"{name}: expected exit code {status}, got {engine.Machine.ExitCode}.");
    }

    private sealed class FlushProbe : StringWriter
    {
        internal int Calls { get; private set; }
        internal bool Fail { get; set; }

        public override void Flush()
        {
            Calls++;
            if (Fail)
                throw new IOException("Injected flush failure.");
            base.Flush();
        }
    }

    private static void CheckFlush(PrologEngine engine, bool directIl)
    {
        using var output = new FlushProbe();
        engine.Output = output;
        foreach (var name in new[] { "flush_default", "flush_named" })
        {
            var previous = output.Calls;
            One(engine, directIl, name);
            Assert.Equal(previous + 1, output.Calls);
            output.Fail = true;
            try
            {
                One(engine, directIl, "flush_error", name);
                Assert.Equal(previous + 2, output.Calls);
            }
            finally
            {
                output.Fail = false;
            }
        }
    }

    private static void CheckStream(PrologEngine engine, bool directIl, bool binary)
    {
        var path = Path.GetTempFileName();
        try
        {
            if (!binary)
                File.WriteAllText(path, "first.\r\nsecond.\n");
            var atom = path.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);
            One(engine, directIl, binary ? "binary_bytes" : "text_position", $"'{atom}'");
            if (binary)
                Assert.Equal(new byte[] { 0, 255, 84, 116 }, File.ReadAllBytes(path));
        }
        finally
        {
            engine.Machine.Streams.CloseAll();
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ProfileCasesThroughDirectIl(PrologLanguageMode mode)
    {
        var ids = CheckProfile(mode, true);
        if (mode == PrologLanguageMode.StrictIso)
        {
            Assert.Contains("goal_directive", ids);
            Record("profile", mode, "reject-il", ["goal_directive"]);
            ids = [.. ids.Where(id => id != "goal_directive")];
        }
        Record("profile", mode, "managed-il", ids);
    }

    private static string[] CheckProfile(PrologLanguageMode mode, bool directIl, string? selected = null)
    {
        var strict = mode == PrologLanguageMode.StrictIso;
        var dialect = strict ? "strict" : "modern";
        List<string> passed = [];
        var profile = Read("host/profile.pl");
        Check("identity_conversion", profile);
        Check("initial_operators", profile, dialect);
        Check("operator_conflicts", profile);
        Check("write_spacing", profile, dialect, strict ? "" : "f(a, [b, c])");
        Check("occurs_check", profile, dialect);
        Check("extension_output", profile, dialect, strict ? "" : "direct\nmeta\n");
        Check(
            "rational_division",
            strict
                ? "rational_division :- catch((_ is rdiv(6,9),fail),error(type_error(evaluable,rdiv/2),_),true).\n"
                : "rational_division :- X is rdiv(6,9), X == 2r3.\n"
        );
        Check("user_soft_cut", Read("host/soft_cut.pl"));
        const string reserved = "'$profile_probe'(ok).\n";
        if (strict && selected is null or "reserved_name")
            CheckRejection(reserved, directIl);
        Check(
            "reserved_name",
            strict
                ? "reserved_name :- G =.. ['$profile_probe',ok], catch((call(G),fail),error(permission_error(access,implementation_specific_feature,'$profile_probe'/1),_),true).\n"
                : reserved + "reserved_name :- G =.. ['$profile_probe',X], call(G), X == ok.\n"
        );

        if (selected is null or "extension_definitions")
        {
            CheckExtensionDefinitions(mode, directIl);
            passed.Add("extension_definitions");
        }
        const string directive = ":- write(loaded).\ngoal_directive.\n";
        if (strict && selected is null or "goal_directive")
        {
            CheckRejection(directive, directIl);
            passed.Add("goal_directive");
        }
        else if (!strict)
            Check("goal_directive", directive, expected: "loaded");
        return [.. passed];

        void Check(string id, string source, string? argument = null, string expected = "")
        {
            if (selected is not null && id != selected)
                return;
            using var output = new StringWriter();
            RunFixture(
                mode,
                directIl,
                [(id + ".pl", source)],
                output,
                engine =>
                {
                    One(engine, directIl, id, argument);
                    Assert.Equal(expected, output.ToString().ReplaceLineEndings("\n"));
                    return true;
                }
            );
            passed.Add(id);
        }
    }

    private static void CheckRejection(string source, bool directIl)
    {
        if (!directIl)
        {
            using var output = new StringWriter();
            using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output };
            var loaded = engine.ConsultText(source, "rejected.pl");
            Assert.False(loaded.Success);
            Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
            Assert.Empty(output.ToString());
            return;
        }

        using var image = new MemoryStream();
        var errors = IlAssemblyEmitter.Emit([("rejected.pl", source)], "Invalid", image, PrologLanguageMode.StrictIso);
        Assert.Equal(CompilerDiagnosticIds.StrictIsoViolation, Assert.Single(errors).Id);
        Assert.Equal(0, image.Length);
    }

    private static void CheckExtensionDefinitions(PrologLanguageMode mode, bool directIl)
    {
        var (calls, callers, definitions) = DotProlog.Compiler.Tests.NativeExtensionCases.Build();
        Assert.Equal(41, calls.Length);
        RunFixture(
            mode,
            directIl,
            [("calls.pl", callers), ("definitions.pl", definitions)],
            TextWriter.Null,
            engine =>
            {
                RequireTarget(engine, "direct", 1, directIl);
                RequireTarget(engine, "meta", 1, directIl);
                for (var i = 0; i < calls.Length; i++)
                {
                    var goal = $"catch((direct({i}),fail),replaced({i}),true), catch((meta({i}),fail),replaced({i}),true)";
                    Assert.True(engine.Query(goal).Solutions().Take(2).Count() == 1, calls[i]);
                }
                return true;
            }
        );
    }
}
