using DotProlog.CodeGen.CSharp;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Evidence comes from direct variable positions, never from the spelling of a variable.
// Unfinished clauses often have no syntax tree, so use the same token snapshot as signature help.
internal static class ImportArgumentVariables
{
    internal static Dictionary<string, bool?> Classify(
        SourceOutline outline,
        string file,
        ContractIndex contracts,
        ImportCall call,
        ImportType expected
    )
    {
        Dictionary<string, bool?> result = new(StringComparer.Ordinal);
        var tokens = outline.CompletionText.Tokens;
        var active = call.Path[0];
        var target = Shape(expected);
        var depth = 0;
        var open = -1;
        var slot = -1;
        List<string?> arguments = [];
        HashSet<(string Name, int Arity)>? visible = null;

        for (var index = call.ClauseStart; index < active.Slot; index++)
        {
            var token = tokens[index];
            if (token.Kind != TokenKind.Punctuation)
                continue;
            if (token.Text is "(" or "[" or "{")
            {
                // A resolved call may itself be inside a group or a meta-goal.
                if (index == active.Index)
                    depth = 0;
                if (
                    depth++ == 0
                    && token.OpensArgumentList
                    && index > call.ClauseStart
                    && tokens[index - 1].Kind == TokenKind.Atom
                )
                {
                    open = index;
                    slot = index + 1;
                    arguments.Clear();
                }
                continue;
            }
            if (depth == 1 && open >= 0 && token.Text is "," or ")")
            {
                arguments.Add(index == slot + 1 && tokens[slot].Kind == TokenKind.Variable ? tokens[slot].Text : null);
                slot = index + 1;
                if (token.Text == ")")
                {
                    Observe(open - 1, index);
                    open = -1;
                }
            }
            if (token.Text is ")" or "]" or "}")
                depth--;
        }
        if (open == active.Index && contracts.Import(call.Name.Text, call.Arities[0])?.Parameters is { } current)
            ObserveArguments(current);
        return result;

        void Observe(int nameIndex, int close)
        {
            var name = tokens[nameIndex].Text;
            if (nameIndex == call.ClauseStart && tokens[close + 1] is { Text: ":-", Quoted: false })
            {
                if (contracts.Export(file, name, arguments.Count) is { } export)
                    for (var i = 0; i < arguments.Count; i++)
                        if (arguments[i] is { } variable && export.Arguments[i].Type is { Kind: not ContractTypeKind.Term } type)
                            Record(variable, Shape(type));
                return;
            }

            // Only direct calls in the preceding conjunction provide import evidence.
            if (
                nameIndex <= call.ClauseStart
                || tokens[nameIndex - 1] is not { Text: ":-" or ",", Quoted: false }
                || !tokens[close + 1].IsPunctuation(",")
                || contracts.Import(name, arguments.Count)?.Parameters is not { } parameters
            )
                return;
            visible ??= DocumentCompletion
                .Visible(outline, file, call.Name.Span.Start, null)
                .Where(candidate => candidate.Module == ContractPredicates.ForeignModule)
                .Select(candidate => (candidate.Name, candidate.Arity))
                .ToHashSet();
            if (!visible.Contains((name, arguments.Count)))
                return;
            ObserveArguments(parameters);
        }

        void ObserveArguments(IReadOnlyList<ContractPredicates.Parameter> parameters)
        {
            for (var i = 0; i < arguments.Count; i++)
                if (arguments[i] is { } variable)
                    Record(variable, Shape(parameters[i].Type));
        }

        void Record(string variable, string shape)
        {
            var match =
                shape == target
                || Integer(shape) && Integer(target)
                || (shape, target) is ("single", "float") or ("float", "single") or ("boolean", "atom") or ("atom", "boolean");
            static bool Integer(string name) =>
                name is "sbyte" or "byte" or "int16" or "uint16" or "int32" or "uint32" or "integer" or "uint64";
            result[variable] = result.TryGetValue(variable, out var previous) && previous != match ? null : match;
        }
    }

    private static string Shape(ImportType type) =>
        type.Element is { } element ? $"list({Shape(element)})"
        : type.Functor is { } functor ? FormattableString.Invariant($"record({functor}/{type.Fields.Count})")
        : type.Describe().Term;

    private static string Shape(ContractType type) =>
        type.RecordMapping is { } record ? Shape(record)
        : type.Element is { } element ? $"list({Shape(element)})"
        : type.ToString();
}
