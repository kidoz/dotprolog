using System.Globalization;
using DotProlog.Compiler.Cli;

namespace DotProlog.CodeGen.IL.Tests;

public sealed class CompilerCliTests
{
    [Theory]
    [InlineData("--help", "Usage: plc")]
    [InlineData("--version", "plc ")]
    public async Task InformationalOptionsSucceedWithoutSources(string argument, string expectedPrefix)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var exit = await Program.ExecuteAsync([argument], output, error, TestContext.Current.CancellationToken);
        Assert.Equal(0, exit);
        Assert.StartsWith(expectedPrefix, output.ToString(), StringComparison.Ordinal);
        Assert.NotEqual(expectedPrefix, output.ToString().TrimEnd());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--output")]
    [InlineData("--packages")]
    [InlineData("--mode", "invalid")]
    [InlineData("--rid", "osx-arm64")]
    public async Task InvalidArgumentsReturnUsage(params string[] arguments)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var exit = await Program.ExecuteAsync(arguments, output, error, TestContext.Current.CancellationToken);
        Assert.Equal(64, exit);
        Assert.Contains("error:", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("linux-x64;")]
    [InlineData("linux-x64;win-x64")]
    [InlineData("linux-x64,p")]
    [InlineData("linux-x64 -p:Target=Inject")]
    [InlineData("linux/x64")]
    [InlineData("linux_x64")]
    [InlineData("-linux-x64")]
    [InlineData("64x-linux")]
    [InlineData("linux-x64é")]
    [InlineData("linux-x64\nforged.pl(1,1): error")]
    public async Task AnInvalidRidIsAUsageErrorBeforeAnythingRuns(string rid)
    {
        // --rid becomes the value of an MSBuild property, where ';' and ',' separate items, so
        // anything but a runtime identifier could add switches to the publishing build.
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-rid-" + Guid.NewGuid().ToString("N"));
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            var exit = await Program.ExecuteAsync(
                ["missing.pl", "--output", Path.Combine(root, "output"), "--aot", "--rid", rid],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );

            Assert.Equal(64, exit);
            Assert.Contains("--rid", error.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("forged", error.ToString(), StringComparison.Ordinal);
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("linux-x64")]
    [InlineData("linux-musl-x64")]
    [InlineData("linux-arm64")]
    [InlineData("osx-arm64")]
    [InlineData("osx.14-arm64")]
    [InlineData("win-x64")]
    [InlineData("win11-arm64")]
    [InlineData("iossimulator-arm64")]
    [InlineData("browser-wasm")]
    [InlineData("maccatalyst-x64")]
    [InlineData("a")]
    [InlineData("r2d2")]
    public async Task AValidRidPassesArgumentValidation(string rid)
    {
        // The source does not exist, so the run stops on I/O after argument validation: 70, not 64.
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-rid-" + Guid.NewGuid().ToString("N"));
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exit = await Program.ExecuteAsync(
            ["missing.pl", "--output", Path.Combine(root, "output"), "--aot", "--rid", rid],
            TextWriter.Null,
            error,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(70, exit);
        Assert.DoesNotContain("--rid", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARidIsAtMost64Characters()
    {
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var output = Path.Combine(Path.GetTempPath(), "dotprolog-il-rid-" + Guid.NewGuid().ToString("N"), "output");

        var accepted = await Program.ExecuteAsync(
            ["missing.pl", "--output", output, "--aot", "--rid", new string('a', 64)],
            TextWriter.Null,
            error,
            TestContext.Current.CancellationToken
        );
        var rejected = await Program.ExecuteAsync(
            ["missing.pl", "--output", output, "--aot", "--rid", new string('a', 65)],
            TextWriter.Null,
            error,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(70, accepted);
        Assert.Equal(64, rejected);
    }

    [Fact]
    public void PublishingDoesNotReadAResponseFileFromTheOutputDirectoryOrAboveIt()
    {
        // The publishing project opts out of Directory.Build.props and .targets; a response file
        // would otherwise still be read by MSBuild and could add switches to the publish.
        Assert.Equal(
            [
                "publish",
                "PrologProgram.csproj",
                "-c",
                "Release",
                "-r",
                "linux-x64",
                "-o",
                "native",
                "--nologo",
                "-nodereuse:false",
                "-noAutoResponse",
            ],
            Program.PublishArguments("linux-x64")
        );
    }

    [Fact]
    public async Task SourceErrorsLeaveNoOutputAndExistingDirectoriesArePreserved()
    {
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "bad.pl");
            var destination = Path.Combine(root, "output");
            await File.WriteAllTextAsync(source, "p( .", TestContext.Current.CancellationToken);
            using var error = new StringWriter(CultureInfo.InvariantCulture);
            var exit = await Program.ExecuteAsync(
                [source, "--output", destination],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(65, exit);
            Assert.False(Directory.Exists(destination));
            Assert.Contains("DPL", error.ToString(), StringComparison.Ordinal);
            Directory.CreateDirectory(destination);
            var sentinel = Path.Combine(destination, "keep.txt");
            await File.WriteAllTextAsync(sentinel, "keep", TestContext.Current.CancellationToken);
            exit = await Program.ExecuteAsync(
                [source, "--output", destination],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(64, exit);
            Assert.Equal("keep", await File.ReadAllTextAsync(sentinel, TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PathsWithSpacesAndQuotesProduceOnlyIlAndPublishingAssets()
    {
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "quoted ' source.pl");
            var destination = Path.Combine(root, "quoted ' output");
            await File.WriteAllTextAsync(source, ":- initialization(writeln(hello)).", TestContext.Current.CancellationToken);
            using var error = new StringWriter(CultureInfo.InvariantCulture);
            var exit = await Program.ExecuteAsync(
                [source, "--output", destination],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );
            Assert.True(exit == 0, error.ToString());
            Assert.True(File.Exists(Path.Combine(destination, "PrologProgram.dll")));
            Assert.True(File.Exists(Path.Combine(destination, "PrologProgram.pdb")));
            Assert.Empty(Directory.GetFiles(destination, "*.cs"));
            var project = await File.ReadAllTextAsync(
                Path.Combine(destination, "PrologProgram.csproj"),
                TestContext.Current.CancellationToken
            );
            Assert.Contains("Name=\"CoreCompile\"", project, StringComparison.Ordinal);
            Assert.Contains("<PublishAot>true</PublishAot>", project, StringComparison.Ordinal);
            Assert.Contains("<ImportDirectoryBuildProps>false", project, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PackageWorkspaceCompilesAndRunsWithoutPackageSources()
    {
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-packages-" + Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(root, "workspace");
        var cache = Path.Combine(root, "cache");
        Directory.CreateDirectory(workspace);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(workspace, "propack.json"),
                "{\"name\":\"demo/app\",\"version\":\"1.0.0\",\"modules\":{\"words\":\"words.pl\"}}",
                TestContext.Current.CancellationToken
            );
            await File.WriteAllTextAsync(
                Path.Combine(workspace, "words.pl"),
                ":- module(words, [word/1]).\nword(hello).\n",
                TestContext.Current.CancellationToken
            );
            new DotProlog.Packages.PackageWorkspace(workspace, cache).Restore();
            var source = Path.Combine(root, "main.pl");
            var destination = Path.Combine(root, "output");
            await File.WriteAllTextAsync(
                source,
                ":- use_module(library(words)).\n:- initialization(word(hello)).\n",
                TestContext.Current.CancellationToken
            );
            using var error = new StringWriter(CultureInfo.InvariantCulture);
            var exit = await Program.ExecuteAsync(
                [source, "--output", destination, "--packages", workspace],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );
            Assert.True(exit == 0, error.ToString());
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(cache, recursive: true);

            var context = new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true);
            try
            {
                using var image = File.OpenRead(Path.Combine(destination, "PrologProgram.dll"));
                var run = context.LoadFromStream(image).EntryPoint!.CreateDelegate<Func<int>>();
                Assert.Equal(0, run());
            }
            finally
            {
                context.Unload();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PackageErrorsReturnCompileErrorAndLeaveNoOutput()
    {
        var root = Path.Combine(Path.GetTempPath(), "dotprolog-il-package-error-" + Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspace);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(workspace, "propack.json"),
                "{\"name\":\"demo/app\"}",
                TestContext.Current.CancellationToken
            );
            var source = Path.Combine(root, "main.pl");
            var destination = Path.Combine(root, "output");
            await File.WriteAllTextAsync(source, "p(a).\n", TestContext.Current.CancellationToken);
            using var error = new StringWriter(CultureInfo.InvariantCulture);
            var exit = await Program.ExecuteAsync(
                [source, "--output", destination, "--packages", workspace],
                TextWriter.Null,
                error,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(65, exit);
            Assert.Contains("Missing propack.lock.json", error.ToString(), StringComparison.Ordinal);
            Assert.False(Directory.Exists(destination));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
