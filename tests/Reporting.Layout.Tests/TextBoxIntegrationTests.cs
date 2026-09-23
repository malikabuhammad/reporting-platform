using System.Diagnostics;
using Reporting.Layout.Tests.Support;
using Reporting.Rendering;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// LAY-2 end to end with the REAL pipeline and no fake anywhere: the original logical string → BiDi → UAX #14
/// opportunities → candidate lines shaped by HarfBuzz with the pinned Amiri → the chosen logical range → visual runs →
/// itemisation → the same shaped runs positioned → lines stacked → DrawGlyphRuns in points.
///
/// JOINING is checked without knowing Amiri's glyph ids: every word of a wrapped block must have exactly the glyphs it has
/// when the whole paragraph is laid out on ONE line - a line boundary next to it changed nothing.
/// </summary>
public sealed class TextBoxIntegrationTests : IDisposable
{
    private const double Size = 12;

    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private LineStyle Amiri12(ParagraphDirection direction = ParagraphDirection.LeftToRight, LineAlignment alignment = LineAlignment.Left) =>
        new(new ItemizationContext([Amiri.Value]), Size, direction, alignment);

    private LaidOutTextBlock Block(string text, double width, LineStyle style, int start = 0, int? length = null) =>
        new TextBoxLayout(_shaper).LayoutTextBox(text, start, length ?? text.Length - start, style, new LineArea(50, 100, width));

    /// <summary>The glyph ids of the characters [start, end), in page order, as a block drew them.</summary>
    private static int[] GlyphsOf(LaidOutTextBlock block, int start, int end) =>
        [.. block.Lines.SelectMany(PlacedGlyphs).Where(g => g.Cluster >= start && g.Cluster < end).Select(g => g.GlyphId)];

    /// <summary>The word ranges of a text: maximal runs without a space.</summary>
    private static IEnumerable<(int Start, int End)> Words(string text, int start = 0, int? end = null)
    {
        var stop = end ?? text.Length;
        for (var i = start; i < stop;)
        {
            if (text[i] == ' ') { i++; continue; }
            var j = i;
            while (j < stop && text[j] != ' ') j++;
            yield return (i, j);
            i = j;
        }
    }

    private static void AssertTilesAndDrawsEveryCharacterOnce(LaidOutTextBlock block, Func<int, bool>? drawn = null)
    {
        Assert.Equal(block.SourceStart, block.Lines[0].SourceStart);
        Assert.Equal(block.SourceEnd, block.Lines[^1].SourceEnd);
        Assert.All(block.Lines.Zip(block.Lines.Skip(1)), pair => Assert.Equal(pair.First.SourceEnd, pair.Second.SourceStart));

        var expected = Enumerable.Range(block.SourceStart, block.SourceLength).Where(drawn ?? (_ => true));
        var covered = block.Lines.SelectMany(l => l.GlyphRuns).SelectMany(r => Enumerable.Range(r.SourceStart, r.SourceLength));
        Assert.Equal(expected, covered.Order());
    }

    private static void AssertStackedTopToBottom(LaidOutTextBlock block)
    {
        Assert.Equal(block.Area.Top, block.Lines[0].Top);
        Assert.All(block.Lines.Zip(block.Lines.Skip(1)), pair => Assert.Equal(pair.First.Bottom + pair.First.LineGap, pair.Second.Top, 9));
        Assert.All(block.Lines, line => Assert.All(line.GlyphRuns, run => Assert.Equal(line.Baseline, run.OriginY)));
    }

    // ------------------------------------------------------------------ wrapping

    [Fact]
    public void Latin_paragraph_wraps_to_three_or_more_measured_lines()
    {
        var text = "The quick brown fox jumps over the lazy dog while the report engine measures every line it lays out.";
        var block = Block(text, 150, Amiri12());

        Assert.True(block.Lines.Length >= 3, $"{block.Lines.Length} lines");
        Assert.All(block.Lines, line => Assert.True(line.Width <= 150, $"line [{line.SourceStart}, {line.SourceEnd}) is {line.Width} pt"));
        Assert.All(block.Lines.SkipLast(1), line => Assert.Equal(' ', text[line.SourceEnd - 1]));
        Assert.All(block.Lines.SkipLast(1), line => Assert.True(line.HangingWidth > 0));    // the space at each break hangs
        AssertTilesAndDrawsEveryCharacterOnce(block);
        AssertStackedTopToBottom(block);
        Assert.DoesNotContain(block.Lines.SelectMany(PlacedGlyphs), g => g.GlyphId == 0);
    }

