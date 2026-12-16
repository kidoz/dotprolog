using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Benchmarks;

/// <summary>Separate reading an existing answer from capturing a new one.</summary>
[MemoryDiagnoser]
public class QueryBindingBenchmarks : IDisposable
{
    private PrologEngine _engine = null!;
    private PrologQuery _query = null!;
    private PrologSolution _answer = null!;
    private string[] _names = null!;

    [Params(1, 4, 5, 16, 64)]
    public int Variables { get; set; }

    private static string Goal(int width) => string.Join(',', Enumerable.Range(1, width).Select(i => $"X{i}={i}"));

    [GlobalSetup]
    public void Setup()
    {
        _engine = new PrologEngine();
        _query = _engine.Query(Goal(Variables));
        _answer = _query.FirstOrDefault()!;
        // Use names constructed independently of the parser.
        _names = Enumerable.Range(1, Variables).Select(i => $"X{i}").ToArray();
        if (!_query.VariableNames.SequenceEqual(_names) || ReadSaved() != Variables * (Variables + 1) / 2)
            throw new InvalidOperationException("Unexpected bindings or variable order.");
    }

    [Benchmark]
    public long ReadSaved() => Read(_answer);

    [Benchmark]
    public long CaptureAndRead() => Read(_query.FirstOrDefault()!);

    private long Read(PrologSolution answer)
    {
        long sum = 0;
        foreach (var name in _names)
            sum += ((PrologInteger)answer[name]).Value;
        return sum;
    }

    // Compilation appends code to the engine. Keep the number of queries fixed.
    internal static void MeasureSetup()
    {
        const int warmups = 64;
        const int queries = 128;
        Console.WriteLine("variables,queries,bytes_per_query,bytes_per_read");
        foreach (var width in new[] { 0, 1, 2, 4, 5, 16, 64 })
        {
            using var engine = new PrologEngine();
            var goal = width == 0 ? "true" : Goal(width);
            var user = engine.Program.UserReaderState;
            long allocated = 0;
            long read = 0;
            for (var i = 0; i < warmups + queries; i++)
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                var query = engine.Query(goal);
                if (i >= warmups)
                    allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                if (query.VariableNames.Count != width || !query.Prove())
                    throw new InvalidOperationException("Unexpected compiled query.");

                // Measure the reader in isolation with the same operator table and flags.
                start = GC.GetAllocatedBytesForCurrentThread();
                var parsed = TermReader.ReadTerm(
                    goal,
                    operators: user.Operators,
                    characterConversions: user.CharacterConversions,
                    flags: user.Flags
                );
                if (i >= warmups)
                    read += GC.GetAllocatedBytesForCurrentThread() - start;
                if (!parsed.Success || parsed.Clauses.Count != 1)
                    throw new InvalidOperationException("Unexpected parsed query.");
            }
            Console.WriteLine($"{width},{queries},{(double)allocated / queries},{(double)read / queries}");
        }
    }

    [GlobalCleanup]
    public void Cleanup() => Dispose();

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            _engine?.Dispose();
    }
}
