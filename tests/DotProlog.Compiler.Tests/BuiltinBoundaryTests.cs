using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>Named cases and host-observable effects that cannot use the ordinary success/failure harness.</summary>
public sealed class BuiltinBoundaryTests
{
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void NamedGoalsHaveExactlyOneSolution(PrologLanguageMode mode)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "iso_builtin_boundaries.pl");
        using var engine = new PrologEngine(mode);
        Assert.Empty(engine.ConsultFile(path).Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        var names = engine
            .Query("boundary_case(Name, _)")
            .Solutions()
            .Select(s => Assert.IsType<PrologAtom>(s["Name"]).Name)
            .ToArray();
        Assert.Equal(30, names.Length);
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());

        foreach (var name in names)
        {
            var count = engine.Query($"boundary_case({name}, Goal), call(Goal)").Solutions().Take(2).Count();
            Assert.True(count == 1, $"{mode}/{name} expected one answer followed by exhaustion, observed {count}.");
        }
        Record("boundary", mode, names);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void HostEffectsMatchTheLanguageProfile(PrologLanguageMode mode)
    {
        List<string> passed = [];
        Check("halt_zero", () => Halt(mode, "halt", 0));
        Check("halt_status", () => Halt(mode, "halt(37)", 37));
        Check("flush", () => Flush(mode));
        Check("text_position", () => TextPosition(mode));
        Check("binary_bytes", () => BinaryBytes(mode));
        Check("read_variables", () => ReadVariables(mode));
        Check("write_variables", () => WriteVariables(mode));
        Check("syntax_error", () => SyntaxError(mode));
        Check("call_conversion", () => CallConversion(mode));
        Check("memory_limit", () => MemoryLimit(mode));
        Check("prepare_files", () => PrepareFiles(mode));
        Check("reader_directives", () => ReaderDirectives(mode));
        Record("host", mode, passed);

        void Check(string name, Action run)
        {
            run();
            passed.Add(name);
        }
    }

    private static void Record(string suite, PrologLanguageMode mode, IEnumerable<string> names)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory)
            return;
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, $"{suite}-{mode}-managed-vm.txt"), names);
    }

    private static void Halt(PrologLanguageMode mode, string goal, int status)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        var result = engine.RunGoal($"write(before), ({goal}, write(after) ; write(fallback))", out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(RunResult.Halted, result);
        Assert.Equal(status, engine.Machine.ExitCode);
        Assert.Equal("before", output.ToString());
    }

    private static void PrepareFiles(PrologLanguageMode mode)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-prepare-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "first.pl"), ":- multifile(part/1). part(a).\n");
            File.WriteAllText(Path.Combine(root.FullName, "second.pl"), ":- multifile(part/1). part(b).\n");
            var file = Path.Combine(root.FullName, "application.pl");
            File.WriteAllText(
                file,
                """
                :- ensure_loaded('first.pl').
                :- ensure_loaded('second.pl').
                :- ensure_loaded('./first.pl').
                :- discontiguous(mark/1).
                :- multifile(empty/1).
                :- dynamic(event/1).
                :- initialization((mark(last), assertz(event(ready)))).
                mark(first).
                another.
                mark(last).
                :- initialization(assertz(event(started))).
                """ + "\n"
            );
            using var engine = new PrologEngine(mode);
            Assert.Empty(engine.ConsultFile(file).Diagnostics);
            Assert.Equal(RunResult.Success, engine.RunPendingGoals());
            const string goal = """
                findall(X,part(X),Parts), Parts == [a,b],
                findall(X,mark(X),Marks), Marks == [first,last],
                findall(X,event(X),Events), Events == [ready,started],
                current_predicate(empty/1), \+ empty(_)
                """;
            Assert.Single(engine.Query(goal).Solutions());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void ReaderDirectives(PrologLanguageMode mode)
    {
        var root = Directory.CreateTempSubdirectory("dotprolog-reader-");
        try
        {
            File.WriteAllText(
                Path.Combine(root.FullName, "reader.pl"),
                """
                :- op(650, xfy, joins).
                :- set_prolog_flag(double_quotes, codes).
                :- char_conversion(x, z).
                """ + "\n"
            );
            var file = Path.Combine(root.FullName, "application.pl");
            File.WriteAllText(
                file,
                """
                before(xray).
                :- include('reader.pl').
                after(xray joins left joins "ab").
                """ + "\n% trailing layout\n"
            );
            using var engine = new PrologEngine(mode);
            Assert.Empty(engine.ConsultFile(file).Diagnostics);
            Assert.Equal(RunResult.Success, engine.RunPendingGoals());
            Assert.Single(engine.Query("before(A), after(B), A == 'xray', B == joins(zray,joins(left,[97,98]))").Solutions());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class FlushWriter : StringWriter
    {
        internal int Calls { get; private set; }
        internal bool Throw { get; set; }

        public override void Flush()
        {
            Calls++;
            if (Throw)
                throw new IOException("Injected flush failure.");
            base.Flush();
        }
    }

    private static void Flush(PrologLanguageMode mode)
    {
        using var output = new FlushWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        foreach (var goal in new[] { "flush_output", "flush_output(user_output)" })
        {
            var previous = output.Calls;
            Assert.Single(engine.Query(goal).Solutions());
            Assert.Equal(previous + 1, output.Calls);
            output.Throw = true;
            try
            {
                Assert.Single(engine.Query($"catch(({goal}, fail), error(system_error,_), true)").Solutions());
            }
            finally
            {
                output.Throw = false;
            }
        }
    }

    private static void TextPosition(PrologLanguageMode mode)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "first.\r\nsecond.\n");
            using var engine = new PrologEngine(mode);
            var goal = $"""
                current_input(Old),
                open('{AtomPath(path)}', read, S, [alias(probe),reposition(true)]),
                stream_property(S, alias(probe)), set_input(S),
                \+ at_end_of_stream, \+ at_end_of_stream(probe),
                read(First), First == first, stream_property(S, position(P)),
                read(probe,Second), Second == second, read(S,End), End == end_of_file,
                at_end_of_stream, at_end_of_stream(S),
                set_stream_position(probe,P), \+ at_end_of_stream,
                read(Again), Again == second, set_input(Old), close(S)
                """;
            Assert.Single(engine.Query(goal).Solutions());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void BinaryBytes(PrologLanguageMode mode)
    {
        var path = Path.GetTempFileName();
        try
        {
            using var engine = new PrologEngine(mode);
            var goal = $"""
                open('{AtomPath(path)}', write, S, [type(binary)]),
                current_output(Old), set_output(S), put_byte(0), put_byte(S,255),
                put_byte(84), put_byte(S,116),
                flush_output, set_output(Old), close(S)
                """;
            Assert.Single(engine.Query(goal).Solutions());
            Assert.Equal(new byte[] { 0, 255, 84, 116 }, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string AtomPath(string path) => path.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);

    private static void ReadVariables(PrologLanguageMode mode)
    {
        using var input = new StringReader("f(B,A,_C,B,_,_D,A).\n");
        using var engine = new PrologEngine(mode) { Input = input };
        const string goal = """
            read_term(T,[variables(V),variable_names(N),singletons(S)]),
            T = f(B,A,C,B2,Anon,D,A2), B == B2, A == A2,
            V == [B,A,C,Anon,D], N == ['B'=B,'A'=A,'_C'=C,'_D'=D],
            S == ['_C'=C,'_D'=D], sort(V,Distinct), Distinct = [_,_,_,_,_]
            """;
        Assert.Single(engine.Query(goal).Solutions());
    }

    private static void WriteVariables(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        const string goal = """
            put_char('['), write_term(f(X,X),[variable_names(['A'=X,'B'=X])]),
            put_code(44), write_term('$VAR'(27),[numbervars(true)]), put_char(']'), nl,
            write_canonical('$VAR'(27)), nl(user_output), write_canonical([1,2,3])
            """;
        Assert.Single(engine.Query(goal).Solutions());
        Assert.Equal("[f(A,A),B1]\n'$VAR'(27)\n'.'(1,'.'(2,'.'(3,[])))", output.ToString().ReplaceLineEndings("\n"));
    }

    private static void SyntaxError(PrologLanguageMode mode)
    {
        foreach (var text in new[] { "f(,).\n", "unfinished(" })
        {
            using var input = new StringReader(text);
            using var engine = new PrologEngine(mode) { Input = input };
            Assert.Single(engine.Query("catch((read(_), fail), error(syntax_error(_),_), true)").Solutions());
        }
    }

    private static void CallConversion(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        const string goal = """
            G = (write(3),3), catch((call(G), fail), error(type_error(callable,C),_), true), C == G
            """;
        Assert.Single(engine.Query(goal).Solutions());
        Assert.Empty(output.ToString());
    }

    private static void MemoryLimit(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode) { Limits = new MachineLimits { MaxHeapCells = 500 } };
        const string goal = """
            catch((functor(A,f,255), functor(B,g,255), A = B, fail), error(resource_error(memory),_), true),
            var(A), var(B)
            """;
        Assert.Single(engine.Query(goal).Solutions());
        Assert.Single(engine.Query("functor(T,f,2), T = f(a,b)").Solutions());
    }
}
