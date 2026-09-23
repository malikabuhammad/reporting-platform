using Reporting.Layout.Tests.Support;
using Reporting.Text.Bidi;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Multi-line text layout (LAY-2) with the fake shaper, so that every coordinate is arithmetic: each glyph is 5 pt wide,
/// a line box is 8 pt of ascent + 2 pt of descent at 10 pt, the area starts at (100, 200). The real pipeline - HarfBuzz,
/// Amiri, Arabic joining - is exercised by <see cref="TextBoxIntegrationTests"/>.
/// </summary>
public class TextBoxLayoutTests
{
    private static (int Start, int Length)[] Ranges(LaidOutTextBlock block) => [.. block.Lines.Select(l => (l.SourceStart, l.SourceLength))];

    private static int[] ClustersOf(LaidOutLine line) => [.. PlacedGlyphs(line).Select(g => g.Cluster).Order()];

    // ------------------------------------------------------------------ stacking

    [Fact]
    public void A_paragraph_becomes_several_lines_stacked_by_their_font_metrics()
    {
        var block = BlockOf("aaa bbb ccc", 15);

        Assert.Equal([(0, 4), (4, 4), (8, 3)], Ranges(block));
        Assert.Equal([200.0, 210, 220], block.Lines.Select(l => l.Top));       // each top = previous Bottom + LineGap (0)
        Assert.Equal([208.0, 218, 228], block.Lines.Select(l => l.Baseline));  // top + ascent
        Assert.All(block.Lines, l => Assert.Equal(10, l.Height));
        Assert.Equal(200, block.Top);
        Assert.Equal(230, block.Bottom);
        Assert.Equal(30, block.Height);
        Assert.Equal(15, block.Width);
        Assert.False(block.Overflows);
        Assert.Same("aaa bbb ccc", block.SourceText);
    }

    [Fact]
    public void The_line_gap_separates_lines_and_is_not_added_after_the_last()
    {
        // Line gap 200 units = 2 pt: tops 200, 212, 224; the block ends at the last line's bottom, 234.
        var shaper = new FakeShaper().Add(Primary, lineGap: 200);
        var block = BlockOf("aaa bbb ccc", 15, shaper: shaper);

        Assert.Equal([200.0, 212, 224], block.Lines.Select(l => l.Top));
        Assert.All(block.Lines, l => Assert.Equal(2, l.LineGap));
        Assert.Equal(34, block.Height);
    }

    [Fact]
    public void Mixed_fonts_give_each_line_the_largest_metrics_of_its_fonts_and_one_shared_baseline()
    {
        // Latin in LatinOnly (8 / 2 / 0 pt), Arabic in a TALLER fallback (11 / 4 / 1 pt). The Arabic words are on lines 1
        // and 2 - the fallback is used within a line and across the line boundary - and line 3 is Latin only.
        var shaper = new FakeShaper().Add(LatinOnly).Add(ArabicOnly, ascent: 1100, descent: 400, lineGap: 100);
        var style = Style(fonts: [LatinOnly, ArabicOnly]);
        var text = "aa " + Marhaba + " " + Marhaba + " bb\ncc"; // [0,3) "aa ", [3,8) marhaba, 8 space, [9,14) marhaba, [14,17) " bb", 17 LF, [18,20) "cc"

        var block = BlockOf(text, 45, style, shaper: shaper);

        Assert.Equal([(0, 9), (9, 9), (18, 2)], Ranges(block));
        Assert.Equal([11.0, 11, 8], block.Lines.Select(l => l.Ascent));
        Assert.Equal([4.0, 4, 2], block.Lines.Select(l => l.Descent));
        Assert.Equal([1.0, 1, 0], block.Lines.Select(l => l.LineGap));
        Assert.Equal([200.0, 216, 232], block.Lines.Select(l => l.Top));      // 200 + 15 + 1, 216 + 15 + 1
        Assert.Equal([211.0, 227, 240], block.Lines.Select(l => l.Baseline));
        Assert.Equal(42, block.Height);

        // Both fonts on each of the first two lines, all runs on the line's one baseline.
        foreach (var line in block.Lines.Take(2))
        {
            Assert.Equal(2, line.GlyphRuns.Select(r => r.Font).Distinct().Count());
            Assert.All(line.GlyphRuns, run => Assert.Equal(line.Baseline, run.OriginY));
        }
    }

