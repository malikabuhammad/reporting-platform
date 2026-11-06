using System.Collections.Immutable;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.Shaping;
using Reporting.Text.Tests.Support;
using static Reporting.Text.Tests.Support.SyntheticFont.CmapFormat;

namespace Reporting.Engine.Tests.Support;

/// <summary>
/// Shared fixtures. Right-to-left and invisible characters are built from numeric code points (<see cref="U"/>).
/// Synthetic fonts: 1000 units per em, ascent 800, descent 200, advance 500 - at 10 pt every glyph is 5 pt wide and a
/// line box is 10 pt; HarfBuzz shapes them, so geometry is exact arithmetic with the real shaper.
/// </summary>
internal static class EngineTestSupport
{
    public static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    /// <summary>Printable ASCII only.</summary>
    public static readonly FontFace LatinOnly = SyntheticFont.Create(Format4, 2, (0x20, 0x7E));

    /// <summary>Printable ASCII, a second face (a "bold" for the font-set tests).</summary>
    public static readonly FontFace LatinBold = SyntheticFont.Create(Format4, 5, (0x20, 0x7E));

    /// <summary>Amiri Regular, the pinned real font: 1000 units per em, ascent 1124, descent 634, line gap 0.</summary>
    public static readonly Lazy<FontFace> Amiri = new(() =>
        new FontFace(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", "Amiri", "Amiri-Regular.ttf"))));

    public static readonly string Marhaba = U(0x645, 0x631, 0x62D, 0x628, 0x627);

    /// <summary>The LB-1/LAY-2 Arabic paragraph: 16 words, 77 characters.</summary>
    public static readonly string ArabicParagraph = string.Join(" ",
        U(0x647, 0x630, 0x627), U(0x646, 0x635), U(0x639, 0x631, 0x628, 0x64A), U(0x637, 0x648, 0x64A, 0x644),
        U(0x64A, 0x62D, 0x62A, 0x648, 0x64A), U(0x639, 0x644, 0x649), U(0x639, 0x62F, 0x629), U(0x643, 0x644, 0x645, 0x627, 0x62A),
        U(0x648, 0x64A, 0x62C, 0x628), U(0x62A, 0x642, 0x633, 0x64A, 0x645, 0x647), U(0x625, 0x644, 0x649), U(0x623, 0x643, 0x62B, 0x631),
        U(0x645, 0x646), U(0x633, 0x637, 0x631), U(0x628, 0x637, 0x631, 0x64A, 0x642, 0x629), U(0x635, 0x62D, 0x64A, 0x62D, 0x629));

    /// <summary>"Invoice INV-2026-00125 - al-ameel Ahmad Muhammad - Total 1,250.75 JOD"; the Arabic phrase is [25, 41).</summary>
    public static readonly string MixedInvoiceLine = "Invoice INV-2026-00125 - "
        + U(0x627, 0x644, 0x639, 0x645, 0x64A, 0x644) + " " + U(0x623, 0x62D, 0x645, 0x62F) + " " + U(0x645, 0x62D, 0x645, 0x62F)
        + " - Total 1,250.75 JOD";

    public const string Latin = "Latin";
    public const string Naskh = "Naskh";

    /// <summary>The standard font set: "Latin" = the synthetic Latin font (regular) and LatinBold (bold); "Naskh" = Amiri, and Latin + Amiri as fallback.</summary>
    public static ReportRenderContext Context(ITextShaper shaper, string language = "und") => new(shaper,
    [
        new FontMapping(Latin, false, false, [LatinOnly]),
        new FontMapping(Latin, true, false, [LatinBold]),
        new FontMapping(Naskh, false, false, [Amiri.Value]),
        new FontMapping("Latin+Naskh", false, false, [LatinOnly, Amiri.Value]),
    ], language);

    public static TextStyle Style(string family = Latin, double size = 10, TextDirection direction = TextDirection.Ltr,
        HorizontalAlignment alignment = HorizontalAlignment.Start, bool bold = false, Color? color = null) => new()
    {
        FontFamily = family, FontSize = size, Direction = direction, HorizontalAlignment = alignment, Bold = bold, Color = color ?? Color.Black,
    };

    public static TextComponent TextBox(string text, double x, double y, double width, double height, TextStyle? style = null, string name = "Text") => new()
    {
        Name = name, Position = new Position(x, y), Size = new Size(width, height), Text = text, Style = style ?? Style(),
    };

    public static PageDefinition Page(double width, double height, params ReportComponent[] components) => new() { Size = new Size(width, height), Components = components };

    public static ReportDefinition Report(params PageDefinition[] pages) => new() { Name = "Test", Pages = pages };

    public static double Pt(double millimetres) => RenderUnits.FromMillimetres(millimetres);

    public static DrawGlyphRun[] Runs(RenderedPage page) => [.. page.Commands.OfType<DrawGlyphRun>()];

    public static DrawGlyphRun[] Runs(RenderedDocument document) => [.. document.Pages.SelectMany(Runs)];
}

/// <summary>Wraps a real shaper and records what it is asked: every request, in order.</summary>
internal sealed class RecordingShaper(ITextShaper inner) : ITextShaper
{
    private readonly List<ShapingRequest> _requests = [];

    public ImmutableArray<ShapingRequest> Requests
    {
        get
        {
            lock (_requests) return [.. _requests];
        }
    }

    public ShapedRun Shape(in ShapingRequest request)
    {
        lock (_requests) _requests.Add(request);
        return inner.Shape(request);
    }

    public FontMetrics GetFontMetrics(FontFace font) => inner.GetFontMetrics(font);

    public bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds) => inner.TryGetGlyphBounds(font, glyphId, out bounds);
}
