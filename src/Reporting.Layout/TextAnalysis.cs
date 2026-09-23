using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;

namespace Reporting.Layout;

/// <summary>
/// The per-TEXT work of the pipeline, done once and shared by every line of that text: BiDi resolution of the whole
/// string (UAX #9 looks at context outside any line) and the itemisation analysis (script, font and language per
/// position, ADR-012). Lines then only ask for their own visual runs and items. Before LAY-2, every
/// <see cref="LineLayout.LayoutLine"/> call redid this for the whole text - quadratic in the length of a text laid out
/// line by line; now a text box pays for it once.
/// </summary>
internal sealed class TextAnalysis
{
    public TextAnalysis(string text, LineStyle style)
    {
        Text = text;
        Style = style;
        Bidi = BidiResolver.Resolve(text, style.Direction);
        Itemizer = new TextItemizer(text, style.Fonts);
    }

    public string Text { get; }

    public LineStyle Style { get; }

    public BidiResult Bidi { get; }

    public TextItemizer Itemizer { get; }
}

/// <summary>
/// One candidate or chosen line after shaping: its runs in PAGE order and its two widths. Produced by the single
/// shaping path (<see cref="LineLayout.ShapeLine"/>), measured by <see cref="LineBreaker"/> and placed as it is by
/// <see cref="LineLayout"/> - the glyphs a line was chosen with are the glyphs it is drawn with.
/// </summary>
/// <param name="Runs">Shaped runs in page order (left to right).</param>
/// <param name="Width">
/// The MEASURED width in points: every advance except those of the hanging trailing whitespace. This is the width that
/// must fit, and the width that alignment positions.
/// </param>
/// <param name="HangingWidth">
/// The advance, in points, of the line's trailing whitespace (UAX #9 L1: the whitespace that sits at the paragraph's end
/// edge of the line). It is shaped and its glyphs are emitted (a space has advance, usually no ink), but it hangs: its
/// width is excluded from fitting and alignment - Reporting's policy (ADR-014), informed by Unicode line-layout guidance.
/// </param>
internal sealed record ShapedLine(IReadOnlyList<ShapedRun> Runs, double Width, double HangingWidth);
