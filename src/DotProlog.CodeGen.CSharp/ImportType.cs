namespace DotProlog.CodeGen.CSharp;

/// <summary>A scalar, record or collection in a static import signature.</summary>
public sealed record ImportType
{
    private ImportType(string name, ImportType? element = null)
    {
        Name = name;
        Element = element;
    }

    /// <summary>The scalar or collection constructor name used by the SDK.</summary>
    public string Name { get; }

    /// <summary>The element type of a collection.</summary>
    public ImportType? Element { get; }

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

    internal static ImportType Record(string type, string functor, IReadOnlyList<(string Property, ImportType Type)> fields) =>
        new(nameof(Record))
        {
            TypeName = type,
            Functor = functor,
            Fields = fields,
        };

    /// <inheritdoc />
    public override string ToString()
    {
        if (TypeName is null)
            return Element is null ? Name : $"{Name}:{Element}";

        // Identifiers cannot contain the descriptor separators. Field counts delimit nested records.
        var count = Fields.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"Record:{TypeName}:{Functor}:{count}:" + string.Join(':', Fields.Select(f => $"{f.Property}:{f.Type}"));
    }
}
