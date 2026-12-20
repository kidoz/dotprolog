using System.Globalization;

namespace DotProlog.CodeGen.CSharp;

/// <summary>
/// A term shape named by a contract, together with how it crosses the .NET boundary.
/// </summary>
/// <param name="Kind">The shape.</param>
/// <param name="Element">The element shape, for <see cref="ContractTypeKind.List"/>.</param>
public sealed record ContractType(ContractTypeKind Kind, ContractType? Element = null)
{
    /// <summary>The shared record declaration for a mapped compound term.</summary>
    public ImportType? RecordMapping { get; private init; }

    internal Syntax.SourceSpan RecordSpan { get; private init; }
    internal IReadOnlyList<ContractType> FieldTypes { get; private init; } = [];

    internal static ContractType FromMapping(ImportType mapping, Syntax.SourceSpan span) =>
        mapping.Name switch
        {
            nameof(ImportType.Record) => new(ContractTypeKind.Record)
            {
                RecordMapping = mapping,
                RecordSpan = span,
                FieldTypes = mapping.Fields.Select(f => FromMapping(f.Type, span)).ToArray(),
            },
            nameof(ImportType.List) => new(ContractTypeKind.List, FromMapping(mapping.Element!, span)),
            nameof(ImportType.Array) => new(ContractTypeKind.Array, FromMapping(mapping.Element!, span)),
            nameof(ImportType.String) => new(ContractTypeKind.String),
            nameof(ImportType.Atom) => new(ContractTypeKind.Atom),
            nameof(ImportType.SByte) => new(ContractTypeKind.SByte),
            nameof(ImportType.Byte) => new(ContractTypeKind.Byte),
            nameof(ImportType.Int16) => new(ContractTypeKind.Int16),
            nameof(ImportType.UInt16) => new(ContractTypeKind.UInt16),
            nameof(ImportType.UInt32) => new(ContractTypeKind.UInt32),
            nameof(ImportType.UInt64) => new(ContractTypeKind.UInt64),
            nameof(ImportType.Single) => new(ContractTypeKind.Single),
            nameof(ImportType.Decimal) => new(ContractTypeKind.Decimal),
            nameof(ImportType.Guid) => new(ContractTypeKind.Guid),
            nameof(ImportType.DateOnly) => new(ContractTypeKind.DateOnly),
            nameof(ImportType.TimeOnly) => new(ContractTypeKind.TimeOnly),
            nameof(ImportType.DateTimeOffset) => new(ContractTypeKind.DateTimeOffset),
            nameof(ImportType.TimeSpan) => new(ContractTypeKind.TimeSpan),
            nameof(ImportType.Int32) => new(ContractTypeKind.Int32),
            nameof(ImportType.Int64) => new(ContractTypeKind.Integer),
            nameof(ImportType.Double) => new(ContractTypeKind.Float),
            nameof(ImportType.Boolean) => new(ContractTypeKind.Boolean),
            _ => throw new ArgumentOutOfRangeException(nameof(mapping)),
        };

