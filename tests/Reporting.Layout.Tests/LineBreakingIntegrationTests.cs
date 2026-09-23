using System.Diagnostics;
using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using Reporting.Text.LineBreaking;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Line breaking end to end with the REAL pipeline: UAX #14 opportunities -> width selection measured by HarfBuzz with
/// the pinned Amiri -> each chosen logical range through LineLayout (BiDi, itemisation, shaping, positioning). The
/// ticket's Arabic paragraph and the mixed invoice line, at several widths. Glyph ids are not asserted here - the
/// shaping goldens own them; what is asserted is that nothing is lost, duplicated, reversed or broken illegally.
/// </summary>
public class LineBreakingIntegrationTests
{
    private const double Size = 12;

    [Fact]
    public void Numeric_arabic_paragraph_is_the_text_from_the_ticket()
    {
        Assert.Equal("هذا نص عربي طويل يحتوي على عدة كلمات ويجب تقسيمه إلى أكثر من سطر بطريقة صحيحة", ArabicParagraph);
        Assert.Equal(77, ArabicParagraph.Length);
    }

    [Theory]
    [InlineData(1000.0)]
    [InlineData(200.0)]
    [InlineData(120.0)]
    [InlineData(80.0)]
    [InlineData(40.0)]
    public void Arabic_paragraph_breaks_into_intact_words_that_lay_out_right_to_left(double width)
    {
        using var shaper = new HarfBuzzTextShaper();
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), Size, ParagraphDirection.RightToLeft, LineAlignment.Right);
        var text = ArabicParagraph;
        var layout = new LineLayout(shaper);
        var whole = layout.LayoutLine(text, 0, text.Length, style, new LineArea(0, 0, 10_000)).Width; // the paragraph on one line

        var lines = new LineBreaker(shaper).BreakLines(text, 0, text.Length, style, width);

        // At least as many lines as the paragraph's width demands, and exactly one when it fits.
        Assert.True(lines.Length >= Math.Ceiling(whole / width), $"{lines.Length} lines at {width} pt for {whole:F1} pt of text");
        Assert.Equal(whole <= width, lines.Length == 1);
        AssertTiling(text, lines);
        Assert.All(lines.SkipLast(1), line => Assert.Equal(' ', text[line.End - 1])); // every wrap is after a space: Arabic words stay logically intact
        Assert.All(lines.SkipLast(1), line => Assert.Equal(BreakKind.Wrap, line.BreakKind));
        Assert.Equal(BreakKind.EndOfText, lines[^1].BreakKind);
        if (width >= 40) Assert.DoesNotContain(lines, line => line.IsOverflowing);

        // Each selected range passes directly to LAY-1 and renders with the same fit decision; clusters stay absolute.
        var top = 0.0;
        var covered = new List<int>();
        foreach (var line in lines)
        {
            var laid = layout.LayoutLine(text, line.Start, line.Length, style, new LineArea(0, top, width));

            Assert.Equal(line.IsOverflowing, laid.Overflows);
            Assert.True(laid.Width <= width);
            Assert.True(laid.IsRightToLeft);
            Assert.Equal(width, laid.Right, 9); // right-aligned: the line ends at the right edge
            foreach (var run in laid.GlyphRuns)
            {
                Assert.Same(text, run.SourceText);
                Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
                Assert.All(run.Glyphs.ToArray(), g => Assert.InRange(g.Cluster, line.Start, line.End - 1));
                Assert.DoesNotContain(run.Glyphs.ToArray(), g => g.GlyphId == 0);
                covered.AddRange(Enumerable.Range(run.SourceStart, run.SourceLength));
            }

            top = laid.Bottom + laid.LineGap; // stacking, as a later layout will do it: no overlap between lines
        }

        Assert.Equal(Enumerable.Range(0, text.Length), covered.Order()); // every character drawn exactly once, none lost, none duplicated
    }

    [Theory]
    [InlineData(200.0)]
    [InlineData(120.0)]
    [InlineData(70.0)]
    public void Mixed_bidi_invoice_line_breaks_logically_and_every_line_renders(double width)
    {
        using var shaper = new HarfBuzzTextShaper();
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), Size);
        var text = MixedInvoiceLine;

        var lines = new LineBreaker(shaper).BreakLines(text, 0, text.Length, style, width);

        Assert.True(lines.Length >= 2, $"{lines.Length} lines at {width} pt");
        AssertTiling(text, lines);

        // Logical ranges were chosen before BiDi: no line ends inside the identifier or the amount (unbreakable by UAX #14).
        var identifier = text.IndexOf("INV-2026-00125", StringComparison.Ordinal);
        var amount = text.IndexOf("1,250.75", StringComparison.Ordinal);
        Assert.All(lines.SkipLast(1), line => Assert.False(line.End > identifier && line.End < identifier + 14, $"a line ends inside the identifier at {line.End}"));
        Assert.All(lines.SkipLast(1), line => Assert.False(line.End > amount && line.End < amount + 8, $"a line ends inside the amount at {line.End}"));

        var layout = new LineLayout(shaper);
        var covered = new List<int>();
        foreach (var line in lines)
        {
            var laid = layout.LayoutLine(text, line.Start, line.Length, style, new LineArea(0, 0, width));

            Assert.Equal(line.IsOverflowing, laid.Overflows);
            Assert.NotEmpty(laid.GlyphRuns);
            foreach (var run in laid.GlyphRuns)
            {
                Assert.Same(text, run.SourceText);
                covered.AddRange(Enumerable.Range(run.SourceStart, run.SourceLength));
                if (run.Direction == GlyphRunDirection.LeftToRight)
                {
                    // Latin text is not reversed: glyph X grows with the cluster inside every LTR run.
                    var glyphs = run.Glyphs.ToArray();
                    Assert.True(glyphs.Zip(glyphs.Skip(1)).All(pair => pair.Second.Cluster >= pair.First.Cluster && pair.Second.X >= pair.First.X));
                }
            }
        }

        Assert.Equal(Enumerable.Range(0, text.Length), covered.Order());
    }

    // ------------------------------------------------------------------ SOFT HYPHEN with the real shaper

    [Fact]
    public void A_soft_hyphen_whose_break_is_not_taken_draws_nothing_and_has_no_width()
    {
        // The invisibility is HarfBuzz's default-ignorable handling (pinned 14.2.1): the soft hyphen becomes the font's
        // blank space glyph with zero advance. Nothing in our code special-cases U+00AD; this test pins the behaviour.
        using var shaper = new HarfBuzzTextShaper();
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), Size);
        var layout = new LineLayout(shaper);
        var area = new LineArea(0, 0, 1000);
        var shy = "co" + U(0xAD) + "op";
        var spaceGlyph = layout.LayoutLine(" ", 0, 1, style, area).GlyphRuns.Single().Glyphs[0].GlyphId;

        var withShy = layout.LayoutLine(shy, 0, shy.Length, style, area);
        var without = layout.LayoutLine("coop", 0, 4, style, area);

        // Exactly the width of the word without it: no advance, and kerning across it is unchanged.
        Assert.Equal(without.Width, withShy.Width);
        var glyphs = withShy.GlyphRuns.Single().Glyphs.ToArray();
        var softHyphen = Assert.Single(glyphs, g => g.Cluster == 2);
        Assert.Equal(spaceGlyph, softHyphen.GlyphId);                                        // a blank glyph, never a hyphen
        Assert.Equal(softHyphen.X, glyphs.Single(g => g.Cluster == 3).X);                    // zero advance
        var visible = glyphs.Where(g => g.Cluster != 2).Select(g => (g.GlyphId, g.X)).ToArray();
        Assert.Equal(without.GlyphRuns.Single().Glyphs.ToArray().Select(g => (g.GlyphId, g.X)).ToArray(), visible);

        // And the breaker does not take the break when the word fits, not even at the word's exact width.
        Assert.Equal([new BrokenLine(0, 5, BreakKind.EndOfText, false)], new LineBreaker(shaper).BreakLines(shy, 0, shy.Length, style, without.Width).ToArray());
    }

    [Fact]
    public void A_soft_hyphen_break_that_only_seems_to_fit_is_not_taken_the_word_overflows()
    {
        // Why the V1 policy exists: shaping source[..SHY] gives "co" + an invisible zero-advance glyph, exactly as wide
        // as "co" - HarfBuzz shapes the characters it is given and creates no hyphenation presentation. At that width
        // the break would "fit" only because its presentation is missing, so it is not taken: the word overflows whole.
        using var shaper = new HarfBuzzTextShaper();
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), Size);
        var layout = new LineLayout(shaper);
        var area = new LineArea(0, 0, 1000);
        var shy = "co" + U(0xAD) + "op";
        var co = layout.LayoutLine("co", 0, 2, style, area).Width;
        Assert.Equal(co, layout.LayoutLine(shy, 0, 3, style, area).Width); // the incomplete measurement the policy refuses to trust

        var lines = new LineBreaker(shaper).BreakLines(shy, 0, shy.Length, style, co);

        Assert.Equal([new BrokenLine(0, 5, BreakKind.EndOfText, true)], lines.ToArray());
        Assert.Equal(LineBreakKind.ConditionalHyphen, LineBreakResolver.Resolve(shy).Opportunities[0].Kind); // still reported by layer A
        Assert.True(layout.LayoutLine(shy, 0, 5, style, new LineArea(0, 0, co)).Overflows);                 // and the layout agrees
    }

    [Fact]
    public void A_moderate_paragraph_breaks_in_reasonable_time()
    {
        // Sanity, not a benchmark: the simple algorithm shapes every candidate of a line from the line's start. Ten
        // copies of the Arabic paragraph (770 characters, 160 words) at a width that gives about 20 lines.
        using var shaper = new HarfBuzzTextShaper();
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), Size, ParagraphDirection.RightToLeft);
        var text = string.Join(" ", Enumerable.Repeat(ArabicParagraph, 10));
        var breaker = new LineBreaker(shaper);
        breaker.BreakLines(text, 0, text.Length, style, 200); // warm-up: JIT and font loading

        var stopwatch = Stopwatch.StartNew();
        var lines = breaker.BreakLines(text, 0, text.Length, style, 200);
        stopwatch.Stop();

        Assert.InRange(lines.Length, 15, 40);
        AssertTiling(text, lines);
        Assert.True(stopwatch.ElapsedMilliseconds < 2000, $"{lines.Length} lines took {stopwatch.ElapsedMilliseconds} ms");
    }

    private static void AssertTiling(string text, IReadOnlyList<BrokenLine> lines)
    {
        Assert.Equal(0, lines[0].Start);
        Assert.Equal(text.Length, lines[^1].End);
        Assert.All(lines.Zip(lines.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
        Assert.All(lines, line => Assert.True(line.Length > 0));
    }
}
