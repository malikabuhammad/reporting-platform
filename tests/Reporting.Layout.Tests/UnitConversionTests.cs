using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Shaping;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// The one formula from the shaper's font design units to the rendered model's points:
///     points = designUnits × FontSize / UnitsPerEm        (= designUnits × ShapedRun.Scale)
/// applied to glyph positions, advances and font metrics, at several sizes and with a font whose em is not 1000 units;
/// and the ShapedRun -> DrawGlyphRun transformation: the pen walked once, GPOS offsets applied, Y flipped.
/// </summary>
public class UnitConversionTests
{
    [Theory]
    [InlineData(6)]
    [InlineData(7.5)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(18)]
    [InlineData(36)]
    [InlineData(72)]
    public void Design_units_become_points_by_one_formula_at_every_size(double fontSize)
    {
        // Fake font: advance 500, ascent 800, descent 200, 1000 units per em.
        var scale = fontSize / 1000;

        var line = LayoutOf("abc", Style(fontSize: fontSize));

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(fontSize, run.FontSize);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(i * 500 * scale, run.Glyphs[i].X, 9);
            Assert.Equal(0, run.Glyphs[i].Y);
        }

        Assert.Equal(1500 * scale, run.AdvanceWidth, 9);
        Assert.Equal(1500 * scale, line.Width, 9);
        Assert.Equal(800 * scale, line.Ascent, 9);
        Assert.Equal(200 * scale, line.Descent, 9);
        Assert.Equal(200 + 800 * scale, line.Baseline, 9);
        Assert.Equal(200 + 800 * scale, run.OriginY, 9);
        Assert.All(run.Glyphs.ToArray(), g => Assert.True(double.IsFinite(g.X) && double.IsFinite(g.Y)));
    }

    [Fact]
    public void The_formula_uses_the_fonts_own_units_per_em_not_an_assumed_1000()
    {
        // A 2048-unit em, as in most TrueType fonts: advance 1024 = half an em, ascent 1638, descent 410.
        var layout = new LineLayout(new FakeShaper().Add(Primary, advance: 1024, ascent: 1638, descent: 410, unitsPerEm: 2048));

        var line = layout.LayoutLine("ab", 0, 2, Style(fontSize: 12), DefaultArea);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(6, run.Glyphs[1].X, 9);                    // 1024 x 12 / 2048
        Assert.Equal(12, run.AdvanceWidth, 9);
        Assert.Equal(1638 * 12 / 2048.0, line.Ascent, 9);       // 9.597...
        Assert.Equal(410 * 12 / 2048.0, line.Descent, 9);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void Positions_are_final_the_pen_walked_once_offsets_applied_and_y_flipped(double fontSize)
    {
        // Glyphs recorded from HarfBuzz with the pinned Amiri for the vocalised "Muhammad" (Goldens/arabic-marks.txt):
        // four clusters, marks with advance 0 and GPOS offsets. The fake returns them for the Arabic item, shifted to
        // where the word sits in this text, so the layout under test is exactly the production conversion.
        var text = "ABC " + MuhammadWithMarks; // "ABC " [0,4), the word [4,12)
        var shaper = Shaper();
        shaper.Glyphs = request => request.Script != "Arab" ? null :
        [
            Recorded(request, 1678, 7, 471), Recorded(request, 1439, 4, 0, 90, 51), Recorded(request, 97, 4, 0, -110),
            Recorded(request, 4487, 4, 216), Recorded(request, 94, 2, 0, -149), Recorded(request, 2906, 2, 195),
            Recorded(request, 95, 0, 0, -156), Recorded(request, 2904, 0, 319),
        ];
        var scale = fontSize / 1000;

        var line = new LineLayout(shaper).LayoutLine(text, 0, text.Length, Style(fontSize: fontSize), DefaultArea);

        var word = Assert.Single(line.GlyphRuns, r => r.Direction == GlyphRunDirection.RightToLeft);
        Assert.Equal(100 + 4 * 500 * scale, word.OriginX, 9);      // after "ABC "
        Assert.Equal(200 + 800 * scale, word.OriginY, 9);          // on the line's baseline

        // X = (pen + offsetX) x scale with the pen advanced AFTER each glyph; Y = -offsetY x scale (Y down).
        double[] units = [0, 471 + 90, 471 - 110, 471, 687 - 149, 687, 882 - 156, 882];
        var glyphs = word.Glyphs.ToArray();
        for (var i = 0; i < glyphs.Length; i++)
        {
            Assert.Equal(units[i] * scale, glyphs[i].X, 9);
            Assert.Equal(i == 1 ? -51 * scale : 0, glyphs[i].Y, 9);
        }

        Assert.Equal([11, 8, 8, 8, 6, 6, 4, 4], Clusters(word));  // unchanged, absolute
        Assert.Equal(1201 * scale, word.AdvanceWidth, 9);         // 471 + 216 + 195 + 319: marks did not move the pen
        Assert.DoesNotContain(glyphs, g => g.Y == 0 && double.IsNegative(g.Y)); // no -0 from flipping the axis
    }

    /// <summary>A recorded glyph whose cluster was recorded relative to the word; the request says where the word starts.</summary>
    private static ShapedGlyph Recorded(ShapingRequest request, int glyphId, int cluster, int advance, int offsetX = 0, int offsetY = 0) =>
        new(glyphId, request.Start + cluster, advance, 0, offsetX, offsetY, false);
}