    /// <summary>The C# type this maps to.</summary>
    public string ClrTypeName =>
        Kind switch
        {
            ContractTypeKind.Atom or ContractTypeKind.String => "string",
            ContractTypeKind.Record => "global::" + SyntaxFacts.NamespaceDeclaration(RecordMapping!.TypeName!),
            ContractTypeKind.Array => Element!.ClrTypeName + "[]",
            ContractTypeKind.SByte => "sbyte",
            ContractTypeKind.Byte => "byte",
            ContractTypeKind.Int16 => "short",
            ContractTypeKind.UInt16 => "ushort",
            ContractTypeKind.UInt32 => "uint",
            ContractTypeKind.UInt64 => "ulong",
            ContractTypeKind.Single => "float",
            ContractTypeKind.Decimal => "decimal",
            ContractTypeKind.Guid => "global::System.Guid",
            ContractTypeKind.DateOnly => "global::System.DateOnly",
            ContractTypeKind.TimeOnly => "global::System.TimeOnly",
            ContractTypeKind.DateTimeOffset => "global::System.DateTimeOffset",
            ContractTypeKind.TimeSpan => "global::System.TimeSpan",
            ContractTypeKind.Int32 => "int",
            ContractTypeKind.Boolean => "bool",
            ContractTypeKind.Integer => "long",
            ContractTypeKind.Float => "double",
            ContractTypeKind.Term => "global::DotProlog.Runtime.PrologValue",
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"global::System.Collections.Generic.IReadOnlyList<{Element!.ClrTypeName}>"
            ),
        };

    /// <summary>An expression building a <c>PrologInput</c> from the C# expression <paramref name="value"/>.</summary>
    public string ToInputExpression(string value) =>
        Kind switch
        {
            ContractTypeKind.String => $"global::DotProlog.Runtime.PrologInput.String({value})",
            ContractTypeKind.Atom => $"global::DotProlog.Runtime.PrologInput.Atom({value})",
            ContractTypeKind.Record => RecordInput(value),
            ContractTypeKind.Boolean => $"global::DotProlog.Runtime.PrologInput.Atom({value} ? \"true\" : \"false\")",
            ContractTypeKind.Guid =>
                $"global::DotProlog.Runtime.PrologInput.Atom({value}.ToString(\"D\",global::System.Globalization.CultureInfo.InvariantCulture))",
            ContractTypeKind.DateOnly =>
                $"global::DotProlog.Runtime.PrologInput.Atom({value}.ToString(\"O\",global::System.Globalization.CultureInfo.InvariantCulture))",
            ContractTypeKind.TimeOnly =>
                $"global::DotProlog.Runtime.PrologInput.Atom({value}.ToString(\"O\",global::System.Globalization.CultureInfo.InvariantCulture))",
            ContractTypeKind.DateTimeOffset =>
                $"global::DotProlog.Runtime.PrologInput.Atom({value}.ToString(\"O\",global::System.Globalization.CultureInfo.InvariantCulture))",
            ContractTypeKind.TimeSpan =>
                $"global::DotProlog.Runtime.PrologInput.Atom({value}.ToString(\"c\",global::System.Globalization.CultureInfo.InvariantCulture))",
            ContractTypeKind.Decimal => $"global::DotProlog.Runtime.PrologMarshal.DecimalInput({value})",
            ContractTypeKind.UInt64 => $"global::DotProlog.Runtime.PrologInput.Big({value})",
            ContractTypeKind.Single or ContractTypeKind.Float => $"global::DotProlog.Runtime.PrologInput.Float({value})",
            ContractTypeKind.SByte
            or ContractTypeKind.Byte
            or ContractTypeKind.Int16
            or ContractTypeKind.UInt16
            or ContractTypeKind.UInt32
            or ContractTypeKind.Int32
            or ContractTypeKind.Integer => $"global::DotProlog.Runtime.PrologInput.Integer({value})",
            ContractTypeKind.Term => $"global::DotProlog.Runtime.PrologInput.FromValue({value})",
            _ => $"global::DotProlog.Runtime.PrologInput.List(global::System.Linq.Enumerable.ToArray("
                + $"global::System.Linq.Enumerable.Select({value}, __item => {Element!.ToInputExpression("__item")})))",
        };

    /// <summary>An expression reading a C# value out of the <c>PrologValue</c> expression <paramref name="value"/>.</summary>
    public string ToOutputExpression(string value) =>
        Kind switch
        {
            ContractTypeKind.String => $"global::DotProlog.Runtime.PrologMarshal.ToStringValue({value})",
            ContractTypeKind.Atom => $"global::DotProlog.Runtime.PrologMarshal.ToAtom({value})",
            ContractTypeKind.Record => RecordOutput(value),
            ContractTypeKind.Guid => $"global::DotProlog.Runtime.PrologMarshal.ToGuid({value})",
            ContractTypeKind.DateOnly => $"global::DotProlog.Runtime.PrologMarshal.ToDateOnly({value})",
            ContractTypeKind.TimeOnly => $"global::DotProlog.Runtime.PrologMarshal.ToTimeOnly({value})",
            ContractTypeKind.DateTimeOffset => $"global::DotProlog.Runtime.PrologMarshal.ToDateTimeOffset({value})",
            ContractTypeKind.TimeSpan => $"global::DotProlog.Runtime.PrologMarshal.ToTimeSpan({value})",
            ContractTypeKind.Decimal => $"global::DotProlog.Runtime.PrologMarshal.ToDecimal({value})",
            ContractTypeKind.Single => $"global::DotProlog.Runtime.PrologMarshal.ToSingle({value})",
            ContractTypeKind.SByte
            or ContractTypeKind.Byte
            or ContractTypeKind.Int16
            or ContractTypeKind.UInt16
            or ContractTypeKind.UInt32
            or ContractTypeKind.UInt64 => $"global::DotProlog.Runtime.PrologMarshal.ToBoundedInteger<{ClrTypeName}>({value})",
            ContractTypeKind.Int32 => $"global::DotProlog.Runtime.PrologMarshal.ToInt32({value})",
            ContractTypeKind.Boolean => $"global::DotProlog.Runtime.PrologMarshal.ToBoolean({value})",
            ContractTypeKind.Array =>
                $"global::DotProlog.Runtime.PrologMarshal.ToArray({value}, __item => {Element!.ToOutputExpression("__item")})",
            ContractTypeKind.Integer => $"global::DotProlog.Runtime.PrologMarshal.ToInteger({value})",
            ContractTypeKind.Float => $"global::DotProlog.Runtime.PrologMarshal.ToFloat({value})",
            ContractTypeKind.Term => value,
            _ => $"global::DotProlog.Runtime.PrologMarshal.ToList({value}, __item => {Element!.ToOutputExpression("__item")})",
        };

    private string RecordInput(string value)
    {
        var mapping = RecordMapping!;
        var fields = mapping.Fields.Select((field, i) => FieldTypes[i].ToInputExpression($"__record.@{field.Property}!"));
        return $"global::DotProlog.Runtime.PrologInput.Record({value}, static __record => "
            + $"global::DotProlog.Runtime.PrologInput.Compound({SyntaxFacts.Literal(mapping.Functor!)}, {string.Join(", ", fields)}))";
    }

    private string RecordOutput(string value)
    {
        var fields = FieldTypes.Select((field, i) => field.ToOutputExpression(FormattableString.Invariant($"__fields[{i}]")));
        var name = SyntaxFacts.Literal(RecordMapping!.Functor!);
        var arity = FieldTypes.Count.ToString(CultureInfo.InvariantCulture);
        return $"global::DotProlog.Runtime.PrologMarshal.ToRecord({value}, {name}, {arity}, static __fields => "
            + $"new {ClrTypeName}({string.Join(", ", fields)}))";
    }

    internal bool CanMarshalOutput(global::DotProlog.Runtime.PrologValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Kind switch
        {
            ContractTypeKind.String => value is global::DotProlog.Runtime.PrologString,
            ContractTypeKind.Atom => value is global::DotProlog.Runtime.PrologAtom,
            ContractTypeKind.Record => value is Runtime.PrologCompound compound
                && compound.Name == RecordMapping!.Functor
                && compound.Arguments.Count == FieldTypes.Count
                && FieldTypes.Select((field, i) => field.CanMarshalOutput(compound.Arguments[i])).All(valid => valid),
            ContractTypeKind.Boolean => value is Runtime.PrologAtom { Name: "true" or "false" },
            ContractTypeKind.Int32 => value is Runtime.PrologInteger { Value: >= int.MinValue and <= int.MaxValue }
                || value is Runtime.PrologBigInteger big && big.Value >= int.MinValue && big.Value <= int.MaxValue,
            ContractTypeKind.Single => value is Runtime.PrologFloat real && float.IsFinite((float)real.Value),
            ContractTypeKind.Guid => value is Runtime.PrologAtom atom && Runtime.ClrImportContext.TryGuid(atom.Name, out _),
            ContractTypeKind.DateOnly => value is Runtime.PrologAtom atom
                && Runtime.ClrImportContext.TryDateOnly(atom.Name, out _),
            ContractTypeKind.TimeOnly => value is Runtime.PrologAtom atom
                && Runtime.ClrImportContext.TryTimeOnly(atom.Name, out _),
            ContractTypeKind.DateTimeOffset => value is Runtime.PrologAtom atom
                && Runtime.ClrImportContext.TryDateTimeOffset(atom.Name, out _),
            ContractTypeKind.TimeSpan => value is Runtime.PrologAtom atom
                && Runtime.ClrImportContext.TryTimeSpan(atom.Name, out _),
            ContractTypeKind.Decimal => value
                is Runtime.PrologCompound { Name: "decimal", Arguments: [var coefficient, var scale] }
                && Fits(coefficient, -(System.Numerics.BigInteger.One << 96) + 1, (System.Numerics.BigInteger.One << 96) - 1)
                && Fits(scale, 0, 28),
            ContractTypeKind.SByte => Fits(value, sbyte.MinValue, sbyte.MaxValue),
            ContractTypeKind.Byte => Fits(value, byte.MinValue, byte.MaxValue),
            ContractTypeKind.Int16 => Fits(value, short.MinValue, short.MaxValue),
            ContractTypeKind.UInt16 => Fits(value, ushort.MinValue, ushort.MaxValue),
            ContractTypeKind.UInt32 => Fits(value, uint.MinValue, uint.MaxValue),
            ContractTypeKind.UInt64 => Fits(value, ulong.MinValue, ulong.MaxValue),
            ContractTypeKind.Integer => CanMarshalInteger(value),
            ContractTypeKind.Float => value
                is global::DotProlog.Runtime.PrologFloat
                    or global::DotProlog.Runtime.PrologInteger
                    or global::DotProlog.Runtime.PrologBigInteger
                    or global::DotProlog.Runtime.PrologRational,
            ContractTypeKind.Term => true,
            _ => value.TryGetList(out var items) && items.All(CanMarshalOutputElement),
        };
    }

    private static bool Fits(Runtime.PrologValue value, System.Numerics.BigInteger min, System.Numerics.BigInteger max) =>
        value is Runtime.PrologInteger or Runtime.PrologBigInteger
        && Runtime.PrologMarshal.ToBigInteger(value) is var integer
        && integer >= min
        && integer <= max;

    private static bool CanMarshalInteger(global::DotProlog.Runtime.PrologValue value) =>
        value switch
        {
            global::DotProlog.Runtime.PrologInteger => true,
            global::DotProlog.Runtime.PrologBigInteger big => big.Value >= long.MinValue && big.Value <= long.MaxValue,
            _ => false,
        };

    private bool CanMarshalOutputElement(global::DotProlog.Runtime.PrologValue value) => Element!.CanMarshalOutput(value);

    /// <inheritdoc />
    public override string ToString() =>
        Kind switch
        {
            ContractTypeKind.Record => $"record({RecordMapping!.TypeName}, {RecordMapping.Functor}/{FieldTypes.Count})",
            ContractTypeKind.List => $"list({Element})",
            ContractTypeKind.Array => $"array({Element})",
            ContractTypeKind.Guid => "guid",
            ContractTypeKind.DateOnly => "date_only",
            ContractTypeKind.TimeOnly => "time_only",
            ContractTypeKind.DateTimeOffset => "date_time_offset",
            ContractTypeKind.TimeSpan => "time_span",
            _ => Kind.ToString().ToLowerInvariant(),
        };
}
