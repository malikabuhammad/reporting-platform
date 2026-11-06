using System.Text;
using Reporting.Engine;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.HarfBuzz;
using UglyToad.PdfPig;
using Xunit.Abstractions;
using static Reporting.Export.Pdf.Tests.Support.PdfTestSupport;

namespace Reporting.Export.Pdf.Tests;

/// <summary>
/// PDF-1 end to end: the shipped sample, samples/hello-report.json, through the serializer, the engine, the real shaper
/// and the exporter - the path CLI-1 will wire. The sample asks for "Noto Naskh Arabic" bold; the host maps that name to
/// the pinned Amiri font (the engine's font set is the host's decision, ADR-016).
/// </summary>
public class HelloReportPdfTests(ITestOutputHelper output)
{
    private const string Expected = "Hello, World! مرحبا بالعالم";

    [Fact]
    public void The_shipped_sample_becomes_a_one_page_a4_pdf_with_the_font_embedded_and_every_character_recoverable()
    {
        var (document, pdf) = RenderSample();

        Assert.Equal(1, PdfiumPageCount(pdf));
        using var read = PdfDocument.Open(pdf);
        var page = read.GetPage(1);
        Assert.Equal((595.0, 842.0), (page.Width, page.Height)); // A4, rounded to whole points by Skia (ADR-017)
        Assert.Equal(1, Encoding.Latin1.GetString(pdf).Split("/FontFile2").Length - 1);
        Assert.All(page.Letters, l => Assert.EndsWith("Amiri-Regular", l.FontName, StringComparison.Ordinal));

        Assert.Equal(Multiset(Expected), Multiset(PdfiumText(pdf)));
        Assert.Equal(Multiset(Expected), Multiset(PdfPigText(pdf)));
        Assert.Contains("مرحبا", PdfiumText(pdf), StringComparison.Ordinal); // a pure-Arabic word extracts as a word
        // The line is mixed (an RTL paragraph with a Latin run): its ORDER is the reader's business (ADR-010 finding 7) -
        // PDFium returns "World, Hello !..." for it. Every character is there (above).

        // The colour of the sample's style, #1F2937.
        var (r, g, b) = page.Letters[0].Color.ToRGBValues();
        Assert.Equal((0x1F / 255.0, 0x29 / 255.0, 0x37 / 255.0), (Math.Round(r, 2), Math.Round(g, 2), Math.Round(b, 2)), new RoundedTuple());

        Assert.Single(document.FontResources);
    }

    /// <summary>PDF-1: "the output size with one embedded font is measured and recorded" (ADR-017). Measured, not asserted.</summary>
    [Fact]
    public void The_output_size_is_measured()
    {
        var (_, pdf) = RenderSample();

        output.WriteLine($"hello-report.pdf: {pdf.Length} bytes ({pdf.Length / 1024.0:F1} KiB); Amiri-Regular.ttf: {AmiriBytes.Value.Length} bytes");
        Assert.True(pdf.Length > 0);
    }

    private static (RenderedDocument Document, byte[] Pdf) RenderSample()
    {
        var report = ReportSerializer.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "hello-report.json")));
        using var shaper = new HarfBuzzTextShaper();
        var document = ReportEngine.Render(report, new ReportRenderContext(shaper, [new FontMapping("Noto Naskh Arabic", true, false, [Amiri.Value])]));
        return (document, PdfExporter.Export(document, AmiriFiles, new PdfExportOptions { Title = report.Name }));
    }

    private sealed class RoundedTuple : IEqualityComparer<(double, double, double)>
    {
        public bool Equals((double, double, double) x, (double, double, double) y) =>
            Math.Abs(x.Item1 - y.Item1) < 0.01 && Math.Abs(x.Item2 - y.Item2) < 0.01 && Math.Abs(x.Item3 - y.Item3) < 0.01;

        public int GetHashCode((double, double, double) obj) => 0;
    }
}
