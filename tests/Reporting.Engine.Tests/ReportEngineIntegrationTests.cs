using System.Globalization;
using System.Text;
using Reporting.Engine.Tests.Support;
using Reporting.Layout;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using static Reporting.Engine.Tests.Support.EngineTestSupport;

namespace Reporting.Engine.Tests;

/// <summary>
/// Real report definitions with Arabic and mixed-direction text, through the engine, with HarfBuzz and the pinned Amiri.
/// The engine contains no script- or direction-specific code: what these tests establish is that its output is exactly
/// what the text stack below it produces for the same input in points - and that it adds no shaping of its own.
/// </summary>
public sealed class ReportEngineIntegrationTests : IDisposable
{
    private readonly HarfBuzzTextShaper _harfBuzz = new();

    public void Dispose() => _harfBuzz.Dispose();

    private static TextStyle Arabic12 => Style(family: Naskh, size: 12, direction: TextDirection.Rtl);

    /// <summary>The same text laid out directly with LAY-2 at the component's box in points: what the engine must reproduce.</summary>
    private LaidOutTextBlock Direct(string text, TextComponent component, ParagraphDirection direction, LineAlignment alignment) =>
        new TextBoxLayout(_harfBuzz).LayoutTextBox(text, 0, text.Length,
            new LineStyle(new ItemizationContext([Amiri.Value], "und"), component.Style.FontSize, direction, alignment),
            new LineArea(Pt(component.Position.X), Pt(component.Position.Y), Pt(component.Size.Width)));

    /// <summary>A run as comparable values (arrays as strings: tuples compare arrays by reference).</summary>
    private static (int, int, double, double, string, string, string, GlyphRunDirection, FontResourceId) Describe(DrawGlyphRun run) =>
        (run.SourceStart, run.SourceLength, run.OriginX, run.OriginY,
         string.Join(",", run.Glyphs.ToArray().Select(g => g.GlyphId)),
         string.Join(",", run.Glyphs.ToArray().Select(g => g.Cluster)),
         string.Join(",", run.Glyphs.ToArray().Select(g => g.X.ToString("R", CultureInfo.InvariantCulture) + "/" + g.Y.ToString("R", CultureInfo.InvariantCulture))),
         run.Direction, run.Font);

    [Fact]
    public void An_arabic_report_renders_right_to_left_exactly_as_the_text_stack_lays_it_out()
    {
        var component = TextBox(ArabicParagraph, 20, 20, 60, 80, Arabic12);
        var document = ReportEngine.Render(Report(Page(210, 297, component)), Context(_harfBuzz));

        var page = Assert.Single(document.Pages);
        var runs = Runs(page);
        var direct = Direct(ArabicParagraph, component, ParagraphDirection.RightToLeft, LineAlignment.Right); // start = right for RTL
        Assert.True(direct.Lines.Length >= 3);

        Assert.Equal(direct.Lines.SelectMany(l => l.GlyphRuns).Select(Describe), runs.Select(Describe)); // ids, clusters, origins, ranges, fonts
        Assert.All(runs, r => Assert.Equal(GlyphRunDirection.RightToLeft, r.Direction));
        Assert.All(runs, r => Assert.Same(ArabicParagraph, r.SourceText));
        Assert.Equal([FontResourceId.Parse(Amiri.Value.Id)], document.FontResources.ToArray()); // an array: two ImmutableArrays compare by reference
        // Start = right for RTL: every line (one right-to-left run each) ends at the box's right edge. Its hanging space,
        // if any, lies at the run's LEFT end, so the run's right end is the measured content's right end.
        Assert.All(runs, r => Assert.Equal(Pt(20) + Pt(60), r.OriginX + r.AdvanceWidth, 6));
    }

