using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal static class DocumentSignatureHelp
{
    internal static JsonObject? Convert(
        SourceOutline outline,
        string file,
        ContractIndex contracts,
        ReferenceIndex? references,
        int line,
        int character,
        bool labelOffsets
    )
    {
        if (outline.Positions.Offset(line, character) is not { } offset || ImportCall.Find(outline, file, offset) is not { } call)
            return null;

        var active = call.Path[0].Parameter;
        JsonArray signatures = [];
        if (call.Path.Count > 1 && call.ResolveArgument(contracts, outline.CompletionText.Tokens).Record is { } record)
        {
            var (term, clr, _) = record.Mapping.Describe();
            var role = call.IsResult ? "Return value" : "Input";
            active = record.Field;
            Add(
                record.Name,
                $"{role} · {term} → {clr}",
                contracts.ConstructorUsage(record.Mapping, references),
                record.Mapping.Fields.Select(
                    (field, index) =>
                    {
                        var (type, _, _) = field.Type.Describe();
                        return ($"{field.Property}: {type}", contracts.Hovers.DescribeField(record.Mapping, index, references));
                    }
                )
            );
        }
        else
        {
            foreach (var arity in call.Arities)
            {
                if (
                    contracts.Import(call.Name.Text, arity)
                        is not { Parameters: { } parameters, ImportSignature: { } method } binding
                    || active >= parameters.Count
                )
                    continue;
                Add(
                    call.Name,
                    method,
                    ContractIndex.PrologCallCount(binding.Site, references),
                    parameters.Select(
                        (parameter, index) =>
                        {
                            var role = index == parameters.Count - 1 ? "Return value" : "Input";
                            return (parameter.Label, $"{role} · {parameter.Label} → {parameter.ClrType}");
                        }
                    )
                );
            }
        }
        return signatures.Count == 0
            ? null
            : new JsonObject
            {
                ["signatures"] = signatures,
                ["activeSignature"] = 0,
                ["activeParameter"] = active,
            };

        void Add(Token name, string description, string? count, IEnumerable<(string Label, string Documentation)> parameters)
        {
            var label = new StringBuilder().Append(outline.Text, name.Span.Start, name.Span.Length).Append('(');
            JsonArray arguments = [];
            foreach (var parameter in parameters)
            {
                if (arguments.Count > 0)
                    label.Append(", ");
                var from = label.Length;
                label.Append(parameter.Label);
                arguments.Add(
                    (JsonNode)
                        new JsonObject
                        {
                            ["label"] = labelOffsets ? new JsonArray(from, label.Length) : JsonValue.Create(parameter.Label),
                            ["documentation"] = parameter.Documentation,
                        }
                );
            }
            signatures.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["label"] = label.Append(')').ToString(),
                        ["documentation"] = count is null ? description : description + "\n" + count,
                        ["parameters"] = arguments,
                    }
            );
        }
    }
}
