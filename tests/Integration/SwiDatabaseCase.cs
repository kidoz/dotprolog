using System.Globalization;
using System.Text;

namespace Integration.Tests;

/// <summary>A self-contained dynamic predicate scenario and its ordered list model.</summary>
internal sealed record SwiDatabaseCase(string Query, string Source, string[] Expected)
{
    internal static SwiDatabaseCase[] Generate(int[] values, Func<int, int> next)
    {
        var facts = values.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        string Pick() => facts[next(facts.Length)];
        var victim = Pick();
        var front = $"front({Pick()})";
        var back = $"back({Pick()})";
        // Only the first answer triggers the update. The suspended enumeration
        // still owns the original sequence, including the duplicate at the end.
        string[] active = ["start", .. facts];
        List<string> current = [.. active];
        current.Remove(victim);
        current.Insert(0, front);
        current.Add(back);
        var replacement = $"new({Pick()})";
        var remaining = facts.Skip(1).ToArray();

        return
        [
            Create(
                "snapshot",
                active,
                p =>
                    $"{p}(V), (V == start -> once(retract({p}({victim}))), asserta({p}({front})), assertz({p}({back})) ; true), "
                    + $"findall(N,{p}(N),L), X = seen(V,L)",
                [.. active.Select(v => $"seen({v},{ListTerm(current)})")]
            ),
            Create(
                "retract",
                active,
                p => $"retract({p}(V)), (V == start -> assertz({p}({back})) ; true), findall(N,{p}(N),L), X = removed(V,L)",
                [.. active.Select((v, i) => $"removed({v},{ListTerm(active.Skip(i + 1).Append(back))})")]
            ),
            Create(
                "clause",
                active,
                p =>
                    $"clause({p}(V),true), (V == start -> abolish({p}/1), assertz({p}({replacement})) ; true), "
                    + $"findall(N,{p}(N),L), X = inspected(V,L)",
                [.. active.Select(v => $"inspected({v},[{replacement}])")]
            ),
            Create(
                "abolish",
                active,
                p =>
                    $"{p}(V), (V == start -> abolish({p}/1), \\+ current_predicate({p}/1), assertz({p}({back})), asserta({p}({front})) ; true), "
                    + $"findall(N,{p}(N),L), X = rebuilt(V,L)",
                [.. active.Select(v => $"rebuilt({v},[{front},{back}])")]
            ),
            Create(
                "failure",
                facts,
                p => $"(once(retract({p}(_))), asserta({p}({front})), fail ; findall(N,{p}(N),X))",
                [ListTerm(remaining.Prepend(front))]
            ),
            Create(
                "once",
                facts,
                p => $"once(retract({p}({facts[0]}))), \\+ retract({p}(missing)), findall(N,{p}(N),X)",
                [ListTerm(remaining)]
            ),
            Create(
                "throw",
                facts,
                p =>
                    $"catch((retract({p}(V)), assertz({p}({back})), throw(saved(V))), saved(Old), findall(N,{p}(N),L)), X = taken(Old,L)",
                [$"taken({facts[0]},{ListTerm(remaining.Append(back))})"]
            ),
            Sequence(facts, next),
        ];
    }

    private static string ListTerm(IEnumerable<string> values) => $"[{string.Join(",", values)}]";

    private static string Store(string name) => "dp_store_" + name;

    private static SwiDatabaseCase Create(string name, string[] facts, Func<string, string> body, string[] expected)
    {
        var predicate = Store(name);
        var query = "dp_db_" + name;
        var source = new StringBuilder().AppendLine($":- dynamic({predicate}/1).");
        foreach (var fact in facts)
            source.AppendLine($"{predicate}({fact}).");
        source.AppendLine($"{query}(X) :- {body(predicate)}.");
        return new(query, source.ToString(), expected);
    }

    private static SwiDatabaseCase Sequence(string[] facts, Func<int, int> next)
    {
        // Snapshot the state after every action, so a later abolition cannot
        // hide an earlier misplaced insertion or removal.
        List<string> state = [.. facts];
        List<string> goals = [];
        List<string> history = [];
        const string name = "steps";
        var predicate = Store(name);
        const int length = 10;
        var reset = 2 + next(length - 4);
        for (var i = 0; i < length; i++)
        {
            var value = facts[next(facts.Length)];
            switch (i == reset ? 4 : next(4))
            {
                case 0:
                    goals.Add($"asserta({predicate}({value}))");
                    state.Insert(0, value);
                    break;
                case 1:
                    goals.Add($"assertz({predicate}({value}))");
                    state.Add(value);
                    break;
                case 2:
                    goals.Add($"(retract({predicate}({value})) -> true ; true)");
                    state.Remove(value);
                    break;
                case 3:
                    goals.Add($"(assertz({predicate}({value})), fail ; true)");
                    state.Add(value);
                    break;
                default:
                    goals.Add($"abolish({predicate}/1), \\+ current_predicate({predicate}/1), assertz({predicate}({value}))");
                    state.Clear();
                    state.Add(value);
                    break;
            }
            goals.Add($"findall(N,{predicate}(N),S{i})");
            history.Add(ListTerm(state));
        }
        goals.Add($"X = {ListTerm(Enumerable.Range(0, length).Select(i => $"S{i}"))}");
        return Create(name, facts, _ => string.Join(", ", goals), [ListTerm(history)]);
    }
}