    [Fact]
    public void A_mixed_bidi_invoice_line_renders_both_directions_through_the_engine()
    {
        var component = TextBox(MixedInvoiceLine, 15, 15, 180, 20, Style(family: Naskh, size: 12));
        var document = ReportEngine.Render(Report(Page(210, 297, component)), Context(_harfBuzz));

        var runs = Runs(Assert.Single(document.Pages));
        var direct = Direct(MixedInvoiceLine, component, ParagraphDirection.LeftToRight, LineAlignment.Left);
        Assert.Equal(direct.Lines.SelectMany(l => l.GlyphRuns).Select(Describe), runs.Select(Describe));

        // One line: Latin, the Arabic phrase as one right-to-left run, Latin again - in page order, logical ranges absolute.
        Assert.Equal([GlyphRunDirection.LeftToRight, GlyphRunDirection.RightToLeft, GlyphRunDirection.LeftToRight], runs.Select(r => r.Direction));
        var arabic = runs[1];
        Assert.Equal((25, 41), (arabic.SourceStart, arabic.SourceEnd));
        var glyphs = arabic.Glyphs.ToArray();
        Assert.True(glyphs.Zip(glyphs.Skip(1)).All(p => p.Second.Cluster <= p.First.Cluster)); // not reversed: visual order of a logical range
        Assert.Contains("INV-2026-00125", runs[0].GetSourceString());
        Assert.Contains("1,250.75", runs[2].GetSourceString());
    }

    [Fact]
    public void A_long_arabic_component_paginates_onto_three_or_more_pages_without_any_extra_shaping()
    {
        var text = string.Join(" ", Enumerable.Repeat(ArabicParagraph, 3));
        var component = TextBox(text, 20, 20, 60, 20, Arabic12);                // 20 mm (56.7 pt) box: two Amiri lines (21.1 pt) per page
        var report = Report(Page(148, 210, component));

        var viaEngine = new RecordingShaper(_harfBuzz);
        var document = ReportEngine.Render(report, Context(viaEngine));

        var viaLayout = new RecordingShaper(_harfBuzz);                       // the same text laid out directly, no engine, no pagination
        var block = new TextBoxLayout(viaLayout).LayoutTextBox(text, 0, text.Length,
            new LineStyle(new ItemizationContext([Amiri.Value], "und"), 12, ParagraphDirection.RightToLeft, LineAlignment.Right),
            new LineArea(Pt(20), Pt(20), Pt(60)));

        Assert.Equal(viaLayout.Requests.Length, viaEngine.Requests.Length);   // the engine and pagination shaped nothing more
        Assert.True(document.Pages.Length >= 3, $"{document.Pages.Length} pages");
        Assert.All(document.Pages, p => Assert.Equal((Pt(148), Pt(210)), (p.Width, p.Height)));

        // Every line's runs are the laid-out line's, moved down to its page: same glyphs, clusters, ranges, x, font.
        var laidOut = block.Lines.SelectMany(l => l.GlyphRuns).ToArray();
        var rendered = Runs(document);
        Assert.Equal(laidOut.Length, rendered.Length);
        Assert.Equal(laidOut.Select(r => (r.SourceStart, r.SourceLength, r.OriginX, r.Font)), rendered.Select(r => (r.SourceStart, r.SourceLength, r.OriginX, r.Font)));
        Assert.Equal(laidOut.Select(r => r.Glyphs.ToArray()), rendered.Select(r => r.Glyphs.ToArray()));
        Assert.All(document.Pages, p => Assert.Equal(Pt(20) + 1.124 * 12, Runs(p).Min(r => r.OriginY), 9)); // each page restarts at the box top
    }

    // ------------------------------------------------------------------ goldens

    public static TheoryData<string> Goldens => new(GoldenReports.Keys);

