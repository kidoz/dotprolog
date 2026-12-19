using System.Text.Json.Nodes;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal static class ContractCompletion
{
    internal enum Kind
    {
        None,
        Directive,
        Record,
    }

    // The last clause may not parse yet. Inspect its tokens, ignoring layout and comments,
    // and only offer record names in type positions, never in the inline record/3 form.
    internal static Kind Context(IReadOnlyList<Token> tokens, PrologCompletionPrefix prefix, bool shared)
    {
        var current = 0;
        var start = 0;
        while (current < tokens.Count && tokens[current].Span.Start < prefix.Range.Start)
        {
            if (tokens[current].Kind == TokenKind.End)
                start = current + 1;
            current++;
        }
        if (start >= current || tokens[start] is not { Text: ":-", Quoted: false })
            return Kind.None;
        if (current == start + 1)
            return Kind.Directive;

        var after = current + (prefix.Range.Length > 0 ? 1 : 0);
        if (after < tokens.Count && tokens[after].IsPunctuation(","))
            return Kind.None;
        if (current < start + 5 || tokens[start + 1].Kind != TokenKind.Atom || !tokens[start + 2].OpensArgumentList)
            return Kind.None;

        var directive = tokens[start + 1].Text;
        if (directive != "clr_record" && (shared || directive is not ("clr_import" or "clr_export")))
            return Kind.None;
        if (!AfterFunctor(current, "record"))
            return Kind.None;
        var before = current - 2;
        while (AfterFunctor(before, "list") || AfterFunctor(before, "array"))
            before -= 2;

        if (directive == "clr_import" && (AfterFunctor(before, "in") || AfterFunctor(before, "out")))
            return Kind.Record;
        if (
            before >= start + 4
            && tokens[before - 1].IsPunctuation(",")
            && tokens[before - 2].Kind == TokenKind.Atom
            && (
                AfterFunctor(before - 2, "field")
                || (directive == "clr_export" && (AfterFunctor(before - 2, "in") || AfterFunctor(before - 2, "out")))
            )
        )
            return Kind.Record;
        return Kind.None;

        bool AfterFunctor(int position, string name) =>
            position >= start + 2
            && tokens[position - 1].OpensArgumentList
            && tokens[position - 2].Kind == TokenKind.Atom
            && tokens[position - 2].Text == name;
    }

    internal static JsonArray Directives(PrologCompletionPrefix prefix, SourcePositions positions, bool shared, bool modern)
    {
        JsonArray result = [];
        if (!shared)
        {
            Add("clr_module", "Set the generated module name");
            Add("clr_namespace", "Set the generated .NET namespace");
            Add("clr_export", "Expose a Prolog predicate to .NET");
            if (modern)
                Add("clr_import", "Call a static .NET method from Prolog");
        }
        if (modern)
            Add("clr_record", "Map a compound term to a .NET type");
        return result;

        void Add(string name, string detail)
        {
            if (name.StartsWith(prefix.Text, StringComparison.Ordinal))
                result.Add((JsonNode)DocumentCompletion.Item(name, name, 14, detail, null, positions, prefix.Range));
        }
    }
}
