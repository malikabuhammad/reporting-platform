namespace TextPdfSpike;

// ---------------------------------------------------------------------------------------------
// A library-neutral description of shaped text. NOTHING in this file references HarfBuzz, Skia or
// PDFsharp. The spike's central experiment: can BOTH PDF backends be driven from this model alone?
// If yes, this is (roughly) what a future RenderedDocument text command has to carry.
// All distances are in points at the requested font size; Y grows downwards.
// ---------------------------------------------------------------------------------------------

/// <param name="GlyphId">Index of the glyph in the font file. Only meaningful together with the exact font.</param>
/// <param name="Cluster">UTF-16 index (into the paragraph text) of the first character this glyph belongs to.</param>
/// <param name="XAdvance">How far the pen moves after this glyph.</param>
/// <param name="XOffset">Shift of the glyph relative to the pen (mark positioning, cursive attachment).</param>
/// <param name="UnsafeToBreak">Shaper hint: breaking the line before this glyph requires reshaping both sides.</param>
public readonly record struct ShapedGlyph(
    ushort GlyphId, int Cluster, float XAdvance, float YAdvance, float XOffset, float YOffset, bool UnsafeToBreak);

/// <summary>One directional run: a maximal stretch of text with one BiDi level, shaped as a unit.
/// Glyphs are in VISUAL order (left to right), as the shaper returns them.</summary>
public sealed record GlyphRun(int TextStart, int TextLength, int BidiLevel, IReadOnlyList<ShapedGlyph> Glyphs)
{
    public bool IsRtl => (BidiLevel & 1) == 1;
    public float Width => Glyphs.Sum(g => g.XAdvance);
}

/// <summary>One laid-out line. Runs are in VISUAL order, left to right.</summary>
public sealed record ShapedLine(string ParagraphText, int TextStart, int TextLength, IReadOnlyList<GlyphRun> Runs)
{
    public float Width => Runs.Sum(r => r.Width);
    public string LogicalText => ParagraphText.Substring(TextStart, TextLength);
}

/// <summary>Vertical metrics, in points at the requested size. Ascent and Descent are positive distances from the baseline.</summary>
public readonly record struct LineMetrics(float Ascent, float Descent, float LineGap)
{
    public float LineHeight => Ascent + Descent + LineGap;
}

/// <summary>What a backend needs to draw one line: the shaped line and where its baseline starts.</summary>
public sealed record PlacedLine(ShapedLine Line, float X, float BaselineY);
