namespace Reporting.Text.Bidi;

/// <summary>How the base direction of each paragraph is chosen.</summary>
public enum ParagraphDirection
{
    /// <summary>Paragraph embedding level 0, regardless of content (UAX #9 HL1).</summary>
    LeftToRight,

    /// <summary>Paragraph embedding level 1, regardless of content (UAX #9 HL1).</summary>
    RightToLeft,

    /// <summary>UAX #9 rules P2 and P3: the first strong character decides; left-to-right if there is none.</summary>
    Auto,
}

/// <summary>
/// One paragraph of the resolved text. Positions are UTF-16 indices into <see cref="BidiResult.Text"/>.
/// The paragraph separator that ends a paragraph belongs to it (UAX #9 P1); CR LF stays together.
/// </summary>
public readonly record struct BidiParagraph(int Start, int Length, byte Level)
{
    public int End => Start + Length;

    public bool IsRightToLeft => (Level & 1) != 0;

    /// <summary>
    /// UTF-16 length of the paragraph separator at the end of this paragraph: 2 for CR LF, 1 for any other character of
    /// Bidi_Class B (LF, CR, NEL, U+2029 PARAGRAPH SEPARATOR, U+001C..U+001E), 0 for the last paragraph when the text
    /// does not end with a separator. The separator belongs to the paragraph (P1), but it is not something to draw: fonts
    /// have no glyph for most of them (measured with Amiri: LF, CR, NEL and U+001C shape to glyph 0, a visible box).
    /// The drawable content of the paragraph is therefore [<see cref="Start"/>, <see cref="End"/> - SeparatorLength).
    /// U+2028 LINE SEPARATOR is not a paragraph separator (it is whitespace to BiDi): line breaks inside a paragraph are
    /// the line breaker's business, not this algorithm's.
    /// </summary>
    public int SeparatorLength { get; init; }
}

/// <summary>
/// A maximal stretch of text with one embedding level: the unit that is later shaped on its own, in one
/// direction. <see cref="Start"/> and <see cref="Length"/> are UTF-16 indices in LOGICAL order, always.
/// A run never reorders or reverses its characters; how an RTL run is drawn is the shaper's business.
/// Two producers, two roles: <see cref="BidiResult.GetVisualRuns"/> returns the runs of one LINE, in visual order;
/// <see cref="BidiResult.GetLevelRun"/> returns the paragraph's LEVEL RUN around an index (lines play no part). Both
/// are logical ranges; only the order of the first list is visual.
/// </summary>
public readonly record struct BidiRun(int Start, int Length, byte Level)
{
    public int End => Start + Length;

    /// <summary>Odd levels are right-to-left.</summary>
    public bool IsRightToLeft => (Level & 1) != 0;
}
