using System.Runtime.InteropServices;
using DotProlog.Runtime;

namespace DotProlog.Compiler;

// Published entry points can outlive a reload. Only discard the unpublished
// copy, after checking the instructions emitted with the current resolution.
internal sealed class ReloadCodeCache
{
    // Group blocks of the same length within a file. An ordered index
    // uses its own group because every executable block has positive length.
    private const int IndexGroup = 0;
    private readonly Dictionary<string, Dictionary<int, BlockGroup>> _files = new(StringComparer.Ordinal);

    // Keep two pinned indices per bucket, stored plus one so zero means empty.
    // A collision can cost a reuse opportunity but never changes a published operand.
    private readonly (int Recent, int Older)[] _constants = new (int, int)[127];

    private int Bucket(Cell value) => (int)((uint)value.GetHashCode() % (uint)_constants.Length);

    internal int FindConstant(BytecodeProgram program, Cell value)
    {
        ref var pair = ref _constants[Bucket(value)];
        if (pair.Recent != 0 && program.Constants[pair.Recent - 1] == value)
            return pair.Recent - 1;
        if (pair.Older == 0 || program.Constants[pair.Older - 1] != value)
            return -1;
        (pair.Recent, pair.Older) = (pair.Older, pair.Recent);
        return pair.Recent - 1;
    }

    private BlockGroup Group(string file, int length)
    {
        if (!_files.TryGetValue(file, out var groups))
            _files.Add(file, groups = []);
        if (!groups.TryGetValue(length, out var blocks))
            groups.Add(length, blocks = new BlockGroup());
        return blocks;
    }

    private readonly record struct Slot(int Definition, int Fingerprint, int Start);

    // Per-file lookups only append. Address zero is reserved for Stop, so an
    // empty slot ends a probe even when several blocks have the same hash.
    private sealed class BlockGroup
    {
        private Slot[] _slots = new Slot[4];
        private int _count;

        internal bool TryNext(int definition, int fingerprint, ref int cursor, out int start)
        {
            if (cursor < 0)
                cursor = Position(definition, fingerprint, _slots.Length);
            while (_slots[cursor].Start != 0)
            {
                var slot = _slots[cursor];
                cursor = Advance(cursor, _slots.Length);
                if (slot.Definition == definition && slot.Fingerprint == fingerprint)
                {
                    start = slot.Start;
                    return true;
                }
            }
            start = 0;
            return false;
        }

        internal void Add(int definition, int fingerprint, int start, int cursor)
        {
            var slot = new Slot(definition, fingerprint, start);
            var length = _slots.Length;
            if (_count >= length * 3L / 4)
            {
                // Double small tables, then grow by half to limit spare slots
                // and the size of the replacement array during rehashing.
                var limit = length < 64 ? Array.MaxLength : (int)Math.Min(Array.MaxLength, length + length / 2L);
                var capacity = MachineLimits.NextCapacity(length, length + 1L, limit);
                if (capacity < 0)
                    throw new InvalidOperationException("Reload lookup reached the runtime array limit.");
                var expanded = new Slot[capacity];
                foreach (var old in _slots)
                    if (old.Start != 0)
                        Insert(expanded, old);
                Insert(expanded, slot);
                _slots = expanded;
            }
            else
            {
                // A failed TryNext leaves the cursor on the first empty slot.
                _slots[cursor] = slot;
            }
            _count++;
        }

        private static void Insert(Slot[] slots, Slot slot)
        {
            var i = Position(slot.Definition, slot.Fingerprint, slots.Length);
            while (slots[i].Start != 0)
                i = Advance(i, slots.Length);
            slots[i] = slot;
        }

        private static int Position(int definition, int fingerprint, int length) =>
            (int)((uint)HashCode.Combine(definition, fingerprint) % (uint)length);

        private static int Advance(int index, int length) => index + 1 == length ? 0 : index + 1;
    }

