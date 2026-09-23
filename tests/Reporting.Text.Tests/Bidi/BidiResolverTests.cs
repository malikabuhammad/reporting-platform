using Reporting.Text.Bidi;

namespace Reporting.Text.Tests.Bidi;

/// <summary>
/// Readable regression tests. Correctness of the algorithm as a whole is established by
/// <see cref="UnicodeConformanceTests"/>; these tests document the behaviour the reporting engine relies on
/// and cover what the Unicode files leave out on purpose (rule P1, line ranges, UTF-16 positions).
///
/// SOURCE SAFETY: this file contains no invisible characters and no right-to-left literals in code.
/// Every directional control and every Arabic word is a named constant built from numeric code points by
/// <see cref="U"/>, with the real text in a comment next to it. (The one exception is the literal taken from
/// the ticket, which is only ever compared with its numeric twin.) Levels are shown as one digit per UTF-16
/// position.
/// </summary>
public class BidiResolverTests
{
    /// <summary>Text from code points. Keeps the source free of invisible and display-reordered characters.</summary>
    private static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    // ---- explicit directional formatting characters
    private static readonly string LRE = U(0x202A); // LEFT-TO-RIGHT EMBEDDING
    private static readonly string RLE = U(0x202B); // RIGHT-TO-LEFT EMBEDDING
    private static readonly string PDF = U(0x202C); // POP DIRECTIONAL FORMATTING
    private static readonly string LRO = U(0x202D); // LEFT-TO-RIGHT OVERRIDE
    private static readonly string RLO = U(0x202E); // RIGHT-TO-LEFT OVERRIDE
    private static readonly string LRI = U(0x2066); // LEFT-TO-RIGHT ISOLATE
    private static readonly string RLI = U(0x2067); // RIGHT-TO-LEFT ISOLATE
    private static readonly string FSI = U(0x2068); // FIRST STRONG ISOLATE
    private static readonly string PDI = U(0x2069); // POP DIRECTIONAL ISOLATE
    private static readonly string ParagraphSeparator = U(0x2029);

    // ---- Arabic words (all letters are Bidi_Class AL)
    private static readonly string Marhaba = U(0x0645, 0x0631, 0x062D, 0x0628, 0x0627);         // 5 letters: "marhaba" (hello)
    private static readonly string Alam = U(0x0639, 0x0627, 0x0644, 0x0645);                    // 4 letters: "aalam" (world)
    private static readonly string AlAmeel = U(0x0627, 0x0644, 0x0639, 0x0645, 0x064A, 0x0644); // 6 letters: "al-ameel" (the customer)
    private static readonly string Ahmad = U(0x0623, 0x062D, 0x0645, 0x062F);                   // 4 letters: "Ahmad"
    private static readonly string Muhammad = U(0x0645, 0x062D, 0x0645, 0x062F);                // 4 letters: "Muhammad"
    private static readonly string AlSir = U(0x0627, 0x0644, 0x0633, 0x0639, 0x0631);           // 5 letters: "as-sir" (the price)
    private static readonly string Dinar = U(0x062F, 0x064A, 0x0646, 0x0627, 0x0631);           // 5 letters: "dinar"
    private static readonly string Ba = U(0x0628);                                              // ARABIC LETTER BEH
    private static readonly string Jeem = U(0x062C);                                            // ARABIC LETTER JEEM
    private static readonly string ArabicIndic150 = U(0x0661, 0x0665, 0x0660);                  // ARABIC-INDIC DIGITS 1 5 0 (Bidi_Class AN)

    // ---- supplementary-plane characters (two UTF-16 code units each)
    private static readonly string PhoenicianAlf = U(0x10900); // PHOENICIAN LETTER ALF, Bidi_Class R
    private static readonly string PhoenicianBet = U(0x10901); // PHOENICIAN LETTER BET, Bidi_Class R
    private static readonly string MathBoldA = U(0x1D400);     // MATHEMATICAL BOLD CAPITAL A, Bidi_Class L
    private static readonly string GrinningFace = U(0x1F600);  // GRINNING FACE, Bidi_Class ON

