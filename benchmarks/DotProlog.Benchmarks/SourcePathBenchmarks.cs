using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;

namespace DotProlog.Benchmarks;

/// <summary>Cost of resolving one source path as the number of unrelated entries grows.</summary>
[MemoryDiagnoser]
public class SourcePathBenchmarks
{
    private DirectoryInfo _directory = null!;
    private string _exact = string.Empty;
    private string _otherCase = string.Empty;
    private string _missing = string.Empty;

    [Params(0, 1024)]
    public int Siblings { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _directory = Directory.CreateTempSubdirectory("dotprolog-lookup-");
        for (var i = 0; i < Siblings; i++)
            File.WriteAllText(Path.Combine(_directory.FullName, $"sibling-{i}.pl"), string.Empty);

        _exact = Path.Combine(_directory.FullName, "Rules.pl");
        _otherCase = Path.Combine(_directory.FullName, "rules.pl");
        _missing = Path.Combine(_directory.FullName, "absent.pl");
        File.WriteAllText(_exact, string.Empty);
    }

    [GlobalCleanup]
    public void Cleanup() => _directory.Delete(recursive: true);

    [Benchmark]
    public string Exact() => SourcePath.Canonical(_exact);

    [Benchmark]
    public string OtherCase() => SourcePath.Canonical(_otherCase);

    [Benchmark]
    public string Missing() => SourcePath.Canonical(_missing);
}
