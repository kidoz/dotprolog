using System.Diagnostics;
using DotProlog.Compiler;

namespace DotProlog.Benchmarks;

/// <summary>Measures named source loads on fresh engines without running queued initializations.</summary>
internal static class ConsultProfile
{
    internal static void Run()
    {
        var root = Program.FindRepositoryRoot();
        Console.WriteLine("source,operation,loads,median_us,median_bytes");
        Measure("samples/PricingRules/pricing.pl");
        Measure("samples/TextGrammar/text_grammar.pl");
        Measure("samples/NaturalLanguage/natural_language.pl");
        Measure("samples/GreymereAdventure/greymere_adventure.pl");
        Measure("tests/conformance/iso_conformance.pl");

        void Measure(string relativePath)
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
                Check(consult(engine));

            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            var result = consult(engine);
            var elapsed = Stopwatch.GetElapsedTime(start);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(result);
            if (i >= 0)
            {
                times[i] = elapsed.TotalMicroseconds;
                bytes[i] = allocated;
            }
        }
        Array.Sort(times);
        Array.Sort(bytes);
        Console.WriteLine(FormattableString.Invariant($"{source},{operation},{loads},{times[loads / 2]:F1},{bytes[loads / 2]}"));

        void Check(LoadResult result)
        {
            if (!result.Success || result.Halted)
                throw new InvalidOperationException(
                    $"Consult failed for {source}. {string.Join(Environment.NewLine, result.Diagnostics)}"
                );
        }
    }
}
