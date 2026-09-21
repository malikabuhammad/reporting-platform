using Reporting.Text.Shaping;
using static Reporting.Rendering.Tests.TestSupport;

namespace Reporting.Rendering.Tests;

/// <summary>
/// Proves that what the shaping stage produces can be carried into the rendered model WITHOUT LOSS:
///     ShapedRun  --(layout owns this transformation)-->  DrawGlyphRun
/// The conversion below is a TEST HELPER, deliberately naive (one run, no alignment, no line box). The production
/// conversion arrives with the layout ticket; what these tests pin is the contract both sides must honour, so
/// that whoever writes it cannot weaken it: clusters stay absolute UTF-16 indices into the same string instance,
/// the font identity stays the same identity, and positions become final.
/// The shaped runs are built by hand from values recorded in the shaping goldens - no HarfBuzz, no font file.
/// </summary>
public class ShapingToRenderingTransferTests
{
    private static readonly FontFace Font = new(new byte[] { 0, 1, 0, 0, 9, 9, 9 });

    /// <summary>Test-only. Walks the pen once; design units (Y up) become points (Y down) relative to the run origin.</summary>
    private static DrawGlyphRun ToDrawGlyphRun(ShapedRun shaped, double originX, double originY)
    {
        var glyphs = new RenderedGlyph[shaped.GlyphCount];
        double penX = 0, penY = 0;
        for (var i = 0; i < glyphs.Length; i++)
        {
            var g = shaped.Glyphs[i];
            glyphs[i] = new RenderedGlyph(
                g.GlyphId,
                X: (penX + g.OffsetX) * shaped.Scale,
                Y: -(penY + g.OffsetY) * shaped.Scale, // font space is Y up, the page is Y down
                g.Cluster);                            // UNCHANGED. Not re-based, not re-counted, not re-ordered.
            penX += g.AdvanceX;
            penY += g.AdvanceY;
        }

        return new DrawGlyphRun(
            FontResourceId.Parse(shaped.Font.Id),
            shaped.FontSize, originX, originY, RenderColor.Black,
            shaped.Direction == RunDirection.RightToLeft ? GlyphRunDirection.RightToLeft : GlyphRunDirection.LeftToRight,
            shaped.Text, shaped.Start, shaped.Length, // the SAME string instance and the same absolute range
            shaped.AdvanceWidth,
            glyphs);
    }

    private static ShapedRun Shaped(string text, int start, int length, RunDirection direction, params ShapedGlyph[] glyphs) =>
        new(new ShapingRequest { Text = text, Start = start, Length = length, Direction = direction, Font = Font, FontSize = 12 }, "Arab", "und", 1000, glyphs);

    private static ShapedGlyph S(int glyphId, int cluster, int advance, int offsetX = 0, int offsetY = 0) =>
        new(glyphId, cluster, advance, 0, offsetX, offsetY, false);

