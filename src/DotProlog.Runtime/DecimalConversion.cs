using System.Numerics;

namespace DotProlog.Runtime;

internal static class DecimalConversion
{
    internal static decimal Create(BigInteger coefficient, byte scale)
    {
        var bits = BigInteger.Abs(coefficient);
        return new decimal(
            unchecked((int)(uint)(bits & uint.MaxValue)),
            unchecked((int)(uint)((bits >> 32) & uint.MaxValue)),
            unchecked((int)(uint)(bits >> 64)),
            coefficient.Sign < 0,
            scale
        );
    }

    internal static (BigInteger Coefficient, byte Scale) Split(decimal value)
    {
        Span<int> parts = stackalloc int[4];
        decimal.GetBits(value, parts);
        var magnitude = ((BigInteger)(uint)parts[2] << 64) | ((BigInteger)(uint)parts[1] << 32) | (uint)parts[0];
        return (parts[3] < 0 ? -magnitude : magnitude, (byte)(parts[3] >> 16));
    }
}