    internal int Publish(
        BytecodeProgram program,
        string file,
        int definition,
        int start,
        int constantStart,
        ConstantPool? siblings = null,
        BytecodeProgram.SourceClauseIndex? original = null,
        int ordinal = 0
    )
    {
        var length = program.CodeLength - start;
        var blocks = Group(file, length);
        var fingerprint = Fingerprint(program, start);
        var cursor = -1;
        while (blocks.TryNext(definition, fingerprint, ref cursor, out var previous))
        {
            if (Matches(program, previous, start))
                return Reuse(previous);
        }

        // A position in the initial table only suggests a candidate. Validate
        // the complete emitted range before remembering it for later versions.
        var candidate = original?.Candidate(ordinal, length) ?? -1;
        if (candidate >= 0 && Matches(program, candidate, start))
        {
            blocks.Add(definition, fingerprint, candidate, cursor);
            return Reuse(candidate);
        }

        blocks.Add(definition, fingerprint, start, cursor);
        // Only a new published block owns its tail permanently. A discarded
        // copy could otherwise leave an index into a future private allocation.
        for (var i = constantStart; i < program.ConstantCount; i++)
        {
            ref var pair = ref _constants[Bucket(program.Constants[i])];
            pair.Older = pair.Recent;
            pair.Recent = i + 1;
        }
        return start;

        int Reuse(int address)
        {
            siblings?.ForgetTail(constantStart);
            program.DiscardPrivateCompilation(start, constantStart);
            return address;
        }
    }

    internal int PublishIndex(
        BytecodeProgram program,
        string file,
        int definition,
        List<int> addresses,
        List<Cell> keys,
        int original
    )
    {
        // A table's identity includes every occurrence in source order, even
        // when several positions point at the same pinned clause.
        var blocks = Group(file, IndexGroup);
        var hash = new HashCode();
        hash.Add(OpCode.EnterStatic);
        for (var i = 0; i < addresses.Count; i++)
        {
            hash.Add(addresses[i]);
            hash.Add(keys[i]);
        }
        var fingerprint = hash.ToHashCode();
        var cursor = -1;
        while (blocks.TryNext(definition, fingerprint, ref cursor, out var previous))
        {
            if (MatchesIndex(previous))
                return previous;
        }

        var entry =
            original >= 0 && MatchesIndex(original)
                ? original
                : program.Emit(OpCode.EnterStatic, program.AddReloadIndex(addresses, keys));
        blocks.Add(definition, fingerprint, entry, cursor);
        return entry;

        bool MatchesIndex(int address)
        {
            if (program.Code[address] != (int)OpCode.EnterStatic)
                return false;
            var old = program.StaticIndex(program.Code[address + 1]);
            return old.Addresses.SequenceEqual(CollectionsMarshal.AsSpan(addresses))
                && old.Keys.SequenceEqual(CollectionsMarshal.AsSpan(keys));
        }
    }

    // Hash only selects a candidate. Compare every instruction before reuse.
    private static int Fingerprint(BytecodeProgram program, int start)
    {
        var hash = new HashCode();
        var words = program.Code;
        for (var pc = start; pc < program.CodeLength; )
        {
            var op = (OpCode)words[pc];
            hash.Add(op);
            var count = BytecodeLayout.OperandCount(op);
            for (var operand = 1; operand <= count; operand++)
            {
                var word = words[pc + operand];
                if (operand == 1 && BytecodeLayout.HasConstantOperand(op))
                    hash.Add(program.Constants[word]);
                else
                    hash.Add(operand == BytecodeLayout.AddressOperand(op) ? word - start : word);
            }
            pc += count + 1;
        }
        return hash.ToHashCode();
    }

    private static bool Matches(BytecodeProgram program, int previous, int start)
    {
        var words = program.Code;
        var offset = start - previous;
        for (var pc = start; pc < program.CodeLength; )
        {
            if (words[pc] != words[pc - offset])
                return false;
            var op = (OpCode)words[pc];
            var count = BytecodeLayout.OperandCount(op);
            for (var operand = 1; operand <= count; operand++)
            {
                var current = words[pc + operand];
                var prior = words[pc + operand - offset];
                if (operand == 1 && BytecodeLayout.HasConstantOperand(op))
                {
                    if (program.Constants[current] != program.Constants[prior])
                        return false;
                }
                else if (operand == BytecodeLayout.AddressOperand(op))
                {
                    if (current - offset != prior)
                        return false;
                }
                else if (current != prior)
                    return false;
            }
            pc += count + 1;
        }
        return true;
    }
}
