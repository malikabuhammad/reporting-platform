using Reporting.Text.Shaping;
using Reporting.Text.Tests.Support;
using static Reporting.Text.Tests.Support.SyntheticFont;

namespace Reporting.Text.Tests.Itemization;

/// <summary>
/// "Can font X represent code point Y?" is answered from the font's character map, in managed code, once per font.
/// (That the answer agrees with HarfBuzz for a real font is checked in Reporting.Text.HarfBuzz.Tests.)
/// </summary>
public class FontCoverageTests
{
    [Theory]
    [InlineData(CmapFormat.Format4)]
    [InlineData(CmapFormat.Format12)]
    public void Coverage_is_exactly_what_the_character_map_says(CmapFormat format)
    {
        var font = Create(format, 1, (0x20, 0x7E), (0x600, 0x6FF));

        Assert.True(font.Supports('A'));
        Assert.True(font.Supports(0x20));
        Assert.True(font.Supports(0x7E));
        Assert.True(font.Supports(0x0627));
        Assert.True(font.Supports(0x064B)); // marks are characters too

        Assert.False(font.Supports(0x1F));
        Assert.False(font.Supports(0x7F));
        Assert.False(font.Supports(0x05D0)); // Hebrew
        Assert.False(font.Supports(0x0700));
        Assert.False(font.Supports(0x1F600));
        Assert.False(font.Supports(0xFFFF)); // the format 4 terminator maps to glyph 0: not a character
    }

    [Fact]
    public void Supplementary_planes_are_covered_through_format_12()
    {
        var font = Create(CmapFormat.Format12, 2, (0x1F600, 0x1F64F), (0x1EE00, 0x1EE03));

        Assert.True(font.Supports(0x1F600));
        Assert.True(font.Supports(0x1F64F));
        Assert.True(font.Supports(0x1EE00));
        Assert.False(font.Supports(0x1F650));
        Assert.False(font.Supports('A'));
    }

    [Fact]
    public void Every_code_point_of_the_whole_code_space_gives_the_expected_answer()
    {
        (int First, int Last)[] ranges = [(0x21, 0x7E), (0xA0, 0xFF), (0x600, 0x6FF), (0x2000, 0x206F), (0x1F600, 0x1F64F)];
        var font = Create(CmapFormat.Format12, 3, ranges);

        for (var cp = 0; cp <= 0x10FFFF; cp++)
        {
            var expected = ranges.Any(r => cp >= r.First && cp <= r.Last);
            if (font.Supports(cp) != expected) Assert.Fail($"U+{cp:X4}: Supports = {!expected}, expected {expected}");
        }
    }

    [Fact]
    public void Values_outside_unicode_are_never_supported()
    {
        var font = Create(CmapFormat.Format12, 4, (0x20, 0x7E));

        Assert.False(font.Supports(-1));
        Assert.False(font.Supports(0x110000));
    }

    [Fact]
    public void Data_that_is_not_a_font_covers_nothing_and_does_not_throw()
    {
        Assert.False(new FontFace(new byte[] { 1, 2, 3, 4 }).Supports('A'));
        Assert.False(new FontFace(new byte[] { 1 }).Supports('A'));

        var truncated = Build(CmapFormat.Format12, 5, (0x20, 0x7E)).AsSpan(0, 40).ToArray();
        Assert.False(new FontFace(truncated).Supports('A'));
    }

    [Fact]
    public void A_face_index_that_does_not_exist_covers_nothing()
    {
        var notACollection = Build(CmapFormat.Format12, 6, (0x20, 0x7E));

        Assert.True(new FontFace(notACollection, faceIndex: 0).Supports('A'));
        Assert.False(new FontFace(notACollection, faceIndex: 1).Supports('A'));
    }

    [Fact]
    public void Two_synthetic_fonts_with_different_markers_are_different_fonts()
    {
        Assert.NotEqual(Create(CmapFormat.Format12, 7, (0x20, 0x7E)).Id, Create(CmapFormat.Format12, 8, (0x20, 0x7E)).Id);
    }

    [Fact]
    public void The_character_map_is_parsed_once_and_queries_do_not_allocate()
    {
        var font = Create(CmapFormat.Format12, 9, (0x20, 0x7E), (0x600, 0x6FF));
        font.Supports('A'); // first use parses

        // The best of three passes. Under the whole solution's parallel test run the RUNTIME occasionally allocates a few
        // KB on this thread while tiered compilation promotes hot methods (measured: 3-6 KB in about one full run in four;
        // never with these tests alone, never with DOTNET_TieredCompilation=0). That happens once; an allocation per query
        // would be in every pass - at least 2.4 MB per 100,000 queries.
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var hits = 0;
            for (var i = 0; i < 100_000; i++)
            {
                if (font.Supports(0x20 + i % 0x700)) hits++;
            }

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(hits > 0);
        }

        Assert.True(allocated < 1_000, $"{allocated} bytes allocated by 100,000 coverage queries: the font is being re-parsed or something allocates per query");
    }
}
