namespace DotProlog.Packages.Tests;

[Collection("Git environment")]
public sealed class ExecutableResolutionTests : IDisposable
{
    private const string Tool = "propack-resolve-probe";
    private const UnixFileMode ExecutableMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack executables " + Guid.NewGuid().ToString("N"));

    public ExecutableResolutionTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Fact]
    public void Resolution_searches_only_absolute_PATH_entries_and_never_the_current_directory()
    {
        var tools = Executable("tools");
        var planted = Executable("planted");
        // An empty entry and a relative entry both denote the current directory, which holds a planted executable.
        // PATH is "<empty><separator>tools<separator>." : neither the empty nor the relative entry may be used.
        // Windows spells the extension as PATHEXT does, which can differ from the file's name in letter case.
        RunInside(
            Path.GetDirectoryName(planted)!,
            Path.PathSeparator + Path.GetDirectoryName(tools) + Path.PathSeparator + ".",
            () =>
                Assert.Equal(
                    tools,
                    PackageFiles.ResolveExecutable(Tool),
                    OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
                )
        );
    }

    // The bare name is not handed back for the platform to search: that search runs a program of the
    // name from the current directory on Windows and from a relative entry on Unix.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    public void Resolution_finds_nothing_when_no_absolute_entry_has_the_file(string? searchPath)
    {
        var planted = Executable("planted");
        RunInside(
            Path.GetDirectoryName(planted)!,
            searchPath,
            () =>
            {
                Assert.Null(PackageFiles.ResolveExecutable(Tool, searchPath, [""]));
                Assert.Throws<IOException>(() => PackageFiles.ResolveExecutable(Tool));
            }
        );
    }

    [Fact]
    public void A_planted_program_is_not_run_when_no_absolute_entry_has_the_tool()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This planted program is a POSIX shell script.");
        var marker = Path.Combine(_directory, "planted-ran");
        var fake = Executable("planted", Tool, "#!/bin/sh\ntouch '" + marker + "'\nexit 99\n");
        RunInside(
            Path.GetDirectoryName(fake)!,
            "." + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            () =>
            {
                var error = Assert.Throws<IOException>(() => PackageFiles.ProcessOutput(Tool, ["--version"]));
                Assert.Contains("PATH", error.Message, StringComparison.Ordinal);
                Assert.False(File.Exists(marker));
            }
        );
    }

    // A name with a directory separator is a path: it is not searched for, only used as it is.
    [Theory]
    [InlineData("tools/probe")]
    [InlineData("./probe")]
    [InlineData("../probe")]
    public void Resolution_returns_names_with_a_directory_separator_unchanged(string name) =>
        Assert.Equal(name, PackageFiles.ResolveExecutable(name, "", [".exe"]));

    [Fact]
    public void Resolution_takes_a_backslash_as_a_separator_only_on_windows()
    {
        // On Windows the name is a path. Elsewhere a backslash is an ordinary character, so the
        // name is the name of a program that nothing on PATH has.
        Assert.Equal(
            OperatingSystem.IsWindows() ? "tools\\probe" : null,
            PackageFiles.ResolveExecutable("tools\\probe", "", [".exe"])
        );
    }

    [Fact]
    public void Windows_branch_tries_each_extension_in_order_inside_one_directory()
    {
        var tools = Path.Combine(_directory, "tools");
        Directory.CreateDirectory(tools);
        WriteFile(Path.Combine(tools, "tool.EXE"));
        WriteFile(Path.Combine(tools, "tool.CMD"));
        var searchPath = Path.PathSeparator + tools;
        Assert.Equal(Path.Combine(tools, "tool.CMD"), PackageFiles.ResolveExecutable("tool", searchPath, [".CMD", ".EXE"]));
        Assert.Equal(Path.Combine(tools, "tool.EXE"), PackageFiles.ResolveExecutable("tool", searchPath, [".EXE", ".CMD"]));
        Assert.Null(PackageFiles.ResolveExecutable("tool", searchPath, [""]));
        Assert.Null(PackageFiles.ResolveExecutable("tool", searchPath, [".JS"]));
    }

    [Fact]
    public void Windows_branch_prefers_an_earlier_directory_over_an_earlier_extension()
    {
        var first = Path.Combine(_directory, "first");
        var second = Path.Combine(_directory, "second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        WriteFile(Path.Combine(first, "tool.CMD"));
        WriteFile(Path.Combine(second, "tool.EXE"));
        string[] extensions = [".COM", ".EXE", ".BAT", ".CMD"];
        Assert.Equal(
            Path.Combine(first, "tool.CMD"),
            PackageFiles.ResolveExecutable("tool", first + Path.PathSeparator + second, extensions)
        );
        Assert.Equal(
            Path.Combine(second, "tool.EXE"),
            PackageFiles.ResolveExecutable("tool", second + Path.PathSeparator + first, extensions)
        );
    }

    [Theory]
    [InlineData(null, ".COM;.EXE;.BAT;.CMD")]
    [InlineData("", ".COM;.EXE;.BAT;.CMD")]
    [InlineData("   ", ".COM;.EXE;.BAT;.CMD")]
    [InlineData(".COM;.EXE", ".COM;.EXE")]
    [InlineData("COM;EXE", ".COM;.EXE")]
    [InlineData(" .EXE ;;", ".EXE")]
    public void Windows_extensions_come_from_pathext_with_its_default_when_unset(string? pathExt, string expected) =>
        Assert.Equal(expected, string.Join(';', PackageFiles.PathExtensions(pathExt)));

    [Fact]
    public void Git_is_not_taken_from_a_relative_PATH_entry_or_the_current_directory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "This planted Git executable is a POSIX shell script.");
        var marker = Path.Combine(_directory, "planted-ran");
        var fake = Executable("planted", "git", "#!/bin/sh\ntouch '" + marker + "'\nexit 99\n");
        RunInside(
            Path.GetDirectoryName(fake)!,
            "." + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            () =>
            {
                Assert.StartsWith("git version", PackageFiles.ProcessOutput("git", ["--version"]));
                Assert.False(File.Exists(marker));
            }
        );
    }

    private string Executable(string folder, string name = Tool, string text = "")
    {
        Directory.CreateDirectory(Path.Combine(_directory, folder));
        var path = Path.Combine(_directory, folder, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        WriteFile(path, text);
        return path;
    }

    // On Unix a program on PATH must also carry an execute bit.
    private static void WriteFile(string path, string text = "")
    {
        File.WriteAllText(path, text);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, ExecutableMode);
    }

    private static void RunInside(string directory, string? searchPath, Action action)
    {
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        var previousDirectory = Environment.CurrentDirectory;
        try
        {
            Environment.SetEnvironmentVariable("PATH", searchPath);
            Environment.CurrentDirectory = directory;
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            Environment.CurrentDirectory = previousDirectory;
        }
    }
}
