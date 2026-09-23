using Reporting.Rendering;
using Reporting.Text.Shaping;

namespace Reporting.Layout;

/// <summary>
/// THE transformation from the shaping model to the rendered model, done here once for every exporter and viewer
/// (ADR-011: glyph positions in a RenderedDocument are final):
///   - design units become points: every distance is multiplied by <see cref="ShapedRun.Scale"/> (FontSize / UnitsPerEm);
///   - Y up becomes Y down: font space and the page point in opposite vertical directions, so vertical values change sign;
///   - the pen is walked ONCE: advances and GPOS offsets are combined into final positions relative to the run's origin,
///     so that no consumer accumulates anything. The pen stays in integer design units and each glyph is scaled on its
///     own, so rounding does not build up along a run;
///   - clusters, the source text and its range pass through UNCHANGED - absolute UTF-16 indices into the same string
///     instance (the cluster contract of TXT-2 and RD-1);
///   - the font identity crosses by its text form: FontFace.Id and FontResourceId are defined independently and agree
///     (a test keeps them in agreement).
/// </summary>
internal static class GlyphRunConversion
{
    public static DrawGlyphRun ToDrawGlyphRun(ShapedRun run, FontResourceId font, double originX, double originY, RenderColor color)
    {
        var shaped = run.Glyphs;
        var glyphs = new RenderedGlyph[shaped.Length];
        long penX = 0, penY = 0;
        for (var i = 0; i < shaped.Length; i++)
        {
            var glyph = shaped[i];
            var up = (penY + glyph.OffsetY) * run.Scale;
            glyphs[i] = new RenderedGlyph(
                glyph.GlyphId,
                X: (penX + glyph.OffsetX) * run.Scale,
                Y: up == 0 ? 0 : -up, // Y down; and never -0, which some exporters would print as "-0"
                glyph.Cluster);
            penX += glyph.AdvanceX;
            penY += glyph.AdvanceY;
        }

        return new DrawGlyphRun(
            font,
            run.FontSize,
            originX,
            originY,
            color,
            run.Direction == RunDirection.RightToLeft ? GlyphRunDirection.RightToLeft : GlyphRunDirection.LeftToRight,
            run.Text,
            run.Start,
            run.Length,
            run.AdvanceWidth,
            glyphs);
    }
}
