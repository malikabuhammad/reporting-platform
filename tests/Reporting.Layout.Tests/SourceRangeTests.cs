using Reporting.Layout.Tests.Support;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// The caller chooses the range, and the range is honoured literally: only it is laid out, indices stay absolute, a
/// paragraph separator at its end is accepted and not drawn, a range across paragraphs is refused (that is two lines),
/// TAB is refused (no tab stops yet), and everything else is shaped as it is. Fake shaper: one glyph per code point,
/// glyph id = the character, so a run's glyph ids spell what it draws.
/// </summary>
public class SourceRangeTests
{
    [Fact]
    public void Only_the_selected_range_is_laid_out_and_indices_stay_absolute()
    {
        var text = "abc def ghi";

        var line = LayoutOf(text, start: 4, length: 3);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal("def", run.GetSourceString());
        Assert.Equal([4, 5, 6], Clusters(run));           // absolute, not 0, 1, 2
        Assert.Equal(['d', 'e', 'f'], GlyphIds(run).Select(id => (char)id));
        Assert.Equal((4, 3, 3, 0), (line.SourceStart, line.SourceLength, line.ContentLength, line.SeparatorLength));
        Assert.Equal(100, run.OriginX);                   // the range starts at the area's left edge; "abc " is not drawn
        Assert.Equal(15, line.Width, 9);
    }

    [Fact]
    public void Text_after_a_separator_keeps_its_absolute_position()
    {
        var text = "ABC\n" + Marhaba; // "ABC" 0-2, LF 3, the Arabic word 4-8

        var second = LayoutOf(text, start: 4, length: 5);
        var first = LayoutOf(text, start: 0, length: 4);

        Assert.Equal([8, 7, 6, 5, 4], Clusters(Assert.Single(second.GlyphRuns))); // begins at 4, as in the original string

        var abc = Assert.Single(first.GlyphRuns);
        Assert.Equal(['A', 'B', 'C'], GlyphIds(abc).Select(id => (char)id));      // the LF is not a glyph
        Assert.Equal((0, 4, 3, 1), (first.SourceStart, first.SourceLength, first.ContentLength, first.SeparatorLength));
        Assert.DoesNotContain(3, Clusters(abc));
    }

    public static TheoryData<string, int> HardBreaks => new()
    {
        { U(0x0A), 1 },       // LINE FEED                  UAX #14 LF, BiDi paragraph separator
        { U(0x0D), 1 },       // CARRIAGE RETURN            UAX #14 CR, BiDi paragraph separator
        { U(0x0D, 0x0A), 2 }, // CR LF: one break of two code units
        { U(0x85), 1 },       // NEXT LINE                  UAX #14 NL, BiDi paragraph separator
        { U(0x2029), 1 },     // PARAGRAPH SEPARATOR        UAX #14 BK, BiDi paragraph separator
        { U(0x2028), 1 },     // LINE SEPARATOR             UAX #14 BK only
        { U(0x0B), 1 },       // LINE TABULATION            UAX #14 BK only
        { U(0x0C), 1 },       // FORM FEED                  UAX #14 BK only
        { U(0x1C), 1 },       // INFORMATION SEPARATOR FOUR  BiDi paragraph separator only (CM to UAX #14)
        { U(0x1D), 1 },       // INFORMATION SEPARATOR THREE
        { U(0x1E), 1 },       // INFORMATION SEPARATOR TWO
    };

    [Theory]
    [MemberData(nameof(HardBreaks))]
    public void A_structural_hard_break_at_the_end_of_the_range_is_accepted_and_not_drawn(string separator, int length)
    {
        // Every hard break either Unicode algorithm knows (UAX #14 mandatory breaks, UAX #9 paragraph separators). It
        // belongs to the line's source range but produces no glyph.
        var text = "ab" + separator + "cd";

        var line = LayoutOf(text, start: 0, length: 2 + length);

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(['a', 'b'], GlyphIds(run).Select(id => (char)id));
        Assert.Equal([0, 1], Clusters(run));
        Assert.Equal((0, 2 + length, 2, length), (line.SourceStart, line.SourceLength, line.ContentLength, line.SeparatorLength));
        Assert.Equal(10, line.Width, 9);
    }

    [Fact]
    public void A_range_that_crosses_a_paragraph_separator_is_refused_because_that_is_two_lines()
    {
        var layout = new LineLayout(Shaper());

        var error = Assert.Throws<ArgumentException>(() => layout.LayoutLine("ab\ncd", 0, 4, Style(), DefaultArea));
        Assert.Contains("paragraph", error.Message);
        Assert.Contains("LB-1", error.Message);

        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ab\ncd", 0, 5, Style(), DefaultArea));
        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ab\r\ncd", 0, 5, Style(), DefaultArea));
        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ab" + U(0x2029) + "cd", 1, 3, Style(), DefaultArea));
        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ab" + U(0x0B) + "cd", 0, 5, Style(), DefaultArea)); // VT: a hard break to UAX #14, inside

        // Each paragraph on its own is a line.
        Assert.Equal("ab", Assert.Single(layout.LayoutLine("ab\ncd", 0, 3, Style(), DefaultArea).GlyphRuns).GetSourceString());
        Assert.Equal("cd", Assert.Single(layout.LayoutLine("ab\ncd", 3, 2, Style(), DefaultArea).GlyphRuns).GetSourceString());
    }

