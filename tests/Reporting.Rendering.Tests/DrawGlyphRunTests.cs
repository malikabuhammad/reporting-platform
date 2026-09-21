using static Reporting.Rendering.Tests.TestSupport;

namespace Reporting.Rendering.Tests;

public class DrawGlyphRunTests
{
    // ------------------------------------------------------------------ what a run retains

    [Fact]
    public void A_valid_run_keeps_everything_it_was_given()
    {
        var run = ArabicRun();

        Assert.Equal(FontA, run.Font);
        Assert.Equal(12, run.FontSize);
        Assert.Equal((100, 200), (run.OriginX, run.OriginY));
        Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
        Assert.Equal(24, run.AdvanceWidth);
        Assert.Equal(4, run.GlyphCount);
        Assert.Equal([10, 11, 12, 13], run.Glyphs.ToArray().Select(g => g.GlyphId));
    }

    [Fact]
    public void Final_glyph_positions_are_retained_exactly_and_need_only_the_origin_added()
    {
        RenderedGlyph[] glyphs = [new(10, 0, 0, 7), new(11, 5.652, 0, 6), new(12, 6.732, -0.612, 6), new(13, 9.5, 0, 4)];
        var run = ArabicRun(glyphs: glyphs);

        Assert.Equal(glyphs, run.Glyphs.ToArray()); // bit for bit: no rounding, no accumulation, no recomputation

        // THE rule for every consumer: draw glyph i at origin + position. Nothing else is computed by an exporter.
        var raisedMark = run.Glyphs[2];
        Assert.Equal(106.732, run.OriginX + raisedMark.X, precision: 10);
        Assert.Equal(199.388, run.OriginY + raisedMark.Y, precision: 10); // Y down: a mark ABOVE the baseline has a smaller Y
    }

    [Fact]
    public void The_run_owns_a_copy_of_its_glyphs()
    {
        RenderedGlyph[] glyphs = [G(10, 0, 7), G(11, 6, 6), G(12, 12, 5), G(13, 18, 4)];
        var run = ArabicRun(glyphs: glyphs);

        glyphs[0] = G(999, 999, 4); // the producer scribbles on its buffer afterwards

        Assert.Equal(10, run.Glyphs[0].GlyphId);
        Assert.Equal(7, run.Glyphs[0].Cluster);
    }

    // ------------------------------------------------------------------ source text and clusters

    [Fact]
    public void The_logical_source_text_is_referenced_not_copied_and_never_reordered()
    {
        var run = ArabicRun();

        Assert.Same(Mixed, run.SourceText);                    // a reference to the paragraph's string
        Assert.Equal((4, 4, 8), (run.SourceStart, run.SourceLength, run.SourceEnd));
        Assert.Equal(Mixed.Substring(4, 4), run.GetSourceString()); // logical order, although the glyphs are in visual order
        Assert.Equal(0x639, run.GetSourceString()[0]);         // AIN first, as typed
    }

    [Fact]
    public void Absolute_utf16_clusters_are_retained()
    {
        var run = ArabicRun();

        Assert.Equal([7, 6, 5, 4], run.Glyphs.ToArray().Select(g => g.Cluster));
        Assert.Equal(4, run.Glyphs[^1].Cluster); // the first Arabic letter is at index 4 of the ORIGINAL string, not 0
        Assert.Equal((4, 1), run.GetClusterRange(3));
    }

    [Fact]
    public void Right_to_left_runs_have_decreasing_clusters_and_left_to_right_runs_increasing_ones()
    {
        Assert.Equal(4, ArabicRun().GlyphCount); // RTL, 7 6 5 4

        var ltr = ArabicRun(direction: GlyphRunDirection.LeftToRight, start: 0, length: 3, glyphs: [G(1, 0, 0), G(2, 7, 1), G(3, 14, 2)]);
        Assert.Equal([0, 1, 2], ltr.Glyphs.ToArray().Select(g => g.Cluster));

        // Equal neighbours are one cluster (a base and its mark) and are fine in both directions.
        Assert.Equal(3, ArabicRun(glyphs: [G(10, 0, 6), G(11, 0, 6), G(12, 6, 4)]).GlyphCount);

        Assert.Throws<ArgumentException>(() => ArabicRun(glyphs: [G(10, 0, 4), G(11, 6, 5)]));                                        // increasing in an RTL run
        Assert.Throws<ArgumentException>(() => ArabicRun(direction: GlyphRunDirection.LeftToRight, glyphs: [G(10, 0, 5), G(11, 6, 4)])); // decreasing in an LTR run
    }

    [Fact]
    public void Clusters_outside_the_source_range_are_rejected_including_run_relative_ones()
    {
        // 3, 2, 1, 0 is what a producer emits if it forgets that clusters are absolute.
        var error = Assert.Throws<ArgumentException>(() => ArabicRun(glyphs: [G(10, 0, 3), G(11, 6, 2), G(12, 12, 1), G(13, 18, 0)]));
        Assert.Contains("ABSOLUTE UTF-16", error.Message);

        Assert.Throws<ArgumentException>(() => ArabicRun(glyphs: [G(10, 0, 8)]));  // one past the end
        Assert.Throws<ArgumentException>(() => ArabicRun(glyphs: [G(10, 0, -1)]));
    }

