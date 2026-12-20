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
        ReferenceIndex? references,
        ImportCall call,
        PrologCompletionPrefix prefix,
        bool snippets
    )
    {
        var tokens = outline.CompletionText.Tokens;
        var (type, _) = call.ResolveArgument(contracts, tokens);
        if (type is null)
            return null;
        var output = call.IsResult;
        var slot = call.Path[^1].Slot;
        if (slot < tokens.Count && tokens[slot].Span.Start < prefix.Range.Start)
            return null;

        var (term, clr, record) = type.Describe();
        var detail = $"{(output ? "out" : "in")}({term}) → {clr}";
        string? preview = null;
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
            var description = "Record constructor · " + detail;
            if (contracts.ConstructorUsage(type, references) is { } usage)
                description += " · " + usage;
            var item = Add(FormattableString.Invariant($"{functor}/{type.Fields.Count}"), insertion, 4, description, 1, functor);
            if (item is not null && expand && snippets)
                item["insertTextFormat"] = 2;
        }
        else
        {
            string[] literals = type.Name switch
            {
                nameof(ImportType.Guid) => ["'00000000-0000-0000-0000-000000000000'"],
                nameof(ImportType.DateOnly) => ["'2000-01-01'"],
                nameof(ImportType.TimeOnly) => ["'00:00:00.0000000'"],
                nameof(ImportType.DateTimeOffset) => ["'2000-01-01T00:00:00.0000000+00:00'"],
                nameof(ImportType.TimeSpan) => ["'00:00:00'"],
                nameof(ImportType.Boolean) => ["true", "false"],
                "SByte"
                or "Byte"
                or "Int16"
                or "UInt16"
                or "UInt32"
                or "UInt64"
                or nameof(ImportType.Int32)
                or nameof(ImportType.Int64) => ["0"],
                nameof(ImportType.Decimal) => ["decimal(0, 0)"],
                nameof(ImportType.Single) or nameof(ImportType.Double) => ["0.0"],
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
            // The layout describes the expected slot, even for an unknown variable or a discarded result.
            if (record is not null)
                preview ??= contracts.Hovers.Describe(record, markdown: false, counts: null);
            var item = DocumentCompletion.Item(label, insertion, kind, description, preview, outline.Positions, prefix.Range);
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