    private static readonly string Invoice = "Invoice INV-2026-00125 - " + AlAmeel + " " + Ahmad + " " + Muhammad + " - Total 1,250.75 JOD";

    private const ParagraphDirection Ltr = ParagraphDirection.LeftToRight;
    private const ParagraphDirection Rtl = ParagraphDirection.RightToLeft;
    private const ParagraphDirection Auto = ParagraphDirection.Auto;

    /// <summary>Final levels of the text treated as one line, one digit per UTF-16 position.</summary>
    private static string Levels(string text, ParagraphDirection direction)
    {
        var result = BidiResolver.Resolve(text, direction);
        var levels = new byte[text.Length];
        result.GetLineLevels(0, text.Length, levels);
        return string.Concat(levels.Select(l => l.ToString()));
    }

    /// <summary>The runs of a line in visual order (left to right), each written as "start-end:level".</summary>
    private static string VisualRuns(BidiResult result, int start, int length) =>
        string.Join(" ", result.GetVisualRuns(start, length).Select(r => $"{r.Start}-{r.End}:{r.Level}"));

    private static string VisualRuns(string text, ParagraphDirection direction) =>
        VisualRuns(BidiResolver.Resolve(text, direction), 0, text.Length);

    // ------------------------------------------------------------------ 1. pure English

    [Fact]
    public void Pure_english_is_one_left_to_right_run()
    {
        const string text = "Hello, world!";

        Assert.Equal("0000000000000", Levels(text, Ltr));
        Assert.Equal("0000000000000", Levels(text, Auto));
        Assert.Equal("0-13:0", VisualRuns(text, Ltr));
    }

    [Fact]
    public void English_in_a_right_to_left_paragraph_keeps_its_order_but_the_final_punctuation_moves()
    {
        // The classic: the "!" is neutral between L and the R of the paragraph, so it follows the paragraph
        // (level 1) and is displayed at the LEFT of "Hello, world".
        const string text = "Hello, world!";

        Assert.Equal("2222222222221", Levels(text, Rtl));
        Assert.Equal("12-13:1 0-12:2", VisualRuns(text, Rtl));
    }

    // ------------------------------------------------------------------ 2. pure Arabic

    [Fact]
    public void Pure_arabic_is_one_right_to_left_run_whatever_the_paragraph_direction()
    {
        var text = Marhaba + " " + Alam; // 5 + 1 + 4

        Assert.Equal("1111111111", Levels(text, Rtl));
        Assert.Equal("1111111111", Levels(text, Ltr));
        Assert.Equal("0-10:1", VisualRuns(text, Rtl));
        Assert.Equal(1, BidiResolver.Resolve(text, Auto).Paragraphs[0].Level);
    }

    // ------------------------------------------------------------------ 3. Arabic + English

    [Fact]
    public void Arabic_followed_by_english()
    {
        var text = Marhaba + " World"; // Arabic 0-5, space 5, "World" 6-11

        // RTL paragraph: the space joins the paragraph direction; "World" is an LTR island displayed on the left.
        Assert.Equal("11111122222", Levels(text, Rtl));
        Assert.Equal("6-11:2 0-6:1", VisualRuns(text, Rtl));

        // LTR paragraph: the Arabic word is an RTL island; order on the page follows logical order.
        Assert.Equal("11111000000", Levels(text, Ltr));
        Assert.Equal("0-5:1 5-11:0", VisualRuns(text, Ltr));
    }

    // ------------------------------------------------------------------ 4. the invoice line

    [Fact]
    public void The_invoice_constant_is_the_text_from_the_ticket()
    {
        Assert.Equal("Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD", Invoice);
        Assert.Equal(62, Invoice.Length);
    }

