namespace Reporting.Text.Shaping;

/// <summary>
/// The vertical metrics of a font, in font design units. These describe the FONT, not any particular text:
/// every line set in this font at a given size has the same ascent and descent, whatever letters it contains.
///
/// Four different things that are easy to confuse:
///   advance width  how far the pen moves for a run (<see cref="ShapedRun.AdvanceWidth"/>). Used for line
///                  breaking, alignment and positioning the next run.
///   glyph bounds   where the ink of one glyph is (<see cref="GlyphBounds"/>). Used for clipping and overflow
///                  checks; ink can overhang the advance. Not used for line breaking.
///   font metrics   this type: the designer's recommended space above and below the baseline.
///   line height    a LAYOUT decision derived from font metrics: by default ascent + descent + line gap, but
///                  a report may later override it (fixed leading, line spacing factor). It is not a font
///                  property and it is NEVER "the tallest glyph on the line": a line of "aaa" and a line of
///                  "Ajg" in the same font have the same height, and lines must not jitter with their content.
/// </summary>
/// <param name="UnitsPerEm">Design units per em. Divide by this and multiply by the font size in points to get points.</param>
/// <param name="Ascent">Distance from the baseline UP to the top of the line's content area. Positive.</param>
/// <param name="Descent">Distance from the baseline DOWN to the bottom of the line's content area. Positive (the font file stores it as a negative number).</param>
/// <param name="LineGap">Extra space the font recommends between the descent of one line and the ascent of the next. Often 0.</param>
public readonly record struct FontMetrics(int UnitsPerEm, int Ascent, int Descent, int LineGap)
{
    /// <summary>The font's recommended distance between baselines, in design units: ascent + descent + line gap.</summary>
    public int DefaultLineHeight => Ascent + Descent + LineGap;

    /// <summary>Converts a design-unit distance to points at <paramref name="fontSize"/> points.</summary>
    public double ToPoints(int designUnits, double fontSize) => designUnits * fontSize / UnitsPerEm;
}

/// <summary>
/// The ink box of one glyph in font design units, relative to the glyph's origin on the baseline, Y UP.
/// An empty glyph (a space) has XMin = XMax and YMin = YMax.
/// </summary>
public readonly record struct GlyphBounds(int XMin, int YMin, int XMax, int YMax)
{
    public int Width => XMax - XMin;

    public int Height => YMax - YMin;
}
