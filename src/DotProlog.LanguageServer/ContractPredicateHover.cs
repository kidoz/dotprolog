using System.Text;
using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;

namespace DotProlog.LanguageServer;

internal sealed partial class ContractHover
{
    private readonly Dictionary<
        (string Module, string Name, int Arity),
        List<(PrologDefinitionSite Site, string Text)>
    > _predicates = [];

    internal void AddPredicate(PrologDefinitionSite site, string description)
    {
        var key = (site.Module!, site.Name, site.Arity);
        if (!_predicates.TryGetValue(key, out var bindings))
            _predicates.Add(key, bindings = []);
        bindings.Add((site, description));
    }

    internal JsonObject? Predicate(SourceOutline? outline, int line, int character, bool markdown)
    {
        if (outline is null || _predicates.Count == 0)
            return null;
        var positions = new SourcePositions(outline.Text);
        if (
            positions.Offset(line, character) is not { } offset
            || NavigationSites.At(outline, offset) is not { } origin
            || !_predicates.TryGetValue((origin.Module!, origin.Name, origin.Arity), out var bindings)
        )
            return null;

        // A contract token selects one mode. Source code may implement several CLR methods.
        StringBuilder text = new();
        foreach (var (site, description) in bindings)
        {
            if (origin.IsDeclaration && (origin.FileName != site.FileName || origin.Range != site.Range))
                continue;
            if (!NavigationSites.SamePredicate(origin, site))
                continue;
            if (text.Length != 0)
                text.Append("\n\n");
            text.Append(description);
            if (text.Length > MaxCharacters)
                break;
        }
        if (text.Length == 0)
            return null;
        Limit(text);
        return DocumentHover.Result(
            markdown ? $"```text\n{text}\n```" : text.ToString(),
            markdown,
            positions.Range(origin.Range)
        );
    }

    internal ContractPredicates.Binding DescribeImport(PrologDefinitionSite site, ContractImport method)
    {
        var types = method.Signature.Select(DescribeType).ToArray();
        var signature = new StringBuilder($"static {types[^1].Clr} {method.TypeName}.{method.MethodName}(");
        signature.AppendJoin(", ", types.SkipLast(1).Select(type => type.Clr)).Append(')');
        Limit(signature);
        var text = Header(site, "Import", Determinism.Det).Append(signature);
        var parameters = new ContractPredicates.Parameter[types.Length];
        for (var i = 0; i < types.Length; i++)
        {
            var mode = i == types.Length - 1 ? "out" : "in";
            var label = $"{mode}({types[i].Term})";
            parameters[i] = new(label, types[i].Clr);
            if (text.Length <= MaxCharacters)
                text.Append($"\n  {label} → {types[i].Clr}");
        }
        Limit(text);
        return new ContractPredicates.Binding(site, text.ToString(), signature.ToString(), parameters);
    }

    internal string DescribeExport(PrologDefinitionSite site, ModuleContract module, ContractExport method)
    {
        var text = Header(site, "Export", method.Determinism);
        if (module.Namespace.Length > 0)
            text.Append(module.Namespace).Append('.');
        text.Append(module.ClrTypeName).Append("Module\n");
        text.Append(DisplayType(FacadeGenerator.Signature(method)));
        foreach (var argument in method.Arguments)
        {
            if (text.Length > MaxCharacters)
                break;
            var mode = argument.Mode == ArgumentMode.In ? "in" : "out";
            text.Append(
                $"\n  {mode}({ContractIndex.AtomText(argument.Name)}, {Term(argument.Type)}) → {DisplayType(argument.Type.ClrTypeName)}"
            );
        }
        Limit(text);
        return text.ToString();
    }

    private StringBuilder Header(PrologDefinitionSite site, string kind, Determinism determinism)
    {
        // Imports may use quoted Prolog names that are not CLR identifiers.
        var name =
            char.IsLower(site.Name[0]) && site.Name.All(c => char.IsLetterOrDigit(c) || c == '_')
                ? site.Name
                : "'"
                    + site.Name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal)
                    + "'";
        var mode = determinism.ToString().ToLowerInvariant();
        return new StringBuilder().Append($"{kind} {name}/{site.Arity} · {mode} · {Location(site.FileName, site.Range.Line)}\n");
    }

    private string Term(ContractType type) =>
        type switch
        {
            { RecordMapping: { } record } => DescribeType(record).Term,
            { Element: { } element } => $"list({Term(element)})",
            _ => type.ToString(),
        };

    private static string DisplayType(string type) =>
        type.Replace("global::System.Collections.Generic.IEnumerable<", "IEnumerable<", StringComparison.Ordinal)
            .Replace("global::System.Collections.Generic.IReadOnlyList<", "IReadOnlyList<", StringComparison.Ordinal)
            .Replace(
                "global::System.Threading.CancellationToken cancellationToken = default)",
                "CancellationToken cancellationToken = default)",
                StringComparison.Ordinal
            )
            .Replace("global::", "", StringComparison.Ordinal);
}