    [Fact]
    public void Arabic_paragraph_wraps_right_to_left_with_joining_intact_and_nothing_reversed()
    {
        var text = ArabicParagraph;
        var style = Amiri12(ParagraphDirection.RightToLeft, LineAlignment.Right);
        var block = Block(text, 150, style);
        var unbroken = Block(text, 10_000, style);

        Assert.True(block.Lines.Length >= 3, $"{block.Lines.Length} lines");
        Assert.Single(unbroken.Lines);
        AssertTilesAndDrawsEveryCharacterOnce(block);
        AssertStackedTopToBottom(block);

        // Joining: every word keeps exactly the glyphs it has on one unbroken line.
        foreach (var (start, end) in Words(text))
        {
            Assert.Equal(GlyphsOf(unbroken, start, end), GlyphsOf(block, start, end));
        }

        foreach (var line in block.Lines)
        {
            Assert.True(line.IsRightToLeft);
            Assert.Equal(200, line.Right, 9);                                  // right-aligned: 50 + 150
            Assert.True(line.Width <= 150);
            foreach (var run in line.GlyphRuns)
            {
                Assert.Same(text, run.SourceText);
                Assert.Equal(GlyphRunDirection.RightToLeft, run.Direction);
                var glyphs = run.Glyphs.ToArray();
                Assert.All(glyphs, g => Assert.InRange(g.Cluster, line.SourceStart, line.SourceEnd - 1)); // absolute, inside the line
                Assert.True(glyphs.Zip(glyphs.Skip(1)).All(p => p.Second.Cluster <= p.First.Cluster));   // visual order: logical order read right to left
            }
        }
    }

    [Theory]
    [InlineData(150.0)]
    [InlineData(100.0)]
    public void Mixed_bidi_invoice_line_wraps_logically_and_renders_both_directions_correctly(double width)
    {
        var text = MixedInvoiceLine;
        var block = Block(text, width, Amiri12());
        var unbroken = Block(text, 10_000, Amiri12());

        Assert.True(block.Lines.Length >= 2, $"{block.Lines.Length} lines");
        AssertTilesAndDrawsEveryCharacterOnce(block);
        AssertStackedTopToBottom(block);

        var identifier = text.IndexOf("INV-2026-00125", StringComparison.Ordinal);
        var amount = text.IndexOf("1,250.75", StringComparison.Ordinal);
        Assert.All(block.Lines.SkipLast(1), l => Assert.False(l.SourceEnd > identifier && l.SourceEnd < identifier + 14));
        Assert.All(block.Lines.SkipLast(1), l => Assert.False(l.SourceEnd > amount && l.SourceEnd < amount + 8));

        foreach (var (start, end) in Words(text, 25, 41))                      // the Arabic phrase
        {
            Assert.Equal(GlyphsOf(unbroken, start, end), GlyphsOf(block, start, end));
        }

        foreach (var run in block.Lines.SelectMany(l => l.GlyphRuns))
        {
            var glyphs = run.Glyphs.ToArray();
            var ordered = run.Direction == GlyphRunDirection.LeftToRight
                ? glyphs.Zip(glyphs.Skip(1)).All(p => p.Second.Cluster >= p.First.Cluster)
                : glyphs.Zip(glyphs.Skip(1)).All(p => p.Second.Cluster <= p.First.Cluster);
            Assert.True(ordered, $"run [{run.SourceStart}, {run.SourceStart + run.SourceLength}) {run.Direction}");
        }

        Assert.Contains(block.Lines.SelectMany(l => l.GlyphRuns), r => r.Direction == GlyphRunDirection.RightToLeft);
    }

    // ------------------------------------------------------------------ fonts and metrics

