namespace DotProlog;

internal static class ExecutableResolver
{
    internal static string Resolve(string name) =>
        Resolve(
            name,
            Environment.GetEnvironmentVariable("PATH"),
            OperatingSystem.IsWindows() && !Path.HasExtension(name)
                ? PathExtensions(Environment.GetEnvironmentVariable("PATHEXT"))
                : [""]
        )
        ?? throw new IOException($"{name} was not found on PATH. Install it, or put its directory on PATH as an absolute path.");

    // A bare program name is looked up here instead of by the platform, whose search also visits the current
    // directory: a project folder must not be able to supply the tool. Only fully qualified
    // PATH entries are searched, and a name that none of them has is not found. Handed to the platform
    // unchanged, its own search would then run a program of that name from the current directory or from a
    // relative entry. A name with a directory separator is a path and is used as it is.
    internal static string? Resolve(string name, string? searchPath, IReadOnlyList<string> extensions)
    {
        if (name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
            return name;
        foreach (var directory in (searchPath ?? "").Split(Path.PathSeparator))
        {
            // Empty and relative entries resolve through the current directory.
            if (!Path.IsPathFullyQualified(directory))
                continue;
            foreach (var extension in extensions)
            {
                // Join neither normalizes nor throws, so a malformed PATH entry cannot break the lookup.
                var candidate = Path.Join(directory, name + extension);
                if (IsExecutableFile(candidate))
                    return candidate;
            }
        }
        return null;
    }

    // Windows runs a name with each of these extensions; the default is the one cmd.exe uses when PATHEXT is unset.
    internal static IReadOnlyList<string> PathExtensions(string? pathExt)
    {
        string[] fallback = [".COM", ".EXE", ".BAT", ".CMD"];
        if (string.IsNullOrWhiteSpace(pathExt))
            return fallback;
        List<string> extensions = [];
        foreach (var extension in pathExt.Split(';'))
        {
            var trimmed = extension.Trim();
            if (trimmed.Length > 0)
                extensions.Add(trimmed.StartsWith('.') ? trimmed : "." + trimmed);
        }
        return extensions.Count > 0 ? extensions : fallback;
    }

    private static bool IsExecutableFile(string path)
    {
        try
        {
            // False for directories; a symbolic link is accepted as the program it leads to.
            if (!File.Exists(path))
                return false;
            return OperatingSystem.IsWindows()
                || (
                    File.GetUnixFileMode(path)
                    & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)
                ) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
