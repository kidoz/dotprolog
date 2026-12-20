using System.Text.Json.Nodes;
using Microsoft.Build.Framework;

namespace DotProlog.Build.Tasks;

/// <summary>Publishes the resolved compiler assets for offline editor discovery.</summary>
public sealed class WriteClrReferences : Microsoft.Build.Utilities.Task
{
    /// <summary>References after ResolveReferences.</summary>
    [Required]
    public ITaskItem[] References { get; set; } = [];

    /// <summary>Evaluated project and restore inputs.</summary>
    public ITaskItem[] Inputs { get; set; } = [];

    /// <summary>Configuration-specific editor index location.</summary>
    [Required]
    public string Destination { get; set; } = "";

    /// <summary>Full project path.</summary>
    [Required]
    public string Project { get; set; } = "";

    /// <summary>Active build configuration.</summary>
    [Required]
    public string Configuration { get; set; } = "";

    /// <summary>Active target framework.</summary>
    [Required]
    public string Framework { get; set; } = "";

    /// <inheritdoc/>
    public override bool Execute()
    {
        JsonArray references = [];
        foreach (var reference in References.OrderBy(r => r.ItemSpec, StringComparer.Ordinal))
        {
            var aliases = reference.GetMetadata("Aliases");
            if (
                aliases.Length > 0
                && !aliases.Split(',', StringSplitOptions.TrimEntries).Contains("global", StringComparer.Ordinal)
            )
                continue;
            var implementation = reference.GetMetadata("FullPath");
            var path = reference.GetMetadata("ReferenceAssembly");
            if (!File.Exists(path))
                path = implementation;
            references.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["path"] = path,
                        ["implementation"] = implementation,
                        ["provider"] = reference.GetMetadata("MSBuildSourceProjectFile"),
                        ["framework"] = reference.GetMetadata("FrameworkReferenceName").Length > 0,
                        ["stamp"] = File.GetLastWriteTimeUtc(path).Ticks,
                        ["implementationStamp"] = File.GetLastWriteTimeUtc(implementation).Ticks,
                    }
            );
        }
        JsonObject inputs = [];
        foreach (var input in Inputs)
        {
            var path = input.GetMetadata("FullPath");
            if (File.Exists(path))
                inputs[path] = File.GetLastWriteTimeUtc(path).Ticks;
        }
        var content = new JsonObject
        {
            ["version"] = 1,
            ["project"] = Project,
            ["configuration"] = Configuration,
            ["framework"] = Framework,
            ["inputs"] = inputs,
            ["references"] = references,
        }.ToJsonString();
        var pathToWrite = Path.GetFullPath(Destination);
        if (File.Exists(pathToWrite) && File.ReadAllText(pathToWrite) == content)
            return true;
        Directory.CreateDirectory(Path.GetDirectoryName(pathToWrite)!);
        var temporary = pathToWrite + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, pathToWrite, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return true;
    }
}
