using System.IO.Enumeration;

namespace DotProlog.Compiler;

/// <summary>
/// Spells a source path the way the file system spells it, so that two names for one file are
/// one name. A volume that does not tell letter cases apart makes <c>Foo.pl</c> and <c>foo.pl</c>
/// the same file; a symbolic link makes its path the same file as what it leads to. What a load
/// remembers about a file, and the file a dynamic clause came from, must not depend on how the
/// name was spelled. On a volume that does tell cases apart the two spellings are two files, and
/// they stay two.
/// </summary>
internal static class SourcePath
{
    /// <summary>
    /// The full path of <paramref name="path"/> with every component that exists spelled as the
    /// file system spells it, and every symbolic link replaced by what it leads to. A component is
    /// left as given when its directory cannot be listed or the name is not a valid path.
    /// </summary>
    internal static string Canonical(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (root is null || root.Length >= full.Length)
            {
                return full;
            }

            // Windows spells a drive letter in either case, and a path is compared as it is spelled here.
            var current = OperatingSystem.IsWindows() && root.Length == 3 && root[1] == ':' ? root.ToUpperInvariant() : root;
            Stack<string> pending = new(Components(full, root));
            var followings = 0;

            while (pending.TryPop(out var component))
            {
                var entry = Path.Join(current, Spell(current, component));

                // A link stands for what it leads to, which is walked the same way from its own
                // root; that way may lead through a link met before. What must end is a ring of
                // links, and that is bounded by the number of links followed.
                if (followings < MaxFollowings && LinkTarget(entry) is { } target && Path.GetPathRoot(target) is { } targetRoot)
                {
                    followings++;
                    current = targetRoot;
                    foreach (var part in Components(target, targetRoot))
                    {
                        pending.Push(part);
                    }

                    continue;
                }

                current = entry;
            }

            return current;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Not a name the file system can be asked about. It is compared as it was given.
            return path;
        }
    }

    // Well above the links one path meets in practice, and past the ring of two that would never end.
    private const int MaxFollowings = 40;

    // The components of the path below its root, the last one first.
    private static IEnumerable<string> Components(string path, string root)
    {
        for (var rest = path; rest.Length > root.Length; rest = Path.GetDirectoryName(rest) ?? string.Empty)
        {
            yield return Path.GetFileName(rest);
        }
    }

    /// <summary>
    /// The name of the entry of <paramref name="directory"/> that <paramref name="component"/>
    /// names, as the directory lists it. An exact spelling is that spelling. A spelling that
    /// differs only by case is the listed name when the volume treats the two as one entry, and
    /// the given name when it keeps them apart. A name with no entry stays as given.
    /// </summary>
    private static string Spell(string directory, string component)
    {
        try
        {
            string? otherCase = null;
            using var matches = new MatchingEntries(directory, component);
            while (matches.MoveNext())
            {
                var name = matches.Current;
                if (name == component)
                {
                    return component;
                }

                otherCase ??= name;
            }

            // The listed name is this component only when the volume opens the requested spelling
            // as that entry. Where the volume tells cases apart, the other spelling is a different
            // file, and a missing one keeps the name it was given.
            if (otherCase is null)
            {
                return component;
            }

            var requested = Path.Join(directory, component);
            return File.Exists(requested) || Directory.Exists(requested) ? otherCase : component;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return component;
        }
    }

    // Compare the name in the enumeration buffer before allocating a string. Hidden and
    // system entries can be source files or any of their parent directories.
    private sealed class MatchingEntries(string directory, string component) : FileSystemEnumerator<string>(directory, Options)
    {
        private static readonly EnumerationOptions Options = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry) =>
            entry.FileName.Equals(component, StringComparison.OrdinalIgnoreCase);

        protected override string TransformEntry(ref FileSystemEntry entry) =>
            entry.FileName.SequenceEqual(component) ? component : entry.FileName.ToString();
    }

    /// <summary>
    /// The full path of what <paramref name="path"/> leads to when it is a symbolic link or a
    /// junction, following links that lead to links; null when it is none, or when that cannot be
    /// established.
    /// </summary>
    private static string? LinkTarget(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            {
                return null;
            }

            FileSystemInfo link = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            return link.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// A name as supplied for diagnostics and relative paths, and its identity for this load.
/// A later request resolves the name again because a symbolic link may have changed.
/// </summary>
internal sealed class SourceFile(string name)
{
    internal string Name { get; } = name;
    internal string Canonical { get; } = SourcePath.Canonical(name);

    internal static SourceFile? FromName(string? name) => name is null ? null : new SourceFile(name);
}

/// <summary>A set of source files keyed by their identity at the start of each load.</summary>
internal sealed class SourceFileSet
{
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);

    /// <summary>The files as stored, each spelled as the file system spells it.</summary>
    internal IReadOnlyCollection<string> Files => _files;

    internal void CopyFrom(SourceFileSet source) => _files.UnionWith(source._files);

    internal bool Add(SourceFile file) => _files.Add(file.Canonical);

    internal bool Remove(SourceFile file) => _files.Remove(file.Canonical);

    internal bool Contains(SourceFile file) => _files.Contains(file.Canonical);
}
