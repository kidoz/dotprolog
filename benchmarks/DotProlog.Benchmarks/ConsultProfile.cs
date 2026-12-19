using System.Diagnostics;
using DotProlog.Compiler;

namespace DotProlog.Benchmarks;

/// <summary>Measures named source loads without running queued initializations.</summary>
internal static class ConsultProfile
{
    private static readonly string[] Sources =
    [
        "samples/PricingRules/pricing.pl",
        "samples/TextGrammar/text_grammar.pl",
        "samples/NaturalLanguage/natural_language.pl",
        "samples/GreymereAdventure/greymere_adventure.pl",
        "tests/conformance/iso_conformance.pl",
    ];

    internal static void Run()
    {
        var root = Program.FindRepositoryRoot();
        Console.WriteLine("source,operation,loads,median_us,median_bytes");
        foreach (var relativePath in Sources)
        {
            var path = Path.Combine(root, relativePath);
            var text = File.ReadAllText(path);
            Sample(relativePath, engine => engine.ConsultText(text, path), "text");
            Sample(relativePath, engine => engine.ConsultFile(path), "file");
            Sample(relativePath, engine => engine.ConsultFile(path), "reload", reload: true);
        }
    }

    private static void Sample(string source, Func<PrologEngine, LoadResult> consult, string operation, bool reload = false)
    {
        const int warmups = 3;
        const int loads = 11;
        var times = new double[loads];
        var bytes = new long[loads];
        for (var i = -warmups; i < loads; i++)
        {
            using var engine = new PrologEngine { Input = TextReader.Null, Output = TextWriter.Null };
            if (reload)
                Check(source, consult(engine));

            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            var result = consult(engine);
            var elapsed = Stopwatch.GetElapsedTime(start);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(source, result);
            if (i >= 0)
            {
                times[i] = elapsed.TotalMicroseconds;
                bytes[i] = allocated;
            }
        }
        Array.Sort(times);
        Array.Sort(bytes);
        Console.WriteLine(FormattableString.Invariant($"{source},{operation},{loads},{times[loads / 2]:F1},{bytes[loads / 2]}"));
    }

    private readonly record struct Counters(long Timestamp, long Bytes, int Gen0, int Gen2)
    {
        public static Counters Read() =>
            new(Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread(), GC.CollectionCount(0), GC.CollectionCount(2));

        public Phase Since(Counters start) =>
            new(
                Stopwatch.GetElapsedTime(start.Timestamp, Timestamp).TotalMicroseconds,
                Bytes - start.Bytes,
                Gen0 - start.Gen0,
                Gen2 - start.Gen2
            );
    }

    private readonly record struct Phase(double Us, long Bytes, int Gen0, int Gen2)
    {
        public string ToCsv() => FormattableString.Invariant($"{Us:F1},{Bytes},{Gen0},{Gen2}");
    }

    private readonly record struct ReloadSample(Phase Cycle, Phase Reload, Phase Construction, Phase FirstLoad);

    // Measure the full cycle too. An allocation change can move a collection
    // between setup and reload without changing the total number of collections.
    internal static void MeasureReloadGc()
    {
        const int warmups = 8;
        const int iterations = 40;
        var root = Program.FindRepositoryRoot();
        var samples = new ReloadSample[iterations];
        Console.WriteLine(
            "source,engine,iteration,cycle_us,cycle_gen0,cycle_gen2,reload_us,reload_bytes,reload_gen0,reload_gen2"
                + ",construct_us,construct_bytes,construct_gen0,construct_gen2,first_load_us,first_load_bytes,first_load_gen0,first_load_gen2"
        );
        foreach (var source in Sources)
            Measure(source, reuse: false);
        foreach (var source in Sources)
            Measure(source, reuse: true);

        void Measure(string source, bool reuse)
        {
            var path = Path.Combine(root, source);
            using var shared = reuse ? CreateEngine() : null;
            if (shared is not null)
                Check(source, shared.ConsultFile(path));

            for (var i = -warmups; i < iterations; i++)
            {
                var cycleStart = Counters.Read();
                using var fresh = reuse ? null : CreateEngine();
                var constructed = reuse ? cycleStart : Counters.Read();
                if (fresh is not null)
                    Check(source, fresh.ConsultFile(path));

                var reloadStart = reuse ? cycleStart : Counters.Read();
                var result = (shared ?? fresh!).ConsultFile(path);
                var end = Counters.Read();
                Check(source, result);
                if (i >= 0)
                    samples[i] = new ReloadSample(
                        end.Since(cycleStart),
                        end.Since(reloadStart),
                        constructed.Since(cycleStart),
                        reloadStart.Since(constructed)
                    );
            }

            var mode = reuse ? "reused" : "fresh";
            for (var i = 0; i < iterations; i++)
            {
                var s = samples[i];
                Console.WriteLine(
                    FormattableString.Invariant(
                        $"{source},{mode},{i},{s.Cycle.Us:F1},{s.Cycle.Gen0},{s.Cycle.Gen2},{s.Reload.ToCsv()},{s.Construction.ToCsv()},{s.FirstLoad.ToCsv()}"
                    )
                );
            }
        }

        static PrologEngine CreateEngine() => new() { Input = TextReader.Null, Output = TextWriter.Null };
    }

    private static void Check(string source, LoadResult result)
    {
        if (!result.Success || result.Halted)
            throw new InvalidOperationException(
                $"Consult failed for {source}. {string.Join(Environment.NewLine, result.Diagnostics)}"
            );
    }
}
