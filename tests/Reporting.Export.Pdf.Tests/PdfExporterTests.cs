using System.Text;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.Tests.Support;
using UglyToad.PdfPig;
using Reporting.Export.Pdf.Tests.Support;
using static Reporting.Export.Pdf.Tests.Support.PdfTestSupport;
using static Reporting.Text.Tests.Support.SyntheticFont.CmapFormat;

namespace Reporting.Export.Pdf.Tests;

/// <summary>
/// The PDF's structure - pages, sizes, fonts, positions, colour, metadata - and the exporter's refusals, checked by
/// reading the PDF back with PdfPig and PDFium. Documents come from the real engine with the real shaper.
/// </summary>
public class PdfExporterTests
{
    private static readonly DateTimeOffset Fixed = new(2026, 11, 6, 10, 30, 0, TimeSpan.Zero);

    // ------------------------------------------------------------------ pages

    [Fact]
    public void Every_rendered_page_becomes_one_pdf_page_in_order_with_its_own_size()
    {
        var document = Render(Report(
            Page(210, 297, TextBox("ONE", 20, 20, 100, 20)),
            Page(210, 148, TextBox("TWO", 20, 20, 100, 20)),
            Page(100.3, 50.1, TextBox("THREE", 5, 5, 80, 20))));

        var pdf = ToPdf(document);

        Assert.Equal(3, PdfiumPageCount(pdf));
        using var read = PdfDocument.Open(pdf);
        Assert.Equal(3, read.NumberOfPages);
        for (var i = 0; i < 3; i++)
        {
            var page = read.GetPage(i + 1);
            Assert.Equal(SkiaPageSize(document.Pages[i].Width), page.Width);
            Assert.Equal(SkiaPageSize(document.Pages[i].Height), page.Height);
        }

        Assert.Equal(["ONE", "TWO", "THREE"], Enumerable.Range(1, 3).Select(p => PdfPigText(pdf, p)));
    }

    /// <summary>
    /// KNOWN LIMITATION (ADR-017): Skia's PDF backend sizes a page in WHOLE points, rounded to nearest. A4 is
    /// 595.2756 x 841.8898 pt and is written as 595 x 842. Content is anchored at the TOP-LEFT corner, so every position
    /// measured from the top-left is exact; only the right and bottom edges move, by at most half a point (0.18 mm).
    /// This test pins the behaviour so a Skia upgrade that changes it is noticed.
    /// </summary>
    [Fact]
    public void Page_sizes_are_rounded_to_whole_points_by_skia_and_content_stays_anchored_top_left()
    {
        var document = Render(Report(Page(210, 297, TextBox("H", 20, 20, 100, 20))));
        var run = Assert.IsType<DrawGlyphRun>(Assert.Single(document.Pages[0].Commands));

        using var read = PdfDocument.Open(ToPdf(document));
        var page = read.GetPage(1);

        Assert.Equal((595.0, 842.0), (page.Width, page.Height));
        Assert.Equal((595.2756, 841.8898), (Math.Round(document.Pages[0].Width, 4), Math.Round(document.Pages[0].Height, 4)));

        var letter = Assert.Single(page.Letters);
        Assert.Equal(run.OriginX + run.Glyphs[0].X, letter.StartBaseLine.X, 3);
        Assert.Equal(run.OriginY + run.Glyphs[0].Y, page.Height - letter.StartBaseLine.Y, 3); // from the top: exact
    }

    // ------------------------------------------------------------------ drawing

    [Fact]
    public void Glyphs_are_painted_exactly_where_layout_put_them()
    {
        var document = RenderLine("HELLO World 123");
        var run = Assert.IsType<DrawGlyphRun>(Assert.Single(document.Pages[0].Commands));

        using var read = PdfDocument.Open(ToPdf(document));
        var page = read.GetPage(1);
        var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
        var glyphs = run.Glyphs.ToArray().Where(g => !char.IsWhiteSpace(run.SourceText[g.Cluster])).ToList();

        Assert.Equal(glyphs.Count, letters.Count);
        for (var i = 0; i < glyphs.Count; i++)
        {
            Assert.Equal(run.SourceText[glyphs[i].Cluster].ToString(), letters[i].Value);
            Assert.Equal(run.OriginX + glyphs[i].X, letters[i].StartBaseLine.X, 3); // float precision in the PDF: 1e-3 pt
            Assert.Equal(run.OriginY + glyphs[i].Y, page.Height - letters[i].StartBaseLine.Y, 3);
            Assert.Equal(run.FontSize, letters[i].PointSize, 3);
        }
    }

