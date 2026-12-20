using System.Reflection.PortableExecutable;
using System.Text.Json;
using DotProlog.CodeGen.CSharp;

namespace DotProlog.LanguageServer;

// One immutable index per evaluated build snapshot. The editor never runs ResolveReferences.
internal sealed class ClrCatalog
{
    internal sealed record Asset(
        string Path,
        long Stamp,
        string Implementation,
        long ImplementationStamp,
        string Provider,
        bool Framework,
        ClrMetadata.Index Index
    );

    internal sealed record Entry(Asset Asset, ClrMetadata.Method Method, string? Reason);

    private readonly Dictionary<string, long> _inputs = new(DocumentSnapshot.KeyComparer);
    private readonly List<Asset> _assets = [];
    private readonly Dictionary<string, int> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Entry>> _byType = new(StringComparer.Ordinal);
    internal IEnumerable<Entry> Methods => _byType.Values.SelectMany(items => items);

    internal static bool Unavailable(Exception error) =>
        error
            is IOException
                or BadImageFormatException
                or UnauthorizedAccessException
                or InvalidOperationException
                or ArgumentException
                or JsonException
                or KeyNotFoundException
                or FormatException
                or OverflowException
                or NotSupportedException
                or InvalidDataException;

    internal static FileStream Open(string path, long maximum = 128 * 1024 * 1024)
    {
        if (
            !Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal)
            || new FileInfo(path) is not { Exists: true, Length: > 0 } file
            || file.Length > maximum
        )
            throw new InvalidDataException("Unavailable local CLR artifact.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    internal static ClrCatalog? Read(ProjectConfiguration project, CancellationToken token)
    {
        if (project.Mode != Runtime.PrologLanguageMode.Modern || project.Manifest.Length == 0)
            return null;
        try
        {
            var catalog = new ClrCatalog();
            catalog._inputs[project.Manifest] = File.GetLastWriteTimeUtc(project.Manifest).Ticks;
            using var stream = Open(project.Manifest, 4 * 1024 * 1024);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (
                root.GetProperty("version").GetInt32() != 1
                || root.GetProperty("project").GetString() != project.ProjectPath
                || root.GetProperty("configuration").GetString() != project.Configuration
                || root.GetProperty("framework").GetString() != project.Framework
            )
                return null;
            foreach (var input in root.GetProperty("inputs").EnumerateObject())
                catalog._inputs[input.Name] = input.Value.GetInt64();
            if (!catalog.Current())
                return null;

            var refs = root.GetProperty("references");
            if (refs.GetArrayLength() > 4096)
                return null;
            HashSet<string> seen = new(DocumentSnapshot.KeyComparer);
            foreach (var item in refs.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                var path = item.GetProperty("path").GetString() ?? "";
                if (!seen.Add(path))
                    continue;
                var stamp = item.GetProperty("stamp").GetInt64();
                if (File.GetLastWriteTimeUtc(path).Ticks != stamp)
                    return null;
                using var file = Open(path);
                using var pe = new PEReader(file);
                var index = ClrMetadata.Read(pe, token);
                catalog._assets.Add(
                    new Asset(
                        path,
                        stamp,
                        item.GetProperty("implementation").GetString() ?? "",
                        item.GetProperty("implementationStamp").GetInt64(),
                        item.GetProperty("provider").GetString() ?? "",
                        item.GetProperty("framework").GetBoolean(),
                        index
                    )
                );
                foreach (var type in index.Types)
                    catalog._owners[type] = catalog._owners.GetValueOrDefault(type) + 1;
            }
            foreach (var asset in catalog._assets)
            foreach (var method in asset.Index.Methods)
            {
                if (!catalog._byType.TryGetValue(method.Type, out var methods))
                    catalog._byType[method.Type] = methods = [];
                var reason = catalog._owners[method.Type] > 1 ? "Ambiguous declaring type" : method.Reason;
                methods.Add(new Entry(asset, method, reason));
            }
            return catalog;
        }
        catch (Exception error) when (Unavailable(error))
        {
            return null;
        }
    }

    internal bool Current() =>
        _inputs.All(input => File.GetLastWriteTimeUtc(input.Key).Ticks == input.Value)
        && _assets.All(asset => File.GetLastWriteTimeUtc(asset.Path).Ticks == asset.Stamp);

    internal Entry? Find(ContractImport import)
    {
        if (!_byType.TryGetValue(import.TypeName, out var methods))
            return null;
        var signature = import.Signature.Select(ClrSelection.MetadataName).ToArray();
        var matches = methods
            .Where(entry =>
                entry.Reason is null
                && entry.Method.Name == import.MethodName
                && (import.AssemblyName is null || entry.Asset.Index.Assembly == import.AssemblyName)
                && entry.Method.Signature.SequenceEqual(signature, StringComparer.Ordinal)
            )
            .Take(2)
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