    [Fact]
    public void Mixed_fonts_within_a_line_and_across_a_boundary_give_valid_metrics_and_one_baseline_per_line()
    {
        // Latin in a synthetic font (800 / 200 units), Arabic by fallback in Amiri (1124 / 634): a line with Arabic is
        // taller than a Latin-only line, and all runs of a line sit on its one baseline.
        var style = new LineStyle(new ItemizationContext([LatinOnly, Amiri.Value]), Size);
        var text = "Total " + Marhaba + " " + Bikum + " " + Marhaba + " due\nsoon";
        var block = Block(text, 90, style);

        AssertTilesAndDrawsEveryCharacterOnce(block, drawn: i => text[i] != '\n');
        AssertStackedTopToBottom(block);

        var latinOnly = FontResourceId.Parse(LatinOnly.Id);
        var amiri = FontResourceId.Parse(Amiri.Value.Id);
        var withArabic = block.Lines.Where(l => l.GlyphRuns.Any(r => r.Font == amiri)).ToArray();
        Assert.True(withArabic.Length >= 2, "the Arabic words should span a line boundary");
        Assert.Contains(withArabic, l => l.GlyphRuns.Any(r => r.Font == latinOnly));             // both fonts within one line

        foreach (var line in withArabic)
        {
            Assert.Equal(1.124 * Size, line.Ascent, 9);
            Assert.Equal(0.634 * Size, line.Descent, 9);
        }

        var last = block.Lines[^1];                                           // "soon": Latin only, the primary's metrics
        Assert.DoesNotContain(last.GlyphRuns, r => r.Font == amiri);
        Assert.Equal(0.8 * Size, last.Ascent, 9);
        Assert.Equal(0.2 * Size, last.Descent, 9);
    }

    [Fact]
    public void Arabic_marks_next_to_a_break_stay_with_their_letters()
    {
        var text = string.Join(" ", Enumerable.Repeat(MuhammadWithMarks, 6)); // 8 characters per word, 4 of them marks
        var style = Amiri12(ParagraphDirection.RightToLeft);
        var unbroken = Block(text, 10_000, style);
        var dottedCircle = Block(U(0x25CC), 100, style).Lines[0].GlyphRuns[0].Glyphs[0].GlyphId;

        foreach (var width in new[] { 40.0, 70.0, 100.0 })
        {
            var block = Block(text, width, style);
            Assert.True(block.Lines.Length >= 2);
            AssertTilesAndDrawsEveryCharacterOnce(block);
            Assert.All(block.Lines.SkipLast(1), l => Assert.Equal(' ', text[l.SourceEnd - 1]));   // breaks only between words
            foreach (var (start, end) in Words(text))
            {
                Assert.Equal(GlyphsOf(unbroken, start, end), GlyphsOf(block, start, end));        // marks attached exactly as unbroken
            }

            Assert.DoesNotContain(block.Lines.SelectMany(PlacedGlyphs), g => g.GlyphId == dottedCircle);
        }
    }

    // ------------------------------------------------------------------ structural breaks with a real font

    [Fact]
    public void CR_LF_empty_lines_and_separators_render_no_glyph_at_all()
    {
        var block = Block("A\r\nB\n\n" + Marhaba + "\r\n" + Alam, 300, Amiri12());

        Assert.Equal([(0, 3), (3, 2), (5, 1), (6, 7), (13, 4)], block.Lines.Select(l => (l.SourceStart, l.SourceLength)));
        Assert.Empty(block.Lines[2].GlyphRuns);                                 // the deliberate empty line
        Assert.Equal((1.124 + 0.634) * Size, block.Lines[2].Height, 9);        // with Amiri's line box
        AssertTilesAndDrawsEveryCharacterOnce(block, drawn: i => block.SourceText[i] is not ('\r' or '\n'));
        Assert.DoesNotContain(block.Lines.SelectMany(PlacedGlyphs), g => g.GlyphId == 0);   // no .notdef box anywhere
        AssertStackedTopToBottom(block);
    }

    [Fact]
    public void Leading_whitespace_is_measured_trailing_whitespace_hangs_and_both_are_drawn()
    {
        var style = Amiri12();
        var space = Block(" ", 100, style).Lines[0].HangingWidth;               // one space, by itself: all trailing
        var core = Block("indented text", 1000, style).Lines[0].Width;
        var line = Block("   indented text   ", 1000, style).Lines[0];

        Assert.True(space > 0);
        Assert.Equal(core + 3 * space, line.Width, 9);                          // the three leading spaces count
        Assert.Equal(3 * space, line.HangingWidth, 9);                          // the three trailing ones hang
        AssertTilesAndDrawsEveryCharacterOnce(Block("   indented text   ", 1000, style));
    }

    [Fact]
    public void A_long_unbreakable_token_overflows_and_the_layout_terminates()
    {
        var text = "INV-" + new string('A', 36) + " next";
        var block = Block(text, 60, Amiri12());

        Assert.Equal([(0, 4), (4, 37), (41, 4)], block.Lines.Select(l => (l.SourceStart, l.SourceLength)));
        Assert.Equal([false, true, false], block.Lines.Select(l => l.Overflows));
        AssertTilesAndDrawsEveryCharacterOnce(block);
    }

