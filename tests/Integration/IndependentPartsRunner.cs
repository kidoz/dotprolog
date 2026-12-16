using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

// Also compiled into the standalone runner. Only the test host emits source or loads direct IL.
internal static class IndependentPartsRunner
{
    internal static PrologFlagOverrides Flags => new() { DoubleQuotes = DoubleQuotesMode.Codes };

    internal static string Prepare(PrologLanguageMode mode, string id, string source)
    {
        using var engine = new PrologEngine(mode, Flags);
        var loaded = engine.ConsultText(source, id);
        if (loaded.Success)
            return "accepted";

        var invalidRule = loaded.Diagnostics.FirstOrDefault(d => d.Id == CompilerDiagnosticIds.InvalidGrammarRule);
        if (invalidRule == null)
            throw new InvalidOperationException($"{id} ({mode}) {string.Join("; ", loaded.Diagnostics)}");
        return invalidRule.Message.Contains("predefined procedure", StringComparison.Ordinal)
            ? "predefined procedure"
            : "rejected";
    }

    internal readonly record struct MixedCall(string Source, string Caller, string Provider, int Arity, bool GeneratedCaller);

    internal static string Execute(
        PrologLanguageMode mode,
        Func<PrologEngine, int[]> install,
        MixedCall? mixed = null,
        CancellationToken token = default
    )
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode, Flags) { Input = TextReader.Null, Output = output };
        engine.Machine.CancellationToken = token;
        var initialization = install(engine);
        if (mixed is { } call)
        {
            var loaded = engine.ConsultText(call.Source, "consulted.pl");
            if (!loaded.Success)
                return string.Join("; ", loaded.Diagnostics);
            if (!HasTarget(engine.Program, call.Caller, 0, call.GeneratedCaller))
                return "Wrong or missing check/0 entry point";
            if (!HasTarget(engine.Program, call.Provider, call.Arity, !call.GeneratedCaller))
                return "Wrong or missing provider entry point";
        }
        var result = engine.RunInitializers(initialization);
        // Preserve the complete outcome on one report line, including unexpected trailing text.
        var text = output.ToString().ReplaceLineEndings("\\n");
        return result == RunResult.Success ? text : $"Initialization returned {result}, output '{text}'.";
    }

    private static bool HasTarget(BytecodeProgram program, string name, int arity, bool compiled)
    {
        var id = program.Symbols.InternFunctor(name, arity);
        return program.IsDefined(id) && BytecodeProgram.IsCompiledTarget(program.EntryPointOf(id)) == compiled;
    }
}
