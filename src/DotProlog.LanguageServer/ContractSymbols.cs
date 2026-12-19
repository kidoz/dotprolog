using System.Text.Json.Nodes;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Keep only the declarations physically present in this file. References to named
// records navigate through ContractIndex and never copy another file's fields here.
internal sealed class ContractSymbols
{
    // LSP SymbolKind values supported by both DocumentSymbol and SymbolInformation.
    internal enum Kind
    {
        Module = 2,
        Namespace = 3,
        Class = 5,
        Method = 6,
        Field = 8,
        Function = 12,
    }

    internal sealed record Entry(string Name, Kind Kind, string Detail, SourceSpan Range, SourceSpan Selection)
    {
        internal List<Entry> Children { get; } = [];

        internal Entry? AddInlineRecord(AtomTerm clr, SourceSpan range)
        {
            if (!IsLabel(clr.Name))
                return null;
            var inline = new Entry(clr.Name, Kind.Class, "Inline record", range, clr.Span);
            Children.Add(inline);
            return inline;
        }

        internal Entry? AddField(AtomTerm name, SyntaxTerm type, SourceSpan range, int depth)
        {
            // Invalid input can exceed the mapping reader's eight nesting levels.
            if (depth > 8 || !IsLabel(name.Name))
                return null;
            var field = new Entry(name.Name, Kind.Field, TypeLabel(type), range, name.Span);
            Children.Add(field);
            return field;
        }

        private static string TypeLabel(SyntaxTerm type, int depth = 0) =>
            type switch
            {
                AtomTerm scalar when IsLabel(scalar.Name) => scalar.Name,
                CompoundTerm { Name: "record", Arguments: [AtomTerm record] } when IsLabel(record.Name) =>
                    $"record({ContractIndex.AtomText(record.Name)})",
                CompoundTerm { Name: "record", Arguments: [AtomTerm clr, _, _] } when IsLabel(clr.Name) => clr.Name,
                CompoundTerm { Name: "array" or "list", Arguments: [var element] } collection when depth < 8 =>
                    $"{collection.Name}({TypeLabel(element, depth + 1)})",
                _ => "…",
            };
    }

    private readonly List<Entry> _roots = [];

    internal Entry AddRecord(AtomTerm name, AtomTerm type, SourceSpan range, bool shared)
    {
        var scope = shared ? "Shared record" : "Local record";
        var entry = new Entry(name.Name, Kind.Class, IsLabel(type.Name) ? $"{scope} · {type.Name}" : scope, range, name.Span);
        _roots.Add(entry);
        return entry;
    }

    internal Entry? AddDirective(CompoundTerm directive, SourceSpan range, bool modern)
    {
        Entry? entry = directive switch
        {
            { Name: "clr_namespace", Arguments: [AtomTerm space] } when IsLabel(space.Name) => new(
                space.Name,
                Kind.Namespace,
                "CLR namespace",
                range,
                space.Span
            ),
            { Name: "clr_module", Arguments: [AtomTerm module] } when IsLabel(module.Name) => new(
                module.Name,
                Kind.Module,
                "CLR module",
                range,
                module.Span
            ),
            { Name: "clr_import", Arguments: [AtomTerm type, AtomTerm method, var indicator, _] }
                when modern && IsLabel(type.Name) && IsLabel(method.Name) => Predicate(
                indicator,
                Kind.Method,
                $"Import · {type.Name}.{method.Name}"
            ),
            { Name: "clr_export", Arguments: [var indicator, AtomTerm mode, _] } when IsLabel(mode.Name) => Predicate(
                indicator,
                Kind.Function,
                $"Export · {mode.Name}"
            ),
            { Name: "clr_export", Arguments: [var indicator, AtomTerm mode, _, AtomTerm alias] }
                when IsLabel(mode.Name) && IsLabel(alias.Name) => Predicate(
                indicator,
                Kind.Function,
                $"Export · {mode.Name} · {alias.Name}"
            ),
            _ => null,
        };
        if (entry is not null)
            _roots.Add(entry);
        return entry;

        Entry? Predicate(SyntaxTerm term, Kind kind, string detail) =>
            term is CompoundTerm { Name: "/", Arguments: [AtomTerm name, IntegerTerm { Value: >= 0 and <= 255 } arity] }
            && (kind != Kind.Method || arity.Value > 0)
            && IsLabel(name.Name)
                ? new Entry(FormattableString.Invariant($"{name.Name}/{arity.Value}"), kind, detail, range, name.Span)
                : null;
    }

    private static bool IsLabel(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    // The namespace and module directives apply to the entire contract, even when
    // they occur after an export. Never guess a parent when declarations conflict.
    internal void Group()
    {
        var modules = _roots.Where(entry => entry.Kind == Kind.Module).Take(2).ToArray();
        var spaces = _roots.Where(entry => entry.Kind == Kind.Namespace).Take(2).ToArray();
        if (modules.Length > 1 || spaces.Length > 1)
            return;
        _roots.RemoveAll(entry => entry.Kind is Kind.Module or Kind.Namespace);
        if (modules is [var module])
            Wrap(module);
        if (spaces is [var space])
            Wrap(space);

        void Wrap(Entry parent)
        {
            var range = parent.Range;
            if (_roots.Count > 0)
            {
                var first = _roots[0].Range;
                var last = _roots[^1].Range;
                var start = first.Start < range.Start ? first : range;
                range = start.To(last.Start + last.Length > range.Start + range.Length ? last : range);
            }
            parent.Children.AddRange(_roots);
            _roots.Clear();
            _roots.Add(parent with { Range = range });
        }
    }

    internal JsonArray Convert(string uri, SourcePositions positions, bool hierarchical)
    {
        JsonArray result = [];
        foreach (var root in _roots)
            Append(root, result, null);
        return result;

        void Append(Entry entry, JsonArray output, string? container)
        {
            JsonObject item = new() { ["name"] = entry.Name, ["kind"] = (int)entry.Kind };
            output.Add((JsonNode)item);
            if (hierarchical)
            {
                item["detail"] = entry.Detail;
                item["range"] = positions.Range(entry.Range);
                item["selectionRange"] = positions.Range(entry.Selection);
                if (entry.Children.Count > 0)
                {
                    output = new JsonArray();
                    item["children"] = output;
                }
            }
            else
            {
                if (container is not null)
                    item["containerName"] = container;
                item["location"] = new JsonObject { ["uri"] = uri, ["range"] = positions.Range(entry.Selection) };
            }
            foreach (var child in entry.Children)
                Append(child, output, entry.Name);
        }
    }
}
