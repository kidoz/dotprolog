using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed record ResultArgumentFix(Diagnostic Warning, int Offset, string Insertion)
{
    internal static void Collect(SourceOutline outline, Diagnostic warning, PrologCallSite call)
    {
        var name = call.Range;
        var afterName = name.Start + name.Length;
        var text = outline.Text;
        if (call.Goal is null)
        {
            // A zero-input method changes a bare atom into a unary goal.
            if (call.Predicate.Name is not ("[]" or "{}"))
                outline.ResultFixes.Add(new ResultArgumentFix(warning, afterName, "(_)"));
            return;
        }

        // Restrict edits to ordinary functor syntax. Operator notation has no argument list.
        var span = call.Goal.Span;
        var close = span.Start + span.Length - 1;
        if (span.Start == name.Start && afterName < close && close < text.Length && text[afterName] == '(' && text[close] == ')')
            outline.ResultFixes.Add(new ResultArgumentFix(warning, close, ", _"));
    }

    internal bool Intersects(int start, int end)
    {
        var name = Warning.Span;
        return start < name.Start + name.Length && (start == end ? start >= name.Start : end > name.Start);
    }

    internal JsonObject Action(IReadOnlyDictionary<string, DocumentSnapshot> documents, string file, SourcePositions positions) =>
        new()
        {
            ["title"] = "Add missing CLR result argument (_)",
            ["kind"] = "quickfix",
            ["diagnostics"] = new JsonArray(DocumentDiagnostics.Convert(positions, Warning)),
            ["edit"] = DocumentRename.WorkspaceEdit(
                documents,
                [(file, SourceSpan.None with { Start = Offset })],
                _ => positions,
                Insertion
            ),
        };
}
