using DotProlog.Runtime;

namespace DotProlog.Runtime.Tests;

public sealed class BuiltinRegistryTests
{
    [Fact]
    public void DisplayNamesKeepTheRegisteredTextWhenAtomInterningRepairsIt()
    {
        var symbols = new SymbolTable();
        var registry = new BuiltinRegistry(symbols);
        var original = registry.Register("a\uD800b", 1, static _ => true);
        var repaired = registry.Register("a\uFFFDb", 1, static _ => false);

        Assert.True(registry.TryGetId(symbols.InternFunctor("a\uD800b", 1), out var current));
        Assert.Equal(repaired, current);
        Assert.Equal("a\uD800b/1", registry.NameOf(original));
        Assert.Equal("a\uFFFDb/1", registry.NameOf(repaired));
    }

    [Fact]
    public void CoreRegistrationPreservesExistingIdsAndAllowsMoreBuiltins()
    {
        var program = new BytecodeProgram();
        var registry = program.Builtins;
        var symbols = program.Symbols;
        var halt = symbols.InternFunctor("halt", 1);
        var first = registry.Register("custom/name", 12, static _ => true);
        CoreBuiltins.RegisterAll(program);
        Assert.True(registry.TryGetId(halt, out var haltId));
        Assert.True(registry.TryGetId(symbols.InternFunctor("halt", 0), out var haltZeroId));

        for (var i = 0; i < 512; i++)
        {
            var id = registry.Register($"extra{i}", 1, static _ => true);
            Assert.True(registry.TryGetId(symbols.InternFunctor($"extra{i}", 1), out var found));
            Assert.Equal(id, found);
            Assert.Equal($"extra{i}/1", registry.NameOf(id));
        }

        Assert.Equal("custom/name/12", registry.NameOf(first));
        Assert.Equal("true/0", registry.NameOf(first + 1));
        Assert.Equal("halt/0", registry.NameOf(haltZeroId));
        Assert.Equal("halt/1", registry.NameOf(haltId));
        Assert.True(registry.TryGetId(halt, out var current));
        Assert.Equal(haltId, current);
    }

    [Fact]
    public void ReplacingABuiltinPreservesTheOriginalImplementationAndRetryById()
    {
        var symbols = new SymbolTable();
        var registry = new BuiltinRegistry(symbols);
        PrologBuiltin original = static _ => true;
        PrologRetry retry = static (_, state) => state == 1;
        PrologBuiltin replacement = static _ => false;
        var previous = registry.RegisterNondeterministic("/", 2, original, retry);
        var next = registry.Register("/", 2, replacement);

        Assert.Equal(1, registry.DistinctFunctorCount);
        Assert.True(registry.TryGetId(symbols.InternFunctor("/", 2), out var current));
        Assert.Equal(next, current);
        Assert.Equal("//2", registry.NameOf(previous));
        Assert.Equal("//2", registry.NameOf(next));
        Assert.Same(original, registry.Implementation(previous));
        Assert.Same(retry, registry.Retry(previous));
        Assert.Same(replacement, registry.Implementation(next));
        var error = Assert.Throws<PrologException>(() => registry.Retry(next));
        Assert.Equal("//2 is not a nondeterministic builtin.", error.Message);
    }
}
