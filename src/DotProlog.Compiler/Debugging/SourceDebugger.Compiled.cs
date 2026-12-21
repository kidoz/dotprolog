using System.Text;
using DotProlog.Runtime;

namespace DotProlog.Compiler;

internal sealed partial class SourceDebugger
{
    internal bool Compiling { get; init; }

    // All three tables are relocated independently. A continuation can also
    // be a goal or return marker. Share each clause's slot table across sites.
    internal string Encode(Dictionary<int, int> instructions)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
        writer.Write(1);
        Dictionary<List<KeyValuePair<string, int>>, int> clauses = new(ReferenceEqualityComparer.Instance);
        Write(_points);
        Write(_callers);
        Write(_exits);
        return Convert.ToBase64String(buffer.ToArray());

        void Write(Dictionary<int, Point> sites)
        {
            foreach (var (address, site) in sites)
            {
                if (!instructions.TryGetValue(address, out var instruction))
                    continue;
                writer.Write(instruction);
                if (!clauses.TryGetValue(site.Variables, out var id))
                {
                    id = clauses.Count;
                    clauses.Add(site.Variables, id);
                    writer.Write(id);
                    writer.Write(site.File);
                    writer.Write(site.Name);
                    writer.Write(site.Variables.Count);
                    foreach (var (variable, slot) in site.Variables)
                    {
                        writer.Write(variable);
                        writer.Write(slot);
                    }
                }
                else
                    writer.Write(id);
                writer.Write(site.Line);
                writer.Write(site.Column);
                writer.Write(site.Entry);
                writer.Write(site.Count);
                writer.Write(site.Goal ?? "");
            }
            writer.Write(-1);
        }
    }

    internal void Register(CompiledProgram compiled, string map)
    {
        using var buffer = new MemoryStream(Convert.FromBase64String(map), false);
        using var reader = new BinaryReader(buffer, Encoding.UTF8);
        if (reader.ReadInt32() != 1)
            throw new InvalidDataException("Unsupported Prolog debug map.");
        List<(string File, string Name, List<KeyValuePair<string, int>> Slots)> clauses = [];
        Read(_points, true);
        Read(_callers, false);
        Read(_exits, false);
        if (buffer.Position != buffer.Length)
            throw new InvalidDataException("Unexpected data after Prolog debug map.");

        void Read(Dictionary<int, Point> sites, bool executable)
        {
            while (true)
            {
                var index = reader.ReadInt32();
                if (index == -1)
                    return;
                var id = reader.ReadInt32();
                if (id == clauses.Count)
                {
                    var path = reader.ReadString();
                    var predicate = reader.ReadString();
                    var variables = reader.ReadInt32();
                    List<KeyValuePair<string, int>> slots = [];
                    for (var i = 0; i < variables; i++)
                        slots.Add(new(reader.ReadString(), reader.ReadInt32()));
                    clauses.Add((path, predicate, slots));
                }
                var (file, name, values) = clauses[id];
                var line = reader.ReadInt32();
                var column = reader.ReadInt32();
                var entry = reader.ReadBoolean();
                var count = reader.ReadInt32();
                var goal = reader.ReadString();
                sites.Add(
                    compiled.Target(index),
                    new Point(file, name, line, column, entry, values, count, goal.Length == 0 ? null : goal)
                );
                if (executable)
                    _loaded(file, line);
            }
        }
    }
}