    [Fact]
    public void Invoice_line_in_a_right_to_left_paragraph()
    {
        // 0-22  "Invoice INV-2026-00125"   level 2: hyphens and digits stay with the Latin text (W4, W7)
        // 22-44 " - <arabic> - "           level 1
        // 44-62 "Total 1,250.75 JOD"       level 2: the amount stays in one piece, in reading order
        Assert.Equal(new string('2', 22) + new string('1', 22) + new string('2', 18), Levels(Invoice, Rtl));

        // On the page, left to right: Total..., the Arabic phrase, Invoice... (the first logical run is rightmost).
        Assert.Equal("44-62:2 22-44:1 0-22:2", VisualRuns(Invoice, Rtl));
    }

    [Fact]
    public void Invoice_line_in_a_left_to_right_paragraph()
    {
        // Only the Arabic phrase (25-41) is right-to-left; the separators belong to the paragraph.
        Assert.Equal(new string('0', 25) + new string('1', 16) + new string('0', 21), Levels(Invoice, Ltr));
        Assert.Equal("0-25:0 25-41:1 41-62:0", VisualRuns(Invoice, Ltr));
        Assert.Equal(0, BidiResolver.Resolve(Invoice, Auto).Paragraphs[0].Level); // first strong character is "I"
    }

    // ------------------------------------------------------------------ 5. Arabic + European digits

    [Fact]
    public void European_digits_inside_arabic_form_a_left_to_right_number()
    {
        var text = AlSir + " 150 " + Dinar; // 0-5 word, 5 space, 6-9 digits, 9 space, 10-15 word

        Assert.Equal("111111222111111", Levels(text, Rtl));
        Assert.Equal("9-15:1 6-9:2 0-6:1", VisualRuns(text, Rtl)); // the number sits between the words, digits in reading order
    }

    [Fact]
    public void A_formatted_amount_after_arabic_stays_one_run()
    {
        // The regression behind this test: "1,250.75" must never be split at its separators (seen as "75.250,1"
        // in PDF extraction during the TXT-1 spike). After an Arabic letter EN becomes AN (W2) and the single
        // separators between numbers join them (W4).
        var text = Dinar + ": 1,250.75";

        Assert.Equal("1111111" + "22222222", Levels(text, Rtl));
        Assert.Equal("7-15:2 0-7:1", VisualRuns(text, Rtl));
    }

    // ------------------------------------------------------------------ 6. Arabic + Arabic-Indic digits

    [Fact]
    public void Arabic_indic_digits_are_numbers_too()
    {
        var text = AlSir + " " + ArabicIndic150 + " " + Dinar;

        Assert.Equal("111111222111111", Levels(text, Rtl));
        Assert.Equal("9-15:1 6-9:2 0-6:1", VisualRuns(text, Rtl));

        // In an LTR paragraph a number is raised by two levels (I1), the words by one.
        Assert.Equal("111111222111111", Levels(text, Ltr));
    }

    // ------------------------------------------------------------------ 7. punctuation between runs

    [Fact]
    public void Punctuation_between_opposite_directions_follows_the_paragraph()
    {
        var text = "abc, " + Marhaba + "!"; // "abc" 0-3, ", " 3-5, Arabic 5-10, "!" 10

        Assert.Equal("00000111110", Levels(text, Ltr));
        Assert.Equal("22211111111", Levels(text, Rtl));
    }

    [Fact]
    public void Punctuation_between_same_direction_takes_that_direction()
    {
        var text = Marhaba + ", " + Alam; // neutrals between two Arabic words, in an LTR paragraph

        Assert.Equal("11111111111", Levels(text, Ltr));
    }

    // ------------------------------------------------------------------ 8. nested embeddings