    private static readonly Dictionary<string, Func<ReportDefinition>> GoldenReports = new()
    {
        ["arabic-three-pages"] = () => Report(Page(148, 210, TextBox(string.Join(" ", Enumerable.Repeat(ArabicParagraph, 2)), 20, 20, 60, 20, Arabic12, "Body"))),
        ["invoice-two-components"] = () => Report(Page(210, 297,
            TextBox(MixedInvoiceLine, 15, 15, 180, 20, Style(family: Naskh, size: 12), "Invoice"),
            TextBox(Marhaba, 15, 40, 60, 10, Style(family: "Latin+Naskh", size: 10, direction: TextDirection.Rtl, alignment: HorizontalAlignment.Center), "Greeting"))),
    };

    /// <summary>
    /// End-to-end tripwires (test-only; the RenderedDocument has no wire format): page count and sizes, font resources,
    /// and every command in order with its source range, origin, glyph ids, clusters and positions. Regenerate with
    /// UPDATE_GOLDENS=1 and review the diff when HarfBuzz, the font, layout or the engine change on purpose.
    /// </summary>
    [Theory]
    [MemberData(nameof(Goldens))]
    public void The_rendered_document_matches_the_golden_file(string name)
    {
        var actual = Format(ReportEngine.Render(GoldenReports[name](), Context(_harfBuzz)));
        var fileName = name + ".txt";

        if (Environment.GetEnvironmentVariable("UPDATE_GOLDENS") == "1")
        {
            File.WriteAllText(Path.Combine(SourceDirectory(), fileName), actual, new UTF8Encoding(false));
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Goldens", fileName);
        Assert.True(File.Exists(path), $"No golden file for '{name}'. Generate it with UPDATE_GOLDENS=1 and review it.");
        var expected = File.ReadAllText(path).ReplaceLineEndings("\n");
        if (expected != actual)
        {
            var e = expected.Split('\n');
            var a = actual.Split('\n');
            var line = Enumerable.Range(0, Math.Max(e.Length, a.Length)).First(i => i >= e.Length || i >= a.Length || e[i] != a[i]);
            Assert.Fail($"The rendered document for '{name}' changed (first difference at line {line + 1}).\n  expected: {(line < e.Length ? e[line] : "<end>")}\n  actual  : {(line < a.Length ? a[line] : "<end>")}");
        }
    }

    [Fact]
    public void Every_golden_file_belongs_to_a_case()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Goldens"), "*.txt").Select(Path.GetFileNameWithoutExtension);

        Assert.Equal(GoldenReports.Keys.Order(), files.Order());
    }

    private static string Format(RenderedDocument document)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append("# Golden rendered document (test-only format). Do not edit by hand; see ReportEngineIntegrationTests.cs. Points, Y down.\n");
        sb.Append(inv, $"harfbuzz: {HarfBuzzTextShaper.NativeVersion}\n");
        sb.Append(inv, $"pages:    {document.Pages.Length}\n");
        foreach (var font in document.FontResources) sb.Append(inv, $"font:     {font}\n");
        for (var p = 0; p < document.Pages.Length; p++)
        {
            var page = document.Pages[p];
            sb.Append(inv, $"\npage {p}: {page.Width:F4} x {page.Height:F4}, {page.Commands.Length} commands\n");
            foreach (var run in page.Commands.OfType<DrawGlyphRun>())
            {
                sb.Append(inv, $"  run [{run.SourceStart}, {run.SourceEnd})  {run.Direction}  {run.FontSize:F2} pt  {run.Color}  font {run.Font.ContentHash[..12]}#{run.Font.FaceIndex}  origin ({run.OriginX:F4}, {run.OriginY:F4})  advance {run.AdvanceWidth:F4}\n");
                sb.Append("    glyph  cluster          x          y\n");
                foreach (var g in run.Glyphs.ToArray()) sb.Append(inv, $"    {g.GlyphId,5}  {g.Cluster,7}  {g.X,9:F4}  {g.Y,9:F4}\n");
            }
        }

        return sb.ToString();
    }

    private static string SourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        var path = Path.Combine(directory!.FullName, "tests", "Reporting.Engine.Tests", "Goldens");
        Directory.CreateDirectory(path);
        return path;
    }
}
