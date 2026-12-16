using System.Text;

namespace DotProlog.Runtime.Tests;

/// <summary>Resource-level close behavior that cannot be induced through an ordinary disk file.</summary>
public sealed class PrologStreamTests
{
    [Fact]
    public void RepeatedCloseReleasesStreamEntriesWithoutReusingHandles()
    {
        var table = new StreamTable();
        var path = Path.GetTempFileName();
        try
        {
            var first = table.Open(path, "read", "a", "text", false);
            for (var i = 0; i < 128; i++)
            {
                var stream = table.Open(path, "read", "b", "binary", false);
                table.Close(stream);
                Assert.Null(table.ById(stream.Id));
                Assert.Null(table.ByAlias("b"));
            }
            var last = table.Open(path, "read", "b", "text", false);
            table.Close(first);
            Assert.Null(table.ById(first.Id));
            Assert.Same(last, table.ById(last.Id));
            Assert.True(last.Id > first.Id + 128);
            Assert.Equal(4, table.Count);
            table.CloseAll();
            Assert.Equal(3, table.Count);
        }
        finally
        {
            table.CloseAll();
            File.Delete(path);
        }
    }

    [Fact]
    public void NormalCloseRetainsTheStreamWhenFlushingFails()
    {
        var stream = StreamWith(new FailingWriter());

        Assert.Throws<IOException>(() => stream.Close(force: false));
        Assert.True(stream.IsOpen);
    }

    [Fact]
    public void ForceCloseReclaimsTheStreamWhenFlushingFails()
    {
        var stream = StreamWith(new FailingWriter());

        Assert.True(stream.Close(force: true));
        Assert.False(stream.IsOpen);
    }

    private static PrologStream StreamWith(TextWriter writer) =>
        new(3, "failing", "write", "text", null, null, writer, null, reposition: false, permanent: false);

    private sealed class FailingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Flush() => throw new IOException("flush failed");
    }
}
