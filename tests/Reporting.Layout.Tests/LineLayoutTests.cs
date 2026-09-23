using System.Globalization;
using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Where one caller-selected line lands: alignment (physical, independent of direction), overflow (reported, never
/// wrapped), the line box and baseline (font metrics, never ink), mixed fonts on one baseline, page order of the runs.
/// All with the fake shaper, so every expected number is exact: 10 pt text, 5 pt per glyph, ascent 8 pt, descent 2 pt
/// unless a test configures its own shaper. The default area is left 100, top 200, width 300.
/// </summary>
public class LineLayoutTests
{
    [Fact]
    public void One_line_of_left_to_right_text_lands_where_it_is_put()
    {
        var text = "abcd";

        var line = LayoutOf(text);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(100, run.OriginX);                       // the left edge of the area: Left alignment
        Assert.Equal(200 + Ascent, run.OriginY);              // the baseline: top + ascent
        Assert.Equal(4 * GlyphWidth, run.AdvanceWidth, 9);
        Assert.Equal(GlyphRunDirection.LeftToRight, run.Direction);
        Assert.Same(text, run.SourceText);
        Assert.Equal([0, 1, 2, 3], Clusters(run));

        Assert.Equal((100.0, 200.0, 208.0), (line.Left, line.Top, line.Baseline));
        Assert.Equal(20, line.Width, 9);
        Assert.Equal(120, line.Right, 9);
        Assert.Equal((Ascent, Descent, 0.0, 10.0, 210.0), (line.Ascent, line.Descent, line.LineGap, line.Height, line.Bottom));
        Assert.False(line.IsRightToLeft);
        Assert.False(line.Overflows);
        Assert.Equal(0, line.Overflow);
        Assert.Equal(DefaultArea, line.Area);
    }

    // ------------------------------------------------------------------ alignment

    [Theory]
    [InlineData(LineAlignment.Left, ParagraphDirection.LeftToRight, 100.0)]
    [InlineData(LineAlignment.Center, ParagraphDirection.LeftToRight, 240.0)]
    [InlineData(LineAlignment.Right, ParagraphDirection.LeftToRight, 380.0)]
    [InlineData(LineAlignment.Left, ParagraphDirection.RightToLeft, 100.0)]
    [InlineData(LineAlignment.Center, ParagraphDirection.RightToLeft, 240.0)]
    [InlineData(LineAlignment.Right, ParagraphDirection.RightToLeft, 380.0)]
    public void Alignment_is_physical_and_independent_of_direction(LineAlignment alignment, ParagraphDirection direction, double expectedLeft)
    {
        // Four letters in the paragraph's own direction: 20 pt in a 300 pt area at x = 100.
        var text = direction == ParagraphDirection.LeftToRight ? "abcd" : Alam;

        var line = LayoutOf(text, Style(direction, alignment));

        Assert.Equal(20, line.Width, 9);
        Assert.Equal(expectedLeft, line.Left, 9);
        Assert.Equal(expectedLeft, Assert.Single(line.GlyphRuns).OriginX, 9);
        Assert.Equal(direction == ParagraphDirection.RightToLeft, line.IsRightToLeft);
    }

    [Fact]
    public void The_same_line_left_centre_right()
    {
        var text = "abc " + Marhaba; // 9 glyphs = 45 pt, two runs

        var left = LayoutOf(text, Style(alignment: LineAlignment.Left));
        var centre = LayoutOf(text, Style(alignment: LineAlignment.Center));
        var right = LayoutOf(text, Style(alignment: LineAlignment.Right));

        Assert.All(new[] { left, centre, right }, line => Assert.Equal(45, line.Width, 9));
        Assert.Equal(100, left.Left, 9);
        Assert.Equal(100 + (300 - 45) / 2.0, centre.Left, 9);
        Assert.Equal(400, right.Right, 9);

        // Moving the line moves every run by the same amount; nothing inside changes.
        var shift = right.Left - left.Left;
        Assert.Equal(left.GlyphRuns.Select(r => r.OriginX + shift), right.GlyphRuns.Select(r => r.OriginX));
        Assert.Equal(left.GlyphRuns.Select(GlyphIds), right.GlyphRuns.Select(GlyphIds));
    }

    [Fact]
    public void A_right_to_left_line_is_not_right_aligned_by_itself()
    {
        // Direction is the input to BiDi; alignment is where the line sits. An RTL paragraph with the default (Left)
        // alignment starts at the LEFT edge, and its glyphs are still in right-to-left visual order.
        var line = LayoutOf(Marhaba, Style(ParagraphDirection.RightToLeft));

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(100, line.Left, 9);
        Assert.True(line.IsRightToLeft);
        Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
        Assert.Equal([4, 3, 2, 1, 0], Clusters(run));
    }

    // ------------------------------------------------------------------ overflow

    [Fact]
    public void A_line_wider_than_its_area_is_laid_out_at_its_real_width_and_reports_the_overflow()
    {
        var text = new string('a', 30); // 150 pt
        var area = new LineArea(100, 200, 50);

        var left = LayoutOf(text, Style(alignment: LineAlignment.Left), area);
        var centre = LayoutOf(text, Style(alignment: LineAlignment.Center), area);
        var right = LayoutOf(text, Style(alignment: LineAlignment.Right), area);

        foreach (var line in new[] { left, centre, right })
        {
            Assert.True(line.Overflows);
            Assert.Equal(100, line.Overflow, 9);
            Assert.Equal(150, line.Width, 9);                            // not scaled
            var run = Assert.Single(line.GlyphRuns);                     // not wrapped: still one line, one run
            Assert.Equal(30, run.GlyphCount);                            // not truncated, no ellipsis
            Assert.Equal(150, run.AdvanceWidth, 9);
        }

        Assert.Equal(100, left.Left, 9);                                 // overflows to the right
        Assert.Equal(100 + (50 - 150) / 2.0, centre.Left, 9);            // overflows on both sides, equally
        Assert.Equal(150, right.Right, 9);                               // overflows to the left, ending at the area's right edge
    }

    [Fact]
    public void A_line_that_exactly_fills_its_area_does_not_overflow()
    {
        var line = LayoutOf(new string('a', 10), area: new LineArea(100, 200, 50));

        Assert.False(line.Overflows);
        Assert.Equal(0, line.Overflow);
        Assert.Equal(150, line.Right, 9);
    }

    // ------------------------------------------------------------------ line box and baseline

    [Fact]
    public void The_baseline_and_the_line_box_come_from_font_metrics_not_from_the_glyphs_present()
    {
        var layout = new LineLayout(new FakeShaper().Add(Primary, ascent: 900, descent: 300, lineGap: 100));
        var style = Style();

        var flat = layout.LayoutLine("aaa", 0, 3, style, DefaultArea);
        var tall = layout.LayoutLine("Ajg", 0, 3, style, DefaultArea);

        foreach (var line in new[] { flat, tall })
        {
            Assert.Equal(209, line.Baseline, 9);                         // top 200 + 900 / 1000 x 10 pt
            Assert.Equal(209, Assert.Single(line.GlyphRuns).OriginY, 9);
            Assert.Equal((9.0, 3.0, 1.0), (line.Ascent, line.Descent, line.LineGap));
            Assert.Equal(12, line.Height, 9);                            // ascent + descent; the line gap is outside the box
            Assert.Equal(212, line.Bottom, 9);
        }
    }

    [Fact]
    public void Mixed_fonts_share_one_baseline_and_the_line_box_holds_both()
    {
        // The primary font lacks Arabic; itemisation sends the Arabic word to the fallback, which is taller.
        var layout = new LineLayout(new FakeShaper().Add(LatinOnly, ascent: 800, descent: 200).Add(ArabicOnly, ascent: 1100, descent: 400, lineGap: 100));

        var line = layout.LayoutLine("abc " + Marhaba, 0, 9, Style(fonts: [LatinOnly, ArabicOnly]), DefaultArea);

        Assert.Equal(2, line.GlyphRuns.Length);
        Assert.Equal([Id(LatinOnly), Id(ArabicOnly)], line.GlyphRuns.Select(r => r.Font));
        Assert.All(line.GlyphRuns, run => Assert.Equal(211, run.OriginY, 9));          // ONE baseline: top + the larger ascent
        Assert.Equal((11.0, 4.0, 1.0, 15.0), (line.Ascent, line.Descent, line.LineGap, line.Height));
    }

    [Fact]
    public void The_primary_font_always_takes_part_in_the_line_box_and_an_unused_fallback_never_does()
    {
        var layout = new LineLayout(new FakeShaper().Add(LatinOnly, ascent: 1200, descent: 200).Add(ArabicOnly, ascent: 800, descent: 900));
        var style = Style(fonts: [LatinOnly, ArabicOnly]);

        var onlyFallback = layout.LayoutLine(Marhaba, 0, 5, style, DefaultArea);  // drawn entirely with the fallback
        var onlyPrimary = layout.LayoutLine("abc", 0, 3, style, DefaultArea);     // the fallback is not used

        Assert.Equal(Id(ArabicOnly), Assert.Single(onlyFallback.GlyphRuns).Font);
        Assert.Equal(12, onlyFallback.Ascent, 9);  // the primary's ascent, although no glyph uses it: the line is set in that font
        Assert.Equal(9, onlyFallback.Descent, 9);  // the fallback's descent, because it is used

        Assert.Equal(12, onlyPrimary.Ascent, 9);
        Assert.Equal(2, onlyPrimary.Descent, 9);   // the unused fallback's 9 does not take part
    }

    [Fact]
    public void An_empty_range_is_an_empty_line_with_the_primary_fonts_height()
    {
        var line = LayoutOf("abc", start: 1, length: 0);

        Assert.Empty(line.GlyphRuns);
        Assert.Equal(0, line.Width);
        Assert.Equal((10.0, 208.0), (line.Height, line.Baseline));
        Assert.False(line.Overflows);
        Assert.Equal((1, 0), (line.SourceStart, line.SourceLength));

        Assert.Empty(LayoutOf("").GlyphRuns);
    }

    // ------------------------------------------------------------------ order on the line

    [Fact]
    public void Runs_are_drawn_in_page_order_in_a_left_to_right_paragraph()
    {
        var text = "abc " + Marhaba + " def"; // [0,4) Latin, [4,9) Arabic, [9,13) Latin

        var line = LayoutOf(text);

        var runs = line.GlyphRuns;
        Assert.Equal([0, 4, 9], runs.Select(r => r.SourceStart)); // page order is visual order, left to right
        Assert.Equal([100, 120, 145], runs.Select(r => r.OriginX));
        Assert.All(runs, run => Assert.Same(text, run.SourceText));

        var arabic = runs[1];
        Assert.Equal(GlyphRunDirection.RightToLeft, arabic.Direction);
        Assert.Equal([8, 7, 6, 5, 4], Clusters(arabic));           // the word's LAST letter is its leftmost glyph
        Assert.Equal(Marhaba.Reverse().Select(c => (int)c), GlyphIds(arabic));
        Assert.Equal(165, line.Right, 9);
    }

    [Fact]
    public void Runs_are_drawn_in_page_order_in_a_right_to_left_paragraph()
    {
        // The same text in a right-to-left paragraph: "abc" and "def" become embedded left-to-right runs and the line
        // reads from the right. Not sorted by SourceStart: "def" (logically last) is leftmost.
        var text = "abc " + Marhaba + " def";

        var line = LayoutOf(text, Style(ParagraphDirection.RightToLeft));

        var runs = line.GlyphRuns;
        Assert.Equal([10, 3, 0], runs.Select(r => r.SourceStart));
        Assert.Equal([GlyphRunDirection.LeftToRight, GlyphRunDirection.RightToLeft, GlyphRunDirection.LeftToRight], runs.Select(r => r.Direction));
        Assert.Equal([100, 115, 150], runs.Select(r => r.OriginX));  // "def" 15 pt, the Arabic run with both spaces 35 pt, "abc"
        Assert.Equal("def", runs[0].GetSourceString());
        Assert.Equal("abc", runs[2].GetSourceString());
        Assert.True(line.IsRightToLeft);
    }

    [Fact]
    public void Items_inside_a_right_to_left_run_are_placed_from_right_to_left()
    {
        // ONE right-to-left BiDi run, two fonts: the primary lacks AIN, so the word containing it goes to the fallback -
        // the whole word (fonts are chosen per word). Reading order: marhaba + space (primary), then aalam (fallback).
        var text = Marhaba + " " + Alam; // [0,6) and [6,10)
        var style = Style(ParagraphDirection.RightToLeft, fonts: [ArabicWithoutAin, ArabicOnly]);

        var line = LayoutOf(text, style);

        var runs = line.GlyphRuns;
        Assert.Equal(2, runs.Length);
        Assert.Equal((6, Id(ArabicOnly), 100.0), (runs[0].SourceStart, runs[0].Font, runs[0].OriginX));   // read LAST, so LEFTMOST
        Assert.Equal((0, Id(ArabicWithoutAin), 120.0), (runs[1].SourceStart, runs[1].Font, runs[1].OriginX)); // right after aalam's four glyphs
        Assert.All(runs, run => Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction));
        Assert.Equal(150, line.Right, 9);
    }

    // ------------------------------------------------------------------ what reaches the runs

    [Fact]
    public void Colour_font_size_and_language_reach_every_run()
    {
        var shaper = Shaper();
        var fonts = new ItemizationContext([Primary], language: "ar");
        var style = new LineStyle(fonts, 12, ParagraphDirection.LeftToRight, LineAlignment.Left, new RenderColor(0x1F, 0x29, 0x37, 0x80));

        var line = new LineLayout(shaper).LayoutLine("abc " + Marhaba, 0, 9, style, DefaultArea);

        Assert.Equal(2, line.GlyphRuns.Length);
        Assert.All(line.GlyphRuns, run => Assert.Equal(new RenderColor(0x1F, 0x29, 0x37, 0x80), run.Color));
        Assert.All(line.GlyphRuns, run => Assert.Equal(12, run.FontSize));
        Assert.Equal(["Latn", "Arab"], shaper.Requests.Select(r => r.Script));   // from itemisation, never inferred
        Assert.All(shaper.Requests, request => Assert.Equal("ar", request.Language));
    }

    [Fact]
    public void Language_is_und_when_none_is_given_never_the_process_culture()
    {
        var shaper = Shaper();
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ar-SA");
            new LineLayout(shaper).LayoutLine("abc " + Marhaba, 0, 9, Style(), DefaultArea);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }

        Assert.NotEmpty(shaper.Requests);
        Assert.All(shaper.Requests, request => Assert.Equal("und", request.Language));
    }

    [Fact]
    public void Layout_is_repeatable_and_one_instance_serves_several_threads()
    {
        // Evidence for the stated condition, not a proof: the layout keeps no state between calls, and this shaper allows
        // concurrent calls (the ITextShaper contract).
        var layout = new LineLayout(Shaper());
        var text = "abc " + Marhaba + " def " + MuhammadWithMarks + " 125";
        var style = Style(ParagraphDirection.RightToLeft, LineAlignment.Center);
        var expected = Describe(layout.LayoutLine(text, 0, text.Length, style, DefaultArea));

        var results = new string[8];
        Parallel.For(0, results.Length, i => results[i] = Describe(layout.LayoutLine(text, 0, text.Length, style, DefaultArea)));

        Assert.All(results, result => Assert.Equal(expected, result));
    }

    // ------------------------------------------------------------------ arguments

    [Fact]
    public void Arguments_are_checked()
    {
        var layout = new LineLayout(Shaper());
        var style = Style();
        var pair = U(0x1F600) + "ab";

        Assert.Throws<ArgumentNullException>(() => new LineLayout(null!));
        Assert.Throws<ArgumentNullException>(() => layout.LayoutLine(null!, 0, 0, style, DefaultArea));
        Assert.Throws<ArgumentNullException>(() => layout.LayoutLine("abc", 0, 3, null!, DefaultArea));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", -1, 1, style, DefaultArea));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", 0, -1, style, DefaultArea));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", 2, 2, style, DefaultArea));
        Assert.Throws<ArgumentException>(() => layout.LayoutLine(pair, 1, 2, style, DefaultArea));      // starts inside the pair
        Assert.Throws<ArgumentException>(() => layout.LayoutLine(pair, 0, 1, style, DefaultArea));      // ends inside the pair
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", 0, 3, style, new LineArea(double.NaN, 0, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", 0, 3, style, new LineArea(0, double.PositiveInfinity, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutLine("abc", 0, 3, style, new LineArea(0, 0, -1)));

        var fonts = new ItemizationContext([Primary]);
        Assert.Throws<ArgumentNullException>(() => new LineStyle(null!, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineStyle(fonts, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineStyle(fonts, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineStyle(fonts, 10, (ParagraphDirection)7));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineStyle(fonts, 10, alignment: (LineAlignment)7));
        Assert.Equal(RenderColor.Black, new LineStyle(fonts, 10).Color);
    }

    private static string Describe(LaidOutLine line) =>
        string.Create(CultureInfo.InvariantCulture, $"{line.Left:R} {line.Width:R} {line.Baseline:R} ") + string.Join("|", line.GlyphRuns.Select(run =>
            string.Create(CultureInfo.InvariantCulture, $"{run.Font} {run.OriginX:R},{run.OriginY:R} {run.SourceStart}+{run.SourceLength} {run.Direction} ") +
            string.Join(" ", run.Glyphs.ToArray().Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.GlyphId}@{g.X:R},{g.Y:R}/{g.Cluster}")))));
}
