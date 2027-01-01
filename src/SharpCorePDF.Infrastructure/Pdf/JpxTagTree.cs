namespace SharpCorePDF.Infrastructure.Pdf;

/// <summary>
/// The tag tree of ISO/IEC 15444-1 Annex B.10.2, which codes a value for every code-block of a precinct with
/// fewer bits the more siblings share it.
/// </summary>
/// <remarks>
/// <para>
/// A packet header uses two of these per precinct. The inclusion tree answers whether each code-block has
/// contributed yet, and the zero-bit-plane tree answers how many of its most significant bit-planes are empty.
/// Both keep their state across the packets of the layers above, which is what makes the second layer's header
/// cheaper than the first.
/// </para>
/// <para>
/// The tree is a quad-tree of levels above the leaves, each level half the size of the one below it. Reading a
/// leaf descends from the root, and a node that has already been fixed by an earlier read costs nothing.
/// </para>
/// </remarks>
internal sealed class JpxTagTree
{
    /// <summary>The value a node starts with, standing for "not read yet".</summary>
    private const int Unknown = 999;

    private readonly int[] value;

    private readonly int[] low;

    private readonly int[] parent;

    private readonly int leaves;

    /// <summary>Initializes a tag tree over a precinct's code-block grid.</summary>
    /// <param name="width">The number of code-blocks across the precinct.</param>
    /// <param name="height">The number of code-block rows in the precinct.</param>
    /// <exception cref="ArgumentOutOfRangeException">A width or height below one.</exception>
    public JpxTagTree(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var levelWidths = new int[33];
        var levelHeights = new int[33];
        var levels = 0;

        levelWidths[0] = width;
        levelHeights[0] = height;

        var nodes = 0;
        int count;

        do
        {
            count = levelWidths[levels] * levelHeights[levels];
            levelWidths[levels + 1] = (levelWidths[levels] + 1) / 2;
            levelHeights[levels + 1] = (levelHeights[levels] + 1) / 2;
            nodes += count;
            levels++;
        }
        while (count > 1);

        value = new int[nodes];
        low = new int[nodes];
        parent = new int[nodes];
        leaves = width * height;

        Array.Fill(value, Unknown);

        InitializeParents(parent, levelWidths, levelHeights, levels, leaves);
    }

    private static void InitializeParents(
        int[] parent,
        int[] levelWidths,
        int[] levelHeights,
        int levels,
        int leaves)
    {
        // Every leaf points at the node above it, two leaves per node, and each level repeats the pattern.
        var node = 0;
        var parentNode = leaves;
        var parentNodeStart = parentNode;

        for (var level = 0; level < levels - 1; level++)
        {
            var lastRow = levelHeights[level] - 1;

            for (var row = 0; row <= lastRow; row++)
            {
                LinkRow(parent, levelWidths[level], row, lastRow, ref node, ref parentNode, ref parentNodeStart);
            }
        }

        parent[node] = -1;
    }

    private static void LinkRow(
        int[] parent,
        int width,
        int row,
        int lastRow,
        ref int node,
        ref int parentNode,
        ref int parentNodeStart)
    {
        var remaining = width;

        while (--remaining >= 0)
        {
            parent[node++] = parentNode;

            if (--remaining >= 0)
            {
                parent[node++] = parentNode;
            }

            parentNode++;
        }

        if ((row & 1) != 0 || row == lastRow)
        {
            parentNodeStart = parentNode;
        }
        else
        {
            parentNode = parentNodeStart;
            parentNodeStart += width;
        }
    }

    /// <summary>Reads one leaf's value, stopping the descent at a threshold the layer states.</summary>
    /// <param name="reader">The reader over the packet header.</param>
    /// <param name="leaf">The code-block's index in the precinct.</param>
    /// <param name="threshold">The value above which the answer is not needed yet.</param>
    /// <returns><see langword="true"/> when the leaf's value is below <paramref name="threshold"/>.</returns>
    public bool Decode(ref JpxBitReader reader, int leaf, int threshold)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leaf);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(leaf, leaves);

        Span<int> stack = stackalloc int[32];
        var depth = 0;
        var node = leaf;

        while (parent[node] >= 0)
        {
            stack[depth++] = node;
            node = parent[node];
        }

        var current = 0;

        while (true)
        {
            current = Math.Max(current, low[node]);

            while (current < threshold && current < value[node])
            {
                if (reader.ReadBit() != 0)
                {
                    value[node] = current;
                }
                else
                {
                    current++;
                }
            }

            low[node] = current;

            if (depth == 0)
            {
                break;
            }

            node = stack[--depth];
        }

        return value[node] < threshold;
    }
}
