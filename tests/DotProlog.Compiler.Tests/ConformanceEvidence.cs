using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

internal static class ConformanceEvidence
{
    private static readonly Lock Gate = new();

    // Keep individual theory results, including duplicates, even if a later case fails.
    internal static void Passed(string suite, PrologLanguageMode mode, string route, string id)
    {
        if (Environment.GetEnvironmentVariable("DOTPROLOG_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory)
            return;

        lock (Gate)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{suite}-{mode}-{route}.txt");
            // The manifest separates IDs with spaces and uses # between a suite and its ID.
            File.AppendAllText(path, Uri.EscapeDataString(id) + "\n");
        }
    }
}
