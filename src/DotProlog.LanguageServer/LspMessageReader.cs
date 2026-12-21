using DotProlog.Compiler;

namespace DotProlog.LanguageServer;

internal sealed class LspMessageReader(Stream input) : ProtocolReader<LspMessage>(input, Parse)
{
    internal static LspMessage Parse(System.Buffers.ReadOnlySequence<byte> bytes)
    {
        var reader = new System.Text.Json.Utf8JsonReader(bytes);
        var body = System.Text.Json.Nodes.JsonNode.Parse(ref reader);
        if (reader.Read())
            throw new System.Text.Json.JsonException("Unexpected trailing JSON.");
        return new LspMessage(body);
    }
}
