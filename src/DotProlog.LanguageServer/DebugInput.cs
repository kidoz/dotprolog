using System.Collections.Concurrent;

namespace DotProlog.LanguageServer;

// The adapter owns stdin. Only explicit Debug Console submissions reach read/1.
internal sealed class DebugInput(Action waiting, CancellationToken cancellation) : TextReader
{
    private readonly BlockingCollection<string> _lines = new();
    private string _line = "";
    private int _index;

    internal void Submit(string line) => _lines.Add(line + "\n", cancellation);

    public override int Peek()
    {
        if (_index == _line.Length)
        {
            waiting();
            _line = _lines.Take(cancellation);
            _index = 0;
        }
        return _line[_index];
    }

    public override int Read()
    {
        var value = Peek();
        _index++;
        return value;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _lines.Dispose();
        base.Dispose(disposing);
    }
}
