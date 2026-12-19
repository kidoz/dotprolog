using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotProlog.Packages;

/// <summary>Restores portable Prolog source packages without starting a Prolog engine.</summary>
public sealed partial class PackageWorkspace
{
    private readonly string _root;
    private readonly string _cache;
    private string ManifestPath => Path.Combine(_root, "propack.json");
    private string LockPath => Path.Combine(_root, "propack.lock.json");

    /// <summary>Creates a workspace with an optional isolated cache directory.</summary>
    public PackageWorkspace(string directory, string? cacheDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _root = Path.GetFullPath(directory);
        _cache = Path.GetFullPath(
            cacheDirectory
                ?? Environment.GetEnvironmentVariable("PROPACK_CACHE")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "propack", "cache-v1")
        );
        // GetRelativePath applies the platform's path comparison and normalizes directory boundaries.
        // Only parent-relative paths and paths on another file-system root are outside the project.
        var relativeCache = Path.GetRelativePath(PackageFiles.CanonicalPath(_root), PackageFiles.CanonicalPath(_cache));
        if (
            !Path.IsPathRooted(relativeCache)
            && relativeCache != ".."
            && !relativeCache.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        )
            throw new ArgumentException("The package cache must be outside the project.", nameof(cacheDirectory));
    }

    /// <summary>Verifies an existing lock and its snapshots without acquiring packages or changing the workspace.</summary>
    public void RestoreOffline() => ValidateLock(ReadManifest(_root), acquire: false);

    /// <summary>Restores dependencies, preserving an existing lock unless update is requested.</summary>
    public void Restore(bool locked = false, bool update = false)
    {
        if (locked && update)
            throw new ArgumentException("Locked restore cannot update dependencies.");
        var manifest = ReadManifest(_root);
        PackageFiles.CreatePrivateDirectory(_cache);
        if (!update && File.Exists(LockPath))
        {
            ValidateLock(manifest, acquire: true);
            return;
        }
        if (locked)
            throw new InvalidDataException("Missing propack.lock.json; run restore first.");
        CheckEngine(manifest, manifest.Engine, null);
        var catalog = ReadCatalog(manifest);
        Dictionary<string, Candidate> selected = new(StringComparer.Ordinal);
        Dictionary<string, Candidate> acquired = new(StringComparer.Ordinal);
        Dictionary<string, string> unavailable = new(StringComparer.Ordinal);
        var pending = manifest.Dependencies.Select(p => new Request(p.Key, p.Value, _root, manifest.Name)).ToList();
        var failure = "No compatible dependency graph.";
        var steps = 0;
        if (!Solve(pending, selected))
            throw new InvalidDataException(
                string.Join('\n', new[] { failure }.Concat(unavailable.Values).Distinct(StringComparer.Ordinal))
            );
        var result = new PackageLock
        {
            ManifestHash = PackageFiles.HashFile(ManifestPath),
            Engine = manifest.Engine,
            Packages = selected
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.Locked with { Source = Portable(p.Value.Locked.Source, p.Value.BundleRoot ?? _root) })
                .ToList(),
        };
        ValidateGraph(manifest, result);
        EnforcePolicy(manifest, result);
        PackageFiles.WriteAtomic(LockPath, JsonSerializer.Serialize(result, PackageJsonContext.Default.PackageLock) + "\n");

        // A stack of frames replaces recursion. A frame holds what a recursive call kept on the thread stack:
        // where a request list is being consumed, which candidates remain for the request at that position,
        // and whether the frame above is testing one of them. An already-satisfied request therefore only
        // advances a position instead of adding a call and copying the remaining requests.
        bool Solve(List<Request> requests, Dictionary<string, Candidate> graph)
        {
            Stack<Frame> stack = new();
            stack.Push(new Frame(requests));
            while (stack.Count > 0)
            {
                var frame = stack.Peek();
                if (!frame.Entered)
                {
                    frame.Entered = true;
                    if (++steps > 10000 || graph.Count > 256)
                        throw new InvalidDataException("Dependency resolution exceeds 10000 steps or 256 packages.");
                    if (frame.Position == frame.Requests.Count)
                        return true;
                    var entry = frame.Requests[frame.Position];
                    ValidateName(entry.Name);
                    ValidateSourcePolicy(entry.Source, entry.AllowLocalSources, entry.BaseDirectory);
                    if (graph.TryGetValue(entry.Name, out var existing))
                    {
                        if (Satisfies(existing.Locked, entry))
                        {
                            frame.Entered = false;
                            frame.Position++;
                            continue;
                        }
                        failure = PackageFiles.EscapeControl(
                            $"Dependency conflict: {entry.Parent} requires {entry.Name} {entry.Source.Version}, but selected {existing.Locked.Version} from another requirement/source."
                        );
                        stack.Pop();
                        continue;
                    }
                    frame.Explicit = HasSource(entry.Source);
                    frame.Candidates = frame.Explicit
                        ? [Normalize(entry.Source, entry.BaseDirectory)]
                        : catalog
                            .GetValueOrDefault(entry.Name, [])
                            .Where(s => PackageVersions.Matches(s.Version, entry.Source.Version))
                            .OrderByDescending(s => PackageVersions.Parse(s.Version))
                            .ToList();
                    if (frame.Candidates.Count == 0)
                        failure = PackageFiles.EscapeControl(
                            $"No candidate for {entry.Name} {entry.Source.Version}, required by {entry.Parent}."
                        );
                }
                else if (frame.Pushed)
                {
                    // The frame pushed for the selected candidate failed: withdraw that candidate and try the next one.
                    graph.Remove(frame.Requests[frame.Position].Name);
                    frame.Pushed = false;
                    frame.Candidate++;
                }
                var request = frame.Requests[frame.Position];
                for (; frame.Candidate < frame.Candidates.Count; frame.Candidate++)
                {
                    var source = frame.Candidates[frame.Candidate];
                    if (!frame.Explicit)
                        ValidateSourcePolicy(source, request.AllowLocalSources);
                    var key = JsonSerializer.Serialize(source, PackageJsonContext.Default.PackageSource);
                    if (!frame.Explicit && unavailable.TryGetValue(key, out var transportFailure))
                    {
                        failure = transportFailure;
                        continue;
                    }
                    if (!acquired.TryGetValue(key, out var candidate))
                    {
                        (string directory, PackageSource pinned) fetched;
                        try
                        {
                            fetched = PackageFiles.Acquire(source, _cache);
                        }
                        catch (Exception exception)
                            when (!frame.Explicit
                                && exception
                                    is IOException
                                        or HttpRequestException
                                        or OperationCanceledException
                                        or System.ComponentModel.Win32Exception
                                        or UnauthorizedAccessException
                            )
                        {
                            failure = PackageFiles.EscapeControl(
                                $"Cannot acquire {request.Name} {source.Version}, required by {request.Parent}: {exception.Message}"
                            );
                            unavailable.Add(key, failure);
                            continue;
                        }
                        var (directory, pinned) = fetched;
                        var package = ReadManifest(directory);
                        ValidatePackageFiles(directory, package, source.Path ?? directory);
                        if (package.Name != request.Name)
                            throw new InvalidDataException($"Expected package {request.Name}, source declares {package.Name}.");
                        if (!frame.Explicit && package.Version != source.Version)
                            throw new InvalidDataException($"Catalog version disagrees with {package.Name} manifest.");
                        var baseDirectory = source.Path ?? directory;
                        candidate = new Candidate(
                            package,
                            new LockedPackage
                            {
                                Name = package.Name,
                                Version = package.Version,
                                Source = pinned,
                                RequestedRevision = source.Revision,
                                Hash = PackageFiles.HashTree(directory, requireSnapshot: true),
                            },
                            baseDirectory
                        );
                        acquired.Add(key, candidate);
                    }
                    if (!PackageVersions.Matches(candidate.Manifest.Version, request.Source.Version))
                    {
                        failure = PackageFiles.EscapeControl(
                            $"Dependency conflict: {request.Parent} requires {request.Name} {request.Source.Version}, source contains {candidate.Manifest.Version}."
                        );
                        continue;
                    }
                    if (candidate.Manifest.Engines.Count > 0 && !candidate.Manifest.Engines.ContainsKey(manifest.Engine))
                    {
                        failure = $"{request.Name} does not declare support for {manifest.Engine}.";
                        continue;
                    }
                    // Preserve absolute source identity throughout the solve. Only the serialized lock uses relative paths.
                    if (!request.AllowLocalSources && source.Path is not null)
                        candidate = candidate with { BundleRoot = request.BaseDirectory };
                    graph.Add(request.Name, candidate);
                    // The dependencies come first; the rest of this frame's requests follow them unchanged.
                    stack.Push(
                        new Frame([
                            .. candidate.Manifest.Dependencies.Select(p => new Request(
                                p.Key,
                                p.Value,
                                candidate.BaseDirectory,
                                request.Name,
                                request.AllowLocalSources && candidate.Locked.Source.Path is not null
                            )),
                            .. frame.Requests.Skip(frame.Position + 1),
                        ])
                    );
                    frame.Pushed = true;
                    break;
                }
                if (!frame.Pushed)
                    stack.Pop();
            }
            return false;
        }
    }

    /// <summary>Validates the lock and cache without fetching, and returns declared library aliases.</summary>
    public IReadOnlyDictionary<string, string> GetLibraries(string? engine = null, string? engineVersion = null)
    {
        var manifest = ReadManifest(_root);
        var packages = ValidateLock(manifest, acquire: false);
        Dictionary<string, string> libraries = new(StringComparer.Ordinal);
        CheckEngine(manifest, engine ?? manifest.Engine, engineVersion);
        AddModules(manifest, _root, libraries);
        foreach (var package in packages.Packages)
        {
            var directory = CachePath(package.Hash);
            var packageManifest = ReadManifest(directory);
            CheckEngine(packageManifest, engine ?? manifest.Engine, engineVersion);
            AddModules(packageManifest, directory, libraries);
        }
        return libraries;
    }

    /// <summary>Returns a deterministic dependency listing after verifying its lock and contents.</summary>
    public string Describe()
    {
        var root = ReadManifest(_root);
        var locked = ValidateLock(root, acquire: false);
        return string.Join(
                '\n',
                new[] { root.Name + " " + root.Version }.Concat(
                    locked.Packages.Select(p =>
                        $"  {p.Name} {p.Version} [{p.Hash[..12]}] -> {string.Join(", ", ReadManifest(CachePath(p.Hash)).Dependencies.Keys.Order(StringComparer.Ordinal))}"
                    )
                )
            ) + "\n";
    }

    /// <summary>Validates the lock and, when a policy file exists, its vulnerability and license rules.</summary>
    public string Check()
    {
        var manifest = ReadManifest(_root);
        ValidateLock(manifest, acquire: false);
        return PackagePolicyChecker.Exists(_root)
            ? "Vulnerability and license policy verified."
            : "No propack.policy.json; vulnerability and license checks were not applied.";
    }

    internal string DefaultEngine => ReadManifest(_root).Engine;

    private PackageLock ValidateLock(PackageManifest manifest, bool acquire)
    {
        if (!File.Exists(LockPath))
            throw new InvalidDataException("Missing propack.lock.json; run restore first.");
        var locked =
            JsonSerializer.Deserialize(PackageFiles.ReadText(LockPath), PackageJsonContext.Default.PackageLock)
            ?? throw new InvalidDataException("Empty lockfile.");
        if (locked.Schema != 1 || locked.ManifestHash != PackageFiles.HashFile(ManifestPath) || locked.Engine != manifest.Engine)
            throw new InvalidDataException("Manifest changed or unsupported lock schema; run update explicitly.");
        CheckEngine(manifest, manifest.Engine, null);
        ValidateGraph(manifest, locked, acquire);
        EnforcePolicy(manifest, locked);
        return locked;
    }

    private void EnforcePolicy(PackageManifest manifest, PackageLock locked)
    {
        List<PolicyPackage> packages = [new(manifest.Name, manifest.Version, null, _root)];
        foreach (var package in locked.Packages)
            packages.Add(new(package.Name, package.Version, package.Hash, CachePath(package.Hash)));
        PackagePolicyChecker.Enforce(_root, packages);
    }

    private void ValidateGraph(PackageManifest root, PackageLock locked, bool acquire = false)
    {
        Dictionary<string, LockedPackage> graph = new(StringComparer.Ordinal);
        foreach (var package in locked.Packages)
        {
            if (package is null)
                throw new InvalidDataException("Null package in lockfile.");
            if (!graph.TryAdd(package.Name, package))
                throw new InvalidDataException($"Duplicate locked package {package.Name}.");
        }
        Dictionary<string, string> modules = new(StringComparer.Ordinal);
        AddModules(root, _root, modules);
        Dictionary<string, LockedPackage> resolved = new(StringComparer.Ordinal);
        HashSet<(string Name, bool AllowLocalSources)> visited = [];
        HashSet<string> active = new(StringComparer.Ordinal);
        Visit(root, _root, allowLocalSources: true);
        if (resolved.Count != graph.Count)
            throw new InvalidDataException("Lockfile contains unreachable packages.");
        foreach (var package in locked.Packages)
        {
            var directory = CachePath(package.Hash);
            var manifest = ReadManifest(directory);
            ValidatePackageFiles(directory, manifest, resolved[package.Name].Source.Path ?? directory);
            if (manifest.Name != package.Name || manifest.Version != package.Version)
                throw new InvalidDataException($"Locked identity mismatch: {package.Name}.");
            CheckEngine(manifest, root.Engine, null);
            AddModules(manifest, directory, modules);
        }
        void Visit(PackageManifest manifest, string baseDirectory, bool allowLocalSources)
        {
            if (!active.Add(manifest.Name))
                throw new InvalidDataException($"Dependency cycle at {manifest.Name}.");
            foreach (var (name, source) in manifest.Dependencies)
            {
                var request = new Request(name, source, baseDirectory, manifest.Name, allowLocalSources);
                ValidateSourcePolicy(source, allowLocalSources, baseDirectory);
                if (!graph.TryGetValue(name, out var entry))
                    throw new InvalidDataException($"Dependency conflict: {manifest.Name} requires {name} {source.Version}.");
                ValidateSourcePolicy(entry.Source, allowLocalSources, HasSource(source) ? baseDirectory : null);
                if (!resolved.TryGetValue(name, out var child))
                {
                    // A bundle moves with its verified parent. Other schema 1 origins are project-relative.
                    var origin = !allowLocalSources && source.Path is not null ? baseDirectory : _root;
                    child = entry with { Source = Normalize(entry.Source, origin) };
                    // Earlier development builds also recorded local sources relative to the first declaring manifest.
                    if (allowLocalSources && baseDirectory != _root && HasSource(source) && !Satisfies(child, request))
                        child = entry with { Source = Normalize(entry.Source, baseDirectory) };
                    resolved.Add(name, child);
                }
                if (!Satisfies(child, request))
                    throw new InvalidDataException($"Dependency conflict: {manifest.Name} requires {name} {source.Version}.");
                if (active.Contains(name))
                    throw new InvalidDataException($"Dependency cycle at {name}.");
                var childAllowsLocal = allowLocalSources && child.Source.Path is not null;
                if (visited.Add((name, childAllowsLocal)))
                {
                    var directory = ValidatePackage(child, acquire);
                    Visit(ReadManifest(directory), child.Source.Path ?? directory, childAllowsLocal);
                }
            }
            active.Remove(manifest.Name);
        }
    }

    private string ValidatePackage(LockedPackage package, bool acquire)
    {
        var directory = CachePath(package.Hash);
        var source = package.Source;
        if (source.Path is not null && PackageFiles.HashTree(source.Path) != package.Hash)
            throw new InvalidDataException($"Local package {package.Name} changed; run update explicitly.");
        if (!Directory.Exists(directory) && acquire)
        {
            var fetched = PackageFiles.Acquire(source, _cache);
            if (PackageFiles.HashTree(fetched.Directory, requireSnapshot: true) != package.Hash)
                throw new InvalidDataException($"Content hash mismatch for {package.Name}.");
        }
        if (!Directory.Exists(directory))
            throw new InvalidDataException($"Missing cached package {package.Name}; run restore --locked.");
        if (PackageFiles.HashTree(directory, requireSnapshot: true) != package.Hash)
            throw new InvalidDataException($"Corrupt cached package {package.Name}.");
        return directory;
    }

    private static bool Satisfies(LockedPackage package, Request request)
    {
        if (!PackageVersions.Matches(package.Version, request.Source.Version))
            return false;
        if (!HasSource(request.Source))
            return true;
        var expected = Normalize(request.Source, request.BaseDirectory);
        var actual = package.Source;
        return expected.Path == actual.Path
            && expected.Git == actual.Git
            && expected.Archive == actual.Archive
            && (expected.Sha256 is null || string.Equals(expected.Sha256, actual.Sha256, StringComparison.OrdinalIgnoreCase))
            && expected.Revision == package.RequestedRevision;
    }

    private Dictionary<string, List<PackageSource>> ReadCatalog(PackageManifest manifest)
    {
        if (manifest.Catalog is null)
            return new(StringComparer.Ordinal);
        var path = Path.GetFullPath(Path.Combine(_root, manifest.Catalog));
        var catalog =
            JsonSerializer.Deserialize(PackageFiles.ReadText(path), PackageJsonContext.Default.DictionaryStringListPackageSource)
            ?? throw new InvalidDataException("Empty catalog.");
        return catalog.ToDictionary(
            p => p.Key,
            p =>
                (p.Value ?? throw new InvalidDataException($"Missing candidates for {p.Key}."))
                    .Select(s =>
                        Normalize(
                            s ?? throw new InvalidDataException($"Missing candidate for {p.Key}."),
                            Path.GetDirectoryName(path)!
                        )
                    )
                    .ToList(),
            StringComparer.Ordinal
        );
    }

    private static PackageSource Portable(PackageSource source, string baseDirectory)
    {
        string? Relative(string? value) =>
            value is null || !Path.IsPathRooted(value) ? value : Path.GetRelativePath(baseDirectory, value).Replace('\\', '/');
        return source with { Path = Relative(source.Path), Git = Relative(source.Git), Archive = Relative(source.Archive) };
    }

    private string CachePath(string hash)
    {
        if (!HashPattern().IsMatch(hash))
            throw new InvalidDataException("Invalid package hash in lockfile.");
        return Path.Combine(_cache, hash);
    }

    internal static PackageManifest ReadManifest(string directory)
    {
        var manifest =
            JsonSerializer.Deserialize(
                PackageFiles.ReadText(Path.Combine(directory, "propack.json")),
                PackageJsonContext.Default.PackageManifest
            ) ?? throw new InvalidDataException("Empty package manifest.");
        ValidateManifest(manifest);
        return manifest;
    }

    internal static void ValidateManifest(PackageManifest manifest)
    {
        if (manifest.Schema != 1)
            throw new InvalidDataException("Unsupported manifest schema.");
        ValidateName(manifest.Name);
        PackageVersions.Parse(manifest.Version);
        foreach (var requirement in manifest.Engines.Values)
            PackageVersions.Matches("0.0.0", requirement);
        if (manifest.Engine is not ("dotprolog" or "swi"))
            throw new InvalidDataException("Engine must be dotprolog or swi.");
        foreach (var (name, source) in manifest.Dependencies)
        {
            ValidateName(name);
            if (source is null)
                throw new InvalidDataException($"Missing dependency specification for {name}.");
            PackageFiles.ValidateSourceText(source);
            PackageVersions.Matches("0.0.0", source.Version);
            var sources = (source.Path is null ? 0 : 1) + (source.Git is null ? 0 : 1) + (source.Archive is null ? 0 : 1);
            if (
                sources > 1
                || source.Git is not null && string.IsNullOrWhiteSpace(source.Revision)
                || source.Git is null && source.Revision is not null
            )
                throw new InvalidDataException($"Invalid source for {name}; choose one source and supply a revision for Git.");
        }
    }

    private static void ValidatePackageFiles(string directory, PackageManifest manifest, string sourceRoot)
    {
        var declared = manifest.Modules.Values.Select(p => PackageFiles.Inside(directory, p)).ToHashSet(StringComparer.Ordinal);
        // The child's own manifest accounts for its sources. Keep them in the parent's snapshot and tree hash.
        var bundles = manifest
            .Dependencies.Values.Select(s => s.Path)
            .OfType<string>()
            .Where(path => !Path.IsPathRooted(path))
            .Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, sourceRoot)))
            .Where(path => path.StartsWith(sourceRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Select(path => PackageFiles.Inside(directory, Path.GetRelativePath(sourceRoot, path)))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var file in PackageFiles.Files(directory).Where(p => p.EndsWith(".pl", StringComparison.OrdinalIgnoreCase)))
        {
            var full = PackageFiles.Inside(directory, file);
            if (declared.Contains(full))
                continue;
            var owner = Path.GetDirectoryName(full);
            while (owner != directory && owner is not null && !bundles.Contains(owner))
                owner = Path.GetDirectoryName(owner);
            if (owner == directory || owner is null)
                throw new InvalidDataException(
                    PackageFiles.EscapeControl(
                        $"Package {manifest.Name} contains undeclared Prolog source {file}; declare each module explicitly."
                    )
                );
        }
    }

    private static void CheckEngine(PackageManifest manifest, string engine, string? version)
    {
        if (manifest.Engines.Count == 0)
            return;
        if (
            !manifest.Engines.TryGetValue(engine, out var requirement)
            || version is not null && !PackageVersions.Matches(version, requirement)
        )
            throw new InvalidDataException(
                $"Package {manifest.Name} does not support {engine}{(version is null ? "" : " " + version)}."
            );
    }

    private static void AddModules(PackageManifest manifest, string directory, Dictionary<string, string> modules)
    {
        foreach (var (name, relative) in manifest.Modules.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!ModuleNamePattern().IsMatch(name))
                throw new InvalidDataException(
                    PackageFiles.EscapeControl($"Invalid module name '{name}'; use a lowercase identifier.")
                );
            var file = PackageFiles.Inside(directory, relative);
            if (Path.GetRelativePath(directory, file).Replace('\\', '/').Split('/').Any(PackageFiles.IsExcludedName))
                throw new InvalidDataException(
                    PackageFiles.EscapeControl($"Module {name} uses an excluded package path: {relative}")
                );
            if (Path.GetFileName(file) != name + ".pl" || !File.Exists(file))
                throw new InvalidDataException(PackageFiles.EscapeControl($"Missing Prolog module {name}: {relative}"));
            if (!PackageModuleHeader.Matches(PackageFiles.ReadHeader(directory, relative), name))
                throw new InvalidDataException(
                    $"Module {name} must begin with :- module({name}, ...), after optional comments, within the first 64 KiB."
                );
            if (!modules.TryAdd(name, file))
                throw new InvalidDataException($"Module conflict: '{name}' is exported by more than one package/root.");
        }
    }

    private static bool HasSource(PackageSource source) =>
        source.Path is not null || source.Git is not null || source.Archive is not null;

    private static void ValidateSourcePolicy(PackageSource source, bool allowLocalSources, string? parentDirectory = null)
    {
        if (allowLocalSources || !HasSource(source))
            return;
        // Bundled subpackages stay inside the verified parent snapshot and inherit its restrictions.
        if (
            source.Path is not null
            && parentDirectory is not null
            && !Path.IsPathRooted(source.Path)
            && !source.Path.Replace('\\', '/').StartsWith('/')
        )
        {
            try
            {
                _ = PackageFiles.Inside(parentDirectory, source.Path);
                return;
            }
            catch (InvalidDataException)
            {
                throw new InvalidDataException("Imported packages cannot declare local sources outside their snapshot.");
            }
        }
        var remoteGit =
            source.Git is not null && Uri.TryCreate(source.Git, UriKind.Absolute, out var git) && git.Scheme is "https" or "ssh";
        var remoteArchive =
            source.Archive is not null
            && Uri.TryCreate(source.Archive, UriKind.Absolute, out var archive)
            && archive.Scheme == "https";
        if (source.Path is not null || (!remoteGit && !remoteArchive))
            throw new InvalidDataException("Imported Git and archive packages cannot declare local sources for dependencies.");
    }

    private static PackageSource Normalize(PackageSource source, string directory)
    {
        PackageFiles.ValidateSourceText(source);
        foreach (var location in new[] { source.Path, source.Git, source.Archive })
            if (location is not null && location.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
                throw new InvalidDataException("Network and device paths are not supported as package sources.");
        if ((source.Path is null ? 0 : 1) + (source.Git is null ? 0 : 1) + (source.Archive is null ? 0 : 1) != 1)
            throw new InvalidDataException("Specify exactly one of path, git, archive.");
        string Location(string value)
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "ssh")
                return value;
            if (value.Contains("://", StringComparison.Ordinal))
                throw new InvalidDataException("Remote sources require HTTPS or SSH (Git only).");
            return Path.GetFullPath(Path.Combine(directory, value));
        }
        return source with
        {
            Path = source.Path is null
                ? null
                : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(directory, source.Path))),
            Git = source.Git is null ? null : Location(source.Git),
            Archive = source.Archive is null ? null : Location(source.Archive),
        };
    }

    internal static void ValidateName(string name)
    {
        if (!PackageNamePattern().IsMatch(name))
            throw new InvalidDataException(PackageFiles.EscapeControl($"Invalid package name '{name}'; expected owner/name."));
    }

    [GeneratedRegex("^[a-z][a-z0-9_-]*/[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageNamePattern();

    [GeneratedRegex("^[a-z][a-zA-Z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleNamePattern();

    [GeneratedRegex("^[a-f0-9]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex HashPattern();

    private sealed record Request(
        string Name,
        PackageSource Source,
        string BaseDirectory,
        string Parent,
        bool AllowLocalSources = true
    );

    private sealed record Candidate(
        PackageManifest Manifest,
        LockedPackage Locked,
        string BaseDirectory,
        string? BundleRoot = null
    );

    // One dependency resolution step: the requests a recursive call received, how far they are consumed, and
    // where the candidate loop of the request at that position stands.
    private sealed class Frame(List<Request> requests)
    {
        public readonly List<Request> Requests = requests;
        public int Position;
        public bool Entered;
        public bool Pushed;
        public bool Explicit;
        public List<PackageSource> Candidates = [];
        public int Candidate;
    }
}
