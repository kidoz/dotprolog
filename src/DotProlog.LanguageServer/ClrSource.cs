using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace DotProlog.LanguageServer;

internal static class ClrSource
{
    private static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");

    internal static JsonObject? Location(ClrCatalog.Entry entry, string project)
    {
        try
        {
            var asset = entry.Asset;
            if (File.GetLastWriteTimeUtc(asset.Implementation).Ticks != asset.ImplementationStamp)
                return null;
            using var binary = ClrCatalog.Open(asset.Implementation);
            using var pe = new PEReader(binary);
            var index = ClrMetadata.Read(pe, CancellationToken.None);
            if (index.Identity != asset.Index.Identity)
                return null;
            // Reference assemblies do not preserve implementation method row numbers.
            var matches = index
                .Methods.Where(candidate =>
                    candidate.Type == entry.Method.Type
                    && candidate.Name == entry.Method.Name
                    && candidate.Signature.SequenceEqual(entry.Method.Signature, StringComparer.Ordinal)
                    && candidate.Reason is null
                )
                .Take(2)
                .ToArray();
            if (matches.Length != 1)
                return null;
            var sibling = Path.ChangeExtension(asset.Implementation, ".pdb");
            pe.TryOpenAssociatedPortablePdb(
                asset.Implementation,
                path => DocumentSnapshot.KeyComparer.Equals(path, sibling) && File.Exists(path) ? ClrCatalog.Open(path) : null,
                out var provider,
                out _
            );
            using (provider)
            {
                if (provider is null)
                    return null;
                var pdb = provider.GetMetadataReader();
                var debug = pdb.GetMethodDebugInformation(matches[0].Handle);
                foreach (var point in debug.GetSequencePoints())
                {
                    if (point.IsHidden)
                        continue;
                    var handle = point.Document.IsNil ? debug.Document : point.Document;
                    if (handle.IsNil)
                        continue;
                    var document = pdb.GetDocument(handle);
                    var path = pdb.GetString(document.Name);
                    var root = Path.GetDirectoryName(asset.Provider.Length > 0 ? asset.Provider : project)!;
                    if (!LocalSource(root, path) || pdb.GetGuid(document.HashAlgorithm) != Sha256)
                        return null;
                    using var file = ClrCatalog.Open(path, 16 * 1024 * 1024);
                    if (!SHA256.HashData(file).AsSpan().SequenceEqual(pdb.GetBlobBytes(document.Hash)))
                        return null;
                    file.Position = 0;
                    using var reader = new StreamReader(file);
                    var positions = new SourcePositions(reader.ReadToEnd());
                    if (
                        positions.Offset(point.StartLine - 1, point.StartColumn - 1) is not { } start
                        || positions.Offset(point.EndLine - 1, point.EndColumn - 1) is not { } end
                        || end < start
                    )
                        return null;
                    return new JsonObject
                    {
                        ["uri"] = new Uri(path).AbsoluteUri,
                        ["range"] = new JsonObject { ["start"] = positions.Position(start), ["end"] = positions.Position(end) },
                    };
                }
            }
        }
        catch (Exception error) when (ClrCatalog.Unavailable(error))
        {
            return null;
        }
        return null;
    }

    private static bool LocalSource(string root, string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetExtension(path).ToLowerInvariant() is not (".cs" or ".fs" or ".vb"))
            return false;
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative))
            return false;
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part == "..")
                return false;
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                return false;
        }
        return true;
    }
}
