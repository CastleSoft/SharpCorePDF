using System.Collections.Immutable;
using System.Diagnostics;
using SharpCorePDF.Application.Ports;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.ReadModels;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Authoring;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure;

/// <summary>
/// The engine's implementation of <see cref="IPdfEditEngine"/>: it reads one document, copies the
/// objects its remaining pages need into a new document, applies the page and metadata operations of
/// the plan, and writes that document with a classic cross-reference table.
/// </summary>
/// <remarks>
/// <para>
/// Stream bytes are never re-compressed: page content, images and fonts are copied verbatim. The page
/// tree is flattened, exactly as it is for a merge, so inherited <c>MediaBox</c>, <c>CropBox</c>,
/// <c>Resources</c> and <c>Rotate</c> travel with each page.
/// </para>
/// <para>
/// The source is only ever read. The result is a complete rewrite, which keeps earlier revisions and
/// signatures out of a document whose pages have changed; incremental updates belong to the signing
/// work, not to an ordinary edit.
/// </para>
/// </remarks>
public sealed partial class PdfEditEngine : IPdfEditEngine
{
    private readonly PdfEngineOptions options;

    /// <summary>Initializes a new instance of the <see cref="PdfEditEngine"/> class.</summary>
    /// <param name="options">The engine options; defaults to <see cref="PdfEngineOptions.Default"/>.</param>
    public PdfEditEngine(PdfEngineOptions? options = null) => this.options = options ?? PdfEngineOptions.Default;

    /// <summary>Gets the options this engine was created with.</summary>
    public PdfEngineOptions Options => options;

    /// <inheritdoc />
    public async Task<PdfEditResult> ApplyAsync(
        string sourceName,
        Stream content,
        PdfEditPlan plan,
        string? password,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        ValidateApplyRequest(sourceName, content, plan, destination);

        var started = Stopwatch.GetTimestamp();
        var profile = plan.Output.PdfAProfile;
        var incremental = plan.Output.UseIncrementalUpdate;
        var allowSeekBasedRead = profile is null;

        using var reader = await OpenEditedReaderAsync(
            sourceName,
            content,
            password,
            incremental,
            allowSeekBasedRead,
            cancellationToken).ConfigureAwait(false);

        ValidateOpenedReader(reader, sourceName, incremental);

        var warnings = new List<PdfWarning>(reader.Warnings);
        AddSignatureWarning(reader, incremental, sourceName, warnings);
        ValidateArchivalRequirements(reader, plan, sourceName, warnings);

        using var sources = await OpenSourcesAsync(reader, plan, warnings, cancellationToken).ConfigureAwait(false);
        var form = new FormPlan();
        var layout = BuildLayout(sources, plan, form, warnings, out var layoutChanged);

        if (layout.Count == 0)
        {
            throw new PdfEditPlanValidationException(
                $"the edit removes every page of '{sourceName}', and a PDF document must keep at least one page.");
        }

        var modificationDate = plan.Output.ModificationDate ?? DateTimeOffset.UtcNow;
        var version = ResolveOutputVersion(plan, reader, incremental, profile, sourceName, warnings);
        var identifier = BuildFileIdentifier(plan, version, layout.Count, modificationDate);
        var metadata = PruneProfileMetadata(ResolveMetadata(reader, plan, modificationDate), plan, sourceName, warnings);

        // The capture is disposed with the edit: it owns a pooled buffer, and the destination it
        // forwards to belongs to the caller and is left open.
        using var capture = options.VerifyOutput ? new PdfCaptureStream(destination) : null;

        // An archival document is never encrypted; the plan validation refuses that combination, so a
        // profile is only ever written in the clear.
        var security = plan.Output.Encryption is { } encryption
            ? PdfSecurityWriter.Create(encryption, identifier.Bytes)
            : null;

        // An incremental update writes the source through first: its bytes are the earlier revisions of
        // the result, and the writer numbers its objects above every object they used.
        var revision = incremental
            ? AppendRevision(capture ?? destination, reader, warnings, sourceName)
            : null;

        var writer = revision?.Writer ?? new PdfWriter(capture ?? destination, version, options, security);

        // An appended revision updates the objects of the revision before it rather than writing a second
        // copy of them: the catalog, the page tree, the pages and every object copied from the source keep
        // their numbers, and an object that comes out exactly as the source already states it is left out.
        var primary = revision is null ? null : reader;

        if (primary is not null)
        {
            writer.SkipUnchanged((number, body) => IsUnchangedInSource(primary, number, body));
        }

        var catalogNumber = primary is not null && primary.RootObjectNumber > 0
            ? checked((int)primary.RootObjectNumber)
            : writer.AllocateObject();
        var pagesNodeNumber = primary?.Catalog?.Get("Pages") is PdfReference pagesRoot
            ? checked((int)pagesRoot.ObjectNumber)
            : writer.AllocateObject();

        PrepareSources(sources, writer, primary, layout, catalogNumber, pagesNodeNumber);

        // The form is written before the pages: a page names the widgets that stand on it, and a
        // flattened field adds a stream and a resource the page dictionary has to carry.
        var acroForm = WriteForm(reader, sources.CopierOf(reader), writer, layout, form, warnings);

        if (profile is { } archivalProfile)
        {
            // The rewrite that makes each annotation and field state what the profile requires has to be
            // registered before the objects are copied: they are written when the pages name them.
            PdfAAnnotationRules.Register(reader, sources.CopierOf(reader), archivalProfile);
        }

        WritePages(sources, writer, pagesNodeNumber, layout, new AnnotationContext(writer, modificationDate), warnings);

        var catalog = BuildCatalog(
            new CatalogBuildRequest(
                reader,
                sources.CopierOf(reader),
                writer,
                plan,
                profile,
                metadata),
            pagesNodeNumber,
            layoutChanged,
            [.. layout.Select(page => page.TargetNumber)],
            acroForm,
            form.Touched,
            warnings);

        AddProfileWrittenWarning(profile, sourceName, warnings);

        writer.WriteObject(catalogNumber, catalog);
        WritePagesNode(writer, pagesNodeNumber, layout);

        // Resources, contents and annotations were reserved while the pages were built; this is where
        // their bodies are written.
        sources.Flush();

        var infoNumber = WriteDocumentInformation(writer, profile, primary, metadata);
        WriteTrailer(
            writer,
            catalogNumber,
            new TrailerRevision(
                infoNumber,
                identifier,
                security,
                revision?.PreviousXref,
                primary is null ? null : PermanentIdentifier(primary),
                primary?.CrossReferenceTable.NewestSectionIsStream == true));

        Verify(capture, layout, plan.Output.Encryption?.UserPassword, warnings);

        return new PdfEditResult
        {
            PageCount = layout.Count,
            BytesWritten = writer.Length,
            OutputVersion = version,
            Elapsed = Stopwatch.GetElapsedTime(started),
            Operations = [.. plan.Operations.Select(operation => operation.ToString())],
            Warnings = warnings,
        };
    }

