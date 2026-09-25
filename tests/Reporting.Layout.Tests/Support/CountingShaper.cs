using Reporting.Text.Shaping;

namespace Reporting.Layout.Tests.Support;

/// <summary>Wraps a real shaper and counts what it is asked to shape: calls, and UTF-16 code units.</summary>
internal sealed class CountingShaper(ITextShaper inner) : ITextShaper
{
    private long _calls;
    private long _codeUnits;

    public long Calls => Interlocked.Read(ref _calls);

    public long ShapedCodeUnits => Interlocked.Read(ref _codeUnits);

    public ShapedRun Shape(in ShapingRequest request)
    {
        Interlocked.Increment(ref _calls);
        Interlocked.Add(ref _codeUnits, request.Length);
        return inner.Shape(request);
    }

    public FontMetrics GetFontMetrics(FontFace font) => inner.GetFontMetrics(font);

    public bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds) => inner.TryGetGlyphBounds(font, glyphId, out bounds);
}
