using System.Collections.Immutable;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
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
/// no word breaking, no hyphenation, no mandatory breaks inside a paragraph. The caller gives the range; a range that
/// crosses a paragraph separator is refused, because that is two lines, and choosing lines is line breaking
/// (ticket LB-1). A line wider than its area is laid out at its real width and reported as overflowing - not wrapped,
/// cut, scaled or clipped.
///
/// IT KNOWS NO REPORT. No component, page, margin or millimetre: the caller says where the line goes, in points.
/// The report engine that reads a ReportDefinition sits above this class (a later ticket).
///
/// SEPARATORS AND CONTROLS. Two rules exist so far, both stated here rather than hidden in the shaper:
///   - a STRUCTURAL HARD BREAK at the end of the range - the paragraph separator (Bidi_Class B: LF, CR, CR LF, NEL,
///     U+2029, U+001C..U+001E) or U+2028 LINE SEPARATOR - is accepted and NOT drawn (fonts have no glyph for most of
///     them - a visible box), while its indices stay part of the line's source range
///     (<see cref="LaidOutLine.SeparatorLength"/>). ONE such break may end a line; one anywhere else in the range is
///     refused, because the caller then supplied more than one line. U+2028 is the one hard break BiDi does not know
///     (it is whitespace there, inside a paragraph): its rule here is a minimal compatibility rule, not UAX #14 - LB-1
///     becomes the authoritative source of mandatory-break classification;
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
    private const char LineSeparator = (char)0x2028;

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

        // 2. A structural hard break at the END of the range is structure, not text to draw: whatever part of the
        //    paragraph separator lies inside the range, or one trailing U+2028 LINE SEPARATOR (which BiDi treats as
        //    whitespace), stays in the line's source range and is left out of shaping. What remains must contain no
        //    further hard break: that would be more than one line.
        var separatorStart = paragraph.End - paragraph.SeparatorLength;
        var contentEnd = Math.Max(start, Math.Min(end, separatorStart));
        if (contentEnd == end && contentEnd > start && text[contentEnd - 1] == LineSeparator) contentEnd--;
        RejectHardBreaks(text, start, contentEnd);
        RejectTabs(text, start, contentEnd);

        // 3. Visual runs, left to right -> items in LOGICAL order inside each run -> one shaped run per item. Inside a
        //    right-to-left run the first item in reading order is the RIGHTMOST one on the page, so its items are
        //    placed in reverse. Nothing else is reversed: the glyphs inside a shaped run are already in visual order.
        var itemizer = new TextItemizer(text, style.Fonts);
        var shaped = new List<ShapedRun>();
        foreach (var run in bidi.GetVisualRuns(start, contentEnd - start))
        {
            var first = shaped.Count;
            foreach (var item in itemizer.Itemize(run))
            {
                shaped.Add(_shaper.Shape(item.ToShapingRequest(style.FontSize)));
            }

            if (run.IsRightToLeft) shaped.Reverse(first, shaped.Count - first);
        }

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

    private static void RejectHardBreaks(string text, int start, int end)
    {
        var hardBreak = text.AsSpan(start, end - start).IndexOf(LineSeparator);
        if (hardBreak >= 0)
        {
            throw new ArgumentException(
                $"The range contains a hard line break (U+2028 LINE SEPARATOR) at index {start + hardBreak}, before its end: that is more than " +
                "one line. A line may end with one structural break; choosing lines is line breaking (LB-1).",
                "length");
        }
    }

    private static void RejectTabs(string text, int start, int end)
    {
        var tab = text.AsSpan(start, end - start).IndexOf(Tab);
        if (tab >= 0)
        {
            throw new NotSupportedException(
                $"The range contains a TAB (U+0009) at index {start + tab}. Tab stops are not defined yet, and shaping a tab would draw " +
                "the font's missing glyph; tabs are deferred to a ticket of their own (see docs/text-layout.md, stage 6).");
        }
    }

    private static bool SplitsSurrogatePair(string text, int index) =>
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
