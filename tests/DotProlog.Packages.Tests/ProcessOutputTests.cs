using System.Diagnostics;
using System.Text;

namespace DotProlog.Packages.Tests;

public sealed class ProcessOutputTests : IDisposable
{
    private const int Mebibyte = 1024 * 1024;
    private const UnixFileMode ExecutableMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack processes " + Guid.NewGuid().ToString("N"));

    public ProcessOutputTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Theory]
    [InlineData(10)]
    [InlineData(Mebibyte)]
    public async Task Bounded_reader_keeps_the_first_bytes_and_drains_the_rest_of_the_stream(int limit)
    {
        var bytes = new byte[3 * Mebibyte];
        for (var index = 0; index < bytes.Length; index++)
            bytes[index] = (byte)('a' + index % 26);
        using var stream = new MemoryStream(bytes, writable: false);
        var text = await PackageFiles.ReadBoundedAsync(stream, limit);
        Assert.Equal(Encoding.ASCII.GetString(bytes, 0, limit), text);
        Assert.Equal(bytes.Length, stream.Position);
    }

    [Fact]
    public async Task Bounded_reader_decodes_a_multibyte_character_cut_at_the_limit_without_reading_further()
    {
        var prefix = new string('a', Mebibyte - 1);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(prefix + "é and more text"));
        var text = await PackageFiles.ReadBoundedAsync(stream);
        Assert.Equal(Mebibyte, text.Length);
        Assert.StartsWith(prefix, text, StringComparison.Ordinal);
        Assert.EndsWith("\uFFFD", text, StringComparison.Ordinal);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Process_output_keeps_one_mebibyte_per_stream_without_blocking_the_child(bool failing)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This fake program is a POSIX shell script.");
        var program = Script(
            "program.sh",
            "#!/bin/sh\n"
                + "head -c 3145728 /dev/zero | tr '\\000' 'o'\n"
                + "head -c 3145728 /dev/zero | tr '\\000' '#' >&2\n"
                + "[ \"$1\" = fail ] && exit 3\n"
                + "exit 0\n"
        );
        if (failing)
        {
            var error = Assert.Throws<IOException>(() => PackageFiles.ProcessOutput(program, ["fail"]));
            Assert.EndsWith(new string('#', Mebibyte), error.Message, StringComparison.Ordinal);
            Assert.Equal(Mebibyte, error.Message.Count(c => c == '#'));
        }
        else
            Assert.Equal(new string('o', Mebibyte), PackageFiles.ProcessOutput(program, ["succeed"]));
    }

    [Fact]
    public void Git_error_output_is_shown_with_control_characters_as_visible_escapes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This fake program is a POSIX shell script.");
        var program = Script("red.sh", "#!/bin/sh\nprintf '\\033[31mred\\033[0m\\n' >&2\nexit 1\n");
        var error = Assert.Throws<IOException>(() => PackageFiles.ProcessOutput(program, []));
        Assert.Contains("failed: \\u001B[31mred\\u001B[0m", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dotprolog", "dotnet-prolog")]
    [InlineData("swi", "swipl")]
    public async Task Run_streams_engine_output_passes_input_through_and_returns_the_engine_exit_code(
        string engine,
        string executable
    )
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This fake engine is a POSIX shell script.");
        // The current directory and a relative PATH entry hold a planted engine; only the absolute entry may be used.
        var planted = Script("planted/" + executable, "#!/bin/sh\necho PLANTED\nexit 99\n");
        Script(
            "legit/" + executable,
            "#!/bin/sh\n"
                + "case \"$*\" in *--version*) echo 'SWI-Prolog version 9.9.9'; exit 0;; esac\n"
                + "echo 'engine: waiting'\n"
                + "IFS= read -r line\n"
                + "echo \"engine: got $line\"\n"
                + "echo 'engine: diagnostic' >&2\n"
                + "exit 7\n"
        );
        var app = Path.Combine(_directory, "app");
        Directory.CreateDirectory(app);
        await File.WriteAllTextAsync(
            Path.Combine(app, "propack.json"),
            "{\"name\":\"demo/app\"}",
            TestContext.Current.CancellationToken
        );
        await File.WriteAllTextAsync(Path.Combine(app, "main.pl"), "main.\n", TestContext.Current.CancellationToken);
        new PackageWorkspace(app, Path.Combine(_directory, "cache")).Restore();
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(planted)!,
        };
        foreach (var argument in new[] { PropackCli.Dll(), "run", "main.pl", "--engine", engine, "--project", app })
            start.ArgumentList.Add(argument);
        start.Environment["PATH"] =
            "."
            + Path.PathSeparator
            + Path.Combine(_directory, "legit")
            + Path.PathSeparator
            + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
        try
        {
            // Nothing reaches this pipe before the engine writes it; a buffered `run` would never unblock the engine.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Assert.Equal("engine: waiting", await process.StandardOutput.ReadLineAsync(timeout.Token));
            await process.StandardInput.WriteLineAsync("go".AsMemory(), TestContext.Current.CancellationToken);
            process.StandardInput.Close();
            var rest = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(7, process.ExitCode);
            Assert.Equal("engine: got go" + Environment.NewLine, rest);
            Assert.Equal("engine: diagnostic" + Environment.NewLine, error);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }

    private string Script(string relative, string text)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, ExecutableMode);
        return path;
    }
}
