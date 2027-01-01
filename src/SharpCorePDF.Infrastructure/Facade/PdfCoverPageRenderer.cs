using System.Text;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Authoring;

namespace SharpCorePDF.Facade;

/// <summary>Builds the cover page described by a <see cref="PdfCoverPage"/> with the authoring builder.</summary>
internal static class PdfCoverPageRenderer
{
    private const double Margin = 48d;
    private const double TitleSize = 26d;
    private const double SubtitleSize = 14d;
    private const double BodySize = 11d;

    /// <summary>Renders the cover to PDF bytes.</summary>
    /// <param name="cover">The cover description.</param>
    /// <param name="options">The facade options that carry identity and metadata settings.</param>
    /// <param name="cancellationToken">A token to cancel reading the logo file.</param>
    /// <returns>The bytes of the one-page cover document.</returns>
    public static async Task<byte[]> RenderAsync(
        PdfCoverPage cover,
        PdfFacadeOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cover);
        ArgumentNullException.ThrowIfNull(options);

        var hasLogo = cover.LogoBytes is not null || !string.IsNullOrWhiteSpace(cover.LogoPath);
        ValidateCover(cover, hasLogo);

        var logo = cover.LogoBytes
            ?? (hasLogo ? await File.ReadAllBytesAsync(cover.LogoPath!, cancellationToken).ConfigureAwait(false) : (ReadOnlyMemory<byte>?)null);

        var title = PdfTypeface.Standard(StandardFont.HelveticaBold);
        var text = PdfTypeface.Standard(StandardFont.Helvetica);
        var contentWidth = Math.Max(1d, cover.PageSize.WidthPoints - (2d * Margin));
        var builder = PdfDocumentBuilder
            .Create(options.Authoring)
            .WithMetadata(new PdfMetadata
            {
                Title = cover.Title,
                Author = cover.Author,
                Subject = cover.Subject,
                Creator = string.IsNullOrWhiteSpace(cover.Creator) ? "SharpCorePDF" : cover.Creator,
            })
            .AddPage(cover.PageSize, canvas => DrawCover(canvas, cover, logo, title, text, contentWidth));

        return builder.ToArray();
    }

    private static void ValidateCover(PdfCoverPage cover, bool hasLogo)
    {
        if (cover.LogoBytes is not null && !string.IsNullOrWhiteSpace(cover.LogoPath))
        {
            throw new ArgumentException("A cover states either LogoPath or LogoBytes, not both.", nameof(cover));
        }

        if (!hasLogo
            && string.IsNullOrWhiteSpace(cover.Title)
            && string.IsNullOrWhiteSpace(cover.Subtitle)
            && string.IsNullOrWhiteSpace(cover.Body))
        {
            throw new ArgumentException(
                "A cover page needs a title, subtitle, body text or logo.",
                nameof(cover));
        }

        if (!double.IsFinite(cover.LogoX) || !double.IsFinite(cover.LogoY))
        {
            throw new ArgumentOutOfRangeException(
                nameof(cover),
                cover.LogoX,
                "The logo coordinates must be finite numbers.");
        }

        if (!double.IsFinite(cover.LogoWidth) || cover.LogoWidth <= 0d
            || !double.IsFinite(cover.LogoHeight) || cover.LogoHeight <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cover),
                cover.LogoHeight,
                "The logo width and height must be finite and greater than zero.");
        }
    }

    private static void DrawCover(
        PdfPageCanvas canvas,
        PdfCoverPage cover,
        ReadOnlyMemory<byte>? logo,
        PdfTypeface title,
        PdfTypeface text,
        double contentWidth)
    {
        var y = 180d;

        if (logo is { } image)
        {
            canvas.DrawImage(image, cover.LogoX, cover.LogoY, cover.LogoWidth, cover.LogoHeight);
            y = Math.Max(y, cover.LogoY + cover.LogoHeight + 36d);
        }

        DrawSection(canvas, cover.Title, contentWidth, new SectionStyle(title, TitleSize, 34d, 12d), ref y);
        DrawSection(canvas, cover.Subtitle, contentWidth, new SectionStyle(text, SubtitleSize, 20d, 16d), ref y);
        DrawSection(canvas, cover.Body, contentWidth, new SectionStyle(text, BodySize, 16d, 0d), ref y);
    }

    private readonly record struct SectionStyle(
        PdfTypeface Typeface,
        double FontSize,
        double LineHeight,
        double GapAfter);

    private static void DrawSection(
        PdfPageCanvas canvas,
        string? text,
        double contentWidth,
        SectionStyle style,
        ref double y)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (var line in Wrap(text, style.Typeface, style.FontSize, contentWidth))
        {
            if (line.Length > 0)
            {
                canvas.DrawText(line, Margin, y, style.Typeface, style.FontSize);
            }

            y += style.LineHeight;
        }

        y += style.GapAfter;
    }

    private static List<string> Wrap(string text, PdfTypeface typeface, double fontSize, double maxWidth)
    {
        var lines = new List<string>();
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        foreach (var rawLine in normalized.Split('\n'))
        {
            if (rawLine.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var current = new StringBuilder();

            foreach (var word in rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = current.Length == 0 ? word : $"{current} {word}";

                if (current.Length > 0 && typeface.Measure(candidate, fontSize) > maxWidth)
                {
                    lines.Add(current.ToString());
                    current.Clear().Append(word);
                }
                else
                {
                    current.Clear().Append(candidate);
                }
            }

            if (current.Length > 0)
            {
                lines.Add(current.ToString());
            }
        }

        return lines;
    }
}
