namespace DotProlog.Packages.Tests;

internal static class PropackCli
{
    // The test project builds the standalone CLI without referencing its assembly, so it runs through dotnet.
    public static string Dll()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DotProlog.slnx")))
            directory = directory.Parent;
        if (directory is null)
            throw new InvalidOperationException("Could not locate the package CLI in the repository.");
        return Path.Combine(
            directory.FullName,
            "src",
            "DotProlog.Packages.Cli",
            "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net10.0",
            "propack.dll"
        );
    }
}
