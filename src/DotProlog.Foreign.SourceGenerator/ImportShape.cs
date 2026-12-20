using Microsoft.CodeAnalysis;

namespace DotProlog.Foreign.SourceGenerator;

/// <summary>One checked descriptor from the SDK, including its Prolog text representation.</summary>
internal sealed class ImportShape(string name, ImportShape? element = null, ImportRecord? record = null)
{
    internal static ImportShape? Parse(string descriptor)
    {
        var parts = descriptor.Split(':');
        var position = 0;
        var shape = ParsePart(0);
        return position == parts.Length ? shape : null;

        ImportShape? ParsePart(int depth)
        {
            if (position == parts.Length)
                return null;
            var kind = parts[position++];
            if (
                kind
                is "Guid"
                    or "DateOnly"
                    or "TimeOnly"
                    or "DateTimeOffset"
                    or "TimeSpan"
                    or "SByte"
                    or "Byte"
                    or "Int16"
                    or "UInt16"
                    or "UInt32"
                    or "UInt64"
                    or "Single"
                    or "Decimal"
                    or "Int32"
                    or "Int64"
                    or "Boolean"
                    or "Double"
                    or "Atom"
                    or "String"
            )
                return new ImportShape(kind);
            if (depth >= 8)
                return null;
            if (kind is "Array" or "List")
                return ParsePart(depth + 1) is { } item ? new ImportShape(kind, item) : null;
            if (kind != "Record" || parts.Length - position < 3)
                return null;

            var type = parts[position++];
            var functor = parts[position++];
            if (
                !int.TryParse(
                    parts[position++],
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var count
                ) || count is < 1 or > 255
            )
                return null;
            var fields = new (string Property, ImportShape Type)[count];
            for (var i = 0; i < count; i++)
            {
                if (position == parts.Length)
                    return null;
                var property = parts[position++];
                if (ParsePart(depth + 1) is not { } field)
                    return null;
                fields[i] = (property, field);
            }
            return new ImportShape(kind, record: new ImportRecord(type, functor, fields));
        }
    }

    // Children bind first so the enclosing constructor can use their exact CLR types.
    internal IEnumerable<ImportRecord> Records()
    {
        if (element is not null)
            return element.Records();
        return record is null ? [] : record.Fields.SelectMany(f => f.Type.Records()).Append(record);
    }

    internal bool Matches(ITypeSymbol symbol) =>
        name switch
        {
            "Record" => SymbolEqualityComparer.Default.Equals(record!.Symbol, symbol),
            "Array" => symbol is IArrayTypeSymbol { IsSZArray: true } vector && element!.Matches(vector.ElementType),
            "List" => symbol is INamedTypeSymbol list
                && list.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T
                && element!.Matches(list.TypeArguments[0]),
            "Guid" or "DateOnly" or "TimeOnly" or "DateTimeOffset" or "TimeSpan" => symbol
                is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsGenericType: false }
                && symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::System." + name,
            "SByte" => symbol.SpecialType == SpecialType.System_SByte,
            "Byte" => symbol.SpecialType == SpecialType.System_Byte,
            "Int16" => symbol.SpecialType == SpecialType.System_Int16,
            "UInt16" => symbol.SpecialType == SpecialType.System_UInt16,
            "UInt32" => symbol.SpecialType == SpecialType.System_UInt32,
            "UInt64" => symbol.SpecialType == SpecialType.System_UInt64,
            "Single" => symbol.SpecialType == SpecialType.System_Single,
            "Decimal" => symbol.SpecialType == SpecialType.System_Decimal,
            "Int32" => symbol.SpecialType == SpecialType.System_Int32,
            "Int64" => symbol.SpecialType == SpecialType.System_Int64,
            "Boolean" => symbol.SpecialType == SpecialType.System_Boolean,
            "Double" => symbol.SpecialType == SpecialType.System_Double,
            "Atom" or "String" => symbol.SpecialType == SpecialType.System_String,
            _ => false,
        };

    // Reference results can be null even when their metadata says otherwise.
    internal string ClrType(bool result = false)
    {
        var nullable = result ? "?" : "";
        return name switch
        {
            "Record" => record!.ClrType + nullable,
            "Array" => element!.ClrType(result) + "[]" + nullable,
            "List" => "global::System.Collections.Generic.IReadOnlyList<" + element!.ClrType(result) + ">" + nullable,
            "Atom" or "String" => "global::System.String" + nullable,
            _ => "global::System." + name,
        };
    }

    internal string Read(string context, string value)
    {
        if (record is not null)
            return $"{record.Converter}({context}, {value})";
        if (element is null)
            return $"{context}.Read{name}({value})";
        var item = element.Read("reader", "item");
        return $"{context}.ReadArray<{element.ClrType()}>({value}, static (reader, item) => {item})";
    }

    internal string Write(string context, string value)
    {
        if (record is not null)
            return $"{record.Converter}({context}, {value})";
        if (element is null)
        {
            var conversion = name switch
            {
                "SByte" or "Byte" or "Int16" or "UInt16" or "UInt32" or "Int32" or "Int64" => "Integer",
                "Single" => "Double",
                _ => name,
            };
            return $"{context}.Write{conversion}({value})";
        }
        var item = element.Write("writer", "item");
        return $"{context}.WriteList<{element.ClrType(result: true)}>({value}, static (writer, item) => {item})";
    }
}
