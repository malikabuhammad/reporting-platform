using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// PAG-1 on the REAL pipeline: text → TextBoxLayout (BiDi, UAX #14, itemisation, HarfBuzz with the pinned Amiri,
/// positioning, stacking) → LaidOutTextBlock → TextPaginator → page slices. What must hold: pagination shapes nothing,
/// breaks nothing, and every line on a page is its laid-out line, translated (vertically, and horizontally when the
/// page's left edge differs).
/// </summary>
public sealed class TextPaginatorIntegrationTests : IDisposable
{
    private readonly HarfBuzzTextShaper _harfBuzz = new();

    public void Dispose() => _harfBuzz.Dispose();

    private static readonly string ThreeArabicParagraphs = string.Join(" ", Enumerable.Repeat(ArabicParagraph, 3));

    private static PageContentArea Area(LaidOutTextBlock block, double top, double height) => new(block.Area.Left, top, block.Area.Width, height);

    private static void AssertLinesAreTheBlocksLinesMoved(LaidOutTextBlock block, PaginatedTextBlock pages)
    {
        var placed = pages.Pages.SelectMany(p => p.Lines.Select(line => (Line: line, DeltaX: p.Area.Left - block.Area.Left))).ToArray();
        Assert.Equal(block.Lines.Length, placed.Length);                      // every line placed once, in order, none added
        for (var i = 0; i < placed.Length; i++)
        {
            if (!ReferenceEquals(block.Lines[i], placed[i].Line)) TextPaginatorTests.AssertSameLineTranslated(block.Lines[i], placed[i].Line, placed[i].DeltaX);
        }

        foreach (var page in pages.Pages)
        {
            Assert.Equal(page.Area.Top, page.Lines[0].Top);                   // the page's first line box starts at the area top
            Assert.All(page.Lines, line => Assert.True(line.Bottom <= page.Area.Top + page.Area.Height + 1e-9 || page.Lines.Length == 1));
        }
    }

