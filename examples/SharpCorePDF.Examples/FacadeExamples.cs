using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Facade;

namespace SharpCorePDF.Examples;

/// <summary>
/// The task-oriented facade: merge several files with a generated cover and logo in one call, then
/// inspect the result and read a selected page's text without wiring the services by hand.
/// </summary>
internal static class FacadeExamples
{
    /// <summary>Merges three documents behind a generated cover page with the logo.</summary>
    /// <param name="context">The documents to merge and the output folder.</param>
    /// <param name="cancellationToken">A token to cancel the work.</param>
    public static async Task MergeWithCoverAsync(ExampleContext context, CancellationToken cancellationToken)
    {
        // Fixed identity makes both the generated cover and the merged document reproducible byte for byte.
        var options = PdfFacadeOptions.Default.WithFixedIdentity(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            "00112233445566778899AABBCCDDEEFF");

        var cover = new PdfCoverPage
        {
            Title = "Monthly report",
            Subtitle = "Summary, appendix and annex",
            Body = "Merged with SharpCorePDF",
            LogoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.jpg"),
            Author = "SharpCorePDF examples",
        };

        var destination = context.OutputPath("facade-cover.pdf");

        // The whole workflow: paths in, a file out, no plan or container required.
        var result = await PdfTasks.MergeFilesAsync(
            [context.Summary, context.Appendix, context.Annex],
            destination,
            cover,
            options,
            cancellationToken);

        Report.Item("wrote", destination);
        Report.Item("pages", result.PageCount);
        Report.Item("bytes", result.OutputBytes);
        Report.Item("warnings", result.Warnings.Count);

        // Inspect and read selected-page text through the same low-memory defaults the facade uses.
        var info = await PdfTasks.InspectAsync(destination, options: options, cancellationToken: cancellationToken);
        Report.Item("read back", info);
        Report.Item("title", info.Metadata.Title);

        var text = await PdfTasks.ReadTextAsync(
            destination,
            "1",
            options: options,
            cancellationToken: cancellationToken);
        Report.Item("page 1 text", string.Join(" / ", text.Items.Select(block => block.Text.Replace('\n', ' '))));

        // Limits are explicit: a second file past MaxFiles = 1 is refused before any output is written.
        try
        {
            await PdfTasks.MergeFilesToBytesAsync(
                [context.Summary, context.Annex],
                options: options with { MaxFiles = 1 },
                cancellationToken: cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            Report.Item("limit refusal", exception.Message);
        }
    }
}
