using System.Text;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

// Compact retained state and direct serialization helpers shared by the streaming writer's navigation
// features (links, outlines and XMP). The state is stored in small struct chunks instead of one object
// graph per entry, and completion writes the PDF syntax straight into a reusable buffer so no
// intermediate dictionaries, arrays or references are allocated per link or bookmark.
public sealed partial class PdfStreamingDocumentWriter
{
    private enum LinkTargetKind : byte
    {
        Uri,
        Fit,
        FitR,
        Xyz,
    }

    private enum OutlineTargetKind : byte
    {
        None,
        Uri,
        PageFit,
        PageXyz,
        File,
        Named,
    }

    /// <summary>The resolved destination of one recorded link.</summary>
    private readonly struct LinkTargetRecord
    {
        private LinkTargetRecord(
            LinkTargetKind kind,
            string? uri,
            int pageNumber,
            double areaLeft,
            double areaBottom,
            double areaRight,
            double areaTop)
        {
            Kind = kind;
            Uri = uri;
            PageNumber = pageNumber;
            AreaLeft = areaLeft;
            AreaBottom = areaBottom;
            AreaRight = areaRight;
            AreaTop = areaTop;
        }

        public LinkTargetKind Kind { get; }

        public string? Uri { get; }

        public int PageNumber { get; }

        public double AreaLeft { get; }

        public double AreaBottom { get; }

        public double AreaRight { get; }

        public double AreaTop { get; }

        public bool HasArea => Kind is LinkTargetKind.FitR or LinkTargetKind.Xyz;

        public bool IsPage => Kind is not LinkTargetKind.Uri;

        public static LinkTargetRecord FromUri(string uri) => new(LinkTargetKind.Uri, uri, 0, 0, 0, 0, 0);

        public static LinkTargetRecord From(PdfDestination destination)
        {
            if (destination.Uri is { } uri)
            {
                return new LinkTargetRecord(LinkTargetKind.Uri, uri, 0, 0, 0, 0, 0);
            }

            var page = destination.PageNumber
                ?? throw new InvalidOperationException("A link annotation has no destination after validation.");

            if (destination.Area is { } area)
            {
                if (area.Width > 0 && area.Height > 0)
                {
                    return new LinkTargetRecord(LinkTargetKind.FitR, null, page, area.Left, area.Bottom, area.Right, area.Top);
                }

                return new LinkTargetRecord(LinkTargetKind.Xyz, null, page, area.Left, area.Bottom, area.Right, area.Top);
            }

            return new LinkTargetRecord(LinkTargetKind.Fit, null, page, 0, 0, 0, 0);
        }

        public PdfDestination ToDestination()
        {
            if (Kind == LinkTargetKind.Uri)
            {
                return new PdfDestination { Uri = Uri };
            }

            return new PdfDestination
            {
                PageNumber = PageNumber,
                Area = HasArea ? new PdfRectangle(AreaLeft, AreaBottom, AreaRight, AreaTop) : null,
            };
        }
    }

    /// <summary>One link of a completed page, with its rectangle in page space.</summary>
    private readonly struct LinkRecord
    {
        public LinkRecord(double left, double bottom, double right, double top, LinkTargetRecord target)
        {
            Left = left;
            Bottom = bottom;
            Right = right;
            Top = top;
            Target = target;
        }

        public double Left { get; }

        public double Bottom { get; }

        public double Right { get; }

        public double Top { get; }

        public LinkTargetRecord Target { get; }
    }

    /// <summary>The page range and annotation array number of the recorded links of one page.</summary>
    private readonly struct PageLinkRange
    {
        public PageLinkRange(int pageIndex, int arrayObjectNumber, int start, int count)
        {
            PageIndex = pageIndex;
            ArrayObjectNumber = arrayObjectNumber;
            Start = start;
            Count = count;
        }

        public int PageIndex { get; }

        public int ArrayObjectNumber { get; }

        public int Start { get; }

        public int Count { get; }
    }

    /// <summary>The destination of one collected bookmark, kept without the destination object graph.</summary>
    private readonly struct OutlineTargetRecord
    {
        private OutlineTargetRecord(OutlineTargetKind kind, string? text, int pageNumber, double left, double top)
        {
            Kind = kind;
            Text = text;
            PageNumber = pageNumber;
            Left = left;
            Top = top;
        }

        public OutlineTargetKind Kind { get; }

        public string? Text { get; }

        public int PageNumber { get; }

        public double Left { get; }

        public double Top { get; }

        public static OutlineTargetRecord From(PdfDestination? destination)
        {
            if (destination is null)
            {
                return default;
            }

            if (destination.Uri is { } uri)
            {
                return new OutlineTargetRecord(OutlineTargetKind.Uri, uri, 0, 0, 0);
            }

            if (destination.FileName is { } file)
            {
                return new OutlineTargetRecord(OutlineTargetKind.File, file, 0, 0, 0);
            }

            if (destination.PageNumber is { } page)
            {
                return destination.Area is { } area
                    ? new OutlineTargetRecord(OutlineTargetKind.PageXyz, null, page, area.Left, area.Top)
                    : new OutlineTargetRecord(OutlineTargetKind.PageFit, null, page, 0, 0);
            }

            if (destination.NamedDestination is { } name)
            {
                return new OutlineTargetRecord(OutlineTargetKind.Named, name, 0, 0, 0);
            }

            return default;
        }
    }

