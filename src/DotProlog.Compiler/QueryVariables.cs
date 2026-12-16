using System.Collections;
using System.Runtime.CompilerServices;

namespace DotProlog.Compiler;

// Shared by the query and its detached answers. Never retain the engine here.
internal sealed class QueryVariables : IReadOnlyList<string>
{
    private const int MaxProbes = 4;
    private readonly string[] _names;
    private readonly int[]? _positions;
    private readonly Dictionary<string, int>? _fallback;

    internal QueryVariables(string[] names)
    {
        _names = names;
        // A short linear scan avoids building a dictionary for small goals.
        if (names.Length <= 4)
            return;

        // A zero marks an empty slot. Pad the end so every probe window
        // is contiguous, even for the last bucket.
        var positions = new int[2 * names.Length + MaxProbes];
        for (var i = 0; i < names.Length; i++)
        {
            var slots = Slots(positions, names[i]);
            var empty = slots.IndexOf(0);
            if (empty < 0)
            {
                _fallback = new Dictionary<string, int>(names.Length, StringComparer.Ordinal);
                for (var j = 0; j < names.Length; j++)
                    _fallback.Add(names[j], j);
                return;
            }
            slots[empty] = i + 1;
        }
        _positions = positions;
    }

    private static Span<int> Slots(int[] positions, string key)
    {
        // Variable names often share a prefix. Hash a short suffix, then
        // compare the entire name on lookup.
        uint hash = 0;
        for (var i = Math.Max(0, key.Length - 4); i < key.Length; i++)
            hash = hash * 13 + key[i];
        var start = (int)(hash % (uint)(positions.Length - MaxProbes + 1));
        return positions.AsSpan(start, MaxProbes);
    }

    public int Count => _names.Length;

    public string this[int index] => _names[index];

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_names).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Find(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_positions is { } positions)
        {
            foreach (var slot in Slots(positions, key))
            {
                if (slot == 0)
                    break;
                if (_names[slot - 1] == key)
                    return slot - 1;
            }
            return -1;
        }
        if (_fallback is not null)
            return _fallback.TryGetValue(key, out var position) ? position : -1;

        for (var i = 0; i < _names.Length; i++)
        {
            if (_names[i] == key)
                return i;
        }
        return -1;
    }
}
