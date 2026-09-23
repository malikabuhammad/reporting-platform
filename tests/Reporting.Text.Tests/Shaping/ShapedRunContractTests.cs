using Reporting.Text.Bidi;
using Reporting.Text.Shaping;

namespace Reporting.Text.Tests.Shaping;

/// <summary>
/// The cluster contract belongs to the NEUTRAL model: ShapedGlyph.Cluster is an absolute UTF-16 index into the
/// original logical string. These tests use no shaping library at all - they play the role of a shaper that gets
/// it wrong, and show that the model refuses the result. Whatever a binding does internally cannot leak through.
/// </summary>
public class ShapedRunContractTests
{
    private static readonly FontFace AnyFont = new(new byte[] { 1, 2, 3, 4 }); // never parsed here: a FontFace is just identified bytes

    // "ABC " + four Arabic letters + " XYZ": the Arabic run is [4, 8). Numeric on purpose (source hygiene).
    private static readonly string Text = "ABC " + string.Concat(new[] { 0x639, 0x645, 0x64A, 0x644 }.Select(char.ConvertFromUtf32)) + " XYZ";

    private static ShapingRequest ArabicRun => new()
    {
        Text = Text, Start = 4, Length = 4, Direction = RunDirection.RightToLeft, Font = AnyFont, FontSize = 12, Script = "Arab",
    };

    private static ShapedGlyph Glyph(int cluster) => new(GlyphId: 1, cluster, AdvanceX: 500, AdvanceY: 0, OffsetX: 0, OffsetY: 0, UnsafeToBreak: false);

    private static ShapedRun Run(ShapingRequest request, params int[] clusters) =>
        new(request, "Arab", "und", unitsPerEm: 1000, [.. clusters.Select(Glyph)]);