    /// <summary>One bookmark collected while streaming.</summary>
    private readonly struct BookmarkRecord
    {
        public BookmarkRecord(string title, OutlineTargetRecord target, int level, bool isOpen)
        {
            Title = title;
            Target = target;
            Level = level;
            IsOpen = isOpen;
        }

        public string Title { get; }

        public OutlineTargetRecord Target { get; }

        public int Level { get; }

        public bool IsOpen { get; }
    }

    /// <summary>An append-only struct list that grows by small fixed chunks instead of copying arrays.</summary>
    /// <typeparam name="T">The struct stored in the list.</typeparam>
    private sealed class ChunkedList<T>
        where T : struct
    {
        private const int Shift = 4;
        private const int Size = 1 << Shift;
        private const int Mask = Size - 1;

        private readonly List<T[]> chunks = [];

        public int Count { get; private set; }

        public T this[int index] => chunks[index >> Shift][index & Mask];

        public void Add(T item)
        {
            var index = Count;

            if ((index & Mask) == 0)
            {
                chunks.Add(new T[Size]);
            }

            chunks[index >> Shift][index & Mask] = item;
            Count++;
        }

        public void AddAll(ChunkedList<T> source)
        {
            for (var index = 0; index < source.Count; index++)
            {
                Add(source[index]);
            }
        }
    }

    /// <summary>Writes a PDF real number the same way the object serializer does.</summary>
    private static void WritePdfReal(StreamingByteBuffer buffer, double value)
    {
        Span<byte> scratch = stackalloc byte[32];

        if (!PdfNumberFormat.TryFormat(value, scratch, out var written))
        {
            buffer.Write(Encoding.ASCII.GetBytes(PdfNumberFormat.Format(value)));
            return;
        }

        buffer.Write(scratch[..written]);
    }

    /// <summary>Writes a PDF text string the same way <see cref="PdfString.FromText"/> and the serializer do.</summary>
    private static void WritePdfString(StreamingByteBuffer buffer, string text)
    {
        var latin1 = true;

        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] > 0xFF)
            {
                latin1 = false;
                break;
            }
        }

        if (!latin1)
        {
            buffer.WriteByte((byte)'<');
            WriteHexBytes(buffer, [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(text)]);
            buffer.WriteByte((byte)'>');
            return;
        }

        buffer.WriteByte((byte)'(');

        foreach (var character in text)
        {
            var value = (byte)character;

            switch (value)
            {
                case (byte)'(':
                    buffer.WriteAscii("\\("u8);
                    break;
                case (byte)')':
                    buffer.WriteAscii("\\)"u8);
                    break;
                case (byte)'\\':
                    buffer.WriteAscii("\\\\"u8);
                    break;
                case (byte)'\n':
                    buffer.WriteAscii("\\n"u8);
                    break;
                case (byte)'\r':
                    buffer.WriteAscii("\\r"u8);
                    break;
                case (byte)'\t':
                    buffer.WriteAscii("\\t"u8);
                    break;
                case 8:
                    buffer.WriteAscii("\\b"u8);
                    break;
                case 12:
                    buffer.WriteAscii("\\f"u8);
                    break;
                default:
                    if (value < 32 || value > 126)
                    {
                        buffer.WriteByte((byte)'\\');
                        buffer.WriteByte((byte)('0' + ((value >> 6) & 0x07)));
                        buffer.WriteByte((byte)('0' + ((value >> 3) & 0x07)));
                        buffer.WriteByte((byte)('0' + (value & 0x07)));
                        break;
                    }

                    buffer.WriteByte(value);
                    break;
            }
        }

        buffer.WriteByte((byte)')');
    }

    private static void WriteHexBytes(StreamingByteBuffer buffer, ReadOnlySpan<byte> bytes)
    {
        const string Digits = "0123456789ABCDEF";

        foreach (var value in bytes)
        {
            buffer.WriteByte((byte)Digits[value >> 4]);
            buffer.WriteByte((byte)Digits[value & 0x0F]);
        }
    }
}