    // ------------------------------------------------------------------ shaping context at line boundaries

    [Fact]
    public void An_arabic_word_broken_inside_keeps_its_joining_because_the_shaper_sees_the_context()
    {
        // "beh beh <ZERO WIDTH SPACE> beh beh": UAX #14 allows a break after the ZWSP (LB8); ZWSP is transparent to
        // joining (a Cf character), so the four letters are one joined word. At a width that forces the break, each
        // line is shaped with the whole string as context - never as a substring.
        var text = U(0x628, 0x628, 0x200B, 0x628, 0x628);
        var style = Amiri12(ParagraphDirection.RightToLeft);
        var block = Block(text, Block(text, 10_000, style).Width - 0.5, style);

        Assert.Equal([(0, 3), (3, 2)], block.Lines.Select(l => (l.SourceStart, l.SourceLength)));

        foreach (var line in block.Lines)
        {
            var withContext = Shape(text, line.SourceStart, line.ContentLength);
            var isolated = Shape(text.Substring(line.SourceStart, line.ContentLength), 0, line.ContentLength);

            Assert.Equal(withContext, GlyphsOf(block, line.SourceStart, line.SourceEnd));   // what was drawn: the shape in context
            Assert.NotEqual(isolated, withContext);                                         // which an isolated substring would not give
        }

        // The measured width is that of the shapes in context - the fit and the drawing agree.
        var first = block.Lines[0];
        Assert.Equal(first.Width + first.HangingWidth, first.GlyphRuns.Sum(r => r.AdvanceWidth), 9);
    }

    // ------------------------------------------------------------------ line boundary != context boundary; level run = context boundary

    /// <summary>"beh ZWSP beh": two Arabic letters in ONE level run (level 1), joined through the joining-transparent ZWSP; a legal break after the ZWSP.</summary>
    private static readonly string SameLevelRun = U(0x628, 0x200B, 0x628);

    /// <summary>"beh RLE beh PDF": two Arabic letters adjacent in backing store, in DIFFERENT level runs (1 and 3); the embedding controls are transparent to joining.</summary>
    private static readonly string TwoLevelRuns = U(0x628, 0x202B, 0x628, 0x202C);

    private int IsolatedBeh => Shape(U(0x628), 0, 1).Single();

    [Fact]
    public void Within_one_level_run_shaping_context_connects()
    {
        var style = Amiri12(ParagraphDirection.RightToLeft);
        var bidi = BidiResolver.Resolve(SameLevelRun, ParagraphDirection.RightToLeft);
        Assert.Equal(new BidiRun(0, 3, 1), bidi.GetLevelRun(0));              // one level run holds both letters

        var block = Block(SameLevelRun, 10_000, style);                       // unbroken: one line
        Assert.Single(block.Lines);
        Assert.NotEqual(IsolatedBeh, GlyphsOf(block, 0, 1).Single());         // both letters take joined forms
        Assert.NotEqual(IsolatedBeh, GlyphsOf(block, 2, 3).Single());
    }

    [Fact]
    public void A_line_boundary_inside_one_level_run_does_not_cut_the_shaping_context()
    {
        var style = Amiri12(ParagraphDirection.RightToLeft);
        var unbroken = Block(SameLevelRun, 10_000, style);
        var broken = Block(SameLevelRun, unbroken.Width - 0.5, style);        // forces the break after the ZWSP

        Assert.Equal([(0, 2), (2, 1)], broken.Lines.Select(l => (l.SourceStart, l.SourceLength)));

        // Both letters stay JOINED across the line boundary - neither falls back to the isolated form that a line-bounded
        // context (or an isolated substring) gives. Known limit (ADR-014): the context reaches joining, not OpenType
        // lookups spanning the break, so Amiri's pair variants of the unbroken word are not chosen on either line - other
        // joined glyphs are.
        Assert.NotEqual(IsolatedBeh, GlyphsOf(broken, 0, 1).Single());
        Assert.NotEqual(IsolatedBeh, GlyphsOf(broken, 2, 3).Single());
        Assert.Equal(Shape(SameLevelRun, 0, 2), GlyphsOf(broken, 0, 2));       // line 1: its range shaped in its level-run context
        Assert.Equal(Shape(SameLevelRun, 2, 1), GlyphsOf(broken, 2, 3));       // line 2: likewise
    }

