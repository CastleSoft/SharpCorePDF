using SharpCorePDF.Domain.ReadModels;

namespace SharpCorePDF.Infrastructure.Reading.LayoutAnalysis;

/// <summary>
/// Gathers the words of a page into the lines a block strategy works with.
/// </summary>
/// <remarks>
/// A word joins the first line it sits on — within a quarter of an em of that line's baseline and inside the
/// reach of its span — so two runs that share a baseline but sit far apart stay two lines: a heading beside a
/// body, two cells of a table, two columns of a page. The result is ordered the way a page is read: lines top
/// to bottom, and the words of a line left to right.
/// </remarks>
internal static class LineGrouper
{
    /// <summary>Groups words into lines.</summary>
    /// <param name="words">The words of one page, in any order.</param>
    /// <returns>The lines of the page, top to bottom, each line's words left to right.</returns>
    public static List<TextLine> Group(IEnumerable<PdfWord> words)
    {
        var ordered = words
            .OrderByDescending(word => word.BaselineY)
            .ThenBy(word => word.BoundingBox.Left)
            .ToList();
        var lines = LineIndex.Gather(
            ordered, TextGeometry.BaselineTolerance, TextGeometry.LineReach, sizelessJoinsAnyBaseline: true);

        foreach (var line in lines)
        {
            line.Sort((left, right) => left.BoundingBox.Left.CompareTo(right.BoundingBox.Left));
        }

        lines.Sort((left, right) => right[0].BaselineY.CompareTo(left[0].BaselineY));

        return [.. lines.Select(line => new TextLine { Words = line, Bounds = TextGeometry.Bounds(line) })];
    }
}
