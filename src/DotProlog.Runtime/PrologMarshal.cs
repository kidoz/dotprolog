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

    private static PrologException Mismatch(PrologValue value, string expected) =>
        new($"type_error({expected}, {value}) — the contract declared {expected}.");
}
