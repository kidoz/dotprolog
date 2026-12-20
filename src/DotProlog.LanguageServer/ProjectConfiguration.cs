using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal sealed record ProjectConfiguration(
    string ProjectPath,
    PrologLanguageMode Mode,
    PrologFlagOverrides Flags,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Contracts
)
{
    internal IReadOnlyList<string> Mappings { get; init; } = [];
    internal string Manifest { get; init; } = "";
    internal string Framework { get; init; } = "";
    internal string Configuration { get; init; } = "";
    internal bool DefaultItems { get; init; }
    internal IReadOnlyList<ClrSelection> Selections { get; init; } = [];
    internal string RootNamespace { get; init; } = "DotProlog";

    internal bool HasSameAnalysisSettings(ProjectConfiguration other) =>
        DocumentSnapshot.KeyComparer.Equals(ProjectPath, other.ProjectPath)
        && Mode == other.Mode
        && Flags == other.Flags
        && RootNamespace == other.RootNamespace
        && Manifest == other.Manifest
        && Configuration == other.Configuration
        && Framework == other.Framework
        && DefaultItems == other.DefaultItems
        && Selections.SequenceEqual(other.Selections)
        && Sources.SequenceEqual(other.Sources, DocumentSnapshot.KeyComparer)
        && Contracts.SequenceEqual(other.Contracts, DocumentSnapshot.KeyComparer)
        && Mappings.SequenceEqual(other.Mappings, DocumentSnapshot.KeyComparer);

    internal static ProjectConfiguration Parse(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("MSBuild returned no project description.");
        var properties = root["Properties"]?.AsObject() ?? throw new InvalidDataException("MSBuild properties are missing.");
        string Property(string name) => properties[name]?.GetValue<string>() ?? string.Empty;
        if (!PrologLanguageModes.TryParse(Property("DotPrologLanguageMode"), out var mode))
            throw new InvalidDataException("The project must import DotProlog.Sdk and specify a valid DotPrologLanguageMode.");
        if (!PrologFlagOverrides.TryParse(Property("DotPrologFlags"), out var flags, out var error))
            throw new InvalidDataException(error);
        if (mode == PrologLanguageMode.StrictIso && flags.DoubleQuotes == DoubleQuotesMode.String)
            throw new InvalidDataException("double_quotes=string is unavailable in strict-iso mode.");
        if (Property("TargetFrameworks").Length != 0 && Property("TargetFramework").Length == 0)
            throw new InvalidDataException(
                "Multi-target projects require a single TargetFramework for language server evaluation."
            );
        var path = Property("MSBuildProjectFullPath");
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidDataException("MSBuild returned an invalid project path.");
        return new ProjectConfiguration(path, mode, flags, Items("PrologCompile"), Items("PrologContract"))
        {
            // Including the same mapping twice must report duplicate declarations, just as in an SDK build.
            Mappings = Items("PrologMapping", distinct: false),
            RootNamespace = Property("RootNamespace"),
            Manifest = Path.GetFullPath(
                Path.Combine(Property("IntermediateOutputPath"), "DotProlog.references.json"),
                Path.GetDirectoryName(path)!
            ),
            Configuration = Property("Configuration"),
            Framework = Property("TargetFramework"),
            DefaultItems = string.Equals(Property("EnableDefaultPrologItems"), "true", StringComparison.OrdinalIgnoreCase),
            Selections =
            [
                .. (root["Items"]?["PrologClrImport"]?.AsArray() ?? []).Select(item => new ClrSelection(
                    item?["Identity"]?.GetValue<string>() ?? "",
                    item?["Assembly"]?.GetValue<string>() ?? "",
                    item?["ReturnType"]?.GetValue<string>() ?? "",
                    item?["Predicate"]?.GetValue<string>() ?? "",
                    item?["Types"]?.GetValue<string>() ?? "",
                    item?["DefiningProjectFullPath"]?.GetValue<string>() ?? path
                )),
            ],
        };

        string[] Items(string name, bool distinct = true)
        {
            var items =
                root["Items"]?[name]?.AsArray() ?? throw new InvalidDataException($"MSBuild item list {name} is missing.");
            List<string> paths = [];
            foreach (var item in items)
            {
                var fullPath = item?["FullPath"]?.GetValue<string>() ?? string.Empty;
                if (!Path.IsPathFullyQualified(fullPath))
                    throw new InvalidDataException($"MSBuild returned an invalid {name} path.");
                paths.Add(Path.GetFullPath(fullPath));
            }
            return distinct ? [.. paths.Distinct(DocumentSnapshot.KeyComparer)] : [.. paths];
        }
    }
}
