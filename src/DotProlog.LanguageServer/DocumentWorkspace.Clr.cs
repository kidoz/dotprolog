using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer;

internal sealed partial class DocumentWorkspace
{
    private ClrCatalog? _catalog;

    internal JsonArray Implementation(string uri, int line, int character)
    {
        var path = DocumentSnapshot.Key(uri);
        if (
            !EditConfigurationCurrent
            || project is null
            || _catalog is null
            || !_catalog.Current()
            || Contracts is not { DeclarationsComplete: true } contracts
            || !_outlines.TryGetValue(path, out var outline)
            || outline.Positions.Offset(line, character) is not { } offset
        )
            return [];
        ContractImport? method = null;
        if (NavigationSites.At(outline, offset) is { Module: ContractPredicates.ForeignModule } site)
            method = contracts.Methods.GetValueOrDefault(new PredicateIndicator(site.Name, site.Arity));
        else if (contracts.Contains(path))
        {
            foreach (var (key, import) in contracts.Methods)
                if (
                    import is not null
                    && contracts.Import(key.Name, key.Arity)?.Site.FileName == path
                    && import.AssemblyName is null
                    && offset >= import.MethodSpan.Start
                    && offset < import.MethodSpan.Start + import.MethodSpan.Length
                )
                {
                    method = import;
                    break;
                }
        }
        if (
            method is not null
            && _catalog.Find(method) is { } entry
            && ClrSource.Location(entry, project.ProjectPath) is { } location
        )
            return new JsonArray(location);
        return [];
    }

    internal JsonNode ClrMethods(
        string uri,
        string query,
        bool build,
        bool framework,
        bool prepare,
        string assembly,
        string result,
        string predicate,
        string[] types
    )
    {
        if (project is null || project.Mode != PrologLanguageMode.Modern)
            throw new AnalysisRequestException("Select a Modern DotProlog project.");
        if (!EditConfigurationCurrent || _catalog is null || !_catalog.Current())
            throw new AnalysisRequestException("Build the selected project and configuration to refresh its CLR references.");
        var path = DocumentSnapshot.Key(uri);
        var source = project.Sources.Contains(path, DocumentSnapshot.KeyComparer);
        if (!source && !project.Contracts.Contains(path, DocumentSnapshot.KeyComparer))
            throw new AnalysisRequestException("Open a source or contract in the selected project.");
        var contract = source ? Path.ChangeExtension(path, ".dpli") : path;
        var create = !project.Contracts.Contains(contract, DocumentSnapshot.KeyComparer);
        if (
            !build
            && create
            && (
                !project.DefaultItems
                || File.Exists(contract)
                || Path.GetRelativePath(Path.GetDirectoryName(project.ProjectPath)!, contract)
                    .StartsWith("..", StringComparison.Ordinal)
            )
        )
            throw new AnalysisRequestException("Add a paired PrologContract item before inserting an import.");
        if (Contracts is { DeclarationsComplete: false })
            throw new AnalysisRequestException("Repair the project declarations before generating an import.");
        var records = Contracts?.RecordChoices(build ? null : contract).ToArray() ?? [];
        var candidates = _catalog.Methods.Where(e => framework || !e.Asset.Framework);
        if (prepare)
            candidates = candidates.Where(e =>
                e.Asset.Index.Assembly == assembly && e.Method.Identity == query && e.Method.Signature[^1] == result
            );
        else
            candidates = candidates.Where(e =>
                e.Method.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.Method.Type.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.Asset.Index.Assembly.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (e.Method.Type + "." + e.Method.Name).Contains(query, StringComparison.OrdinalIgnoreCase)
            );
        JsonArray rows = [];
        foreach (
            var entry in candidates
                .OrderBy(e => e.Asset.Index.Assembly, StringComparer.Ordinal)
                .ThenBy(e => e.Method.Identity, StringComparer.Ordinal)
                .Take(100)
        )
        {
            var method = entry.Method;
            var choices = method.Signature.Select(name => ClrSelection.Choices(name, records)).ToArray();
            var reason = entry.Reason;
            // XML escaping alone does not prevent MSBuild expression expansion.
            if (
                build
                && (
                    entry.Asset.Index.Assembly.Any(c => !char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-' or ' '))
                    || choices.SelectMany(group => group).Any(value => value.IndexOfAny(['$', '@', '%', ';', ',', '*', '?']) >= 0)
                )
            )
                reason = "This assembly or mapping name cannot be written as a literal project selection.";
            for (var i = 0; i < choices.Length; i++)
                if (choices[i].Length == 0)
                    reason ??= "Unsupported type or missing mapping for " + method.Signature[i];
            if (prepare)
            {
                if (reason != null)
                    throw new AnalysisRequestException(reason);
                if (
                    types.Length != choices.Length
                    || types.Where((value, i) => !choices[i].Contains(value, StringComparer.Ordinal)).Any()
                )
                    throw new AnalysisRequestException("The selected type mappings changed. Select the method again.");
                if (
                    predicate.Length == 0
                    || !char.IsLower(predicate[0])
                    || !predicate.All(c => char.IsLetterOrDigit(c) || c == '_')
                )
                    throw new AnalysisRequestException("Use a lowercase predicate name with letters, digits or underscores.");
                var key = new PredicateIndicator(predicate, types.Length);
                if (
                    Contracts?.Methods.ContainsKey(key) == true
                    || _outlines.Values.Any(o => o.Symbols.Any(s => s.Name == predicate && s.Arity == types.Length))
                )
                    throw new AnalysisRequestException($"{key} is already declared. Use another name or go to its definition.");
                var xml = new XElement(
                    "PrologClrImport",
                    new XAttribute("Include", method.Identity),
                    new XAttribute("Assembly", assembly),
                    new XAttribute("ReturnType", result),
                    new XAttribute("Predicate", predicate),
                    new XAttribute("Types", string.Join(',', types))
                );
                var declaration = ClrSelection.Format(method.Type, method.Name, predicate, types);
                return new JsonObject
                {
                    ["uri"] = new Uri(build ? project.ProjectPath : contract).AbsoluteUri,
                    ["create"] = !build && create,
                    ["text"] = build ? xml.ToString() : declaration,
                    ["module"] = Path.GetFileNameWithoutExtension(contract),
                };
            }
            JsonArray mappingChoices = [];
            foreach (var choice in choices)
            {
                JsonArray values = [];
                foreach (var option in choice)
                    values.Add((JsonNode)option);
                mappingChoices.Add((JsonNode)values);
            }
            rows.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["identity"] = method.Identity,
                        ["assembly"] = entry.Asset.Index.Assembly,
                        ["returnType"] = method.Signature[^1],
                        ["predicate"] = JsonNamingPolicy.SnakeCaseLower.ConvertName(method.Name),
                        ["types"] = mappingChoices,
                        ["reason"] = reason,
                    }
            );
        }
        if (prepare)
            throw new AnalysisRequestException("The reference changed. Select the method again.");
        return rows;
    }
}