    [Fact]
    public void Across_a_level_run_boundary_the_shaping_context_is_clamped_and_does_not_connect()
    {
        var style = Amiri12(ParagraphDirection.RightToLeft);
        var bidi = BidiResolver.Resolve(TwoLevelRuns, ParagraphDirection.RightToLeft);
        Assert.Equal(new BidiRun(0, 2, 1), bidi.GetLevelRun(0));              // beh + RLE (X9-removed, carries level 1)
        Assert.Equal(new BidiRun(2, 2, 3), bidi.GetLevelRun(2));              // beh + PDF at level 3

        var block = Block(TwoLevelRuns, 10_000, style);
        Assert.Single(block.Lines);                                           // one line: this boundary is not a line boundary

        foreach (var letter in new[] { 0, 2 })
        {
            var levelRun = bidi.GetLevelRun(letter);
            var request = new ShapingRequest { Text = TwoLevelRuns, Start = letter, Length = 1, Direction = RunDirection.RightToLeft, Font = Amiri.Value, FontSize = Size, Script = "Arab" };
            var bounded = GlyphIds(request with { ContextStart = levelRun.Start, ContextEnd = levelRun.End }); // what layout sends
            var unbounded = GlyphIds(request);                                                                // the whole string as context

            Assert.NotEqual(unbounded, bounded);                              // the bound changes the shaping: this case discriminates
            Assert.Equal([IsolatedBeh], bounded);                             // bounded: the letter does not join across the level run
            Assert.Equal(bounded, GlyphsOf(block, letter, letter + 1));       // and that is what the laid-out block drew
        }
    }

    private int[] GlyphIds(ShapingRequest request) => [.. _shaper.Shape(request).Glyphs.ToArray().Select(g => g.GlyphId)];

    private int[] Shape(string text, int start, int length) =>
        GlyphIds(new ShapingRequest { Text = text, Start = start, Length = length, Direction = RunDirection.RightToLeft, Font = Amiri.Value, FontSize = Size, Script = "Arab" });

    // ------------------------------------------------------------------ BiDi formatting controls

    [Fact]
    public void Bidi_formatting_controls_stay_in_the_source_but_draw_no_notdef_and_no_ink()
    {
        // Every explicit formatting control - RLE LRE PDF, RLI LRI FSI PDI, and the overrides RLO LRO - inside mixed
        // Arabic and Latin text. They take part in BiDi, stay in the logical source and its indices, and must never
        // become a visible .notdef box or visible glyph content.
        int[] controls = [0x202B, 0x202A, 0x202C, 0x2067, 0x2066, 0x2068, 0x2069, 0x202E, 0x202D];
        var text = "Total " + U(0x202B) + Marhaba + U(0x202C) + " " + U(0x202A) + "INV-1" + U(0x202C)
            + " " + U(0x2067) + Alam + U(0x2069) + " " + U(0x2066) + "abc" + U(0x2069)
            + " " + U(0x2068) + Bikum + U(0x2069) + " " + U(0x202E) + "xy" + U(0x202C) + " " + U(0x202D) + Fi + U(0x202C);
        Assert.All(controls, c => Assert.Contains((char)c, text));

        foreach (var direction in new[] { ParagraphDirection.LeftToRight, ParagraphDirection.RightToLeft })
        {
            foreach (var width in new[] { 10_000.0, 60.0 })
            {
                var block = Block(text, width, Amiri12(direction));
                AssertTilesAndDrawsEveryCharacterOnce(block);                 // every control's index is still covered by a run

                var glyphs = block.Lines.SelectMany(PlacedGlyphs).ToArray();
                Assert.DoesNotContain(glyphs, g => g.GlyphId == 0);            // no .notdef anywhere
                foreach (var g in glyphs.Where(g => controls.Contains(text[g.Cluster])))
                {
                    Assert.False(HasInk(g.GlyphId), $"the glyph for U+{(int)text[g.Cluster]:X4} at {g.Cluster} has ink");
                }
            }
        }
    }

    private bool HasInk(int glyphId) =>
        _shaper.TryGetGlyphBounds(Amiri.Value, glyphId, out var bounds) && bounds.XMax > bounds.XMin && bounds.YMax > bounds.YMin;

