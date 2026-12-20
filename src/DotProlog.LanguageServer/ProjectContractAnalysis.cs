using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal static class ProjectContractAnalysis
{
    internal static (
        PrologLintOptions Options,
        bool Complete,
        Dictionary<(string File, string Name), ImportType> Records
    ) Analyze(
        ProjectConfiguration project,
        IReadOnlyDictionary<string, ParseResult> declarations,
        IReadOnlyDictionary<string, string> selectionTexts,
        IReadOnlyList<PrologLintSource> units,
        ContractPredicates predicates,
        List<Diagnostic> findings,
        CancellationToken cancellationToken
    )
    {
        Dictionary<(string File, string Name), ImportType> records = [];
        if (project.Mappings.Count == 0 && project.Contracts.Count == 0 && project.Selections.Count == 0)
            return (PrologLintOptions.SemanticOnly, false, records);

        // A partial mapping set would turn one unreadable file into unknown names in every contract.
        List<(string Name, ParseResult Input)> files = [];
        foreach (var path in project.Mappings)
        {
            if (!declarations.TryGetValue(path, out var parsed))
                return (PrologLintOptions.SemanticOnly, false, records);
            files.Add((path, parsed));
        }
        cancellationToken.ThrowIfCancellationRequested();
        var mappings = SharedRecordMappings.ReadCore(files, project.Mode, static (parsed, _) => parsed, predicates.RecordFields);
        findings.AddRange(mappings.Diagnostics);
        if (!mappings.Success)
            return (PrologLintOptions.SemanticOnly, false, records);
        foreach (var (name, entry) in mappings.Records)
            if (entry.File is { } file)
                records[(file, name)] = entry.Type;

        // Match the SDK's pairing rule, including linked sources outside the project directory.
        var comparer =
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var sources = project.Sources.ToLookup(path => path, comparer);
        HashSet<PredicateIndicator> imports = [];
        var validContracts = 0;
        var validSelections = 0;
        foreach (var selection in project.Selections)
        {
            if (!selectionTexts.TryGetValue(selection.Path, out var text))
                continue;
            if (selection.Resolve(text, mappings, project.Mode, findings.Add) is not { } method)
                continue;
            predicates.AddSelection(selection, method);
            imports.Add(new PredicateIndicator(method.PredicateName, method.Signature.Count));
            validSelections++;
        }
        foreach (var path in project.Contracts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!declarations.TryGetValue(path, out var parsed))
                continue;
            var expected = Path.ChangeExtension(path, ".pl");
            if (sources[expected].Count() != 1)
            {
                findings.Add(
                    new Diagnostic(
                        CodeGenDiagnosticIds.MissingModuleDeclaration,
                        DiagnosticSeverity.Error,
                        $"Expected exactly one PrologCompile item at '{expected}' for this contract.",
                        SourceSpan.None,
                        path
                    )
                );
                continue;
            }
            var result = ContractReader.ReadParsed(
                parsed,
                project.RootNamespace,
                path,
                project.Mode,
                mappings,
                out var locals,
                predicates.RecordFields
            );
            if (locals is not null)
                foreach (var (name, type) in locals)
                    records[(path, name)] = type;
            findings.AddRange(result.Diagnostics);
            if (result.Contract is not { } contract)
                continue;

            validContracts++;
            predicates.Add(path, sources[expected].Single(), parsed, contract, cancellationToken);
            foreach (var import in contract.Imports)
                imports.Add(new PredicateIndicator(import.PredicateName, import.Signature.Count));
            cancellationToken.ThrowIfCancellationRequested();
            if (contract.Exports.Count > 0)
                findings.AddRange(PrologContractLinter.Analyze(units, contract, path, PrologLintOptions.SemanticOnly));
        }

        return (
            PrologLintOptions.SemanticOnly with
            {
                ForeignPredicates = imports,
            },
            validContracts == project.Contracts.Count && validSelections == project.Selections.Count,
            records
        );
    }
}
