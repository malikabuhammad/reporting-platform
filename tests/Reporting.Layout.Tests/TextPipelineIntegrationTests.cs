using System.Collections.Immutable;
using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// The first production end-to-end text pipeline, with the REAL parts: BidiResolver -> visual BidiRuns -> TextItemizer ->
/// HarfBuzzTextShaper (pinned Amiri, and synthetic fonts for fallback) -> LineLayout -> DrawGlyphRun -> RenderedDocument.
/// The ticket's three strings, Arabic marks, mixed fonts, mixed items inside one right-to-left run, an offset range,
/// and the separator rule with a real font. Nothing is bypassed and nothing is faked.
/// </summary>
public class TextPipelineIntegrationTests
{
    private const double Size = 12;

    /// <summary>Amiri at 12 pt: ascent 1124 / 1000 × 12, descent 634 / 1000 × 12.</summary>
    private const double AmiriAscent = 13.488, AmiriDescent = 7.608;

    [Fact]
    public void Numeric_test_strings_are_the_texts_from_the_ticket()
    {
        Assert.Equal("مرحبا بكم في منصة التقارير", ArabicSentence);
        Assert.Equal("Invoice INV-2026-00125", LatinInvoice);
        Assert.Equal("Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD", MixedInvoiceLine);
    }

    [Fact]
    public void Arabic_sentence_one_right_to_left_run_on_one_baseline_with_absolute_clusters()
    {
        using var shaper = new HarfBuzzTextShaper();

        var line = LayoutLine(shaper, ArabicSentence, ParagraphDirection.RightToLeft);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
        Assert.True(line.IsRightToLeft);
        Assert.Same(ArabicSentence, run.SourceText);
        Assert.Equal((0, 26), (run.SourceStart, run.SourceLength));

        var glyphs = run.Glyphs.ToArray();
        Assert.True(glyphs.Length >= 20);                                   // shaped: real glyphs, in visual order
        Assert.DoesNotContain(glyphs, g => g.GlyphId == 0);                 // the font has every character
        Assert.All(glyphs, g => Assert.True(double.IsFinite(g.X) && double.IsFinite(g.Y)));
        Assert.All(glyphs, g => Assert.InRange(g.Cluster, 0, 25));          // absolute UTF-16 indices into the sentence
        Assert.Equal(glyphs.Select(g => g.Cluster).OrderDescending(), glyphs.Select(g => g.Cluster)); // non-increasing: RTL visual order
        Assert.Equal(25, glyphs[0].Cluster);                                // the leftmost glyph is the LAST letter
        Assert.Equal(0, glyphs[^1].Cluster);

        Assert.Equal(200 + AmiriAscent, line.Baseline, 9);                  // one baseline, from the font's metrics
        Assert.Equal(line.Baseline, run.OriginY, 9);
        Assert.Equal((AmiriAscent, AmiriDescent), (Math.Round(line.Ascent, 9), Math.Round(line.Descent, 9)));
        Assert.Equal(Direct(shaper, ArabicSentence, 0, 26, RunDirection.RightToLeft, "Arab").AdvanceWidth, line.Width, 9);
        Assert.Equal(100, line.Left, 9);
    }

    [Fact]
    public void Latin_invoice_line_one_left_to_right_run_with_increasing_clusters_and_positions()
    {
        using var shaper = new HarfBuzzTextShaper();

        var line = LayoutLine(shaper, LatinInvoice, ParagraphDirection.LeftToRight);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(GlyphRunDirection.LeftToRight, run.Direction);
        var glyphs = run.Glyphs.ToArray();
        Assert.Equal(Enumerable.Range(0, LatinInvoice.Length), glyphs.Select(g => g.Cluster)); // one glyph per character, in order
        Assert.DoesNotContain(glyphs, g => g.GlyphId == 0);
        Assert.True(glyphs.Zip(glyphs.Skip(1)).All(pair => pair.Second.X > pair.First.X));       // the pen moves right
        Assert.Equal(Direct(shaper, LatinInvoice, 0, LatinInvoice.Length, RunDirection.LeftToRight, "Latn").AdvanceWidth, line.Width, 9);
        Assert.Equal(200 + AmiriAscent, run.OriginY, 9);
    }

