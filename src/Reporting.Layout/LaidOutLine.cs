using System.Collections.Immutable;
using Reporting.Rendering;

namespace Reporting.Layout;

/// <summary>
/// One line of text after layout: its glyph runs at their final places on the page, and the numbers that describe the
/// line - where it starts and ends, how tall it is, where its baseline lies, and whether it fits the width it was
/// given. Every distance is in POINTS, in page coordinates (top-left origin, Y down), the rendered model's space.
///
/// This is a layout-layer result. The rendered model gets only the <see cref="GlyphRuns"/>; the rest is for the
/// caller (and, later, for line breaking and page layout) and never enters a RenderedDocument.
///
/// THE LINE BOX is made of font metrics, never of the ink of the glyphs that happen to be on the line:
/// <code>
///     Top ─────────────────────────  the top of the line box (as given by the caller)
///        ↓ Ascent                     the largest ascent among the participating fonts
///     Baseline ────────────────────  where the glyphs sit: Top + Ascent
///        ↓ Descent                    the largest descent among the participating fonts
///     Bottom ──────────────────────  Top + Height, Height = Ascent + Descent
///
///     LineGap                         the largest line gap among the participating fonts: recommended extra space
///                                     BELOW this line before the next one. Not part of the line box.
/// </code>
/// Participating fonts: the style's primary font, always - so that an empty line has a height and the box never
/// shrinks below the style's font - plus every font a run on the line actually uses (a fallback font that is taller
/// than the primary makes the whole line taller, not just its own run). All runs share the one baseline.
/// </summary>
public sealed class LaidOutLine
{
    internal LaidOutLine(
        string sourceText,
        int sourceStart,
        int sourceLength,
        int separatorLength,
        bool isRightToLeft,
        LineArea area,
        double left,
        double width,
        double ascent,
        double descent,
        double lineGap,
        ImmutableArray<DrawGlyphRun> glyphRuns)
    {
        SourceText = sourceText;
        SourceStart = sourceStart;
        SourceLength = sourceLength;
        SeparatorLength = separatorLength;
        IsRightToLeft = isRightToLeft;
        Area = area;
        Left = left;
        Width = width;
        Ascent = ascent;
        Descent = descent;
        LineGap = lineGap;
        GlyphRuns = glyphRuns;
    }

    // ---- source

    /// <summary>The original logical string, the same instance the caller passed; every run refers to it.</summary>
    public string SourceText { get; }

    /// <summary>The range the caller asked for, as absolute UTF-16 indices into <see cref="SourceText"/>. Never renumbered.</summary>
    public int SourceStart { get; }

    public int SourceLength { get; }

    public int SourceEnd => SourceStart + SourceLength;

    /// <summary>
    /// How many code units at the END of the range are the structural hard break that ends the line: (part of) the
    /// paragraph separator - LF, CR, CR LF, NEL, U+2029 or U+001C..U+001E - or U+2028 LINE SEPARATOR. They belong to
    /// the line's source range and are not drawn: no glyph run covers them. 0 when the range ends with ordinary text.
    /// </summary>
    public int SeparatorLength { get; }

    /// <summary>The range that was actually shaped: the source range without its trailing hard break.</summary>
    public int ContentLength => SourceLength - SeparatorLength;

    /// <summary>The resolved base direction of the paragraph the line belongs to (matters when the style said Auto). Information: it does not decide the alignment.</summary>
    public bool IsRightToLeft { get; }

    // ---- geometry, points, page coordinates

    /// <summary>The space the line was given.</summary>
    public LineArea Area { get; }

    /// <summary>Where the line's content starts: the left end of the first run. Alignment has been applied; with overflow it can lie left of <see cref="Area"/>.</summary>
    public double Left { get; }

    /// <summary>Where the line's content ends: <see cref="Left"/> + <see cref="Width"/>.</summary>
    public double Right => Left + Width;

    /// <summary>The real width of the line: the sum of its runs' advance widths. Never reduced to fit; see <see cref="Overflow"/>.</summary>
    public double Width { get; }

    /// <summary>Top of the line box, as given.</summary>
    public double Top => Area.Top;

    /// <summary>Distance from <see cref="Top"/> to the baseline: the largest ascent of the participating fonts.</summary>
    public double Ascent { get; }

    /// <summary>Distance from the baseline down to <see cref="Bottom"/>: the largest descent of the participating fonts.</summary>
    public double Descent { get; }

    /// <summary>Recommended extra space below the line before the next one (the largest line gap of the participating fonts). Not part of <see cref="Height"/>.</summary>
    public double LineGap { get; }

    /// <summary>The baseline every run of the line sits on: <see cref="Top"/> + <see cref="Ascent"/>.</summary>
    public double Baseline => Top + Ascent;

    /// <summary>Height of the line box: <see cref="Ascent"/> + <see cref="Descent"/>.</summary>
    public double Height => Ascent + Descent;

    public double Bottom => Top + Height;

    // ---- overflow

    /// <summary>True when the line is wider than the width it was given. The line is still laid out in full, at its real width.</summary>
    public bool Overflows => Width > Area.Width;

    /// <summary>By how many points the line exceeds the width it was given; 0 when it fits.</summary>
    public double Overflow => Math.Max(0, Width - Area.Width);

    // ---- output

    /// <summary>
    /// The finished text, in PAGE order (left to right) with final glyph positions - what goes into a RenderedPage.
    /// Runs share <see cref="SourceText"/> and address it with absolute indices; their logical order is their
    /// <see cref="DrawGlyphRun.SourceStart"/> order, which is not the array order when directions mix.
    /// </summary>
    public ImmutableArray<DrawGlyphRun> GlyphRuns { get; }
}
