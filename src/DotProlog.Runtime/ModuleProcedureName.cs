using System.Text;

namespace DotProlog.Runtime;

/// <summary>Encodes procedure identities without conflating module qualification with atom text.</summary>
public static class ModuleProcedureName
{
    private const char Marker = '\u001f';
    private const char Escape = '\\';
    private const char UserTag = 'U';
    private const char ModuleTag = 'M';

    /// <summary>Returns the compiled key for a predicate in a module.</summary>
    public static string For(string module, string predicate)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(predicate);
        if (module == "user")
        {
            return predicate.IndexOf(Marker) < 0 ? predicate : $"{Marker}{UserTag}{EscapeComponent(predicate)}";
        }

        return $"{Marker}{ModuleTag}{EscapeComponent(module)}{Marker}{EscapeComponent(predicate)}";
    }

    /// <summary>Decodes a compiled key into its source module and predicate atom.</summary>
    public static bool TryDecode(string compiledName, out string module, out string predicate)
    {
        ArgumentNullException.ThrowIfNull(compiledName);
        module = "user";
        predicate = compiledName;
        if (compiledName.Length < 2 || compiledName[0] != Marker)
        {
            return true;
        }

        if (compiledName[1] == UserTag)
        {
            return TryDecodeComponent(compiledName, 2, false, out predicate, out var userEnd) && userEnd == compiledName.Length;
        }

        if (compiledName[1] != ModuleTag)
        {
            return false;
        }

        return TryDecodeComponent(compiledName, 2, true, out module, out var separator)
            && TryDecodeComponent(compiledName, separator + 1, false, out predicate, out var end)
            && end == compiledName.Length;
    }

    /// <summary>Whether a compiled key denotes a procedure outside the user module.</summary>
    public static bool IsModuleQualified(string compiledName)
    {
        ArgumentNullException.ThrowIfNull(compiledName);
        return compiledName.Length >= 2 && compiledName[0] == Marker && compiledName[1] == ModuleTag;
    }

    /// <summary>Returns the conventional display form of a compiled procedure key.</summary>
    public static string Display(string compiledName)
    {
        ArgumentNullException.ThrowIfNull(compiledName);
        return TryDecode(compiledName, out var module, out var predicate) && module != "user"
            ? $"{module}:{predicate}"
            : predicate;
    }

    // These built-ins receive the calling module as an extra first argument.
    internal static string? ContextualBuiltin(string name, int arity, PrologLanguageMode? mode) =>
        (name, arity) switch
        {
            ("predicate_property", 2) => "$predicate_property",
            ("current_predicate", 1) => "$current_predicate",
            ("phrase", 2 or 3) => "$phrase",
            ("op", 3) => "$op",
            ("current_op", 3) => "$current_op",
            ("char_conversion", 2) => "$char_conversion",
            ("current_char_conversion", 2) => "$current_char_conversion",
            ("set_prolog_flag", 2) => "$set_prolog_flag",
            ("current_prolog_flag", 2) => "$current_prolog_flag",
            ("assert", 1) when mode == PrologLanguageMode.Modern => "$assert",
            ("asserta", 1) => "$asserta",
            ("assertz", 1) => "$assertz",
            ("retract", 1) => "$retract",
            ("retractall", 1) => "$retractall",
            ("clause", 2) => "$clause",
            ("abolish", 1) => "$abolish",
            ("write", 1 or 2) => "$write",
            ("writeq", 1 or 2) => "$writeq",
            ("write_term", 2 or 3) => "$write_term",
            ("read", 1 or 2) => "$read",
            ("read_term", 2 or 3) => "$read_term",
            _ => null,
        };

    private static string EscapeComponent(string value)
    {
        var escaped = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            if (character is Marker or Escape)
            {
                escaped.Append(Escape);
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    private static bool TryDecodeComponent(string value, int start, bool stopAtMarker, out string decoded, out int end)
    {
        var result = new StringBuilder(value.Length - start);
        var index = start;
        while (index < value.Length)
        {
            var character = value[index++];
            if (character == Escape)
            {
                if (index == value.Length || value[index] is not (Marker or Escape))
                {
                    decoded = string.Empty;
                    end = index;
                    return false;
                }

                result.Append(value[index++]);
                continue;
            }

            if (character == Marker)
            {
                if (!stopAtMarker)
                {
                    decoded = string.Empty;
                    end = index;
                    return false;
                }

                decoded = result.ToString();
                end = index - 1;
                return true;
            }

            result.Append(character);
        }

        decoded = stopAtMarker ? string.Empty : result.ToString();
        end = index;
        return !stopAtMarker;
    }
}
