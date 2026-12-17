using System.Runtime.InteropServices;
using System.Text.Json;

namespace Integration.Tests;

/// <summary>Records actual observations in the generated managed or native process.</summary>
internal sealed class GeneratedConformanceReport
{
    private readonly List<(string Route, string Source, string Id, string Expectation, string? Failure)> cases = [];

    internal void Record(string route, string source, string id, string expectation, string? failure)
    {
        cases.Add((route, source, id, expectation, failure));
        if (failure is not null)
            Console.Error.WriteLine($"{route} | {source}#{id} | {failure}");
    }

    internal int Finish(string path, int expected)
    {
        var failed = cases.Count(test => test.Failure is not null);
        var passed = cases.Count - failed;
        using var output = File.Create(path);
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        LogtalkConformanceTests.WriteReportHeader(writer, "generated-csharp");
#if NATIVE_CONFORMANCE_RUNNER
        writer.WriteString("deployment", "nativeaot");
#else
        writer.WriteString("deployment", "managed");
#endif
        writer.WriteString("rid", RuntimeInformation.RuntimeIdentifier);
        writer.WriteString("mode", "strict-iso");
        writer.WriteString("double_quotes", "codes");
        writer.WriteStartObject("summary");
        writer.WriteNumber("total", cases.Count);
        writer.WriteNumber("passed", passed);
        writer.WriteNumber("failed", failed);
        writer.WriteEndObject();
        writer.WriteStartArray("cases");
        foreach (var test in cases)
        {
            writer.WriteStartObject();
            writer.WriteString("route", test.Route);
            writer.WriteString("source", test.Source);
            writer.WriteString("id", test.Id);
            writer.WriteString("expectation", test.Expectation);
            writer.WriteString("status", test.Failure is null ? "passed" : "failed");
            if (test.Failure is not null)
                writer.WriteString("failure", test.Failure);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        Console.WriteLine($"compiled-conformance: {passed}/{expected}, failed={failed}");
        return failed == 0 && passed == expected ? 0 : 1;
    }
}