    [Fact]
    public void Nested_embeddings_raise_and_restore_levels()
    {
        //          a    RLE   beh  LRE   b    PDF   jeem  PDF   c
        var text = "a" + RLE + Ba + LRE + "b" + PDF + Jeem + PDF + "c";

        // Controls are "removed" by rule X9: they keep a position and carry the level of the character before them.
        Assert.Equal("001122110", Levels(text, Ltr));

        var result = BidiResolver.Resolve(text, Ltr);
        Assert.True(result.IsRemovedByX9(1));
        Assert.False(result.IsRemovedByX9(2));
    }

    [Fact]
    public void Overrides_force_a_direction()
    {
        // (The controls carry the level of the character before them; a control at the END of the line is reset
        // to the paragraph level by L1, like trailing whitespace.)
        Assert.Equal("00110", Levels("a" + RLO + "bc" + PDF, Ltr));          // Latin letters forced right-to-left
        Assert.Equal("11221", Levels(Ba + LRO + Jeem + Jeem + PDF, Rtl));    // Arabic letters forced left-to-right
    }

    [Fact]
    public void More_embeddings_than_max_depth_do_not_overflow()
    {
        var text = string.Concat(Enumerable.Repeat(RLE, 200)) + "a" + string.Concat(Enumerable.Repeat(PDF, 200)) + "b";

        var result = BidiResolver.Resolve(text, Ltr);

        Assert.Equal(126, result.Levels[200]); // deepest valid RTL embedding is 125; the L inside it is raised to 126 (I2)
        Assert.Equal(0, result.Levels[^1]);    // and everything unwinds again
    }

    // ------------------------------------------------------------------ 9. isolates

    [Fact]
    public void An_isolate_is_a_neutral_island_for_its_surroundings()
    {
        //         beh  LRI    a    PDI   jeem
        var text = Ba + LRI + "a" + PDI + Jeem;

        Assert.Equal("11211", Levels(text, Rtl)); // LRI..PDI act as one neutral between two R
    }

    [Fact]
    public void First_strong_isolate_takes_its_direction_from_its_content()
    {
        Assert.Equal("0001000", Levels("a " + FSI + Ba + PDI + " b", Ltr));            // content is Arabic -> behaves like RLI
        Assert.Equal("1112111", Levels(Ba + " " + FSI + "a" + PDI + " " + Jeem, Rtl)); // content is Latin -> behaves like LRI
    }

    [Fact]
    public void A_number_inside_a_right_to_left_isolate_resolves_against_the_isolate_not_the_outside()
    {
        //          a  sp   RLI   beh  sp 1   PDI
        var text = "a " + RLI + Ba + " 1" + PDI;

        // Inside the isolate the digit follows an Arabic letter -> AN -> level 2 inside level 1.
        Assert.Equal("0001120", Levels(text, Ltr));
    }

    [Fact]
    public void Unmatched_isolate_controls_are_harmless()
    {
        Assert.Equal("000", Levels("a" + PDI + "b", Ltr)); // PDI without an initiator does nothing
        Assert.Equal("002", Levels("a" + RLI + "b", Ltr)); // an unclosed isolate runs to the end of the paragraph
    }

    [Fact]
    public void Auto_direction_ignores_the_content_of_isolates()
    {
        // P2: the Arabic letter inside the isolate does not count; the first strong character outside is "a".
        Assert.Equal(0, BidiResolver.Resolve(RLI + Ba + PDI + " a", Auto).Paragraphs[0].Level);
        Assert.Equal(1, BidiResolver.Resolve(LRI + "a" + PDI + " " + Ba, Auto).Paragraphs[0].Level);
    }

    // ------------------------------------------------------------------ 10. paired brackets

    [Fact]
    public void A_bracket_pair_is_resolved_as_a_unit()
    {
        //         beh sp ( jeem ) sp a        in a LEFT-TO-RIGHT paragraph
        var text = Ba + " (" + Jeem + ") a";

        // Without rule N0 the ")" would sit between R and L and fall to the paragraph (level 0), splitting the
        // pair: "(" right-to-left, ")" left-to-right. N0 keeps both brackets with the Arabic they enclose.
        Assert.Equal("1111100", Levels(text, Ltr));
    }

