using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;

namespace Reporting.Layout;

/// <summary>
/// Where a line sits inside the width it is given. PHYSICAL: <see cref="Left"/> is the left edge of the page whatever
/// the direction of the text. A right-to-left paragraph does NOT imply right alignment: direction is a property of the
/// text (the input to the BiDi algorithm, <see cref="LineStyle.Direction"/>) and alignment a property of the box, and
/// they are set separately. The report schema's logical start/end is resolved to one of these values by whoever lays
/// out a report (start = Right for a right-to-left style), not here.
/// </summary>
public enum LineAlignment
{
    Left,
    Center,
    Right,
}

/// <summary>
/// How one line of text is set: the fonts it may use, its size, base direction, alignment and colour.
/// </summary>
public sealed class LineStyle
{
    /// <param name="fonts">
    /// The fonts the line may use, in order of preference (primary first, then fallbacks), and the language - the text
    /// pipeline's own object (ADR-012). Fonts are exact <see cref="Text.Shaping.FontFace"/>s, i.e. bytes: resolving a
    /// family name to files is not layout's job and does not exist yet.
    /// </param>
    /// <param name="fontSize">Points. Positive and finite.</param>
    /// <param name="direction">
    /// The base direction of the paragraph, i.e. the input to the BiDi algorithm; never a request to reverse anything.
    /// <see cref="ParagraphDirection.Auto"/> lets the first strong character decide.
    /// </param>
    /// <param name="alignment">Physical alignment inside the line's area. Independent of <paramref name="direction"/>.</param>
    /// <param name="color">Colour of the glyphs; black when omitted.</param>
    public LineStyle(
        ItemizationContext fonts,
        double fontSize,
        ParagraphDirection direction = ParagraphDirection.LeftToRight,
        LineAlignment alignment = LineAlignment.Left,
        RenderColor? color = null)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        if (!(fontSize > 0) || !double.IsFinite(fontSize)) throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be a positive, finite number of points.");
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (!Enum.IsDefined(alignment)) throw new ArgumentOutOfRangeException(nameof(alignment));

        Fonts = fonts;
        FontSize = fontSize;
        Direction = direction;
        Alignment = alignment;
        Color = color ?? RenderColor.Black;
    }

    /// <summary>Primary font first, then fallbacks; plus the language ("und" when none was given).</summary>
    public ItemizationContext Fonts { get; }

    /// <summary>Points.</summary>
    public double FontSize { get; }

    public ParagraphDirection Direction { get; }

    public LineAlignment Alignment { get; }

    public RenderColor Color { get; }
}
