namespace Integration.Tests;

public sealed class DotnetLookupTests
{
    [Theory]
    [InlineData("DotProlog.Compiler.Cli", "plc", 70)]
    [InlineData("DotProlog.LanguageServer", "dotprolog-lsp", 65)]
    public async Task Project_directory_cannot_supply_dotnet(string project, string tool, int expectedExit)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1",
            "Set DOTPROLOG_RUN_AOT_TESTS=1 to build and exercise the tool hosts."
        );
        var root = Directory.CreateTempSubdirectory("dotprolog-lookup-");
        try
        {
            // Use apphosts so dotnet itself is not the executable beside which the OS looks.
            var bin = Path.Combine(root.FullName, "tools");
            var build = await ChildProcess.RunAsync(
                "dotnet",
                ["build", Path.Combine("src", project), "-c", "Release", "-o", bin, "-nr:false"],
                RepositoryLayout.Root
            );
            Assert.True(build.ExitCode == 0, build.Log);
            var suffix = OperatingSystem.IsWindows() ? ".exe" : "";
            var placeholder = Path.Combine(root.FullName, "dotnet" + suffix);
            var token = TestContext.Current.CancellationToken;
            // An inert file would cause a bad executable error if handed to the OS.
            await File.WriteAllTextAsync(placeholder, "placeholder", token);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(placeholder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "main.pl"), "main.", token);
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "App.dplproj"), "<Project />", token);
            var result = await ChildProcess.RunAsync(
                Path.Combine(bin, tool + suffix),
                tool == "plc" ? ["main.pl", "--output", "out", "--aot"] : ["--project", "App.dplproj"],
                root.FullName,
                new Dictionary<string, string?> { ["PATH"] = Path.PathSeparator + ".", ["DOTPROLOG_DOTNET_PATH"] = null },
                timeout: TimeSpan.FromSeconds(30)
            );
            Assert.True(result.ExitCode == expectedExit, result.Log);
            Assert.Contains("dotnet was not found on PATH", result.Log, StringComparison.Ordinal);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
