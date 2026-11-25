using System.Globalization;
using System.Text;

namespace DotProlog.CodeGen.CSharp;

/// <summary>
/// Prepares diagnostic text for a build log. A log shows one diagnostic per line, so a line break
/// inside a message would print as a diagnostic of its own.
/// </summary>
internal static class BuildLogText
{
    /// <summary>
    /// <paramref name="text"/> as a single line: every control character and the Unicode line
    /// separators are shown as an escape. Everything else, backslashes included, is kept as
    /// written, so a path in a message stays readable.
    /// </summary>
    internal static string SingleLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            switch (character)
            {
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (char.IsControl(character) || character is '\u2028' or '\u2029')
                    {
                        builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
