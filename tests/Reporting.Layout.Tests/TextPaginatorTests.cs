using System.Diagnostics;
using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Pagination of laid-out text (PAG-1) with the fake shaper, so every number is exact: each line box is 10 pt (ascent 8
/// + descent 2) and, with <see cref="Gapped"/>, lines are 2 pt apart - a block laid out at top 200 has its lines at
/// 200, 212, 224, ... The block's frame is left 100, width 5 (one word "a " per line).
/// </summary>
public class TextPaginatorTests
{
    private const double Width = 5;

    /// <summary>A shaper whose primary font has a 200-unit (2 pt) line gap.</summary>
    private static FakeShaper Gapped() => new FakeShaper().Add(Primary, lineGap: 200);

    /// <summary>"a b c d e f" at width 5: six lines of one letter + space, 10 pt boxes 2 pt apart, tops 200 .. 260.</summary>
    private static LaidOutTextBlock SixLines() => BlockOf("a b c d e f", Width, shaper: Gapped());

    private static PageContentArea Area(double top, double height, double width = Width, double left = 100) => new(left, top, width, height);

    private static (int First, int Count)[] Slices(PaginatedTextBlock pages) => [.. pages.Pages.Select(p => (p.FirstLineIndex, p.Lines.Length))];

    // ------------------------------------------------------------------ fitting

    [Fact]
    public void All_lines_that_fit_make_one_page_and_the_block_is_reused_when_already_in_place()
    {
        var block = SixLines();
        Assert.Equal([200.0, 212, 224, 236, 248, 260], block.Lines.Select(l => l.Top));

        var inPlace = TextPaginator.Paginate(block, Area(200, 1000), Area(40, 1000));
        Assert.Equal([(0, 6)], Slices(inPlace));
        Assert.Equal(70, inPlace.Pages[0].UsedHeight);                        // 260 + 10 - 200: boxes and the gaps between them
        Assert.Equal(930, inPlace.Pages[0].RemainingHeight);
        Assert.All(block.Lines.Zip(inPlace.Pages[0].Lines), p => Assert.Same(p.First, p.Second)); // nothing had to move

        var moved = TextPaginator.Paginate(block, Area(80, 1000), Area(40, 1000));
        Assert.Equal([80.0, 92, 104, 116, 128, 140], moved.Pages[0].Lines.Select(l => l.Top));
        Assert.Equal(1, moved.PageCount);
    }

    [Fact]
    public void A_line_that_ends_exactly_at_the_bottom_fits_and_a_hair_less_does_not()
    {
        var block = SixLines();
        var exact = block.Lines[2].Bottom - block.Lines[0].Top;              // 34: three boxes and two gaps
        Assert.Equal(34, exact);

        var fits = TextPaginator.Paginate(block, Area(200, exact), Area(40, exact));
        Assert.Equal([(0, 3), (3, 3)], Slices(fits));
        Assert.Equal(0, fits.Pages[0].RemainingHeight);
        Assert.False(fits.OverflowsVertically);

        var tooSmall = TextPaginator.Paginate(block, Area(200, Math.BitDecrement(exact)), Area(40, Math.BitDecrement(exact)));
        Assert.Equal([(0, 2), (2, 2), (4, 2)], Slices(tooSmall));            // no tolerance: the third line no longer fits
    }

    [Fact]
    public void A_continuation_page_starts_its_first_line_at_the_area_top_without_the_previous_gap()
    {
        var pages = TextPaginator.Paginate(SixLines(), Area(200, 34), Area(40, 34));

        Assert.Equal([(0, 3), (3, 3)], Slices(pages));
        Assert.Equal([40.0, 52, 64], pages.Pages[1].Lines.Select(l => l.Top)); // not 42: the gap between lines 3 and 4 stays behind
        Assert.Equal([48.0, 60, 72], pages.Pages[1].Lines.Select(l => l.Baseline));
        Assert.Equal(34, pages.Pages[1].UsedHeight);
        Assert.Equal([0, 1], pages.Pages.Select(p => p.PageIndex));
    }

    [Fact]
    public void A_longer_block_makes_many_pages_greedily()
    {
        var pages = TextPaginator.Paginate(SixLines(), Area(200, 22), Area(40, 22)); // two lines per page

        Assert.Equal([(0, 2), (2, 2), (4, 2)], Slices(pages));
        Assert.Equal(3, pages.PageCount);
        Assert.All(pages.Pages, p => Assert.Equal(22, p.UsedHeight));
    }

    [Fact]
    public void The_first_page_and_the_continuation_pages_have_their_own_areas()
    {
        // Page 1: top 80, room for one line; continuation pages: top 40, room for four (4 × 10 + 3 × 2 = 46).
        var pages = TextPaginator.Paginate(SixLines(), Area(80, 10), Area(40, 46));

        Assert.Equal([(0, 1), (1, 4), (5, 1)], Slices(pages));
        Assert.Equal(80, pages.Pages[0].Lines[0].Top);
        Assert.Equal([40.0, 52, 64, 76], pages.Pages[1].Lines.Select(l => l.Top));
        Assert.Equal(40, pages.Pages[2].Lines[0].Top);
        Assert.Equal((80.0, 10.0), (pages.Pages[0].Area.Top, pages.Pages[0].Area.Height));
        Assert.Equal((40.0, 46.0), (pages.Pages[2].Area.Top, pages.Pages[2].Area.Height));
    }

    // ------------------------------------------------------------------ edge cases

    [Fact]
    public void Empty_text_is_one_page_with_its_one_empty_line()
    {
        // LAY-2 lays empty text out as one empty line with a line box, so there is always something to place.
        var block = BlockOf("", Width, shaper: Gapped());
        var pages = TextPaginator.Paginate(block, Area(80, 100), Area(40, 100));

        Assert.Single(pages.Pages);
        Assert.Single(pages.Pages[0].Lines);
        Assert.Empty(pages.Pages[0].Lines[0].GlyphRuns);
        Assert.Equal(10, pages.Pages[0].UsedHeight);
    }

    [Fact]
    public void An_explicit_blank_line_takes_its_height()
    {
        var block = BlockOf("A\n\nC", 300, shaper: Gapped());               // three lines: "A", the blank one, "C"
        Assert.Equal(3, block.Lines.Length);
        var pages = TextPaginator.Paginate(block, Area(200, 22, 300), Area(40, 22, 300));

        Assert.Equal([(0, 2), (2, 1)], Slices(pages));                         // the blank line fills page 1 with "A"
        Assert.Empty(pages.Pages[0].Lines[1].GlyphRuns);
        Assert.Equal(22, pages.Pages[0].UsedHeight);
    }

    [Fact]
    public void A_line_taller_than_an_empty_page_is_placed_there_and_reported_and_pagination_moves_on()
    {
        var tiny = TextPaginator.Paginate(SixLines(), Area(200, 5), Area(40, 5));

        Assert.Equal([(0, 1), (1, 1), (2, 1), (3, 1), (4, 1), (5, 1)], Slices(tiny)); // one line per page, none lost
        Assert.All(tiny.Pages, p => Assert.True(p.Overflows));
        Assert.All(tiny.Pages, p => Assert.Equal(5, p.Overflow));
        Assert.All(tiny.Pages, p => Assert.Equal(0, p.RemainingHeight));
        Assert.True(tiny.OverflowsVertically);

        var zero = TextPaginator.Paginate(SixLines(), Area(200, 0), Area(40, 0));   // even a zero-height area makes progress
        Assert.Equal(6, zero.PageCount);

        var firstOnly = TextPaginator.Paginate(SixLines(), Area(200, 5), Area(40, 1000));
        Assert.Equal([(0, 1), (1, 5)], Slices(firstOnly));
        Assert.Equal([true, false], firstOnly.Pages.Select(p => p.Overflows));
    }

    // ------------------------------------------------------------------ what must not change

    [Fact]
    public void Source_ranges_stay_absolute_and_tile_the_block_across_pages()
    {
        var text = "XX a b c d e f YY";
        var block = BlockOf(text, Width, start: 3, length: 11, shaper: Gapped());
        var pages = TextPaginator.Paginate(block, Area(200, 22), Area(40, 22));

        Assert.Equal(block.Lines.Select(l => (l.SourceStart, l.SourceLength)), pages.Pages.SelectMany(p => p.Lines).Select(l => (l.SourceStart, l.SourceLength)));
        Assert.Equal((3, 7), (pages.Pages[0].SourceStart, pages.Pages[0].SourceEnd));
        Assert.Equal(14, pages.Pages[^1].SourceEnd);
        Assert.All(pages.Pages.SelectMany(p => p.Lines), l => Assert.Same(text, l.SourceText));
    }

    [Fact]
    public void A_moved_line_keeps_everything_but_its_vertical_position()
    {
        var block = BlockOf("aa bb cc dd", 10, shaper: Gapped());
        var pages = TextPaginator.Paginate(block, Area(200, 22, 10), Area(40, 22, 10));
        var moved = pages.Pages[1].Lines;

        for (var i = 0; i < moved.Length; i++)
        {
            var before = block.Lines[pages.Pages[1].FirstLineIndex + i];
            var after = moved[i];
            AssertSameLineTranslated(before, after);
            Assert.Equal(40 + 12 * i, after.Top);
        }
    }

    /// <summary>
    /// <paramref name="after"/> is <paramref name="before"/> translated by (<paramref name="deltaX"/>, anything): every
    /// horizontal position moved by exactly deltaX, the baseline wherever the line's new top puts it, nothing else changed.
    /// </summary>
    internal static void AssertSameLineTranslated(LaidOutLine before, LaidOutLine after, double deltaX = 0)
    {
        Assert.NotSame(before, after);
        Assert.Same(before.SourceText, after.SourceText);
        Assert.Equal(
            (before.SourceStart, before.SourceLength, before.SeparatorLength, before.IsRightToLeft, before.Area.Left + deltaX, before.Area.Width),
            (after.SourceStart, after.SourceLength, after.SeparatorLength, after.IsRightToLeft, after.Area.Left, after.Area.Width));
        Assert.Equal(
            (before.Left + deltaX, before.Width, before.HangingWidth, before.Ascent, before.Descent, before.LineGap, before.Height, before.Overflows, before.Overflow),
            (after.Left, after.Width, after.HangingWidth, after.Ascent, after.Descent, after.LineGap, after.Height, after.Overflows, after.Overflow));
        Assert.Equal(before.GlyphRuns.Length, after.GlyphRuns.Length);

        foreach (var (b, a) in before.GlyphRuns.Zip(after.GlyphRuns))
        {
            Assert.NotSame(b, a);
            Assert.Equal((b.Font, b.FontSize, b.OriginX + deltaX, b.Color, b.Direction, b.SourceStart, b.SourceLength, b.AdvanceWidth), (a.Font, a.FontSize, a.OriginX, a.Color, a.Direction, a.SourceStart, a.SourceLength, a.AdvanceWidth));
            Assert.Same(b.SourceText, a.SourceText);
            Assert.Equal(b.Glyphs.ToArray(), a.Glyphs.ToArray());           // ids, clusters and relative positions, all of them
            Assert.Equal(after.Baseline, a.OriginY);                          // the run sits on the moved line's baseline, exactly
        }
    }

    [Fact]
    public void Horizontal_overflow_is_preserved_not_fixed()
    {
        var block = BlockOf("SuperLongUnbreakableIdentifier ab", 20, shaper: Gapped());
        Assert.True(block.Lines[0].Overflows);

        var pages = TextPaginator.Paginate(block, Area(200, 10, 20), Area(40, 10, 20));
        var first = pages.Pages[0].Lines[0];
        Assert.True(first.Overflows);
        Assert.Equal(block.Lines[0].Overflow, first.Overflow);
        Assert.Equal(block.Lines[0].Width, first.Width);
        Assert.False(pages.OverflowsVertically);                              // vertical and horizontal overflow are different things
    }

    [Fact]
    public void An_area_of_another_width_is_rejected_instead_of_silently_reused_but_another_left_edge_is_fine()
    {
        var block = SixLines();

        Assert.Throws<ArgumentException>(() => TextPaginator.Paginate(block, Area(200, 100, width: 4), Area(40, 100)));
        Assert.Throws<ArgumentException>(() => TextPaginator.Paginate(block, Area(200, 100), Area(40, 100, width: 6))); // a narrower or wider continuation page

        // Same width, another left edge: compatible - the lines are translated, not reflowed.
        var shifted = TextPaginator.Paginate(block, Area(200, 1000, left: 90), Area(40, 1000));
        Assert.Equal(90, shifted.Pages[0].Lines[0].Area.Left);
        Assert.Equal(90, shifted.Pages[0].Lines[0].Left);                    // left-aligned content moved with its area (100 → 90)
        TextPaginatorTests.AssertSameLineTranslated(block.Lines[0], shifted.Pages[0].Lines[0], deltaX: -10);

        Assert.Throws<ArgumentOutOfRangeException>(() => TextPaginator.Paginate(block, Area(200, -1), Area(40, 100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextPaginator.Paginate(block, Area(double.NaN, 100), Area(40, 100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextPaginator.Paginate(block, Area(200, 100), Area(40, double.PositiveInfinity)));
        Assert.Throws<ArgumentNullException>(() => TextPaginator.Paginate(null!, Area(200, 100), Area(40, 100)));
    }

    // ------------------------------------------------------------------ immutability and cost

    [Fact]
    public void Paginating_changes_nothing_and_two_paginations_are_independent()
    {
        var block = SixLines();
        var runsBefore = block.Lines.SelectMany(l => l.GlyphRuns).ToArray();
        var topsBefore = block.Lines.Select(l => l.Top).ToArray();

        var narrow = TextPaginator.Paginate(block, Area(80, 22), Area(40, 22));
        var tall = TextPaginator.Paginate(block, Area(80, 1000), Area(40, 1000));

        Assert.Equal(topsBefore, block.Lines.Select(l => l.Top));             // the block is untouched ...
        Assert.Equal(runsBefore, block.Lines.SelectMany(l => l.GlyphRuns));    // ... the same run instances, same origins
        Assert.All(runsBefore.Zip(block.Lines.SelectMany(l => l.GlyphRuns)), p => Assert.Same(p.First, p.Second));
        Assert.Same(block, narrow.Block);
        Assert.Equal(3, narrow.PageCount);
        Assert.Equal(1, tall.PageCount);

        var again = TextPaginator.Paginate(block, Area(80, 22), Area(40, 22)); // the first pagination left no trace
        Assert.Equal(Slices(narrow), Slices(again));
        Assert.Equal(narrow.Pages.SelectMany(p => p.Lines).Select(l => l.Top), again.Pages.SelectMany(p => p.Lines).Select(l => l.Top));
    }

    [Fact]
    public void Pagination_of_thousands_of_lines_is_linear_and_fast()
    {
        var block = BlockOf(string.Join(" ", Enumerable.Repeat("a", 3000)), Width, shaper: Gapped());
        Assert.Equal(3000, block.Lines.Length);

        var stopwatch = Stopwatch.StartNew();
        var pages = TextPaginator.Paginate(block, Area(200, 34), Area(40, 34));
        stopwatch.Stop();

        Assert.Equal(1000, pages.PageCount);
        Assert.Equal(Enumerable.Range(0, 3000), pages.Pages.SelectMany(p => Enumerable.Range(p.FirstLineIndex, p.Lines.Length)));
        Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"{pages.PageCount} pages took {stopwatch.ElapsedMilliseconds} ms");
    }
}
