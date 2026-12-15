using SharpCorePDF.Domain.ReadModels;

namespace SharpCorePDF.Infrastructure.Reading.LayoutAnalysis;

/// <summary>
/// Gathers words into lines: a word joins the first line, in the order the lines were opened, that it sits
/// on, and opens a new line when it sits on none.
/// </summary>
/// <remarks>
/// The lines are held in a binary tree over their opening order. Each node summarises the lines below it, so
/// a branch that cannot hold the word is skipped whole instead of being compared line by line, which keeps a
/// page with very many lines from costing the square of its word count.
/// </remarks>
internal static class LineIndex
{
    /// <summary>Gathers words into lines.</summary>
    /// <param name="words">The words of one page, ordered top to bottom and then left to right.</param>
    /// <param name="baselineTolerance">How far two baselines may differ, in ems.</param>
    /// <param name="reachInEms">How far a word may sit from a line, in ems.</param>
    /// <param name="sizelessJoinsAnyBaseline">
    /// Whether text that reports no size ignores the baseline rule, as opposed to joining no line.
    /// </param>
    /// <returns>The lines in the order they were opened, each line's words in the order they were given.</returns>
    public static List<List<PdfWord>> Gather(
        IReadOnlyList<PdfWord> words, double baselineTolerance, double reachInEms, bool sizelessJoinsAnyBaseline)
    {
        var lines = new List<List<PdfWord>>();
        var leaves = 1;

        while (leaves < words.Count)
        {
            leaves *= 2;
        }

        var nodes = new Node[leaves * 2];
        Array.Fill(nodes, Node.Empty);

        var search = new Search(nodes, leaves, baselineTolerance, reachInEms, sizelessJoinsAnyBaseline);

        foreach (var word in words)
        {
            var found = search.First(1, word);

            if (found < 0)
            {
                found = lines.Count;
                lines.Add([word]);
                nodes[leaves + found] = new Node(
                    word.BaselineY, word.FontSize, word.FontSize, word.BoundingBox.Left, word.BoundingBox.Right);
            }
            else
            {
                lines[found].Add(word);
                var line = nodes[leaves + found];
                nodes[leaves + found] = line with
                {
                    MinLeft = Math.Min(line.MinLeft, word.BoundingBox.Left),
                    MaxRight = Math.Max(line.MaxRight, word.BoundingBox.Right),
                };
            }

            for (var node = (leaves + found) / 2; node > 0; node /= 2)
            {
                nodes[node] = Node.Merge(nodes[node * 2], nodes[(node * 2) + 1]);
            }
        }

        return lines;
    }

    /// <summary>What is known about the lines under a node; for a leaf, about its one line.</summary>
    private readonly record struct Node(double MinBaseline, double MinSize, double MaxSize, double MinLeft, double MaxRight)
    {
        public static Node Empty { get; } = new(
            double.PositiveInfinity,
            double.PositiveInfinity,
            double.NegativeInfinity,
            double.PositiveInfinity,
            double.NegativeInfinity);

        public static Node Merge(Node first, Node second) => new(
            Math.Min(first.MinBaseline, second.MinBaseline),
            Math.Min(first.MinSize, second.MinSize),
            Math.Max(first.MaxSize, second.MaxSize),
            Math.Min(first.MinLeft, second.MinLeft),
            Math.Max(first.MaxRight, second.MaxRight));
    }

    private readonly record struct Search(
        Node[] Nodes, int Leaves, double Tolerance, double Reach, bool SizelessJoinsAnyBaseline)
    {
        /// <summary>Returns the first line under a node that the word sits on, or -1.</summary>
        public int First(int index, PdfWord word)
        {
            var node = Nodes[index];

            // An unused branch.
            if (double.IsNegativeInfinity(node.MaxRight))
            {
                return -1;
            }

            var largest = Math.Max(node.MaxSize, word.FontSize);
            var reach = Math.Max(largest, 0d) * Reach;

            if (word.BoundingBox.Left > node.MaxRight + reach || word.BoundingBox.Right < node.MinLeft - reach)
            {
                return -1;
            }

            // Words arrive top to bottom, so no line sits below the word: the lowest baseline is the nearest.
            var ignoresBaseline = SizelessJoinsAnyBaseline && word.FontSize <= 0d && node.MinSize <= 0d;

            if (!ignoresBaseline && node.MinBaseline - word.BaselineY > Math.Max(largest, 0d) * Tolerance)
            {
                return -1;
            }

            if (index >= Leaves)
            {
                return Sits(node, word) ? index - Leaves : -1;
            }

            var found = First(index * 2, word);

            return found >= 0 ? found : First((index * 2) + 1, word);
        }

        private bool Sits(Node line, PdfWord word)
        {
            // A leaf's smallest and largest size are both the size of the word that opened the line.
            var size = Math.Max(line.MaxSize, word.FontSize);

            if (size <= 0d)
            {
                if (!SizelessJoinsAnyBaseline)
                {
                    return false;
                }
            }
            else if (Math.Abs(line.MinBaseline - word.BaselineY) > size * Tolerance)
            {
                return false;
            }

            var reach = Math.Max(size, 0d) * Reach;

            return word.BoundingBox.Left <= line.MaxRight + reach
                && word.BoundingBox.Right >= line.MinLeft - reach;
        }
    }
}
