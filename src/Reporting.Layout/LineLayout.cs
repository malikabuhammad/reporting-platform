using System.Collections.Immutable;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.LineBreaking;
using Reporting.Text.Shaping;

namespace Reporting.Layout;

/// <summary>
/// The space a line is given, in points, in page coordinates (top-left origin, Y down): the left edge and width of
/// the area the line is aligned in, and the top of its line box. No height: how tall the line is follows from the
/// fonts (<see cref="LaidOutLine"/>).
/// </summary>
public readonly record struct LineArea(double Left, double Top, double Width);

/// <summary>
/// Static layout of ONE line of text whose range the caller has already chosen (ticket LAY-1):
/// <code>
///     caller-selected logical range [start, start + length) of the original string
///        ↓  BiDi resolution of the whole text (UAX #9), then the line's visual runs, left to right
///        ↓  itemisation of each run by script / font / language (ADR-012)
///        ↓  shaping of each item by the injected ITextShaper
///        ↓  line box from font metrics, alignment inside the given width, pen walked once per run
///     DrawGlyphRun commands at final positions in points  (+ the line's geometry, see LaidOutLine)
/// </code>
///
/// IT DOES NOT BREAK LINES. It never decides where a line ends: no wrapping, no measuring "until the width is full",
/// no word breaking, no hyphenation. The caller gives the range - in production <see cref="LineBreaker"/>, which
/// chooses ranges by width and legal break opportunities (ticket LB-1); a range that crosses a paragraph separator or
/// contains a hard line break before its end is refused, because that is more than one line. A line wider than its
/// area is laid out at its real width and reported as overflowing - not wrapped, cut, scaled or clipped.
///
/// IT KNOWS NO REPORT. No component, page, margin or millimetre: the caller says where the line goes, in points.
/// The report engine that reads a ReportDefinition sits above this class (a later ticket).
///
/// SEPARATORS AND CONTROLS. Two rules exist, both stated here rather than hidden in the shaper, and the characters
/// they concern come from the two Unicode algorithms, not from a list of our own:
///   - a STRUCTURAL HARD BREAK at the end of the range is accepted and NOT drawn (fonts have no glyph for most of
///     them - a visible box), while its indices stay part of the line's source range
///     (<see cref="LaidOutLine.SeparatorLength"/>). A hard break is what UAX #14 calls mandatory - BK (VT, FF, LS,
///     PS), CR, LF, NL and the sequence CR LF, from <see cref="LineBreakResolver"/> - or the separator that ends a
///     UAX #9 paragraph (the same characters plus U+001C..U+001E, which are paragraph separators to BiDi only).
///     ONE such break may end a line; one anywhere else in the range is refused, because the caller then supplied
///     more than one line;
///   - TAB (U+0009) is refused: tab stops are not defined yet, and shaping it would draw a box.
///   Every other character - including other control characters - is shaped as it is, with whatever glyph the font
///   has for it. Nothing is discarded silently; a complete control-character policy is deliberately not part of this
///   ticket.
///
/// Instances hold only the shaper; <see cref="LayoutLine"/> may be called concurrently provided the shaper allows
/// concurrent calls (the ITextShaper contract asks for it and HarfBuzzTextShaper provides it). Each call resolves
/// BiDi and itemises the whole text: a caller laying out many lines of one text repeats that work, which LB-1, the
/// first such caller, will hoist.
/// </summary>
public sealed class LineLayout
{
    private const char Tab = (char)0x09;

    private readonly ITextShaper _shaper;

