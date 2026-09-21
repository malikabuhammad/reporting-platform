using System.Runtime.InteropServices;
using System.Text;
using HarfBuzzSharp;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using Reporting.Text.Tests.Support;
using Xunit.Abstractions;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// Itemisation meets the real shaper and a real font. The production itemiser shapes nothing; these tests take
/// what it produces and hand it to TXT-2 exactly as it is - <c>item.ToShapingRequest(size)</c>, nothing else -
/// to prove that the two stages fit together and that the itemiser's decisions are the right ones for HarfBuzz.
/// </summary>
public sealed class ItemizationShapingTests(ITestOutputHelper output) : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private List<(ShapingItem Item, ShapedRun Shaped)> Flow(string text, ParagraphDirection direction, string? language, params FontFace[] fonts)
    {
        var bidi = BidiResolver.Resolve(text, direction);
        var itemizer = new TextItemizer(text, new ItemizationContext(fonts, language));
        return
        [
            .. bidi.GetVisualRuns(0, text.Length)
                .SelectMany(run => itemizer.Itemize(run))
                .Select(item => (item, _shaper.Shape(item.ToShapingRequest(12)))),
        ];
    }

    // ------------------------------------------------------------------ coverage: our cmap reader vs HarfBuzz

    [Fact]
    public void Font_coverage_agrees_with_harfbuzz_for_every_code_point_of_the_real_font()
    {
        // The itemiser decides "font X can draw character Y" from its own reading of the font's character map.
        // The shaper decides it from HarfBuzz's. If they ever disagreed, itemisation would pick a font that then
        // produces glyph 0 (or skip one that would have worked). So: all 1,114,112 code points, the real font.
        var bytes = Amiri.Data.ToArray();
        var memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            using var blob = new Blob(memory, bytes.Length, MemoryMode.ReadOnly);
            using var face = new Face(blob, 0);
            using var font = new Font(face);
            font.SetFunctionsOpenType();

            var disagreements = new List<string>();
            var covered = 0;
            for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
            {
                var harfBuzz = font.TryGetNominalGlyph(codePoint, out var glyph) && glyph != 0;
                var ours = Amiri.Supports(codePoint);
                if (ours) covered++;
                if (ours != harfBuzz && disagreements.Count < 10) disagreements.Add($"U+{codePoint:X4}: ours {ours}, HarfBuzz {harfBuzz}");
            }

            output.WriteLine($"Amiri covers {covered} code points; 0 disagreements with HarfBuzz over the whole code space.");
            Assert.Empty(disagreements);
            Assert.InRange(covered, 1_000, 10_000);
            Assert.True(Amiri.Supports(0x1EE00) && Amiri.Supports(0x0627) && Amiri.Supports('A') && !Amiri.Supports(0x1F600));
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    // ------------------------------------------------------------------ items shape as they are

    [Fact]
    public void Every_item_of_the_mixed_invoice_line_shapes_without_any_adaptation()
    {
        var flow = Flow(MixedInvoiceLine, ParagraphDirection.RightToLeft, "ar", Amiri);
        output.WriteLine(Describe(flow));

        Assert.Equal([(44, 18, "Latn"), (22, 22, "Arab"), (0, 22, "Latn")], flow.Select(f => (f.Item.Start, f.Item.Length, f.Item.Script)));

        foreach (var (item, shaped) in flow)
        {
            // What the itemiser decided is exactly what the shaper used - nothing was inferred, nothing overridden.
            Assert.Equal(item.Script, shaped.Script);
            Assert.Equal(item.Language, shaped.Language);
            Assert.Equal(item.Direction, shaped.Direction);
            Assert.Same(item.Font, shaped.Font);
            Assert.Equal((item.Start, item.Length), (shaped.Start, shaped.Length));
            Assert.Same(MixedInvoiceLine, shaped.Text);

            Assert.DoesNotContain(shaped.Glyphs.ToArray(), g => g.GlyphId == 0);                       // the chosen font really had every character
            Assert.All(shaped.Glyphs.ToArray(), g => Assert.InRange(g.Cluster, item.Start, item.End - 1)); // absolute UTF-16 clusters survive
        }

        // Same glyphs as TXT-2's own integration test got by letting HarfBuzz infer the script: the explicit script
        // from pinned Unicode data and HarfBuzz's inference agree here - but now nothing depends on the inference.
        Assert.Equal(306.72, flow.Sum(f => f.Shaped.AdvanceWidth), precision: 2);
    }

    [Fact]
    public void A_number_after_arabic_is_shaped_as_arabic_script_left_to_right()
    {
        // "al-ameel: Ahmad - raqm 125": BiDi isolates the digits in an LTR run; itemisation gives them the ARABIC
        // script of the text they follow. Shaped left to right, in reading order, with the Arabic font's digit forms.
        var text = AlAmeel + ": " + Ahmad + " - " + Raqm + " 125";
        var flow = Flow(text, ParagraphDirection.RightToLeft, "ar", Amiri);

        var (item, shaped) = flow[0];
        Assert.Equal((19, 3, "Arab", RunDirection.LeftToRight), (item.Start, item.Length, item.Script, item.Direction));
        Assert.Equal([19, 20, 21], Clusters(shaped));
        Assert.Equal(2, flow.Count);
    }

    [Fact]
    public void Arabic_marks_shape_with_their_bases_and_keep_their_positioning()
    {
        var text = "ABC " + MuhammadWithMarks + " XYZ";
        var (item, shaped) = Flow(text, ParagraphDirection.LeftToRight, "ar", Amiri).Single(f => f.Item.Script == "Arab");

        Assert.Equal((4, 8), (item.Start, item.Length)); // base letters and marks: one item
        var marks = shaped.Glyphs.ToArray().Where(g => g.AdvanceX == 0).ToArray();
        Assert.Equal(4, marks.Length);
        Assert.All(marks, m => Assert.True(m.OffsetX != 0 || m.OffsetY != 0, "a mark lost its GPOS positioning"));
        Assert.Equal([11, 8, 8, 8, 6, 6, 4, 4], Clusters(shaped));
    }

    // ------------------------------------------------------------------ fallback, with fonts HarfBuzz actually loads

    [Fact]
    public void Fallback_items_shape_in_their_own_fonts_and_nothing_becomes_glyph_zero()
    {
        var latinOnly = SyntheticFont.Create(SyntheticFont.CmapFormat.Format4, 201, (0x20, 0x7E));
        var text = "Total " + Muhammad + " 125";

        // Primary: a Latin-only font. Fallback: Amiri. The Arabic word must go to Amiri; the Latin stays.
        var flow = Flow(text, ParagraphDirection.LeftToRight, null, latinOnly, Amiri);
        output.WriteLine(Describe(flow));

        // Visual order: "Total " | "125" | Arabic word + space. The number follows Arabic, so BiDi makes it a run of
        // its own (left to right) and itemisation gives it the Arabic script AND keeps it in the Arabic font.
        Assert.Equal([(0, 6, "Latn"), (11, 3, "Arab"), (6, 5, "Arab")], flow.Select(f => (f.Item.Start, f.Item.Length, f.Item.Script)));
        Assert.Same(latinOnly, flow[0].Item.Font);
        Assert.Same(Amiri, flow[1].Item.Font);
        Assert.Same(Amiri, flow[2].Item.Font);
        Assert.All(flow, f => Assert.DoesNotContain(f.Shaped.Glyphs.ToArray(), g => g.GlyphId == 0));

        // Without the fallback the same word is tofu - which is precisely what itemisation exists to prevent.
        var without = Flow(text, ParagraphDirection.LeftToRight, null, latinOnly);
        Assert.Contains(without.SelectMany(f => f.Shaped.Glyphs.ToArray()), g => g.GlyphId == 0);
    }

    [Fact]
    public void A_supplementary_character_that_needs_a_fallback_font_keeps_its_utf16_range_through_shaping()
    {
        var latinOnly = SyntheticFont.Create(SyntheticFont.CmapFormat.Format4, 202, (0x20, 0x7E));
        var text = "ab" + ArabicMathAlef + "cd"; // a0 b1 pair(2,3) c4 d5 - the pair exists in Amiri only

        var flow = Flow(text, ParagraphDirection.LeftToRight, null, latinOnly, Amiri);

        var (item, shaped) = flow.Single(f => ReferenceEquals(f.Item.Font, Amiri));
        Assert.Equal((2, 2), (item.Start, item.Length));
        Assert.Equal([2], Clusters(shaped));
        Assert.NotEqual(0, shaped.Glyphs[0].GlyphId);
        Assert.Equal(text.Length, flow.Sum(f => f.Item.Length));
    }

    [Fact]
    public void An_explicit_language_reaches_the_shaper_through_the_item()
    {
        var persianDigits = U(0x6F4, 0x6F5, 0x6F6, 0x6F7);

        var urdu = GlyphIds(Flow(persianDigits, ParagraphDirection.RightToLeft, "ur", Amiri).Single().Shaped);
        var undetermined = GlyphIds(Flow(persianDigits, ParagraphDirection.RightToLeft, null, Amiri).Single().Shaped);

        Assert.NotEqual(undetermined, urdu); // Urdu digit forms: the language travelled context -> item -> request -> HarfBuzz
    }

    private static string Describe(IEnumerable<(ShapingItem Item, ShapedRun Shaped)> flow)
    {
        var sb = new StringBuilder();
        foreach (var (item, shaped) in flow)
        {
            sb.AppendLine($"item text[{item.Start}..{item.End})  {item.Direction,-11}  script {item.Script}  lang {item.Language}  font {item.Font.Id[..14]}...  ->  {shaped.GlyphCount,2} glyphs, {shaped.AdvanceWidth,7:F2}pt, glyph 0: {shaped.Glyphs.ToArray().Count(g => g.GlyphId == 0)}");
        }

        return sb.ToString().TrimEnd();
    }
}
