using System.Globalization;
using System.Text;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Infrastructure;

// Direct serialization of the compact streaming outline: the nested tree shape is derived in one pass
// into a small index table and each entry is written straight to the output, matching the bytes
// PdfOutlineWriter produces for the in-memory builder.
public sealed partial class PdfStreamingDocumentWriter
{
    private readonly StreamingByteBuffer outlineBuffer = new();

    private struct OutlineInfo
    {
        public int Parent;
        public int FirstChild;
        public int LastChild;
        public int PrevSibling;
        public int NextSibling;
        public int SubtreeEnd;
    }

    /// <summary>Writes the recorded outline objects at completion.</summary>
    /// <param name="cancellationToken">A token to cancel the writes.</param>
    /// <returns>The object number of the outline root, or <see langword="null"/> when there is no outline.</returns>
    private async Task<int?> WriteOutlineObjectsAsync(CancellationToken cancellationToken)
    {
        var count = bookmarks.Count;

        if (count == 0)
        {
            return null;
        }

        var infos = BuildOutlineInfo(count);
        var rootNumber = sink.AllocateObject();
        var baseNumber = rootNumber + 1;

        for (var index = 0; index < count; index++)
        {
            _ = sink.AllocateObject();
        }

        var lastRoot = 0;

        for (var index = 0; index < count; index++)
        {
            if (bookmarks[index].Level == 0)
            {
                lastRoot = index;
            }
        }

        for (var index = 0; index < count; index++)
        {
            var bookmark = bookmarks[index];
            outlineBuffer.Reset();
            WriteOutlineEntry(outlineBuffer, index, bookmark, infos[index], rootNumber, baseNumber);
            sink.WriteRawObject(baseNumber + index, outlineBuffer.WrittenMemory);
            AppendOutlineHash(bookmark);

            if (sink.RawBatchFull)
            {
                await sink.FlushRawBatchAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        outlineBuffer.Reset();
        outlineBuffer.WriteAscii("<< /Type /Outlines /First "u8);
        outlineBuffer.WriteInteger(baseNumber);
        outlineBuffer.WriteAscii(" 0 R /Last "u8);
        outlineBuffer.WriteInteger(baseNumber + lastRoot);
        outlineBuffer.WriteAscii(" 0 R /Count "u8);
        outlineBuffer.WriteInteger(count);
        outlineBuffer.WriteAscii(" >>"u8);
        sink.WriteRawObject(rootNumber, outlineBuffer.WrittenMemory);
        return rootNumber;
    }

    private OutlineInfo[] BuildOutlineInfo(int count)
    {
        var infos = new OutlineInfo[count];

        for (var index = 0; index < count; index++)
        {
            infos[index].Parent = -1;
            infos[index].FirstChild = -1;
            infos[index].LastChild = -1;
            infos[index].PrevSibling = -1;
            infos[index].NextSibling = -1;
            infos[index].SubtreeEnd = count;
        }

        // The options allow at most 32 levels and a level never skips its parent, so the open path
        // never needs more than one slot per level.
        Span<int> path = stackalloc int[32];
        var depth = 0;

        for (var index = 0; index < count; index++)
        {
            var level = bookmarks[index].Level;

            if (depth > level)
            {
                var previousSibling = path[level];
                infos[previousSibling].NextSibling = index;
                infos[index].PrevSibling = previousSibling;
            }

            while (depth > level)
            {
                infos[path[depth - 1]].SubtreeEnd = index;
                depth--;
            }

            if (level > 0)
            {
                var parent = path[level - 1];
                infos[index].Parent = parent;

                if (infos[parent].FirstChild < 0)
                {
                    infos[parent].FirstChild = index;
                }

                infos[parent].LastChild = index;
            }

            path[level] = index;
            depth = level + 1;
        }

        for (var level = 0; level < depth; level++)
        {
            infos[path[level]].SubtreeEnd = count;
        }

        return infos;
    }

    private void WriteOutlineEntry(
        StreamingByteBuffer buffer,
        int index,
        in BookmarkRecord bookmark,
        in OutlineInfo info,
        int rootNumber,
        int baseNumber)
    {
        buffer.WriteAscii("<< /Parent "u8);
        buffer.WriteInteger(info.Parent < 0 ? rootNumber : baseNumber + info.Parent);
        buffer.WriteAscii(" 0 R /Title "u8);
        WritePdfString(buffer, bookmark.Title);

        if (info.PrevSibling >= 0)
        {
            buffer.WriteAscii(" /Prev "u8);
            buffer.WriteInteger(baseNumber + info.PrevSibling);
            buffer.WriteAscii(" 0 R"u8);
        }

        if (info.NextSibling >= 0)
        {
            buffer.WriteAscii(" /Next "u8);
            buffer.WriteInteger(baseNumber + info.NextSibling);
            buffer.WriteAscii(" 0 R"u8);
        }

        if (info.FirstChild >= 0)
        {
            var descendants = info.SubtreeEnd - index - 1;
            buffer.WriteAscii(" /First "u8);
            buffer.WriteInteger(baseNumber + info.FirstChild);
            buffer.WriteAscii(" 0 R /Last "u8);
            buffer.WriteInteger(baseNumber + info.LastChild);
            buffer.WriteAscii(" 0 R /Count "u8);
            buffer.WriteInteger(bookmark.IsOpen ? descendants : -descendants);
        }

        var target = bookmark.Target;

        switch (target.Kind)
        {
            case OutlineTargetKind.Uri:
                buffer.WriteAscii(" /A << /S /URI /URI "u8);
                WritePdfString(buffer, target.Text!);
                buffer.WriteAscii(" >>"u8);
                break;

            case OutlineTargetKind.PageFit:
                buffer.WriteAscii(" /Dest ["u8);
                buffer.WriteInteger(pageNumbers[target.PageNumber - 1]);
                buffer.WriteAscii(" 0 R /Fit]"u8);
                break;

            case OutlineTargetKind.PageXyz:
                buffer.WriteAscii(" /Dest ["u8);
                buffer.WriteInteger(pageNumbers[target.PageNumber - 1]);
                buffer.WriteAscii(" 0 R /XYZ "u8);
                WritePdfReal(buffer, target.Left);
                buffer.WriteByte((byte)' ');
                WritePdfReal(buffer, target.Top);
                buffer.WriteAscii(" null]"u8);
                break;
        }

        buffer.WriteAscii(" >>"u8);
    }

    private void AppendOutlineHash(in BookmarkRecord bookmark)
    {
        if (hash is null)
        {
            return;
        }

        var target = bookmark.Target;
        var destination = target.Kind switch
        {
            OutlineTargetKind.Uri => target.Text!,
            OutlineTargetKind.PageFit or OutlineTargetKind.PageXyz =>
                string.Create(CultureInfo.InvariantCulture, $"page {target.PageNumber}"),
            _ => "none",
        };
        hash.AppendData(Encoding.UTF8.GetBytes($"{bookmark.Title}|{destination}|{bookmark.IsOpen}"));
    }
}
