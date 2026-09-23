using Reporting.Text.LineBreaking;

namespace Reporting.Text.Tests.LineBreaking;

/// <summary>
/// Readable behaviour the layout engine relies on. Correctness of the algorithm as a whole is established by
/// <see cref="LineBreakConformanceTests"/>; these tests document the API contract (boundaries, absolute UTF-16
/// indices, mandatory breaks and their lengths, ranges inside a larger string) and the Unicode 18 cases.
///
/// SOURCE SAFETY: no invisible or right-to-left character appears in code; every one is built from numeric code
/// points by <see cref="U"/>, with the text in a comment.
/// </summary>
public class LineBreakResolverTests
{
    private static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    private static readonly string Marhaba = U(0x645, 0x631, 0x62D, 0x628, 0x627); // "marhaba"

    /// <summary>The indices where a line may or must start, for the whole text.</summary>
    private static int[] Breaks(string text) => [.. LineBreakResolver.Resolve(text).Opportunities.Select(o => o.Index)];

    // ------------------------------------------------------------------ the boundary contract

    [Fact]
    public void An_opportunity_is_the_index_where_the_next_line_would_start()
    {
        // "ABC DEF": a line may end after the space, so the next line would start at 4; the text ends at 7.
        var result = LineBreakResolver.Resolve("ABC DEF");

        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Allowed, 0), new LineBreakOpportunity(7, LineBreakKind.Mandatory, 0)], result.Opportunities.ToArray());
        Assert.True(result.IsBreakOpportunity(4));
        Assert.False(result.IsBreakOpportunity(3)); // not before the space (LB7)
        Assert.False(result.IsBreakOpportunity(1)); // not inside a word (LB28)
        Assert.Same("ABC DEF", result.Text);
        Assert.Equal((0, 7, 7), (result.Start, result.Length, result.End));
    }

    [Fact]
    public void The_start_is_never_a_break_and_the_end_always_is()
    {
        Assert.Equal([1], Breaks("A"));
        Assert.False(LineBreakResolver.Resolve("A").IsBreakOpportunity(0)); // LB2

        // An empty text is sot followed by eot: the one break is at its (empty) end, and no character caused it.
        var empty = Assert.Single(LineBreakResolver.Resolve("").Opportunities.ToArray());
        Assert.Equal(new LineBreakOpportunity(0, LineBreakKind.Mandatory, 0), empty);
        Assert.False(empty.IsHardBreak);
    }

    [Fact]
    public void Opportunities_are_strictly_increasing_and_end_at_the_end()
    {
        var text = "The quick brown fox jumps over the lazy dog, 2 x 3 = 6.";
        var result = LineBreakResolver.Resolve(text);

        var indices = result.Opportunities.Select(o => o.Index).ToArray();
        Assert.Equal(indices.Distinct().Order(), indices);
        Assert.Equal(text.Length, indices[^1]);
        Assert.All(indices, i => Assert.True(result.IsBreakOpportunity(i)));
        Assert.Equal(result.Opportunities.Length, Enumerable.Range(0, text.Length + 1).Count(result.IsBreakOpportunity));
    }

    // ------------------------------------------------------------------ mandatory breaks

    public static TheoryData<string, string, int> HardBreaks => new()
    {
        { "LF", U(0x0A), 1 },
        { "CR", U(0x0D), 1 },
        { "CR LF", U(0x0D, 0x0A), 2 },
        { "NEL", U(0x85), 1 },
        { "LINE TABULATION (VT)", U(0x0B), 1 },
        { "FORM FEED", U(0x0C), 1 },
        { "LINE SEPARATOR", U(0x2028), 1 },
        { "PARAGRAPH SEPARATOR", U(0x2029), 1 },
    };

    [Theory]
    [MemberData(nameof(HardBreaks))]
    public void A_hard_break_is_a_mandatory_opportunity_that_carries_its_own_length(string name, string hardBreak, int length)
    {
        // "AB" + break + "CD": the only opportunities are after the break (mandatory) and at the end.
        var text = "AB" + hardBreak + "CD";

        var result = LineBreakResolver.Resolve(text);

        Assert.Equal(
            [new LineBreakOpportunity(2 + length, LineBreakKind.Mandatory, length), new LineBreakOpportunity(text.Length, LineBreakKind.Mandatory, 0)],
            result.Opportunities.ToArray());
        Assert.True(result.Opportunities[0].IsHardBreak, name);
        Assert.False(result.IsBreakOpportunity(2), name); // not before the hard break (LB6)
    }

    [Fact]
    public void CR_LF_is_one_hard_break_and_is_never_split()
    {
        var result = LineBreakResolver.Resolve("AB\r\nCD");

        Assert.False(result.IsBreakOpportunity(3)); // between CR and LF: LB5, CR × LF
        Assert.Equal(new LineBreakOpportunity(4, LineBreakKind.Mandatory, 2), result.Opportunities[0]);

        Assert.Equal([new LineBreakOpportunity(2, LineBreakKind.Mandatory, 2)], LineBreakResolver.Resolve("\r\n").Opportunities.ToArray());
        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Mandatory, 2)], LineBreakResolver.Resolve("AB\r\n").Opportunities.ToArray());

        // CR alone and LF alone are one unit each; LF CR is two breaks (after the LF at 2, after the CR at 3).
        Assert.Equal([3, 4, 6], Breaks("AB\n\rCD"));
        Assert.Equal([1, 1], LineBreakResolver.Resolve("AB\n\rCD").Opportunities.Take(2).Select(o => o.HardBreakLength));
    }

    [Fact]
    public void A_hard_break_at_the_end_of_the_text_is_reported_as_such()
    {
        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Mandatory, 1)], LineBreakResolver.Resolve("ABC\n").Opportunities.ToArray()); // the break and eot coincide
        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.Mandatory, 0)], LineBreakResolver.Resolve("ABC").Opportunities.ToArray());  // eot alone: no character caused it
    }

    [Fact]
    public void Information_separators_are_not_breaks_to_uax14()
    {
        // U+001C..U+001E end a paragraph to the BiDi algorithm but are class CM here: no opportunity. The layout layer
        // honours both algorithms (a line never crosses a BiDi paragraph); this layer states UAX #14 only.
        Assert.Equal([5], Breaks("AB" + U(0x1C) + "CD"));
    }

    // ------------------------------------------------------------------ UTF-16 indices

    [Fact]
    public void A_range_inside_a_larger_string_is_its_own_text_with_absolute_indices()
    {
        var text = "XX ABC DEF YY";

        var result = LineBreakResolver.Resolve(text, 3, 7); // "ABC DEF"

        Assert.Equal([7, 10], result.Opportunities.Select(o => o.Index));
        Assert.Equal((3, 7, 10), (result.Start, result.Length, result.End));
        Assert.False(result.IsBreakOpportunity(3));  // sot of the range
        Assert.False(result.IsBreakOpportunity(11)); // outside the range
        Assert.False(result.IsBreakOpportunity(2));

        // The characters outside the range are not looked at: the range ends before a space, yet its end is eot.
        Assert.Equal([new LineBreakOpportunity(5, LineBreakKind.Mandatory, 0)], LineBreakResolver.Resolve(text, 3, 2).Opportunities.ToArray());
    }

    [Fact]
    public void Surrogate_pairs_are_never_split_and_supplementary_characters_break_by_their_class()
    {
        var emoji = U(0x1F600, 0x1F600); // two GRINNING FACE (ID): a break between them is allowed (LB31), never inside a pair
        Assert.Equal([2, 4], Breaks(emoji));

        var flags = U(0x1F1E6, 0x1F1E8, 0x1F1E6, 0x1F1E8); // RI RI RI RI: only between pairs (LB30a)
        Assert.Equal([4, 8], Breaks(flags));

        var mixed = "a " + U(0x1D400) + " b"; // MATHEMATICAL BOLD CAPITAL A (AL): a 0, sp 1, pair 2-3, sp 4, b 5
        Assert.Equal([2, 5, 6], Breaks(mixed));

        Assert.Throws<ArgumentException>(() => LineBreakResolver.Resolve(emoji, 1, 2));
        Assert.Throws<ArgumentException>(() => LineBreakResolver.Resolve(emoji, 0, 1));
    }

    // ------------------------------------------------------------------ marks, joiners, complex scripts

    [Fact]
    public void Combining_marks_stay_with_their_base()
    {
        var vocalised = U(0x645, 0x64E, 0x631, 0x652, 0x62D); // meem fatha reh sukun hah: AL CM AL CM AL
        Assert.Equal([5], Breaks(vocalised));                   // nothing inside the word (LB9, LB28)

        Assert.Equal([3, 4], Breaks("e" + U(0x301) + " x"));   // e + COMBINING ACUTE: no break before the mark; after the space only

        // A mark after a space has no base: it is AL (LB10), and the space breaks before it (LB18).
        Assert.Equal([2, 4], Breaks("a " + U(0x301) + "b"));
    }

    [Fact]
    public void Zero_width_joiner_sequences_do_not_break()
    {
        var family = U(0x1F468, 0x200D, 0x1F469, 0x200D, 0x1F467); // man ZWJ woman ZWJ girl
        Assert.Equal([family.Length], Breaks(family));

        Assert.Equal([3], Breaks("a" + U(0x200D) + "b")); // LB8a: no break after ZWJ
    }

    [Fact]
    public void Thai_breaks_by_the_default_classes_not_by_a_dictionary()
    {
        // "sawasdee": SA letters resolve to AL and SA marks to CM (LB1), so a Thai word is unbreakable inside and
        // breaks only at spaces - the default behaviour without dictionary segmentation, which is out of scope.
        var sawasdee = U(0x0E2A, 0x0E27, 0x0E31, 0x0E2A, 0x0E14, 0x0E35);
        Assert.Equal([6], Breaks(sawasdee));
        Assert.Equal([7, 13], Breaks(sawasdee + " " + sawasdee));
    }

    // ------------------------------------------------------------------ the everyday rules

    [Fact]
    public void Spaces_hyphens_dashes_and_numbers_break_as_the_rules_say()
    {
        Assert.Equal([3, 4], Breaks("a  b"));                         // after the LAST of several spaces (LB7, LB18)
        Assert.Equal([3, 5], Breaks("co-op"));                        // after a hyphen-minus, not before it (LB21)
        Assert.Equal([5, 10], Breaks("well" + U(0x2013) + "known"));  // after an EN DASH (BA)
        Assert.Equal([9, 12], Breaks("1,250.75 JOD"));                // nothing inside a number (LB25)
        Assert.Equal([2, 3], Breaks("a" + U(0x09) + "b"));            // TAB is BA: a break after it is legal here; layout still refuses TAB
        Assert.Equal([4, 8, 9], Breaks("(a) (b) c"));                 // not inside the parentheses (LB14, LB13); after the spaces
        Assert.Equal([2, 4], Breaks("a" + U(0x200B) + "b" + U(0x200B))); // ZERO WIDTH SPACE: a break after it (LB8)
        Assert.Equal([4], Breaks("a" + U(0xA0) + "b" + U(0xA0)));     // NO-BREAK SPACE: glue (LB12, LB12a)
    }

    [Fact]
    public void Right_to_left_text_is_broken_in_logical_order_like_any_other()
    {
        // Line breaking knows no direction: the opportunities of Arabic words are after the spaces, in logical order.
        var text = Marhaba + " " + Marhaba + " " + Marhaba; // 5 + 1 + 5 + 1 + 5

        Assert.Equal([6, 12, 17], Breaks(text));
    }

    // ------------------------------------------------------------------ Unicode 18 (UAX #14 revision 57)

    [Fact]
    public void Unicode_18_soft_hyphen_is_an_unambiguous_hyphen()
    {
        // U+00AD SOFT HYPHEN moved from BA to HH in Unicode 18. A break after it is allowed inside a word (LB21 × HH,
        // then LB31), but not after a WORD-INITIAL one (LB20a) and not after a Hebrew letter before non-Hebrew (LB21a).
        Assert.Equal([4, 7], Breaks("abc" + U(0xAD) + "def"));
        Assert.Equal([4], Breaks(U(0xAD) + "abc"));                          // sot HH × AL
        Assert.Equal([6], Breaks("x " + U(0xAD) + "abc").Skip(1));           // after a space: SP HH × AL
        Assert.Equal([4], Breaks(U(0x5D0) + U(0xAD) + "ab"));                // HL HH × [^HL]
        Assert.Equal([2, 4], Breaks(U(0x5D0) + U(0xAD) + U(0x5D1, 0x5D2)));  // HL HH HL: the break after the hyphen stays
    }

    [Fact]
    public void Unicode_18_figure_dash_and_en_dash_are_break_after()
    {
        // U+2012 and U+2013 moved from HH to BA: a break after them is allowed even at the start of a word, where an
        // unambiguous hyphen would not allow one (LB20a).
        Assert.Equal([1, 3], Breaks(U(0x2012) + "ab"));
        Assert.Equal([1, 3], Breaks(U(0x2013) + "ab"));
        Assert.Equal([3], Breaks(U(0x2010) + "ab")); // U+2010 HYPHEN stays HH: no break after a word-initial one
    }

    [Fact]
    public void Unicode_18_does_not_break_between_a_dash_and_a_no_break_space()
    {
        // LB12a became [^SP HY HH] × GL: after BA (an EN DASH) a NO-BREAK SPACE is glued; after HY (HYPHEN-MINUS) it is not.
        Assert.Equal([4], Breaks("a" + U(0x2013) + U(0xA0) + "b"));
        Assert.Equal([2, 4], Breaks("a-" + U(0xA0) + "b"));
    }

    // ------------------------------------------------------------------ SOFT HYPHEN: a conditional break

    private static LineBreakOpportunity[] Opportunities(string text) => [.. LineBreakResolver.Resolve(text).Opportunities];

    [Fact]
    public void A_soft_hyphen_gives_the_uax14_opportunity_after_it_reported_as_conditional()
    {
        // "co<SHY>op": SHY is HH in Unicode 18 - no break before it (LB21), a break after it (LB31).
        Assert.Equal(LineBreakClass.HH, UnicodeLineBreakData.GetClass(0xAD));
        var text = "co" + U(0xAD) + "op";
        var result = LineBreakResolver.Resolve(text);

        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.ConditionalHyphen, 0), new LineBreakOpportunity(5, LineBreakKind.Mandatory, 0)], result.Opportunities.ToArray());
        Assert.False(result.IsBreakOpportunity(2)); // never before the soft hyphen
        Assert.True(result.IsBreakOpportunity(3));  // as legal as any allowed break: only its kind differs
    }

    [Fact]
    public void A_break_after_a_visible_hyphen_or_a_space_is_an_ordinary_allowed_break()
    {
        // Same place, same legality, different kind: only SHY is conditional. U+2010 HYPHEN is HH too - the class
        // is not what makes a break conditional; the invisible soft hyphen is.
        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.Allowed, 0), new LineBreakOpportunity(5, LineBreakKind.Mandatory, 0)], Opportunities("co-op"));
        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.Allowed, 0), new LineBreakOpportunity(5, LineBreakKind.Mandatory, 0)], Opportunities("co" + U(0x2010) + "op"));
        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.Allowed, 0), new LineBreakOpportunity(5, LineBreakKind.Mandatory, 0)], Opportunities("co op"));

        // SHY followed by a space: the break is after the SPACE (LB7, LB18), an ordinary one.
        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Allowed, 0), new LineBreakOpportunity(6, LineBreakKind.Mandatory, 0)], Opportunities("co" + U(0xAD) + " op"));
    }

    [Fact]
    public void Where_the_rules_give_no_break_after_a_soft_hyphen_nothing_conditional_is_reported()
    {
        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Mandatory, 0)], Opportunities(U(0xAD) + "abc"));  // word-initial (LB20a)
        Assert.Equal([new LineBreakOpportunity(4, LineBreakKind.Mandatory, 0)], Opportunities("abc" + U(0xAD)));  // the end of the text is LB3, not a hyphenation
        Assert.Equal(
            [new LineBreakOpportunity(5, LineBreakKind.Mandatory, 1), new LineBreakOpportunity(6, LineBreakKind.Mandatory, 0)],
            Opportunities("abc" + U(0xAD) + "\nd"));                                                                 // before a hard break (LB6), then the hard break
        Assert.Equal([new LineBreakOpportunity(3, LineBreakKind.Mandatory, 0)], Opportunities(U(0x5D0) + U(0xAD) + "a"));  // HL HH x non-Hebrew (LB21a)
    }

    [Fact]
    public void A_soft_hyphen_with_a_combining_mark_is_one_conditional_break_and_ranges_stay_absolute()
    {
        // "co<SHY><COMBINING ACUTE>op": the mark attaches to SHY (LB9), so the one break is after the mark.
        Assert.Equal(
            [new LineBreakOpportunity(4, LineBreakKind.ConditionalHyphen, 0), new LineBreakOpportunity(6, LineBreakKind.Mandatory, 0)],
            Opportunities("co" + U(0xAD, 0x301) + "op"));

        // A range that does not start at 0: indices are absolute into the original string.
        var text = "xx co" + U(0xAD) + "op yy";
        Assert.Equal(
            [new LineBreakOpportunity(6, LineBreakKind.ConditionalHyphen, 0), new LineBreakOpportunity(8, LineBreakKind.Mandatory, 0)],
            LineBreakResolver.Resolve(text, 3, 5).Opportunities.ToArray());
        Assert.Equal(LineBreakKind.ConditionalHyphen, LineBreakResolver.Resolve(text).Opportunities.Single(o => o.Index == 6).Kind);
    }

    // ------------------------------------------------------------------ LB1: the default resolution of AI, CB, CJ, SA, SG, XX
    //
    // Each test first checks that the table really gives the UNRESOLVED class (so it cannot pass vacuously), then shows
    // a boundary that the resolved class decides differently from the obvious wrong resolution.

    [Fact]
    public void LB1_AI_SG_and_XX_resolve_to_AL()
    {
        Assert.Equal(LineBreakClass.AI, UnicodeLineBreakData.GetClass(0x00A7)); // SECTION SIGN (ambiguous width)
        Assert.Equal(LineBreakClass.AI, UnicodeLineBreakData.GetClass(0x2460)); // CIRCLED DIGIT ONE
        Assert.Equal(LineBreakClass.SG, UnicodeLineBreakData.GetClass(0xD800));
        Assert.Equal(LineBreakClass.SG, UnicodeLineBreakData.GetClass(0xDC00));
        Assert.Equal(LineBreakClass.XX, UnicodeLineBreakData.GetClass(0x0378)); // unassigned, Greek block
        Assert.Equal(LineBreakClass.XX, UnicodeLineBreakData.GetClass(0xE000)); // private use

        // As AL each is glued to letters on both sides (LB28); as ID - the East Asian reading of AI - both would break.
        Assert.Equal([3], Breaks("a" + U(0x00A7) + "b"));
        Assert.Equal([3], Breaks("a" + U(0x2460) + "b"));
        Assert.Equal([3], Breaks("a" + U(0x0378) + "b"));
        Assert.Equal([3], Breaks("a" + U(0xE000) + "b"));
        Assert.Equal([3], Breaks(new string(['a', (char)0xD800, 'b']))); // lone surrogates: classified, never dropped or split
        Assert.Equal([3], Breaks(new string(['a', (char)0xDC00, 'b'])));

        // And like a letter: no break before a digit (LB23 AL x NU), a break after an ideograph (ID / AL, LB31).
        Assert.Equal([2], Breaks(U(0x00A7) + "1"));
        Assert.Equal([1, 2], Breaks(U(0x4E00, 0x00A7)));
    }

    [Fact]
    public void LB1_SA_with_general_category_Mn_or_Mc_resolves_to_CM()
    {
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x0E31)); // THAI CHARACTER MAI HAN-AKAT, Mn
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x17B6)); // KHMER VOWEL SIGN AA, Mc
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x102B)); // MYANMAR VOWEL SIGN TALL AA, Mc
        Assert.Equal(UnicodeLineBreakData.Mark, UnicodeLineBreakData.GetFlags(0x0E31) & UnicodeLineBreakData.Mark);
        Assert.Equal(UnicodeLineBreakData.Mark, UnicodeLineBreakData.GetFlags(0x17B6) & UnicodeLineBreakData.Mark);
        Assert.Equal(UnicodeLineBreakData.Mark, UnicodeLineBreakData.GetFlags(0x102B) & UnicodeLineBreakData.Mark);

        // As CM the mark joins whatever precedes it (LB9), even an ideograph: no break. As AL it would be ID / AL.
        Assert.Equal([2], Breaks(U(0x4E00, 0x0E31)));
        Assert.Equal([2], Breaks(U(0x4E00, 0x17B6)));
        Assert.Equal([2], Breaks(U(0x4E00, 0x102B)));

        // After a space there is nothing to join (LB9 excludes SP), so LB10 makes it AL: the break after the space stays.
        Assert.Equal([2, 3], Breaks("a " + U(0x0E31)));
    }

    [Fact]
    public void LB1_other_SA_resolves_to_AL_so_there_is_no_dictionary_breaking()
    {
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x0E01)); // THAI CHARACTER KO KAI, Lo
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x0E81)); // LAO LETTER KO, Lo
        Assert.Equal(LineBreakClass.SA, UnicodeLineBreakData.GetClass(0x1780)); // KHMER LETTER KA, Lo
        Assert.Equal(0, UnicodeLineBreakData.GetFlags(0x0E01) & UnicodeLineBreakData.Mark);

        // As AL: an ideograph before it allows a break (ID / AL); a letter or digit next to it does not (LB28, LB23).
        Assert.Equal([1, 2], Breaks(U(0x4E00, 0x0E01)));
        Assert.Equal([2], Breaks("a" + U(0x0E01)));
        Assert.Equal([2], Breaks(U(0x0E01) + "1"));

        // A whole Thai / Lao / Khmer "sentence" without spaces has no break inside: word boundaries would need a
        // dictionary, which LB-1 does not have. Only spaces break it.
        Assert.Equal([6], Breaks(U(0x0E01, 0x0E32, 0x0E23, 0x0E1A, 0x0E49, 0x0E32)));
        Assert.Equal([4], Breaks(U(0x0E81, 0x0EB2, 0x0E99, 0x0EB5)));
        Assert.Equal([4], Breaks(U(0x1780, 0x17B6, 0x179A, 0x1780)));
        Assert.Equal([3, 5], Breaks(U(0x0E01, 0x0E32) + " " + U(0x0E01, 0x0E32)));
    }

    [Fact]
    public void LB1_CJ_resolves_to_NS_not_to_ID()
    {
        Assert.Equal(LineBreakClass.CJ, UnicodeLineBreakData.GetClass(0x3041)); // HIRAGANA LETTER SMALL A
        Assert.Equal(LineBreakClass.CJ, UnicodeLineBreakData.GetClass(0x30FC)); // KATAKANA-HIRAGANA PROLONGED SOUND MARK
        Assert.Equal(LineBreakClass.ID, UnicodeLineBreakData.GetClass(0x3042)); // HIRAGANA LETTER A

        // As NS there is no break BEFORE it (LB21 x NS); the break after it stays (NS / ID). As ID ("loose" Japanese
        // line breaking, a tailoring) there would be a break before it too.
        Assert.Equal([2, 3], Breaks(U(0x3042, 0x3041, 0x3042)));
        Assert.Equal([2, 3], Breaks(U(0x3042, 0x30FC, 0x3042)));

        // And as NS it stays after closing punctuation even across spaces (LB16 (CL | CP) SP* x NS).
        Assert.Equal([3], Breaks(U(0x300D, 0x20, 0x3041)));
    }

    [Fact]
    public void LB1_leaves_CB_unresolved_and_LB20_breaks_before_and_after_it()
    {
        Assert.Equal(LineBreakClass.CB, UnicodeLineBreakData.GetClass(0xFFFC)); // OBJECT REPLACEMENT CHARACTER

        // LB1 has no default row for CB; LB20 then allows a break on both sides. Were it resolved to AL, "a<OBJ>b"
        // would have no break at all.
        Assert.Equal([1, 2, 3], Breaks("a" + U(0xFFFC) + "b"));
        Assert.Equal([1, 2], Breaks(U(0xFFFC, 0xFFFC)));
    }

    // ------------------------------------------------------------------ housekeeping

    [Fact]
    public void Arguments_are_checked()
    {
        Assert.Throws<ArgumentNullException>(() => LineBreakResolver.Resolve(null!));
        Assert.Throws<ArgumentNullException>(() => LineBreakResolver.Resolve(null!, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LineBreakResolver.Resolve("abc", -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LineBreakResolver.Resolve("abc", 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LineBreakResolver.Resolve("abc", 2, 2));
        Assert.Equal("18.0.0", LineBreakResolver.UnicodeVersion);
    }

    [Fact]
    public void Resolution_is_deterministic_and_thread_safe()
    {
        var text = string.Concat(Enumerable.Repeat("Invoice INV-2026-00125 - " + Marhaba + " 1,250.75 JOD\n", 20));
        var expected = LineBreakResolver.Resolve(text).Opportunities;

        var results = new bool[8];
        Parallel.For(0, results.Length, i => results[i] = LineBreakResolver.Resolve(text).Opportunities.SequenceEqual(expected));

        Assert.All(results, Assert.True);
    }
}