    // ------------------------------------------------------------------ structural breaks

    [Fact]
    public void A_mandatory_break_starts_a_new_line_even_when_more_would_fit_and_is_not_drawn()
    {
        var block = BlockOf("Line one\nLine two", 300);

        Assert.Equal([(0, 9), (9, 8)], Ranges(block));
        Assert.Equal(1, block.Lines[0].SeparatorLength);
        Assert.DoesNotContain(8, ClustersOf(block.Lines[0]));                 // the LF has no glyph
        Assert.Equal([(0, 3), (3, 2)], Ranges(BlockOf("aa" + U(0x2028) + "bb", 300))); // LINE SEPARATOR, inside one BiDi paragraph
    }

    [Fact]
    public void An_empty_line_is_kept_with_a_height_a_baseline_and_a_source_position()
    {
        var block = BlockOf("Line 1\n\nLine 3", 300);

        Assert.Equal([(0, 7), (7, 1), (8, 6)], Ranges(block));
        var empty = block.Lines[1];
        Assert.Empty(empty.GlyphRuns);
        Assert.Equal(1, empty.SeparatorLength);
        Assert.Equal(0, empty.ContentLength);
        Assert.Equal(10, empty.Height);                                       // the primary font's box: an empty line is not discarded
        Assert.Equal(210, empty.Top);
        Assert.Equal(218, empty.Baseline);
        Assert.Equal(220, block.Lines[2].Top);
    }

    [Fact]
    public void CR_LF_is_one_paragraph_separator_never_two_paragraphs()
    {
        var block = BlockOf("A\r\nB", 300);
        Assert.Equal([(0, 3), (3, 1)], Ranges(block));                       // two lines, not three
        Assert.Equal(2, block.Lines[0].SeparatorLength);
        Assert.Equal([0], ClustersOf(block.Lines[0]));                        // neither CR nor LF is drawn
        Assert.Equal(2, BidiResolver.Resolve("A\r\nB", ParagraphDirection.LeftToRight).Paragraphs.Count);

        Assert.Equal([(0, 7), (7, 5)], Ranges(BlockOf("Hello\r\nWorld", 300)));
        Assert.Equal([(0, 3), (3, 2), (5, 1)], Ranges(BlockOf("A\r\n\r\nB", 300)));  // CR LF CR LF: one empty paragraph between
        Assert.Equal([(0, 2), (2, 1), (3, 1)], Ranges(BlockOf("A\n\rB", 300)));      // LF CR is two separators
        Assert.Equal([(0, 2), (2, 1)], Ranges(BlockOf("A\rB", 300)));                // a lone CR
        Assert.Equal([(0, 3)], Ranges(BlockOf("A\r\n", 300)));                       // a final break adds no empty line
    }

    // ------------------------------------------------------------------ whitespace

    [Fact]
    public void Trailing_whitespace_hangs_right_of_a_left_to_right_line_and_is_not_aligned()
    {
        // "aaa " measures 15 pt; its space hangs. Right-aligned in 20 pt the letters end at the right edge, 120.
        var block = BlockOf("aaa bbb", 20, Style(alignment: LineAlignment.Right));
        var first = block.Lines[0];

        Assert.Equal((0, 4), (first.SourceStart, first.SourceLength));        // the space is still in the line's range
        Assert.Equal(15, first.Width);
        Assert.Equal(5, first.HangingWidth);
        Assert.Equal(105, first.Left);
        Assert.Equal(120, first.Right);
        Assert.Equal([(0, 105.0), (1, 110), (2, 115), (3, 120)], PlacedGlyphs(first).Select(g => (g.Cluster, g.X)));  // drawn, beyond the edge
        Assert.Equal(105, block.Lines[1].Left);

        Assert.Equal(102.5, BlockOf("aaa bbb", 20, Style(alignment: LineAlignment.Center)).Lines[0].Left);
    }

