using System.Text;

namespace DotProlog.LanguageServer;

internal sealed class DebugOutput(Action<string> emit) : TextWriter
{
    private readonly StringBuilder _buffer = new();
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        _buffer.Append(value);
        if (value == '\n' || (_buffer.Length >= 4096 && !char.IsHighSurrogate(value)))
            Flush();
    }

    public override void Flush()
    {
        if (_buffer.Length == 0)
            return;
        emit(_buffer.ToString());
        _buffer.Clear();
    }
}
