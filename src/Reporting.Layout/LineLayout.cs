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
///   has for it. BiDi formatting controls (LRE ... PDI) are default-ignorable: the shaper gives them a blank glyph, never
///   .notdef (tested). Nothing is discarded silently; a complete control-character policy is deliberately not part of
///   this ticket.
///
/// TRAILING WHITESPACE HANGS (ADR-014): the line's <see cref="LaidOutLine.Width"/> is measured without it, alignment
/// ignores it, and its glyphs (advance, usually no ink) are emitted beyond the measured content on the paragraph's end side.
///
/// Instances hold only the shaper; <see cref="LayoutLine"/> may be called concurrently provided the shaper allows
/// concurrent calls (the ITextShaper contract asks for it and HarfBuzzTextShaper provides it). Each call resolves
/// BiDi and itemises the whole text, so a caller laying out many lines of one text should use
/// <see cref="TextBoxLayout"/>, which does that once and places every line with the same <see cref="Place"/>.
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
        var analysis = new TextAnalysis(text, style);
        var paragraph = analysis.Bidi.GetParagraphAt(start);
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
        var shaped = ShapeLine(analysis, start, contentEnd - start);

        // 4-6. Line box, alignment, emission.
        return Place(analysis, shaped, start, length, end - contentEnd, area);
    }

    /// <summary>
    /// The one SHAPING AND MEASURING path. The shaped runs of the line content [start, start + length) in PAGE order:
    /// the visual BidiRuns left to right, each run's items shaped one by one. Inside a right-to-left run the first item
    /// in reading order is the RIGHTMOST one on the page, so its items are placed in reverse. Nothing else is reversed:
    /// the glyphs inside a shaped run are already in visual order. <see cref="LineBreaker"/> measures candidate lines
    /// with it and the chosen candidate's result is placed as it is, so a line that fits there fits here.
    ///
    /// SHAPING CONTEXT. A line boundary is not a shaping-context boundary; a level-run boundary is. Every item is shaped
    /// with the original string and its own range (ShapingRequest), its context bounded to its BiDi LEVEL RUN
    /// (<see cref="BidiResult.GetLevelRun"/>) - never a substring, never an inserted character, every index absolute.
    /// UAX #9 section 3.5 applies shaping after rule I2, to the paragraph's level runs, before any line exists, and
    /// limits it to the level run. So the shaper sees the characters beyond the LINE's edges (a line boundary changes no
    /// joining decision: measured with HarfBuzz and Amiri, an Arabic word broken at a ZERO WIDTH SPACE keeps its joined
    /// forms on both lines, where isolated substrings would take final forms and more than twice the width), and never
    /// the characters of a neighbouring level run (an Arabic letter inside an embedding does not join to one outside it,
    /// even though the embedding controls between them are transparent to joining).
    ///
    /// WIDTHS. <see cref="ShapedLine.Width"/> excludes the line's trailing whitespace as UAX #9 rule L1 defines it
    /// (<see cref="BidiResult.GetTrailingWhitespaceStart"/>): those characters are shaped and their glyphs emitted, but hang
    /// (<see cref="ShapedLine.HangingWidth"/>). A glyph hangs when its cluster starts inside the trailing whitespace.
    /// </summary>
    internal ShapedLine ShapeLine(TextAnalysis analysis, int start, int length)
    {
        var shaped = new List<ShapedRun>();
        foreach (var run in analysis.Bidi.GetVisualRuns(start, length))
        {
            var first = shaped.Count;
            foreach (var item in analysis.Itemizer.Itemize(run))
            {
                // Context = the item's level run(s) in the paragraph: it may cross the LINE's edges, never a LEVEL
                // run's. (An item inside a line's trailing whitespace, which rule L1 moved to the paragraph level, can
                // span several paragraph level runs; its context is then from the first one's start to the last one's end.)
                shaped.Add(_shaper.Shape(item.ToShapingRequest(analysis.Style.FontSize) with
                {
                    ContextStart = analysis.Bidi.GetLevelRun(item.Start).Start,
                    ContextEnd = analysis.Bidi.GetLevelRun(item.End - 1).End,
                }));
            }

            if (run.IsRightToLeft) shaped.Reverse(first, shaped.Count - first);
        }

        var trailing = analysis.Bidi.GetTrailingWhitespaceStart(start, length);
        double width = 0, hanging = 0;
        foreach (var run in shaped)
        {
            if (run.End <= trailing)
            {
                width += run.AdvanceWidth;
            }
            else if (run.Start >= trailing)
            {
                hanging += run.AdvanceWidth;
            }
            else
            {
                var hangingUnits = 0;
                foreach (var glyph in run.Glyphs)
                {
                    if (glyph.Cluster >= trailing) hangingUnits += glyph.AdvanceX;
                }

                width += run.ToPoints(run.AdvanceX - hangingUnits);
                hanging += run.ToPoints(hangingUnits);
            }
        }

        return new ShapedLine(shaped, width, hanging);
    }

    /// <summary>
    /// Places a shaped line in its area: the line box from font metrics, physical alignment of the MEASURED width, the
    /// hanging whitespace beyond it on the paragraph's end side, and the DrawGlyphRuns at final positions in points.
    /// </summary>
    internal LaidOutLine Place(TextAnalysis analysis, ShapedLine shaped, int start, int length, int separatorLength, LineArea area)
    {
        var style = analysis.Style;
        var isRightToLeft = analysis.Bidi.GetParagraphAt(start).IsRightToLeft;

        // 4. The line box: the largest metrics among the participating fonts - the primary font always, plus every
        //    font used on the line. Font metrics, never the ink of the glyphs present (see LaidOutLine).
        var metrics = LineMetrics.Of(_shaper.GetFontMetrics(style.Fonts.Fonts[0]), style.FontSize);
        foreach (var run in shaped.Runs)
        {
            metrics = metrics.Max(LineMetrics.Of(_shaper.GetFontMetrics(run.Font), style.FontSize));
        }

        // 5. Physical alignment of the measured width inside the given width. A line wider than its area keeps the same
        //    rule, so it overflows on the side the alignment implies (both sides when centred); it is never wrapped, cut
        //    or scaled. Trailing whitespace hangs outside the measured width: after rule L1 it sits at the paragraph's
        //    END edge of the line - the right for a left-to-right paragraph, the LEFT for a right-to-left one.
        var left = area.Left + (area.Width - shaped.Width) * style.Alignment switch
        {
            LineAlignment.Left => 0,
            LineAlignment.Center => 0.5,
            LineAlignment.Right => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(analysis), style.Alignment, "Unknown alignment."),
        };
        var baseline = area.Top + metrics.Ascent;

        // 6. Emission: each run at the pen position on the shared baseline, glyphs at final positions in points.
        var runs = ImmutableArray.CreateBuilder<DrawGlyphRun>(shaped.Runs.Count);
        var x = isRightToLeft ? left - shaped.HangingWidth : left;
        foreach (var run in shaped.Runs)
        {
            // A shaped run without glyphs draws nothing (the rendered model refuses it); it has no width either.
            if (run.GlyphCount > 0)
            {
                runs.Add(GlyphRunConversion.ToDrawGlyphRun(run, FontResourceId.Parse(run.Font.Id), x, baseline, style.Color));
            }

            x += run.AdvanceWidth;
        }

        return new LaidOutLine(
            analysis.Text, start, length, separatorLength, isRightToLeft, area, left, shaped.Width, shaped.HangingWidth,
            metrics.Ascent, metrics.Descent, metrics.LineGap, runs.DrainToImmutable());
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
