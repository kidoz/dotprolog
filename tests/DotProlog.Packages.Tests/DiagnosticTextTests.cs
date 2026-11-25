namespace DotProlog.Packages.Tests;

public sealed class DiagnosticTextTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack diagnostics " + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_directory, "app");
    private string Cache => Path.Combine(_directory, "cache");

    public DiagnosticTextTests() => Directory.CreateDirectory(Root);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Fact]
    public void Control_characters_become_visible_escapes()
    {
        Assert.Equal(
            @"\u0000\u0008\t\r\n\u001B[31m\u007F\u009Btext\u2028\u2029end",
            PackageFiles.EscapeControl("\0\u0008\t\r\n\u001B[31m\u007F\u009Btext\u2028\u2029end")
        );
        const string printable = "plain text 100% \\u001B is a literal, not an escape: é 中 😀";
        Assert.Equal(printable, PackageFiles.EscapeControl(printable));
    }

    [Fact]
    public void Every_control_character_and_line_separator_is_escaped()
    {
        var text = new string([
            .. Enumerable.Range(0, 0x20).Select(i => (char)i),
            '\u007F',
            .. Enumerable.Range(0x80, 0x20).Select(i => (char)i),
            '\u2028',
            '\u2029',
            'x',
        ]);
        var escaped = PackageFiles.EscapeControl(text);
        Assert.EndsWith("x", escaped, StringComparison.Ordinal);
        Assert.All(escaped, c => Assert.False(char.IsControl(c) || c is '\u2028' or '\u2029'));
        // Every escaped character becomes at least two visible characters.
        Assert.True(escaped.Length >= 2 * text.Length, "Escaped text did not grow as expected.");
    }

    [Fact]
    public void Escaping_is_idempotent_so_a_diagnostic_is_never_escaped_twice()
    {
        const string once = "a\\u001Bb\\nc\\t\\u2028d";
        Assert.Equal(once, PackageFiles.EscapeControl(once));
    }

    [Fact]
    public void A_module_path_with_a_terminal_escape_sequence_is_reported_as_a_visible_escape()
    {
        File.WriteAllText(
            Path.Combine(Root, "propack.json"),
            "{\"name\":\"demo/app\",\"modules\":{\"lib\":\"\\u001b[31mlib.pl\"}}"
        );
        var error = Assert.Throws<InvalidDataException>(() => new PackageWorkspace(Root, Cache).Restore());
        Assert.Equal("Missing Prolog module lib: \\u001B[31mlib.pl", error.Message);
        using var output = new StringWriter();
        using var diagnostic = new StringWriter();
        Assert.Equal(65, PackageCommands.Execute(["restore", "--project", Root, "--cache", Cache], output, diagnostic));
        Assert.Equal("propack: Missing Prolog module lib: \\u001B[31mlib.pl" + Environment.NewLine, diagnostic.ToString());
    }

    [Fact]
    public void An_invalid_module_name_with_a_terminal_escape_sequence_is_reported_as_a_visible_escape()
    {
        File.WriteAllText(
            Path.Combine(Root, "propack.json"),
            "{\"name\":\"demo/app\",\"modules\":{\"\\u001b[2Jevil\":\"lib.pl\"}}"
        );
        var error = Assert.Throws<InvalidDataException>(() => new PackageWorkspace(Root, Cache).Restore());
        Assert.Equal("Invalid module name '\\u001B[2Jevil'; use a lowercase identifier.", error.Message);
    }

    [Fact]
    public void A_license_expression_with_a_terminal_escape_sequence_is_reported_as_a_visible_escape()
    {
        File.WriteAllText(Path.Combine(Root, "propack.json"), "{\"name\":\"demo/app\"}");
        File.WriteAllText(Path.Combine(Root, "UPSTREAM.json"), "{ \"license\": \"\\u001b[31mMIT\" }");
        File.WriteAllText(Path.Combine(Root, "propack.policy.json"), """{ "licenses": ["MIT"] }""");
        var error = Assert.Throws<InvalidDataException>(() => new PackageWorkspace(Root, Cache).Restore());
        Assert.Equal("Package demo/app Invalid license expression '\\u001B[31mMIT'.", error.Message);
    }

    [Fact]
    public void The_cli_keeps_its_own_line_breaks_and_escapes_the_rest_of_a_report()
    {
        File.WriteAllText(Path.Combine(Root, "propack.json"), "{\"name\":\"demo/app\"}");
        new PackageWorkspace(Root, Cache).Restore();
        File.WriteAllText(
            Path.Combine(Root, "propack.policy.json"),
            """
            { "advisories": [
              { "id": "PROPACK-A", "package": "demo/app", "version": "0.1.0", "summary": "First \u001b[31mred." },
              { "id": "PROPACK-B", "package": "demo/app", "version": "0.1.0", "summary": "Second\ttab." }
            ] }
            """
        );
        using var output = new StringWriter();
        using var diagnostic = new StringWriter();
        Assert.Equal(65, PackageCommands.Execute(["check", "--project", Root, "--cache", Cache], output, diagnostic));
        Assert.Equal(
            "propack: Advisory PROPACK-A matches demo/app 0.1.0: First \\u001B[31mred.\n"
                + "Advisory PROPACK-B matches demo/app 0.1.0: Second\\ttab."
                + Environment.NewLine,
            diagnostic.ToString()
        );
    }
}
