using System.Security.Cryptography;

namespace SharpCorePDF.Measure;

/// <summary>A destination that counts bytes and digests them without retaining the document.</summary>
internal sealed class CountingHashStream : Stream
{
    private const int BufferSize = 64 * 1024;
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly byte[] buffer = new byte[BufferSize];
    private int used;

    /// <summary>Gets how many bytes the engine wrote.</summary>
    public long Written { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => Written;

    public override long Position
    {
        get => Written;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        Append(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer) => Append(buffer);

    public override void WriteByte(byte value)
    {
        Span<byte> one = [value];
        Append(one);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Append(buffer.Span);
        return ValueTask.CompletedTask;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        Written += bytes.Length;

        while (!bytes.IsEmpty)
        {
            var take = Math.Min(BufferSize - used, bytes.Length);
            bytes[..take].CopyTo(buffer.AsSpan(used));
            used += take;
            bytes = bytes[take..];

            if (used == BufferSize)
            {
                hash.AppendData(buffer);
                used = 0;
            }
        }
    }

    /// <summary>Completes the digest and returns it as upper-case hexadecimal.</summary>
    public string GetHash()
    {
        if (used > 0)
        {
            hash.AppendData(buffer, 0, used);
            used = 0;
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
