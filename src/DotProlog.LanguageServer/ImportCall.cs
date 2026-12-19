using DotProlog.CodeGen.CSharp;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Count separators in the existing lexical snapshot. The final clause often has
// no parse tree yet, especially immediately after an opening parenthesis.
internal sealed record ImportCall(Token Name, int ClauseStart, IReadOnlyList<ImportCall.Frame> Path, IReadOnlyList<int> Arities)
{
    internal sealed class Frame(int index, string close)
    {
        internal int Index { get; } = index;
        internal string Close { get; } = close;
        internal int Slot { get; set; } = index + 1;
        internal int Parameter { get; set; }
    }

    internal readonly record struct Constructor(ImportType Mapping, Token Name, int Field);

    internal bool IsResult => Arities.Count == 1 && Path[0].Parameter == Arities[0] - 1;

    // Completion needs an exact slot. Signature help keeps the nearest matching
    // constructor active inside an expression or a collection in that slot.
    internal (ImportType? Type, Constructor? Record) ResolveArgument(ContractIndex contracts, IReadOnlyList<Token> tokens)
    {
        var active = Path[0].Parameter;
        if (
            Arities.Count != 1
            || contracts.Import(Name.Text, Arities[0])?.Parameters is not { } parameters
            || active >= parameters.Count
        )
            return default;

        var type = parameters[active].Type;
        Constructor? record = null;
        for (var index = 1; index < Path.Count; index++)
        {
            var parent = Path[index - 1];
            var frame = Path[index];
            if (frame.Index == parent.Slot && frame.Close == "]" && type.Element is { } element)
                type = element;
            else if (
                frame.Index == parent.Slot + 1
                && tokens[frame.Index].OpensArgumentList
                && tokens[parent.Slot].Kind == TokenKind.Atom
                && tokens[parent.Slot].Text == type.Functor
                && frame.Parameter < type.Fields.Count
            )
            {
                record = new Constructor(type, tokens[parent.Slot], frame.Parameter);
                type = type.Fields[frame.Parameter].Type;
            }
            else
                return (null, record);
        }
        return (type, record);
    }

    internal static ImportCall? Find(SourceOutline outline, string file, int offset)
    {
        var lexical = outline.CompletionText;
        if (outline.Completions.Count == 0 || lexical.IsInComment(offset))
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
                    frames[^1].Slot = index + 1;
                    break;
            }
        }

        // A compound inside an argument is data. Keep the enclosing goal active,
        // even when an inner functor has the same spelling as another import.
        var goalContext = true;
        HashSet<int>? nestedGoals = null;
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames[index];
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
                return new ImportCall(name, start, frames.GetRange(index, frames.Count - index), [resolved.Arity]);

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
                    .Select(item => item.Arity)
                    .ToArray();
                if (arities.Length > 0)
                    return new ImportCall(name, start, frames.GetRange(index, frames.Count - index), arities);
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
}
