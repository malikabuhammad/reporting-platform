namespace Reporting.Rendering.Tests;

/// <summary>
/// Shared fixtures. SOURCE SAFETY (same convention as the text tests): right-to-left and supplementary
/// characters are built from numeric code points, so nothing in code is invisible or reordered by an editor.
/// </summary>
internal static class TestSupport
{
    public static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    public static readonly FontResourceId FontA = FontResourceId.FromFontData([1, 2, 3, 4]);

    public static readonly FontResourceId FontB = FontResourceId.FromFontData([1, 2, 3, 5]);

    /// <summary>"ABC " + four Arabic letters (ain, meem, yeh, lam) + " XYZ". The Arabic run is [4, 8).</summary>
    public static readonly string Mixed = "ABC " + U(0x639, 0x645, 0x64A, 0x644) + " XYZ";

    public static RenderedGlyph G(int glyphId, double x, int cluster, double y = 0) => new(glyphId, x, y, cluster);

    /// <summary>A valid right-to-left run over the Arabic part of <see cref="Mixed"/>: visual order, clusters 7, 6, 5, 4.</summary>
    public static DrawGlyphRun ArabicRun(
        FontResourceId? font = null, double fontSize = 12, double originX = 100, double originY = 200,
        GlyphRunDirection direction = GlyphRunDirection.RightToLeft, string? text = null, int start = 4, int length = 4,
        double advanceWidth = 24, RenderedGlyph[]? glyphs = null) =>
        new(font ?? FontA, fontSize, originX, originY, RenderColor.Black, direction, text ?? Mixed, start, length, advanceWidth,
            glyphs ?? [G(10, 0, 7), G(11, 6, 6), G(12, 12, 5), G(13, 18, 4)]);

    public static RenderedPage A4(params RenderCommand[] commands) =>
        new(RenderUnits.FromMillimetres(210), RenderUnits.FromMillimetres(297), commands);
}
