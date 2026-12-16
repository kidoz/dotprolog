using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.Benchmarks;

/// <summary>Execute indexed queries through exhaustion and consume every returned row number.</summary>
[MemoryDiagnoser]
public class IndexedQueryBenchmarks : IDisposable
{
    private PrologEngine _engine = null!;
    private PrologHost _host = null!;
    private PrologPredicate _item;
    private PrologQuery _query = null!;
    private PrologInput[] _inputs = null!;
    private Cell _key;
    private long[] _rows = null!;

    [Params(64, 4096)]
    public int Clauses { get; set; }

    [Params("Hit", "Miss", "Repeated", "Mixed", "Scan")]
    public string Workload { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        const string file = "indexed-query.pl";
        _engine = new PrologEngine { Input = TextReader.Null, Output = TextWriter.Null };
        var reload = Workload is "Repeated" or "Mixed";
        var scan = Workload == "Scan";
        var key = Workload switch
        {
            "Hit" => Clauses - 1,
            "Miss" => Clauses,
            "Repeated" or "Mixed" => 3,
            "Scan" => 0,
            _ => throw new InvalidOperationException("Unknown query workload."),
        };
        var facts = new string[Clauses];
        List<long> expected = [];
        for (var i = 0; i < Clauses; i++)
        {
            var value = reload ? i % 7 : i;
            var wildcard = Workload == "Mixed" && i % 13 == 0;
            facts[i] = wildcard ? $"item(_,{i})." : $"item({value},{i}).";
            if (scan || wildcard || value == key)
                expected.Add(i);
        }

        // Only a second consultation of the same file uses the reload index.
        if (reload)
            _engine.ConsultOrThrow("item(3,-1).", file);
        _engine.ConsultOrThrow(string.Join('\n', facts), file);
        _host = new PrologHost(_engine.Machine);
        _item = _host.Bind("item", 2);
        _query = _engine.Query(scan ? "item(Key, Row)" : $"item({key}, Row)");
        _inputs = [scan ? PrologInput.Output : PrologInput.Integer(key), PrologInput.Output];
        _key = Cell.Integer60(key);
        _rows = new long[Clauses];
        Check(MachineCall());
        Check(TypedHost());
        Check(QuerySolutions());

        void Check(int count)
        {
            if (count != expected.Count || !_rows.Take(count).SequenceEqual(expected))
                throw new InvalidOperationException($"Unexpected answers for {Workload} with {Clauses} clauses.");
            Array.Fill(_rows, -1L);
        }
    }

    [Benchmark]
    public int MachineCall()
    {
        var machine = _engine.Machine;
        machine.BeginCall();
        var key = _inputs[0].IsOutput ? machine.CreateVariable() : _key;
        var row = machine.CreateVariable();
        var result = machine.Call(_item.FunctorId, [key, row]);
        var count = 0;
        while (result == RunResult.Success)
        {
            _rows[count++] = machine.Dereference(row).Integer;
            result = machine.Redo();
        }
        if (result != RunResult.Failure)
            throw new InvalidOperationException("The query halted before exhaustion.");
        return count;
    }

    [Benchmark]
    public int TypedHost()
    {
        var count = 0;
        foreach (var answer in _host.CallAll(_item, _inputs))
            _rows[count++] = ((PrologInteger)answer[^1]).Value;
        return count;
    }

    [Benchmark]
    public int QuerySolutions()
    {
        var count = 0;
        foreach (var answer in _query.Solutions())
            _rows[count++] = ((PrologInteger)answer["Row"]).Value;
        return count;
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
