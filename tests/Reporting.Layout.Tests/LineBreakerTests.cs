using Reporting.Layout.Tests.Support;
using Reporting.Text.Bidi;
using Reporting.Text.LineBreaking;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Width-constrained line selection (LB-1, layer B) with the fake shaper: every glyph is exactly 5 pt wide at 10 pt, so
/// each expected decision is arithmetic. "aaa bbb ccc" is 55 pt; its legal breaks are after each space (at 4 and 8).
/// </summary>
public class LineBreakerTests
{
    private static BrokenLine Line(int start, int length, BreakKind kind, bool overflowing = false) => new(start, length, kind, overflowing);

    // ------------------------------------------------------------------ the required width matrix

    [Fact]
    public void A_very_wide_width_gives_one_line()
    {
        Assert.Equal([Line(0, 11, BreakKind.EndOfText)], BreakOf("aaa bbb ccc", 300));
    }

    [Fact]
    public void A_narrow_width_gives_several_legal_lines_that_tile_the_text()
    {
        // 20 pt holds four glyphs: "aaa " fits, "aaa bbb " does not.
        var lines = BreakOf("aaa bbb ccc", 20);

        Assert.Equal([Line(0, 4, BreakKind.Wrap), Line(4, 4, BreakKind.Wrap), Line(8, 3, BreakKind.EndOfText)], lines);
    }

    [Fact]
    public void A_width_exactly_equal_to_a_candidate_line_fits_and_slightly_below_selects_the_previous_break()
    {
        Assert.Equal([Line(0, 7, BreakKind.EndOfText)], BreakOf("aaa bbb", 35));                                  // exactly 7 glyphs
        Assert.Equal([Line(0, 4, BreakKind.Wrap), Line(4, 3, BreakKind.EndOfText)], BreakOf("aaa bbb", 34.999)); // one hair less

        // A trailing hard break is not drawn, so it is not measured either: "aaaa" + LF fits exactly four glyphs.
        Assert.Equal([Line(0, 5, BreakKind.Mandatory)], BreakOf("aaaa\n", 20));
        Assert.Equal([Line(0, 6, BreakKind.Mandatory)], BreakOf("aaaa\r\n", 20));
    }

    [Fact]
    public void A_long_unbreakable_word_overflows_as_one_line_and_is_never_broken_at_a_prohibited_boundary()
    {
        // "SuperLongUnbreakableIdentifier": no legal break inside; 30 glyphs = 150 pt in 20 pt.
        var word = "SuperLongUnbreakableIdentifier";
        Assert.Equal([Line(0, word.Length, BreakKind.EndOfText, overflowing: true)], BreakOf(word, 20));

        // Followed by text: the first legal segment (the word and its space) overflows, the rest continues normally.
        Assert.Equal([Line(0, word.Length + 1, BreakKind.Wrap, overflowing: true), Line(word.Length + 1, 3, BreakKind.EndOfText)], BreakOf(word + " abc", 20));
    }

    [Fact]
    public void A_mandatory_break_wins_before_the_width_is_exhausted()
    {
        Assert.Equal([Line(0, 3, BreakKind.Mandatory), Line(3, 7, BreakKind.EndOfText)], BreakOf("aa\nbbbb cc", 300));
        Assert.Equal([Line(0, 4, BreakKind.Mandatory), Line(4, 2, BreakKind.EndOfText)], BreakOf("aa\r\nbb", 300));   // CR LF is one break, never split
        Assert.Equal([Line(0, 3, BreakKind.Mandatory), Line(3, 2, BreakKind.EndOfText)], BreakOf("aa" + U(0x2028) + "bb", 300)); // LINE SEPARATOR inside a BiDi paragraph
        Assert.Equal([Line(0, 3, BreakKind.Mandatory), Line(3, 2, BreakKind.EndOfText)], BreakOf("aa" + U(0x0B) + "bb", 300));   // VT: a hard break to UAX #14
    }

    [Fact]
    public void Empty_text_is_one_empty_line()
    {
        Assert.Equal([Line(0, 0, BreakKind.EndOfText)], BreakOf("", 100));
        Assert.Equal([Line(2, 0, BreakKind.EndOfText)], BreakOf("abcd", 100, start: 2, length: 0));
    }

