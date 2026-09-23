using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using Reporting.Text.Tests.Support;
using static Reporting.Text.Tests.Support.SyntheticFont.CmapFormat;

namespace Reporting.Layout.Tests.Support;

/// <summary>
/// Shared fixtures. SOURCE SAFETY, as in the other test projects: right-to-left and invisible characters are built from
/// numeric code points (<see cref="U"/>) with the text in a comment. The ticket's Arabic literals appear exactly once,
/// in <c>TextPipelineIntegrationTests</c>, where they are compared with their numeric twins.
///
/// NUMBERS. With the fake shaper's defaults (advance 500, ascent 800, descent 200, line gap 0 in a 1000-unit em) and
/// <see cref="FontSize"/> = 10 pt, every glyph is exactly 5 pt wide, the ascent is 8 pt and the descent 2 pt.
/// </summary>
internal static class LayoutTestSupport
{
    public static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    // ---- fonts: synthetic, built in memory, exact coverage; metrics 800 / 200 / 0 in a 1000-unit em, advance 500

    /// <summary>Printable ASCII and the whole Arabic block: the primary font of most tests.</summary>
    public static readonly FontFace Primary = SyntheticFont.Create(Format4, 1, (0x20, 0x7E), (0x600, 0x6FF));

    /// <summary>Printable ASCII only.</summary>
    public static readonly FontFace LatinOnly = SyntheticFont.Create(Format4, 2, (0x20, 0x7E));

    /// <summary>The space and the whole Arabic block.</summary>
    public static readonly FontFace ArabicOnly = SyntheticFont.Create(Format4, 3, (0x20, 0x20), (0x600, 0x6FF));

    /// <summary>The space and the Arabic block WITHOUT U+0639 ARABIC LETTER AIN.</summary>
    public static readonly FontFace ArabicWithoutAin = SyntheticFont.Create(Format4, 4, (0x20, 0x20), (0x600, 0x638), (0x63A, 0x6FF));

