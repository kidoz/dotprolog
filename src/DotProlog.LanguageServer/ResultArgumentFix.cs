using System.Globalization;
using System.Text.Json.Nodes;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed record ResultArgumentFix(Diagnostic Warning, int Offset, string Title, string Insertion)
{
    // Cache only during analysis. A completed outline retains no clause trees.
    internal sealed class Collector(IReadOnlyDictionary<string, SourceOutline> outlines, CancellationToken token)
    {
        private readonly Dictionary<SyntaxTerm, string> _names = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<IReadOnlyList<SyntaxTerm>, bool> _conversions = new(ReferenceEqualityComparer.Instance);

        internal void Collect(Diagnostic warning, IEnumerable<PrologCallSite> calls)
        {
            var call = calls.First();
            var outline = outlines[call.FileName];
            var name = call.Range;
            var afterName = name.Start + name.Length;
            var text = outline.Text;
            var offset = afterName;
            if (call.Goal is { } goal)
            {
                // Operator notation has no argument list.
                offset = goal.Span.Start + goal.Span.Length - 1;
                if (
                    goal.Span.Start != name.Start
                    || afterName >= offset
                    || offset >= text.Length
                    || text[afterName] != '('
                    || text[offset] != ')'
                )
                    return;
            }
            else if (call.Predicate.Name is "[]" or "{}")
                return;

            void Add(string title, string argument) =>
                outline.ResultFixes.Add(
                    new ResultArgumentFix(warning, offset, title, call.Goal is null ? $"({argument})" : $", {argument}")
                );

            Add("Add missing CLR result argument (_)", "_");
            if (CaptureName(calls) is { } variable)
                Add($"Capture CLR result in {variable}", variable);
        }

        private string? CaptureName(IEnumerable<PrologCallSite> calls)
        {
            string? variable = null;
            foreach (var site in calls)
            {
                token.ThrowIfCancellationRequested();
                var scope = site.EnclosingClause;
                // Character conversion can change the spelling or token kind of an inserted variable.
                var clauses = scope.Source.Clauses;
                if (!_conversions.TryGetValue(clauses, out var converts))
                    _conversions[clauses] = converts = clauses.Any(ConvertsResultCharacters);
                if (converts)
                    return null;
                if (!_names.TryGetValue(scope.Clause, out var fresh))
                    _names[scope.Clause] = fresh = FreshName(scope.Clause, token);
                // Every expansion of a shared include must agree on the new name.
                if (variable is not null && variable != fresh)
                    return null;
                variable = fresh;
            }
            return variable;
        }

        private static bool ConvertsResultCharacters(SyntaxTerm clause) =>
            clause
                is CompoundTerm
                {
                    Name: ":-",
                    Arguments: [CompoundTerm { Name: "char_conversion", Arguments: [AtomTerm input, AtomTerm output] }]
                }
            && input.Name.Length == 1
            && "Result0123456789".Contains(input.Name[0])
            && input.Name != output.Name;

        private static string FreshName(SyntaxTerm clause, CancellationToken token)
        {
            HashSet<string> used = new(StringComparer.Ordinal);
            foreach (var variable in LintSyntax.Variables(clause))
            {
                token.ThrowIfCancellationRequested();
                if (variable.Name.StartsWith("Result", StringComparison.Ordinal))
                    used.Add(variable.Name);
            }
            var name = "Result";
            for (var suffix = 2; used.Contains(name); suffix++)
                name = "Result" + suffix.ToString(CultureInfo.InvariantCulture);
            return name;
        }
    }

    internal bool Intersects(int start, int end)
    {
        var name = Warning.Span;
        return start < name.Start + name.Length && (start == end ? start >= name.Start : end > name.Start);
    }

    internal JsonObject Action(IReadOnlyDictionary<string, DocumentSnapshot> documents, string file, SourcePositions positions) =>
        new()
        {
            ["title"] = Title,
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
