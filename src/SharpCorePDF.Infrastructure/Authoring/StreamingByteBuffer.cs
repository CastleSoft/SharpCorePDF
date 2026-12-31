using System.Globalization;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

/// <summary>
/// A reusable growable byte buffer for the small byte sequences the streaming writer formats directly.
/// </summary>
internal sealed class StreamingByteBuffer
{
    private byte[] buffer = new byte[256];
    private int count;

    /// <summary>Gets the number of bytes written.</summary>
    public int Length => count;

    /// <summary>Gets the bytes written so far.</summary>
    public ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, count);

    /// <summary>Gets the bytes written so far as a memory the caller can await writing.</summary>
    public ReadOnlyMemory<byte> WrittenMemory => buffer.AsMemory(0, count);

    /// <summary>Clears the buffer, keeping its capacity for reuse.</summary>
    public void Reset() => count = 0;

    /// <summary>Writes one byte.</summary>
    /// <param name="value">The byte.</param>
    public void WriteByte(byte value)
    {
        Ensure(1);
        buffer[count++] = value;
    }

    /// <summary>Writes bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        Ensure(bytes.Length);
        bytes.CopyTo(buffer.AsSpan(count));
        count += bytes.Length;
    }

    /// <summary>Writes an ASCII keyword or punctuation character.</summary>
    /// <param name="text">The ASCII text.</param>
    public void WriteAscii(ReadOnlySpan<char> text)
    {
        Ensure(text.Length);

        foreach (var character in text)
        {
            buffer[count++] = (byte)character;
        }
    }

    /// <summary>Writes ASCII bytes.</summary>
    /// <param name="ascii">The ASCII bytes.</param>
    public void WriteAscii(ReadOnlySpan<byte> ascii) => Write(ascii);

    /// <summary>Writes an integer in its shortest invariant form.</summary>
    /// <param name="value">The value.</param>
    public void WriteInteger(long value)
    {
        Span<byte> scratch = stackalloc byte[24];

        if (!value.TryFormat(scratch, out var written, default, CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("The integer could not be formatted.");
        }

        Write(scratch[..written]);
    }

    /// <summary>Writes a real number as PDF formats it, without allocating a string.</summary>
    /// <param name="value">The value.</param>
    public void WriteNumber(double value)
    {
        Span<byte> scratch = stackalloc byte[32];

        if (!PdfNumberFormat.TryFormat(value, scratch, out var written))
        {
            throw new InvalidOperationException($"The number {value} could not be formatted for a PDF dictionary.");
        }

        Write(scratch[..written]);
    }

    /// <summary>Writes a cross-reference offset field.</summary>
    /// <param name="value">The offset.</param>
    public void WriteOffsetField(long value)
    {
        Span<byte> scratch = stackalloc byte[24];

        if (!value.TryFormat(scratch, out var written, "D10", CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("The offset could not be formatted.");
        }

        Write(scratch[..written]);
    }

    private void Ensure(int additional)
    {
        var required = count + additional;

        if (required <= buffer.Length)
        {
            return;
        }

        var size = buffer.Length;

        while (size < required)
        {
            size = checked(size * 2);
        }

        Array.Resize(ref buffer, size);
    }
}
