namespace Reporting.Rendering;

/// <summary>
/// THE unit of the RenderedDocument: the typographic POINT, 1/72 inch. Every coordinate, size and stroke width
/// in this assembly is a <see cref="double"/> number of points - page sizes, glyph positions, line ends,
/// rectangle sizes, font sizes. There is no second unit, no DPI, no pixel and no device anywhere in the model.
///
/// COORDINATE SYSTEM: origin at the TOP-LEFT corner of the page, X to the right, Y DOWN. (Font design space and
/// PDF user space are Y up; whoever crosses into them flips once, at that boundary.)
///
/// Why points and not the schema's millimetres (ADR-009): see ADR-011. In short, the rendered model is the
/// typographic/output space - font sizes, glyph advances and PDF are all natively in points - whereas
/// millimetres are an authoring convenience. The conversion happens exactly once, in layout, with the exact
/// constants below.
///
/// For consumers: PDF user space = points (flip Y: y_pdf = pageHeight - y). Screen: pixels = points * dpi / 72.
/// CSS: 1pt = 96/72 px. Print: device units = points * printerDpi / 72.
/// </summary>
public static class RenderUnits
{
    public const double PointsPerInch = 72.0;

    public const double MillimetresPerInch = 25.4;

    /// <summary>Exact by definition: 72 / 25.4.</summary>
    public const double PointsPerMillimetre = PointsPerInch / MillimetresPerInch;

    public static double FromMillimetres(double millimetres) => millimetres * PointsPerMillimetre;

    public static double ToMillimetres(double points) => points / PointsPerMillimetre;
}
