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
}

/// <summary>
/// A maximal stretch of text with one embedding level: the unit that is later shaped on its own, in one
/// direction. <see cref="Start"/> and <see cref="Length"/> are UTF-16 indices in LOGICAL order, always.
/// A run never reorders or reverses its characters; how an RTL run is drawn is the shaper's business.
/// </summary>
public readonly record struct BidiRun(int Start, int Length, byte Level)
{
    public int End => Start + Length;

    /// <summary>Odd levels are right-to-left.</summary>
    public bool IsRightToLeft => (Level & 1) != 0;
}
