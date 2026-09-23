using System.Globalization;
using System.Text;
using Reporting.Layout.Tests.Support;
using Reporting.Text.Bidi;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using static Reporting.Layout.Tests.Support.LayoutTestSupport;

namespace Reporting.Layout.Tests;

/// <summary>
/// Exact multi-line layouts of TWO chosen texts with HarfBuzz and the pinned Amiri, stored under Goldens/: every line's
/// source range, widths, box and baseline, and every run's source range, font, origin and glyphs (id, cluster, position).
/// Tripwires, not a specification: they fail when layout output changes - a HarfBuzz or font upgrade, a change in line
/// selection, stacking or alignment - which is exactly when a human must look. Unicode conformance stays with the BiDi
/// and line-breaking suites.
///
/// To accept new output after a deliberate change, regenerate and REVIEW THE DIFF:
///     PowerShell:  $env:UPDATE_GOLDENS = "1"; dotnet test tests/Reporting.Layout.Tests; Remove-Item Env:UPDATE_GOLDENS
///     bash:        UPDATE_GOLDENS=1 dotnet test tests/Reporting.Layout.Tests
/// </summary>
public sealed class TextBoxGoldenTests : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    public static TheoryData<string> Cases => new(Goldens.Keys);

    private static readonly Dictionary<string, (string Text, ParagraphDirection Direction, LineAlignment Alignment, double Width)> Goldens = new()
    {
        ["arabic-paragraph-150pt"] = (ArabicParagraph, ParagraphDirection.RightToLeft, LineAlignment.Right, 150),
        ["mixed-invoice-100pt"] = (MixedInvoiceLine, ParagraphDirection.LeftToRight, LineAlignment.Left, 100),
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Layout_matches_the_golden_file(string name)
    {
        var (text, direction, alignment, width) = Goldens[name];
        var style = new LineStyle(new ItemizationContext([Amiri.Value]), 12, direction, alignment);
        var block = new TextBoxLayout(_shaper).LayoutTextBox(text, 0, text.Length, style, new LineArea(50, 100, width));
        var actual = Format(block, direction, alignment);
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
            Assert.Fail(
                $"Layout of '{name}' changed (first difference at line {line + 1}).\n" +
                $"  expected: {(line < e.Length ? e[line] : "<end of file>")}\n" +
                $"  actual  : {(line < a.Length ? a[line] : "<end of file>")}\n" +
                "If HarfBuzz, the font or the layout was changed on purpose: regenerate with UPDATE_GOLDENS=1 and review the diff.");
        }
    }

    [Fact]
    public void Every_golden_file_belongs_to_a_case()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Goldens"), "*.txt").Select(Path.GetFileNameWithoutExtension);

        Assert.Equal(Goldens.Keys.Order(), files.Order());
    }

    /// <summary>ASCII only, invariant culture, fixed decimals: stable, diffable, nothing invisible.</summary>
    private static string Format(LaidOutTextBlock block, ParagraphDirection direction, LineAlignment alignment)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append("# Golden multi-line layout. Do not edit by hand; see TextBoxGoldenTests.cs. Points, page coordinates, Y down.\n");
        sb.Append(inv, $"harfbuzz:  {HarfBuzzTextShaper.NativeVersion}\n");
        sb.Append(inv, $"font:      {Amiri.Value.Id} at 12 pt\n");
        sb.Append(inv, $"text:      {string.Join(' ', block.SourceText.EnumerateRunes().Select(r => $"U+{r.Value:X4}"))}\n");
        sb.Append(inv, $"style:     {direction}, {alignment}\n");
        sb.Append(inv, $"area:      left {block.Area.Left:F4}  top {block.Area.Top:F4}  width {block.Area.Width:F4}\n");
        sb.Append(inv, $"block:     [{block.SourceStart}, {block.SourceEnd})  width {block.Width:F4}  height {block.Height:F4}  overflow {block.Overflow:F4}\n");

        for (var i = 0; i < block.Lines.Length; i++)
        {
            var line = block.Lines[i];
            sb.Append('\n');
            sb.Append(inv, $"line {i}: [{line.SourceStart}, {line.SourceEnd})  separator {line.SeparatorLength}  rtl {line.IsRightToLeft}\n");
            sb.Append(inv, $"  left {line.Left:F4}  width {line.Width:F4}  hanging {line.HangingWidth:F4}  overflows {line.Overflows}\n");
            sb.Append(inv, $"  top {line.Top:F4}  ascent {line.Ascent:F4}  baseline {line.Baseline:F4}  descent {line.Descent:F4}  bottom {line.Bottom:F4}  gap {line.LineGap:F4}\n");
            foreach (var run in line.GlyphRuns)
            {
                sb.Append(inv, $"  run [{run.SourceStart}, {run.SourceStart + run.SourceLength})  {run.Direction}  font {run.Font}  origin ({run.OriginX:F4}, {run.OriginY:F4})  advance {run.AdvanceWidth:F4}\n");
                sb.Append("    glyph  cluster          x          y\n");
                foreach (var g in run.Glyphs.ToArray())
                {
                    sb.Append(inv, $"    {g.GlyphId,5}  {g.Cluster,7}  {g.X,9:F4}  {g.Y,9:F4}\n");
                }
            }
        }

        return sb.ToString();
    }

    private static string SourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        var path = Path.Combine(directory!.FullName, "tests", "Reporting.Layout.Tests", "Goldens");
        Directory.CreateDirectory(path);
        return path;
    }
}
