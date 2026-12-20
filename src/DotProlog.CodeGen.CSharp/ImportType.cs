namespace DotProlog.CodeGen.CSharp;

/// <summary>A scalar, record or collection in a static import signature.</summary>
public sealed record ImportType
{
    private ImportType(string name, ImportType? element = null)
    {
        Name = name;
        Element = element;
        Depth = element is null ? 0 : element.Depth + 1;
        DescriptorLength = element is null ? name.Length : (long)name.Length + 1 + element.DescriptorLength;
    }

    // Keep the source name for diagnostic and editor labels. It is absent from the CLR descriptor.
    internal string? MappingName { get; init; }

    internal (string Term, string Clr, ImportType? Nested) Describe()
    {
        if (Element is { } element)
        {
            var (term, clr, nested) = element.Describe();
            return Name == nameof(ImportType.Array)
                ? ($"array({term})", $"{clr}[]", nested)
                : ($"list({term})", $"IReadOnlyList<{clr}>", nested);
        }
        if (TypeName is { } name)
        {
            return (MappingName is { } key ? $"record({(char.IsLower(key[0]) ? key : $"'{key}'")})" : "record", name, this);
        }
        var scalar = ContractType.FromMapping(this, default);
        return (scalar.ToString(), scalar.ClrTypeName, null);
    }

    // Cache these on each shape so checking a graph of shared records never expands it.
    internal int Depth { get; private init; }
    internal long DescriptorLength { get; private init; }

    /// <summary>The scalar or collection constructor name used by the SDK.</summary>
    public string Name { get; }

    /// <summary>The element type of a collection.</summary>
    public ImportType? Element { get; }

    /// <summary>CLR System.SByte.</summary>
    public static ImportType SByte { get; } = new(nameof(SByte));

    /// <summary>CLR System.Byte.</summary>
    public static ImportType Byte { get; } = new(nameof(Byte));

    /// <summary>CLR System.Int16.</summary>
    public static ImportType Int16 { get; } = new(nameof(Int16));

    /// <summary>CLR System.UInt16.</summary>
    public static ImportType UInt16 { get; } = new(nameof(UInt16));

    /// <summary>CLR System.UInt32.</summary>
    public static ImportType UInt32 { get; } = new(nameof(UInt32));

    /// <summary>CLR System.UInt64.</summary>
    public static ImportType UInt64 { get; } = new(nameof(UInt64));

    /// <summary>CLR System.Single.</summary>
    public static ImportType Single { get; } = new(nameof(Single));

    /// <summary>CLR System.Decimal.</summary>
    public static ImportType Decimal { get; } = new(nameof(Decimal));

    /// <summary>Canonical System.Guid atom.</summary>
    public static ImportType Guid { get; } = new(nameof(Guid));

    /// <summary>Canonical System.DateOnly atom.</summary>
    public static ImportType DateOnly { get; } = new(nameof(DateOnly));

    /// <summary>Canonical System.TimeOnly atom.</summary>
    public static ImportType TimeOnly { get; } = new(nameof(TimeOnly));

    /// <summary>Canonical System.DateTimeOffset atom.</summary>
    public static ImportType DateTimeOffset { get; } = new(nameof(DateTimeOffset));

    /// <summary>Canonical System.TimeSpan atom.</summary>
    public static ImportType TimeSpan { get; } = new(nameof(TimeSpan));

    /// <summary>Signed 32-bit integer.</summary>
    public static ImportType Int32 { get; } = new(nameof(Int32));

    /// <summary>Signed 64-bit integer.</summary>
    public static ImportType Int64 { get; } = new(nameof(Int64));

    /// <summary>Finite double-precision float.</summary>
    public static ImportType Double { get; } = new(nameof(Double));

    /// <summary>The atoms true and false.</summary>
    public static ImportType Boolean { get; } = new(nameof(Boolean));

    /// <summary>Atom text.</summary>
    public static ImportType Atom { get; } = new(nameof(Atom));

    /// <summary>A Modern string term.</summary>
    public static ImportType String { get; } = new(nameof(String));

    /// <summary>A proper list mapped to a read-only list interface.</summary>
    public static ImportType List(ImportType element) =>
        new(nameof(List), element ?? throw new ArgumentNullException(nameof(element)));

    /// <summary>A proper list mapped to a vector.</summary>
    public static ImportType Array(ImportType element) =>
        new(nameof(Array), element ?? throw new ArgumentNullException(nameof(element)));

    /// <summary>The namespace-qualified CLR class for a record mapping.</summary>
    public string? TypeName { get; private init; }

    /// <summary>The Prolog compound name for a record mapping.</summary>
    public string? Functor { get; private init; }

    /// <summary>Mapped properties in term and constructor order.</summary>
    public IReadOnlyList<(string Property, ImportType Type)> Fields { get; private init; } = [];

    internal static ImportType Record(string type, string functor, IReadOnlyList<(string Property, ImportType Type)> fields)
    {
        var prefix = RecordPrefix(type, functor, fields.Count);
        return new(nameof(Record))
        {
            TypeName = type,
            Functor = functor,
            Fields = fields,
            Depth = 1 + fields.Max(f => f.Type.Depth),
            DescriptorLength = prefix.Length + fields.Sum(f => 2L + f.Property.Length + f.Type.DescriptorLength),
        };
    }

    private static string RecordPrefix(string type, string functor, int count) =>
        FormattableString.Invariant($"Record:{type}:{functor}:{count}");

    /// <inheritdoc />
    public override string ToString()
    {
        if (TypeName is null)
            return Element is null ? Name : $"{Name}:{Element}";

        // Identifiers cannot contain the descriptor separators. Field counts delimit nested records.
        return RecordPrefix(TypeName, Functor!, Fields.Count)
            + ":"
            + string.Join(':', Fields.Select(f => $"{f.Property}:{f.Type}"));
    }
}
