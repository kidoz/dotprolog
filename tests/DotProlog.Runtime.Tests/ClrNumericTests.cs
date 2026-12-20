using System.Numerics;

namespace DotProlog.Runtime.Tests;

public sealed class ClrNumericTests
{
    [Fact]
    public void GuidAndTemporalAtomsPreservePrecisionAndOffset()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        var id = Guid.Parse("29d0310f-1a9b-437e-89d1-ecb7ea1dd7a9");
        Assert.Equal(id, context.ReadGuid(context.WriteGuid(id)));
        var date = new DateOnly(2024, 2, 29);
        Assert.Equal(date, context.ReadDateOnly(context.WriteDateOnly(date)));
        var time = TimeOnly.MaxValue;
        Assert.Equal(time, context.ReadTimeOnly(context.WriteTimeOnly(time)));
        var timestamp = new DateTimeOffset(date, time, TimeSpan.FromMinutes(330));
        Assert.True(timestamp.EqualsExact(context.ReadDateTimeOffset(context.WriteDateTimeOffset(timestamp))));
        Assert.Equal(TimeSpan.MinValue, context.ReadTimeSpan(context.WriteTimeSpan(TimeSpan.MinValue)));
        var invalid = context.WriteAtom("2025-02-29");
        var error = Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadDateOnly(invalid));
        Assert.StartsWith("domain_error(date_only,", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DecimalPreservesMagnitudeAndScale()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        foreach (var value in new[] { decimal.MinValue, decimal.MaxValue, -12.30m, 0.0000m, 0.0000000000000000000000000001m })
            Assert.Equal(decimal.GetBits(value), decimal.GetBits(context.ReadDecimal(context.WriteDecimal(value))));
        var huge = Cell.Big(machine.Symbols.InternBig(BigInteger.One << 96));
        var oversized = context.WriteRecord("decimal", [huge, machine.CreateVariable()]);
        var badScale = context.WriteRecord("decimal", [context.WriteInteger(1), context.WriteInteger(29)]);
        Assert.Equal(
            "representation_error(decimal)",
            Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadDecimal(oversized)).Message
        );
        Assert.Equal(
            "representation_error(decimal_scale)",
            Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadDecimal(badScale)).Message
        );
    }

    [Fact]
    public void IntegersAndSingleCheckBothEdgesBeforeCallingProviders()
    {
        using var machine = new Machine(new BytecodeProgram());
        var context = new ClrImportContext(machine);
        Check("sbyte", sbyte.MinValue, sbyte.MaxValue, static (c, v) => c.ReadSByte(v));
        Check("byte", 0, byte.MaxValue, static (c, v) => c.ReadByte(v));
        Check("int16", short.MinValue, short.MaxValue, static (c, v) => c.ReadInt16(v));
        Check("uint16", 0, ushort.MaxValue, static (c, v) => c.ReadUInt16(v));
        Check("uint32", 0, uint.MaxValue, static (c, v) => c.ReadUInt32(v));
        Check("uint64", 0, ulong.MaxValue, static (c, v) => c.ReadUInt64(v));
        Assert.Equal(ulong.MaxValue, context.ReadUInt64(context.WriteUInt64(ulong.MaxValue)));
        Assert.Equal(0.1f, context.ReadSingle(context.WriteDouble(0.1)));
        Assert.Equal(0f, context.ReadSingle(context.WriteDouble(double.Epsilon)));
        var tooLarge = context.WriteDouble(double.MaxValue);
        Assert.Equal(
            "evaluation_error(float_overflow)",
            Assert.Throws<PrologException>(() => new ClrImportContext(machine).ReadSingle(tooLarge)).Message
        );

        void Check(string name, BigInteger min, BigInteger max, Func<ClrImportContext, Cell, BigInteger> convert)
        {
            foreach (var value in new[] { min, BigInteger.Zero, max })
                Assert.Equal(value, convert(new ClrImportContext(machine), Integer(value)));
            foreach (var value in new[] { min - 1, max + 1 })
                Assert.Equal(
                    $"representation_error({name})",
                    Assert.Throws<PrologException>(() => convert(new ClrImportContext(machine), Integer(value))).Message
                );
        }
        Cell Integer(BigInteger value) =>
            value >= Cell.MinInteger && value <= Cell.MaxInteger
                ? Cell.Integer60((long)value)
                : Cell.Big(machine.Symbols.InternBig(value));
    }
}