    [Fact]
    public void A_trailing_hard_break_ends_the_last_line_and_starts_no_empty_one()
    {
        Assert.Equal([Line(0, 4, BreakKind.Mandatory)], BreakOf("aaa\n", 300));
        Assert.Equal([Line(0, 4, BreakKind.Mandatory), Line(4, 1, BreakKind.Mandatory)], BreakOf("aaa\n\n", 300)); // an empty paragraph IS a line
        Assert.Equal([Line(0, 1, BreakKind.Mandatory)], BreakOf("\n", 300));
    }

    [Fact]
    public void Multiple_paragraphs_never_share_a_line()
    {
        Assert.Equal([Line(0, 3, BreakKind.Mandatory), Line(3, 2, BreakKind.EndOfText)], BreakOf("aa\nbb", 300));

        // U+001C ends a paragraph to the BiDi algorithm although UAX #14 sees no break there: the paragraph wins.
        Assert.Equal([Line(0, 3, BreakKind.Mandatory), Line(3, 2, BreakKind.EndOfText)], BreakOf("aa" + U(0x1C) + "bb", 300));
        Assert.Equal([Line(0, 3, BreakKind.Mandatory)], BreakOf("aa" + U(0x1C), 300));
    }

    // ------------------------------------------------------------------ policies

    [Fact]
    public void Trailing_whitespace_hangs_it_stays_in_the_line_but_is_not_measured_for_fit()
    {
        // ADR-014 (amends ADR-013 section 4): "aaa " is four source characters, but its trailing space hangs, so the
        // line measures 15 pt and fits 15 pt exactly. The space is still part of the line's range - nothing is trimmed.
        Assert.Equal([Line(0, 4, BreakKind.Wrap), Line(4, 3, BreakKind.EndOfText)], BreakOf("aaa bbb", 15));
        Assert.Equal([Line(0, 4, BreakKind.Wrap, overflowing: true), Line(4, 3, BreakKind.EndOfText, overflowing: true)], BreakOf("aaa bbb", 14.999));

        // Several spaces hang together (UAX #14 keeps them on the line that ends; UAX #9 L1 moves them to its end).
        Assert.Equal([Line(0, 6, BreakKind.Wrap), Line(6, 3, BreakKind.EndOfText)], BreakOf("aaa   bbb", 15));
    }

    [Fact]
    public void Leading_whitespace_is_measured_like_any_other_character()
    {
        // "  aa bb": the two leading spaces belong to the content: "  aa " measures 20 pt, not 10, and fits 20 pt exactly.
        Assert.Equal([Line(0, 5, BreakKind.Wrap), Line(5, 2, BreakKind.EndOfText)], BreakOf("  aa bb", 20));

        // One hair narrower, the first word no longer fits after them - and UAX #14 allows a break AFTER the leading
        // spaces (LB18), so they form a line of their own (which measures 0: it is all trailing whitespace).
        Assert.Equal([Line(0, 2, BreakKind.Wrap), Line(2, 3, BreakKind.Wrap), Line(5, 2, BreakKind.EndOfText)], BreakOf("  aa bb", 19.999));
    }

    [Fact]
    public void Width_zero_gives_the_smallest_legal_segment_per_line_all_overflowing()
    {
        Assert.Equal([Line(0, 3, BreakKind.Wrap, true), Line(3, 2, BreakKind.EndOfText, true)], BreakOf("aa bb", 0));
    }

    [Fact]
    public void Lines_are_chosen_on_the_logical_text_whatever_the_direction()
    {
        // Two Arabic words in a right-to-left paragraph: the first line holds the first word in READING order.
        var text = Marhaba + " " + Alam; // [0,6) marhaba + space, [6,10) aalam
        var style = Style(ParagraphDirection.RightToLeft);

        Assert.Equal([Line(0, 6, BreakKind.Wrap), Line(6, 4, BreakKind.EndOfText)], BreakOf(text, 30, style));
        Assert.Equal([Line(0, 10, BreakKind.EndOfText)], BreakOf(text, 50, style));
    }

    [Fact]
    public void A_range_inside_a_larger_text_keeps_absolute_indices()
    {
        Assert.Equal([Line(3, 4, BreakKind.Wrap), Line(7, 3, BreakKind.EndOfText)], BreakOf("XX aaa bbb YY", 20, start: 3, length: 7));
    }