    [Fact]
    public void The_run_colour_is_the_fill_colour_of_its_glyphs()
    {
        var document = Render(Report(Page(210, 297,
            TextBox("RED", 20, 20, 100, 20, color: new Color(0xE0, 0x10, 0x20)),
            TextBox("SLATE", 20, 50, 100, 20, color: new Color(0x1F, 0x29, 0x37)))));

        using var read = PdfDocument.Open(ToPdf(document));
        var letters = read.GetPage(1).Letters;

        var lower = letters.Min(l => l.StartBaseLine.Y); // PDF y is up: the lower line is SLATE, the upper one RED

        Assert.Equal(3 + 5, letters.Count);
        Assert.All(letters.Where(l => l.StartBaseLine.Y > lower + 1), l => AssertRgb((0xE0, 0x10, 0x20), l.Color.ToRGBValues()));
        Assert.All(letters.Where(l => l.StartBaseLine.Y < lower + 1), l => AssertRgb((0x1F, 0x29, 0x37), l.Color.ToRGBValues()));
    }

    [Fact]
    public void A_font_used_by_many_runs_and_sizes_is_embedded_once_from_the_supplied_bytes()
    {
        var document = Render(Report(
            Page(210, 297, TextBox("Small", 20, 20, 100, 20, size: 9), TextBox(ArabicHello, 20, 50, 100, 20, TextDirection.Rtl, size: 24)),
            Page(210, 297, TextBox("Again", 20, 20, 100, 20, size: 14))));
        Assert.Single(document.FontResources);

        var pdf = ToPdf(document);
        var raw = Encoding.Latin1.GetString(pdf);

        Assert.Equal(1, Count(raw, "/FontFile2")); // an embedded TrueType program, exactly one
        using var read = PdfDocument.Open(pdf);
        Assert.All(Enumerable.Range(1, 2).SelectMany(p => read.GetPage(p).Letters), l => Assert.EndsWith("Amiri-Regular", l.FontName, StringComparison.Ordinal));
    }

    [Fact]
    public void Font_files_the_document_does_not_use_are_ignored_and_change_nothing()
    {
        var document = RenderLine("Hello");
        var other = SyntheticFont.Build(Format4, 7, (0x20, 0x7E));

        var alone = ToPdf(document);
        var withExtra = PdfExporter.Export(document, [other, AmiriBytes.Value, other]);

        Assert.Equal(alone, withExtra);
    }

    // ------------------------------------------------------------------ determinism and metadata

    [Fact]
    public void The_same_input_gives_byte_identical_output()
    {
        var report = Report(Page(210, 297, TextBox(ArabicHello + " - Invoice 1,250.75", 20, 20, 170, 40, TextDirection.Rtl)));
        var options = new PdfExportOptions { Title = "Invoice", Created = Fixed, Modified = Fixed };

        var first = PdfExporter.Export(Render(report), AmiriFiles, options);
        var second = PdfExporter.Export(Render(report), AmiriFiles, options); // a second render, a second export
        var parallel = Enumerable.Range(0, 8).AsParallel().Select(_ => PdfExporter.Export(Render(report), AmiriFiles, options)).ToList();

        Assert.Equal(first, second);
        Assert.All(parallel, pdf => Assert.Equal(first, pdf));
    }

    [Fact]
    public void Without_options_the_pdf_has_no_title_and_no_dates_so_it_reads_no_clock()
    {
        var document = RenderLine("Hello");

        var pdf = ToPdf(document);
        using var read = PdfDocument.Open(pdf);

        Assert.Null(read.Information.CreationDate);
        Assert.Null(read.Information.ModifiedDate);
        Assert.True(string.IsNullOrEmpty(read.Information.Title));
        Assert.Equal(pdf, PdfExporter.Export(document, AmiriFiles, PdfExportOptions.Default));
    }

    [Fact]
    public void Title_and_dates_come_only_from_the_options()
    {
        var document = RenderLine("Hello");
        var created = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var options = new PdfExportOptions { Title = "فاتورة Invoice", Created = created, Modified = Fixed };

        using var read = PdfDocument.Open(PdfExporter.Export(document, AmiriFiles, options));

        Assert.Equal("فاتورة Invoice", read.Information.Title);
        Assert.Equal(created, read.Information.GetCreatedDateTimeOffset());
        Assert.Equal(Fixed, read.Information.GetModifiedDateTimeOffset());
        Assert.NotEqual(ToPdf(document), PdfExporter.Export(document, AmiriFiles, options));
    }

    /// <summary>
    /// ADR-017 §4: Skia appends the MACHINE's time-zone offset to the digits it is given, so the same options would give
    /// a wrong instant and different bytes in another time zone. The exporter writes UTC: the bytes are the same on
    /// every machine. An instant given in any offset is written as the same UTC instant.
    /// </summary>
    [Fact]
    public void Dates_are_written_in_utc_so_the_bytes_do_not_depend_on_the_machines_time_zone()
    {
        var document = RenderLine("Hello");
        var inAmman = new DateTimeOffset(2026, 1, 2, 6, 4, 5, TimeSpan.FromHours(3));
        var inUtc = inAmman.ToUniversalTime();

        var pdf = PdfExporter.Export(document, AmiriFiles, new PdfExportOptions { Created = inAmman, Modified = inAmman });
        var raw = Encoding.Latin1.GetString(pdf);

        Assert.Contains("/CreationDate (D:20260102030405+00'00')", raw, StringComparison.Ordinal);
        Assert.Contains("/ModDate (D:20260102030405+00'00')", raw, StringComparison.Ordinal);
        Assert.Equal(pdf, PdfExporter.Export(document, AmiriFiles, new PdfExportOptions { Created = inUtc, Modified = inUtc }));
        using var read = PdfDocument.Open(pdf); // the cross-reference table is still valid after the same-length rewrite
        Assert.Equal(inUtc, read.Information.GetCreatedDateTimeOffset());
    }

