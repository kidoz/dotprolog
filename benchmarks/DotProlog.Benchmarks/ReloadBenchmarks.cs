using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.Benchmarks;

/// <summary>Named source replacement with new clauses or previously published versions.</summary>
[MemoryDiagnoser]
public class ReloadBenchmarks : IDisposable
{
    private const int Versions = 64;
    private const string FileName = "reload.pl";
    private readonly string[] _sources = new string[Versions];
    private PrologEngine _engine = null!;

    [Params(3, 64)]
    public int Clauses { get; set; }

    [Params(false, true)]
    public bool Replay { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        for (var version = 0; version < Versions; version++)
        {
            var first = version * Clauses + 1;
            _sources[version] = string.Join('\n', Enumerable.Range(first, Clauses).Select(i => $"item({i})."));
        }

        _engine = CreateEngine();
        Reload();
        var program = _engine.Program;
        var code = program.CodeLength;
        var constants = program.ConstantCount;
        var host = new PrologHost(_engine.Machine);
        var item = host.Bind("item", 1);
        for (var version = 0; version < Versions; version++)
        {
            _engine.ConsultOrThrow(_sources[version], FileName);
            var expected = Enumerable.Range(version * Clauses + 1, Clauses).Select(i => $"{i}");
            var actual = host.CallAll(item, PrologInput.Output).Select(row => row[0].ToString());
            if (!expected.SequenceEqual(actual))
                throw new InvalidOperationException("Reload changed the answers or their order.");
        }
        if (program.CodeLength != code || program.ConstantCount != constants)
            throw new InvalidOperationException("Replaying published definitions grew the program.");
    }

    private static PrologEngine CreateEngine()
    {
        var engine = new PrologEngine { Input = TextReader.Null, Output = TextWriter.Null };
        engine.ConsultOrThrow("item(0).", FileName);
        return engine;
    }

    [IterationSetup]
    public void Reset()
    {
        // Bound each growth measurement to one batch. The replay case keeps
        // the fully populated lookup from setup.
        if (!Replay)
        {
            _engine.Dispose();
            _engine = CreateEngine();
        }
    }

    [Benchmark(OperationsPerInvoke = Versions)]
    public void Reload()
    {
        foreach (var source in _sources)
            _engine.ConsultOrThrow(source, FileName);
    }

    // Measure index construction separately from parsing and clause emission.
    internal static void MeasureIndexes()
    {
        const int clauses = 64;
        const int versions = 2048;
        Console.WriteLine("keys,clauses,versions,allocated_bytes,distinct_key_arrays");
        string[] shapes = ["stable", "four", "mixed", "changed", "fresh", "scattered", "duplicates", "wildcards"];
        foreach (var shape in shapes)
        {
            var program = new BytecodeProgram();
            var keys = Enumerable.Repeat(ClauseIndexing.AnyKey, clauses).ToArray();
            var addresses = Enumerable.Range(1, clauses).ToArray();
            long allocated = 0;
            for (var v = 0; v < versions; v++)
            {
                for (var i = 0; i < clauses; i++)
                {
                    addresses[i] = v * clauses + i + 1;
                    keys[i] = shape switch
                    {
                        "four" => Cell.Integer60((i + v % 4) % clauses),
                        "mixed" => i % 13 == 0 ? ClauseIndexing.AnyKey : Cell.Integer60(i % 7),
                        "changed" when i == clauses - 1 => Cell.Integer60(clauses + v),
                        "fresh" => Cell.Integer60(v * clauses + i),
                        "scattered" => Cell.Integer60(((long)v * clauses + i) * 7919 % 16777213),
                        "duplicates" => Cell.Integer60(v * clauses + i % 7),
                        "wildcards" => i % 13 == 0 ? ClauseIndexing.AnyKey : Cell.Integer60(v * clauses + i),
                        _ => Cell.Integer60(i),
                    };
                }

                var start = GC.GetAllocatedBytesForCurrentThread();
                program.AddReloadIndex(addresses, keys);
                allocated += GC.GetAllocatedBytesForCurrentThread() - start;
            }

            // These large tables span full arrays. Count distinct backing
            // storage by identity, outside the measured construction loop.
            List<BytecodeProgram.StaticClauseIndex> representatives = [];
            for (var v = 0; v < versions; v++)
            {
                var table = program.StaticIndex(v);
                if (table.Addresses[0] != v * clauses + 1)
                    throw new InvalidOperationException("Reload changed an earlier clause address.");
                if (!representatives.Exists(other => other.Keys.Overlaps(table.Keys)))
                    representatives.Add(table);
            }
            Console.WriteLine($"{shape},{clauses},{versions},{allocated},{representatives.Count}");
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
