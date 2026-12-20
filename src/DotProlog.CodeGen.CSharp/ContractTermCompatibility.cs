using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

internal static class ContractTermCompatibility
{
    internal static bool MatchesGroundInput(ContractType type, SyntaxTerm term)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(term);

        if (type.Kind == ContractTypeKind.Term)
        {
            return TryGroundValue(term, out _);
        }

        if (type.Kind is ContractTypeKind.List or ContractTypeKind.Array)
        {
            return MatchesListInput(type.Element!, term);
        }

        return type.Kind switch
        {
            ContractTypeKind.Record => term is CompoundTerm compound
                && compound.Name == type.RecordMapping!.Functor
                && compound.Arity == type.FieldTypes.Count
                && type.FieldTypes.Select((field, i) => MatchesGroundInput(field, compound.Arguments[i])).All(valid => valid),
            ContractTypeKind.Guid
            or ContractTypeKind.DateOnly
            or ContractTypeKind.TimeOnly
            or ContractTypeKind.DateTimeOffset
            or ContractTypeKind.TimeSpan
            or ContractTypeKind.SByte
            or ContractTypeKind.Byte
            or ContractTypeKind.Int16
            or ContractTypeKind.UInt16
            or ContractTypeKind.UInt32
            or ContractTypeKind.UInt64
            or ContractTypeKind.Single
            or ContractTypeKind.Decimal => TryGroundValue(term, out var number) && type.CanMarshalOutput(number),
            ContractTypeKind.Int32 => term is IntegerTerm { Value: >= int.MinValue and <= int.MaxValue },
            ContractTypeKind.Boolean => term is AtomTerm { Name: "true" or "false" },
            ContractTypeKind.Atom => term is AtomTerm,
            ContractTypeKind.String => term is StringValueTerm,
            ContractTypeKind.Integer => term is IntegerTerm
                || term is BigIntegerTerm big && big.Value >= long.MinValue && big.Value <= long.MaxValue,
            ContractTypeKind.Float => term is FloatTerm,
            _ => false,
        };
    }

    internal static bool TryGroundValue(SyntaxTerm term, out PrologValue value)
    {
        ArgumentNullException.ThrowIfNull(term);

        if (term is not CompoundTerm root)
        {
            return TryGroundLeaf(term, out value);
        }

        Stack<GroundFrame> pending = new();
        pending.Push(new GroundFrame(root));

        while (true)
        {
            var frame = pending.Peek();

            if (frame.Index < frame.Arguments.Count)
            {
                var argument = frame.Arguments[frame.Index];
                if (argument is CompoundTerm compound)
                {
                    pending.Push(new GroundFrame(compound));
                    continue;
                }

                if (!TryGroundLeaf(argument, out var leaf))
                {
                    value = null!;
                    return false;
                }

                frame.Values[frame.Index++] = leaf;
                continue;
            }

            pending.Pop();
            var completed = new PrologCompound(frame.Name, frame.Values);

            if (pending.Count == 0)
            {
                value = completed;
                return true;
            }

            var parent = pending.Peek();
            parent.Values[parent.Index++] = completed;
        }
    }

    private static bool TryGroundLeaf(SyntaxTerm term, out PrologValue value)
    {
        switch (term)
        {
            case AtomTerm atom:
                value = new PrologAtom(atom.Name);
                return true;
            case IntegerTerm integer:
                value = IntegerValue(PrologNumber.FromInteger(integer.Value));
                return true;
            case BigIntegerTerm integer:
                value = IntegerValue(PrologNumber.FromBig(integer.Value));
                return true;
            case FloatTerm real:
                value = new PrologFloat(real.Value);
                return true;
            case RationalTerm rational:
                var number = PrologNumber.FromRational(rational.Numerator, rational.Denominator);
                value = number.IsRational ? new PrologRational(number.Numerator, number.Denominator) : IntegerValue(number);
                return true;
            case StringValueTerm text:
                value = new PrologString(text.Value);
                return true;
            default:
                value = null!;
                return false;
        }
    }

    private sealed class GroundFrame(CompoundTerm compound)
    {
        internal string Name { get; } = compound.Name;

        internal IReadOnlyList<SyntaxTerm> Arguments { get; } = compound.Arguments;

        internal PrologValue[] Values { get; } = new PrologValue[compound.Arity];

        internal int Index { get; set; }
    }

    internal static string ShapeOf(PrologValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value switch
        {
            PrologAtom => "atom",
            PrologInteger => "integer",
            PrologBigInteger => "big_integer",
            PrologFloat => "float",
            PrologRational => "rational",
            PrologString => "string",
            PrologVariable => "variable",
            PrologCompound compound when value.TryGetList(out _) => "list",
            PrologCompound compound => $"compound({compound.Name}/{compound.Arguments.Count})",
            _ => "term",
        };
    }

    private static bool MatchesListInput(ContractType element, SyntaxTerm term)
    {
        var current = term;
        while (current is CompoundTerm { Name: ".", Arity: 2 } pair)
        {
            if (!MatchesGroundInput(element, pair.Arguments[0]))
            {
                return false;
            }

            current = pair.Arguments[1];
        }

        return current is AtomTerm { Name: "[]" };
    }

    private static PrologValue IntegerValue(PrologNumber number) =>
        number.IsBig ? new PrologBigInteger(number.Big) : new PrologInteger(number.Integer);
}