    [Fact]
    public void A_range_may_end_inside_a_cr_lf_separator_and_neither_half_is_drawn()
    {
        var text = "ab\r\ncd";

        var toCr = LayoutOf(text, start: 0, length: 3);   // "ab" + CR
        var lfOnly = LayoutOf(text, start: 3, length: 1); // just the LF

        Assert.Equal(['a', 'b'], GlyphIds(Assert.Single(toCr.GlyphRuns)).Select(id => (char)id));
        Assert.Equal((3, 2, 1), (toCr.SourceLength, toCr.ContentLength, toCr.SeparatorLength));

        Assert.Empty(lfOnly.GlyphRuns);
        Assert.Equal((3, 1, 0, 1), (lfOnly.SourceStart, lfOnly.SourceLength, lfOnly.ContentLength, lfOnly.SeparatorLength));
    }

    [Fact]
    public void A_range_of_only_a_separator_is_an_empty_line_with_a_height()
    {
        var line = LayoutOf("\n");

        Assert.Empty(line.GlyphRuns);
        Assert.Equal((0, 1, 0, 1), (line.SourceStart, line.SourceLength, line.ContentLength, line.SeparatorLength));
        Assert.Equal((0.0, 10.0, 208.0), (line.Width, line.Height, line.Baseline));

        // The position after a trailing separator is a valid (empty) line too.
        Assert.Empty(LayoutOf("abc\n", start: 4, length: 0).GlyphRuns);
    }

    [Fact]
    public void Tab_is_refused_because_tab_stops_are_not_defined_yet()
    {
        var layout = new LineLayout(Shaper());

        var error = Assert.Throws<NotSupportedException>(() => layout.LayoutLine("ab\tcd", 0, 5, Style(), DefaultArea));
        Assert.Contains("U+0009", error.Message);
        Assert.Contains("index 2", error.Message);

        Assert.Throws<NotSupportedException>(() => layout.LayoutLine("a\t\n", 0, 3, Style(), DefaultArea)); // before the separator: still in the content

        // A range that leaves the tab out is fine: the rule is about what is laid out, not about the string.
        Assert.Equal("cd", Assert.Single(layout.LayoutLine("ab\tcd", 3, 2, Style(), DefaultArea).GlyphRuns).GetSourceString());
    }

    [Fact]
    public void A_trailing_line_separator_is_a_hard_break_accepted_and_not_drawn()
    {
        // U+2028 LINE SEPARATOR is a mandatory line break that BiDi does not know (it is whitespace there). Like a
        // paragraph separator it may end the selected line: it stays in the source range and produces no glyph.
        var text = "ABC" + U(0x2028) + "DEF"; // ABC 0-2, LS 3, DEF 4-6

        var first = LayoutOf(text, start: 0, length: 4);
        var second = LayoutOf(text, start: 4, length: 3);
        var alone = LayoutOf("ABC" + U(0x2028));

        foreach (var line in new[] { first, alone })
        {
            var run = Assert.Single(line.GlyphRuns);
            Assert.Equal(['A', 'B', 'C'], GlyphIds(run).Select(id => (char)id));   // the LS is not a glyph
            Assert.Equal([0, 1, 2], Clusters(run));
            Assert.Equal((4, 3, 1), (line.SourceLength, line.ContentLength, line.SeparatorLength));
            Assert.Equal(15, line.Width, 9);
        }

        Assert.Equal([4, 5, 6], Clusters(Assert.Single(second.GlyphRuns)));      // indices unchanged after the break
        Assert.Empty(LayoutOf(U(0x2028)).GlyphRuns);                              // a line of only a hard break is empty
    }

    [Fact]
    public void A_line_separator_inside_the_range_is_refused_because_that_is_more_than_one_line()
    {
        var layout = new LineLayout(Shaper());
        var text = "ABC" + U(0x2028) + "DEF";

        var error = Assert.Throws<ArgumentException>(() => layout.LayoutLine(text, 0, text.Length, Style(), DefaultArea));
        Assert.Contains("U+2028", error.Message);
        Assert.Contains("index 3", error.Message);

        // Only ONE structural break may end a line: a second one, of either kind, is a break before the end.
        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ABC" + U(0x2028) + "\n", 0, 5, Style(), DefaultArea));
        Assert.Throws<ArgumentException>(() => layout.LayoutLine("ABC" + U(0x2028, 0x2028), 0, 5, Style(), DefaultArea));
    }

    [Theory]
    [InlineData(0x01)] // START OF HEADING
    [InlineData(0x1F)] // INFORMATION SEPARATOR ONE (not a paragraph separator, unlike U+001C..U+001E)
    [InlineData(0x7F)] // DELETE
    [InlineData(0x200B)] // ZERO WIDTH SPACE
    public void Other_control_characters_are_shaped_as_they_are_never_discarded_silently(int codePoint)
    {
        // No policy exists for these yet, and none is invented here: they reach the shaper unchanged (with a real font
        // that usually means glyph 0), and their indices stay in the line. A complete control policy is a later ticket.
        // (VT and FF are not in this list any more: UAX #14 makes them hard breaks, and LB-1 made that authoritative.)
        var line = LayoutOf("a" + U(codePoint) + "b");

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal(['a', codePoint, 'b'], GlyphIds(run));
        Assert.Equal([0, 1, 2], Clusters(run));
    }

    [Fact]
    public void Supplementary_characters_keep_their_utf16_indices()
    {
        var line = LayoutOf(U(0x1F600) + "ab"); // GRINNING FACE: two UTF-16 units, one glyph

        var run = Assert.Single(line.GlyphRuns);
        Assert.Equal([0, 2, 3], Clusters(run));
        Assert.Equal(3 * GlyphWidth, line.Width, 9);
    }
}