    /// <summary>Amiri Regular, the pinned real font (tests/assets/fonts/README.md): 1000 units per em, ascent 1124, descent 634, line gap 0.</summary>
    public static readonly Lazy<FontFace> Amiri = new(() =>
        new FontFace(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", "Amiri", "Amiri-Regular.ttf"))));

    public const double FontSize = 10;

    /// <summary>Width of one glyph at <see cref="FontSize"/> with the fake shaper's default advance.</summary>
    public const double GlyphWidth = 5;

    /// <summary>Ascent and descent at <see cref="FontSize"/> with the fake shaper's default metrics.</summary>
    public const double Ascent = 8, Descent = 2;

    // ---- Arabic words (Bidi_Class AL, script Arabic); the ticket's strings are their concatenations

    public static readonly string Marhaba = U(0x645, 0x631, 0x62D, 0x628, 0x627);                       // "marhaba" (hello), 5 letters
    public static readonly string Bikum = U(0x628, 0x643, 0x645);                                       // "bikum"
    public static readonly string Fi = U(0x641, 0x64A);                                                 // "fi"
    public static readonly string Minassat = U(0x645, 0x646, 0x635, 0x629);                             // "minassat"
    public static readonly string AlTaqarir = U(0x627, 0x644, 0x62A, 0x642, 0x627, 0x631, 0x64A, 0x631); // "al-taqarir"
    public static readonly string AlAmeel = U(0x627, 0x644, 0x639, 0x645, 0x64A, 0x644);                // "al-ameel"
    public static readonly string Ahmad = U(0x623, 0x62D, 0x645, 0x62F);                                // "Ahmad"
    public static readonly string Muhammad = U(0x645, 0x62D, 0x645, 0x62F);                             // "Muhammad", no marks
    public static readonly string Alam = U(0x639, 0x627, 0x644, 0x645);                                 // "aalam" (world), 4 letters, contains AIN

    /// <summary>"Muhammad" fully vocalised: meem+damma, hah+fatha, meem+shadda+fatha, dal. 8 characters, 4 of them marks.</summary>
    public static readonly string MuhammadWithMarks = U(0x645, 0x64F, 0x62D, 0x64E, 0x645, 0x651, 0x64E, 0x62F);

    /// <summary>Ticket: welcome to the reports platform. 26 characters.</summary>
    public static readonly string ArabicSentence = Marhaba + " " + Bikum + " " + Fi + " " + Minassat + " " + AlTaqarir;

    public const string LatinInvoice = "Invoice INV-2026-00125";

    /// <summary>Ticket: the mixed invoice line. 62 characters; the Arabic phrase is [25, 41).</summary>
    public static readonly string MixedInvoiceLine = "Invoice INV-2026-00125 - " + AlAmeel + " " + Ahmad + " " + Muhammad + " - Total 1,250.75 JOD";

    /// <summary>
    /// Ticket LB-1: "this is a long Arabic text that contains several words and must be split into more than one line
    /// correctly". 16 words, 77 characters, spaces only between words.
    /// </summary>
    public static readonly string ArabicParagraph = string.Join(" ",
        U(0x647, 0x630, 0x627),                       // hatha
        U(0x646, 0x635),                              // nass
        U(0x639, 0x631, 0x628, 0x64A),                // arabi
        U(0x637, 0x648, 0x64A, 0x644),                // taweel
        U(0x64A, 0x62D, 0x62A, 0x648, 0x64A),         // yahtawi
        U(0x639, 0x644, 0x649),                       // ala
        U(0x639, 0x62F, 0x629),                       // iddat
        U(0x643, 0x644, 0x645, 0x627, 0x62A),         // kalimat
        U(0x648, 0x64A, 0x62C, 0x628),                // wayajib
        U(0x62A, 0x642, 0x633, 0x64A, 0x645, 0x647),  // taqseemuhu
        U(0x625, 0x644, 0x649),                       // ila
        U(0x623, 0x643, 0x62B, 0x631),                // akthar
        U(0x645, 0x646),                              // min
        U(0x633, 0x637, 0x631),                       // satr
        U(0x628, 0x637, 0x631, 0x64A, 0x642, 0x629),  // bitareeqa
        U(0x635, 0x62D, 0x64A, 0x62D, 0x629));        // saheeha

    // ---- layout

    /// <summary>Where lines go unless a test says otherwise: left 100, top 200, width 300 points.</summary>
    public static readonly LineArea DefaultArea = new(100, 200, 300);

    /// <summary>A fake shaper that knows every synthetic font, with the default numbers.</summary>
    public static FakeShaper Shaper() => new FakeShaper().Add(Primary).Add(LatinOnly).Add(ArabicOnly).Add(ArabicWithoutAin);

    public static LineStyle Style(
        ParagraphDirection direction = ParagraphDirection.LeftToRight,
        LineAlignment alignment = LineAlignment.Left,
        double fontSize = FontSize,
        RenderColor? color = null,
        params FontFace[] fonts) =>
        new(new ItemizationContext(fonts.Length == 0 ? [Primary] : fonts), fontSize, direction, alignment, color);

    /// <summary>Lays out [start, start + length) of the text - the whole text by default - with the fake shaper.</summary>
    public static LaidOutLine LayoutOf(string text, LineStyle? style = null, LineArea? area = null, int start = 0, int? length = null) =>
        new LineLayout(Shaper()).LayoutLine(text, start, length ?? text.Length - start, style ?? Style(), area ?? DefaultArea);

    /// <summary>
    /// Breaks [start, start + length) of the text - the whole text by default - into lines of the given width, with the fake
    /// shaper (5 pt per glyph). Returned as an array: Assert.Equal on two ImmutableArrays compares their backing arrays by
    /// reference, not their elements.
    /// </summary>
    public static BrokenLine[] BreakOf(string text, double width, LineStyle? style = null, int start = 0, int? length = null) =>
        [.. new LineBreaker(Shaper()).BreakLines(text, start, length ?? text.Length - start, style ?? Style(), width)];

    /// <summary>Lays out [start, start + length) of the text - the whole text by default - as a text box, with the given shaper or the fake one.</summary>
    public static LaidOutTextBlock BlockOf(string text, double width, LineStyle? style = null, int start = 0, int? length = null, ITextShaper? shaper = null, double left = 100, double top = 200) =>
        new TextBoxLayout(shaper ?? Shaper()).LayoutTextBox(text, start, length ?? text.Length - start, style ?? Style(), new LineArea(left, top, width));

    /// <summary>Every glyph of a line with its ABSOLUTE page position, in page order.</summary>
    public static (int GlyphId, int Cluster, double X, double Y)[] PlacedGlyphs(LaidOutLine line) =>
        [.. line.GlyphRuns.SelectMany(run => run.Glyphs.ToArray().Select(g => (g.GlyphId, g.Cluster, run.OriginX + g.X, run.OriginY + g.Y)))];

    public static int[] GlyphIds(DrawGlyphRun run) => [.. run.Glyphs.ToArray().Select(g => g.GlyphId)];

    public static int[] Clusters(DrawGlyphRun run) => [.. run.Glyphs.ToArray().Select(g => g.Cluster)];

    public static FontResourceId Id(FontFace font) => FontResourceId.Parse(font.Id);
}
