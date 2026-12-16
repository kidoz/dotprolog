using System.Collections;
using System.Runtime.CompilerServices;

namespace DotProlog.Compiler;

// Shared by the query and its detached answers. Never retain the engine here.
internal sealed class QueryVariables : IReadOnlyList<string>
{
    private readonly string[] _names;
    private readonly Dictionary<string, int>? _positions;

    internal QueryVariables(string[] names)
    {
        _names = names;
        // A short linear scan avoids building a dictionary for small goals.
        if (names.Length <= 4)
            return;

        _positions = new Dictionary<string, int>(names.Length, StringComparer.Ordinal);
        for (var i = 0; i < names.Length; i++)
            _positions.Add(names[i], i);
    }

    public int Count => _names.Length;

    public string this[int index] => _names[index];

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_names).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Find(string key)
    {
        if (_positions is not null)
            return _positions.TryGetValue(key, out var position) ? position : -1;

        ArgumentNullException.ThrowIfNull(key);
        for (var i = 0; i < _names.Length; i++)
        {
            if (_names[i] == key)
                return i;
        }
        return -1;
    }
}
