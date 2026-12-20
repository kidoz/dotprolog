namespace DotProlog.Runtime;

/// <summary>
/// Reads C# values out of marshalled terms. Generated facades call these, which is why the failure
/// messages name the contract mismatch rather than the cell shape.
/// </summary>
public static class PrologMarshal
{
    /// <summary>Reads an atom as a string.</summary>
    public static string ToAtom(PrologValue value) => value as PrologAtom is { } atom ? atom.Name : throw Mismatch(value, "atom");

    /// <summary>Reads the text of a Modern string term.</summary>
    public static string ToStringValue(PrologValue value) =>
        value is PrologString text ? text.Value : throw Mismatch(value, "string");

    /// <summary>Reads an integer in the CLR <see cref="long"/> range from either integer representation.</summary>
    public static long ToInteger(PrologValue value) =>
        value switch
        {
            PrologInteger integer => integer.Value,
            PrologBigInteger big when big.Value >= long.MinValue && big.Value <= long.MaxValue => (long)big.Value,
            _ => throw Mismatch(value, "integer"),
        };

    /// <summary>Reads a signed 32-bit record field without narrowing a larger integer.</summary>
    public static int ToInt32(PrologValue value) =>
        value switch
        {
            PrologInteger { Value: >= int.MinValue and <= int.MaxValue } integer => (int)integer.Value,
            PrologBigInteger big when big.Value >= int.MinValue && big.Value <= int.MaxValue => (int)big.Value,
            _ => throw Mismatch(value, "int32"),
        };

    /// <summary>Reads a boolean field represented by the atom true or false.</summary>
    public static bool ToBoolean(PrologValue value) =>
        value switch
        {
            PrologAtom { Name: "true" } => true,
            PrologAtom { Name: "false" } => false,
            _ => throw Mismatch(value, "boolean"),
        };

    /// <summary>Validates a compound term before constructing the declared record.</summary>
    public static T ToRecord<T>(PrologValue value, string functor, int arity, Func<IReadOnlyList<PrologValue>, T> construct)
    {
        ArgumentNullException.ThrowIfNull(construct);
        return value is PrologCompound compound && compound.Name == functor && compound.Arguments.Count == arity
            ? construct(compound.Arguments)
            : throw Mismatch(value, FormattableString.Invariant($"{functor}/{arity}"));
    }

    /// <summary>Reads an integer of any magnitude, accepting both integer representations.</summary>
    public static System.Numerics.BigInteger ToBigInteger(PrologValue value) =>
        value switch
        {
            PrologInteger integer => integer.Value,
            PrologBigInteger big => big.Value,
            _ => throw Mismatch(value, "integer"),
        };

    /// <summary>Reads a number as a double, accepting an integer where a float was declared.</summary>
    public static double ToFloat(PrologValue value) =>
        value switch
        {
            PrologFloat real => real.Value,
            PrologInteger integer => integer.Value,
            PrologBigInteger big => (double)big.Value,
            PrologRational rational => (double)rational.Numerator / (double)rational.Denominator,
            _ => throw Mismatch(value, "float"),
        };

    /// <summary>Reads a proper list, converting each element with <paramref name="element"/>.</summary>
    public static IReadOnlyList<T> ToList<T>(PrologValue value, Func<PrologValue, T> element) => ToArray(value, element);

    /// <summary>Reads a proper list as an array for a positional constructor.</summary>
    public static T[] ToArray<T>(PrologValue value, Func<PrologValue, T> element)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(element);

        if (!value.TryGetList(out var items))
        {
            throw Mismatch(value, "list");
        }

        var converted = new T[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            converted[i] = element(items[i]);
        }

        return converted;
    }

    /// <summary>Projects a canonical Guid atom.</summary>
    public static Guid ToGuid(PrologValue value) =>
        ClrImportContext.TryGuid(ToAtom(value), out var parsed) ? parsed : throw Mismatch(value, "guid");

    /// <summary>Projects a canonical DateOnly atom.</summary>
    public static DateOnly ToDateOnly(PrologValue value) =>
        ClrImportContext.TryDateOnly(ToAtom(value), out var parsed) ? parsed : throw Mismatch(value, "date_only");

    /// <summary>Projects a canonical TimeOnly atom.</summary>
    public static TimeOnly ToTimeOnly(PrologValue value) =>
        ClrImportContext.TryTimeOnly(ToAtom(value), out var parsed) ? parsed : throw Mismatch(value, "time_only");

    /// <summary>Projects a canonical DateTimeOffset atom.</summary>
    public static DateTimeOffset ToDateTimeOffset(PrologValue value) =>
        ClrImportContext.TryDateTimeOffset(ToAtom(value), out var parsed) ? parsed : throw Mismatch(value, "date_time_offset");

    /// <summary>Projects a canonical TimeSpan atom.</summary>
    public static TimeSpan ToTimeSpan(PrologValue value) =>
        ClrImportContext.TryTimeSpan(ToAtom(value), out var parsed) ? parsed : throw Mismatch(value, "time_span");

    /// <summary>Creates a lossless decimal compound for a typed facade.</summary>
    public static PrologInput DecimalInput(decimal value)
    {
        var (coefficient, scale) = DecimalConversion.Split(value);
        return PrologInput.Compound("decimal", PrologInput.Big(coefficient), PrologInput.Integer(scale));
    }

    /// <summary>Projects a decimal compound without a floating-point conversion.</summary>
    public static decimal ToDecimal(PrologValue value) =>
        ToRecord(
            value,
            "decimal",
            2,
            static fields =>
            {
                var coefficient = ToBigInteger(fields[0]);
                if (System.Numerics.BigInteger.Abs(coefficient).GetBitLength() > 96)
                    throw Mismatch(fields[0], "decimal");
                var scale = ToInteger(fields[1]);
                return scale is >= 0 and <= 28
                    ? DecimalConversion.Create(coefficient, (byte)scale)
                    : throw Mismatch(fields[1], "decimal_scale");
            }
        );

    /// <summary>Projects a checked bounded integer.</summary>
    public static T ToBoundedInteger<T>(PrologValue value)
        where T : System.Numerics.IBinaryInteger<T>, System.Numerics.IMinMaxValue<T>
    {
        var n = ToBigInteger(value);
        if (n < System.Numerics.BigInteger.CreateChecked(T.MinValue) || n > System.Numerics.BigInteger.CreateChecked(T.MaxValue))
            throw Mismatch(value, "integer");
        return T.CreateChecked(n);
    }

    /// <summary>Projects a finite single precision value.</summary>
    public static float ToSingle(PrologValue value) =>
        value is PrologFloat real && float.IsFinite((float)real.Value) ? (float)real.Value : throw Mismatch(value, "single");

    private static PrologException Mismatch(PrologValue value, string expected) =>
        new($"type_error({expected}, {value}) — the contract declared {expected}.");
}
