namespace DotProlog.CodeGen.CSharp;

/// <summary>A scalar or nested collection in a static import signature.</summary>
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

    /// <inheritdoc />
    public override string ToString() => Element is null ? Name : $"{Name}:{Element}";
}
