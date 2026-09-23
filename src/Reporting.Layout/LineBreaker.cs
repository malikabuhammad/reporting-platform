using System.Collections.Immutable;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.LineBreaking;
using Reporting.Text.Shaping;

namespace Reporting.Layout;

/// <summary>Why a line ends where it ends.</summary>
public enum BreakKind
{
    /// <summary>At an allowed UAX #14 break opportunity, chosen because the next one would not have fitted the width.</summary>
    Wrap,

    /// <summary>
    /// At a SOFT HYPHEN (<see cref="LineBreakKind.ConditionalHyphen"/>), with its conditional-break presentation applied
    /// and measured. NOT PRODUCED IN LB-1: the default width selection does not take conditional breaks, because no
    /// presentation policy exists yet (a hyphen whose shape depends on language and script, a spelling change, or
    /// nothing - UAX #14 section 5.4) and a line cannot be measured without it. Kept distinct from <see cref="Wrap"/>
    /// for that future capability; the opportunities themselves stay visible in <see cref="LineBreakResult"/>.
    /// </summary>
    ConditionalHyphen,

    /// <summary>At a structural break: a UAX #14 hard line break (BK, CR, LF, NL, CR LF) or the separator that ends a UAX #9 paragraph.</summary>
    Mandatory,

    /// <summary>At the end of the range.</summary>
    EndOfText,
}

/// <summary>
/// One line chosen by <see cref="LineBreaker"/>: a LOGICAL source range, in absolute UTF-16 indices, that
/// <see cref="LineLayout.LayoutLine"/> accepts as it is. A line breaker selects ranges; it positions nothing.
/// </summary>
/// <param name="Start">Absolute UTF-16 index into the original string.</param>
/// <param name="Length">Number of UTF-16 code units, including the structural break that ends the line, if one does.</param>
/// <param name="BreakKind">Why the line ends here.</param>
/// <param name="IsOverflowing">
/// True when even the smallest supported legal line was wider than the available width: the line is that segment and
/// will overflow. It was not broken at a prohibited boundary and it was not cut; a conditional break (soft hyphen)
/// inside it was legal but not supported for selection in LB-1.
/// </param>
public readonly record struct BrokenLine(int Start, int Length, BreakKind BreakKind, bool IsOverflowing)
{
    public int End => Start + Length;
}