    [Fact]
    public void Brackets_around_latin_in_an_arabic_sentence_face_the_sentence()
    {
        var text = Marhaba + " (abc) " + Alam; // 0-5, sp, "(" 6, abc 7-10, ")" 10, sp, 12-16

        Assert.Equal("1111111222111111", Levels(text, Rtl));
    }

    [Fact]
    public void Canonically_equivalent_angle_brackets_pair_up()
    {
        var open = U(0x2329);  // LEFT-POINTING ANGLE BRACKET
        var close = U(0x3009); // RIGHT ANGLE BRACKET: canonically equivalent to U+232A, the declared partner of U+2329

        Assert.Equal("1111100", Levels(Ba + " " + open + Jeem + close + " a", Ltr));
    }

    // ------------------------------------------------------------------ 11, 12. empty and whitespace-only

    [Fact]
    public void Empty_text_is_one_empty_paragraph()
    {
        foreach (var (direction, level) in new[] { (Ltr, 0), (Auto, 0), (Rtl, 1) })
        {
            var result = BidiResolver.Resolve("", direction);

            Assert.Equal(new BidiParagraph(0, 0, (byte)level), Assert.Single(result.Paragraphs));
            Assert.True(result.Levels.IsEmpty);
            Assert.Empty(result.GetVisualRuns(0, 0));
        }
    }

    [Fact]
    public void Whitespace_only_text_takes_the_paragraph_level()
    {
        Assert.Equal("000", Levels("   ", Ltr));
        Assert.Equal("000", Levels("   ", Auto)); // P3: no strong character -> left-to-right
        Assert.Equal("111", Levels("   ", Rtl));
        Assert.Equal("0-3:1", VisualRuns("   ", Rtl));
    }

    // ------------------------------------------------------------------ 13. supplementary planes

    [Fact]
    public void Supplementary_characters_are_single_characters_with_one_level_for_both_code_units()
    {
        var text = "a" + PhoenicianAlf + PhoenicianBet + "b"; // UTF-16: a(0) alf(1,2) bet(3,4) b(5)

        Assert.Equal(6, text.Length);
        Assert.Equal("011110", Levels(text, Ltr));
        Assert.Equal("0-1:0 1-5:1 5-6:0", VisualRuns(text, Ltr)); // runs never split a surrogate pair
    }

    [Fact]
    public void Supplementary_characters_take_part_in_every_rule()
    {
        Assert.Equal(1, BidiResolver.Resolve(PhoenicianAlf + " a", Auto).Paragraphs[0].Level); // P2 sees a supplementary R
        Assert.Equal(0, BidiResolver.Resolve(MathBoldA + " " + Ba, Auto).Paragraphs[0].Level); // ... and a supplementary L
        Assert.Equal("1" + "11" + "1", Levels(Ba + GrinningFace + Jeem, Ltr));                 // neutral emoji between two R
        Assert.Equal("2" + "11" + "1", Levels("a" + GrinningFace + Jeem, Rtl));
    }

    [Fact]
    public void Lone_surrogates_do_not_break_anything()
    {
        var text = "a" + (char)0xD800 + "b" + (char)0xDC00; // an unpaired high and an unpaired low surrogate

        Assert.Equal("0000", Levels(text, Ltr));
        Assert.Equal("2222", Levels(text, Rtl));
    }

    // ------------------------------------------------------------------ 14. several directional runs

