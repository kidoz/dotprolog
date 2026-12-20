using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

// The project stores the complete CLR signature so that adding an overload cannot change a binding.
// Only non-injective mappings (text and user-defined classes) require additional choices.
internal sealed record ClrSelection(
    string Identity,
    string Assembly,
    string ReturnType,
    string Predicate,
    string Types,
    string Path
)
{
    internal const string ListPrefix = "System.Collections.Generic.IReadOnlyList[";

    internal static string MetadataName(ImportType type) =>
        type.Name switch
        {
            "Atom" or "String" => "System.String",
            "Array" => MetadataName(type.Element!) + "[]",
            "List" => ListPrefix + MetadataName(type.Element!) + "]",
            "Record" => type.TypeName!,
            _ => "System." + type.Name,
        };

    internal static string[] Choices(string type, IEnumerable<KeyValuePair<string, ImportType>> records, int depth = 0)
    {
        if (depth > 8)
            return [];
        if (type.EndsWith("[]", StringComparison.Ordinal))
            return [.. Choices(type[..^2], records, depth + 1).Select(value => $"array({value})")];
        if (type.StartsWith(ListPrefix, StringComparison.Ordinal) && type.EndsWith(']'))
            return [.. Choices(type[ListPrefix.Length..^1], records, depth + 1).Select(value => $"list({value})")];
        return type switch
        {
            "System.Guid" => ["guid"],
            "System.DateOnly" => ["date_only"],
            "System.TimeOnly" => ["time_only"],
            "System.DateTimeOffset" => ["date_time_offset"],
            "System.TimeSpan" => ["time_span"],
            "System.String" => ["atom", "string"],
            "System.Double" => ["float"],
            "System.Int64" => ["integer"],
            "System.Int32"
            or "System.Boolean"
            or "System.Byte"
            or "System.SByte"
            or "System.Int16"
            or "System.UInt16"
            or "System.UInt32"
            or "System.UInt64"
            or "System.Single"
            or "System.Decimal" => [type[7..].ToLowerInvariant()],
            _ =>
            [
                .. records
                    .Where(pair => pair.Value.TypeName == type && pair.Value.Depth + depth <= 8)
                    .Select(pair => $"record({ContractImport.PredicateText(pair.Key)})")
                    .Order(StringComparer.Ordinal),
            ],
        };
    }

    internal static string Format(string type, string method, string predicate, IReadOnlyList<string> types)
    {
        var modes = types.Select((value, i) => i == types.Count - 1 ? $"out({value})" : $"in({value})");
        return string.Create(
            CultureInfo.InvariantCulture,
            $":- clr_import('{type}', '{method}', {ContractImport.PredicateText(predicate)}/{types.Count}, [{string.Join(", ", modes)}])."
        );
    }

    internal SourceSpan Position(string text)
    {
        if (Identity.Length == 0)
            return SourceSpan.None;
        var i = text.IndexOf(Identity, StringComparison.Ordinal);
        if (i < 0)
            return SourceSpan.None;
        // Two predicates can intentionally expose the same overload with different term mappings.
        if (text.IndexOf(Identity, i + Identity.Length, StringComparison.Ordinal) >= 0)
        {
            try
            {
                using var input = new StringReader(text);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                var elements = XDocument.Load(reader, LoadOptions.SetLineInfo).Descendants();
                var matches = elements
                    .Where(e =>
                        e.Name.LocalName == "PrologClrImport"
                        && (string?)e.Attribute("Include") == Identity
                        && ((string?)e.Attribute("Predicate") ?? (string?)e.Element(e.Name.Namespace + "Predicate")) == Predicate
                    )
                    .Take(2)
                    .ToArray();
                if (matches.Length != 1)
                    return SourceSpan.None;
                var attribute = (IXmlLineInfo)matches[0].Attribute("Include")!;
                var lineStart = 0;
                for (var line = 1; line < attribute.LineNumber; line++)
                    lineStart = text.IndexOf('\n', lineStart) + 1;
                i = text.IndexOf(Identity, lineStart + attribute.LinePosition - 1, StringComparison.Ordinal);
                if (i < 0)
                    return SourceSpan.None;
            }
            catch (XmlException)
            {
                return SourceSpan.None;
            }
        }
        var before = text.AsSpan(0, i);
        return new SourceSpan(i, Identity.Length, before.Count('\n') + 1, i - before.LastIndexOf('\n'));
    }

    internal ContractImport? Resolve(
        string text,
        SharedRecordMappings mappings,
        PrologLanguageMode mode,
        Action<Diagnostic> report
    )
    {
        var span = Position(text);
        ContractImport? Fail(string reason, string id = CodeGenDiagnosticIds.InvalidImport)
        {
            report(new Diagnostic(id, DiagnosticSeverity.Error, $"PrologClrImport '{Identity}': {reason}", span, Path));
            return null;
        }
        if (mode != PrologLanguageMode.Modern)
            return Fail("CLR imports require Modern mode.", CodeGenDiagnosticIds.ImportInStrictIso);
        var open = Identity.IndexOf('(');
        var dot = open > 0 ? Identity.LastIndexOf('.', open) : -1;
        if (
            dot <= 0
            || !Identity.EndsWith(')')
            || string.IsNullOrWhiteSpace(Assembly)
            || string.IsNullOrWhiteSpace(Predicate)
            || !SyntaxFacts.IsDottedIdentifierSequence(Identity[..dot])
            || !(SyntaxFacts.IsIdentifier(Identity[(dot + 1)..open]) || SyntaxFacts.IsKeyword(Identity[(dot + 1)..open]))
        )
            return Fail("Specify Namespace.Type.Method(ParameterTypes), Assembly, ReturnType and Predicate.");
        var args = Identity[(open + 1)..^1];
        string[] parameters = args.Length == 0 ? [] : args.Split(',', StringSplitOptions.TrimEntries);
        if (parameters.Length > 254 || ReturnType.Length == 0)
            return Fail("Supply a return type and at most 254 parameters.");
        string[] signature = [.. parameters, ReturnType];
        string[] types = Types.Length == 0 ? new string[signature.Length] : Types.Split(',', StringSplitOptions.TrimEntries);
        if (types.Length != signature.Length)
            return Fail("Types must list each parameter mapping and the return mapping.");
        var records = mappings.Records.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Type));
        for (var i = 0; i < signature.Length; i++)
        {
            var choices = Choices(signature[i], records);
            if (choices.Length == 0)
                return Fail($"Unsupported type '{signature[i]}' or missing shared record mapping.");
            if (Types.Length == 0 && choices.Length == 1)
                types[i] = choices[0];
            if (!choices.Contains(types[i], StringComparer.Ordinal))
                return Fail($"Specify Types for position {i + 1}. Choose from {string.Join(", ", choices)}.");
        }

        var declaration = Format(Identity[..dot], Identity[(dot + 1)..open], Predicate, types);
        var result = ContractReader.Read(":- clr_module('Selected').\n" + declaration, "DotProlog", Path, mode, mappings);
        if (result.Contract?.Imports is not [var import])
            return Fail(result.Diagnostics.Count > 0 ? result.Diagnostics[0].Message : "Invalid selection.");
        return import with { Span = span, AssemblyName = Assembly };
    }
}
