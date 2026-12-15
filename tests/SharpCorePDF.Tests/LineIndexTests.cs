using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Reading.LayoutAnalysis;
using Xunit;

namespace SharpCorePDF.Tests;

public sealed class LineIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GathersTheSameLinesAsComparingEveryLine(bool sizelessJoinsAnyBaseline)
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var words = Enumerable.Range(0, random.Next(1, 200))
                .Select(number => Word(
                    number,
                    left: random.Next(0, 600),
                    baseline: random.Next(0, 80) * (seed % 2 == 0 ? 0.5d : 4d),
                    width: random.Next(0, 40),
                    size: random.Next(0, 10) == 0 ? 0d : random.Next(0, 20) == 0 ? 60d : random.Next(1, 12)))
                .OrderByDescending(word => word.BaselineY)
                .ThenBy(word => word.BoundingBox.Left)
                .ToList();

            var expected = CompareEveryLine(words, sizelessJoinsAnyBaseline);
            var actual = LineIndex.Gather(words, 0.25d, 3d, sizelessJoinsAnyBaseline);

            Assert.Equal(Describe(expected), Describe(actual));
        }
    }

    [Theory]
    [InlineData(0d, 30d)]
    [InlineData(20d, 0d)]
    public void GathersAVeryLargePageWithoutComparingEveryLine(double columnStep, double rowStep)
    {
        const int Count = 200_000;
        var words = Enumerable.Range(0, Count)
            .Select(number => Word(number, number * columnStep, (Count - number) * rowStep, width: 1d, size: 1d))
            .ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var lines = LineIndex.Gather(words, 0.25d, 3d, sizelessJoinsAnyBaseline: false);

        Assert.Equal(Count, lines.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public void GroupsAPageWithManyLinesPromptly()
    {
        const int Count = 40_000;
        var words = Enumerable.Range(0, Count)
            .Select(number => Word(number, left: 0d, (Count - number) * 30d, width: 1d, size: 1d))
            .ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var lines = LineGrouper.Group(words);

        Assert.Equal(Count, lines.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    private static PdfWord Word(int number, double left, double baseline, double width, double size)
    {
        var box = new PdfRectangle(left, baseline, left + width, baseline + size);

        return new PdfWord
        {
            Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            PageNumber = 1,
            BoundingBox = box,
            Glyphs =
            [
                new PdfGlyph { Text = "a", PageNumber = 1, X = left, Y = baseline, Width = width, FontSize = size },
            ],
        };
    }

    private static List<List<PdfWord>> CompareEveryLine(List<PdfWord> words, bool sizelessJoinsAnyBaseline)
    {
        var lines = new List<List<PdfWord>>();

        foreach (var word in words)
        {
            var line = lines.Find(candidate =>
            {
                var size = Math.Max(candidate[0].FontSize, word.FontSize);

                if (size <= 0d && !sizelessJoinsAnyBaseline)
                {
                    return false;
                }

                if (size > 0d && Math.Abs(candidate[0].BaselineY - word.BaselineY) > size * 0.25d)
                {
                    return false;
                }

                var reach = Math.Max(size, 0d) * 3d;

                return word.BoundingBox.Left <= candidate.Max(other => other.BoundingBox.Right) + reach
                    && word.BoundingBox.Right >= candidate.Min(other => other.BoundingBox.Left) - reach;
            });

            if (line is null)
            {
                lines.Add([word]);
            }
            else
            {
                line.Add(word);
            }
        }

        return lines;
    }

    private static string Describe(List<List<PdfWord>> lines) =>
        string.Join('|', lines.Select(line => string.Join(',', line.Select(word => word.Text))));
}
