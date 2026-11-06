namespace Reporting.Export.Pdf;

/// <summary>
/// The document cannot be written as a PDF exactly as it is: a font is missing or does not contain the glyphs, the
/// document uses a command this exporter does not support yet, or it has no pages. The exporter never substitutes,
/// drops or approximates instead.
/// </summary>
public sealed class PdfExportException(string message) : Exception(message);
