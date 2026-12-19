using System.Globalization;
using System.Text.Json;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

public sealed partial class LocalIsoConformanceTests
{
    private static Dictionary<string, string[]> DifferentialCases()
    {
        Dictionary<string, string[]> cases = new(StringComparer.Ordinal);
        using var rows = new StringReader(Read("differential.tsv"));
        Assert.Equal("case\tclause\tpredicate\tevents", rows.ReadLine());
        while (rows.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            Assert.Matches(@"\A[a-z][a-z0-9_]*\z", fields[0]);
            var expected = fields[3..];
            Assert.Single(expected, item => item == "end");
            cases.Add("differential#" + fields[0], expected);
        }
        Assert.NotEmpty(cases);
        return cases;
    }

    public static TheoryData<string, PrologLanguageMode> DifferentialReplayCases()
    {
        TheoryData<string, PrologLanguageMode> rows = [];
        foreach (var (id, mode, route) in ReplayRows(DifferentialCases().Keys))
            if (route == "vm-il")
                rows.Add(new TheoryDataRow<string, PrologLanguageMode>(id, mode) { Label = $"{id} {mode} vm-il" });
        return rows;
    }

    [Theory]
    [MemberData(nameof(DifferentialReplayCases))]
    public void ReplayDifferentialCase(string id, PrologLanguageMode mode)
    {
        ArgumentNullException.ThrowIfNull(id);
        var expected = DifferentialCases()[id];
        var source = Read("differential.pl");
        var predicate = id["differential#".Length..];
        var vm = Observe(mode, predicate, source, false, expected.Length);
        var il = Observe(mode, predicate, source, true, expected.Length);
        var log = TestContext.Current.TestOutputHelper;
        // xUnit escapes tabs in XML. Use a labeled line for each event instead.
        foreach (var item in expected)
            log?.WriteLine("expected " + item);
        foreach (var item in vm)
            log?.WriteLine("vm " + item);
        foreach (var item in il)
            log?.WriteLine("il " + item);
        CheckTrace(id, mode, expected, vm, il);
    }

    [Theory]
    [InlineData("ordered", "colour(red).", "", 2)]
    [InlineData("alias", "X = Y.", "var(X), var(Y).", 1)]
    [InlineData("typed", "typed(1, 1.0).", "typed(1, 1).", 1)]
    [InlineData("throw_late", "throw(late(42))", "throw(late(43))", 2)]
    [InlineData("failed_effect", "write(failed)", "write(other)", 1)]
    [InlineData("throw_effect", "assertz(journal(before))", "true", 4)]
    public void DifferentialDetectsChangedIl(string name, string before, string after, int index)
    {
        ArgumentNullException.ThrowIfNull(before);
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var id = "differential#" + name;
        var expected = DifferentialCases()[id];
        var source = Read("differential.pl");
        var offset = source.IndexOf(before, StringComparison.Ordinal);
        Assert.True(offset >= 0);
        var changed = source.Remove(offset, before.Length).Insert(offset, after);
        var vm = Observe(mode, name, source, false, expected.Length);
        Assert.Equal(expected, vm);
        var il = Observe(mode, name, changed, true, expected.Length);
        var error = Assert.Throws<InvalidOperationException>(() => CheckTrace(id, mode, expected, vm, il));
        Assert.Contains($"{id} {mode} event {index} (backend mismatch)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DifferentialRejectsSharedExtraAnswer()
    {
        string[] actual = ["X=a Y=b", "end"];
        var error = Assert.Throws<InvalidOperationException>(() =>
            CheckTrace("differential#none", PrologLanguageMode.Modern, ["end"], actual, actual)
        );
        Assert.Contains("event 1 (shared mismatch)", error.Message, StringComparison.Ordinal);
    }

    private static string[] Observe(PrologLanguageMode mode, string predicate, string source, bool directIl, int limit)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var input = new StringReader("f(a).\nb.\n");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        return RunFixture(
            mode,
            directIl,
            [("differential.pl", source)],
            output,
            engine =>
            {
                RequireTarget(engine, predicate, 2, directIl);
                engine.Machine.CancellationToken = deadline.Token;
                engine.Input = input;
                List<string> events = [];
                // Catch only Prolog balls. Host faults, timeouts and diagnostics must fail the test.
                var query = engine.Query($"catch(({predicate}(X,Y), Kind = answer), Ball, Kind = thrown)");
                foreach (var solution in query.Solutions())
                {
                    FlushOutput();
                    var terms = new AnswerTerms();
                    events.Add(
                        solution["Kind"] switch
                        {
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
        );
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

    private static void CheckTrace(string id, PrologLanguageMode mode, string[] expected, string[] vm, string[] il)
    {
        for (var index = 0; index < Math.Max(expected.Length, Math.Max(vm.Length, il.Length)); index++)
        {
            var left = vm.ElementAtOrDefault(index);
            var right = il.ElementAtOrDefault(index);
            var wanted = expected.ElementAtOrDefault(index);
            if (left != right || left != wanted)
                throw new InvalidOperationException(
                    $"{id} {mode} event {index + 1} ({(left == right ? "shared mismatch" : "backend mismatch")})"
                        + $" | expected {wanted ?? "<missing>"} | vm {left ?? "<missing>"} | il {right ?? "<missing>"}"
                );
        }
    }
}
