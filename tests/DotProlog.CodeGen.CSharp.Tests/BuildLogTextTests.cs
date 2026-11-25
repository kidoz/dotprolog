using System.Globalization;

namespace DotProlog.CodeGen.CSharp.Tests;

/// <summary>Diagnostic text that crosses into a build log must stay on one line.</summary>
public sealed class BuildLogTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("A contract may hold directives only.", "A contract may hold directives only.")]
    [InlineData("C:\\src\\rules.dpli", "C:\\src\\rules.dpli")]
    [InlineData("a'b\u0301c", "a'b\u0301c")]
    public void TextThatIsAlreadyOneLineIsPassedThrough(string text, string expected) =>
        Assert.Equal(expected, BuildLogText.SingleLine(text));

    [Theory]
    [InlineData("forged\nProgram.cs(1,1): error CS0001: forged", "forged\\nProgram.cs(1,1): error CS0001: forged")]
    [InlineData("a\r\nb", "a\\r\\nb")]
    [InlineData("a\tb", "a\\tb")]
    [InlineData("a\0b", "a\\u0000b")]
    [InlineData("a\u001bb", "a\\u001Bb")]
    [InlineData("a\u007fb", "a\\u007Fb")]
    [InlineData("a\u0085b", "a\\u0085b")]
    [InlineData("a\u009fb", "a\\u009Fb")]
    [InlineData("a\u2028b", "a\\u2028b")]
    [InlineData("a\u2029b", "a\\u2029b")]
    public void EveryLineBreakAndControlCharacterIsShownAsAnEscape(string text, string expected) =>
        Assert.Equal(expected, BuildLogText.SingleLine(text));

    [Fact]
    public void EveryControlCharacterIsChangedAndNothingElseIs()
    {
        // One escape per character: a lost character could hide the forged line.
        foreach (var code in Enumerable.Range(0, 0xA0))
        {
            var character = (char)code;
            var escaped = BuildLogText.SingleLine(character.ToString(CultureInfo.InvariantCulture));

            Assert.Equal(char.IsControl(character), escaped.Length != 1 || escaped[0] != character);
        }
    }

    [Fact]
    public void NoControlCharacterOrLineSeparatorSurvivesALongerText()
    {
        var text = new string([.. Enumerable.Range(0, 0x100).Select(code => (char)code), '\u2028', '\u2029']);

        var result = BuildLogText.SingleLine(text);

        Assert.DoesNotContain(result, character => char.IsControl(character) || character is '\u2028' or '\u2029');
        Assert.StartsWith("\\u0000\\u0001\\u0002", result, StringComparison.Ordinal);
    }
}