    [Fact]
    public void A_soft_hyphen_is_invisible_and_its_break_is_not_taken()
    {
        var text = "co" + U(0xAD) + "op";
        var style = Amiri12();
        var co = Block("co", 1000, style).Width;

        var block = Block(text, co, style);                                     // the SHY break would "fit" if taken
        Assert.Single(block.Lines);
        Assert.True(block.Overflows);

        var spaceGlyph = Block(" ", 100, style).Lines[0].GlyphRuns[0].Glyphs[0].GlyphId;
        var shy = Assert.Single(PlacedGlyphs(block.Lines[0]), g => g.Cluster == 2);
        Assert.Equal(spaceGlyph, shy.GlyphId);                                  // HarfBuzz: a blank, zero-advance glyph
        Assert.Equal(Block("coop", 1000, style).Width, block.Width, 9);
    }

    // ------------------------------------------------------------------ indices

    [Fact]
    public void Surrogate_pairs_are_never_split_by_a_line_and_clusters_stay_absolute()
    {
        // "a<ARABIC MATHEMATICAL ALEF>b" words (the alef is a supplementary character Amiri has) separated by spaces.
        var word = "a" + U(0x1EE00) + "b";
        var text = string.Join(" ", Enumerable.Repeat(word, 8));
        var block = Block(text, 40, Amiri12());

        Assert.True(block.Lines.Length >= 2);
        AssertTilesAndDrawsEveryCharacterOnce(block);
        Assert.All(block.Lines, l => Assert.False(char.IsLowSurrogate(text[l.SourceStart]), $"a line starts inside a pair at {l.SourceStart}"));
        Assert.All(block.Lines.SelectMany(PlacedGlyphs), g => Assert.False(char.IsLowSurrogate(text[g.Cluster]), $"cluster {g.Cluster} points into a pair"));
    }

    [Fact]
    public void A_paragraph_inside_a_larger_string_keeps_absolute_indices()
    {
        var text = "PREFIX " + ArabicParagraph + " SUFFIX";
        var start = 7;
        var block = Block(text, 150, Amiri12(ParagraphDirection.RightToLeft), start, ArabicParagraph.Length);

        Assert.True(block.Lines.Length >= 3);
        Assert.Equal((start, ArabicParagraph.Length), (block.SourceStart, block.SourceLength));
        AssertTilesAndDrawsEveryCharacterOnce(block);
        Assert.All(block.Lines.SelectMany(PlacedGlyphs), g => Assert.InRange(g.Cluster, start, start + ArabicParagraph.Length - 1));
    }

    // ------------------------------------------------------------------ performance sanity (not a benchmark)

    [Fact]
    public void Layout_work_grows_linearly_with_the_text_and_a_moderate_paragraph_is_fast()
    {
        // Deterministic evidence first: the number of code units the shaper is asked to shape per code unit laid out does
        // not grow with the text (each line shapes its candidates, never the paragraph). Then a generous time bound.
        var style = Amiri12(ParagraphDirection.RightToLeft);
        double ShapedPerCharacter(int copies)
        {
            var counting = new CountingShaper(_shaper);
            var text = string.Join(" ", Enumerable.Repeat(ArabicParagraph, copies));
            new TextBoxLayout(counting).LayoutTextBox(text, 0, text.Length, style, new LineArea(0, 0, 200));
            return (double)counting.ShapedCodeUnits / text.Length;
        }

        var small = ShapedPerCharacter(5);
        var large = ShapedPerCharacter(50);
        Assert.InRange(large / small, 0.8, 1.25);

        var paragraph = string.Join(" ", Enumerable.Repeat(ArabicParagraph, 100)); // 7,799 characters, about 200 lines
        new TextBoxLayout(_shaper).LayoutTextBox(paragraph, 0, 500, style, new LineArea(0, 0, 200)); // warm-up
        var stopwatch = Stopwatch.StartNew();
        var block = new TextBoxLayout(_shaper).LayoutTextBox(paragraph, 0, paragraph.Length, style, new LineArea(0, 0, 200));
        stopwatch.Stop();

        Assert.InRange(block.Lines.Length, 150, 300);
        Assert.True(stopwatch.ElapsedMilliseconds < 5000, $"{block.Lines.Length} lines took {stopwatch.ElapsedMilliseconds} ms");
    }

    /// <summary>Counts the UTF-16 code units the real shaper is asked to shape.</summary>
    private sealed class CountingShaper(ITextShaper inner) : ITextShaper
    {
        public long ShapedCodeUnits { get; private set; }

        public ShapedRun Shape(in ShapingRequest request)
        {
            ShapedCodeUnits += request.Length;
            return inner.Shape(request);
        }

        public FontMetrics GetFontMetrics(FontFace font) => inner.GetFontMetrics(font);

        public bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds) => inner.TryGetGlyphBounds(font, glyphId, out bounds);
    }
}
