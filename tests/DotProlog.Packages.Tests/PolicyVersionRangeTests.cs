using System.Text.Json;

namespace DotProlog.Packages.Tests;

public sealed class PolicyVersionRangeTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack policy " + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_directory, "app");

    public PolicyVersionRangeTests() => Directory.CreateDirectory(Root);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Theory]
    [InlineData("<2.0.0", "1.3.0", true)]
    [InlineData("<2.0.0", "1.9.9", true)]
    [InlineData("<2.0.0", "2.0.0", false)]
    [InlineData("<2.0.0", "2.0.1", false)]
    [InlineData("<=2.0.0", "2.0.0", true)]
    [InlineData(">1.0.0", "1.0.0", false)]
    [InlineData(">1.0.0", "1.0.1", true)]
    [InlineData(">=1.0.0 <1.4.2", "0.9.9", false)]
    [InlineData(">=1.0.0 <1.4.2", "1.0.0", true)]
    [InlineData(">=1.0.0 <1.4.2", "1.4.1", true)]
    [InlineData(">=1.0.0 <1.4.2", "1.4.2", false)]
    [InlineData("=1.3.0", "1.3.0", true)]
    [InlineData("=1.3.0", "1.3.1", false)]
    [InlineData("^1.2.3", "1.9.0", true)]
    [InlineData("^1.2.3", "2.0.0", false)]
    [InlineData("1.3.0", "1.3.0", true)]
    [InlineData("1.3.0", "1.3.1", false)]
    [InlineData("*", "0.0.1", true)]
    [InlineData("\t>=1.0.0  <2.0.0\t", "1.5.0", true)]
    public void Advisory_versions_cover_every_version_in_the_range(string versions, string version, bool blocked)
    {
        Advisory("PROPACK-RANGE", range: versions);
        if (blocked)
        {
            var error = Assert.Throws<InvalidDataException>(() => Enforce(("demo/lib", version)));
            Assert.Contains("PROPACK-RANGE matches demo/lib " + version, error.Message, StringComparison.Ordinal);
        }
        else
            Enforce(("demo/lib", version));
    }

    [Theory]
    [InlineData("1.3.0", "1.3.0", true)]
    [InlineData("1.3.0", "1.3.1", false)]
    public void Advisory_version_still_matches_exactly(string advisoryVersion, string version, bool blocked)
    {
        Advisory("PROPACK-EXACT", version: advisoryVersion);
        if (blocked)
            Assert.Contains(
                "PROPACK-EXACT",
                Assert.Throws<InvalidDataException>(() => Enforce(("demo/lib", version))).Message,
                StringComparison.Ordinal
            );
        else
            Enforce(("demo/lib", version));
    }

    [Theory]
    [InlineData("purple")]
    [InlineData("<")]
    [InlineData(">=")]
    [InlineData("^")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("<2")]
    [InlineData("<2.0.0 purple")]
    [InlineData(">= 1.0.0")]
    [InlineData("<2.0.0<3.0.0")]
    [InlineData("!=1.0.0")]
    [InlineData("1.0.0 || 2.0.0")]
    [InlineData("")]
    [InlineData("   ")]
    public void Unparsable_advisory_ranges_are_rejected_like_other_invalid_fields(string versions)
    {
        Advisory("PROPACK-BAD", range: versions);
        var error = Assert.Throws<InvalidDataException>(() => Enforce(("demo/lib", "1.3.0")));
        Assert.Contains("PROPACK-BAD", error.Message, StringComparison.Ordinal);
        Assert.Contains("version range", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_advisory_requires_a_version_a_version_range_or_a_tree_hash()
    {
        Advisory("PROPACK-EMPTY");
        Assert.Contains(
            "PROPACK-EMPTY requires a version",
            Assert.Throws<InvalidDataException>(() => Enforce(("demo/lib", "1.3.0"))).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Supplied_version_range_and_tree_hash_must_all_match()
    {
        Advisory("PROPACK-BOTH", version: "1.3.0", range: "<2.0.0");
        Assert.Contains(
            "PROPACK-BOTH",
            Assert.Throws<InvalidDataException>(() => Enforce(("demo/lib", "1.3.0"))).Message,
            StringComparison.Ordinal
        );
        Enforce(("demo/lib", "1.2.0"));
        Advisory("PROPACK-HASH", range: "*", hash: new string('0', 64));
        Enforce(("demo/lib", "1.2.0"));
    }

    [Theory]
    [InlineData("1.3.0", true)]
    [InlineData("2.0.0", false)]
    public void A_matching_range_blocks_restore_before_writing_the_lock(string packageVersion, bool blocked)
    {
        var library = Path.Combine(_directory, "lib");
        Directory.CreateDirectory(library);
        File.WriteAllText(
            Path.Combine(library, "propack.json"),
            "{ \"name\": \"demo/lib\", \"version\": \"" + packageVersion + "\" }"
        );
        File.WriteAllText(
            Path.Combine(Root, "propack.json"),
            """{ "name": "demo/app", "dependencies": { "demo/lib": { "path": "../lib" } } }"""
        );
        Advisory("PROPACK-RANGE", range: "<2.0.0");
        var workspace = new PackageWorkspace(Root, Path.Combine(_directory, "cache"));
        if (blocked)
            Assert.Contains(
                "PROPACK-RANGE",
                Assert.Throws<InvalidDataException>(() => workspace.Restore()).Message,
                StringComparison.Ordinal
            );
        else
            workspace.Restore();
        Assert.Equal(!blocked, File.Exists(Path.Combine(Root, "propack.lock.json")));
    }

    // The policy is written as JSON text so the field spellings are the ones a hand-written file uses.
    private void Advisory(string id, string? version = null, string? range = null, string? hash = null)
    {
        List<string> fields = [$$""" "id": {{JsonSerializer.Serialize(id)}}, "package": "demo/lib" """];
        if (version is not null)
            fields.Add($$""" "version": {{JsonSerializer.Serialize(version)}} """);
        if (range is not null)
            fields.Add($$""" "versions": {{JsonSerializer.Serialize(range)}} """);
        if (hash is not null)
            fields.Add($$""" "hash": {{JsonSerializer.Serialize(hash)}} """);
        File.WriteAllText(
            Path.Combine(Root, "propack.policy.json"),
            "{ \"advisories\": [ { " + string.Join(", ", fields) + ", \"summary\": \"Bad.\" } ] }"
        );
    }

    private void Enforce(params (string Name, string Version)[] packages) =>
        PackagePolicyChecker.Enforce(Root, [.. packages.Select(p => new PolicyPackage(p.Name, p.Version, null, Root))]);
}