    private void ValidateApplyRequest(string sourceName, Stream content, PdfEditPlan plan, Stream destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(destination);

        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        var problems = options.Validate();

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The engine options are not usable: {string.Join(" ", problems)}");
        }

        plan.EnsureValid();

        if (plan.Operations.Any(operation => operation is PdfSplitDocumentOperation))
        {
            throw new PdfEditPlanValidationException(
                "the plan asks for a split, which produces several documents; apply it with SplitAsync instead of writing one destination.");
        }

        // An incremental update copies the bytes of the source into the result, so the source has to be
        // a byte sequence that can be read from its start: a forward-only stream cannot be replayed. The
        // destination has to be empty for the same reason in reverse — the result begins with the source,
        // and an offset recorded for the revision counts from the first byte of the file.
        if (plan.Output.UseIncrementalUpdate && !content.CanSeek)
        {
            throw new PdfEditPlanValidationException(
                "an incremental update requires a source that can seek, because the bytes of its earlier revisions are copied into the result unchanged.");
        }

        if (plan.Output.UseIncrementalUpdate && destination.CanSeek && (destination.Length != 0 || destination.Position != 0))
        {
            throw new PdfEditPlanValidationException(
                "an incremental update writes the whole document to the destination, beginning with the bytes of its source, so the destination has to be an empty stream.");
        }
    }

    private async Task<PdfFileReader> OpenEditedReaderAsync(
        string sourceName,
        Stream content,
        string? password,
        bool incremental,
        bool allowSeekBasedRead,
        CancellationToken cancellationToken)
    {
        var origin = content.CanSeek ? content.Position : 0L;

        try
        {
            return await PdfDocumentOpener
                .OpenAsync(sourceName, content, options, password, cancellationToken, allowSeekBasedRead)
                .ConfigureAwait(false);
        }
        catch (PdfUnsupportedFeatureException exception)
            when (incremental
                && allowSeekBasedRead
                && content.CanSeek
                && exception.Feature == "seek-based read of encrypted documents")
        {
            // An incremental encrypted edit was refused by EnsureIncrementalSource before the seek path
            // allowed lazy reads for incremental updates. Keep that refusal rather than surfacing a
            // different unsupported-feature exception for callers that had UseSeekBasedRead on.
            content.Position = origin;
            return await PdfDocumentOpener
                .OpenAsync(sourceName, content, options, password, cancellationToken, allowSeekBasedRead: false)
                .ConfigureAwait(false);
        }
    }

    private static void ValidateOpenedReader(PdfFileReader reader, string sourceName, bool incremental)
    {
        if (reader.IsEncrypted && reader.Security is null)
        {
            throw new PdfEncryptionException(sourceName, reader.RequiresPassword);
        }

        if (incremental)
        {
            EnsureIncrementalSource(reader, sourceName);
        }

        if (reader.Pages.Count == 0)
        {
            throw new PdfSourceFormatException(
                sourceName,
                "the document has no page tree, so it cannot be edited.");
        }
    }

    private static void AddSignatureWarning(
        PdfFileReader reader,
        bool incremental,
        string sourceName,
        List<PdfWarning> warnings)
    {
        // A rewrite of a signed document leaves the signature behind: it names a byte range that no
        // longer exists in the result. Saying so is part of the outcome, because the caller may be
        // about to hand the result on as a signed document.
        if (!CarriesSignature(reader))
        {
            return;
        }

        warnings.Add(incremental
            ? new(
                PdfWarningKind.PriorSignaturePreserved,
                $"{sourceName} is signed, and the signature still covers the revision it was made over because the edit appended a revision instead of rewriting the bytes.")
            : new(
                PdfWarningKind.PriorSignatureInvalidated,
                $"{sourceName} is signed, and the signature cannot be valid in the result: a complete rewrite changes the bytes it covers. Write the edit with UseIncrementalUpdate to keep it."));
    }

    private static void ValidateArchivalRequirements(
        PdfFileReader reader,
        PdfEditPlan plan,
        string sourceName,
        List<PdfWarning> warnings)
    {
        if (plan.Output.PdfAProfile is not { } archival)
        {
            return;
        }

        // The analysis is what keeps a refusal honest: a document that cannot be made conformant is
        // stopped here, before the writer exists and before a byte reaches the destination.
        var requirements = PdfARequirements.Analyze(reader, archival, plan.Output.OutputIntent?.NumberOfComponents ?? 3);

        if (requirements.Unsatisfied.Count > 0)
        {
            throw new PdfEditPlanValidationException(
                [
                    $"'{sourceName}' cannot be written for {PdfAProfileRules.Name(archival)}:",
                    .. requirements.Unsatisfied,
                ]);
        }

        foreach (var removal in requirements.Removable)
        {
            warnings.Add(new(
                PdfWarningKind.PdfAFeatureRemoved,
                $"'{sourceName}': {removal} was removed because {PdfAProfileRules.Name(archival)} forbids it."));
        }

        foreach (var repair in requirements.Repairable ?? [])
        {
            warnings.Add(new(PdfWarningKind.PdfAFeatureRepaired, $"'{sourceName}': {repair}"));
        }
    }

    private static PdfVersion ResolveOutputVersion(
        PdfEditPlan plan,
        PdfFileReader reader,
        bool incremental,
        PdfAProfile? profile,
        string sourceName,
        List<PdfWarning> warnings)
    {
        // A revision appended to a document cannot change the header of the first revision, so an
        // incremental update keeps the version of its source whatever the options ask for.
        var version = plan.Output.TargetVersion;

        if (incremental)
        {
            version = reader.Version;
        }
        else if (profile is { } target)
        {
            version = PdfAProfileRules.Version(target);
        }

        if (incremental && version.CompareTo(plan.Output.TargetVersion) != 0)
        {
            warnings.Add(new(
                PdfWarningKind.IncrementalUpdateVersionKept,
                $"{sourceName} is PDF {reader.Version} and the edit keeps that version: an appended revision cannot change the header of the revision it follows."));
        }

        return version;
    }

    private static PdfMetadata PruneProfileMetadata(
        PdfMetadata metadata,
        PdfEditPlan plan,
        string sourceName,
        List<PdfWarning> warnings)
    {
        if (plan.Output.PdfAProfile is not { } profile || metadata.CustomProperties.Count == 0)
        {
            return metadata;
        }

        // A custom information entry has no XMP property of its own without an extension schema,
        // and the profile requires the dictionary and the packet to agree.
        warnings.Add(new(
            PdfWarningKind.PdfAFeatureRemoved,
            $"'{sourceName}': the custom document information entries ({string.Join(", ", metadata.CustomProperties.Keys.Order(StringComparer.Ordinal))}) were removed because {PdfAProfileRules.Name(profile)} needs every entry of the dictionary in its XMP packet."));
        return metadata with { CustomProperties = ImmutableDictionary<string, string>.Empty };
    }

    private static void PrepareSources(
        EditSources sources,
        PdfWriter writer,
        PdfFileReader? primary,
        List<EditedPage> layout,
        int catalogNumber,
        int pagesNodeNumber)
    {
        // Every document the plan reads has its own copier, because object numbers are only unique
        // inside one document. All copiers write into the same result, which is what makes an
        // imported page indistinguishable from a page that was already there.
        sources.Attach(writer, keepNumbersOf: primary);

        if (primary is not null)
        {
            // The catalog and the information dictionary are written by the engine under their own numbers;
            // a copy of the old ones, reached through a reference, would be a second object of the same
            // number in the same revision.
            sources.CopierOf(primary).Redirect(catalogNumber, catalogNumber);

            if (SourceInformationNumber(primary) is { } informationNumber)
            {
                sources.CopierOf(primary).Redirect(informationNumber, informationNumber);
            }
        }

        foreach (var (source, copier) in sources.Copiers)
        {
            RedirectPageTree(source, copier, pagesNodeNumber);
        }

        AllocatePageTargets(writer, layout, primary);

        foreach (var (source, copier) in sources.Copiers)
        {
            var contributed = layout.Where(page => page.Reader == source).ToList();

            if (contributed.Count == 0)
            {
                continue;
            }

            RedirectSourcePages(source, contributed, copier);
        }
    }

    private static void AddProfileWrittenWarning(
        PdfAProfile? profile,
        string sourceName,
        List<PdfWarning> warnings)
    {
        if (profile is { } written)
        {
            warnings.Add(new(
                PdfWarningKind.PdfAProfileWritten,
                $"'{sourceName}' was written for {PdfAProfileRules.Name(written)}; conformance is established by an external validator, not by this library."));
        }
    }

    private static int? WriteDocumentInformation(
        PdfWriter writer,
        PdfAProfile? profile,
        PdfFileReader? primary,
        PdfMetadata metadata)
    {
        // PDF/A-4 forbids the document information dictionary (a trailer /Info is allowed only beside a
        // catalog /PieceInfo, which this writer does not produce), so the packet is the only copy there.
        var existingInformation = primary is null ? null : SourceInformationNumber(primary);
        return profile == PdfAProfile.PdfA4
            ? (int?)null
            : WriteInformation(writer, metadata, existingInformation);
    }

    /// <summary>Reads the written document back and confirms its page count and rotations.</summary>
    /// <param name="capture">The capture of the output, when verification is enabled.</param>
    /// <param name="layout">The pages that were written, in order.</param>
    /// <param name="password">The password the result was encrypted with, or <see langword="null"/>.</param>
    /// <param name="warnings">The list that receives the verification remark.</param>
    /// <exception cref="InvalidOperationException">The document that was written cannot be read back, or does not match the plan.</exception>
    private void Verify(PdfCaptureStream? capture, List<EditedPage> layout, string? password, List<PdfWarning> warnings)
    {
        if (capture is not { } recorded)
        {
            return;
        }

        try
        {
            using var reader = new PdfFileReader(recorded.CapturedBytes, "edited document", options, password);

            if (reader.IsEncrypted && reader.Security is null)
            {
                throw new InvalidOperationException(
                    "The edited document was written encrypted but cannot be opened with the password it was written with.");
            }

            if (reader.Pages.Count != layout.Count)
            {
                throw new InvalidOperationException(
                    $"The edited document reports {reader.Pages.Count} page(s) but {layout.Count} page(s) were written.");
            }

            for (var index = 0; index < layout.Count; index++)
            {
                var expected = layout[index].EffectiveRotation;
                var actual = ReadRotation(reader, reader.Pages[index]);

                if (actual != expected)
                {
                    throw new InvalidOperationException(
                        $"Page {index + 1} of the edited document is rotated {actual.Degrees} degrees but {expected.Degrees} degrees were written.");
                }
            }

            warnings.Add(new(
                Domain.ValueObjects.PdfWarningKind.OutputVerified,
                $"the edited document was read back and contains {reader.Pages.Count} page(s), as expected."));
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"The edited document could not be read back: {exception.Message}",
                exception);
        }
    }
}