    [Fact]
    public void Trailing_whitespace_hangs_left_of_a_right_to_left_line()
    {
        // Rule L1 puts the trailing space at the paragraph's END edge: the left, for a right-to-left paragraph.
        var text = Marhaba + " " + Alam; // [0,5) marhaba, 5 space, [6,10) aalam
        var block = BlockOf(text, 30, Style(ParagraphDirection.RightToLeft, LineAlignment.Right));
        var first = block.Lines[0];

        Assert.Equal((25.0, 5.0, 105.0), (first.Width, first.HangingWidth, first.Left));
        Assert.Equal([(5, 100.0), (4, 105), (3, 110), (2, 115), (1, 120), (0, 125)], PlacedGlyphs(first).Select(g => (g.Cluster, g.X)));
        Assert.Equal(110, block.Lines[1].Left);

        // Left-aligned, the space hangs outside the area on the left and the letters start at its edge.
        var left = BlockOf(text, 30, Style(ParagraphDirection.RightToLeft, LineAlignment.Left)).Lines[0];
        Assert.Equal(100, left.Left);
        Assert.Equal(95, PlacedGlyphs(left)[0].X);
    }

    [Fact]
    public void Leading_whitespace_is_measured_and_drawn_and_nothing_is_trimmed()
    {
        var line = BlockOf("  ab", 300).Lines[0];
        Assert.Equal((20.0, 0.0), (line.Width, line.HangingWidth));
        Assert.Equal([(0, 100.0), (1, 105), (2, 110), (3, 115)], PlacedGlyphs(line).Select(g => (g.Cluster, g.X)));

        var both = BlockOf("  ab  ", 300).Lines[0];
        Assert.Equal((20.0, 10.0), (both.Width, both.HangingWidth));
        Assert.Equal([0, 1, 2, 3, 4, 5], ClustersOf(both));                   // every character drawn, none removed

        // A line of whitespace only is all trailing whitespace: it measures 0 and is still there.
        var spaces = BlockOf("   \nab", 300).Lines[0];
        Assert.Equal((0, 4, 0.0, 15.0), (spaces.SourceStart, spaces.SourceLength, spaces.Width, spaces.HangingWidth));
    }

    // ------------------------------------------------------------------ alignment

    [Theory]
    [InlineData(LineAlignment.Left, 100.0, 100.0)]
    [InlineData(LineAlignment.Center, 100.0, 110.0)]
    [InlineData(LineAlignment.Right, 100.0, 120.0)]
    public void Alignment_applies_to_each_line_on_its_own(LineAlignment alignment, double firstLeft, double secondLeft)
    {
        // "aaaaaa " measures 30 pt, "bb" 10 pt, in 30 pt.
        var block = BlockOf("aaaaaa bb", 30, Style(alignment: alignment));

        Assert.Equal([30.0, 10], block.Lines.Select(l => l.Width));
        Assert.Equal([firstLeft, secondLeft], block.Lines.Select(l => l.Left));
    }

    [Fact]
    public void Right_to_left_text_is_not_right_aligned_unless_asked()
    {
        var block = BlockOf("aaaaaa bb", 30, Style(ParagraphDirection.RightToLeft, LineAlignment.Left));

        Assert.Equal([100.0, 100], block.Lines.Select(l => l.Left));
    }

    // ------------------------------------------------------------------ overflow, soft hyphen, surrogates, ranges

    [Fact]
    public void A_long_unbreakable_token_makes_progress_overflows_and_loses_nothing()
    {
        var token = "INV-" + new string('A', 36);

        var block = BlockOf(token, 20);                                        // "INV-" fits exactly; the A run cannot break
        Assert.Equal([(0, 4), (4, 36)], Ranges(block));
        Assert.Equal([false, true], block.Lines.Select(l => l.Overflows));
        Assert.True(block.Overflows);
        Assert.Equal(180 - 20, block.Overflow);                               // 36 glyphs of 5 pt in 20 pt
        Assert.Equal(Enumerable.Range(0, 40), block.Lines.SelectMany(ClustersOf)); // every character, once, in order

        var unbreakable = BlockOf(new string('A', 40), 10);
        Assert.Equal([(0, 40)], Ranges(unbreakable));
        Assert.Equal(190, unbreakable.Overflow);
    }

    [Fact]
    public void A_soft_hyphen_break_is_not_taken_as_LB1_defines()
    {
        // "abc<SHY>def ghi" at 20 pt: the only break that fits is the conditional one; the word overflows to the space.
        var block = BlockOf("abc" + U(0xAD) + "def ghi", 20);

        Assert.Equal([(0, 8), (8, 3)], Ranges(block));
        Assert.True(block.Lines[0].Overflows);
    }