    [Fact]
    public void An_arabic_block_is_paginated_without_shaping_or_breaking_anything()
    {
        var counting = new CountingShaper(_harfBuzz);
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), 12, ParagraphDirection.RightToLeft, LineAlignment.Right);
        var block = new TextBoxLayout(counting).LayoutTextBox(ThreeArabicParagraphs, 0, ThreeArabicParagraphs.Length, style, new LineArea(50, 100, 150));
        var shapedByLayout = counting.Calls;
        Assert.True(block.Lines.Length >= 7, $"{block.Lines.Length} lines");

        // Page 1 (top 80) holds exactly three lines; continuation pages (top 40) exactly four - sized from the block's own
        // coordinates, which is how the fit is decided (no tolerance).
        var pages = TextPaginator.Paginate(block,
            Area(block, 80, block.Lines[2].Bottom - block.Lines[0].Top),
            Area(block, 40, block.Lines[6].Bottom - block.Lines[3].Top));

        Assert.Equal(shapedByLayout, counting.Calls);                         // pagination asked the shaper for nothing
        Assert.True(pages.PageCount >= 3, $"{pages.PageCount} pages");
        Assert.Equal(3, pages.Pages[0].Lines.Length);
        Assert.Equal(4, pages.Pages[1].Lines.Length);
        Assert.False(pages.OverflowsVertically);
        AssertLinesAreTheBlocksLinesMoved(block, pages);

        foreach (var run in pages.Pages.SelectMany(p => p.Lines).SelectMany(l => l.GlyphRuns))
        {
            Assert.Same(ThreeArabicParagraphs, run.SourceText);
            Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
        }

        // One hair less on page 1 and its third line moves to page 2.
        var tighter = TextPaginator.Paginate(block, Area(block, 80, Math.BitDecrement(block.Lines[2].Bottom - block.Lines[0].Top)), Area(block, 40, 1000));
        Assert.Equal(2, tighter.Pages[0].Lines.Length);
    }

    [Fact]
    public void Pages_with_another_left_edge_translate_the_lines_horizontally_without_any_layout_work()
    {
        // Laid out at left 20, width 200; page 1 at left 40 (+20), continuation pages at left 65 (+45), same width.
        var counting = new CountingShaper(_harfBuzz);
        var style = new LineStyle(new ItemizationContext([LatinOnly, Amiri.Value]), 12, ParagraphDirection.RightToLeft, LineAlignment.Right);
        var text = ThreeArabicParagraphs + " " + MixedInvoiceLine;
        var block = new TextBoxLayout(counting).LayoutTextBox(text, 0, text.Length, style, new LineArea(20, 100, 200));
        var shapedByLayout = counting.Calls;
        var twoLines = block.Lines[1].Bottom - block.Lines[0].Top;

        var pages = TextPaginator.Paginate(block, new PageContentArea(40, 80, 200, twoLines), new PageContentArea(65, 40, 200, twoLines));

        Assert.Equal(shapedByLayout, counting.Calls);                         // no shaping, hence no line breaking or itemisation either
        Assert.True(pages.PageCount >= 3, $"{pages.PageCount} pages");
        AssertLinesAreTheBlocksLinesMoved(block, pages);                     // ids, clusters, sources, fonts, relative positions, widths

        foreach (var page in pages.Pages)
        {
            var deltaX = page.PageIndex == 0 ? 20.0 : 45.0;
            for (var i = 0; i < page.Lines.Length; i++)
            {
                var before = block.Lines[page.FirstLineIndex + i];
                var after = page.Lines[i];
                Assert.Equal(page.Area.Top + (before.Top - block.Lines[page.FirstLineIndex].Top), after.Top);   // Y translation
                Assert.Equal(before.Right + deltaX, after.Right, 9);                                          // still right-aligned in the moved area
                foreach (var (b, a) in before.GlyphRuns.Zip(after.GlyphRuns))
                {
                    Assert.Equal(b.OriginX + deltaX, a.OriginX);                                              // +20 on page 1, +45 after
                    Assert.Equal(b.OriginY + (after.Top - before.Top), a.OriginY, 9);
                    Assert.Equal(b.Glyphs.ToArray(), a.Glyphs.ToArray());
                }
            }
        }
    }

    [Fact]
    public void A_page_one_point_narrower_than_the_layout_width_is_rejected()
    {
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), 12, ParagraphDirection.RightToLeft);
        var block = new TextBoxLayout(_harfBuzz).LayoutTextBox(ArabicParagraph, 0, ArabicParagraph.Length, style, new LineArea(20, 100, 200));

        var error = Assert.Throws<ArgumentException>(() => TextPaginator.Paginate(block, new PageContentArea(20, 80, 199, 500), new PageContentArea(20, 40, 200, 500)));
        Assert.Contains("width", error.Message);
        Assert.Throws<ArgumentException>(() => TextPaginator.Paginate(block, new PageContentArea(20, 80, 200, 500), new PageContentArea(20, 40, 199, 500)));
    }

    [Fact]
    public void Mixed_bidi_and_mixed_fonts_keep_their_runs_fonts_and_directions_across_pages()
    {
        var style = new LineStyle(new ItemizationContext([LatinOnly, Amiri.Value]), 12);
        var text = MixedInvoiceLine + "\n" + MixedInvoiceLine;
        var block = new TextBoxLayout(_harfBuzz).LayoutTextBox(text, 0, text.Length, style, new LineArea(50, 100, 100));
        var lineHeight = block.Lines.Max(l => l.Height);

        var pages = TextPaginator.Paginate(block, Area(block, 80, 2 * lineHeight), Area(block, 40, 2 * lineHeight));

        Assert.True(pages.PageCount >= 3, $"{pages.PageCount} pages for {block.Lines.Length} lines");
        AssertLinesAreTheBlocksLinesMoved(block, pages);

        var before = block.Lines.SelectMany(l => l.GlyphRuns).ToArray();
        var after = pages.Pages.SelectMany(p => p.Lines).SelectMany(l => l.GlyphRuns).ToArray();
        Assert.Equal(before.Select(r => (r.Font, r.Direction, r.SourceStart, r.SourceLength)), after.Select(r => (r.Font, r.Direction, r.SourceStart, r.SourceLength)));
        Assert.Contains(after, r => r.Font == FontResourceId.Parse(Amiri.Value.Id));
        Assert.Contains(after, r => r.Font == FontResourceId.Parse(LatinOnly.Id));
        Assert.Contains(after, r => r.Direction == GlyphRunDirection.RightToLeft);
        Assert.Contains(after, r => r.Direction == GlyphRunDirection.LeftToRight);
    }
}
