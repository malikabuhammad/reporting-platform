using System.Collections.Immutable;
using Reporting.Text.LineBreaking;
using Reporting.Text.Shaping;

namespace Reporting.Layout;

/// <summary>
/// Multi-line text layout (ticket LAY-2): a logical range of text, a style and an area become a block of laid-out
/// lines, stacked vertically, each carrying its final DrawGlyphRuns in points. It connects the two existing layers and
/// adds only what belongs to a block - the loop and the vertical stacking:
/// <code>
///     the range [start, start + length) of the original string
///        ↓  once per text: BiDi (UAX #9), itemisation analysis (ADR-012), break opportunities (UAX #14)
///        ↓  per line:  LineBreaker.SelectLine  - the furthest supported legal break whose line fits, measured by shaping
///        ↓             LineLayout.Place        - line box, alignment, the SAME shaped runs emitted as DrawGlyphRuns
///        ↓             next line's top = this line's Bottom + LineGap
///     LaidOutTextBlock (lines in logical order, top to bottom)
/// </code>
///
/// It is NOT pagination: it never decides that text continues elsewhere, never splits a block, knows no page, band,
/// widow or orphan. It reports the block's height; what happens when that exceeds some box is a later ticket (PAG-1).
/// It knows no report either: no component, no millimetre, no schema - the caller gives points.
///
/// Every rule of the layers below holds unchanged: lines are chosen on the LOGICAL text and every index is an absolute
/// UTF-16 index into the original string, which is never copied, trimmed or reordered; a paragraph separator or hard
/// line break ends a line and is not drawn; unbreakable content overflows instead of being broken illegally; a break
/// after a SOFT HYPHEN is not taken (ADR-013 section 7); trailing whitespace hangs (ADR-014); TAB is refused.
///
/// Instances hold only the shaper; calls may run concurrently provided the shaper allows concurrent calls.
/// </summary>
public sealed class TextBoxLayout
{
    private readonly LineBreaker _breaker;
    private readonly LineLayout _layout;

    /// <param name="shaper">Measures and shapes the lines. Not owned: the caller disposes it after the last call.</param>
    public TextBoxLayout(ITextShaper shaper)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _breaker = new LineBreaker(shaper);
        _layout = new LineLayout(shaper);
    }

    /// <summary>
    /// Lays out [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) of <paramref name="text"/>
    /// as lines of at most <paramref name="area"/>'s width (where a legal break allows it), the first line box starting at
    /// the area's top.
    /// </summary>
    /// <param name="area">
    /// The box's left edge, top and AVAILABLE WIDTH, in points, page coordinates (top-left origin, Y down). No height:
    /// the block is as tall as its lines.
    /// </param>
    /// <exception cref="NotSupportedException">The range contains a TAB.</exception>
    public LaidOutTextBlock LayoutTextBox(string text, int start, int length, LineStyle style, LineArea area)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > text.Length - start) throw new ArgumentOutOfRangeException(nameof(length), "The range extends beyond the text.");
        if (LineLayout.SplitsSurrogatePair(text, start) || LineLayout.SplitsSurrogatePair(text, start + length))
        {
            throw new ArgumentException("The range starts or ends in the middle of a surrogate pair. Lines are made of whole characters.", nameof(start));
        }

        if (!double.IsFinite(area.Left) || !double.IsFinite(area.Top)) throw new ArgumentOutOfRangeException(nameof(area), area, "The area's position must be finite.");
        if (!double.IsFinite(area.Width) || area.Width < 0) throw new ArgumentOutOfRangeException(nameof(area), area, "The available width must be finite and not negative.");

        var end = start + length;
        LineLayout.RejectTabs(text, start, end);

        var analysis = new TextAnalysis(text, style);
        var lines = ImmutableArray.CreateBuilder<LaidOutLine>();
        var top = area.Top;

        if (length == 0)
        {
            // An empty range is one empty line (as in LineBreaker): it has the primary font's height and a baseline.
            lines.Add(_layout.Place(analysis, _layout.ShapeLine(analysis, start, 0), start, 0, 0, area));
            return new LaidOutTextBlock(text, start, length, area, lines.DrainToImmutable());
        }

        var opportunities = LineBreakResolver.Resolve(text, start, length).Opportunities;
        for (var position = start; position < end;)
        {
            var selected = _breaker.SelectLine(analysis, opportunities, end, position, area.Width);
            var line = _layout.Place(analysis, selected.Shaped, position, selected.Line.Length, selected.SeparatorLength, area with { Top = top });

            lines.Add(line);
            top = line.Bottom + line.LineGap;
            position = selected.Line.End;
        }

        return new LaidOutTextBlock(text, start, length, area, lines.DrainToImmutable());
    }
}

/// <summary>
/// A block of text after layout: its lines, top to bottom, each a <see cref="LaidOutLine"/> with its own source range,
/// line box, baseline and DrawGlyphRuns at final positions. Points, page coordinates (top-left origin, Y down).
///
/// VERTICAL STACKING ("normal" line spacing, the only one so far): the first line box starts at the area's top; each
/// next one starts at the previous line's <see cref="LaidOutLine.Bottom"/> + its <see cref="LaidOutLine.LineGap"/>, so a
/// line advances by its fonts' ascent + descent + line gap. No line gap is added after the last line.
/// </summary>
public sealed class LaidOutTextBlock
{
    internal LaidOutTextBlock(string sourceText, int sourceStart, int sourceLength, LineArea area, ImmutableArray<LaidOutLine> lines)
    {
        SourceText = sourceText;
        SourceStart = sourceStart;
        SourceLength = sourceLength;
        Area = area;
        Lines = lines;
    }

    /// <summary>The original logical string, the same instance the caller passed.</summary>
    public string SourceText { get; }

    /// <summary>The range that was laid out, as absolute UTF-16 indices. The lines tile it exactly, in logical order.</summary>
    public int SourceStart { get; }

    public int SourceLength { get; }

    public int SourceEnd => SourceStart + SourceLength;

    /// <summary>The area the block was given: left edge, top of the first line box, available width.</summary>
    public LineArea Area { get; }

    /// <summary>The lines, top to bottom. Never empty: empty text is one empty line, and every deliberate empty line is kept.</summary>
    public ImmutableArray<LaidOutLine> Lines { get; }

    /// <summary>Top of the first line box: the area's top.</summary>
    public double Top => Area.Top;

    /// <summary>Bottom of the last line box.</summary>
    public double Bottom => Lines[^1].Bottom;

    /// <summary>From the top of the first line box to the bottom of the last: every line's height, and the line gap between consecutive lines.</summary>
    public double Height => Bottom - Top;

    /// <summary>The widest line's measured width (without hanging trailing whitespace).</summary>
    public double Width => Lines.Max(line => line.Width);

    /// <summary>True when at least one line is wider than the available width (unbreakable content). Nothing was cut.</summary>
    public bool Overflows => Lines.Any(line => line.Overflows);

    /// <summary>The largest horizontal overflow of any line, in points; 0 when every line fits.</summary>
    public double Overflow => Lines.Max(line => line.Overflow);
}
