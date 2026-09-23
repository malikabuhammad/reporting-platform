using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using static Reporting.Text.Tests.Support.SyntheticFont;

namespace Reporting.Text.Tests.Itemization;

/// <summary>
/// Itemisation: BidiRun -> shaping items. No shaping happens here and no real font is needed: the fonts are
/// synthetic, so each test states exactly which characters its fonts cover.
///
/// SOURCE SAFETY: right-to-left, combining and supplementary characters are built from numeric code points; the
/// literals quoted from the ticket appear once, compared with their numeric twins. Items are written
/// "start-end:Script:font", in logical order.
/// </summary>
public class TextItemizerTests
{
    private static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    // ---- fonts: what each one covers is the whole point
    private static readonly FontFace Everything = Create(CmapFormat.Format12, 100, (0x20, 0x7E), (0x300, 0x36F), (0x400, 0x4FF), (0x600, 0x6FF));
    private static readonly FontFace LatinOnly = Create(CmapFormat.Format4, 101, (0x20, 0x7E));
    private static readonly FontFace ArabicWithSpace = Create(CmapFormat.Format4, 102, (0x20, 0x20), (0x600, 0x6FF));
    private static readonly FontFace ArabicLettersOnly = Create(CmapFormat.Format4, 103, (0x621, 0x64A));   // no space, no marks, no digits
    private static readonly FontFace ArabicNoMarks = Create(CmapFormat.Format4, 104, (0x20, 0x20), (0x621, 0x64A));
    private static readonly FontFace Emoji = Create(CmapFormat.Format12, 105, (0x1F600, 0x1F64F));
    private static readonly FontFace ArabicWithPunctuation = Create(CmapFormat.Format4, 106, (0x20, 0x40), (0x600, 0x6FF)); // like a real Arabic font: space, punctuation, digits

    private static readonly Dictionary<FontFace, string> FontNames = new()
    {
        [Everything] = "all", [LatinOnly] = "latin", [ArabicWithSpace] = "arabic", [ArabicLettersOnly] = "letters",
        [ArabicNoMarks] = "nomarks", [Emoji] = "emoji", [ArabicWithPunctuation] = "arabic+punct",
    };

    // ---- text
    private static readonly string AlAmeel = U(0x627, 0x644, 0x639, 0x645, 0x64A, 0x644);
    private static readonly string Ahmad = U(0x623, 0x62D, 0x645, 0x62F);
    private static readonly string Muhammad = U(0x645, 0x62D, 0x645, 0x62F);
    private static readonly string MuhammadWithMarks = U(0x645, 0x64F, 0x62D, 0x64E, 0x645, 0x651, 0x64E, 0x62F);
    private static readonly string Raqm = U(0x631, 0x642, 0x645);
    private static readonly string ArabicSentence =
        U(0x645, 0x631, 0x62D, 0x628, 0x627) + " " + U(0x628, 0x643, 0x645) + " " + U(0x641, 0x64A) + " " + U(0x645, 0x646, 0x635, 0x629) + " " + U(0x627, 0x644, 0x62A, 0x642, 0x627, 0x631, 0x64A, 0x631);
    private static readonly string MixedInvoiceLine = "Invoice INV-2026-00125 - " + AlAmeel + " " + Ahmad + " " + Muhammad + " - Total 1,250.75 JOD";
    private static readonly string CustomerLine = AlAmeel + ": " + Ahmad + " - " + Raqm + " 125";
    private static readonly string Cyrillic = U(0x430, 0x431, 0x432);
    private const string LatinInvoice = "Invoice INV-2026-00125";

    private static string Describe(IEnumerable<ShapingItem> items) =>
        string.Join(" ", items.Select(i => $"{i.Start}-{i.End}:{i.Script}:{FontNames[i.Font]}"));

    /// <summary>The real flow: resolve BiDi, take the visual runs of the (single) line, itemise each run.</summary>
    private static List<(BidiRun Run, IReadOnlyList<ShapingItem> Items)> Flow(string text, ParagraphDirection direction, params FontFace[] fonts)
    {
        var bidi = BidiResolver.Resolve(text, direction);
        var itemizer = new TextItemizer(text, new ItemizationContext(fonts, "ar"));
        return [.. bidi.GetVisualRuns(0, text.Length).Select(run => (run, itemizer.Itemize(run)))];
    }

    private static string DescribeFlow(string text, ParagraphDirection direction, params FontFace[] fonts) =>
        string.Join(" | ", Flow(text, direction, fonts).Select(f => Describe(f.Items)));

