using System.Text;
using Reporting.Text.Bidi;
using Reporting.Text.Shaping;
using Xunit.Abstractions;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// The real flow of the text layer, end to end but without any layout or drawing:
///   logical text -> BidiResolver.Resolve -> GetVisualRuns(line) -> shape EACH run on its own.
/// </summary>
public sealed class BidiShapingIntegrationTests(ITestOutputHelper output) : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private List<ShapedRun> ShapeLine(string text, ParagraphDirection direction)
    {
        var bidi = BidiResolver.Resolve(text, direction);
        return [.. bidi.GetVisualRuns(0, text.Length).Select(run => _shaper.Shape(ShapingRequest.ForRun(text, run, Amiri, fontSize: 12)))];
    }

    [Fact]
    public void Mixed_invoice_line_is_shaped_run_by_run_in_page_order()
    {
        var text = MixedInvoiceLine;
        var runs = ShapeLine(text, ParagraphDirection.RightToLeft);
        output.WriteLine(Describe(runs));

        // Runs are in VISUAL page order, left to right: "Total ...", the Arabic phrase, "Invoice ..." rightmost.
        Assert.Equal([(44, 18), (22, 22), (0, 22)], runs.Select(r => (r.Start, r.Length)));
        Assert.Equal("Total 1,250.75 JOD", text.Substring(runs[0].Start, runs[0].Length));
        Assert.Equal("Invoice INV-2026-00125", text.Substring(runs[2].Start, runs[2].Length));

        // Source ranges still point into the untouched logical string.
        Assert.All(runs, r => Assert.Same(text, r.Text));
        Assert.Equal(text.Length, runs.Sum(r => r.Length));

        // Each run has ITS direction and ITS script - the paragraph was not shaped as one thing.
        Assert.Equal([RunDirection.LeftToRight, RunDirection.RightToLeft, RunDirection.LeftToRight], runs.Select(r => r.Direction));
        Assert.Equal(["Latn", "Arab", "Latn"], runs.Select(r => r.Script));

        // The Latin identifier is not reversed: clusters ascend, and the glyphs are those of "I", "n", "v", ... in order.
        var invoice = runs[2];
        Assert.Equal(Enumerable.Range(0, 22), Clusters(invoice));
        Assert.Equal(GlyphIds(_shaper.Shape(Ltr(LatinInvoice))), GlyphIds(invoice));

        // The Arabic run is shaped right-to-left: visual order = descending clusters, and its letters are joined.
        var arabic = runs[1];
        Assert.Equal(Enumerable.Range(22, 22).Reverse(), Clusters(arabic));
        var muhammadAlone = GlyphIds(_shaper.Shape(Rtl(Muhammad)));
        var muhammadInLine = arabic.Glyphs.ToArray().Where(g => g.Cluster is >= 37 and < 41).Select(g => g.GlyphId);
        Assert.Equal(muhammadAlone, muhammadInLine);

        // Every glyph's cluster refers back to a logical position inside its own run.
        Assert.All(runs, r => Assert.All(r.Glyphs.ToArray(), g => Assert.InRange(g.Cluster, r.Start, r.End - 1)));

        // The line can be measured: it is the sum of the runs, in points.
        var width = runs.Sum(r => r.AdvanceWidth);
        Assert.InRange(width, 250, 350);
        Assert.Equal(306.72, width, precision: 2); // = 408.96pt at 16pt in the TXT-1 spike, scaled to 12pt
    }

    [Fact]
    public void Arabic_label_followed_by_a_latin_invoice_number()
    {
        var text = InvoiceNumberLine; // Arabic + ": " = [0, 14), "INV-2026-00125" = [14, 28)
        var runs = ShapeLine(text, ParagraphDirection.RightToLeft);

        // On the page the number is LEFT of the Arabic label, and it reads left to right.
        Assert.Equal([(14, 14), (0, 14)], runs.Select(r => (r.Start, r.Length)));
        Assert.Equal("INV-2026-00125", text.Substring(14, 14));

        Assert.Equal(RunDirection.LeftToRight, runs[0].Direction);
        Assert.Equal(Enumerable.Range(14, 14), Clusters(runs[0]));
        Assert.Equal(GlyphIds(_shaper.Shape(Ltr("INV-2026-00125"))), GlyphIds(runs[0]));

        Assert.Equal(RunDirection.RightToLeft, runs[1].Direction);
        Assert.Equal(Enumerable.Range(0, 14).Reverse(), Clusters(runs[1]));
    }

    [Fact]
    public void Shaping_a_whole_mixed_paragraph_as_one_run_is_a_caller_error()
    {
        // The mistake this architecture exists to prevent, demonstrated once so that nobody "simplifies" towards it.
        // Treating the whole line as ONE right-to-left run makes HarfBuzz lay out EVERYTHING right to left: the
        // LTR segments (the identifier, the amount) are emitted in the wrong visual order. HarfBuzz is doing what
        // it was told; resolving directions was the caller's job.
        var text = MixedInvoiceLine;
        var wrong = _shaper.Shape(Request(text, RunDirection.RightToLeft, "Arab"));

        var identifier = wrong.Glyphs.ToArray().Where(g => g.Cluster is >= 8 and < 22).Select(g => g.Cluster).ToArray(); // "INV-2026-00125"
        Assert.Equal(identifier.OrderByDescending(c => c), identifier); // drawn last-character-first: "52100-6202-VNI"

        var right = ShapeLine(text, ParagraphDirection.RightToLeft)[2];
        var identifierRight = right.Glyphs.ToArray().Where(g => g.Cluster is >= 8 and < 22).Select(g => g.Cluster).ToArray();
        Assert.Equal(identifierRight.Order(), identifierRight);         // through BiDi runs: in reading order
    }

    [Fact]
    public void A_bidi_run_is_not_necessarily_a_shaping_run()
    {
        // A BidiRun is a DIRECTION boundary only. It says nothing about script or font: this one mixes Arabic letters
        // with spaces and hyphens (script "Common"), which happens to be fine for one shaping run, but a run that
        // mixed two scripts, or needed a fallback font for some characters, would have to be split further before
        // shaping. That is itemisation - not built yet. Until then the shaper reports the script it used, so the
        // "one BidiRun = one shaping run" shortcut taken by this test is at least visible.
        var runs = ShapeLine(MixedInvoiceLine, ParagraphDirection.RightToLeft);

        Assert.Equal("Arab", runs[1].Script);
        Assert.Contains(' ', MixedInvoiceLine.Substring(runs[1].Start, runs[1].Length));
    }

    private static string Describe(IEnumerable<ShapedRun> runs)
    {
        var sb = new StringBuilder();
        var x = 0.0;
        foreach (var run in runs)
        {
            sb.AppendLine($"x={x,7:F2}pt  text[{run.Start}..{run.End})  {run.Direction,-11}  script {run.Script}  glyphs {run.GlyphCount,2}  width {run.AdvanceWidth,7:F2}pt  clusters {run.Glyphs[0].Cluster}..{run.Glyphs[^1].Cluster}");
            x += run.AdvanceWidth;
        }

        sb.Append($"line width {x:F2}pt");
        return sb.ToString();
    }
}