    [Fact]
    public void Surrogate_pairs_are_never_split_and_clusters_stay_absolute_UTF16()
    {
        // Four CJK Extension B ideographs (two code units each, class ID: a break is allowed between any two).
        var text = U(0x20000, 0x20001, 0x20002, 0x20003);
        var block = BlockOf(text, 10);

        Assert.Equal([(0, 4), (4, 4)], Ranges(block));                       // two code points per line, boundaries between pairs
        Assert.Equal([0, 2], ClustersOf(block.Lines[0]));
        Assert.Equal([4, 6], ClustersOf(block.Lines[1]));
    }

    [Fact]
    public void A_range_inside_a_larger_text_keeps_absolute_indices()
    {
        var block = BlockOf("XX aaa bbb YY", 15, start: 3, length: 7);

        Assert.Equal((3, 7), (block.SourceStart, block.SourceLength));
        Assert.Equal([(3, 4), (7, 3)], Ranges(block));
        Assert.Equal([3, 4, 5, 6], ClustersOf(block.Lines[0]));
        Assert.Equal([7, 8, 9], ClustersOf(block.Lines[1]));
    }

    [Fact]
    public void Empty_text_is_one_empty_line_with_a_height()
    {
        var block = BlockOf("", 100);
        Assert.Equal([(0, 0)], Ranges(block));
        Assert.Equal(10, block.Height);
        Assert.Empty(block.Lines[0].GlyphRuns);

        Assert.Equal([(2, 0)], Ranges(BlockOf("abcd", 100, start: 2, length: 0)));
    }

    // ------------------------------------------------------------------ the contract with LB-1 and LAY-1

    [Theory]
    [InlineData("aaa bbb ccc", 15.0)]
    [InlineData("  lead trail  \n\nx y z", 20.0)]
    [InlineData("SuperLongUnbreakableIdentifier abc", 20.0)]
    [InlineData("a\r\nb\rc\nd", 300.0)]
    public void Lines_are_the_breakers_ranges_laid_out_exactly_as_LineLayout_lays_them_out(string text, double width)
    {
        var block = BlockOf(text, width);

        Assert.Equal(BreakOf(text, width).Select(l => (l.Start, l.Length)), Ranges(block));

        var layout = new LineLayout(Shaper());
        foreach (var line in block.Lines)
        {
            var alone = layout.LayoutLine(text, line.SourceStart, line.SourceLength, Style(), line.Area);
            Assert.Equal((alone.Width, alone.HangingWidth, alone.Left, alone.Baseline, alone.SeparatorLength), (line.Width, line.HangingWidth, line.Left, line.Baseline, line.SeparatorLength));
            Assert.Equal(PlacedGlyphs(alone), PlacedGlyphs(line));
        }
    }

    [Fact]
    public void Laying_out_the_chosen_lines_shapes_nothing_more_than_choosing_them()
    {
        // The chosen candidate's shaping is placed as it is: the text box asks the shaper exactly what the breaker asks.
        var text = "aaa bbb ccc ddd eee";
        var forBlock = Shaper();
        var forBreaker = Shaper();

        BlockOf(text, 15, shaper: forBlock);
        new LineBreaker(forBreaker).BreakLines(text, 0, text.Length, Style(), 15);

        Assert.Equal(forBreaker.Requests.Count, forBlock.Requests.Count);
    }

    // ------------------------------------------------------------------ refusals and arguments

    [Fact]
    public void Tab_is_refused_and_arguments_are_checked()
    {
        var layout = new TextBoxLayout(Shaper());
        var area = new LineArea(0, 0, 100);

        Assert.Throws<NotSupportedException>(() => BlockOf("aa\tbb", 300));
        Assert.Throws<ArgumentNullException>(() => new TextBoxLayout(null!));
        Assert.Throws<ArgumentNullException>(() => layout.LayoutTextBox(null!, 0, 0, Style(), area));
        Assert.Throws<ArgumentNullException>(() => layout.LayoutTextBox("abc", 0, 3, null!, area));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutTextBox("abc", -1, 1, Style(), area));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutTextBox("abc", 2, 2, Style(), area));
        Assert.Throws<ArgumentException>(() => layout.LayoutTextBox(U(0x1F600), 1, 1, Style(), area));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutTextBox("abc", 0, 3, Style(), area with { Width = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutTextBox("abc", 0, 3, Style(), area with { Width = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayoutTextBox("abc", 0, 3, Style(), area with { Top = double.PositiveInfinity }));
    }
}
