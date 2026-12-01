namespace Reporting.Text.Shaping;

/// <summary>
/// Turns one homogeneous run of text into positioned glyphs, and answers the font questions layout needs.
/// This is the ONLY seam between the engine and a shaping library (ADR-008, ADR-010): the engine talks to
/// this interface with its own types, and one infrastructure project implements it.
///
/// A shaper does exactly this. It does NOT resolve BiDi (pass it one run with one direction - see
/// <see cref="Bidi.BidiResult.GetVisualRuns"/>), does not choose fonts or fall back to another font (a missing
/// character comes back as glyph 0), does not break lines and does not draw.
///
/// Concurrency: the methods of one shaper instance may be called from several threads at once. How an
/// implementation achieves that is its own business (see HarfBuzzTextShaper for the ownership model it relies on);
/// callers must not infer anything about sharing native objects, and results never contain any.
/// </summary>
public interface ITextShaper
{
    /// <summary>Shapes one run. See <see cref="ShapingRequest"/> for the input rules and <see cref="ShapedRun"/> for glyph order, clusters and units.</summary>
    ShapedRun Shape(in ShapingRequest request);

    /// <summary>The font's vertical metrics, from which layout derives the line box.</summary>
    /// <exception cref="ArgumentException">The font's data is not a face this shaper can use. (Hosts call this once per font to validate a font set before rendering.)</exception>
    FontMetrics GetFontMetrics(FontFace font);

    /// <summary>The ink box of one glyph. False if the font has no such glyph.</summary>
    bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds);
}