    [Fact]
    public void Mixed_invoice_line_runs_in_visual_order_with_x_progression_and_untouched_source_ranges()
    {
        using var shaper = new HarfBuzzTextShaper();

        var line = LayoutLine(shaper, MixedInvoiceLine, ParagraphDirection.LeftToRight);

        // Three directional runs, in page order: Latin, the Arabic phrase, Latin.
        var runs = line.GlyphRuns;
        Assert.Equal([0, 25, 41], runs.Select(r => r.SourceStart));
        Assert.Equal([GlyphRunDirection.LeftToRight, GlyphRunDirection.RightToLeft, GlyphRunDirection.LeftToRight], runs.Select(r => r.Direction));

        // Physical X progression: each run starts where the previous one ends; the line ends at Left + Width.
        Assert.Equal(100, runs[0].OriginX, 9);
        Assert.Equal(runs[0].OriginX + runs[0].AdvanceWidth, runs[1].OriginX, 9);
        Assert.Equal(runs[1].OriginX + runs[1].AdvanceWidth, runs[2].OriginX, 9);
        Assert.Equal(runs[2].OriginX + runs[2].AdvanceWidth, line.Right, 9);
        Assert.All(runs, run => Assert.Equal(line.Baseline, run.OriginY, 9));

        // Logical source ranges are unchanged: the same string, the same absolute ranges, every character covered once.
        Assert.All(runs, run => Assert.Same(MixedInvoiceLine, run.SourceText));
        Assert.Equal("Invoice INV-2026-00125 - ", runs[0].GetSourceString());
        Assert.Equal(AlAmeel + " " + Ahmad + " " + Muhammad, runs[1].GetSourceString());
        Assert.Equal(" - Total 1,250.75 JOD", runs[2].GetSourceString());
        Assert.Equal(Enumerable.Range(0, MixedInvoiceLine.Length), runs.SelectMany(r => Enumerable.Range(r.SourceStart, r.SourceLength)).Order());

        // The Latin identifier is not reversed: inside its run, glyph X grows with the cluster, character by character.
        var identifier = runs[0].Glyphs.ToArray().Where(g => g.Cluster >= 8 && g.Cluster < 22).ToArray(); // "INV-2026-00125"
        Assert.Equal(Enumerable.Range(8, 14), identifier.Select(g => g.Cluster));
        Assert.True(identifier.Zip(identifier.Skip(1)).All(pair => pair.Second.X > pair.First.X));

        // The Arabic phrase reads from the right: clusters fall along the array.
        var arabic = runs[1].Glyphs.ToArray();
        Assert.Equal(arabic.Select(g => g.Cluster).OrderDescending(), arabic.Select(g => g.Cluster));
        Assert.DoesNotContain(runs.SelectMany(r => r.Glyphs.ToArray()), g => g.GlyphId == 0);
    }

    [Fact]
    public void Mixed_fonts_from_itemisation_share_one_baseline_and_the_line_box_holds_both()
    {
        // The primary font is synthetic and Latin-only (ascent 800, descent 200); the Arabic word falls back to Amiri
        // (ascent 1124, descent 634). Two runs, two font identities, one baseline, a line box that fits the taller font.
        using var shaper = new HarfBuzzTextShaper();

        var line = LayoutLine(shaper, "Invoice " + Marhaba, ParagraphDirection.LeftToRight, fonts: [LatinOnly, Amiri.Value]);

        var runs = line.GlyphRuns;
        Assert.Equal([Id(LatinOnly), Id(Amiri.Value)], runs.Select(r => r.Font));
        Assert.Equal(["Invoice ", Marhaba], runs.Select(r => r.GetSourceString()));
        Assert.All(runs, run => Assert.Equal(200 + AmiriAscent, run.OriginY, 9));
        Assert.Equal((AmiriAscent, AmiriDescent), (Math.Round(line.Ascent, 9), Math.Round(line.Descent, 9)));
        Assert.Equal(runs[0].OriginX + runs[0].AdvanceWidth, runs[1].OriginX, 9);
        Assert.DoesNotContain(runs.SelectMany(r => r.Glyphs.ToArray()), g => g.GlyphId == 0);
    }

