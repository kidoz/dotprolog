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
                    CheckHalt(engine, "halt_status", 37);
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
                    One(engine, "user_soft_cut");
                    return [];
                }
            )
        );
        Assert.Equal("Modern/direct-il/user_soft_cut: expected one answer and exhaustion, observed 0.", error.Message);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void HostCasesThroughDirectIl(PrologLanguageMode mode)
    {
        List<string> passed = [];
        Check("halt_zero", engine => CheckHalt(engine, "halt_zero", 0));
        Check("halt_status", engine => CheckHalt(engine, "halt_status", 37));
        Check("flush", CheckFlush);
        Check("text_position", engine => CheckStream(engine, binary: false));
        Check("binary_bytes", engine => CheckStream(engine, binary: true));
        Check(
            "read_variables",
            engine =>
            {
                using var input = new StringReader("f(B,A,_C,B,_,_D,A).\n");
                engine.Input = input;
                One(engine, "read_variables");
            }
        );
        Check(
            "write_variables",
            engine =>
            {
                using var output = new StringWriter();
                engine.Output = output;
                One(engine, "write_variables");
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
                    One(engine, "syntax_error");
                }
            }
        );
        Check(
            "call_conversion",
            engine =>
            {
                using var output = new StringWriter();
                engine.Output = output;
                One(engine, "call_conversion");
                Assert.Empty(output.ToString());
            }
        );
        Check(
            "memory_limit",
            engine =>
            {
                engine.Limits = new MachineLimits { MaxHeapCells = 500 };
                One(engine, "memory_limit");
                One(engine, "after_limit");
            }
        );
        Check("prepare_files", engine => One(engine, "prepare_files"), "prepare.pl");
        Check("reader_directives", engine => One(engine, "reader_directives"), "reader.pl");
        Record("host", mode, "managed-il", [.. passed]);

        void Check(string id, Action<PrologEngine> check, string file = "effects.pl")
        {
            var path = Path.Combine(RepositoryLayout.Root, "tests", "conformance", "host", file);
            RunCompiled(
                mode,
                PrologFlagOverrides.None,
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

    private static void One(PrologEngine engine, string name, string? argument = null)
    {
        RequireCompiled(engine, name, argument is null ? 0 : 1);
        var goal = argument is null ? name : $"{name}({argument})";
        var count = engine.Query(goal).Solutions().Take(2).Count();
        if (count != 1)
            throw new InvalidOperationException(
                $"{engine.Program.LanguageMode}/direct-il/{name}: expected one answer and exhaustion, observed {count}."
            );
    }

    private static void CheckHalt(PrologEngine engine, string name, int status)
    {
        using var output = new StringWriter();
        engine.Output = output;
        RequireCompiled(engine, name, 0);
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

    private static void CheckFlush(PrologEngine engine)
    {
        using var output = new FlushProbe();
        engine.Output = output;
        foreach (var name in new[] { "flush_default", "flush_named" })
        {
            var previous = output.Calls;
            One(engine, name);
            Assert.Equal(previous + 1, output.Calls);
            output.Fail = true;
            try
            {
                One(engine, "flush_error", name);
                Assert.Equal(previous + 2, output.Calls);
            }
            finally
            {
                output.Fail = false;
            }
        }
    }

    private static void CheckStream(PrologEngine engine, bool binary)
    {
        var path = Path.GetTempFileName();
        try
        {
            if (!binary)
                File.WriteAllText(path, "first.\r\nsecond.\n");
            var atom = path.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);
            One(engine, binary ? "binary_bytes" : "text_position", $"'{atom}'");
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
        if (strict)
            RejectBeforeEmission(reserved);
        Check(
            "reserved_name",
            strict
                ? "reserved_name :- G =.. ['$profile_probe',ok], catch((call(G),fail),error(permission_error(access,implementation_specific_feature,'$profile_probe'/1),_),true).\n"
                : reserved + "reserved_name :- G =.. ['$profile_probe',X], call(G), X == ok.\n"
        );

        CheckExtensionDefinitions(mode);
        passed.Add("extension_definitions");
        const string directive = ":- write(loaded).\ngoal_directive.\n";
        if (strict)
        {
            RejectBeforeEmission(directive);
            Record("profile", mode, "reject-il", ["goal_directive"]);
        }
        else
            Check("goal_directive", directive, expected: "loaded");
        Record("profile", mode, "managed-il", [.. passed]);

        void Check(string id, string source, string? argument = null, string expected = "")
        {
            using var output = new StringWriter();
            RunCompiled(
                mode,
                PrologFlagOverrides.None,
                [(id + ".pl", source)],
                output,
                engine =>
                {
                    One(engine, id, argument);
                    Assert.Equal(expected, output.ToString().ReplaceLineEndings("\n"));
                    return true;
                }
            );
            passed.Add(id);
        }
    }

    private static void RejectBeforeEmission(string source)
    {
        using var image = new MemoryStream();
        var errors = IlAssemblyEmitter.Emit([("rejected.pl", source)], "Invalid", image, PrologLanguageMode.StrictIso);
        Assert.Equal(CompilerDiagnosticIds.StrictIsoViolation, Assert.Single(errors).Id);
        Assert.Equal(0, image.Length);
    }

    private static void CheckExtensionDefinitions(PrologLanguageMode mode)
    {
        var (calls, callers, definitions) = DotProlog.Compiler.Tests.NativeExtensionCases.Build();
        Assert.Equal(41, calls.Length);
        RunCompiled(
            mode,
            PrologFlagOverrides.None,
            [("calls.pl", callers), ("definitions.pl", definitions)],
            TextWriter.Null,
            engine =>
            {
                RequireCompiled(engine, "direct", 1);
                RequireCompiled(engine, "meta", 1);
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
