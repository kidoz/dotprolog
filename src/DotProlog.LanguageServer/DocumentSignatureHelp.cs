using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Count separators in the existing lexical snapshot. The final clause often has
// no parse tree yet, especially immediately after an opening parenthesis.
internal static class DocumentSignatureHelp
{
    private sealed class Frame(int index, string close)
    {
        internal int Index { get; } = index;
        internal string Close { get; } = close;
        internal int Parameter { get; set; }
    }

    internal static JsonObject? Convert(
        SourceOutline outline,
        string file,
        ContractIndex contracts,
        int line,
        int character,
        bool labelOffsets
    )
    {
        var lexical = outline.CompletionText;
        if (
            outline.Completions.Count == 0
            || new SourcePositions(outline.Text).Offset(line, character) is not { } offset
            || lexical.IsInComment(offset)
        )
            return null;

        var tokens = lexical.Tokens;
        var end = 0;
        var start = 0;
        while (end < tokens.Count && tokens[end].Span.Start < offset)
        {
            if (tokens[end].Kind == TokenKind.End)
                start = end + 1;
            end++;
        }

        List<Frame> frames = [];
        for (var index = start; index < end; index++)
        {
            var token = tokens[index];
            if (token.Kind != TokenKind.Punctuation)
                continue;
            switch (token.Text)
            {
                case "(" or "[" or "{":
                    frames.Add(
                        new Frame(
                            index,
                            token.Text switch
                            {
                                "(" => ")",
                                "[" => "]",
                                _ => "}",
                            }
                        )
                    );
                    break;
                case ")" or "]" or "}":
                    if (frames.Count == 0 || frames[^1].Close != token.Text)
                        return null;
                    frames.RemoveAt(frames.Count - 1);
                    break;
                case "," when frames.Count > 0:
                    frames[^1].Parameter++;
                    break;
            }
        }

        // A compound inside an argument is data. Keep the enclosing goal active,
        // even when an inner functor has the same spelling as another import.
        var goalContext = true;
        HashSet<int>? nestedGoals = null;
        foreach (var frame in frames)
        {
            var nameIndex = frame.Index - 1;
            if (nameIndex < start || !tokens[frame.Index].OpensArgumentList || tokens[nameIndex].Kind != TokenKind.Atom)
            {
                if (frame.Close != ")")
                    goalContext = false;
                continue;
            }
            var name = tokens[nameIndex];
            if (!goalContext)
            {
                // A parsed meta-goal can occur inside an argument. Avoid resolving every
                // open data functor separately in a deeply nested, unfinished expression.
                nestedGoals ??= outline
                    .Definitions.SelectMany(context => context)
                    .Where(site => site.Module == ContractPredicates.ForeignModule)
                    .Select(site => site.Range.Start)
                    .ToHashSet();
                if (!nestedGoals.Contains(name.Span.Start))
                    continue;
            }
            var resolved = NavigationSites.At(outline, name.Span.Start);
            if (resolved is { Module: ContractPredicates.ForeignModule, IsDefinition: false })
                return Result(name, frame.Parameter, [resolved.Arity], contracts, outline.Text, labelOffsets);

            if (
                goalContext
                && resolved is null
                && GoalPrefix(tokens, start, nameIndex, out var module)
                && IsPossibleGoal(outline, name.Span.Start)
            )
            {
                var arities = DocumentCompletion
                    .Visible(outline, file, name.Span.Start, module)
                    .Where(item =>
                        item.Module == ContractPredicates.ForeignModule && item.Name == name.Text && item.Arity > frame.Parameter
                    )
                    .Select(item => item.Arity);
                if (Result(name, frame.Parameter, arities, contracts, outline.Text, labelOffsets) is { } result)
                    return result;
            }
            goalContext = false;
        }
        return null;
    }

    // Inside a recovered clause trust the compiler's distinction between goals
    // and data, even when a comma in a parenthesized term looks like a conjunction.
    private static bool IsPossibleGoal(SourceOutline outline, int offset) =>
        !outline.Symbols.Any(symbol => offset >= symbol.Range.Start && offset < symbol.Range.Start + symbol.Range.Length)
        || NavigationSites.ContainsInEveryContext(outline, offset);

    private static bool GoalPrefix(IReadOnlyList<Token> tokens, int start, int name, out string? module)
    {
        module = null;
        var before = name - 1;
        if (before >= start && tokens[before] is { Text: ":", Quoted: false })
        {
            if (before == start || tokens[before - 1] is not { Kind: TokenKind.Atom } qualifier)
                return false;
            module = qualifier.Text;
            before -= 2;
        }
        while (before >= start && tokens[before] is { Text: "(" or "\\+", Quoted: false })
            before--;
        if (before < start || tokens[before] is not { Text: ":-" or "?-" or "," or ";" or "->" or "*->", Quoted: false })
            return false;
        for (var index = start; index <= before; index++)
            if (tokens[index] is { Text: ":-" or "?-", Quoted: false })
                return true;
        return false;
    }

    private static JsonObject? Result(
        Token name,
        int active,
        IEnumerable<int> arities,
        ContractIndex contracts,
        string source,
        bool labelOffsets
    )
    {
        JsonArray signatures = [];
        foreach (var arity in arities)
        {
            if (
                contracts.Import(name.Text, arity) is not { Parameters: { } parameters, ImportSignature: { } method }
                || active >= parameters.Count
            )
                continue;
            var label = new StringBuilder().Append(source, name.Span.Start, name.Span.Length).Append('(');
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
