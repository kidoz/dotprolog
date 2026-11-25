namespace DotProlog.Compiler.Cli;

/// <summary>
/// What <c>--rid</c> accepts. The value is handed to <c>dotnet publish -r</c> as an MSBuild property
/// value, where <c>;</c> and <c>,</c> separate items and a space starts another argument, so it is
/// limited to the characters a runtime identifier is made of.
/// </summary>
internal static class RuntimeIdentifier
{
    /// <summary>The longest runtime identifier accepted.</summary>
    internal const int MaxLength = 64;

    /// <summary>
    /// Whether <paramref name="value"/> is letters, digits, <c>-</c> and <c>.</c>, starting with a
    /// letter and no longer than <see cref="MaxLength"/>: the shape of <c>linux-x64</c>,
    /// <c>linux-musl-x64</c>, <c>osx-arm64</c>, and <c>win-x64</c>.
    /// </summary>
    internal static bool IsValid(string value)
    {
        if (value.Length is 0 or > MaxLength || !char.IsAsciiLetter(value[0]))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
