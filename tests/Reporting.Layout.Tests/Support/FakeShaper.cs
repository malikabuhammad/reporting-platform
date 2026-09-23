using Reporting.Text.Shaping;

namespace Reporting.Layout.Tests.Support;

/// <summary>
/// A shaper whose output is exactly predictable, so that layout tests can assert exact coordinates without HarfBuzz, a
/// real font or native code (LAY-1: "layout tests run with a fake text measurer"):
///   - one glyph per code point: glyph id = the code point (0xFFFF above the Basic Multilingual Plane), cluster = the
///     absolute UTF-16 index of the code point, exactly as the contract requires;
///   - every glyph advances by the font's configured advance, in the font's configured design units per em; no offsets;
///   - glyphs come in VISUAL order - reversed for a right-to-left run - as a real shaper returns them;
///   - font metrics are whatever the test configured for the font;
///   - <see cref="Glyphs"/> lets a test supply the exact glyphs for a request instead (marks with offsets, say).
/// Every request is recorded, so tests can check what layout asked for.
/// </summary>
internal sealed class FakeShaper : ITextShaper
{
    private readonly Dictionary<FontFace, (int Advance, FontMetrics Metrics)> _fonts = [];
    private readonly List<ShapingRequest> _requests = [];

    /// <summary>Makes a font known: the advance of every glyph and the vertical metrics, in design units of <paramref name="unitsPerEm"/> per em.</summary>
    public FakeShaper Add(FontFace font, int advance = 500, int ascent = 800, int descent = 200, int lineGap = 0, int unitsPerEm = 1000)
    {
        _fonts[font] = (advance, new FontMetrics(unitsPerEm, ascent, descent, lineGap));
        return this;
    }

    /// <summary>Optional: the exact glyphs for a request (visual order, absolute clusters), or null for the default behaviour.</summary>
    public Func<ShapingRequest, ShapedGlyph[]?>? Glyphs { get; set; }

    public IReadOnlyList<ShapingRequest> Requests
    {
        get
        {
            lock (_requests) return [.. _requests];
        }
    }

    public ShapedRun Shape(in ShapingRequest request)
    {
        request.Validate();
        lock (_requests) _requests.Add(request);

        var (advance, metrics) = _fonts[request.Font];
        var glyphs = Glyphs?.Invoke(request) ?? OneGlyphPerCodePoint(request, advance);
        return new ShapedRun(request, request.Script ?? "Zyyy", request.Language ?? "und", metrics.UnitsPerEm, glyphs);
    }

    public FontMetrics GetFontMetrics(FontFace font) => _fonts[font].Metrics;

    public bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds)
    {
        bounds = default;
        return false;
    }

    private static ShapedGlyph[] OneGlyphPerCodePoint(ShapingRequest request, int advance)
    {
        var text = request.Text;
        var glyphs = new List<ShapedGlyph>();
        for (var i = request.Start; i < request.Start + request.Length;)
        {
            var pair = char.IsSurrogatePair(text, i);
            var codePoint = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            glyphs.Add(new ShapedGlyph(codePoint <= 0xFFFF ? codePoint : 0xFFFF, i, advance, 0, 0, 0, false));
            i += pair ? 2 : 1;
        }

        if (request.Direction == RunDirection.RightToLeft) glyphs.Reverse();
        return [.. glyphs];
    }
}
