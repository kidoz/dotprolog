using System.Globalization;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>A finite relation with an independent, ordered model of its solutions.</summary>
internal sealed class IndexProgram
{
    internal static readonly uint[] Seeds = [0, 1, 2, 31337, 65536, 20261218];
    private static readonly string[] Keys =
    [
        "red",
        "blue",
        "7",
        "7.0",
        "-3",
        "9223372036854775808",
        "f(a)",
        "f(b)",
        "[]",
        "[red]",
    ];

    private readonly record struct Clause(string Key, string Tag, bool Shared, bool Branch);

    private readonly Clause[] _clauses;
    internal string Name { get; }

    internal static IndexProgram[] Generate(params uint[] seeds) => [.. seeds.Select(seed => new IndexProgram(seed))];

    private IndexProgram(uint seed)
    {
        Name = "index_" + seed.ToString(CultureInfo.InvariantCulture);
        // Keep replay independent of the runtime's Random implementation. Include every key,
        // two identical clauses, and (on odd seeds) a wildcard interleaved with ground heads.
        var state = seed;
        int Next(int limit)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (int)((state >> 8) % (uint)limit);
        }

        _clauses = new Clause[31 + seed % 3];
        for (var i = 0; i < _clauses.Length; i++)
        {
            var key = i < Keys.Length ? Keys[i] : Keys[Next(Keys.Length)];
            _clauses[i] = new(key, "tag" + i.ToString(CultureInfo.InvariantCulture), Next(2) == 1, Next(4) == 0);
        }
        _clauses[^1] = _clauses[0];
        if ((seed & 1) != 0)
            _clauses[^2] = new("_", "wild", true, true);
        for (var i = _clauses.Length - 1; i > 0; i--)
        {
            var other = Next(i + 1);
            (_clauses[i], _clauses[other]) = (_clauses[other], _clauses[i]);
        }
    }

    internal string Source(bool renamed)
    {
        var (tag, left, right) = renamed ? ("Result", "Second", "First") : ("T", "X", "Y");
        var source = new StringBuilder();
        foreach (var clause in _clauses)
        {
            var head = clause.Branch ? tag : clause.Tag;
            var pair = clause.Shared ? $"{left}, {left}" : "_, _";
            var body = clause.Branch ? $" :- ({tag} = {clause.Tag} ; {tag} = again)" : "";
            source.AppendLine($"{Name}({clause.Key}, {head}, pair({pair})){body}.");
        }
        // Destructure the output in a second predicate so compiled calls cross a frame.
        var key = renamed ? "Lookup" : "K";
        source.AppendLine($"read_{Name}({key}, {tag}, {left}, {right}) :- {Name}({key}, {tag}, pair({left}, {right})).");
        return source.ToString();
    }

    // Only the anonymous head matches arbitrary ground keys. The key spellings are
    // canonical and pairwise non-unifiable, including 7 vs 7.0 and f(a) vs f(b).
    private IEnumerable<(string Tag, bool Shared)> Expected(string key)
    {
        foreach (var clause in _clauses)
        {
            if (key != "_" && clause.Key != "_" && key != clause.Key)
                continue;
            yield return (clause.Tag, clause.Shared);
            if (clause.Branch)
                yield return ("again", clause.Shared);
        }
    }

    internal static IEnumerable<string> Queries => Keys.Append("absent").Append("_");

    internal void AppendTrace(StringBuilder driver, StringBuilder expected, bool renamed)
    {
        foreach (var key in Queries)
        {
            var (tag, left, right) = Variables(renamed);
            var goal = $"read_{Name}({key}, {tag}, {left}, {right})";
            driver
                .AppendLine($"    write('{goal}'), nl,")
                .AppendLine($"    ({goal}, trace_answer({tag}, {left}, {right}), fail ; write(done), nl),");
            expected.AppendLine(goal);
            foreach (var answer in Expected(key))
                expected.AppendLine(answer.Tag + (answer.Shared ? " shared" : " distinct"));
            expected.AppendLine("done");
        }
    }

    private static (string Tag, string Left, string Right) Variables(bool renamed) =>
        renamed ? ("Answer", "B", "A") : ("Value", "L", "R");

    internal static string Route(string backend, bool indexed, bool renamed) =>
        $"{backend}-{(indexed ? "indexed" : "linear")}-{(renamed ? "renamed" : "original")}";

    internal static void Verify(
        IndexProgram[] programs,
        PrologLanguageMode mode,
        bool indexed,
        bool renamed,
        string backend,
        Func<PrologEngine, int[]>? install,
        CancellationToken token = default
    )
    {
        using var engine = new PrologEngine(mode) { Input = TextReader.Null };
        engine.Machine.CancellationToken = token;
        engine.Program.EmitFirstArgumentIndexing = indexed;
        if (install is null)
            engine.ConsultOrThrow(string.Concat(programs.Select(p => p.Source(renamed))), "index.pl");
        else if (engine.RunInitializers(install(engine)) != RunResult.Success)
            throw new InvalidOperationException("Index fixture failed to initialize.");

        var route = Route(backend, indexed, renamed);
        foreach (var program in programs)
        {
            var id = engine.Program.Symbols.InternFunctor(program.Name, 3);
            var entry = engine.Program.EntryPointOf(id);
            if (!engine.Program.IsDefined(id) || BytecodeProgram.IsCompiledTarget(entry) != (install is not null))
                throw new InvalidOperationException($"{mode}/{route} wrong target for {program.Name}/3.");
            if (install is null && (engine.Program.Code[entry] == (int)OpCode.EnterStatic) != indexed)
                throw new InvalidOperationException($"{mode}/{route} wrong index for {program.Name}/3.");

            foreach (var key in Queries)
            {
                token.ThrowIfCancellationRequested();
                program.CheckQuery(engine, key, renamed, $"{mode}/{route}");
            }
        }

        Record(programs, mode, route);
    }

    internal static void Record(IndexProgram[] programs, PrologLanguageMode mode, string route)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, $"index-{mode}-{route}.txt"), programs.Select(p => p.Name));
        }
    }

    internal void CheckQuery(PrologEngine engine, string key, bool renamed, string route)
    {
        var (tag, left, right) = Variables(renamed);
        var goal = $"read_{Name}({key}, {tag}, {left}, {right})";
        using var answers = engine.Query(goal).Solutions().GetEnumerator();
        var index = 1;
        foreach (var expected in Expected(key))
        {
            if (!answers.MoveNext())
                throw Failure($"expected {expected}, got exhaustion");
            var result = answers.Current;
            if (result[tag] is not PrologAtom atom || atom.Name != expected.Tag)
                throw Failure($"expected {expected.Tag}, got {result[tag]}");
            if (result[left] is not PrologVariable a || result[right] is not PrologVariable b)
                throw Failure($"expected unbound variables, got {result[left]}, {result[right]}");
            if ((a == b) != expected.Shared)
                throw Failure(expected.Shared ? "lost variable sharing" : "merged distinct variables");
            index++;
        }
        if (answers.MoveNext())
            throw Failure($"expected exhaustion, got {answers.Current[tag]}");

        InvalidOperationException Failure(string reason) => new($"{route} {goal} answer {index}: {reason}.\n{Source(renamed)}");
    }
}
