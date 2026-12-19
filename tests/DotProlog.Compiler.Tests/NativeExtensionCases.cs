namespace DotProlog.Compiler.Tests;

/// <summary>Identical callers and later definitions for VM and direct IL dispatch checks.</summary>
internal static class NativeExtensionCases
{
    internal static (string[] Goals, string Callers, string Definitions) Build()
    {
        // A distinct exception proves dispatch even for native procedures that can also succeed.
        const string inventory = """
            between/3 succ/2 plus/3 rational/1 assert/1 nb_setval/2
            nb_getval/2 b_setval/2 b_getval/2 nb_current/2 print/1 print/2
            writeln/1 tab/1 current_stream/1 is_list/1 consult/1 ensure_loaded/1
            msort/2 sort/4 string/1 string_length/2 string_chars/2 string_codes/2
            string_to_atom/2 string_lower/2 string_upper/2 number_string/2 split_string/4 text_to_string/2
            setarg/3 nb_setarg/3 term_size/2 atom_number/2 atom_string/2 atomic_list_concat/2
            atomic_list_concat/3 upcase_atom/2 downcase_atom/2 char_type/2 code_type/2
            """;
        var calls = inventory
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(indicator =>
            {
                var parts = indicator.Split('/');
                var arity = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                return $"{parts[0]}({string.Join(",", Enumerable.Repeat("data", arity))})";
            })
            .ToArray();
        var callers = calls.Select((goal, i) => $"direct({i}) :- {goal}. meta({i}) :- G = {goal}, call(G).");
        var definitions = calls.Select((goal, i) => $"{goal} :- throw(replaced({i})).");
        return (calls, string.Join("\n", callers) + "\n", string.Join("\n", definitions) + "\n");
    }
}
