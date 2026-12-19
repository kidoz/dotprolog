using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal static class ImportArgumentCompletion
{
    internal static JsonArray? Convert(
        SourceOutline outline,
        string file,
        ContractIndex contracts,
        ImportCall call,
        PrologCompletionPrefix prefix,
        SourcePositions positions,
        bool snippets
    )
    {
        if (call.Arities.Count != 1 || contracts.Import(call.Name.Text, call.Arities[0])?.Parameters is not { } parameters)
            return null;

        var tokens = outline.CompletionText.Tokens;
        var active = call.Path[0].Parameter;
        if (active >= parameters.Count)
            return null;
        var type = parameters[active].Type;
        var output = active == parameters.Count - 1;

        // Only descend through constructors that agree with the declared term shape.
        for (var index = 1; index < call.Path.Count; index++)
        {
            var parent = call.Path[index - 1];
            var frame = call.Path[index];
            if (frame.Index == parent.Slot && frame.Close == "]" && type.Element is { } element)
                type = element;
            else if (
                frame.Index == parent.Slot + 1
                && tokens[frame.Index].OpensArgumentList
                && tokens[parent.Slot].Kind == TokenKind.Atom
                && tokens[parent.Slot].Text == type.Functor
                && frame.Parameter < type.Fields.Count
            )
                type = type.Fields[frame.Parameter].Type;
            else
                return null;
        }

        var slot = call.Path[^1].Slot;
        if (slot < tokens.Count && tokens[slot].Span.Start < prefix.Range.Start)
            return null;

        var (term, clr, _) = type.Describe();
        var detail = $"{(output ? "out" : "in")}({term}) → {clr}";
        JsonArray items = [];
        var names = new HashSet<string>(prefix.Variables, StringComparer.Ordinal);
        var variables = ImportArgumentVariables.Classify(outline, file, contracts, call, type);
        foreach (var name in prefix.Variables)
        {
            if (variables.TryGetValue(name, out var compatible) && compatible is not null)
            {
                if (compatible.Value)
                    Add(name, name, 6, "Matching clause variable · " + detail, 0);
            }
            else
                Add(name, name, 6, "Clause variable · expected " + detail, 2);
        }

        if (output)
        {
            Add("_", "_", 6, "Discard result · " + detail, 3);
            var fresh = Fresh("Result", names);
            Add(fresh, fresh, 6, "Capture result · " + detail, 1);
        }
        else if (type.Functor is { } functor)
        {
            var atom = ContractImport.PredicateText(functor);
            var expand = DocumentCompletion.CanInsertArguments(outline.CompletionText, prefix.Range);
            var insertion = expand ? Constructor(type, atom, names, snippets) : atom;
            var item = Add(
                FormattableString.Invariant($"{functor}/{type.Fields.Count}"),
                insertion,
                4,
                "Record constructor · " + detail,
                1,
                functor
            );
            if (item is not null)
            {
                item["documentation"] = string.Join(
                    "\n",
                    type.Fields.Select(field => $"{field.Property} · {field.Type.Describe().Term}")
                );
                if (expand && snippets)
                    item["insertTextFormat"] = 2;
            }
        }
        else
        {
            string[] literals = type.Name switch
            {
                nameof(ImportType.Boolean) => ["true", "false"],
                nameof(ImportType.Int32) or nameof(ImportType.Int64) => ["0"],
                nameof(ImportType.Double) => ["0.0"],
                nameof(ImportType.Atom) => ["''"],
                nameof(ImportType.String) when outline.StringLiterals => ["\"\""],
                nameof(ImportType.List) or nameof(ImportType.Array) => ["[]"],
                _ => [],
            };
            foreach (var literal in literals)
                Add(literal, literal, 12, "Literal · " + detail, 1);
        }
        return items;

        JsonObject? Add(string label, string insertion, int kind, string description, int rank, string? filter = null)
        {
            filter ??= label;
            if (!filter.StartsWith(prefix.Text, StringComparison.Ordinal))
                return null;
            var item = DocumentCompletion.Item(label, insertion, kind, description, null, positions, prefix.Range);
            item["filterText"] = filter;
            item["sortText"] = rank.ToString(CultureInfo.InvariantCulture) + label;
            items.Add((JsonNode)item);
            return item;
        }
    }

    private static string Constructor(ImportType type, string atom, HashSet<string> names, bool snippets)
    {
        var text = new StringBuilder(atom).Append('(');
        for (var i = 0; i < type.Fields.Count; i++)
        {
            if (i > 0)
                text.Append(", ");
            var field = type.Fields[i].Property;
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            var stem =
                char.IsAsciiLetter(field[0]) && field.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                    ? char.ToUpperInvariant(field[0]) + field[1..]
                    : "Field" + number;
            var variable = Fresh(stem, names);
            if (snippets)
                text.Append("${").Append(number).Append(':').Append(variable).Append('}');
            else
                text.Append(variable);
        }
        return text.Append(snippets ? ")$0" : ")").ToString();
    }

    private static string Fresh(string stem, HashSet<string> names)
    {
        var name = stem;
        for (var suffix = 2; !names.Add(name); suffix++)
            name = stem + suffix.ToString(CultureInfo.InvariantCulture);
        return name;
    }
}
