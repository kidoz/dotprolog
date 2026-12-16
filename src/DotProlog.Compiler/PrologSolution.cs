using System.Collections;
using System.Collections.ObjectModel;
using DotProlog.Runtime;

namespace DotProlog.Compiler;

/// <summary>
/// One answer to a query: the value each of its variables was bound to.
/// </summary>
/// <remarks>
/// Bindings are marshalled when the solution is produced, so a solution stays valid after the query
/// has moved on to the next answer or been abandoned entirely.
/// </remarks>
public sealed class PrologSolution
{
    private readonly QueryVariables _names;
    private readonly PrologValue? _single;
    private readonly PrologValue[]? _values;
    private BindingView? _bindings;

    internal PrologSolution(QueryVariables names, PrologValue single)
    {
        _names = names;
        _single = single;
    }

    internal PrologSolution(QueryVariables names, PrologValue[] values)
    {
        _names = names;
        _values = values;
    }

    private PrologValue ValueAt(int position) => _single ?? _values![position];

    /// <summary>The variables of the query and what they were bound to.</summary>
    public IReadOnlyDictionary<string, PrologValue> Bindings
    {
        get
        {
            if (_names.Count == 0)
                return ReadOnlyDictionary<string, PrologValue>.Empty;
            if (_bindings is { } existing)
                return existing;
            var view = new BindingView(this);
            return Interlocked.CompareExchange(ref _bindings, view, null) ?? view;
        }
    }

    /// <summary>The value bound to <paramref name="variableName"/>.</summary>
    /// <exception cref="KeyNotFoundException">The query has no such variable.</exception>
    public PrologValue this[string variableName]
    {
        get
        {
            var position = _names.Find(variableName);
            return position >= 0
                ? ValueAt(position)
                : throw new KeyNotFoundException($"The given key '{variableName}' was not present in the dictionary.");
        }
    }

    /// <summary>Looks up a variable without throwing when the query does not have it.</summary>
    public bool TryGetValue(string variableName, out PrologValue value)
    {
        var position = _names.Find(variableName);
        value = position < 0 ? null! : ValueAt(position);
        return position >= 0;
    }

    /// <inheritdoc />
    public override string ToString() =>
        _names.Count == 0 ? "true" : string.Join(", ", Bindings.Select(pair => $"{pair.Key} = {pair.Value}"));

    // Keep the dictionary interface off PrologSolution itself. It is a single
    // answer, including when a serializer or LINQ inspects its public shape.
    private sealed class BindingView(PrologSolution solution) : IReadOnlyDictionary<string, PrologValue>
    {
        public int Count => solution._names.Count;
        public IEnumerable<string> Keys => solution._names;
        public IEnumerable<PrologValue> Values
        {
            get
            {
                for (var i = 0; i < Count; i++)
                    yield return solution.ValueAt(i);
            }
        }

        public PrologValue this[string key] => solution[key];

        public bool ContainsKey(string key) => solution._names.Find(key) >= 0;

        public bool TryGetValue(string key, out PrologValue value) => solution.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, PrologValue>> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
                yield return new KeyValuePair<string, PrologValue>(solution._names[i], solution.ValueAt(i));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
