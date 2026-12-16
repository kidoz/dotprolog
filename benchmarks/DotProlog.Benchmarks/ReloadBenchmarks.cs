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
