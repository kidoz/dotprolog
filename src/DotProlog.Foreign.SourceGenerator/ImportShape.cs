using Microsoft.CodeAnalysis;

namespace DotProlog.Foreign.SourceGenerator;

/// <summary>One checked descriptor from the SDK, including its Prolog text representation.</summary>
internal sealed class ImportShape(string name, ImportShape? element = null)
{
    internal static ImportShape? Parse(string descriptor, int depth = 0)
    {
        if (descriptor is "Int32" or "Int64" or "Boolean" or "Double" or "Atom" or "String")
            return new ImportShape(descriptor);

        var separator = descriptor.IndexOf(':');
        if (separator <= 0 || depth >= 8)
            return null;
        var kind = descriptor.Substring(0, separator);
        if (kind is not ("Array" or "List"))
            return null;
        var item = Parse(descriptor.Substring(separator + 1), depth + 1);
        return item is null ? null : new ImportShape(kind, item);
    }

    internal bool Matches(ITypeSymbol symbol) =>
        name switch
        {
            "Array" => symbol is IArrayTypeSymbol { IsSZArray: true } vector && element!.Matches(vector.ElementType),
            "List" => symbol is INamedTypeSymbol list
                && list.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T
                && element!.Matches(list.TypeArguments[0]),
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
            "Array" => element!.ClrType(result) + "[]" + nullable,
            "List" => "global::System.Collections.Generic.IReadOnlyList<" + element!.ClrType(result) + ">" + nullable,
            "Atom" or "String" => "global::System.String" + nullable,
            _ => "global::System." + name,
        };
    }

    internal string Read(string context, string value)
    {
        if (element is null)
            return $"{context}.Read{name}({value})";
        var item = element.Read("reader", "item");
        return $"{context}.ReadArray<{element.ClrType()}>({value}, static (reader, item) => {item})";
    }

    internal string Write(string context, string value)
    {
        if (element is null)
        {
            var conversion = name is "Int32" or "Int64" ? "Integer" : name;
            return $"{context}.Write{conversion}({value})";
        }
        var item = element.Write("writer", "item");
        return $"{context}.WriteList<{element.ClrType(result: true)}>({value}, static (writer, item) => {item})";
    }
}