    [Fact]
    public void Numeric_test_strings_are_the_texts_from_the_ticket()
    {
        Assert.Equal("مرحبا بكم في منصة التقارير", ArabicSentence);
        Assert.Equal("Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD", MixedInvoiceLine);
        Assert.Equal("العميل: أحمد - رقم 125", CustomerLine);
    }

    // ------------------------------------------------------------------ the required scenarios

    [Fact]
    public void Arabic_only_is_one_item_when_one_font_covers_it()
    {
        Assert.Equal("0-26:Arab:all", DescribeFlow(ArabicSentence, ParagraphDirection.RightToLeft, Everything));
    }

    [Fact]
    public void Latin_only_is_one_item_not_fragmented_by_hyphens_digits_or_spaces()
    {
        Assert.Equal("0-22:Latn:all", DescribeFlow(LatinInvoice, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Mixed_bidi_line_bidi_makes_the_runs_and_itemisation_works_inside_them()
    {
        // Visual order of the three BidiRuns; each happens to be homogeneous, so each becomes exactly one item.
        // The " - " at the start of the Arabic run follows LATIN text, but inside a run leading neutrals attach forward.
        Assert.Equal(
            "44-62:Latn:all | 22-44:Arab:all | 0-22:Latn:all",
            DescribeFlow(MixedInvoiceLine, ParagraphDirection.RightToLeft, Everything));

        Assert.Equal(
            "0-25:Latn:all | 25-41:Arab:all | 41-62:Latn:all",
            DescribeFlow(MixedInvoiceLine, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Arabic_with_colon_hyphen_spaces_and_digits_has_no_one_character_items()
    {
        // "al-ameel: Ahmad - raqm 125" - BiDi puts the number into a left-to-right run of its own; everything else is
        // one Arabic item. The number's SCRIPT is Arabic (it follows Arabic text), which is what lets an Arabic font
        // apply its own digit forms.
        var flow = Flow(CustomerLine, ParagraphDirection.RightToLeft, Everything);

        Assert.Equal("19-22:Arab:all | 0-19:Arab:all", string.Join(" | ", flow.Select(f => Describe(f.Items))));
        Assert.Equal(RunDirection.LeftToRight, flow[0].Items[0].Direction);  // the digits
        Assert.Equal(RunDirection.RightToLeft, flow[1].Items[0].Direction);
        Assert.All(flow.SelectMany(f => f.Items), item => Assert.True(item.Length > 1));
    }

    [Fact]
    public void Arabic_marks_stay_in_the_item_of_their_base()
    {
        Assert.Equal("0-8:Arab:all", DescribeFlow(MuhammadWithMarks, ParagraphDirection.RightToLeft, Everything));

        // A Latin base with a combining accent, then Arabic with marks: marks never start an item.
        var text = "e" + U(0x301) + " " + MuhammadWithMarks;
        var items = Flow(text, ParagraphDirection.LeftToRight, Everything).SelectMany(f => f.Items).ToList();
        Assert.All(items, item => Assert.NotEqual(ItemizationClass.Mark, UnicodeScriptData.GetClass(text[item.Start])));
    }

    [Fact]
    public void A_mark_the_primary_font_lacks_moves_its_whole_WORD_to_the_fallback_not_just_itself()
    {
        // The primary has the letters but no marks. Per-character fallback would give: meem+damma -> fallback,
        // and the unmarked dal back to the primary - a font boundary inside the word, which stops Arabic joining.
        // Fonts are chosen per word instead: the first font that covers ALL of the word.
        Assert.Equal("0-8:Arab:all", DescribeFlow(MuhammadWithMarks, ParagraphDirection.RightToLeft, ArabicNoMarks, Everything));

        // The unmarked word is fully covered by the primary and stays there.
        Assert.Equal("0-4:Arab:nomarks", DescribeFlow(Muhammad, ParagraphDirection.RightToLeft, ArabicNoMarks, Everything));
    }

    [Fact]
    public void A_mark_no_font_has_stays_with_its_base_anyway()
    {
        // Nobody covers the marks. The word is not shredded: base and mark stay in one font and one item.
        Assert.Equal("0-8:Arab:nomarks", DescribeFlow(MuhammadWithMarks, ParagraphDirection.RightToLeft, ArabicNoMarks));
    }

    [Fact]
    public void A_script_switch_inside_one_direction_makes_separate_items()
    {
        var text = "abc " + Cyrillic + " def"; // one left-to-right BidiRun, two scripts

        // The space after "abc" stays Latin; the space after the Cyrillic word stays Cyrillic.
        Assert.Equal("0-4:Latn:all 4-8:Cyrl:all 8-11:Latn:all", DescribeFlow(text, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Font_fallback_changes_boundaries_only_around_the_unsupported_range()
    {
        var text = "abc " + AlAmeel + " " + Ahmad + " def"; // Arabic phrase = [4, 15)

        // Primary: Latin only. Fallback: Arabic (with a space).
        //  - the two Arabic words AND the space between them are one item in the fallback font;
        //  - the Latin on both sides stays in the primary font;
        //  - the space before "def" attaches forward (it starts a left-to-right run): no one-character item.
        Assert.Equal(
            "0-4:Latn:latin | 4-15:Arab:arabic | 15-19:Latn:latin",
            DescribeFlow(text, ParagraphDirection.LeftToRight, LatinOnly, ArabicWithSpace));

        // With a single font that has everything, the same boundaries come from BiDi and script alone.
        Assert.Equal("0-4:Latn:all | 4-15:Arab:all | 15-19:Latn:all", DescribeFlow(text, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Fallback_order_is_the_callers_and_the_first_font_that_covers_wins()
    {
        Assert.Equal("0-4:Arab:arabic", DescribeFlow(Muhammad, ParagraphDirection.RightToLeft, LatinOnly, ArabicWithSpace, Everything));
        Assert.Equal("0-4:Arab:all", DescribeFlow(Muhammad, ParagraphDirection.RightToLeft, LatinOnly, Everything, ArabicWithSpace));
    }

    [Fact]
    public void A_fallback_font_without_a_space_costs_an_item_per_space_and_that_is_the_callers_choice()
    {
        // Documenting test. The fallback has Arabic letters but no space, so the space between the two words can
        // only come from the primary font: three items. Nothing is wrong - it is simply what these two fonts allow.
        var text = AlAmeel + " " + Ahmad;

        Assert.Equal("0-6:Arab:letters 6-7:Arab:latin 7-11:Arab:letters", DescribeFlow(text, ParagraphDirection.RightToLeft, LatinOnly, ArabicLettersOnly));
    }

    [Fact]
    public void Punctuation_the_fallback_font_lacks_has_to_come_from_another_font()
    {
        // Observed while writing these tests: a fallback with Arabic letters and a space but NO hyphen. In
        // " - <arabic> - " the hyphens can then only be drawn by the Latin font, which legitimately splits the run.
        // Real Arabic fonts carry basic punctuation; with one that does, the same run is a single item.
        var run = " - " + AlAmeel + " " + Ahmad + " - ";
        var text = "abc" + run + "def";

        var poor = new TextItemizer(text, new ItemizationContext([LatinOnly, ArabicWithSpace])).Itemize(3, run.Length, RunDirection.RightToLeft);
        var realistic = new TextItemizer(text, new ItemizationContext([LatinOnly, ArabicWithPunctuation])).Itemize(3, run.Length, RunDirection.RightToLeft);

        Assert.Equal("3-6:Latn:latin 6-18:Arab:arabic 18-20:Arab:latin", Describe(poor));
        Assert.Equal("3-20:Arab:arabic+punct", Describe(realistic));
    }

    [Fact]
    public void A_character_no_font_covers_stays_with_the_primary_font_and_makes_no_boundary()
    {
        var text = "ab" + U(0x1F600) + "cd";

        Assert.Equal("0-6:Latn:latin", DescribeFlow(text, ParagraphDirection.LeftToRight, LatinOnly));
        Assert.False(LatinOnly.Supports(0x1F600)); // it will shape to glyph 0: visible, deterministic, and no OS font steps in
    }

    // ------------------------------------------------------------------ supplementary planes / UTF-16

    [Fact]
    public void Changing_font_around_an_emoji_gives_boundaries_on_whole_surrogate_pairs()
    {
        var text = "ab" + U(0x1F600) + "cd"; // a0 b1 pair(2,3) c4 d5

        var items = Flow(text, ParagraphDirection.LeftToRight, LatinOnly, Emoji).Single().Items;

        Assert.Equal("0-2:Latn:latin 2-4:Latn:emoji 4-6:Latn:latin", Describe(items));
        Assert.True(char.IsSurrogatePair(text, items[1].Start));
        Assert.Equal(2, items[1].Length);                          // UTF-16 code units, not characters
        Assert.Equal(U(0x1F600), text.Substring(items[1].Start, items[1].Length));
    }

    [Fact]
    public void An_emoji_keeps_its_variation_selector_and_its_joiner_in_the_same_item()
    {
        // grinning face + VARIATION SELECTOR-16, then ZERO WIDTH JOINER + another emoji. The emoji font has neither
        // the selector nor the joiner, yet they must not be torn off into the Latin font.
        var text = "a" + U(0x1F600, 0xFE0F, 0x200D, 0x1F601) + "b";

        Assert.Equal("0-1:Latn:latin 1-7:Latn:emoji 7-8:Latn:latin", DescribeFlow(text, ParagraphDirection.LeftToRight, LatinOnly, Emoji));
    }

    [Fact]
    public void Supplementary_characters_before_the_text_shift_indices_by_two()
    {
        var text = U(0x1F600, 0x1F600) + " " + Muhammad; // pairs (0,1) (2,3), space 4, Arabic [5, 9)

        var items = Flow(text, ParagraphDirection.LeftToRight, Everything, Emoji).SelectMany(f => f.Items).ToList();

        var arabic = items.Single(i => i.Script == "Arab" && i.Direction == RunDirection.RightToLeft);
        Assert.Equal((5, 4), (arabic.Start, arabic.Length)); // UTF-16; in code points it would start at 3
        Assert.Equal(Muhammad, text.Substring(arabic.Start, arabic.Length));
    }

    [Fact]
    public void Runs_that_would_split_a_surrogate_pair_are_refused()
    {
        var itemizer = new TextItemizer("a" + U(0x1F600) + "b", new ItemizationContext([Everything]));

        Assert.Throws<ArgumentException>(() => itemizer.Itemize(0, 2, RunDirection.LeftToRight));
        Assert.Throws<ArgumentException>(() => itemizer.Itemize(2, 2, RunDirection.LeftToRight));
        Assert.Single(itemizer.Itemize(1, 2, RunDirection.LeftToRight));
    }

    // ------------------------------------------------------------------ Common / Inherited resolution

    [Fact]
    public void Common_characters_take_the_script_before_them()
    {
        var text = Cyrillic + " 123 - (456)";

        Assert.Equal("0-15:Cyrl:all", DescribeFlow(text, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Leading_common_characters_look_forward()
    {
        Assert.Equal("0-10:Latn:all", DescribeFlow("(123) abcd", ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Text_without_any_real_script_is_common()
    {
        Assert.Equal("0-9:Zyyy:all", DescribeFlow("123 - 456", ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void A_closing_bracket_takes_the_script_of_its_opening_bracket()
    {
        var text = "abc (" + Cyrillic + ") def";

        // Without pairing, ")" would follow the Cyrillic before it and " def" would start with a Cyrillic ") ".
        Assert.Equal("0-5:Latn:all 5-8:Cyrl:all 8-13:Latn:all", DescribeFlow(text, ParagraphDirection.LeftToRight, Everything));
    }

    [Fact]
    public void Script_context_does_not_cross_a_paragraph_separator()
    {
        var text = Cyrillic + "\n123";
        var itemizer = new TextItemizer(text, new ItemizationContext([Everything]));

        Assert.Equal("0-4:Cyrl:all", Describe(itemizer.Itemize(0, 4, RunDirection.LeftToRight))); // the separator belongs to its paragraph
        Assert.Equal("4-7:Zyyy:all", Describe(itemizer.Itemize(4, 3, RunDirection.LeftToRight))); // NOT Cyrillic
    }

    [Fact]
    public void Cr_lf_stays_with_the_paragraph_it_ends()
    {
        var itemizer = new TextItemizer("abc\r\ndef", new ItemizationContext([Everything]));

        Assert.Equal("0-5:Latn:all", Describe(itemizer.Itemize(0, 5, RunDirection.LeftToRight)));
    }

    [Fact]
    public void Directional_controls_and_joiners_never_cause_a_boundary()
    {
        var text = "ab" + U(0x200F) + "cd" + U(0x200D) + "ef"; // RIGHT-TO-LEFT MARK and ZERO WIDTH JOINER; the font has neither

        Assert.False(LatinOnly.Supports(0x200F));
        Assert.Equal("0-8:Latn:latin", Describe(new TextItemizer(text, new ItemizationContext([LatinOnly, Everything])).Itemize(0, 8, RunDirection.LeftToRight)));
    }

    // ------------------------------------------------------------------ language

    [Fact]
    public void Language_comes_from_the_context_and_nowhere_else()
    {
        var text = "abc " + Muhammad;

        Assert.All(new TextItemizer(text, new ItemizationContext([Everything], "ur")).Itemize(0, text.Length, RunDirection.LeftToRight), i => Assert.Equal("ur", i.Language));
        Assert.All(new TextItemizer(text, new ItemizationContext([Everything])).Itemize(0, text.Length, RunDirection.LeftToRight), i => Assert.Equal("und", i.Language));

        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ar-JO");
            Assert.All(new TextItemizer(text, new ItemizationContext([Everything])).Itemize(0, text.Length, RunDirection.LeftToRight), i => Assert.Equal("und", i.Language));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    // ------------------------------------------------------------------ BiDi integration and invariants

    [Fact]
    public void Every_item_lies_inside_its_bidi_run_inherits_its_direction_and_is_fully_explicit()
    {
        var text = MixedInvoiceLine;

        foreach (var (run, items) in Flow(text, ParagraphDirection.RightToLeft, LatinOnly, ArabicWithSpace, Everything))
        {
            AssertTiles(run.Start, run.Length, items);
            Assert.All(items, item =>
            {
                Assert.Same(text, item.Text);                                            // the original string, untouched
                Assert.Equal(run.IsRightToLeft ? RunDirection.RightToLeft : RunDirection.LeftToRight, item.Direction);
                Assert.Matches("^[A-Z][a-z]{3}$", item.Script);                          // an ISO 15924 code, always
                Assert.Equal("ar", item.Language);
                Assert.StartsWith("sha256:", item.Font.Id);
            });
        }

        Assert.Equal("Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD", text); // nothing touched the source
    }

    [Fact]
    public void An_item_converts_directly_into_the_shaping_request_TXT2_expects()
    {
        var item = Flow(MixedInvoiceLine, ParagraphDirection.RightToLeft, Everything)[1].Items.Single();

        var request = item.ToShapingRequest(fontSize: 12);

        request.Validate();
        Assert.Same(MixedInvoiceLine, request.Text);
        Assert.Equal((22, 22, RunDirection.RightToLeft, "Arab", "ar", 12.0), (request.Start, request.Length, request.Direction, request.Script, request.Language, request.FontSize));
        Assert.Same(Everything, request.Font);
    }

    [Fact]
    public void Items_tile_every_run_exactly_for_random_hostile_text()
    {
        int[] alphabet =
        [
            'a', 'b', ' ', '-', '(', ')', '1', '.', 0x627, 0x628, 0x64B, 0x651, 0x660, 0x431, 0x301, 0x200D, 0x200F, 0xFE0F,
            0x0A, 0x0D, 0x2029, 0x1F600, 0x1EE00, 0xE000, 0xD800, 0xDC00,
        ];
        var random = new Random(20260920);
        FontFace[][] chains = [[Everything], [LatinOnly, ArabicWithSpace, Emoji], [ArabicLettersOnly], [Emoji, LatinOnly]];

        for (var iteration = 0; iteration < 3_000; iteration++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(0, 30)).Select(_ =>
            {
                var cp = alphabet[random.Next(alphabet.Length)];
                return cp is >= 0xD800 and <= 0xDFFF ? ((char)cp).ToString() : char.ConvertFromUtf32(cp);
            }));
            var itemizer = new TextItemizer(text, new ItemizationContext(chains[iteration % chains.Length]));
            var bidi = BidiResolver.Resolve(text, (ParagraphDirection)(iteration % 3));

            foreach (var paragraph in bidi.Paragraphs)
            {
                foreach (var run in bidi.GetVisualRuns(paragraph.Start, paragraph.Length))
                {
                    var items = itemizer.Itemize(run);
                    AssertTiles(run.Start, run.Length, items);
                    Assert.All(items, item => Assert.Equal(run.IsRightToLeft, item.Direction == RunDirection.RightToLeft));

                    // A combining mark never starts an item, unless it starts the run itself (there is no base to keep it with).
                    foreach (var item in items.Skip(1))
                    {
                        var first = char.IsSurrogatePair(text, item.Start) ? char.ConvertToUtf32(text, item.Start) : text[item.Start];
                        Assert.True(
                            UnicodeScriptData.GetClass(first) != ItemizationClass.Mark,
                            $"a mark starts an item at {item.Start} in [{string.Join(' ', text.EnumerateRunes().Select(r => $"{r.Value:X4}"))}] run {run.Start}-{run.End} chain {iteration % chains.Length}: {Describe(items)}");
                    }
                }
            }
        }
    }

    private static void AssertTiles(int start, int length, IReadOnlyList<ShapingItem> items)
    {
        var position = start;
        foreach (var item in items)
        {
            Assert.Equal(position, item.Start);          // no gap, no overlap
            Assert.True(item.Length > 0);
            Assert.False(item.Start > 0 && char.IsLowSurrogate(item.Text[item.Start]) && char.IsHighSurrogate(item.Text[item.Start - 1]), "an item starts inside a surrogate pair");
            position = item.End;
        }

        Assert.Equal(start + length, position);          // exactly the run
    }

    // ------------------------------------------------------------------ construction

    [Fact]
    public void An_empty_run_has_no_items_and_the_empty_text_is_fine()
    {
        Assert.Empty(new TextItemizer("", new ItemizationContext([Everything])).Itemize(0, 0, RunDirection.LeftToRight));
        Assert.Empty(new TextItemizer("abc", new ItemizationContext([Everything])).Itemize(1, 0, RunDirection.LeftToRight));
    }

    [Fact]
    public void Invalid_input_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ItemizationContext([]));                       // no primary font
        Assert.Throws<ArgumentException>(() => new ItemizationContext([Everything, null!]));
        Assert.Throws<ArgumentException>(() => new ItemizationContext([Everything], "not a tag!"));
        Assert.Throws<ArgumentNullException>(() => new ItemizationContext(null!));
        Assert.Throws<ArgumentNullException>(() => new TextItemizer(null!, new ItemizationContext([Everything])));

        var itemizer = new TextItemizer("abc", new ItemizationContext([Everything]));
        Assert.Throws<ArgumentOutOfRangeException>(() => itemizer.Itemize(-1, 1, RunDirection.LeftToRight));
        Assert.Throws<ArgumentOutOfRangeException>(() => itemizer.Itemize(1, 3, RunDirection.LeftToRight));
    }

    [Fact]
    public void A_shaping_item_enforces_its_own_invariants()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShapingItem("abc", 0, 0, RunDirection.LeftToRight, "Latn", "und", Everything)); // empty
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShapingItem("abc", 2, 2, RunDirection.LeftToRight, "Latn", "und", Everything));
        Assert.Throws<ArgumentException>(() => new ShapingItem("abc", 0, 1, RunDirection.LeftToRight, "", "und", Everything));              // script must be explicit
        Assert.Throws<ArgumentException>(() => new ShapingItem("abc", 0, 1, RunDirection.LeftToRight, "Latn", "", Everything));             // language must be explicit
        Assert.Throws<ArgumentNullException>(() => new ShapingItem("abc", 0, 1, RunDirection.LeftToRight, "Latn", "und", null!));           // font must be explicit
        Assert.Throws<ArgumentException>(() => new ShapingItem("a" + U(0x1F600), 0, 2, RunDirection.LeftToRight, "Latn", "und", Everything)); // splits a pair
    }

    [Fact]
    public void A_moderate_mixed_paragraph_itemises_without_excessive_allocation()
    {
        // About 6,000 characters of mixed Arabic / Latin with font fallback.
        var text = string.Concat(Enumerable.Repeat(MixedInvoiceLine + " ", 100));
        var context = new ItemizationContext([LatinOnly, ArabicWithPunctuation]);
        var bidi = BidiResolver.Resolve(text, ParagraphDirection.RightToLeft);
        new TextItemizer(text, context).Itemize(0, 10, RunDirection.LeftToRight); // warm up: parse both character maps

        // The best of three constructions: under the whole solution's parallel test run the runtime occasionally allocates
        // a few KB on this thread while tiered compilation promotes hot methods (see FontCoverageTests for the measurement).
        // A per-character allocation would be in every pass.
        TextItemizer itemizer = null!;
        var analysis = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            itemizer = new TextItemizer(text, context);
            analysis = Math.Min(analysis, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        var runs = bidi.GetVisualRuns(0, text.Length);
        var count = runs.Sum(run => itemizer.Itemize(run).Count);

        // The analysis is three byte arrays (script, font, flags per position) and nothing per character.
        Assert.InRange(analysis, 3 * text.Length, 3 * text.Length + 2_000);
        // Every BidiRun of this text is homogeneous, so itemisation must add NO boundary of its own - despite the
        // font fallback, the hyphens, the digits and the spaces: exactly one item per run.
        Assert.Equal(runs.Count, count);
        Assert.InRange(runs.Count, 150, 250); // two directional runs per repetition of the line
    }
}
