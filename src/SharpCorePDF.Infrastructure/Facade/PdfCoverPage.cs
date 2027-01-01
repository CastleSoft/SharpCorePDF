using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;

namespace SharpCorePDF.Facade;

/// <summary>
/// Describes the optional cover page the facade writes in front of a merged document.
/// </summary>
/// <remarks>
/// The cover is generated with the engine's own <see cref="PdfDocumentBuilder"/> using the standard
/// Helvetica faces, so it needs no font file and supports Windows-1252 text. A logo is read from
/// <see cref="LogoPath"/> or <see cref="LogoBytes"/> and drawn by the same PNG, JPEG, BMP or GIF image
/// support the builder provides.
/// </remarks>
public sealed record PdfCoverPage
{
    /// <summary>Gets the cover heading, or <see langword="null"/> for none.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the subtitle drawn below the heading, or <see langword="null"/> for none.</summary>
    public string? Subtitle { get; init; }

    /// <summary>Gets the body text drawn below the subtitle; line breaks start new lines, or <see langword="null"/> for none.</summary>
    public string? Body { get; init; }

    /// <summary>Gets the path of the logo image, or <see langword="null"/> for none.</summary>
    public string? LogoPath { get; init; }

    /// <summary>Gets the bytes of the logo image, or <see langword="null"/> for none.</summary>
    public ReadOnlyMemory<byte>? LogoBytes { get; init; }

    /// <summary>Gets the left coordinate of the logo on the page, in points. The default is 48.</summary>
    public double LogoX { get; init; } = 48d;

    /// <summary>Gets the top coordinate of the logo on the page, in points. The default is 48.</summary>
    public double LogoY { get; init; } = 48d;

    /// <summary>Gets the width of the logo on the page, in points. The default is 120.</summary>
    public double LogoWidth { get; init; } = 120d;

    /// <summary>Gets the height of the logo on the page, in points. The default is 120.</summary>
    public double LogoHeight { get; init; } = 120d;

    /// <summary>Gets the page size of the cover. The default is A4.</summary>
    public PdfPageSize PageSize { get; init; } = PdfPageSize.A4;

    /// <summary>Gets the author written to the cover metadata, or <see langword="null"/> for none.</summary>
    public string? Author { get; init; }

    /// <summary>Gets the subject written to the cover metadata, or <see langword="null"/> for none.</summary>
    public string? Subject { get; init; }

    /// <summary>Gets the creator written to the cover metadata, or <see langword="null"/> to use the product name.</summary>
    public string? Creator { get; init; }
}