    [Fact]
    public void Absolute_clusters_source_text_and_font_identity_survive_the_transfer()
    {
        // "ABC " + vocalised "Muhammad" (meem damma, hah fatha, meem shadda fatha, dal) + " XYZ": the word is [4, 12).
        // Glyph ids, advances and mark offsets are the ones in Goldens/arabic-marks.txt, clusters shifted by the prefix.
        var text = "ABC " + U(0x645, 0x64F, 0x62D, 0x64E, 0x645, 0x651, 0x64E, 0x62F) + " XYZ";
        var shaped = Shaped(text, 4, 8, RunDirection.RightToLeft,
            S(1678, 11, 471), S(1439, 8, 0, 90, 51), S(97, 8, 0, -110), S(4487, 8, 216),
            S(94, 6, 0, -149), S(2906, 6, 195), S(95, 4, 0, -156), S(2904, 4, 319));

        var drawn = ToDrawGlyphRun(shaped, originX: 100, originY: 300);

        // Clusters: identical values, still indices into the ORIGINAL string.
        Assert.Equal(shaped.Glyphs.ToArray().Select(g => g.Cluster), drawn.Glyphs.ToArray().Select(g => g.Cluster));
        Assert.Equal([11, 8, 8, 8, 6, 6, 4, 4], drawn.Glyphs.ToArray().Select(g => g.Cluster));
        Assert.Same(text, drawn.SourceText);
        Assert.Equal((shaped.Start, shaped.Length), (drawn.SourceStart, drawn.SourceLength));

        // The glyph-to-characters mapping answers the same on both sides, for every glyph.
        for (var i = 0; i < shaped.GlyphCount; i++)
        {
            Assert.Equal(shaped.GetClusterRange(i), drawn.GetClusterRange(i));
        }

        Assert.Equal((8, 3), drawn.GetClusterRange(1)); // meem + shadda + fatha, drawn by three glyphs
        Assert.Equal([0x645, 0x651, 0x64E], text.Substring(8, 3).Select(c => (int)c));

        // Glyph ids and font identity: same glyphs, same font - by content, not by name.
        Assert.Equal(shaped.Glyphs.ToArray().Select(g => g.GlyphId), drawn.Glyphs.ToArray().Select(g => g.GlyphId));
        Assert.Equal(shaped.Font.Id, drawn.Font.ToString());
        Assert.True(drawn.Font.Matches(shaped.Font.Data.Span));
    }

    [Fact]
    public void Positions_become_final_so_that_consumers_add_the_origin_and_nothing_else()
    {
        var text = U(0x645, 0x651, 0x64E, 0x62F); // meem shadda fatha dal
        var shaped = Shaped(text, 0, 4, RunDirection.RightToLeft, S(1678, 3, 471), S(1439, 0, 0, 90, 51), S(97, 0, 0, -110), S(4487, 0, 216));

        var drawn = ToDrawGlyphRun(shaped, 100, 300);

        // 12pt in a 1000-unit font: 0.012 pt per unit.
        Assert.Equal(0, drawn.Glyphs[0].X, precision: 10);
        Assert.Equal((471 + 90) * 0.012, drawn.Glyphs[1].X, precision: 10); // pen after the dal, plus the mark's GPOS offset
        Assert.Equal(-51 * 0.012, drawn.Glyphs[1].Y, precision: 10);        // raised: negative in a Y-down page
        Assert.Equal((471 - 110) * 0.012, drawn.Glyphs[2].X, precision: 10);
        Assert.Equal(471 * 0.012, drawn.Glyphs[3].X, precision: 10);        // marks did not move the pen
        Assert.Equal((471 + 216) * 0.012, drawn.AdvanceWidth, precision: 10);

        // No advances or offsets exist in the rendered model: there is nothing left for an exporter to accumulate.
        Assert.Equal(["GlyphId", "X", "Y", "Cluster"], typeof(RenderedGlyph).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Supplementary_characters_keep_their_utf16_indices_across_the_transfer()
    {
        var text = U(0x1F600) + " a" + U(0x1EE00) + "b"; // pair(0,1) space 2, a 3, pair(4,5), b 6
        var shaped = Shaped(text, 3, 4, RunDirection.LeftToRight, S(10, 3, 420), S(1062, 4, 207), S(11, 6, 486));

        var drawn = ToDrawGlyphRun(shaped, 0, 0);

        Assert.Equal([3, 4, 6], drawn.Glyphs.ToArray().Select(g => g.Cluster));
        Assert.Equal((4, 2), drawn.GetClusterRange(1));
        Assert.Equal("a" + U(0x1EE00) + "b", drawn.GetSourceString());
    }

    [Fact]
    public void Both_models_reject_the_same_broken_cluster_data()
    {
        // Whatever sits between shaping and rendering, a run-relative cluster cannot get through either gate.
        const string text = "ABC abcd XYZ";
        Assert.Throws<ArgumentException>(() => Shaped(text, 4, 4, RunDirection.LeftToRight, S(1, 0, 500)));
        Assert.Throws<ArgumentException>(() => new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 4, 4, 6, [G(1, 0, 0)]));
    }
}
