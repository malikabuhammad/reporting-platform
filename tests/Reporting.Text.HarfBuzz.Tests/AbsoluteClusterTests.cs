using Reporting.Text.Shaping;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// ShapedGlyph.Cluster is an ABSOLUTE UTF-16 index into the ORIGINAL LOGICAL string - never an index relative
/// to the shaped range. Every test here shapes a range that does NOT start at zero, because at zero a relative
/// and an absolute index are indistinguishable and the bug would hide.
/// (The neutral model rejects violations by itself - see ShapedRunContractTests in Reporting.Text.Tests. These
/// tests prove that the HarfBuzz implementation delivers the contract, including for multi-character clusters.)
/// </summary>
public sealed class AbsoluteClusterTests : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private ShapedRun ShapeRange(string text, int start, int length, RunDirection direction, string script) =>
        _shaper.Shape(new ShapingRequest { Text = text, Start = start, Length = length, Direction = direction, Font = Amiri, FontSize = 12, Script = script });

    private static void AssertEveryClusterIsInsideTheSourceRange(ShapedRun run)
    {
        Assert.All(run.Glyphs.ToArray(), g => Assert.True(
            run.Start <= g.Cluster && g.Cluster < run.Start + run.Length,
            $"cluster {g.Cluster} is outside [{run.Start}, {run.Start + run.Length})"));
    }

    [Fact]
    public void The_first_arabic_letter_after_a_latin_prefix_has_its_index_in_the_whole_string()
    {
        var text = "ABC " + AlAmeel + " XYZ"; // the Arabic word is [4, 10)
        Assert.Equal(AlAmeel[0], text[4]);

        var run = ShapeRange(text, 4, 6, RunDirection.RightToLeft, "Arab");

        Assert.Equal([9, 8, 7, 6, 5, 4], Clusters(run)); // visual order, absolute indices
        Assert.Equal(4, run.Glyphs[^1].Cluster);         // the first Arabic character: 4 - NOT 0
        Assert.DoesNotContain(0, Clusters(run));
        AssertEveryClusterIsInsideTheSourceRange(run);
    }

    [Fact]
    public void Shaping_only_the_arabic_part_of_a_longer_string()
    {
        var arabic = AlAmeel + " " + Ahmad;                 // 6 + 1 + 4 = 11 characters
        var text = "Prefix: " + arabic + " :Suffix";        // Arabic range = [8, 19)
        Assert.Equal(arabic, text.Substring(8, 11));

        var run = ShapeRange(text, 8, 11, RunDirection.RightToLeft, "Arab");

        AssertEveryClusterIsInsideTheSourceRange(run);
        Assert.Equal(Enumerable.Range(8, 11).Reverse(), Clusters(run));

        // Each glyph maps back to the right CHARACTER of the original string, not just to a plausible number:
        // the glyph whose cluster is 15 must be the one for ALEF WITH HAMZA ABOVE, the first letter of "Ahmad".
        Assert.Equal(0x0623, text[15]);
        for (var i = 0; i < run.GlyphCount; i++)
        {
            var (start, length) = run.GetClusterRange(i);
            Assert.Equal((run.Glyphs[i].Cluster, 1), (start, length));
            Assert.Equal(arabic[start - 8], text[start]);
        }

        Assert.Same(text, run.Text);
    }

    [Fact]
    public void A_ligature_away_from_the_start_maps_to_its_absolute_position()
    {
        const string text = "Total: office rent"; // "office" = [7, 13); its "ffi" = [8, 11) becomes ONE glyph

        var run = ShapeRange(text, 7, 6, RunDirection.LeftToRight, "Latn");

        Assert.Equal([7, 8, 11, 12], Clusters(run));
        Assert.Equal((8, 3), run.GetClusterRange(1));
        Assert.Equal("ffi", text.Substring(8, 3));
        AssertEveryClusterIsInsideTheSourceRange(run);
    }

    [Fact]
    public void A_base_with_combining_marks_away_from_the_start_maps_to_its_absolute_position()
    {
        var text = "ABC " + MuhammadWithMarks + " XYZ"; // the vocalised word = [4, 12)

        var run = ShapeRange(text, 4, 8, RunDirection.RightToLeft, "Arab");

        // 8 glyphs in 4 clusters; each cluster is named by the index of its BASE letter in the whole string.
        Assert.Equal([11, 8, 8, 8, 6, 6, 4, 4], Clusters(run));
        Assert.Equal((8, 3), run.GetClusterRange(1)); // meem + shadda + fatha
        Assert.Equal([0x645, 0x651, 0x64E], text.Substring(8, 3).Select(c => (int)c));
        Assert.Equal((4, 2), run.GetClusterRange(7)); // meem + damma
        AssertEveryClusterIsInsideTheSourceRange(run);
    }

    // ------------------------------------------------------------------ surrogate pairs: public indices are UTF-16

    [Fact]
    public void Supplementary_characters_BEFORE_the_range_shift_clusters_by_two_code_units_each()
    {
        // Two emoji, then a space, then the Arabic word. In code points the word starts at 3; in UTF-16 at 5.
        var text = GrinningFace + GrinningFace + " " + Muhammad;
        Assert.Equal(9, text.Length);
        Assert.Equal(Muhammad, text.Substring(5, 4));

        var run = ShapeRange(text, 5, 4, RunDirection.RightToLeft, "Arab");

        Assert.Equal([8, 7, 6, 5], Clusters(run)); // UTF-16 indices. (Code point indices would have been 6, 5, 4, 3.)
        AssertEveryClusterIsInsideTheSourceRange(run);

        // Same glyphs as the word on its own: what precedes the range changes indices, not shaping.
        Assert.Equal(GlyphIds(_shaper.Shape(Rtl(Muhammad))), GlyphIds(run));
    }

    [Fact]
    public void A_supplementary_character_INSIDE_a_range_that_does_not_start_at_zero()
    {
        var text = "xy" + "a" + ArabicMathAlef + "b" + "z"; // x0 y1 a2 pair(3,4) b5 z6

        var run = ShapeRange(text, 2, 4, RunDirection.LeftToRight, "Latn");

        Assert.Equal([2, 3, 5], Clusters(run));        // the pair is one character at 3; the next cluster is 5, not 4
        Assert.Equal((3, 2), run.GetClusterRange(1));  // one glyph, two code units
        Assert.True(char.IsSurrogatePair(text, 3));
        Assert.DoesNotContain(4, Clusters(run));       // no glyph ever points at the low surrogate
        AssertEveryClusterIsInsideTheSourceRange(run);
    }

    [Fact]
    public void Ranges_that_would_split_a_surrogate_pair_are_refused()
    {
        var text = "xy" + ArabicMathAlef + "z"; // pair = (2, 3)

        Assert.Throws<ArgumentException>(() => ShapeRange(text, 3, 2, RunDirection.LeftToRight, "Latn")); // starts on the low surrogate
        Assert.Throws<ArgumentException>(() => ShapeRange(text, 0, 3, RunDirection.LeftToRight, "Latn")); // ends after the high surrogate
        Assert.Equal([2, 4], Clusters(ShapeRange(text, 2, 3, RunDirection.LeftToRight, "Latn")));         // whole pair: fine
    }

    [Fact]
    public void Every_run_of_a_bidi_line_reports_absolute_clusters()
    {
        var text = MixedInvoiceLine;
        var bidi = Reporting.Text.Bidi.BidiResolver.Resolve(text, Reporting.Text.Bidi.ParagraphDirection.RightToLeft);

        var runs = bidi.GetVisualRuns(0, text.Length).Select(r => _shaper.Shape(ShapingRequest.ForRun(text, r, Amiri, 12))).ToList();

        Assert.All(runs, AssertEveryClusterIsInsideTheSourceRange);

        // Together the clusters of all runs name every character of the line exactly once: nothing is relative,
        // nothing overlaps, nothing is lost.
        var all = runs.SelectMany(r => Clusters(r)).Order().ToArray();
        Assert.Equal(Enumerable.Range(0, text.Length), all);
    }
}
