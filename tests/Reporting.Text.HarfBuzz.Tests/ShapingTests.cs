using System.Globalization;
using Reporting.Text.Shaping;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// What the engine relies on from the shaping stage, stated structurally. Exact glyph ids and advances are
/// pinned separately, by <see cref="GoldenShapingTests"/>.
/// </summary>
public sealed class ShapingTests : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private int NominalGlyph(string character, RunDirection direction, string script) =>
        _shaper.Shape(Request(character, direction, script)).Glyphs[0].GlyphId;

    // ------------------------------------------------------------------ Arabic joining

    [Fact]
    public void Arabic_is_shaped_not_mapped_character_by_character()
    {
        var run = _shaper.Shape(Rtl(ArabicSentence, "ar"));

        Assert.Equal(RunDirection.RightToLeft, run.Direction);
        Assert.Equal("Arab", run.Script);
        Assert.Equal(26, run.GlyphCount);

        // The same letter must come out as DIFFERENT glyphs depending on its neighbours. MEEM (U+0645) occurs
        // three times: first in "marhaba" (0), last in "bikum" (8), first in "minassat" (13).
        var glyphOfCharacter = run.Glyphs.ToArray().ToDictionary(g => g.Cluster, g => g.GlyphId);
        var meemForms = new[] { 0, 8, 13 }.Select(i => glyphOfCharacter[i]).ToArray();
        Assert.True(meemForms.Distinct().Count() >= 2, $"MEEM was shaped as {string.Join(", ", meemForms)}: no contextual forms");

        // ... and most letters must differ from the glyph the font's character map gives for the letter on its own.
        var contextual = Enumerable.Range(0, ArabicSentence.Length)
            .Where(i => ArabicSentence[i] != ' ')
            .Count(i => glyphOfCharacter[i] != NominalGlyph(ArabicSentence[i].ToString(), RunDirection.RightToLeft, "Arab"));
        Assert.True(contextual >= 15, $"only {contextual} of 22 letters took a contextual form");
    }

    [Fact]
    public void A_right_to_left_run_returns_glyphs_in_visual_order_with_descending_clusters()
    {
        var run = _shaper.Shape(Rtl(ArabicSentence));

        // The leftmost glyph belongs to the LAST character; the text itself was never reversed.
        Assert.Equal(Enumerable.Range(0, 26).Reverse(), Clusters(run));
        Assert.Same(ArabicSentence, run.Text);
    }

    [Fact]
    public void The_script_is_not_optional_for_correct_arabic()
    {
        // Documenting test: with the wrong script HarfBuzz selects no Arabic shaping engine and nothing joins -
        // every letter is its isolated, nominal glyph. This is why the request carries a script.
        var wrong = _shaper.Shape(Request(Muhammad, RunDirection.RightToLeft, "Latn"));
        var nominal = Muhammad.Reverse().Select(c => NominalGlyph(c.ToString(), RunDirection.RightToLeft, "Latn"));

        Assert.Equal(nominal, GlyphIds(wrong));
        Assert.NotEqual(GlyphIds(wrong), GlyphIds(_shaper.Shape(Rtl(Muhammad))));
    }

    [Fact]
    public void An_omitted_script_is_inferred_and_reported()
    {
        var inferredArabic = _shaper.Shape(Request(ArabicSentence, RunDirection.RightToLeft, script: null));
        var inferredLatin = _shaper.Shape(Request(LatinInvoice, RunDirection.LeftToRight, script: null));

        Assert.Equal("Arab", inferredArabic.Script);
        Assert.Equal("Latn", inferredLatin.Script);
        Assert.Equal(GlyphIds(_shaper.Shape(Rtl(ArabicSentence))), GlyphIds(inferredArabic));
        Assert.Equal(GlyphIds(_shaper.Shape(Ltr(LatinInvoice))), GlyphIds(inferredLatin));
    }

    // ------------------------------------------------------------------ Arabic marks

    [Fact]
    public void Combining_marks_keep_their_positioning_and_stay_with_their_base()
    {
        var run = _shaper.Shape(Rtl(MuhammadWithMarks, "ar"));
        var glyphs = run.Glyphs.ToArray();

        Assert.Equal(8, run.GlyphCount);                                     // 4 letters + 4 marks ...
        Assert.Equal([7, 4, 4, 4, 2, 2, 0, 0], Clusters(run));               // ... in 4 clusters: a mark never leaves its base

        var marks = glyphs.Where(g => g.AdvanceX == 0).ToArray();
        Assert.Equal(4, marks.Length);                                       // marks do not move the pen ...
        Assert.All(marks, m => Assert.True(m.OffsetX != 0 || m.OffsetY != 0, // ... they are PLACED, by GPOS offsets
            $"mark glyph {m.GlyphId} has no offset: mark positioning was lost"));
        Assert.Contains(marks, m => m.OffsetY != 0);                         // the fatha is stacked above the shadda

        // The cluster of the shadda group is 3 characters (meem, shadda, fatha) drawn with 3 glyphs.
        Assert.Equal((4, 3), run.GetClusterRange(1));
        Assert.Equal((4, 3), run.GetClusterRange(3));
        Assert.Equal((7, 1), run.GetClusterRange(0));
    }

    [Fact]
    public void Marks_do_not_change_the_width_of_the_word()
    {
        Assert.Equal(_shaper.Shape(Rtl(Muhammad)).AdvanceX, _shaper.Shape(Rtl(MuhammadWithMarks)).AdvanceX);
    }

    // ------------------------------------------------------------------ Latin

    [Fact]
    public void Latin_stays_left_to_right_one_glyph_per_character()
    {
        var run = _shaper.Shape(Ltr(LatinInvoice, "en"));

        Assert.Equal("Latn", run.Script);
        Assert.Equal(Enumerable.Range(0, 22), Clusters(run));
        Assert.Equal(NominalGlyph("I", RunDirection.LeftToRight, "Latn"), run.Glyphs[0].GlyphId);
        Assert.Equal(NominalGlyph("5", RunDirection.LeftToRight, "Latn"), run.Glyphs[21].GlyphId);
        Assert.All(run.Glyphs.ToArray(), g => Assert.True(g.AdvanceX > 0 && g.AdvanceY == 0));
    }

    // ------------------------------------------------------------------ ligatures: glyph count != character count

    [Fact]
    public void A_ligature_is_one_glyph_whose_cluster_covers_all_its_characters()
    {
        const string text = "office"; // o, f+f+i as ONE glyph, c, e

        var run = _shaper.Shape(Ltr(text));

        Assert.Equal(6, run.Length);
        Assert.Equal(4, run.GlyphCount);
        Assert.Equal([0, 1, 4, 5], Clusters(run));
        Assert.Equal((1, 3), run.GetClusterRange(1));       // the ligature glyph stands for text[1..4) = "ffi"
        Assert.Equal("ffi", text.Substring(1, 3));

        // Every character belongs to exactly one cluster: this is what text extraction will rely on.
        var covered = Enumerable.Range(0, run.GlyphCount).Select(run.GetClusterRange).Distinct().Sum(r => r.Length);
        Assert.Equal(text.Length, covered);
    }

    // ------------------------------------------------------------------ supplementary characters / UTF-16

    [Fact]
    public void A_surrogate_pair_is_one_character_and_clusters_stay_utf16_indices()
    {
        var text = "a" + ArabicMathAlef + "b"; // UTF-16: a(0) pair(1,2) b(3)

        var run = _shaper.Shape(Ltr(text));

        Assert.Equal(4, text.Length);
        Assert.Equal([0, 1, 3], Clusters(run));
        Assert.NotEqual(0, run.Glyphs[1].GlyphId);          // Amiri has this character
        Assert.Equal((1, 2), run.GetClusterRange(1));       // one glyph, two code units
    }

    [Fact]
    public void A_character_the_font_lacks_is_glyph_zero_and_nothing_else_breaks()
    {
        var run = _shaper.Shape(Ltr("a" + GrinningFace + "b"));

        Assert.Equal([0, 1, 3], Clusters(run));
        Assert.Equal(0, run.Glyphs[1].GlyphId);             // no font fallback here: that is itemisation's job, later
    }

    [Fact]
    public void Ranges_use_the_same_utf16_indices_as_the_text_and_see_their_context()
    {
        var text = "xx" + Muhammad + "yy"; // Arabic at [2, 6)

        var whole = _shaper.Shape(new ShapingRequest { Text = text, Start = 2, Length = 4, Direction = RunDirection.RightToLeft, Font = Amiri, FontSize = 12, Script = "Arab" });
        Assert.Equal([5, 4, 3, 2], Clusters(whole));         // absolute indices into the original string
        Assert.Equal((2, 4), (whole.Start, whole.Length));

        // Shaping only the first two letters of the word (meem, hah) still JOINS the hah to the meem that follows
        // it outside the range: the shaper sees context. A substring would have produced a FINAL hah here.
        var firstHalf = _shaper.Shape(new ShapingRequest { Text = text, Start = 2, Length = 2, Direction = RunDirection.RightToLeft, Font = Amiri, FontSize = 12, Script = "Arab" });
        var finalHah = _shaper.Shape(Rtl(Muhammad[..2])).Glyphs[0].GlyphId;
        var hahCutOut = firstHalf.Glyphs[0].GlyphId;
        Assert.Equal(3, firstHalf.Glyphs[0].Cluster);
        Assert.NotEqual(finalHah, hahCutOut);

        // But context is not everything: in the whole word this font substitutes a special "hah before meem" form,
        // and that contextual lookup only matches glyphs INSIDE the buffer. So a run cut at this point is shaped
        // differently from the same characters inside the whole word. HarfBuzz says so itself: the glyph after the
        // cut is flagged unsafe-to-break. This is why line breaking must reshape and cannot simply slice a shaped run.
        var hahInWord = whole.Glyphs.ToArray().Single(g => g.Cluster == 3).GlyphId;
        Assert.NotEqual(hahInWord, hahCutOut);
        Assert.True(whole.Glyphs.ToArray().Single(g => g.Cluster == 4).UnsafeToBreak);
    }

    [Fact]
    public void Context_bounds_are_honoured_and_clusters_stay_absolute()
    {
        var text = "xx" + Muhammad + "yy"; // Arabic at [2, 6)
        ShapingRequest FirstHalf() => new() { Text = text, Start = 2, Length = 2, Direction = RunDirection.RightToLeft, Font = Amiri, FontSize = 12, Script = "Arab" };

        var unbounded = _shaper.Shape(FirstHalf());
        var bounded = _shaper.Shape(FirstHalf() with { ContextStart = 2, ContextEnd = 4 });   // context ends where the run ends
        var substring = _shaper.Shape(Rtl(Muhammad[..2]));

        Assert.Equal([3, 2], Clusters(bounded));                                             // still absolute into the original string
        Assert.Equal(GlyphIds(substring), GlyphIds(bounded));                                // nothing beyond the bound was seen ...
        Assert.NotEqual(GlyphIds(unbounded), GlyphIds(bounded));                             // ... which does change the shapes here
        Assert.Equal(GlyphIds(unbounded), GlyphIds(_shaper.Shape(FirstHalf() with { ContextStart = 2, ContextEnd = 6 }))); // the rest of the word is enough
    }

    [Fact]
    public void A_run_may_not_split_a_surrogate_pair()
    {
        var text = "a" + ArabicMathAlef + "b";

        Assert.Throws<ArgumentException>(() => _shaper.Shape(new ShapingRequest { Text = text, Start = 2, Length = 2, Direction = RunDirection.LeftToRight, Font = Amiri, FontSize = 12 }));
        Assert.Throws<ArgumentException>(() => _shaper.Shape(new ShapingRequest { Text = text, Start = 0, Length = 2, Direction = RunDirection.LeftToRight, Font = Amiri, FontSize = 12 }));
    }

    // ------------------------------------------------------------------ bidi mirroring (UAX #9 rule L4) is the shaper's job

    [Fact]
    public void Brackets_are_mirrored_in_right_to_left_runs()
    {
        var openLtr = _shaper.Shape(Request("(", RunDirection.LeftToRight, "Arab")).Glyphs[0].GlyphId;
        var closeLtr = _shaper.Shape(Request(")", RunDirection.LeftToRight, "Arab")).Glyphs[0].GlyphId;
        var openRtl = _shaper.Shape(Request("(", RunDirection.RightToLeft, "Arab")).Glyphs[0].GlyphId;
        var closeRtl = _shaper.Shape(Request(")", RunDirection.RightToLeft, "Arab")).Glyphs[0].GlyphId;

        Assert.NotEqual(openLtr, closeLtr);
        Assert.Equal(closeLtr, openRtl); // "(" in an RTL run is drawn with the glyph of ")"
        Assert.Equal(openLtr, closeRtl);
    }

    // ------------------------------------------------------------------ language

    [Fact]
    public void Language_selects_localised_forms_and_never_comes_from_the_process_culture()
    {
        var persianDigits = U(0x6F4, 0x6F5, 0x6F6, 0x6F7); // EXTENDED ARABIC-INDIC DIGITS 4-7: Urdu draws 4, 6 and 7 differently

        var undetermined = GlyphIds(_shaper.Shape(Rtl(persianDigits)));
        var urdu = GlyphIds(_shaper.Shape(Rtl(persianDigits, "ur")));
        Assert.NotEqual(undetermined, urdu);
        Assert.Equal("und", _shaper.Shape(Rtl(persianDigits)).Language);

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ur-PK");
            Assert.Equal(undetermined, GlyphIds(_shaper.Shape(Rtl(persianDigits)))); // still "und", not Urdu
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // ------------------------------------------------------------------ measurement

    [Fact]
    public void Run_width_is_the_sum_of_advances_scaled_from_design_units_to_points()
    {
        var at12 = _shaper.Shape(Request(ArabicSentence, RunDirection.RightToLeft, "Arab", size: 12));
        var at24 = _shaper.Shape(Request(ArabicSentence, RunDirection.RightToLeft, "Arab", size: 24));

        Assert.Equal(1000, at12.UnitsPerEm);
        Assert.Equal(at12.Glyphs.ToArray().Sum(g => g.AdvanceX), at12.AdvanceX);
        Assert.Equal(at12.AdvanceX * 12.0 / 1000, at12.AdvanceWidth, precision: 10);

        // Size is a pure scale: same glyphs, same design-unit advances, exactly twice the width.
        Assert.Equal(GlyphIds(at12), GlyphIds(at24));
        Assert.Equal(at12.AdvanceX, at24.AdvanceX);
        Assert.Equal(2 * at12.AdvanceWidth, at24.AdvanceWidth, precision: 10);

        // The value recorded by the TXT-1 spike for this sentence at 16pt, measured through a different code path.
        var at16 = _shaper.Shape(Request(ArabicSentence, RunDirection.RightToLeft, "Arab", size: 16));
        Assert.Equal(138.32, at16.AdvanceWidth, precision: 2);
    }

    [Fact]
    public void Shaped_width_is_not_the_sum_of_nominal_glyph_widths()
    {
        // Why text cannot be measured without shaping it: contextual forms and GPOS change the advances.
        var shaped = _shaper.Shape(Rtl(ArabicSentence)).AdvanceX;
        var nominal = ArabicSentence.Sum(c => _shaper.Shape(Rtl(c.ToString())).AdvanceX);

        Assert.NotEqual(nominal, shaped);
    }

    [Fact]
    public void Font_metrics_describe_the_line_box_and_are_not_glyph_bounds()
    {
        var metrics = _shaper.GetFontMetrics(Amiri);

        Assert.Equal(new FontMetrics(UnitsPerEm: 1000, Ascent: 1124, Descent: 634, LineGap: 0), metrics);
        Assert.Equal(1758, metrics.DefaultLineHeight);
        Assert.Equal(21.096, metrics.ToPoints(metrics.DefaultLineHeight, 12), precision: 10); // 12pt text needs a 21.1pt line in this font

        // Glyph bounds are about ink. A letter is smaller than the line box; a space has no ink at all, yet has an advance.
        var meem = _shaper.Shape(Rtl(U(0x645))).Glyphs[0];
        Assert.True(_shaper.TryGetGlyphBounds(Amiri, meem.GlyphId, out var ink));
        Assert.True(ink.Width > 0 && ink.Height > 0);
        Assert.True(ink.YMax < metrics.Ascent && -ink.YMin < metrics.Descent);
        Assert.NotEqual(meem.AdvanceX, ink.Width);

        var space = _shaper.Shape(Ltr(" ")).Glyphs[0];
        Assert.True(_shaper.TryGetGlyphBounds(Amiri, space.GlyphId, out var noInk));
        Assert.Equal(0, noInk.Width);
        Assert.True(space.AdvanceX > 0);

        Assert.False(_shaper.TryGetGlyphBounds(Amiri, 1_000_000, out _));
        Assert.False(_shaper.TryGetGlyphBounds(Amiri, -1, out _));
    }

    // ------------------------------------------------------------------ edges and validation

    [Fact]
    public void An_empty_run_is_valid_and_has_no_glyphs()
    {
        var run = _shaper.Shape(new ShapingRequest { Text = "abc", Start = 1, Length = 0, Direction = RunDirection.LeftToRight, Font = Amiri, FontSize = 12 });

        Assert.Equal(0, run.GlyphCount);
        Assert.Equal(0, run.AdvanceWidth);
    }

    [Fact]
    public void Invalid_requests_are_rejected_before_anything_native_happens()
    {
        ShapingRequest valid = Ltr("abc");

        Assert.Throws<ArgumentNullException>(() => _shaper.Shape(valid with { Text = null! }));
        Assert.Throws<ArgumentNullException>(() => _shaper.Shape(valid with { Font = null! }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _shaper.Shape(valid with { Start = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _shaper.Shape(valid with { Length = 4 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _shaper.Shape(valid with { FontSize = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _shaper.Shape(valid with { FontSize = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _shaper.Shape(valid with { Direction = (RunDirection)7 }));
        Assert.Throws<ArgumentException>(() => _shaper.Shape(valid with { Script = "Arabic" }));
        Assert.Throws<ArgumentException>(() => _shaper.Shape(valid with { Language = "" }));
    }

    [Fact]
    public void Data_that_is_not_a_font_is_rejected()
    {
        var notAFont = new FontFace(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        Assert.Throws<ArgumentException>(() => _shaper.Shape(Ltr("a") with { Font = notAFont }));
        Assert.Throws<ArgumentException>(() => new FontFace(ReadOnlySpan<byte>.Empty));
    }
}