    [Fact]
    public void The_shaping_context_is_the_whole_string_unless_bounded_and_must_contain_the_run()
    {
        ArabicRun.Validate();                                                              // unbounded: the whole string
        (ArabicRun with { ContextStart = 4, ContextEnd = 8 }).Validate();                  // exactly the run
        (ArabicRun with { ContextStart = 0, ContextEnd = Text.Length }).Validate();        // explicitly the whole string

        Assert.Throws<ArgumentOutOfRangeException>(() => (ArabicRun with { ContextStart = 5 }).Validate());         // starts after the run
        Assert.Throws<ArgumentOutOfRangeException>(() => (ArabicRun with { ContextEnd = 7 }).Validate());           // ends inside the run
        Assert.Throws<ArgumentOutOfRangeException>(() => (ArabicRun with { ContextStart = -1 }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (ArabicRun with { ContextEnd = Text.Length + 1 }).Validate());

        // ContextStart <= Start, Start + Length <= ContextEnd, ContextEnd <= Text.Length - each at its exact limit is valid.
        (ArabicRun with { ContextStart = 4 }).Validate();
        (ArabicRun with { ContextEnd = 8 }).Validate();
        (ArabicRun with { ContextEnd = Text.Length }).Validate();

        // Surrogate pairs: neither the context bounds nor the shaped range may split one.
        // [0,1) "a", [1,3) a supplementary Arabic letter, [3,4) "b", [4,6) two Arabic letters, [6,8) another pair.
        var pairs = "a" + char.ConvertFromUtf32(0x1EE00) + "b" + string.Concat(new[] { 0x639, 0x645 }.Select(char.ConvertFromUtf32)) + char.ConvertFromUtf32(0x1EE01);
        var request = new ShapingRequest { Text = pairs, Start = 4, Length = 2, Direction = RunDirection.RightToLeft, Font = AnyFont, FontSize = 12 };
        (request with { ContextStart = 1, ContextEnd = 8 }).Validate();                                           // at pair boundaries: fine
        Assert.Throws<ArgumentException>(() => (request with { ContextStart = 2 }).Validate());                  // starts inside the pair [1, 3)
        Assert.Throws<ArgumentException>(() => (request with { ContextEnd = 7 }).Validate());                    // ends inside the pair [6, 8)
        Assert.Throws<ArgumentException>(() => (request with { Start = 2, Length = 4, ContextStart = 0 }).Validate()); // the RANGE splits a pair
    }

    [Fact]
    public void Absolute_clusters_are_accepted()
    {
        var run = Run(ArabicRun, 7, 6, 5, 4); // RTL: visual order = descending logical positions

        Assert.Equal(4, run.Glyphs[3].Cluster); // the FIRST Arabic letter is at index 4 of the original string - not 0
        Assert.Equal((4, 1), run.GetClusterRange(3));
        Assert.Equal(2000, run.AdvanceX);
        Assert.Equal(24.0, run.AdvanceWidth, precision: 10); // 2000 units x 12pt / 1000
    }

    [Fact]
    public void Run_relative_clusters_are_rejected()
    {
        // What a shaper would produce if it shaped a substring and forgot to translate: 3, 2, 1, 0.
        var error = Assert.Throws<ArgumentException>(() => Run(ArabicRun, 3, 2, 1, 0));

        Assert.Contains("ABSOLUTE UTF-16", error.Message);
    }

    [Theory]
    [InlineData(8)]  // one past the end of the run
    [InlineData(-1)]
    [InlineData(100)]
    public void Clusters_outside_the_source_range_are_rejected(int cluster)
    {
        Assert.Throws<ArgumentException>(() => Run(ArabicRun, cluster));
    }

    [Fact]
    public void Clusters_must_be_monotonic_in_the_direction_of_the_run()
    {
        Assert.Throws<ArgumentException>(() => Run(ArabicRun, 4, 5, 6, 7));                                               // ascending in an RTL run
        Assert.Throws<ArgumentException>(() => Run(ArabicRun with { Direction = RunDirection.LeftToRight }, 7, 6, 5, 4)); // descending in an LTR run

        Assert.Equal(4, Run(ArabicRun with { Direction = RunDirection.LeftToRight }, 4, 5, 6, 7).GlyphCount);
        Assert.Equal(3, Run(ArabicRun, 6, 6, 4).GlyphCount); // equal neighbours are one cluster (base + mark): allowed
    }

    [Fact]
    public void A_cluster_may_not_point_into_the_middle_of_a_surrogate_pair()
    {
        var text = "a" + char.ConvertFromUtf32(0x1F600) + "b"; // a(0) pair(1,2) b(3)
        var request = new ShapingRequest { Text = text, Start = 0, Length = 4, Direction = RunDirection.LeftToRight, Font = AnyFont, FontSize = 12 };

        Assert.Throws<ArgumentException>(() => Run(request, 0, 2, 3)); // 2 is the LOW surrogate: a code-unit index, but not a character
        Assert.Equal((1, 2), Run(request, 0, 1, 3).GetClusterRange(1)); // UTF-16 indices: the pair is [1, 3)
    }

    [Fact]
    public void Code_point_indices_are_not_utf16_indices()
    {
        // Two supplementary characters before the run: scalar index 3 is UTF-16 index 5.
        var text = char.ConvertFromUtf32(0x1F600) + char.ConvertFromUtf32(0x1F600) + " ab"; // pairs at 0-1 and 2-3, space 4, a 5, b 6
        var request = new ShapingRequest { Text = text, Start = 5, Length = 2, Direction = RunDirection.LeftToRight, Font = AnyFont, FontSize = 12 };

        Assert.Throws<ArgumentException>(() => Run(request, 3, 4)); // a shaper counting code points
        Assert.Equal(2, Run(request, 5, 6).GlyphCount);
    }

    [Fact]
    public void A_request_built_from_a_bidi_run_keeps_the_absolute_range()
    {
        var bidi = BidiResolver.Resolve(Text, ParagraphDirection.LeftToRight);
        var arabic = bidi.GetVisualRuns(0, Text.Length).Single(r => r.IsRightToLeft);

        var request = ShapingRequest.ForRun(Text, arabic, AnyFont, fontSize: 12);

        Assert.Equal((4, 4, RunDirection.RightToLeft), (request.Start, request.Length, request.Direction));
        Assert.Same(Text, request.Text); // the original string, not a substring of it
    }
}
