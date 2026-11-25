using System.Diagnostics;
using System.Text.Json;

namespace DotProlog.Packages.Tests;

public sealed class ResolutionDepthTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack depth " + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(_directory, "app");

    public ResolutionDepthTests() => Directory.CreateDirectory(App);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Fact]
    public void Thousands_of_already_satisfied_requests_resolve_on_a_one_mebibyte_stack()
    {
        // 137 packages, each depending on every package after it: 9,317 dependency requests, 9,180 of which an
        // earlier request already satisfied, inside the 10,000-step and 256-package limits.
        const int count = 137;
        DenseGraph(count);
        Write(App, "demo/app", ["demo/p001"]);
        var workspace = new PackageWorkspace(App, Path.Combine(_directory, "cache"));
        InvalidDataException? failure = null;
        var clock = Stopwatch.StartNew();
        // A stack overflow on this thread cannot be caught; it takes the whole test process down.
        var thread = new Thread(
            () =>
            {
                try
                {
                    workspace.Restore();
                }
                catch (InvalidDataException exception)
                {
                    failure = exception;
                }
            },
            1024 * 1024
        );
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "Resolution did not finish within a minute.");
        Assert.True(failure is null, failure?.Message);
        Assert.Equal(count, LockedPackages());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"Resolution took {clock.Elapsed}.");
    }

    [Theory]
    [InlineData(256, true)]
    [InlineData(257, false)]
    public void Resolution_still_stops_at_256_packages(int count, bool resolves)
    {
        for (var index = 1; index <= count; index++)
            Write(Path.Combine(_directory, "p" + index.ToString("D3")), PackageName(index), []);
        Write(App, "demo/app", [.. Enumerable.Range(1, count).Select(PackageName)]);
        AssertLimit(resolves);
    }

    [Theory]
    [InlineData(141, true)]
    [InlineData(142, false)]
    public void Resolution_still_stops_at_10000_steps(int count, bool resolves)
    {
        // The dense graph needs 1 + count * (count - 1) / 2 requests: 141 packages need 9,871 and 142 need 10,012.
        DenseGraph(count);
        Write(App, "demo/app", ["demo/p001"]);
        AssertLimit(resolves);
    }

    private static string PackageName(int index) => "demo/p" + index.ToString("D3");

    // Every package depends on all packages after it. That has no cycle, yet the first descent meets thousands
    // of requests that an earlier request already satisfied.
    private void DenseGraph(int count)
    {
        for (var index = 1; index <= count; index++)
            Write(
                Path.Combine(_directory, "p" + index.ToString("D3")),
                PackageName(index),
                [.. Enumerable.Range(index + 1, count - index).Select(PackageName)]
            );
    }

    private int LockedPackages() =>
        JsonSerializer
            .Deserialize(File.ReadAllText(Path.Combine(App, "propack.lock.json")), PackageJsonContext.Default.PackageLock)!
            .Packages.Count;

    private void AssertLimit(bool resolves)
    {
        var workspace = new PackageWorkspace(App, Path.Combine(_directory, "cache"));
        if (resolves)
        {
            workspace.Restore();
            Assert.True(File.Exists(Path.Combine(App, "propack.lock.json")));
        }
        else
        {
            Assert.Contains(
                "exceeds 10000 steps or 256 packages",
                Assert.Throws<InvalidDataException>(() => workspace.Restore()).Message,
                StringComparison.Ordinal
            );
            Assert.False(File.Exists(Path.Combine(App, "propack.lock.json")));
        }
    }

    // A dependency path is relative to the declaring manifest; every package is a sibling of the application.
    private static void Write(string directory, string name, List<string> dependencies)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "propack.json"),
            JsonSerializer.Serialize(
                new PackageManifest
                {
                    Name = name,
                    Dependencies = dependencies.ToDictionary(
                        d => d,
                        d => new PackageSource { Path = "../" + d["demo/".Length..] },
                        StringComparer.Ordinal
                    ),
                },
                PackageJsonContext.Default.PackageManifest
            )
        );
    }
}
