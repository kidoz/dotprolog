using BenchmarkDotNet.Attributes;
using DotProlog.Runtime;

namespace DotProlog.Benchmarks;

/// <summary>Bound clause selection and retries without parsing or running the clause body.</summary>
[MemoryDiagnoser]
public class StaticIndexBenchmarks
{
    private const int Requests = 1024;
    private readonly Cell[] _calls = new Cell[Requests];
    private readonly int[] _starts = new int[Requests];
    private BytecodeProgram.StaticClauseIndex _table = null!;

    [Params(64, 4096)]
    public int Clauses { get; set; }

    [Params("Public", "Repeated", "Mixed")]
    public string Workload { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        var program = new BytecodeProgram();
        var addresses = Enumerable.Range(1, Clauses).ToArray();
        var keys = new Cell[Clauses];
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = Workload switch
            {
                "Public" => Cell.Integer60(i),
                "Mixed" when i % 13 == 0 => ClauseIndexing.AnyKey,
                _ => Cell.Integer60(i % 7),
            };
        }
        var id =
            Workload == "Public" ? program.AddStaticIndex(addresses, keys) : program.AddReloadIndex([.. addresses], [.. keys]);
        _table = program.StaticIndex(id);

        for (var i = 0; i < Requests; i++)
        {
            var key = keys[i / 2 * 7919 % Clauses];
            _calls[i] =
                i % 2 == 0 ? Cell.Integer60(-100 - i)
                : key.IsReference ? Cell.Integer60(3)
                : key;
            _starts[i] = (i * 3571 + 17) % Clauses;
            var first = Check(0, _calls[i]);
            if (first >= 0)
                Check(first + 1, _calls[i]);
            Check(_starts[i], _calls[i]);
        }

        int Check(int from, Cell key)
        {
            var expected = ClauseIndexing.NextMatch(keys, from, key);
            if (expected != _table.NextMatch(from, key))
                throw new InvalidOperationException("Clause selection disagrees with linear search.");
            return expected;
        }
    }

    [Benchmark(OperationsPerInvoke = Requests)]
    public int FirstAndNext()
    {
        var sum = 0;
        foreach (var key in _calls)
        {
            var first = _table.NextMatch(0, key);
            sum += first;
            if (first >= 0)
                sum += _table.NextMatch(first + 1, key);
        }
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Requests)]
    public int FromVaryingPosition()
    {
        var sum = 0;
        for (var i = 0; i < Requests; i++)
            sum += _table.NextMatch(_starts[i], _calls[i]);
        return sum;
    }
}
