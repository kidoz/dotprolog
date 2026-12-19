using System.Text;
using DotProlog.CodeGen.CSharp;

namespace DotProlog.LanguageServer;

// The mapping reader reuses the same object for every reference to a named record.
// Two different declarations may have identical layouts, including the same CLR type.
internal sealed partial class ContractHover(string projectDirectory)
{
    private const int MaxCharacters = 4096;
    private const int MaxFields = 48;

    private sealed record Declaration(string Name, string Location, bool Shared);

    private readonly Dictionary<ImportType, Declaration> _declarations = new(ReferenceEqualityComparer.Instance);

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

    internal string Describe(ImportType shape, bool markdown)
    {
        StringBuilder text = new();
        if (_declarations.TryGetValue(shape, out var declaration))
        {
            var scope = declaration.Shared ? "Shared" : "Local";
            text.Append($"{scope} record {declaration.Name} → {shape.TypeName}");
        }
        else
            text.Append($"Inline record → {shape.TypeName}");
        HashSet<ImportType> expanded = new(ReferenceEqualityComparer.Instance);
        var remaining = MaxFields;
        var complete = AppendRecord(shape, "");
        Limit(text, truncated: !complete);
        return markdown ? $"```text\n{text}\n```" : text.ToString();

        // Resolved types have bounded depth. Expand a repeated layout just once per hover.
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

    private static void Limit(StringBuilder text, bool truncated = false)
    {
        if (!truncated && text.Length <= MaxCharacters)
            return;
        if (text.Length > MaxCharacters - 2)
        {
            text.Length = MaxCharacters - 2;
            if (char.IsHighSurrogate(text[^1]))
                text.Length--;
        }
        text.Append("\n…");
    }
}
