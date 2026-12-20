using System.Numerics;

namespace DotProlog.Runtime;

public readonly ref partial struct ClrImportContext
{
    /// <summary>Reads a signed byte.</summary>
    public sbyte ReadSByte(Cell term) => (sbyte)ReadInteger(term, sbyte.MinValue, sbyte.MaxValue, "sbyte");

    /// <summary>Reads an unsigned byte.</summary>
    public byte ReadByte(Cell term) => (byte)ReadInteger(term, 0, byte.MaxValue, "byte");

    /// <summary>Reads a signed 16-bit integer.</summary>
    public short ReadInt16(Cell term) => (short)ReadInteger(term, short.MinValue, short.MaxValue, "int16");

    /// <summary>Reads an unsigned 16-bit integer.</summary>
    public ushort ReadUInt16(Cell term) => (ushort)ReadInteger(term, 0, ushort.MaxValue, "uint16");

    /// <summary>Reads an unsigned 32-bit integer.</summary>
    public uint ReadUInt32(Cell term) => (uint)ReadInteger(term, 0, uint.MaxValue, "uint32");

    /// <summary>Reads an unsigned 64-bit integer without narrowing through Int64.</summary>
    public ulong ReadUInt64(Cell term)
    {
        var integer = IntegerValue(term);
        return integer >= 0 && integer <= ulong.MaxValue ? (ulong)integer : throw PrologErrors.Representation(_machine, "uint64");
    }

    private BigInteger IntegerValue(Cell term)
    {
        var value = Input(term);
        return value.Tag switch
        {
            CellTag.Integer => value.Integer,
            CellTag.BigInteger => _machine.Symbols.GetBig(value.Index),
            _ => throw PrologErrors.Type(_machine, "integer", value),
        };
    }

    /// <summary>Rounds a finite float to binary32, rejecting overflow.</summary>
    public float ReadSingle(Cell term) => (float)Finite((float)ReadDouble(term));

    /// <summary>Reads decimal(Coefficient, Scale) exactly.</summary>
    public decimal ReadDecimal(Cell term)
    {
        Span<Cell> fields = stackalloc Cell[2];
        ReadRecord(term, "decimal", fields);
        var coefficient = IntegerValue(fields[0]);
        if (BigInteger.Abs(coefficient).GetBitLength() > 96)
            throw PrologErrors.Representation(_machine, "decimal");
        var scale = ReadInteger(fields[1], 0, 28, "decimal_scale");
        return DecimalConversion.Create(coefficient, (byte)scale);
    }

    /// <summary>Returns the exact coefficient and scale as a compound.</summary>
    public Cell WriteDecimal(decimal value)
    {
        var (coefficient, scale) = DecimalConversion.Split(value);
        return WriteRecord("decimal", [WriteBig(coefficient), WriteInteger(scale)]);
    }

    /// <summary>Returns an unsigned integer of up to 64 bits.</summary>
    public Cell WriteUInt64(ulong value) => WriteBig(value);

    private Cell WriteBig(BigInteger value) =>
        value >= Cell.MinInteger && value <= Cell.MaxInteger
            ? Cell.Integer60((long)value)
            : Cell.Big(_machine.Symbols.InternBig(value));
}
