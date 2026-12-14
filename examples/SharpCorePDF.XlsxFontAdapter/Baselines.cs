using ClosedXML.Graphics;

namespace SharpCorePDF.XlsxFontAdapter;

/// <summary>Builds ClosedXML's SixLabors-backed default engine over the same caller-supplied font bytes.</summary>
internal static class Baselines
{
    /// <summary>Creates the baseline engine with the first file as its fallback face.</summary>
    /// <param name="directory">The directory holding the font files.</param>
    /// <param name="names">The font file names; the first is the fallback.</param>
    /// <returns>The default graphic engine, independent of the adapter.</returns>
    public static IXLGraphicEngine Create(string directory, params string[] names)
    {
        var streams = names.Select(name => File.OpenRead(Path.Combine(directory, name))).ToArray();

        try
        {
            return DefaultGraphicEngine.CreateOnlyWithFonts(streams[0], streams.Skip(1).ToArray());
        }
        finally
        {
            foreach (var stream in streams)
            {
                stream.Dispose();
            }
        }
    }
}
