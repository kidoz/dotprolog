namespace DotProlog.CodeGen.CSharp;

/// <summary>The term shapes a contract can name.</summary>
public enum ContractTypeKind
{
    /// <summary>An atom, mapped to <see cref="string"/>.</summary>
    Atom,

    /// <summary>An integer, mapped to <see cref="long"/>.</summary>
    Integer,

    /// <summary>A float, mapped to <see cref="double"/>.</summary>
    Float,

    /// <summary>Any term, mapped to <c>PrologValue</c>.</summary>
    Term,

    /// <summary>A list, mapped to <see cref="IReadOnlyList{T}"/>.</summary>
    List,

    /// <summary>A Modern string term, mapped to <see cref="string"/>.</summary>
    String,

    /// <summary>A mapped compound term in a Modern export.</summary>
    Record,

    /// <summary>A signed 32-bit record field.</summary>
    Int32,

    /// <summary>A boolean record field.</summary>
    Boolean,

    /// <summary>An array record field.</summary>
    Array,

    /// <summary>CLR System.SByte.</summary>
    SByte,

    /// <summary>CLR System.Byte.</summary>
    Byte,

    /// <summary>CLR System.Int16.</summary>
    Int16,

    /// <summary>CLR System.UInt16.</summary>
    UInt16,

    /// <summary>CLR System.UInt32.</summary>
    UInt32,

    /// <summary>CLR System.UInt64.</summary>
    UInt64,

    /// <summary>CLR System.Single.</summary>
    Single,

    /// <summary>CLR System.Decimal.</summary>
    Decimal,

    /// <summary>Canonical System.Guid atom.</summary>
    Guid,

    /// <summary>Canonical System.DateOnly atom.</summary>
    DateOnly,

    /// <summary>Canonical System.TimeOnly atom.</summary>
    TimeOnly,

    /// <summary>Canonical System.DateTimeOffset atom.</summary>
    DateTimeOffset,

    /// <summary>Canonical System.TimeSpan atom.</summary>
    TimeSpan,
}
