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
        int line,
        int character,
        bool labelOffsets
    )
    {
        if (
            new SourcePositions(outline.Text).Offset(line, character) is not { } offset
            || ImportCall.Find(outline, file, offset) is not { } call
        )
            return null;

        var active = call.Path[0].Parameter;
        var name = call.Name;
        JsonArray signatures = [];
        foreach (var arity in call.Arities)
        {
            if (
                contracts.Import(name.Text, arity) is not { Parameters: { } parameters, ImportSignature: { } method }
                || active >= parameters.Count
            )
                continue;
            var label = new StringBuilder().Append(outline.Text, name.Span.Start, name.Span.Length).Append('(');
            JsonArray arguments = [];
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameter = parameters[index];
                if (index > 0)
                    label.Append(", ");
                var from = label.Length;
                label.Append(parameter.Label);
                var role = index == parameters.Count - 1 ? "Return value" : "Input";
                arguments.Add(
                    (JsonNode)
                        new JsonObject
                        {
                            ["label"] = labelOffsets ? new JsonArray(from, label.Length) : JsonValue.Create(parameter.Label),
                            ["documentation"] = $"{role} · {parameter.Label} → {parameter.ClrType}",
                        }
                );
            }
            signatures.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["label"] = label.Append(')').ToString(),
                        ["documentation"] = method,
                        ["parameters"] = arguments,
                    }
            );
        }
        return signatures.Count == 0
            ? null
            : new JsonObject
            {
                ["signatures"] = signatures,
                ["activeSignature"] = 0,
                ["activeParameter"] = active,
            };
    }
}
