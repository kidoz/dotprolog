using DotProlog.Syntax;

namespace Integration.Tests;

/// <summary>Reduces only the finite programs produced by GenerateProgram.</summary>
internal static class SwiProgramShrinker
{
    internal sealed record Result(string Source, int Attempts, string Status);

    internal static async Task<Result> ReduceAsync(
        string source,
        string query,
        Func<string, Task<bool>> reproduces,
        CancellationToken token,
        int limit = 64
    )
    {
        token.ThrowIfCancellationRequested();
        if (!await reproduces(source))
            return new(source, 1, "The original mismatch did not repeat in isolation.");

        var best = source;
        var attempts = 1;
        HashSet<string> tried = new(StringComparer.Ordinal) { source };
        while (true)
        {
            var changed = false;
            foreach (var candidate in Candidates(best, query))
            {
                if (candidate.Length >= best.Length || !tried.Add(candidate))
                    continue;
                if (attempts >= limit || token.IsCancellationRequested)
                    return new(best, attempts, "Reduction budget reached.");
                attempts++;
                if (!await reproduces(candidate))
                    continue;
                best = candidate;
                changed = true;
                break;
            }
            if (!changed)
                return new(best, attempts, "No remaining single reduction preserved both traces.");
        }
    }

    private static IEnumerable<string> Candidates(string source, string query)
    {
        // The generator emits no floats, comments, strings or quoted atoms. Split
        // on full stops, not lines, since both dp_each clauses share one line.
        var clauses = source.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string Join(IEnumerable<string> parts) => string.Join(".\n", parts) + ".\n";
        var prefix = query + "(";
        var selected = clauses.Where(c => c.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (selected.Length == 0)
            yield break;

        // Generated queries call helpers directly and never call other queries.
        // Keep possible helpers, including the DCG invoked inside phrase/3.
        // Dropping a dynamic declaration can turn a legal update into a permission error.
        var body = string.Join(" ", selected);
        const string declaration = ":- dynamic(";
        bool Referenced(string clause)
        {
            var call = clause.StartsWith(declaration, StringComparison.Ordinal)
                ? clause[declaration.Length..clause.IndexOf('/')] + "("
                : clause[..(clause.IndexOf('(') + 1)];
            return body.Contains(call, StringComparison.Ordinal);
        }
        yield return Join(clauses.Where(Referenced));

        for (var i = 0; i < clauses.Length; i++)
        {
            if (selected.Length == 1 && clauses[i].StartsWith(prefix, StringComparison.Ordinal))
                continue;
            if (clauses[i].StartsWith(declaration, StringComparison.Ordinal) && Referenced(clauses[i]))
                continue;
            yield return Join(clauses.Where((_, index) => index != i));
        }

        // Do not remove the finite-list guard on dp_each or change arithmetic inputs.
        if (
            !query.StartsWith("dp_tree", StringComparison.Ordinal)
            && query is not ("dp_branch" or "dp_redo" or "dp_cut" or "dp_opaque")
        )
            yield break;
        foreach (var clause in selected)
        {
            var parsed = TermReader.ReadProgram(clause + ".");
            if (!parsed.Success || parsed.Clauses is not [CompoundTerm { Name: ":-", Arguments: [_, var goal] }])
                continue;
            foreach (var smaller in ReduceGoal(clause, goal))
            {
                var replacement = $"{query}(X) :- {smaller}";
                yield return Join(clauses.Select(c => c == clause ? replacement : c));
            }
        }
    }

    // Work on parsed control constructs so a comma inside a predicate's
    // arguments cannot be mistaken for a conjunction.
    private static IEnumerable<string> ReduceGoal(string source, SyntaxTerm goal)
    {
        if (goal is not CompoundTerm term)
            yield break;
        if (term is { Name: "," or ";" or "->", Arguments: [var left, var right] })
        {
            yield return Render(source, left);
            yield return Render(source, right);
            foreach (var simpler in ReduceGoal(source, left))
                yield return $"({simpler} {term.Name} {Render(source, right)})";
            foreach (var simpler in ReduceGoal(source, right))
                yield return $"({Render(source, left)} {term.Name} {simpler})";
        }
        else if (term is { Name: "once" or "call", Arguments: [var inner] })
        {
            yield return Render(source, inner);
            foreach (var simpler in ReduceGoal(source, inner))
                yield return $"{term.Name}({simpler})";
        }
        else if (term is { Name: "catch", Arguments: [var action, var ball, var recovery] })
        {
            yield return Render(source, action);
            yield return Render(source, recovery);
            foreach (var simpler in ReduceGoal(source, action))
                yield return $"catch({simpler}, {Render(source, ball)}, {Render(source, recovery)})";
            foreach (var simpler in ReduceGoal(source, recovery))
                yield return $"catch({Render(source, action)}, {Render(source, ball)}, {simpler})";
        }
    }

    private static string Render(string source, SyntaxTerm goal) =>
        goal switch
        {
            CompoundTerm { Name: "," or ";" or "->", Arguments: [var left, var right] } term =>
                $"({Render(source, left)} {term.Name} {Render(source, right)})",
            CompoundTerm { Name: "\\+", Arguments: [var inner] } => $"\\+ {Render(source, inner)}",
            _ => source.Substring(goal.Span.Start, goal.Span.Length),
        };
}