    /// <param name="shaper">Shapes the items and reports font metrics. Not owned: the caller disposes it after the last call.</param>
    public LineLayout(ITextShaper shaper)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _shaper = shaper;
    }

    /// <summary>Lays out the line [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) of <paramref name="text"/> in <paramref name="area"/>.</summary>
    /// <exception cref="ArgumentException">The range is not one line: outside the text, splitting a surrogate pair, crossing a paragraph separator, or containing a hard break before its end.</exception>
    /// <exception cref="NotSupportedException">The range contains a TAB.</exception>
    public LaidOutLine LayoutLine(string text, int start, int length, LineStyle style, LineArea area)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > text.Length - start) throw new ArgumentOutOfRangeException(nameof(length), "The range extends beyond the text.");
        if (SplitsSurrogatePair(text, start) || SplitsSurrogatePair(text, start + length))
        {
            throw new ArgumentException("The range starts or ends in the middle of a surrogate pair. Lines are made of whole characters.", nameof(start));
        }

        if (!double.IsFinite(area.Left) || !double.IsFinite(area.Top)) throw new ArgumentOutOfRangeException(nameof(area), area, "The line area's position must be finite.");
        if (!double.IsFinite(area.Width) || area.Width < 0) throw new ArgumentOutOfRangeException(nameof(area), area, "The line area's width must be finite and not negative.");

        // 1. BiDi over the WHOLE text - the rules look at context outside the line - then the paragraph the range is in.
        var bidi = BidiResolver.Resolve(text, style.Direction);
        var paragraph = bidi.GetParagraphAt(start);
        var end = start + length;
        if (end > paragraph.End)
        {
            throw new ArgumentException(
                $"The range [{start}, {end}) crosses the end of its paragraph at {paragraph.End}. A line never spans a paragraph " +
                "separator: this lays out one line whose range the caller has chosen, and choosing lines is line breaking (LB-1).",
                nameof(length));
        }

        // 2. A structural hard break at the END of the range is structure, not text to draw. Two Unicode algorithms
        //    know such breaks: UAX #9 ends the paragraph at its separator (BidiParagraph.SeparatorLength), UAX #14 ends
        //    a line at BK, CR, LF, NL or CR LF (LineBreakResolver). Whatever part of the one break that ends the line
        //    lies inside the range stays in the line's source range and is left out of shaping; a further hard break
        //    in what remains means the caller supplied more than one line.
        var separatorStart = paragraph.End - paragraph.SeparatorLength;
        var contentEnd = Math.Max(start, Math.Min(end, separatorStart));
        contentEnd = ContentEnd(text, start, contentEnd, separatorFollows: contentEnd < end);
        RejectTabs(text, start, contentEnd);

        // 3. Visual runs, left to right -> items in LOGICAL order inside each run -> one shaped run per item.
        var itemizer = new TextItemizer(text, style.Fonts);
        var shaped = ShapeLine(bidi, itemizer, start, contentEnd - start, style.FontSize);

        // 4. The line box: the largest metrics among the participating fonts - the primary font always, plus every
        //    font used on the line. Font metrics, never the ink of the glyphs present (see LaidOutLine).
        var metrics = LineMetrics.Of(_shaper.GetFontMetrics(style.Fonts.Fonts[0]), style.FontSize);
        var width = 0.0;
        foreach (var run in shaped)
        {
            metrics = metrics.Max(LineMetrics.Of(_shaper.GetFontMetrics(run.Font), style.FontSize));
            width += run.AdvanceWidth;
        }

        // 5. Physical alignment inside the given width. A line wider than its area keeps the same rule, so it overflows
        //    on the side the alignment implies (both sides when centred); it is never wrapped, cut or scaled.
        var left = area.Left + (area.Width - width) * style.Alignment switch
        {
            LineAlignment.Left => 0,
            LineAlignment.Center => 0.5,
            LineAlignment.Right => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(style), style.Alignment, "Unknown alignment."),
        };
        var baseline = area.Top + metrics.Ascent;

        // 6. Emission: each run at the pen position on the shared baseline, glyphs at final positions in points.
        var runs = ImmutableArray.CreateBuilder<DrawGlyphRun>(shaped.Count);
        var x = left;
        foreach (var run in shaped)
        {
            // A shaped run without glyphs draws nothing (the rendered model refuses it); it has no width either.
            if (run.GlyphCount > 0)
            {
                runs.Add(GlyphRunConversion.ToDrawGlyphRun(run, FontResourceId.Parse(run.Font.Id), x, baseline, style.Color));
            }

            x += run.AdvanceWidth;
        }

        return new LaidOutLine(text, start, length, end - contentEnd, paragraph.IsRightToLeft, area, left, width, metrics.Ascent, metrics.Descent, metrics.LineGap, runs.DrainToImmutable());
    }

    /// <summary>
    /// The shaped runs of the line [start, start + length) in PAGE order: the visual BidiRuns left to right, each run's
    /// items shaped one by one. Inside a right-to-left run the first item in reading order is the RIGHTMOST one on
    /// the page, so its items are placed in reverse. Nothing else is reversed: the glyphs inside a shaped run are
    /// already in visual order. This is the one measuring and shaping path: <see cref="LineBreaker"/> measures
    /// candidate lines with it, so a line that fits there fits here.
    /// </summary>
    internal List<ShapedRun> ShapeLine(BidiResult bidi, TextItemizer itemizer, int start, int length, double fontSize)
    {
        var shaped = new List<ShapedRun>();
        foreach (var run in bidi.GetVisualRuns(start, length))
        {
            var first = shaped.Count;
            foreach (var item in itemizer.Itemize(run))
            {
                shaped.Add(_shaper.Shape(item.ToShapingRequest(fontSize)));
            }

            if (run.IsRightToLeft) shaped.Reverse(first, shaped.Count - first);
        }

        return shaped;
    }

    /// <summary>The width, in points, that <see cref="LayoutLine"/> would give the line [start, start + length): the sum of its runs' advance widths.</summary>
    internal double MeasureWidth(BidiResult bidi, TextItemizer itemizer, int start, int length, double fontSize)
    {
        var width = 0.0;
        foreach (var run in ShapeLine(bidi, itemizer, start, length, fontSize)) width += run.AdvanceWidth;
        return width;
    }

    /// <summary>
    /// The end of the drawable content of [<paramref name="start"/>, <paramref name="end"/>), by UAX #14's mandatory
    /// breaks: a hard break that ends exactly at <paramref name="end"/> is left out - unless a paragraph separator was
    /// already removed after it, which makes it a second break; a hard break anywhere before is refused.
    /// </summary>
    private static int ContentEnd(string text, int start, int end, bool separatorFollows)
    {
        foreach (var opportunity in LineBreakResolver.Resolve(text, start, end - start).Opportunities)
        {
            if (!opportunity.IsHardBreak) continue;

            var breakStart = opportunity.Index - opportunity.HardBreakLength;
            if (opportunity.Index < end || separatorFollows)
            {
                throw new ArgumentException(
                    $"The range contains a hard line break (U+{(int)text[breakStart]:X4}) at index {breakStart}, before its end: that is more than one line. " +
                    "A line may end with one structural break; choosing lines is the LineBreaker's job.",
                    "length");
            }

            return breakStart;
        }

        return end;
    }

    internal static void RejectTabs(string text, int start, int end)
    {
        var tab = text.AsSpan(start, end - start).IndexOf(Tab);
        if (tab >= 0)
        {
            throw new NotSupportedException(
                $"The range contains a TAB (U+0009) at index {start + tab}. Tab stops are not defined yet, and shaping a tab would draw " +
                "the font's missing glyph; tabs are deferred to a ticket of their own (see docs/text-layout.md, stage 6).");
        }
    }

    internal static bool SplitsSurrogatePair(string text, int index) =>
        index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);

    /// <summary>Vertical metrics of a font at the line's size, in points. One conversion for all three: units × size / unitsPerEm.</summary>
    private readonly record struct LineMetrics(double Ascent, double Descent, double LineGap)
    {
        public static LineMetrics Of(FontMetrics metrics, double fontSize) =>
            new(metrics.ToPoints(metrics.Ascent, fontSize), metrics.ToPoints(metrics.Descent, fontSize), metrics.ToPoints(metrics.LineGap, fontSize));

        public LineMetrics Max(LineMetrics other) =>
            new(Math.Max(Ascent, other.Ascent), Math.Max(Descent, other.Descent), Math.Max(LineGap, other.LineGap));
    }
}
