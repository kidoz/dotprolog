using BenchmarkDotNet.Attributes;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Benchmarks;

/// <summary>Separates reading large sources from lowering already parsed clauses.</summary>
[MemoryDiagnoser]
public class LargeSourceBenchmarks
{
    private readonly BytecodeProgram _reader = new();
    private string _source = string.Empty;
    private IReadOnlyList<SyntaxTerm> _clauses = [];

    [Params("iso", "distinct", "repeated", "list")]
    public string Shape { get; set; } = "iso";

    [GlobalSetup]
    public void Setup()
    {
        _source = Shape switch
        {
            "iso" => File.ReadAllText(Path.Combine(Program.FindRepositoryRoot(), "tests/conformance/iso_conformance.pl")),
            "distinct" => string.Concat(Enumerable.Range(0, 2000).Select(i => $"f{i}(atom{i},name{i},item{i}).\n")),
            "repeated" => string.Concat(Enumerable.Repeat("triple(aa,bb,cc).\n", 1536)),
            "list" => $"f([{string.Join(',', Enumerable.Repeat("a", 20000))}]).\n",
            _ => throw new InvalidOperationException(Shape),
        };
        _clauses = Read();
        _ = Compile();
    }

    [Benchmark]
    public IReadOnlyList<SyntaxTerm> Read()
    {
        var parsed = TermReader.ReadProgram(_source, operators: _reader.Operators, flags: _reader.Flags);
        if (!parsed.Success)
            throw new InvalidOperationException($"Failed to read {Shape}.");
        return parsed.Clauses;
    }

    [Benchmark]
    public int Compile()
    {
        var program = new BytecodeProgram();
        var loaded = new ProgramLoader(program).Load(_clauses);
        if (!loaded.Success)
            throw new InvalidOperationException($"Failed to compile {Shape}.");
        return program.CodeLength;
    }
}
