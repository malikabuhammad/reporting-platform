using Reporting.Rendering;
using Reporting.Schema;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Operations.MarkedContent;
using static Reporting.Export.Pdf.Tests.Support.PdfTestSupport;

namespace Reporting.Export.Pdf.Tests;

/// <summary>
/// The text layer (PDF-1 acceptance, as established by TXT-1 / ADR-010), and what PDF-1 found beyond TXT-1 (ADR-017 §5):
///
///   - every source character is recovered by PDFium, including contextual forms, ligatures and marks: they have no
///     Unicode value of their own, so this holds only because each run carries its text and cluster map;
///   - PdfPig recovers every character EXCEPT the base letters of clusters with marks (harakat): Skia maps those
///     clusters with /ActualText, which PdfPig does not read. The exporter does supply the text - a test proves the
///     ActualText is there - so this is a reader limitation, like ADR-010 finding 7;
///   - pure-Latin lines extract exactly; pure-Arabic lines extract exactly in PDFium for the lines below, but PDFium's
///     line/word grouping is a heuristic that can split or reorder even a pure-Arabic line (an example is pinned
///     below; xpdf extracts the same PDF exactly). Exact order is therefore only asserted where PDFium is stable;
///   - mixed-direction lines are NOT required to extract in logical order.
/// </summary>
public class PdfTextLayerTests
{
    /// <summary>"bismi-llahi" with its vowel marks: base letters with combining marks in one cluster.</summary>
    private static readonly string WithMarks = U(0x628, 0x650, 0x633, 0x652, 0x645, 0x650) + " " + U(0x627, 0x644, 0x644, 0x651, 0x670, 0x647, 0x650);

    /// <summary>"as-salamu alaykum": lam + alef is one ligature glyph standing for two characters.</summary>
    private static readonly string WithLamAlef = U(0x627, 0x644, 0x633, 0x644, 0x627, 0x645) + " " + U(0x639, 0x644, 0x64A, 0x643, 0x645);

    [Fact]
    public void A_pure_latin_line_extracts_exactly_in_both_readers()
    {
        const string text = "Invoice INV-2026-00125, Total 1,250.75 JOD";
        var pdf = ToPdf(RenderLine(text));

        Assert.Equal(text, PdfiumText(pdf).Trim());
        Assert.Equal(Compact(text), Compact(PdfPigText(pdf)));
    }

    [Theory]
    [MemberData(nameof(PureArabicLines))]
    public void A_pure_arabic_line_extracts_exactly_in_pdfium(string text)
    {
        var pdf = ToPdf(RenderLine(text, TextDirection.Rtl));

        Assert.Equal(text, PdfiumText(pdf).Trim());
    }

    public static TheoryData<string> PureArabicLines() => new()
    {
        ArabicHello,
        Muhammad,
        Muhammad + " " + ArabicHello,
        WithLamAlef,
        ArabicHello + " " + ArabicHello,
    };