    [Fact]
    public void Several_runs_are_ordered_visually_without_touching_their_text()
    {
        var text = "abc " + Marhaba + " def " + Alam + " 123";
        // logical: "abc " 0-4 | Arabic 4-9 | " def " 9-14 | Arabic+space 14-19 | "123" 19-22 (AN after Arabic, level 2)

        var result = BidiResolver.Resolve(text, Ltr);

        Assert.Equal("0-4:0 4-9:1 9-14:0 19-22:2 14-19:1", VisualRuns(result, 0, text.Length));
        Assert.Same(text, result.Text); // logical text is never modified

        // Every position belongs to exactly one run.
        var covered = result.GetVisualRuns(0, text.Length).SelectMany(r => Enumerable.Range(r.Start, r.Length)).Order();
        Assert.Equal(Enumerable.Range(0, text.Length), covered);
    }

    [Fact]
    public void The_same_text_in_a_right_to_left_paragraph_reverses_the_run_order()
    {
        var text = "abc " + Marhaba + " def";

        Assert.Equal("10-13:2 3-10:1 0-3:2", VisualRuns(text, Rtl));
    }

    // ------------------------------------------------------------------ P1: paragraphs (not covered by the Unicode files)

    [Fact]
    public void Each_paragraph_is_resolved_on_its_own()
    {
        var text = "abc\n" + Marhaba + "\n" + "def"; // 0-4, 4-10, 10-13

        var result = BidiResolver.Resolve(text, Auto);

        Assert.Equal(
            [new BidiParagraph(0, 4, 0) { SeparatorLength = 1 }, new BidiParagraph(4, 6, 1) { SeparatorLength = 1 }, new BidiParagraph(10, 3, 0)],
            result.Paragraphs);
        Assert.Equal("0000" + "111111" + "000", string.Concat(result.Levels.ToArray()));
        Assert.Equal(1, result.GetParagraphAt(4).Level);
        Assert.Equal(0, result.GetParagraphAt(3).Level);
        Assert.Equal(0, result.GetParagraphAt(text.Length).Level);
    }

    [Fact]
    public void Embeddings_and_isolates_end_with_their_paragraph()
    {
        // X8: nothing leaks into the next paragraph.
        Assert.Equal(0, BidiResolver.Resolve(RLE + "a" + ParagraphSeparator + "b", Ltr).Levels[3]);
        Assert.Equal(0, BidiResolver.Resolve(RLI + "a" + ParagraphSeparator + "b", Ltr).Levels[3]);
    }

    [Fact]
    public void Cr_lf_is_one_separator_and_belongs_to_the_paragraph_it_ends()
    {
        var result = BidiResolver.Resolve("ab\r\ncd", Ltr);

        Assert.Equal([new BidiParagraph(0, 4, 0) { SeparatorLength = 2 }, new BidiParagraph(4, 2, 0)], result.Paragraphs);
    }

    [Fact]
    public void A_trailing_separator_does_not_create_an_empty_paragraph()
    {
        var paragraph = Assert.Single(BidiResolver.Resolve("abc\n", Ltr).Paragraphs);

        Assert.Equal(1, paragraph.SeparatorLength);
    }

    [Fact]
    public void Every_paragraph_separator_is_reported_with_its_utf16_length()
    {
        // Every character of Bidi_Class B in the pinned data - not a hand-made list - ends a paragraph, and the paragraph
        // says how long its separator is, so that layout can draw the content without the separator (a font has no glyph
        // for most of them). The pair before the separator shifts UTF-16 indices by one extra unit.
        var separators = Enumerable.Range(0, 0x110000).Where(cp => UnicodeBidiData.GetBidiClass(cp) == BidiClass.B).ToList();
        Assert.Equal([0x0A, 0x0D, 0x1C, 0x1D, 0x1E, 0x85, 0x2029], separators);

        foreach (var separator in separators)
        {
            var text = "a" + MathBoldA + U(separator) + "b"; // a 0, pair 1-2, separator 3, b 4

            var result = BidiResolver.Resolve(text, Rtl);

            Assert.Equal([new BidiParagraph(0, 4, 1) { SeparatorLength = 1 }, new BidiParagraph(4, 1, 1)], result.Paragraphs);
        }

        Assert.Equal(2, BidiResolver.Resolve("a\r\n", Ltr).Paragraphs[0].SeparatorLength);   // CR LF: one separator of two units
        Assert.Equal(0, BidiResolver.Resolve("abc", Ltr).Paragraphs[0].SeparatorLength);     // no separator at the end
        Assert.Equal(0, BidiResolver.Resolve("", Ltr).Paragraphs[0].SeparatorLength);        // the empty text is one empty paragraph

        // U+2028 LINE SEPARATOR is whitespace to BiDi, not a paragraph separator: breaking a line there is not BiDi's job.
        var withLineSeparator = Assert.Single(BidiResolver.Resolve("a" + U(0x2028) + "b", Ltr).Paragraphs);
        Assert.Equal(0, withLineSeparator.SeparatorLength);
    }