    [Fact]
    public void Mixed_items_inside_one_right_to_left_run_are_placed_from_right_to_left()
    {
        // Verified with the production APIs first: this text is ONE right-to-left BidiRun that itemisation splits into
        // TWO items (the primary font lacks AIN, so the second word goes to Amiri), in LOGICAL order. Page order is the
        // reverse: the item read first is rightmost. Sorting items by Start would draw them the wrong way round.
        using var shaper = new HarfBuzzTextShaper();
        var text = Marhaba + " " + Alam; // [0,6) marhaba + space, [6,10) aalam
        var fonts = new ItemizationContext([ArabicWithoutAin, Amiri.Value]);

        var bidiRun = Assert.Single(BidiResolver.Resolve(text, ParagraphDirection.RightToLeft).GetVisualRuns(0, text.Length));
        Assert.True(bidiRun.IsRightToLeft);
        var items = new TextItemizer(text, fonts).Itemize(bidiRun);
        Assert.Equal([(0, ArabicWithoutAin), (6, Amiri.Value)], items.Select(i => (i.Start, i.Font)));

        var line = new LineLayout(shaper).LayoutLine(text, 0, text.Length, new LineStyle(fonts, Size, ParagraphDirection.RightToLeft), DefaultArea);

        var runs = line.GlyphRuns;
        Assert.Equal(2, runs.Length);
        Assert.Equal((6, Id(Amiri.Value)), (runs[0].SourceStart, runs[0].Font));            // read last: leftmost
        Assert.Equal((0, Id(ArabicWithoutAin)), (runs[1].SourceStart, runs[1].Font));
        Assert.Equal(100, runs[0].OriginX, 9);
        Assert.Equal(runs[0].OriginX + runs[0].AdvanceWidth, runs[1].OriginX, 9);
        Assert.Equal(runs[1].OriginX + runs[1].AdvanceWidth, line.Right, 9);
        Assert.All(runs, run => Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction));
        Assert.All(runs, run => Assert.Equal(line.Baseline, run.OriginY, 9));
        Assert.DoesNotContain(runs.SelectMany(r => r.Glyphs.ToArray()), g => g.GlyphId == 0);
    }

    [Fact]
    public void Arabic_marks_harfbuzz_offsets_become_final_glyph_coordinates()
    {
        using var shaper = new HarfBuzzTextShaper();

        var line = LayoutLine(shaper, MuhammadWithMarks, ParagraphDirection.RightToLeft);

        // Independent expectation: the same pen walk over the shaper's own output for the same item.
        var direct = Direct(shaper, MuhammadWithMarks, 0, 8, RunDirection.RightToLeft, "Arab");
        var run = Assert.Single(line.GlyphRuns);
        var glyphs = run.Glyphs.ToArray();
        Assert.Equal(direct.GlyphCount, glyphs.Length);
        long pen = 0;
        for (var i = 0; i < glyphs.Length; i++)
        {
            var shaped = direct.Glyphs[i];
            Assert.Equal(shaped.GlyphId, glyphs[i].GlyphId);
            Assert.Equal(shaped.Cluster, glyphs[i].Cluster);
            Assert.Equal((pen + shaped.OffsetX) * direct.Scale, glyphs[i].X, 9);
            Assert.Equal(-shaped.OffsetY * direct.Scale, glyphs[i].Y, 9);
            pen += shaped.AdvanceX;
        }

        Assert.Contains(glyphs, g => g.Y < 0);                                           // a raised mark
        Assert.Contains(direct.Glyphs.ToArray(), g => g.AdvanceX == 0 && g.OffsetX != 0); // positioned by GPOS, not by the pen
        Assert.Equal(4, glyphs.Select(g => g.Cluster).Distinct().Count());               // four clusters: base + marks stay together
        Assert.Equal(direct.AdvanceWidth, run.AdvanceWidth, 9);
    }

    [Fact]
    public void A_range_inside_a_larger_text_keeps_absolute_clusters_and_sees_its_context()
    {
        using var shaper = new HarfBuzzTextShaper();
        var text = "ABC " + Marhaba + " XYZ"; // the Arabic word is [4, 9)

        var line = LayoutLine(shaper, text, ParagraphDirection.LeftToRight, start: 4, length: 5);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Same(text, run.SourceText);
        Assert.Equal((4, 5), (run.SourceStart, run.SourceLength));
        Assert.Equal([8, 7, 6, 5, 4], Clusters(run));
        Assert.Equal(100, run.OriginX, 9);                                              // only the range is laid out
        Assert.Equal(GlyphIds(run), Direct(shaper, text, 4, 5, RunDirection.RightToLeft, "Arab").Glyphs.ToArray().Select(g => g.GlyphId));
    }

    [Fact]
    public void A_structural_hard_break_is_not_drawn_with_a_real_font()
    {
        using var shaper = new HarfBuzzTextShaper();

        // The evidence that it matters: shaped, LF and CR are the font's missing glyph - a visible box. (Amiri happens to
        // map U+2028 to a zero-advance glyph; that is the font's business and no reason to hand it a structural break.)
        var shapedAnyway = Direct(shaper, "a\nb", 0, 3, RunDirection.LeftToRight, "Latn");
        Assert.Equal(0, shapedAnyway.Glyphs[1].GlyphId);

        foreach (var (text, separatorLength) in new[] { ("abc\n", 1), ("abc\r\n", 2), ("abc" + U(0x2029), 1), ("abc" + U(0x2028), 1) })
        {
            var line = LayoutLine(shaper, text, ParagraphDirection.LeftToRight);

            var run = Assert.Single(line.GlyphRuns);
            Assert.Equal(3, run.GlyphCount);
            Assert.DoesNotContain(run.Glyphs.ToArray(), g => g.GlyphId == 0);
            Assert.Equal([0, 1, 2], Clusters(run));
            Assert.Equal((text.Length, 3, separatorLength), (line.SourceLength, line.ContentLength, line.SeparatorLength));
        }
    }

    [Fact]
    public void The_runs_of_a_line_make_a_rendered_document_that_carries_font_identities_only()
    {
        using var shaper = new HarfBuzzTextShaper();
        var line = LayoutLine(shaper, MixedInvoiceLine, ParagraphDirection.LeftToRight);

        var document = new RenderedDocument([new RenderedPage(595.2756, 841.8898, line.GlyphRuns)]);

        Assert.Equal(3, Assert.Single(document.Pages).Commands.Length);
        Assert.Equal(Id(Amiri.Value), Assert.Single(document.FontResources));
        Assert.IsType<ImmutableArray<FontResourceId>>(document.FontResources); // identities: the bytes stay with the FontFace the host owns
    }

    private static LaidOutLine LayoutLine(
        HarfBuzzTextShaper shaper, string text, ParagraphDirection direction, FontFace[]? fonts = null, int start = 0, int? length = null) =>
        new LineLayout(shaper).LayoutLine(text, start, length ?? text.Length - start, new LineStyle(new ItemizationContext(fonts ?? [Amiri.Value]), Size, direction), DefaultArea);

    /// <summary>The shaper's own result for one item, to compare layout's output against.</summary>
    private static ShapedRun Direct(ITextShaper shaper, string text, int start, int length, RunDirection direction, string script) =>
        shaper.Shape(new ShapingRequest { Text = text, Start = start, Length = length, Direction = direction, Font = Amiri.Value, FontSize = Size, Script = script, Language = "und" });
}
