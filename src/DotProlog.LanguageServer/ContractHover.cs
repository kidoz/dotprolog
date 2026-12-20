using System.Text;
using DotProlog.CodeGen.CSharp;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// The mapping reader reuses the same object for every reference to a named record.
// Two different declarations may have identical layouts, including the same CLR type.
internal sealed partial class ContractHover(string projectDirectory)
{
    private const int MaxCharacters = 4096;
    private const int MaxFields = 48;

    private sealed record Declaration(string Name, string Location, bool Shared);

    private readonly Dictionary<ImportType, Declaration> _declarations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string File, SourceSpan Name), (ImportType Shape, int Index)> _fields = [];
    private Dictionary<ImportType, (string File, IReadOnlyList<SourceSpan> Names)>? _fieldSources;

    // Include unused and inline records. Constructor occurrences alone cannot describe a field with zero uses.
    internal void AddFields(ContractPredicates predicates, CancellationToken token)
    {
        _fieldSources = predicates.FieldSources;
        foreach (var (shape, (file, names)) in _fieldSources)
        {
            token.ThrowIfCancellationRequested();
            for (var index = 0; index < names.Count; index++)
                _fields.Add((file, names[index]), (shape, index));
        }
    }

    internal (string Term, string Description) FieldDescription(ImportType shape, int index)
    {
        var (property, type) = shape.Fields[index];
        var (term, clr, nested) = type.Describe();
        var heading = $"{shape.TypeName}.{property} · {term} → {clr}";
        return (term, nested is null ? heading : Describe(nested, markdown: false, counts: null, heading));
    }

    internal static string FormatField(string description, int? count, bool markdown) =>
        FormatPreview(new StringBuilder(description), markdown, count is { } uses ? ContractIndex.ReferenceCount(uses) : null);

    internal (string Label, string Documentation) SignatureField(ImportType shape, int index, ReferenceIndex? references)
    {
        var (term, description) = FieldDescription(shape, index);
        int? count = null;
        if (references is not null && _fieldSources is not null && _fieldSources.TryGetValue(shape, out var source))
            count = references.FieldCount(source.File, source.Names[index]);
        var documentation = FormatField(description, count, markdown: false);
        return ($"{shape.Fields[index].Property}: {term}", documentation);
    }

    internal string? DescribeField(string file, SourceSpan name, ReferenceIndex references, bool markdown)
    {
        if (!_fields.TryGetValue((file, name), out var field))
            return null;
        var (_, description) = FieldDescription(field.Shape, field.Index);
        return FormatField(description, references.FieldCount(file, name), markdown);
    }

    internal static string FormatPreview(StringBuilder text, bool markdown, string? counts = null, bool truncated = false)
    {
        // Keep live counts visible even when the preview is truncated.
        Limit(text, truncated, counts is null ? MaxCharacters : MaxCharacters - counts.Length - 1);
        if (counts is not null)
            text.Append('\n').Append(counts);
        return markdown ? $"```text\n{text}\n```" : text.ToString();
    }

    internal void Add(ImportType shape, string name, string file, int line, bool shared) =>
        _declarations[shape] = new(ContractIndex.AtomText(name), Location(file, line), shared);

    private string Location(string file, int line)
    {
        var path = Path.GetRelativePath(projectDirectory, file);
        if (Path.IsPathRooted(path))
            path = Path.GetFileName(file);
        // A linked file can have arbitrary punctuation. Keep it on one line inside the code block.
        path = path.Replace(Path.DirectorySeparatorChar, '/').ReplaceLineEndings(" ");
        return $"{path}:{line}";
    }

    internal string Describe(ImportType shape, bool markdown, string? counts, string? heading = null)
    {
        StringBuilder text = new(heading);
        var complete = AppendLayouts(text, [shape]);
        return FormatPreview(text, markdown, counts, truncated: !complete);
    }

    private bool AppendLayouts(StringBuilder text, List<ImportType> shapes)
    {
        if (shapes.Count == 0)
            return true;
        HashSet<ImportType> expanded = new(ReferenceEqualityComparer.Instance);
        var remaining = MaxFields;
        foreach (var shape in shapes)
        {
            if (expanded.Contains(shape))
                continue;
            if (remaining == 0 || text.Length >= MaxCharacters)
                return false;
            if (text.Length != 0)
                text.Append("\n\n");
            if (_declarations.TryGetValue(shape, out var declaration))
            {
                var scope = declaration.Shared ? "Shared" : "Local";
                text.Append($"{scope} record {declaration.Name} → {shape.TypeName}");
            }
            else
                text.Append($"Inline record → {shape.TypeName}");
            if (!AppendRecord(shape, ""))
                return false;
        }
        return true;

        // Resolved types have bounded depth. Expand a repeated layout just once per preview.
        bool AppendRecord(ImportType record, string indent)
        {
            if (!expanded.Add(record))
                return true;
            text.Append($"\n{indent}{ContractIndex.AtomText(record.Functor!)}/{record.Fields.Count}");
            if (_declarations.TryGetValue(record, out var info))
                text.Append($" · {info.Location}");
            else if (indent.Length > 0)
                text.Append(" · inline record");
            foreach (var (property, type) in record.Fields)
            {
                if (remaining-- == 0 || text.Length >= MaxCharacters)
                    return false;
                var (term, clr, nested) = type.Describe();
                text.Append($"\n{indent}  {property}  {term} → {clr}");
                if (nested is not null && !AppendRecord(nested, indent + "    "))
                    return false;
            }
            return text.Length <= MaxCharacters;
        }
    }

    private static void Limit(StringBuilder text, bool truncated = false, int maximum = MaxCharacters)
    {
        if (!truncated && text.Length <= maximum)
            return;
        if (text.Length > maximum - 2)
        {
            text.Length = maximum - 2;
            if (char.IsHighSurrogate(text[^1]))
                text.Length--;
        }
        text.Append("\n…");
    }
}