/// <summary>
/// Width-constrained line selection (ticket LB-1, layer B): given a logical range of text and an available width,
/// chooses where each line ends, using only LEGAL boundaries and REAL shaped widths:
/// <code>
///     logical text  ─►  UAX #14 break opportunities (LineBreakResolver, Reporting.Text)
///                   ─►  for each line: the furthest SUPPORTED opportunity whose complete line can be measured and fits
///                   ─►  BrokenLine ranges, which LineLayout.LayoutLine lays out one by one
/// </code>
///
/// Unicode line-break LEGALITY (layer A) and the visual PRESENTATION of a taken break are separate concerns. A break is
/// SUPPORTED when its line's complete visual presentation is known and can be measured; in LB-1 that is every
/// opportunity except a conditional break (below).
///
/// THE RULE, per line (from the current position):
///   1. the candidates are the supported break opportunities ahead, in order, up to and including the first mandatory
///      one - a hard line break (BK, CR, LF, NL, CR LF) or the end of the UAX #9 paragraph or of the range;
///   2. each candidate line is measured with the production pipeline - BiDi visual runs, itemisation, shaping - the
///      same code that will render it, so a line that fits here fits there. Candidates are measured in increasing
///      order and the walk stops at the first that does not fit (a longer candidate is never narrower: advances are
///      not negative);
///   3. the furthest candidate that fits ends the line; a mandatory break ends it as soon as it is reached;
///   4. if not even the first candidate fits, the line IS that first candidate - the smallest supported legal segment - and is
///      reported as overflowing. Nothing is broken at a prohibited boundary, nothing is cut, no emergency
///      character-by-character breaking exists (a later, explicit tailoring may add it).
///
/// WIDTH is the shaped advance width of the candidate range without its trailing structural break and without its
/// TRAILING WHITESPACE, which hangs - Reporting's layout policy (ADR-014), informed by Unicode line-layout guidance
/// (UAX #14 notes that spaces at the end of a line are ordinarily not measured for fit; line fitting itself is
/// higher-level layout, not something UAX #14 prescribes). UAX #9 rule L1 defines which characters those are
/// (<see cref="Text.Bidi.BidiResult.GetTrailingWhitespaceStart"/>). They stay in the line's range and their glyphs and
/// advances are emitted; nothing is trimmed, collapsed or normalised. Every other character -
/// leading spaces included - counts. Widths are what LAY-1 renders, not estimates from character counts.
///
/// SOFT HYPHEN (V1 policy, a known capability limitation - not a conformance failure). A break after U+00AD is legal
/// and layer A reports it (<see cref="LineBreakKind.ConditionalHyphen"/>), but it is NOT a candidate here. Taking it may
/// need a presentation that is not in the source - a hyphen whose shape depends on language and script, a spelling
/// change, or nothing - and shaping source[..SHY] does not produce one: HarfBuzz shapes the characters it is given, and
/// SHY, a default-ignorable format character, comes out as an invisible zero-advance glyph. Measuring that would claim
/// a fit that is not known, so the line runs on to the next supported break, or overflows if there is none; it is
/// never broken anywhere illegal instead. When the break is not taken SHY stays invisible and adds no width.
///
/// PARAGRAPHS. The range may span several UAX #9 paragraphs; a line never crosses one. Where the two Unicode
/// algorithms disagree - U+001C..U+001E end a paragraph to UAX #9 but are class CM to UAX #14 - the paragraph wins.
/// A hard break that ends the range does not start a further empty line; an empty range is one empty line.
///
/// LINE BREAKING IS LOGICAL. Ranges are chosen on the logical text; BiDi reordering happens per chosen line, inside
/// <see cref="LineLayout"/>. Nothing here is reordered or reversed.
///
/// COST. Every candidate of a line is shaped from the line's start, so a line with m candidates and L characters costs
/// O(m × L) shaping - bounded by the candidates that fit plus one, never by the paragraph; BiDi and itemisation of the
/// text are done once per call. Reuse of shaping ACROSS candidates is a later optimisation (UnsafeToBreak is its hint).
/// TAB is rejected, as in <see cref="LineLayout"/>.
/// </summary>
public sealed class LineBreaker
{
    private readonly LineLayout _layout;

