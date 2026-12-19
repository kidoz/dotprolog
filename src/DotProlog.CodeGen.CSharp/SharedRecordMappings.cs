using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

/// <summary>A project's shared CLR record layouts, resolved once for all its contracts.</summary>
public sealed class SharedRecordMappings
{
    private SharedRecordMappings(ContractMappingReader? reader, List<Diagnostic> diagnostics)
    {
        Diagnostics = diagnostics.AsReadOnly();
        Records = reader?.SharedRecords() ?? new Dictionary<string, (ImportType, string?)>(StringComparer.Ordinal);
    }

    internal IReadOnlyDictionary<string, (ImportType Type, string? File)> Records { get; }

    /// <summary>The number of successfully resolved shared mappings.</summary>
    public int Count => Records.Count;

    /// <summary>Syntax and resolution diagnostics with their original file positions.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether the complete set of files was read successfully.</summary>
    public bool Success => !Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>Reads mapping files supplied by the host. References may cross files in any order.</summary>
    public static SharedRecordMappings Read(
        IReadOnlyList<(string Name, string Text)> files,
        PrologLanguageMode languageMode = PrologLanguageMode.Modern
    )
    {
        ArgumentNullException.ThrowIfNull(files);
        return ReadCore(files, languageMode, static (text, name) => TermReader.ReadProgram(text, name));
    }

    internal static SharedRecordMappings ReadCore<T>(
        IReadOnlyList<(string Name, T Input)> files,
        PrologLanguageMode languageMode,
        Func<T, string, ParseResult> parse,
        Action<ImportType, string, IReadOnlyList<SourceSpan>>? recordFields = null
    )
    {
        List<Diagnostic> diagnostics = [];
        var reader = new ContractMappingReader(diagnostics, null, recordFields: recordFields);
        foreach (var (name, input) in files.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (languageMode == PrologLanguageMode.StrictIso)
            {
                diagnostics.Add(
                    new Diagnostic(
                        CodeGenDiagnosticIds.InvalidMappingFile,
                        DiagnosticSeverity.Error,
                        "Shared record mappings require Modern mode.",
                        SourceSpan.None,
                        name
                    )
                );
                return new SharedRecordMappings(null, diagnostics);
            }
            var parsed = parse(input, name);
            diagnostics.AddRange(parsed.Diagnostics);
            if (!parsed.Success || !reader.Collect(parsed.Clauses, name, sharedFile: true))
                return new SharedRecordMappings(null, diagnostics);
        }

        return new SharedRecordMappings(reader.ResolveDeclarations() ? reader : null, diagnostics);
    }
}
