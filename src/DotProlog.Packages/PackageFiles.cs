using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DotProlog.Packages;

internal static class PackageFiles
{
    private const long MaxBytes = 128 * 1024 * 1024;
    private const int MaxEntries = 10000;
    private const int MaxCompressionRatio = 200;
    private const long RatioCheckThreshold = 1024 * 1024;
    private const int MaxCapturedOutput = 1024 * 1024;
    private const int MaxRedirects = 5;

    public static string HashFile(string path)
    {
        using var input = PackageInput.OpenRead(path);
        return HashStream(input, MaxBytes).Hash;
    }

    private static (string Hash, long Bytes) HashInput(string root, string relative, long limit)
    {
        using var input = PackageInput.OpenRead(root, relative);
        return HashStream(input, limit);
    }

    private static (string Hash, long Bytes) HashStream(Stream input, long limit)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        long total = 0;
        try
        {
            int count;
            while ((count = input.Read(buffer)) != 0)
            {
                total += count;
                if (total > limit)
                    throw new InvalidDataException("Package exceeds 128 MiB of input bytes.");
                hash.AppendData(buffer, 0, count);
            }
            return (Convert.ToHexStringLower(hash.GetHashAndReset()), total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static string ReadText(string path)
    {
        using var input = PackageInput.OpenRead(path);
        using var bytes = new MemoryStream();
        long total = 0;
        CopyBounded(input, bytes, ref total);
        bytes.Position = 0;
        using var reader = new StreamReader(bytes);
        return reader.ReadToEnd();
    }

    internal static string ReadHeader(string root, string relative)
    {
        using var input = PackageInput.OpenRead(root, relative);
        const int headerBytes = 64 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(headerBytes);
        try
        {
            var count = 0;
            while (count < headerBytes)
            {
                var read = input.Read(buffer, count, headerBytes - count);
                if (read == 0)
                    break;
                count += read;
            }
            using var bytes = new MemoryStream(buffer, 0, count);
            using var reader = new StreamReader(bytes);
            return reader.ReadToEnd();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static string CanonicalPath(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        for (var links = 0; ; links++)
        {
            if (links > 256)
                throw new InvalidDataException($"Too many symbolic links while resolving: {path}");
            var root = System.IO.Path.GetPathRoot(full)!;
            var current = root;
            var relative = System.IO.Path.GetRelativePath(root, full);
            if (relative == ".")
                return current;
            var resolved = true;
            var parts = relative.Split(
                [System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries
            );
            for (var index = 0; index < parts.Length; index++)
            {
                current = System.IO.Path.Combine(current, parts[index]);
                FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (entry.LinkTarget is null)
                    continue;
                full =
                    entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                    ?? throw new InvalidDataException($"Cannot resolve symbolic link: {current}");
                foreach (var remainder in parts[(index + 1)..])
                    full = System.IO.Path.Combine(full, remainder);
                resolved = false;
                break;
            }
            if (resolved)
                return System.IO.Path.GetFullPath(current);
        }
    }

    public static string Inside(string root, string relative)
    {
        var fullRoot = System.IO.Path.GetFullPath(root);
        var result = System.IO.Path.GetFullPath(System.IO.Path.Combine(fullRoot, relative));
        var prefix = System.IO.Path.EndsInDirectorySeparator(fullRoot)
            ? fullRoot
            : fullRoot + System.IO.Path.DirectorySeparatorChar;
        if (result == fullRoot || !result.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException(EscapeControl($"Path escapes package: {relative}"));
        return result;
    }

    internal static bool IsExcludedName(string name) => name is ".git" or "bin" or "obj" or ".propack" or "propack.lock.json";

    public static List<string> Files(string root, bool requireSnapshot = false)
    {
        List<string> result = [];
        long total = 0;
        Walk(root);
        result.Sort(StringComparer.Ordinal);
        return result;
        void Walk(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException(EscapeControl($"Symbolic links are not package inputs: {directory}"));
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
            {
                var name = System.IO.Path.GetFileName(entry);
                if (IsExcludedName(name))
                {
                    if (requireSnapshot)
                        throw new InvalidDataException(EscapeControl($"Corrupt cached package: excluded path {entry}."));
                    continue;
                }
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException(EscapeControl($"Symbolic links are not package inputs: {entry}"));
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    var count = result.Count;
                    Walk(entry);
                    if (requireSnapshot && result.Count == count)
                        throw new InvalidDataException(EscapeControl($"Corrupt cached package: empty directory {entry}."));
                }
                else
                {
                    total += new FileInfo(entry).Length;
                    if (total > MaxBytes || result.Count >= 10000)
                        throw new InvalidDataException("Package exceeds 128 MiB or 10000 files.");
                    result.Add(System.IO.Path.GetRelativePath(root, entry).Replace('\\', '/'));
                }
            }
        }
    }

    public static string HashTree(string root, bool requireSnapshot = false, IReadOnlySet<string>? excludedFiles = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        foreach (var file in Files(root, requireSnapshot))
        {
            if (excludedFiles?.Contains(file) == true)
                continue;
            var (digest, bytes) = HashInput(root, file, MaxBytes - total);
            total += bytes;
            hash.AppendData(Encoding.UTF8.GetBytes(file + "\0" + digest + "\n"));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static void CopyTree(string source, string destination)
    {
        long total = 0;
        foreach (var file in Files(source))
        {
            var target = Inside(destination, file);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            using var input = PackageInput.OpenRead(source, file);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            CopyBounded(input, output, ref total);
        }
    }

    public static (string Directory, PackageSource Source) Acquire(PackageSource source, string cache)
    {
        ValidateSourceText(source);
        CreatePrivateDirectory(cache);
        var staging = System.IO.Path.Combine(cache, "stage-" + Guid.NewGuid().ToString("N"));
        var snapshot = staging + "-snapshot";
        Directory.CreateDirectory(staging);
        try
        {
            if (source.Git is not null)
            {
                if (string.IsNullOrWhiteSpace(source.Revision) || source.Revision.StartsWith('-'))
                    throw new InvalidDataException("Git sources require an explicit revision.");
                source = source with { Revision = AcquireGit(source, staging) };
            }
            else if (source.Archive is not null)
            {
                var zipPath = staging + ".zip";
                try
                {
                    if (Uri.TryCreate(source.Archive, UriKind.Absolute, out var uri) && uri.Scheme == "https")
                    {
                        DownloadArchive(uri, zipPath).GetAwaiter().GetResult();
                    }
                    else
                    {
                        using var input = PackageInput.OpenRead(source.Archive);
                        using var output = File.Create(zipPath);
                        long archiveBytes = 0;
                        CopyBounded(input, output, ref archiveBytes);
                    }
                    var archiveHash = HashFile(zipPath);
                    if (
                        source.Sha256 is not null
                        && !string.Equals(source.Sha256, archiveHash, StringComparison.OrdinalIgnoreCase)
                    )
                        throw new InvalidDataException("Archive SHA-256 mismatch.");
                    source = source with { Sha256 = archiveHash };
                    ExtractArchive(zipPath, staging);
                }
                finally
                {
                    if (File.Exists(zipPath))
                        File.Delete(zipPath);
                }
            }
            else if (source.Path is null)
                throw new InvalidDataException("Package source must specify path, git, or archive.");
            Directory.CreateDirectory(snapshot);
            CopyTree(source.Path ?? staging, snapshot);
            var digest = HashTree(snapshot, requireSnapshot: true);
            var final = System.IO.Path.Combine(cache, digest);
            if (!Directory.Exists(final))
            {
                try
                {
                    Directory.Move(snapshot, final);
                }
                catch (IOException) when (Directory.Exists(final)) { }
            }
            if (HashTree(final, requireSnapshot: true) != digest)
                throw new InvalidDataException($"Corrupt cached package: {digest}");
            return (final, source);
        }
        finally
        {
            if (Directory.Exists(staging))
                DeleteDirectory(staging);
            if (Directory.Exists(snapshot))
                DeleteDirectory(snapshot);
        }
    }

    internal static void ValidateSourceText(PackageSource source)
    {
        foreach (var value in new[] { source.Git, source.Revision, source.Archive })
            if (value is not null && value.Any(char.IsControl))
                throw new InvalidDataException(
                    "Git locations, revisions and archive locations cannot contain control characters."
                );
        if (source.Sha256 is not null && (source.Sha256.Length != 64 || source.Sha256.Any(c => !Uri.IsHexDigit(c))))
            throw new InvalidDataException("Archive SHA-256 must contain exactly 64 hexadecimal digits.");
        if (
            source.Archive is not null
            && Uri.TryCreate(source.Archive, UriKind.Absolute, out var uri)
            && uri.Scheme == "https"
            && source.Sha256 is null
        )
            throw new InvalidDataException("HTTPS archives require an explicit SHA-256 digest before downloading.");
    }

    private static string AcquireGit(PackageSource source, string staging)
    {
        var settings = staging + "-git";
        var hooks = System.IO.Path.Combine(settings, "hooks");
        var config = System.IO.Path.Combine(settings, "config");
        Directory.CreateDirectory(hooks);
        File.WriteAllText(config, "");
        try
        {
            var local = System.IO.Path.IsPathRooted(source.Git!);
            GitOutput([
                "clone",
                "--quiet",
                "--no-checkout",
                "--no-hardlinks",
                "--no-local",
                "--no-recurse-submodules",
                "--template=" + hooks,
                "--",
                source.Git!,
                staging,
            ]);
            // Clone only creates a local branch for the default branch. Prefer ordinary Git revision lookup
            // (including tags) before trying the exact remote-tracking branch for a short name.
            var revision = source.Revision!;
            var commit = GitOutput(
                    ["-C", staging, "rev-parse", "--verify", "--quiet", "--end-of-options", revision + "^{commit}"],
                    allowMissing: true
                )
                .Trim();
            if (commit.Length == 0)
                commit = GitOutput([
                        "-C",
                        staging,
                        "rev-parse",
                        "--verify",
                        "--end-of-options",
                        "refs/remotes/origin/" + revision + "^{commit}",
                    ])
                    .Trim();
            if (commit.Length is not (40 or 64) || commit.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new InvalidDataException("Git did not resolve the revision to a hexadecimal commit id.");
            GitOutput(["-C", staging, "checkout", "--quiet", "--detach", "--no-recurse-submodules", commit]);
            if (File.Exists(System.IO.Path.Combine(staging, ".gitmodules")))
                throw new InvalidDataException("Git submodules are not supported.");
            return commit;

            string GitOutput(string[] arguments, bool allowMissing = false)
            {
                var start = ProcessStart(
                    "git",
                    [
                        "-c",
                        "core.hooksPath=" + hooks,
                        "-c",
                        "core.attributesFile=" + config,
                        "-c",
                        "core.autocrlf=false",
                        "-c",
                        "core.symlinks=false",
                        "-c",
                        "submodule.recurse=false",
                        "-c",
                        "protocol.allow=never",
                        "-c",
                        "protocol.https.allow=always",
                        "-c",
                        "protocol.ssh.allow=always",
                        "-c",
                        "protocol.file.allow=" + (local ? "always" : "never"),
                        .. arguments,
                    ]
                );
                foreach (
                    var key in start
                        .Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                        .ToArray()
                )
                    start.Environment.Remove(key);
                start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
                start.Environment["GIT_CONFIG_GLOBAL"] = config;
                start.Environment["GIT_ATTR_NOSYSTEM"] = "1";
                start.Environment["GIT_TERMINAL_PROMPT"] = "0";
                return ProcessOutput(start, allowMissing);
            }
        }
        finally
        {
            DeleteDirectory(settings);
        }
    }

    internal static void DeleteDirectory(string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(entry);
                else
                    DeleteDirectory(entry);
            }
            else
            {
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
                File.Delete(entry);
            }
        }
        Directory.Delete(directory);
    }

    internal static async Task DownloadArchive(Uri uri, string path, HttpClientHandler? handler = null)
    {
        // A handler the caller supplied is the caller's to configure and dispose; only one created here is disposed.
        if (handler is not null)
        {
            // One that follows redirects by itself would skip the check every hop gets below.
            if (handler.AllowAutoRedirect)
            {
                throw new ArgumentException(
                    "A supplied HTTP handler must leave automatic redirects off: package downloads never leave HTTPS.",
                    nameof(handler)
                );
            }

            await Download(handler, uri, path).ConfigureAwait(false);
            return;
        }
        // Redirects are followed by hand below, so automatic redirect handling stays off, and the
        // certificate revocation check stays on.
        using var owned = new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true };
        await Download(owned, uri, path).ConfigureAwait(false);
    }

    private static async Task Download(HttpClientHandler transport, Uri uri, string path)
    {
        // No credentials are ever attached, so a redirect has nothing to forward to another host.
        using var client = new HttpClient(transport, disposeHandler: false) { Timeout = TimeSpan.FromMinutes(2) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        if (uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Package archives are downloaded over HTTPS only.");
        // Redirects are followed by hand, so that every hop stays on HTTPS. One timeout covers the whole chain.
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            using var response = await client
                .GetAsync(current, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (
                response.StatusCode
                is HttpStatusCode.MovedPermanently
                    or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect
                    or HttpStatusCode.PermanentRedirect
            )
            {
                if (redirects == MaxRedirects)
                    throw new InvalidDataException($"Archive download exceeded {MaxRedirects} redirects.");
                // The header is also missing here when its value is not a usable URL.
                var location =
                    response.Headers.Location
                    ?? throw new InvalidDataException("Archive redirect has no usable Location header.");
                // A relative Location names a path on the host that answered.
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (current.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidDataException(
                        $"Archive redirect to {current.Scheme} is refused; package downloads never leave HTTPS."
                    );
                continue;
            }
            response.EnsureSuccessStatusCode();
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var output = File.Create(path);
            var buffer = new byte[81920];
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
            {
                total += count;
                if (total > MaxBytes)
                    throw new InvalidDataException("Archive exceeds 128 MiB.");
                await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
            }
            return;
        }
    }

    internal static void ExtractArchive(string zipPath, string destination)
    {
        var archiveBytes = Math.Max(new FileInfo(zipPath).Length, 1L);
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("Archive has too many entries.");

        // Validate every entry path, file kind, and declared size before writing anything to disk.
        long declaredTotal = 0;
        foreach (var entry in zip.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            _ = Inside(destination, normalized);
            var kind = (entry.ExternalAttributes >> 16) & 0xF000;
            if (kind is not (0 or 0x8000 or 0x4000))
                throw new InvalidDataException("Archive contains a non-regular entry.");
            if (entry.Length < 0 || entry.CompressedLength < 0)
                throw new InvalidDataException("Archive entry has a negative size.");
            if (entry.Length > MaxBytes - declaredTotal)
                throw new InvalidDataException("Archive exceeds 128 MiB.");
            declaredTotal += entry.Length;
        }

        // Stream each entry through a bounded copy so actual extracted bytes and compression ratios
        // are enforced instead of trusting ZIP headers alone.
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            var target = Inside(destination, normalized);
            if (normalized.EndsWith('/'))
            {
                if (entry.Length != 0)
                    throw new InvalidDataException("Archive directory entry carries file data.");
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var effectiveCompressed = Math.Clamp(entry.CompressedLength, 1L, archiveBytes);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var written = CopyArchiveEntry(input, output, effectiveCompressed, archiveBytes, ref total);
            if (written != entry.Length)
                throw new InvalidDataException("Archive entry size does not match its header.");
        }
    }

    internal static long CopyArchiveEntry(
        Stream input,
        Stream output,
        long entryCompressedBytes,
        long archiveCompressedBytes,
        ref long total
    )
    {
        var entryLimit = Math.Max(entryCompressedBytes, 1L);
        var archiveLimit = Math.Max(archiveCompressedBytes, 1L);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        long entryBytes = 0;
        try
        {
            int count;
            while ((count = input.Read(buffer)) != 0)
            {
                if (count > MaxBytes - total)
                    throw new InvalidDataException("Archive exceeds 128 MiB.");
                total += count;
                entryBytes += count;

                if (
                    (entryBytes > RatioCheckThreshold && ExceedsCompressionRatio(entryBytes, entryLimit))
                    || (total > RatioCheckThreshold && ExceedsCompressionRatio(total, archiveLimit))
                )
                    throw new InvalidDataException($"Archive exceeds the maximum compression ratio ({MaxCompressionRatio}:1).");

                output.Write(buffer, 0, count);
            }

            return entryBytes;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool ExceedsCompressionRatio(long uncompressedBytes, long compressedBytes) =>
        uncompressedBytes > MaxCompressionRatio && (uncompressedBytes - 1) / MaxCompressionRatio >= compressedBytes;

    internal static void CopyBounded(Stream input, Stream output, ref long total)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int count;
            while ((count = input.Read(buffer)) != 0)
            {
                total += count;
                if (total > MaxBytes)
                    throw new InvalidDataException("Package exceeds 128 MiB of input bytes.");
                output.Write(buffer, 0, count);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static string ProcessOutput(string executable, IEnumerable<string> arguments) =>
        ProcessOutput(ProcessStart(executable, arguments));

    private static ProcessStartInfo ProcessStart(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(ResolveExecutable(executable))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }

    private static string ProcessOutput(ProcessStartInfo start, bool allowMissing = false)
    {
        using var process = Process.Start(start) ?? throw new IOException($"Could not start {start.FileName}.");
        var stdout = ReadBoundedAsync(process.StandardOutput.BaseStream);
        var stderr = ReadBoundedAsync(process.StandardError.BaseStream);
        if (!process.WaitForExit(120000))
        {
            process.Kill(true);
            process.WaitForExit();
            throw new IOException($"{start.FileName} timed out.");
        }
        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        if (allowMissing && process.ExitCode == 1)
            return "";
        if (process.ExitCode != 0)
            throw new IOException(EscapeControl($"{start.FileName} failed: {error.Trim()}"));
        return output;
    }

    internal static string ResolveExecutable(string name) =>
        ResolveExecutable(
            name,
            Environment.GetEnvironmentVariable("PATH"),
            OperatingSystem.IsWindows() ? PathExtensions(Environment.GetEnvironmentVariable("PATHEXT")) : [""]
        )
        ?? throw new IOException($"{name} was not found on PATH. Install it, or put its directory on PATH as an absolute path.");

    // A bare program name is looked up here instead of by the platform, whose search also visits the current
    // directory: a project folder must not be able to supply git, swipl or dotnet-prolog. Only fully qualified
    // PATH entries are searched, and a name that none of them has is not found. Handed to the platform
    // unchanged, its own search would then run a program of that name from the current directory or from a
    // relative entry. A name with a directory separator is a path and is used as it is.
    internal static string? ResolveExecutable(string name, string? searchPath, IReadOnlyList<string> extensions)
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

    // Package-controlled text ends up in diagnostics. Control characters and the Unicode line separators are
    // shown as escapes, so a terminal never executes them. The result has none left, so applying this twice changes nothing.
    internal static string EscapeControl(string text)
    {
        var index = 0;
        while (index < text.Length && !IsControl(text[index]))
            index++;
        if (index == text.Length)
            return text;
        var builder = new StringBuilder(text.Length + 16);
        builder.Append(text, 0, index);
        for (; index < text.Length; index++)
        {
            var character = text[index];
            if (!IsControl(character))
                builder.Append(character);
            else
                builder.Append(
                    character switch
                    {
                        '\n' => "\\n",
                        '\r' => "\\r",
                        '\t' => "\\t",
                        _ => "\\u" + ((int)character).ToString("X4", CultureInfo.InvariantCulture),
                    }
                );
        }
        return builder.ToString();
    }

    private static bool IsControl(char character) => char.IsControl(character) || character is '\u2028' or '\u2029';

    // Keeps the first `limit` bytes for diagnostics and drains whatever follows, so a talkative child neither
    // grows the parent's memory nor blocks on a full pipe.
    internal static async Task<string> ReadBoundedAsync(Stream stream, int limit = MaxCapturedOutput)
    {
        using var captured = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer).ConfigureAwait(false)) != 0)
            {
                await captured.WriteAsync(buffer.AsMemory(0, (int)Math.Clamp(limit - total, 0, count))).ConfigureAwait(false);
                total += count;
            }
            return Encoding.UTF8.GetString(captured.GetBuffer(), 0, (int)captured.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // The cache is trusted because only its owner can write to it, so a directory created here is created with
    // owner-only permissions in the same step as the directory itself. An existing directory is left alone.
    internal static void CreatePrivateDirectory(string path)
    {
        if (Directory.Exists(path))
            return;
        var parent = Path.GetDirectoryName(path);
        if (parent is not null)
            Directory.CreateDirectory(parent);
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(path);
        else
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static void WriteAtomic(string path, string contents)
    {
        if (File.Exists(path) && PackageFiles.ReadText(path) == contents)
            return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, contents);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