    /// <param name="shaper">Measures the candidate lines. Not owned: the caller disposes it after the last call.</param>
    public LineBreaker(ITextShaper shaper)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _layout = new LineLayout(shaper);
    }

    /// <summary>
    /// Breaks [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) of <paramref name="text"/> into
    /// lines that fit <paramref name="width"/> points where a legal break allows it. The lines tile the range exactly, in
    /// logical order.
    /// </summary>
    /// <exception cref="NotSupportedException">The range contains a TAB.</exception>
    public ImmutableArray<BrokenLine> BreakLines(string text, int start, int length, LineStyle style, double width)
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

        if (!double.IsFinite(width) || width < 0) throw new ArgumentOutOfRangeException(nameof(width), width, "The available width must be finite and not negative.");

        var end = start + length;
        LineLayout.RejectTabs(text, start, end);
        if (length == 0) return [new BrokenLine(start, 0, BreakKind.EndOfText, false)];

        // Once per call: the paragraph structure and levels (UAX #9), the per-text itemisation analysis, and every
        // legal break opportunity of the range (UAX #14).
        var analysis = new TextAnalysis(text, style);
        var opportunities = LineBreakResolver.Resolve(text, start, length).Opportunities;

        var lines = ImmutableArray.CreateBuilder<BrokenLine>();
        for (var position = start; position < end;)
        {
            var line = SelectLine(analysis, opportunities, end, position, width).Line;
            lines.Add(line);
            position = line.End;
        }

        return lines.DrainToImmutable();
    }

    /// <summary>
    /// The rule above, for the ONE line that starts at <paramref name="position"/> (&lt; <paramref name="end"/>): the chosen
    /// range, the length of the structural break that ends it, and the chosen candidate's shaping - which the caller
    /// places as it is (<see cref="TextBoxLayout"/>), so the glyphs a line was measured with are the glyphs it is drawn
    /// with and nothing is shaped twice.
    /// </summary>
    internal SelectedLine SelectLine(TextAnalysis analysis, ImmutableArray<LineBreakOpportunity> opportunities, int end, int position, double width)
    {
        var paragraph = analysis.Bidi.GetParagraphAt(position);
        var paragraphEnd = Math.Min(paragraph.End, end);
        var cursor = FirstAfter(opportunities, position);

        SelectedLine? chosen = null;
        foreach (var candidate in Candidates(opportunities, cursor, position, paragraph, paragraphEnd, end))
        {
            var shaped = _layout.ShapeLine(analysis, position, candidate.End - candidate.StructuralLength - position);
            if (shaped.Width <= width)
            {
                chosen = new SelectedLine(new BrokenLine(position, candidate.End - position, candidate.Kind, false), candidate.StructuralLength, shaped);
                if (candidate.IsFinal) break;
                continue;
            }

            // Too wide. Keep the furthest that fitted; if nothing fitted, the smallest legal segment overflows.
            chosen ??= new SelectedLine(new BrokenLine(position, candidate.End - position, candidate.Kind, true), candidate.StructuralLength, shaped);
            break;
        }

        return chosen!;
    }

    /// <summary>Index of the first opportunity whose boundary lies after <paramref name="position"/> (binary search: they are in increasing order).</summary>
    private static int FirstAfter(ImmutableArray<LineBreakOpportunity> opportunities, int position)
    {
        int low = 0, high = opportunities.Length;
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (opportunities[middle].Index <= position) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>
    /// The places the line starting at <paramref name="position"/> may end, in order: every SUPPORTED UAX #14 opportunity
    /// (all but conditional breaks) up to and including the first hard break, bounded by the end of the paragraph -
    /// which is a candidate itself even when UAX #14 sees no break there (U+001C..U+001E).
    /// </summary>
    private static IEnumerable<Candidate> Candidates(ImmutableArray<LineBreakOpportunity> opportunities, int cursor, int position, BidiParagraph paragraph, int paragraphEnd, int end)
    {
        var separatorLength = paragraph.End <= end ? paragraph.SeparatorLength : 0; // the paragraph's separator lies inside the range
        for (var i = cursor; i < opportunities.Length; i++)
        {
            var opportunity = opportunities[i];
            if (opportunity.Index > paragraphEnd) break;

            // V1 policy: a conditional break is legal but NOT SUPPORTED for selection - its presentation (a hyphen, a
            // spelling change, or nothing) does not exist yet, so its line cannot be measured completely. Skip it. A
            // paragraph end right after a soft hyphen (SHY + U+001C..U+001E) still ends the line: the paragraph-end
            // candidate after the loop covers it.
            if (opportunity.Kind == LineBreakKind.ConditionalHyphen) continue;

            var atParagraphEnd = opportunity.Index == paragraphEnd;
            var structural = Math.Max(opportunity.HardBreakLength, atParagraphEnd ? separatorLength : 0);
            var kind = structural > 0 ? BreakKind.Mandatory : atParagraphEnd && paragraphEnd == end ? BreakKind.EndOfText : BreakKind.Wrap;
            yield return new Candidate(opportunity.Index, Math.Min(structural, opportunity.Index - position), kind, opportunity.IsHardBreak || atParagraphEnd);
            if (opportunity.IsHardBreak || atParagraphEnd) yield break;
        }

        // No opportunity at the paragraph end: the paragraph separator ends the line anyway.
        yield return new Candidate(paragraphEnd, Math.Min(separatorLength, paragraphEnd - position), BreakKind.Mandatory, true);
    }

    /// <param name="End">Where the candidate line ends (the start of the next one).</param>
    /// <param name="StructuralLength">UTF-16 units of the structural break at its end, left out of the measurement.</param>
    /// <param name="IsFinal">A line cannot extend past this candidate.</param>
    private readonly record struct Candidate(int End, int StructuralLength, BreakKind Kind, bool IsFinal);
}

/// <summary>A line chosen by <see cref="LineBreaker.SelectLine"/>: its range, the structural break at its end (UTF-16 units), and its shaping.</summary>
internal sealed record SelectedLine(BrokenLine Line, int SeparatorLength, ShapedLine Shaped);