    [Theory]
    [InlineData(-1, 4)]  // negative start
    [InlineData(4, 0)]   // empty range
    [InlineData(4, -1)]
    [InlineData(4, 9)]   // runs past the end of the 12-character text
    [InlineData(12, 1)]  // starts at the end
    public void Invalid_source_ranges_are_rejected(int start, int length)
    {
        Assert.ThrowsAny<ArgumentException>(() => ArabicRun(start: start, length: length));
    }

    [Fact]
    public void A_ligature_cluster_covers_all_its_characters()
    {
        const string text = "Total: office rent"; // "ffi" = [8, 11) drawn by ONE glyph
        var run = new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 7, 6, 30,
            [G(1, 0, 7), G(2, 6, 8), G(3, 15, 11), G(4, 20, 12)]);

        Assert.Equal((8, 3), run.GetClusterRange(1));
        Assert.Equal("ffi", text.Substring(8, 3));
        Assert.Equal("office", run.GetSourceString());
    }

    [Fact]
    public void Surrogate_pair_source_mapping_is_preserved()
    {
        var emoji = U(0x1F600);
        var text = emoji + emoji + " a" + U(0x1EE00) + "b"; // pairs (0,1) (2,3), space 4, a 5, pair (6,7), b 8
        Assert.Equal(9, text.Length);

        var run = new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 5, 4, 20,
            [G(1, 0, 5), G(2, 6, 6), G(3, 12, 8)]);

        Assert.Equal([5, 6, 8], run.Glyphs.ToArray().Select(g => g.Cluster)); // UTF-16 indices; code point indices would be 3, 4, 5
        Assert.Equal((6, 2), run.GetClusterRange(1));                          // one glyph, two code units
        Assert.True(char.IsSurrogatePair(run.SourceText, 6));

        // A cluster may never point at the low half of a pair, and a source range may never split one.
        Assert.Throws<ArgumentException>(() => new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 5, 4, 20, [G(1, 0, 5), G(2, 6, 7)]));
        Assert.Throws<ArgumentException>(() => new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 7, 2, 20, [G(1, 0, 8)]));
        Assert.Throws<ArgumentException>(() => new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 5, 2, 20, [G(1, 0, 5)]));
    }

    [Fact]
    public void Logical_order_of_runs_is_recoverable_from_their_source_ranges()
    {
        // Three runs of one line, stored in VISUAL order (as layout will emit them for an RTL paragraph).
        var text = "abc " + U(0x639, 0x645) + " xyz";
        DrawGlyphRun[] visual =
        [
            new(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 6, 4, 20, [G(1, 0, 6)]),
            new(FontA, 12, 20, 0, RenderColor.Black, GlyphRunDirection.RightToLeft, text, 4, 2, 10, [G(2, 0, 5), G(3, 5, 4)]),
            new(FontA, 12, 30, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, text, 0, 4, 20, [G(4, 0, 0)]),
        ];

        var logical = string.Concat(visual.OrderBy(r => r.SourceStart).Select(r => r.GetSourceString()));

        Assert.Equal(text, logical); // no visual string was ever needed
        Assert.All(visual, r => Assert.Same(text, r.SourceText));
    }

    // ------------------------------------------------------------------ direction is information, not an instruction

    [Fact]
    public void Direction_does_not_change_positions()
    {
        RenderedGlyph[] glyphs = [G(1, 0, 5), G(2, 6, 5), G(3, 12, 5)]; // one cluster: valid for both directions

        var rtl = ArabicRun(direction: GlyphRunDirection.RightToLeft, glyphs: glyphs);
        var ltr = ArabicRun(direction: GlyphRunDirection.LeftToRight, glyphs: glyphs);

        Assert.Equal(rtl.Glyphs.ToArray(), ltr.Glyphs.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(direction: (GlyphRunDirection)9));
    }

    // ------------------------------------------------------------------ fonts, glyph ids, geometry

    [Fact]
    public void A_run_without_a_font_identity_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => ArabicRun(font: default(FontResourceId)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Invalid_glyph_ids_are_rejected(int glyphId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(glyphs: [G(glyphId, 0, 4)]));
        Assert.Equal(65535, ArabicRun(glyphs: [G(65535, 0, 4)]).Glyphs[0].GlyphId);
        Assert.Equal(0, ArabicRun(glyphs: [G(0, 0, 4)]).Glyphs[0].GlyphId); // glyph 0 = "missing glyph": legal, drawable
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Non_finite_geometry_is_rejected(double bad)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(originX: bad));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(originY: bad));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(fontSize: bad));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(advanceWidth: bad));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(glyphs: [new RenderedGlyph(1, bad, 0, 4)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(glyphs: [new RenderedGlyph(1, 0, bad, 4)]));
    }

    [Fact]
    public void Font_size_must_be_positive_and_a_run_must_draw_something()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(fontSize: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArabicRun(advanceWidth: -1));
        Assert.Throws<ArgumentException>(() => ArabicRun(glyphs: []));
        Assert.Throws<ArgumentNullException>(() => new DrawGlyphRun(FontA, 12, 0, 0, RenderColor.Black, GlyphRunDirection.LeftToRight, null!, 0, 1, 0, [G(1, 0, 0)]));
        Assert.Equal(-50, ArabicRun(originX: -50).OriginX); // off-page is legal: clipping is a consumer matter
    }
}