    [Fact]
    public void The_stream_overload_writes_the_same_bytes_and_leaves_the_stream_open()
    {
        var document = RenderLine("Hello");
        using var stream = new MemoryStream();

        PdfExporter.Export(document, AmiriFiles, stream);

        Assert.True(stream.CanWrite);
        Assert.Equal(ToPdf(document), stream.ToArray());
    }

    // ------------------------------------------------------------------ refusals: never substitute, drop or approximate

    [Fact]
    public void A_missing_font_file_is_an_error_naming_the_font_not_a_fallback()
    {
        var document = RenderLine("Hello");
        var other = SyntheticFont.Build(Format4, 7, (0x20, 0x7E));
        using var output = new MemoryStream();

        var none = Assert.Throws<PdfExportException>(() => PdfExporter.Export(document, [], output));
        var wrong = Assert.Throws<PdfExportException>(() => PdfExporter.Export(document, [other], output));

        Assert.Contains(document.FontResources[0].ToString(), none.Message, StringComparison.Ordinal);
        Assert.Contains(document.FontResources[0].ToString(), wrong.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length); // validated before the first byte
    }

    [Fact]
    public void A_face_index_the_font_file_does_not_have_is_an_error()
    {
        var document = Single(Run(FontResourceId.FromFontData(AmiriBytes.Value, faceIndex: 3), glyphId: 10));

        var error = Assert.Throws<PdfExportException>(() => ToPdf(document));

        Assert.Contains("face 3", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_glyph_id_outside_the_font_is_an_error_because_the_run_was_shaped_with_another_font()
    {
        var document = Single(Run(FontResourceId.FromFontData(AmiriBytes.Value), glyphId: 65000));

        var error = Assert.Throws<PdfExportException>(() => ToPdf(document));

        Assert.Contains("glyph 65000", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_and_rectangles_are_refused_until_an_exporter_ticket_supports_them()
    {
        var line = new RenderedDocument([new RenderedPage(100, 100, [new DrawLine(0, 0, 10, 10, 1, RenderColor.Black)])]);
        var rectangle = new RenderedDocument([new RenderedPage(100, 100, [new DrawRectangle(0, 0, 10, 10, RenderColor.Black)])]);

        Assert.Contains("DrawLine", Assert.Throws<PdfExportException>(() => ToPdf(line)).Message, StringComparison.Ordinal);
        Assert.Contains("DrawRectangle", Assert.Throws<PdfExportException>(() => ToPdf(rectangle)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_without_pages_is_refused_because_a_pdf_needs_one()
    {
        Assert.Throws<PdfExportException>(() => ToPdf(new RenderedDocument([])));
    }

    [Fact]
    public void A_blank_page_is_a_blank_pdf_page()
    {
        var pdf = PdfExporter.Export(new RenderedDocument([new RenderedPage(200, 100, [])]), []);

        using var read = PdfDocument.Open(pdf);
        var page = Assert.Single(read.GetPages());
        Assert.Empty(page.Letters);
        Assert.Equal((200.0, 100.0), (page.Width, page.Height));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var document = RenderLine("Hello");

        Assert.Throws<ArgumentNullException>(() => PdfExporter.Export(null!, AmiriFiles));
        Assert.Throws<ArgumentNullException>(() => PdfExporter.Export(document, null!));
        Assert.Throws<ArgumentNullException>(() => PdfExporter.Export(document, AmiriFiles, (Stream)null!));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>What Skia writes for a page dimension: SkScalarRoundToInt, i.e. floor(x + 0.5).</summary>
    private static double SkiaPageSize(double points) => Math.Floor(points + 0.5);

    private static DrawGlyphRun Run(FontResourceId font, int glyphId) =>
        new(font, 12, 10, 20, RenderColor.Black, GlyphRunDirection.LeftToRight, "A", 0, 1, 6, [new RenderedGlyph(glyphId, 0, 0, 0)]);

    private static RenderedDocument Single(DrawGlyphRun run) => new([new RenderedPage(100, 100, [run])]);

    private static int Count(string text, string token) => text.Split(token).Length - 1;

    private static void AssertRgb((int R, int G, int B) expected, (double R, double G, double B) actual)
    {
        Assert.Equal(expected.R / 255.0, actual.R, 2);
        Assert.Equal(expected.G / 255.0, actual.G, 2);
        Assert.Equal(expected.B / 255.0, actual.B, 2);
    }
}
