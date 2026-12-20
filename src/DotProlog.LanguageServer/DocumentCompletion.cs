using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal static class DocumentCompletion
{
    internal static JsonArray Convert(
        SourceOutline? outline,
        string file,
        int line,
        int character,
        ContractIndex? contracts,
        ReferenceIndex? references,
        bool snippets,
        bool argumentTrigger = false
    )
    {
        JsonArray items = [];
        if (outline is null)
            return items;
        var positions = outline.Positions;
        if (positions.Offset(line, character) is not { } offset || outline.CompletionText.At(offset) is not { } prefix)
            return items;
        if (
            contracts is { HasImports: true }
            && prefix.Module is null
            && ImportCall.Find(outline, file, offset) is { } call
            && ImportArgumentCompletion.Convert(outline, file, contracts, references, call, prefix, snippets) is { } arguments
        )
            return arguments;
        // A comma outside a mapped call should not open a list of every predicate.
        if (argumentTrigger)
            return items;
        if (prefix.IsVariable || prefix.Text.Length == 0 && prefix.Module is null)
            foreach (var variable in prefix.Variables.Where(name => name.StartsWith(prefix.Text, StringComparison.Ordinal)))
                items.Add((JsonNode)Item(variable, variable, 6, "Clause variable", null, positions, prefix.Range));
        if (prefix.IsVariable || outline.Completions.Count == 0)
            return items;

        var candidates = Visible(outline, file, offset, prefix.Module);
        var expand = snippets && contracts is not null && CanInsertArguments(outline.CompletionText, prefix.Range);
        foreach (var candidate in candidates.Where(candidate => candidate.Name.StartsWith(prefix.Text, StringComparison.Ordinal)))
        {
            if (!PrologCompletionIndex.IsWord(candidate.Name))
                continue;
            var label = candidate.Name + "/" + candidate.Arity.ToString(CultureInfo.InvariantCulture);
            if (candidate.Module == ContractPredicates.ForeignModule)
            {
                if (contracts?.Import(candidate.Name, candidate.Arity) is not { ImportSignature: { } signature } binding)
                    continue;
                var detail = "CLR import · " + signature;
                if (ContractIndex.PrologCallCount(binding.Site, references) is { } count)
                    detail += " · " + count;
                var item = Item(label, candidate.Name, 3, detail, binding.Description, positions, prefix.Range);
                if (expand)
                {
                    item["insertTextFormat"] = 2;
                    item["textEdit"]!["newText"] = CallSnippet(candidate, prefix.Variables);
                }
                items.Add((JsonNode)item);
                continue;
            }
            items.Add(
                (JsonNode)Item(
                    label,
                    candidate.Name,
                    3,
                    candidate.Module is null ? "Builtin predicate" : "Predicate in " + candidate.Module,
                    candidate.Documentation?.Description,
                    positions,
                    prefix.Range
                )
            );
        }
        return items;
    }

    internal static IEnumerable<PrologPredicateCompletion> Visible(SourceOutline outline, string file, int offset, string? module)
    {
        // A shared include may be interpreted in several module contexts. Never select one arbitrarily.
        IEnumerable<PrologPredicateCompletion> candidates = outline.Completions[0].At(file, offset, module);
        foreach (var context in outline.Completions.Skip(1))
            candidates = candidates.Intersect(context.At(file, offset, module));
        return candidates;
    }

    internal static bool CanInsertArguments(PrologCompletionText text, SourceSpan word)
    {
        // Look past the whole replacement word and any intervening comments or layout.
        var next = text.Tokens.FirstOrDefault(token => token.Span.Start >= word.Start + word.Length);
        return next.Text is not ("(" or "/" or "//" or ":-" or "-->");
    }

    private static string CallSnippet(PrologPredicateCompletion candidate, IReadOnlyList<string> variables)
    {
        // Import modes have no parameter names. Avoid unifying a placeholder with an
        // existing clause variable if the user accepts its default.
        var text = new StringBuilder(candidate.Name).Append('(');
        for (var index = 1; index <= candidate.Arity; index++)
        {
            if (index > 1)
                text.Append(", ");
            var number = index.ToString(CultureInfo.InvariantCulture);
            var stem = index == candidate.Arity ? "Result" : "Arg" + number;
            var name = stem;
            for (var suffix = 2; variables.Contains(name, StringComparer.Ordinal); suffix++)
                name = stem + "_" + suffix.ToString(CultureInfo.InvariantCulture);
            text.Append("${").Append(number).Append(':').Append(name).Append('}');
        }
        return text.Append(")$0").ToString();
    }

    internal static JsonObject Item(
        string label,
        string name,
        int kind,
        string detail,
        string? documentation,
        SourcePositions positions,
        SourceSpan range
    )
    {
        var item = new JsonObject
        {
            ["label"] = label,
            ["kind"] = kind,
            ["detail"] = detail,
            ["filterText"] = name,
            ["insertTextFormat"] = 1,
            ["textEdit"] = new JsonObject { ["range"] = positions.Range(range), ["newText"] = name },
        };
        if (documentation is not null)
            item["documentation"] = documentation;
        return item;
    }
}