    // ------------------------------------------------------------------ the contract with LineLayout

    [Theory]
    [InlineData("aaa bbb ccc", 20.0)]
    [InlineData("aaa bbb ccc", 34.999)]
    [InlineData("SuperLongUnbreakableIdentifier abc", 20.0)]
    [InlineData("aa\nbbbb cc\r\ndd", 25.0)]
    [InlineData("aaa\n\n", 300.0)]
    [InlineData("", 300.0)]
    public void Every_line_tiles_the_text_and_lays_out_with_the_same_fit_decision(string text, double width)
    {
        var lines = BreakOf(text, width);
        var layout = new LineLayout(Shaper());

        // Tiling: contiguous, in logical order, every character in exactly one line.
        Assert.Equal(0, lines[0].Start);
        Assert.Equal(text.Length, lines[^1].End);
        Assert.All(lines.Zip(lines.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
        Assert.All(lines.Skip(text.Length == 0 ? 1 : 0), line => Assert.True(line.Length > 0));

        foreach (var line in lines)
        {
            var laid = layout.LayoutLine(text, line.Start, line.Length, Style(), new LineArea(0, 0, width));

            Assert.Equal(line.IsOverflowing, laid.Overflows);
            if (!line.IsOverflowing) Assert.True(laid.Width <= width);
            Assert.Equal(line.BreakKind == BreakKind.Mandatory, laid.SeparatorLength > 0);
            Assert.All(laid.GlyphRuns, run => Assert.InRange(run.SourceStart, line.Start, line.End - 1));
        }
    }

    [Fact]
    public void Break_kinds_say_why_each_line_ended()
    {
        var lines = BreakOf("aaa bbb\nccc", 20);

        Assert.Equal([BreakKind.Wrap, BreakKind.Mandatory, BreakKind.EndOfText], lines.Select(l => l.BreakKind));
    }

    // ------------------------------------------------------------------ SOFT HYPHEN: legal, reported, not selected (V1 policy)

    /// <summary>"abc<SHY>def ghi": UAX #14 allows a break at 4 (after the soft hyphen, conditional) and at 8 (after the space).</summary>
    private static readonly string AbcShyDefGhi = "abc" + U(0xAD) + "def ghi";

    [Fact]
    public void A_soft_hyphen_break_that_would_fit_is_not_selected_and_the_word_overflows_to_the_next_supported_break()
    {
        // 20 pt holds "abc<SHY>" (4 fake glyphs; 15 pt if SHY were counted as zero-width) but not "abc<SHY>def " (40 pt).
        // The only break that fits is the conditional one, so the line is the smallest SUPPORTED segment and overflows:
        // not broken at the soft hyphen, not broken anywhere illegal.
        Assert.Equal([Line(0, 8, BreakKind.Wrap, overflowing: true), Line(8, 3, BreakKind.EndOfText)], BreakOf(AbcShyDefGhi, 20));
        Assert.Equal([Line(0, 8, BreakKind.Wrap, overflowing: true), Line(8, 3, BreakKind.EndOfText)], BreakOf(AbcShyDefGhi, 15));

        // With no supported break at all, the whole word is one overflowing line.
        var word = "co" + U(0xAD) + "op";
        Assert.Equal([Line(0, 5, BreakKind.EndOfText, overflowing: true)], BreakOf(word, 15));

        // Absolute indices inside a larger text.
        Assert.Equal([Line(3, 5, BreakKind.EndOfText, overflowing: true)], BreakOf("xx " + word + " yy", 15, start: 3, length: 5));
    }

    [Fact]
    public void A_normal_supported_break_before_or_after_a_soft_hyphen_is_selected_as_usual()
    {
        // After: "abc<SHY>def " fits 40 pt exactly; the break after the space is taken, the soft hyphen stays inside.
        Assert.Equal([Line(0, 8, BreakKind.Wrap), Line(8, 3, BreakKind.EndOfText)], BreakOf(AbcShyDefGhi, 40));

        // Before: "ab cd<SHY>ef" at 15 pt - "ab " fits and is taken; the rest, which could only break at the soft hyphen,
        // overflows as one segment. At 25 pt it fits.
        var text = "ab cd" + U(0xAD) + "ef";
        Assert.Equal([Line(0, 3, BreakKind.Wrap), Line(3, 5, BreakKind.EndOfText, overflowing: true)], BreakOf(text, 15));
        Assert.Equal([Line(0, 3, BreakKind.Wrap), Line(3, 5, BreakKind.EndOfText)], BreakOf(text, 25));

        // A visible hyphen or a space where the soft hyphen was: an ordinary supported break.
        Assert.Equal([Line(0, 3, BreakKind.Wrap), Line(3, 2, BreakKind.EndOfText)], BreakOf("co-op", 15));
        Assert.Equal([Line(0, 3, BreakKind.Wrap), Line(3, 2, BreakKind.EndOfText)], BreakOf("co" + U(0x2010) + "op", 15));
        Assert.Equal([Line(0, 3, BreakKind.Wrap), Line(3, 2, BreakKind.EndOfText)], BreakOf("co op", 15));

        // Everything fits: one line, the soft hyphen inside it.
        Assert.Equal([Line(0, 11, BreakKind.EndOfText)], BreakOf(AbcShyDefGhi, 300));
    }

    [Fact]
    public void The_skipped_soft_hyphen_opportunity_stays_visible_in_the_opportunity_diagnostics()
    {
        // Layer A still reports it, with its own kind: nothing is lost, only not selected.
        var opportunities = LineBreakResolver.Resolve(AbcShyDefGhi).Opportunities;
        Assert.Equal(
            [new LineBreakOpportunity(4, LineBreakKind.ConditionalHyphen, 0), new LineBreakOpportunity(8, LineBreakKind.Allowed, 0), new LineBreakOpportunity(11, LineBreakKind.Mandatory, 0)],
            opportunities.ToArray());

        // Layer B, at every width from 0 to 60 pt: no line ends at the conditional break, and BreakKind.ConditionalHyphen
        // (kept for the future presentation policy) is never produced in LB-1.
        for (var width = 0; width <= 60; width++)
        {
            var lines = BreakOf(AbcShyDefGhi, width);
            Assert.DoesNotContain(lines, line => line.End == 4);
            Assert.DoesNotContain(lines, line => line.BreakKind == BreakKind.ConditionalHyphen);
        }
    }

    [Fact]
    public void A_paragraph_end_right_after_a_soft_hyphen_still_ends_the_line()
    {
        // "co<SHY><U+001C>op": to UAX #14 the separator is a mark on the soft hyphen, so the break after it is conditional;
        // to UAX #9 it ends a paragraph. The paragraph wins - the skip applies to wrapping, never to a paragraph end.
        var text = "co" + U(0xAD, 0x1C) + "op";
        Assert.Equal(LineBreakKind.ConditionalHyphen, LineBreakResolver.Resolve(text).Opportunities[0].Kind);
        Assert.Equal([Line(0, 4, BreakKind.Mandatory), Line(4, 2, BreakKind.EndOfText)], BreakOf(text, 300));
    }

    [Fact]
    public void A_mandatory_break_or_the_end_of_the_text_after_a_soft_hyphen_is_not_conditional()
    {
        var text = "co" + U(0xAD) + "\nop" + U(0xAD);
        Assert.Equal([Line(0, 4, BreakKind.Mandatory), Line(4, 3, BreakKind.EndOfText)], BreakOf(text, 300));
    }

    // ------------------------------------------------------------------ refusals and arguments

    [Fact]
    public void Tab_is_refused_like_in_layout()
    {
        Assert.Throws<NotSupportedException>(() => BreakOf("aa\tbb", 300));
    }

    [Fact]
    public void Arguments_are_checked()
    {
        var breaker = new LineBreaker(Shaper());
        var style = Style();

        Assert.Throws<ArgumentNullException>(() => new LineBreaker(null!));
        Assert.Throws<ArgumentNullException>(() => breaker.BreakLines(null!, 0, 0, style, 10));
        Assert.Throws<ArgumentNullException>(() => breaker.BreakLines("abc", 0, 3, null!, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => breaker.BreakLines("abc", -1, 1, style, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => breaker.BreakLines("abc", 2, 2, style, 10));
        Assert.Throws<ArgumentException>(() => breaker.BreakLines(U(0x1F600), 1, 1, style, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => breaker.BreakLines("abc", 0, 3, style, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => breaker.BreakLines("abc", 0, 3, style, -1));
    }
}
