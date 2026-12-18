using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Benchmarks;

/// <summary>Front-end cost: reading source into terms, and lowering those terms to bytecode.</summary>
[MemoryDiagnoser]
public class ReaderBenchmarks
{
    private string _source = string.Empty;

    [Params(1, 20)]
    public int Repetitions { get; set; }

    [GlobalSetup]
    public void Setup() => _source = string.Join("\n", Enumerable.Range(0, Repetitions).Select(CopyWithSuffix));

    /// <summary>Renames the predicates so each copy is a distinct predicate rather than extra clauses.</summary>
    private static string CopyWithSuffix(int index) =>
        BenchmarkPrograms
            .NaiveReverse.Replace("app(", $"app{index}(", StringComparison.Ordinal)
            .Replace("nrev(", $"nrev{index}(", StringComparison.Ordinal)
            .Replace("mklist(", $"mklist{index}(", StringComparison.Ordinal);

    [Benchmark]
    public int ReadProgram() => TermReader.ReadProgram(_source).Clauses.Count;

    internal static void MeasureChains()
    {
        var program = new BytecodeProgram();
        Console.WriteLine("shape,length,reads,bytes_per_read,first_read_bytes");
        foreach (var length in new[] { 1, 2, 3, 4, 5, 8, 9, 64, 84, 85, 1024, 20000 })
        {
            var goals = string.Join(',', Enumerable.Repeat("x=1", length));
            var atoms = string.Join(',', Enumerable.Repeat("a", length));
            Measure("conjunction", goals, length);
            Measure("alternatives", goals.Replace(',', ';'), length);
            Measure("list", $"[{atoms}]", length);
            Measure("arguments", $"f({atoms})", length);
        }

        void Measure(string shape, string source, int length)
        {
            const int warmups = 3;
            var reads = Math.Max(2, 8192 / length);
            long allocated = 0;
            long firstRead = 0;
            for (var i = 0; i < warmups + reads; i++)
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                var parsed = TermReader.ReadTerm(
                    source,
                    operators: program.Operators,
                    characterConversions: program.CharacterConversions,
                    flags: program.Flags
                );
                var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                if (i == 0)
                    firstRead = bytes;
                if (i >= warmups)
                    allocated += bytes;
                if (!parsed.Success || parsed.Clauses.Count != 1)
                    throw new InvalidOperationException($"Failed to read {shape} of length {length}.");
            }
            Console.WriteLine($"{shape},{length},{reads},{(double)allocated / reads},{firstRead}");
        }
    }

    [Benchmark]
    public bool Consult()
    {
        using var engine = new PrologEngine();
        return engine.ConsultText(_source).Success;
    }
}
