namespace DotProlog.Packages.Tests;

public sealed class CacheDirectoryTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack cache " + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(_directory, "app");

    public CacheDirectoryTests() => Directory.CreateDirectory(App);

    public void Dispose() => PackageFiles.DeleteDirectory(_directory);

    [Fact]
    public void Restore_creates_a_missing_cache_directory_for_its_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Owner-only access is a Unix permission.");
            return;
        }
        var cache = Path.Combine(_directory, "cache");
        Restore(cache);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(cache));
    }

    [Fact]
    public void Restore_leaves_an_existing_cache_directory_and_new_parent_directories_at_their_modes()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Owner-only access is a Unix permission.");
            return;
        }
        // A plain directory shows what the current umask produces by default.
        var reference = Path.Combine(_directory, "reference");
        Directory.CreateDirectory(reference);
        var defaultMode = File.GetUnixFileMode(reference);
        Assert.NotEqual(OwnerOnly, defaultMode | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite);

        var existing = Path.Combine(_directory, "existing");
        Directory.CreateDirectory(existing);
        var shared = defaultMode | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;
        File.SetUnixFileMode(existing, shared);
        Restore(existing);
        Assert.Equal(shared, File.GetUnixFileMode(existing));

        var nested = Path.Combine(_directory, "a", "b", "cache");
        Restore(nested);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(nested));
        Assert.Equal(defaultMode, File.GetUnixFileMode(Path.Combine(_directory, "a")));
        Assert.Equal(defaultMode, File.GetUnixFileMode(Path.Combine(_directory, "a", "b")));
    }

    private void Restore(string cache)
    {
        File.WriteAllText(Path.Combine(App, "propack.json"), "{\"name\":\"demo/app\"}");
        new PackageWorkspace(App, cache).Restore();
    }
}
