using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DotProlog.Packages.Tests;

public sealed class ArchiveExtractionTests : IDisposable
{
    private const long MaxBytes = 128L * 1024 * 1024;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "propack-extract-" + Guid.NewGuid().ToString("N"));

    public ArchiveExtractionTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            PackageFiles.DeleteDirectory(_directory);
    }

    [Fact]
    public void Archive_whose_declared_sizes_sum_past_the_limit_is_refused()
    {
        var zip = Path.Combine(_directory, "declared-sum.zip");
        CreateArchiveWithForgedSizes(
            zip,
            ("first.pl", "first", (uint)(MaxBytes / 2 + 1)),
            ("second.pl", "second", (uint)(MaxBytes / 2 + 1))
        );

        AssertRefused(zip, "128 MiB");
    }

    [Fact]
    public void Archive_whose_entry_yields_fewer_bytes_than_declared_is_refused()
    {
        var zip = Path.Combine(_directory, "declared-larger.zip");
        CreateArchiveWithForgedSizes(zip, ("a.pl", "a", 1), ("b.pl", "bbbbbbbbbb", 40));

        AssertRefused(zip, "header");
    }

    [Fact]
    public void Archive_with_an_entry_exceeding_the_compression_ratio_is_refused()
    {
        var zip = Path.Combine(_directory, "ratio.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("zeros.pl", CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(new byte[4 * 1024 * 1024]);
        }

        AssertRefused(zip, "compression ratio");
    }

    [Fact]
    public void Archive_spreading_excessive_expansion_across_many_entries_is_refused()
    {
        var zip = Path.Combine(_directory, "ratio-many.zip");
        var oneMiB = new byte[1024 * 1024];
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            for (var index = 0; index < 24; index++)
            {
                var entry = archive.CreateEntry($"zeros-{index}.pl", CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(oneMiB);
            }
        }

        AssertRefused(zip, "compression ratio");
    }

    [Fact]
    public void Archive_whose_declared_sizes_sum_past_the_limit_writes_nothing_to_destination()
    {
        var zip = Path.Combine(_directory, "declared-sum-direct.zip");
        CreateArchiveWithForgedSizes(zip, ("first.pl", "first", 5), ("second.pl", "second", (uint)MaxBytes));

        var destination = Path.Combine(_directory, "extract-declared");
        Directory.CreateDirectory(destination);
        var error = Assert.Throws<InvalidDataException>(() => PackageFiles.ExtractArchive(zip, destination));

        Assert.Contains("128 MiB", error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
    }

    [Fact]
    public void Archive_with_excessive_compression_ratio_stops_before_writing_the_full_entry()
    {
        var zip = Path.Combine(_directory, "ratio-partial.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("zeros.pl", CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(new byte[4 * 1024 * 1024]);
        }

        var destination = Path.Combine(_directory, "extract-ratio");
        Directory.CreateDirectory(destination);
        var error = Assert.Throws<InvalidDataException>(() => PackageFiles.ExtractArchive(zip, destination));

        Assert.Contains("compression ratio", error.Message, StringComparison.OrdinalIgnoreCase);
        var partial = new FileInfo(Path.Combine(destination, "zeros.pl"));
        Assert.True(partial.Length <= 1024 * 1024, $"Expected extraction to stop by 1 MiB, wrote {partial.Length} bytes.");
    }

    [Fact]
    public void Streaming_entry_copy_stops_at_128_MiB_without_writing_beyond_it()
    {
        using var input = new RepeatingZeroStream(200L * 1024 * 1024);
        using var output = new CountingNullStream();
        long total = 0;

        var error = Assert.Throws<InvalidDataException>(() =>
            PackageFiles.CopyArchiveEntry(
                input,
                output,
                entryCompressedBytes: 2 * 1024 * 1024,
                archiveCompressedBytes: 2 * 1024 * 1024,
                ref total
            )
        );

        Assert.Contains("128 MiB", error.Message, StringComparison.Ordinal);
        Assert.True(output.BytesWritten <= MaxBytes, $"Expected <= 128 MiB written, saw {output.BytesWritten}.");
        Assert.True(output.BytesWritten > MaxBytes - 1024 * 1024);
    }

    [Fact]
    public void Small_highly_compressible_package_extracts_normally()
    {
        var zip = Path.Combine(_directory, "small-compressible.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var manifest = archive.CreateEntry("propack.json", CompressionLevel.Optimal);
            using (var stream = manifest.Open())
                stream.Write(Encoding.UTF8.GetBytes("{\"name\":\"demo/tiny\",\"version\":\"1.0.0\"}"));

            // 200 KiB of one character compresses well past 200:1, but stays under the 1 MiB ratio floor.
            var source = archive.CreateEntry("src/tables.pl", CompressionLevel.Optimal);
            using (var stream = source.Open())
                stream.Write(Encoding.UTF8.GetBytes("item(" + new string('x', 200 * 1024) + ").\n"));
        }

        var (directory, _) = PackageFiles.Acquire(
            new PackageSource { Archive = zip },
            Path.Combine(_directory, "cache-ordinary")
        );

        Assert.True(File.Exists(Path.Combine(directory, "src", "tables.pl")));
    }

    private void AssertRefused(string zip, string expectedFragment)
    {
        var cache = Path.Combine(_directory, "cache-" + Path.GetFileNameWithoutExtension(zip));
        var error = Assert.Throws<InvalidDataException>(() => PackageFiles.Acquire(new PackageSource { Archive = zip }, cache));
        Assert.Contains(expectedFragment, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateFileSystemEntries(cache));
    }

    // Builds a standard 32-bit ZIP archive and patches each entry's declared uncompressed size in
    // both its central directory record and its local file header.
    private static void CreateArchiveWithForgedSizes(string zipPath, params (string Name, string Body, uint ForgedSize)[] entries)
    {
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (name, body, _) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(body));
            }
        }

        var bytes = File.ReadAllBytes(zipPath);
        var eocd = -1;
        for (var offset = bytes.Length - 22; offset >= 0; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4)) == 0x06054B50u)
            {
                eocd = offset;
                break;
            }
        }

        Assert.True(eocd >= 0);
        var cursor = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(eocd + 16, 4));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(eocd + 10, 2));
        Assert.Equal(entries.Length, count);

        for (var index = 0; index < count; index++)
        {
            Assert.Equal(0x02014B50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(cursor, 4)));
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor + 28, 2));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor + 30, 2));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor + 32, 2));
            var localOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(cursor + 42, 4));
            var name = Encoding.UTF8.GetString(bytes, cursor + 46, nameLength);

            var forged = entries.Single(item => item.Name == name).ForgedSize;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(cursor + 24, 4), forged);
            Assert.Equal(0x04034B50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(localOffset, 4)));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(localOffset + 22, 4), forged);

            cursor += 46 + nameLength + extraLength + commentLength;
        }

        File.WriteAllBytes(zipPath, bytes);
    }

    private sealed class RepeatingZeroStream(long remaining) : Stream
    {
        private long _remaining = remaining;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0 || count <= 0)
                return 0;
            var toRead = (int)Math.Min(_remaining, count);
            Array.Clear(buffer, offset, toRead);
            _remaining -= toRead;
            return toRead;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CountingNullStream : Stream
    {
        public long BytesWritten { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => BytesWritten;
        public override long Position
        {
            get => BytesWritten;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => BytesWritten += count;
    }
}
