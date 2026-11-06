namespace Reporting.Export.Pdf;

/// <summary>
/// What goes into the PDF besides the pages. Deliberately small (PDF-1): a title and two dates - nothing else of the
/// PDF information dictionary, no PDF/A, no encryption.
///
/// DETERMINISM: the PDF contains no clock reading of its own. A date appears only if the caller supplies it, so the
/// same document and the same options always give byte-identical output. A host that wants "now" passes "now".
/// </summary>
public sealed record PdfExportOptions
{
    public static PdfExportOptions Default { get; } = new();

    /// <summary>The document title (PDF information dictionary). None when null.</summary>
    public string? Title { get; init; }

    /// <summary>CreationDate. Omitted when null - never filled in from the clock.</summary>
    public DateTimeOffset? Created { get; init; }

    /// <summary>ModDate. Omitted when null - never filled in from the clock.</summary>
    public DateTimeOffset? Modified { get; init; }
}
