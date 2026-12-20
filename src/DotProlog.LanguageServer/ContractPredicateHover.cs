using System.Text;
using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;

namespace DotProlog.LanguageServer;

internal sealed partial class ContractHover
{
    private readonly Dictionary<(string Module, string Name, int Arity), List<ContractPredicates.Binding>> _predicates = [];

    internal void AddPredicate(ContractPredicates.Binding binding)
    {
        var site = binding.Site;
        var key = (site.Module!, site.Name, site.Arity);
        if (!_predicates.TryGetValue(key, out var bindings))
            _predicates.Add(key, bindings = []);
        bindings.Add(binding);
    }

    internal JsonObject? Predicate(
        SourceOutline outline,
        SourcePositions positions,
        int offset,
        bool markdown,
        ReferenceIndex? references
    )
    {
        if (
            _predicates.Count == 0
            || NavigationSites.At(outline, offset) is not { } origin
            || !_predicates.TryGetValue((origin.Module!, origin.Name, origin.Arity), out var bindings)
        )
            return null;

        // A contract token selects one mode. Source code may implement several CLR methods.
        StringBuilder text = new();
        List<ImportType> layouts = [];
        foreach (var binding in bindings)
        {
            var site = binding.Site;
            if (origin.IsDeclaration && (origin.FileName != site.FileName || origin.Range != site.Range))
                continue;
            if (!NavigationSites.SamePredicate(origin, site))
                continue;
            if (text.Length != 0)
                text.Append("\n\n");
            text.Append(binding.Description);
            if (text.Length > MaxCharacters)
                break;
            CollectLayouts(binding, layouts);
        }
        if (text.Length == 0)
            return null;
        // Show all aliases before expanding their layouts against one shared preview limit.
        var complete = AppendLayouts(text, layouts);
        var count = ContractIndex.PrologCallCount(origin, references);
        return DocumentHover.Result(
            FormatPreview(text, markdown, count, truncated: !complete),
            markdown,
            positions.Range(origin.Range)
        );
    }

    private static void CollectLayouts(ContractPredicates.Binding binding, List<ImportType> layouts)
    {
        if (binding.Parameters is { } parameters)
            foreach (var parameter in parameters)
            {
                var type = parameter.Type;
                while (type.Element is { } element)
                    type = element;
                if (type.TypeName is not null)
                    layouts.Add(type);
            }
        if (binding.Export is { } export)
            foreach (var argument in export.Arguments)
            {
                var type = argument.Type;
                while (type.Element is { } element)
                    type = element;
                if (type.RecordMapping is { } record)
                    layouts.Add(record);
            }
    }

    internal ContractPredicates.Binding DescribeImport(PrologDefinitionSite site, ContractImport method)
    {
        var types = method.Signature.Select(type => type.Describe()).ToArray();
        var signature = new StringBuilder($"static {types[^1].Clr} {method.TypeName}.{method.MethodName}(");
        signature.AppendJoin(", ", types.SkipLast(1).Select(type => type.Clr)).Append(')');
        Limit(signature);
        var text = Header(site, "Import", Determinism.Det).Append(signature);
        var parameters = new ContractPredicates.Parameter[types.Length];
        for (var i = 0; i < types.Length; i++)
        {
            var (mode, role) = i == types.Length - 1 ? ("out", "Return value") : ("in", "Input");
            var label = $"{mode}({types[i].Term})";
            var heading = $"{role} · {label} → {types[i].Clr}";
            var documentation = types[i].Nested is { } record
                ? Describe(record, markdown: false, counts: null, heading: heading)
                : heading;
            parameters[i] = new(label, documentation, method.Signature[i]);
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
        var name = ContractImport.PredicateText(site.Name);
        var mode = determinism.ToString().ToLowerInvariant();
        return new StringBuilder().Append($"{kind} {name}/{site.Arity} · {mode} · {Location(site.FileName, site.Range.Line)}\n");
    }

    private static string Term(ContractType type) =>
        type switch
        {
            { RecordMapping: { } record } => record.Describe().Term,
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