    /// <summary>
    /// A PINNED READER LIMITATION, not a requirement: PDFium splits this one pure-Arabic line into two and emits the
    /// last word first ("محمد⏎مرحبا بالعالم"), while xpdf extracts the same file exactly. The content stream has the
    /// same shape as for "محمد مرحبا بالعالم", which PDFium gets right. Every character is still recovered.
    /// </summary>
    [Fact]
    public void Pdfium_groups_some_pure_arabic_lines_by_its_own_heuristic_but_recovers_every_character()
    {
        var text = ArabicHello + " " + Muhammad;
        var pdfium = PdfiumText(ToPdf(RenderLine(text, TextDirection.Rtl)));

        Assert.Equal(Multiset(text), Multiset(pdfium));
        Assert.Equal(Muhammad + "\r\n" + ArabicHello, pdfium.Trim()); // pinned so a Docnet/PDFium upgrade that changes it is noticed
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public void Every_source_character_is_recovered_by_pdfium(string text, TextDirection direction)
    {
        var pdf = ToPdf(RenderLine(text, direction));

        Assert.Equal(Multiset(text), Multiset(PdfiumText(pdf)));
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public void Every_source_character_outside_mark_clusters_is_recovered_by_pdfpig(string text, TextDirection direction)
    {
        if (text == WithMarks) return; // see the class comment and the next test

        var pdf = ToPdf(RenderLine(text, direction));

        Assert.Equal(Multiset(text), Multiset(PdfPigText(pdf)));
    }

    public static TheoryData<string, TextDirection> Lines() => new()
    {
        { Muhammad, TextDirection.Rtl },                                                         // four contextual forms
        { WithLamAlef, TextDirection.Rtl },                                                      // a ligature: one glyph, two characters
        { WithMarks, TextDirection.Rtl },                                                        // combining marks
        { "Invoice INV-2026-00125 - " + Muhammad + " - Total 1,250.75 JOD", TextDirection.Ltr }, // mixed, LTR paragraph
        { Muhammad + " INV-2026-00125 " + ArabicHello + " 1,250.75", TextDirection.Rtl },        // mixed, RTL paragraph
    };

    [Fact]
    public void Clusters_with_marks_are_mapped_with_actual_text_which_pdfium_reads_and_pdfpig_does_not()
    {
        var pdf = ToPdf(RenderLine(WithMarks, TextDirection.Rtl));

        using var read = PdfDocument.Open(pdf);
        Assert.NotEmpty(read.GetPage(1).Operations.OfType<BeginMarkedContentWithProperties>()); // /Span << /ActualText ... >> BDC
        Assert.Equal(Multiset(WithMarks), Multiset(PdfiumText(pdf)));
        Assert.Contains('\0', PdfPigText(pdf)); // the base letters PdfPig cannot map - the documented limitation
    }

    [Fact]
    public void A_mixed_direction_line_is_recovered_completely_but_its_order_is_the_readers_business()
    {
        var text = "Total 1,250.75 " + Muhammad;

        var pdfium = PdfiumText(ToPdf(RenderLine(text)));

        Assert.Equal(Multiset(text), Multiset(pdfium)); // order: ADR-010 finding 7 - PDFium is free to reorder
    }

    /// <summary>
    /// Skia's clusters are UTF-8 BYTE offsets into the run's text; the model's are UTF-16 indices. 1-, 2- and 4-byte
    /// characters (Latin, Arabic, a supplementary character) and an unpaired surrogate (written as U+FFFD, 3 bytes).
    /// </summary>
    [Theory]
    [InlineData("ab", new[] { 0, 1, 2 })]
    [InlineData("aمb", new[] { 0, 1, 3, 4 })]
    [InlineData("a\U0001D400b", new[] { 0, 1, 5, 5, 6 })]
    public void Clusters_become_utf8_byte_offsets_of_the_runs_text(string text, int[] expected)
    {
        var offsets = PdfExporter.Utf8Offsets(text);

        Assert.Equal(expected, offsets);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(text), offsets[^1]);
    }

    [Fact]
    public void An_unpaired_surrogate_counts_as_the_three_bytes_of_its_replacement_character()
    {
        var text = new string([(char)0xD800, 'x']); // built in code: attribute metadata cannot hold a lone surrogate

        Assert.Equal([0, 3, 4], PdfExporter.Utf8Offsets(text));
        Assert.Equal(4, System.Text.Encoding.UTF8.GetByteCount(text));
    }

    [Fact]
    public void Text_on_every_page_of_a_paginated_component_is_recovered_on_that_page()
    {
        var paragraph = string.Join(" ", Enumerable.Repeat(ArabicHello, 40));
        var document = Render(Report(Page(100, 60, TextBox(paragraph, 10, 10, 80, 40, TextDirection.Rtl))));
        Assert.True(document.Pages.Length >= 2, "the component must paginate");

        var pdf = ToPdf(document);

        using var read = PdfDocument.Open(pdf);
        Assert.Equal(document.Pages.Length, read.NumberOfPages);
        for (var p = 0; p < document.Pages.Length; p++)
        {
            var expected = string.Concat(document.Pages[p].Commands.OfType<DrawGlyphRun>().Select(r => r.GetSourceString()));
            Assert.Equal(Multiset(expected), Multiset(PdfiumText(pdf, p)));
        }
    }

    [Fact]
    public void A_wrapped_pure_arabic_paragraph_is_recovered_completely()
    {
        var paragraph = string.Join(" ", Enumerable.Repeat(ArabicHello + " " + Muhammad + " " + WithLamAlef, 4));
        var document = Render(Report(Page(210, 297, TextBox(paragraph, 20, 20, 60, 120, TextDirection.Rtl))));
        Assert.True(document.Pages[0].Commands.OfType<DrawGlyphRun>().Select(r => r.OriginY).Distinct().Count() >= 3, "the paragraph must wrap");

        var pdf = ToPdf(document);

        Assert.Equal(Multiset(paragraph), Multiset(PdfiumText(pdf)));
        Assert.Equal(Multiset(paragraph), Multiset(PdfPigText(pdf)));
    }
}