    // ------------------------------------------------------------------ lines (L1, L2 are per line)

    [Fact]
    public void Whitespace_at_the_end_of_a_LINE_returns_to_the_paragraph_level()
    {
        var text = Marhaba + " " + Alam + " abc"; // LTR paragraph; the first space (5) is between two Arabic words
        var result = BidiResolver.Resolve(text, Ltr);

        Assert.Equal(1, result.Levels[5]); // as part of the paragraph the space is right-to-left ...

        var line = new byte[6];
        result.GetLineLevels(0, 6, line);  // ... but if the line is broken after it, it must not be drawn left of the word
        Assert.Equal("111110", string.Concat(line));
        Assert.Equal("0-5:1 5-6:0", VisualRuns(result, 0, 6));

        Assert.Equal("6-10:1 10-14:0", VisualRuns(result, 6, 8)); // second line: positions stay absolute
    }

    [Fact]
    public void Level_runs_are_maximal_same_level_ranges_of_a_paragraph()
    {
        // RTL paragraph: beh, RLE, beh, PDF, " abc". The RLE raises the second beh to level 3; X9-removed controls carry
        // the level of the character before them. Levels: 1 1 3 3 | 1 | 2 2 2.
        var text = U(0x628, 0x202B, 0x628, 0x202C) + " abc";
        var result = BidiResolver.Resolve(text, Rtl);

        Assert.Equal("11331222", string.Concat(result.Levels.ToArray()));
        Assert.Equal(new BidiRun(0, 2, 1), result.GetLevelRun(0));
        Assert.Equal(new BidiRun(0, 2, 1), result.GetLevelRun(1));
        Assert.Equal(new BidiRun(2, 2, 3), result.GetLevelRun(2));
        Assert.Equal(new BidiRun(4, 1, 1), result.GetLevelRun(4));
        Assert.Equal(new BidiRun(5, 3, 2), result.GetLevelRun(7));

        // Never across a paragraph separator, even at equal levels; never inside a surrogate pair.
        var twoParagraphs = BidiResolver.Resolve("ab\ncd", Ltr);
        Assert.Equal(new BidiRun(0, 3, 0), twoParagraphs.GetLevelRun(1));
        Assert.Equal(new BidiRun(3, 2, 0), twoParagraphs.GetLevelRun(3));
        var pair = BidiResolver.Resolve("ab" + U(0x1EE00) + "cd", Rtl); // an RTL supplementary letter at [2, 4), levels 2 2 1 1 2 2
        Assert.Equal(pair.GetLevelRun(2), pair.GetLevelRun(3));                                // both halves: the same run
        Assert.Equal(new BidiRun(2, 2, 1), pair.GetLevelRun(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetLevelRun(text.Length));
    }

    [Fact]
    public void The_trailing_whitespace_of_a_line_is_exactly_what_L1_resets()
    {
        // [0,10): a b SPACE IDEOGRAPHIC-SPACE(WS) ZERO-WIDTH-SPACE(BN) SPACE c d SPACE SPACE
        var text = "ab " + U(0x3000) + U(0x200B) + " cd  ";
        var result = BidiResolver.Resolve(text, Ltr);

        Assert.Equal(2, result.GetTrailingWhitespaceStart(0, 6));            // "ab" + four trailing whitespace characters
        Assert.Equal(7, result.GetTrailingWhitespaceStart(0, 7));            // a line ending in "c" has none: its end
        Assert.Equal(8, result.GetTrailingWhitespaceStart(6, 4));            // absolute indices, range not at 0: "cd" then two spaces
        Assert.Equal(2, result.GetTrailingWhitespaceStart(2, 4));            // a line of whitespace only: all of it trails
        Assert.Equal(4, result.GetTrailingWhitespaceStart(4, 0));            // an empty line: its start

        // Leading whitespace is never trailing: it precedes the content.
        Assert.Equal(4, BidiResolver.Resolve("  ab  ", Ltr).GetTrailingWhitespaceStart(0, 6));

        // The same rule that GetLineLevels applies: every trailing position gets the paragraph level, none before it.
        var rtl = BidiResolver.Resolve("abc   ", Rtl);
        var levels = new byte[6];
        rtl.GetLineLevels(0, 6, levels);
        Assert.Equal(3, rtl.GetTrailingWhitespaceStart(0, 6));
        Assert.Equal("222111", string.Concat(levels));
    }

    [Fact]
    public void Visual_order_is_computed_per_line_not_per_paragraph()
    {
        var result = BidiResolver.Resolve(Invoice, Rtl);

        // Whole paragraph on one line: the first logical run ends up rightmost.
        Assert.Equal("44-62:2 22-44:1 0-22:2", VisualRuns(result, 0, 62));

        // Broken after "Invoice INV-2026-00125 - " + first Arabic word + space (0-32): each line is ordered on its own.
        Assert.Equal("22-32:1 0-22:2", VisualRuns(result, 0, 32));
        Assert.Equal("44-62:2 32-44:1", VisualRuns(result, 32, 30));
    }

    [Fact]
    public void Tabs_reset_to_the_paragraph_level_with_the_whitespace_before_them()
    {
        var text = Ba + " \t" + Jeem; // L1: segment separator and preceding whitespace, in an LTR paragraph

        Assert.Equal("1001", Levels(text, Ltr));
    }

    [Fact]
    public void Line_ranges_are_validated()
    {
        var result = BidiResolver.Resolve("ab\ncd", Ltr);

        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetVisualRuns(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetVisualRuns(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetVisualRuns(4, 5));
        Assert.Throws<ArgumentException>(() => result.GetVisualRuns(1, 3)); // crosses from paragraph 1 into paragraph 2
        Assert.Throws<ArgumentException>(() => result.GetLineLevels(0, 2, new byte[1]));
        Assert.Equal("0-3:0", VisualRuns(result, 0, 3)); // a line may include its paragraph separator
    }

    [Fact]
    public void Arguments_are_validated()
    {
        Assert.Throws<ArgumentNullException>(() => BidiResolver.Resolve(null!, Ltr));
        Assert.Throws<ArgumentOutOfRangeException>(() => BidiResolver.Resolve("a", (ParagraphDirection)42));
    }

    [Fact]
    public void Long_lines_use_the_pooled_buffer_path()
    {
        var text = string.Concat(Enumerable.Repeat("abc " + Marhaba + " ", 200)); // 2,000 positions > the 512 stack limit

        var runs = BidiResolver.Resolve(text, Ltr).GetVisualRuns(0, text.Length);

        // Per repetition: one level-0 run (the space before it merges into "abc ") and one Arabic run,
        // plus one final level-0 run for the very last space: 200 * 2 + 1.
        Assert.Equal(401, runs.Count);
        Assert.Equal(text.Length, runs.Sum(r => r.Length));
        Assert.Equal(200, runs.Count(r => r.IsRightToLeft));
        Assert.All(runs.Where(r => r.IsRightToLeft), r => Assert.Equal(5, r.Length)); // exactly the Arabic words
    }
}
