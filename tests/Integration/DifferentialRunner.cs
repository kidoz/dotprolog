using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace Integration.Tests;

/// <summary>One observation protocol for the test host and the two statically linked generated hosts.</summary>
internal static class DifferentialRunner
{
    internal static void RunGenerated(PrologLanguageMode mode, string predicate, int limit, Func<PrologEngine, int[]> install)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var engine = new PrologEngine(mode) { Input = TextReader.Null, Output = output };
        if (engine.RunInitializers(install(engine)) != RunResult.Success)
            throw new InvalidOperationException($"Initialization failed for {mode}/{predicate}.");
        var host = RuntimeFeature.IsDynamicCodeSupported ? "csharp" : "nativeaot";
        var events = Observe(engine, predicate, true, limit, output, CancellationToken.None);
        Console.WriteLine($"matrix\t{host}\t{mode}\t{predicate}\t{string.Join('\t', events)}");
    }

    internal static string[] Observe(
        PrologEngine engine,
        string predicate,
        bool compiled,
        int limit,
        StringWriter output,
        CancellationToken token
    )
    {
        var program = engine.Program;
        var id = program.Symbols.InternFunctor(predicate, 2);
        if (!program.IsDefined(id) || BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)) != compiled)
            throw new InvalidOperationException($"Unexpected dispatch for {predicate}/2 (compiled={compiled}).");

        var syntax = predicate.StartsWith("syntax_v1_", StringComparison.Ordinal);
        using var file =
            predicate.StartsWith("streams_v1_", StringComparison.Ordinal)
            || predicate.StartsWith("positions_v1_", StringComparison.Ordinal)
            || predicate.StartsWith("redirection_v1_", StringComparison.Ordinal)
            || predicate.StartsWith("fileterms_v1_", StringComparison.Ordinal)
                ? new StreamFixture(engine)
                : null;
        using TextReader input =
            syntax
            || predicate.StartsWith("roundtrip_v1_", StringComparison.Ordinal)
            || predicate.StartsWith("operators_v1_", StringComparison.Ordinal)
            || predicate.StartsWith("readerflags_v1_", StringComparison.Ordinal)
                ? new LoopbackReader(output)
                : new StringReader(file?.Input ?? "f(a).\nb.\n");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        engine.Machine.CancellationToken = deadline.Token;
        engine.Input = input;
        List<string> events = [];
        // Catch only Prolog balls. Host faults, timeouts and diagnostics must fail the test.
        var query = engine.Query($"catch(({predicate}(X,Y), Kind = answer), Ball, Kind = thrown)");
        foreach (var solution in query.Solutions())
        {
            FlushOutput();
            if (file is not null)
                events.Add("bytes " + Convert.ToHexString(File.ReadAllBytes(file.Name)));
            var terms = new AnswerTerms();
            events.Add(
                solution["Kind"] switch
                {
                    PrologAtom { Name: "answer" } when syntax && solution["X"] is PrologAtom text =>
                        $"X={ReadSource(program, text.Name)} Y={terms.Format(solution["Y"])}",
                    PrologAtom { Name: "answer" } => $"X={terms.Format(solution["X"])} Y={terms.Format(solution["Y"])}",
                    PrologAtom { Name: "thrown" } => "throw " + terms.Format(solution["Ball"]),
                    _ => throw new InvalidOperationException("Missing differential answer tag."),
                }
            );
            // Keep the first unexpected event even if a broken program produces answers forever.
            if (events.Count > limit)
                return events.ToArray();
        }
        FlushOutput();
        events.Add("end");
        foreach (var row in engine.Query("journal(Value)").Solutions())
        {
            events.Add("db " + new AnswerTerms().Format(row["Value"]));
            if (events.Count > limit)
                break;
        }
        return events.ToArray();

        void FlushOutput()
        {
            var buffer = output.GetStringBuilder();
            if (buffer.Length == 0)
                return;
            events.Add("out " + JsonEncodedText.Encode(buffer.ToString()).ToString());
            buffer.Clear();
        }
    }

    // Give each execution its own file. Pass the path as data so replays contain no machine-specific paths.
    private sealed class StreamFixture(PrologEngine engine) : IDisposable
    {
        internal string Name { get; } = Path.GetTempFileName();

        internal string Input =>
            "[" + string.Join(",", Name.EnumerateRunes().Select(r => r.Value.ToString(CultureInfo.InvariantCulture))) + "].\n";

        public void Dispose()
        {
            try
            {
                engine.Machine.Streams.CloseAll();
            }
            finally
            {
                File.Delete(Name);
            }
        }
    }

    // Parse the same text as a source file without installing any clauses or running directives.
    private static string ReadSource(BytecodeProgram program, string text)
    {
        var parsed = TermReader.ReadProgram(text, "syntax.pl", program.Operators.Copy(), flags: program.Flags.Copy());
        var diagnostics = parsed.Diagnostics.Select(d =>
            FormattableString.Invariant(
                $"{d.Severity}({d.Id},{d.FileName},{d.Span.Start},{d.Span.Length},{d.Span.Line},{d.Span.Column})"
            )
        );
        var clauses = parsed.Clauses.Select(term => term is AtomTerm atom ? atom.Name : "<non-atom>");
        return $"source([{string.Join(",", diagnostics)}],[{string.Join(",", clauses)}])";
    }

    // Each term is written before it is read. Unconsumed output remains visible to FlushOutput.
    private sealed class LoopbackReader(StringWriter output) : TextReader
    {
        private readonly StringBuilder _buffer = output.GetStringBuilder();

        public override int Peek() => _buffer.Length == 0 ? -1 : _buffer[0];

        public override int Read()
        {
            var value = Peek();
            if (value >= 0)
                _buffer.Remove(0, 1);
            return value;
        }
    }

    // One map per answer, shared by every binding and nested term. Heap addresses need not agree.
    private sealed class AnswerTerms
    {
        private readonly Dictionary<string, int> _variables = new(StringComparer.Ordinal);

        internal string Format(PrologValue value) =>
            value switch
            {
                PrologVariable variable => Variable(variable.Name),
                PrologCompound term => Name(term.Name) + "(" + string.Join(",", term.Arguments.Select(Format)) + ")",
                PrologAtom atom => Name(atom.Name),
                PrologString text => "string:" + Name(text.Value),
                PrologFloat number => "float:" + number.Value.ToString("R", CultureInfo.InvariantCulture),
                PrologInteger or PrologBigInteger or PrologRational => value.ToString()!,
                _ => throw new InvalidOperationException("Unsupported differential term."),
            };

        private string Variable(string name)
        {
            _variables.TryAdd(name, _variables.Count);
            return "$" + _variables[name].ToString(CultureInfo.InvariantCulture);
        }

        private static string Name(string name) =>
            name.Length > 0 && char.IsAsciiLetterLower(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? name
                : $"\"{JsonEncodedText.Encode(name)}\"";
    }
}
