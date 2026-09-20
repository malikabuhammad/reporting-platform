using System.Globalization;
using System.Text;
using Reporting.Text.Shaping;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// Exact shaping results for a SMALL, deliberately chosen set of strings with the pinned font, stored as text
/// files under Goldens/. They are tripwires, not a specification: they fail when output changes because of a
/// HarfBuzz upgrade, a font upgrade or a change in the wrapper - which is exactly when a human must look.
///
/// To accept new output after such a deliberate change, regenerate and REVIEW THE DIFF:
///     PowerShell:  $env:UPDATE_GOLDENS = "1"; dotnet test tests/Reporting.Text.HarfBuzz.Tests; Remove-Item Env:UPDATE_GOLDENS
///     bash:        UPDATE_GOLDENS=1 dotnet test tests/Reporting.Text.HarfBuzz.Tests
/// Correctness of BiDi is established by the Unicode conformance suites, not here.
/// </summary>
public sealed class GoldenShapingTests : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    public static TheoryData<string> Cases => new(Goldens.Keys);

    private static readonly Dictionary<string, Func<ShapingRequest>> Goldens = new()
    {
        ["arabic-sentence"] = () => Rtl(ArabicSentence, "ar"),                       // joining, kerning
        ["arabic-marks"] = () => Rtl(MuhammadWithMarks, "ar"),                       // mark attachment: offsets, merged clusters
        ["latin-invoice"] = () => Ltr(LatinInvoice, "en"),                           // plain LTR
        ["latin-ligature"] = () => Ltr("office", "en"),                              // fewer glyphs than characters
        ["number-after-arabic"] = () => new ShapingRequest                           // an LTR number run inside an Arabic line,
        {                                                                            // shaped with its context
            Text = U(0x627, 0x644, 0x625, 0x62C, 0x645, 0x627, 0x644, 0x64A) + ": 1,250.75",
            Start = 10, Length = 8, Direction = RunDirection.LeftToRight, Font = Amiri, FontSize = 12, Script = "Arab", Language = "ar",
        },
        ["brackets-rtl"] = () => Rtl("(" + U(0x628) + ")", "ar"),                    // bidi mirroring (L4) by HarfBuzz
        ["supplementary"] = () => Ltr("a" + ArabicMathAlef + "b"),                   // surrogate pair, cluster jump
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Shaping_matches_the_golden_file(string name)
    {
        var actual = Format(_shaper.Shape(Goldens[name]()));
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
                $"Shaping of '{name}' changed (first difference at line {line + 1}).\n" +
                $"  expected: {(line < e.Length ? e[line] : "<end of file>")}\n" +
                $"  actual  : {(line < a.Length ? a[line] : "<end of file>")}\n" +
                "If HarfBuzz, the font or the wrapper was changed on purpose: regenerate with UPDATE_GOLDENS=1 and review the diff.");
        }
    }

    [Fact]
    public void Every_golden_file_belongs_to_a_case()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Goldens"), "*.txt").Select(Path.GetFileNameWithoutExtension);

        Assert.Equal(Goldens.Keys.Order(), files.Order());
    }

    /// <summary>ASCII only, invariant culture, integers: the file is stable, diffable and has nothing invisible in it.</summary>
    private static string Format(ShapedRun run)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append("# Golden shaping result. Do not edit by hand; see GoldenShapingTests.cs.\n");
        sb.Append(inv, $"harfbuzz:   {HarfBuzzTextShaper.NativeVersion}   (native engine, from hb_version_string)\n");
        sb.Append(inv, $"binding:    HarfBuzzSharp {HarfBuzzTextShaper.BindingVersion}   (managed package; NOT the same thing as the engine version)\n");
        sb.Append(inv, $"font:       {run.Font.Id}\n");
        sb.Append(inv, $"text:       {string.Join(' ', run.Text.EnumerateRunes().Select(r => $"U+{r.Value:X4}"))}\n");
        sb.Append(inv, $"range:      [{run.Start}, {run.End})   (UTF-16 indices)\n");
        sb.Append(inv, $"direction:  {run.Direction}\n");
        sb.Append(inv, $"script:     {run.Script}\n");
        sb.Append(inv, $"language:   {run.Language}\n");
        sb.Append(inv, $"unitsPerEm: {run.UnitsPerEm}\n");
        sb.Append(inv, $"advanceX:   {run.AdvanceX}   (design units; glyphs below are in visual order, left to right)\n");
        sb.Append("\n");
        sb.Append(" glyph  cluster  advX  advY  offX  offY  unsafeToBreak  characters of the cluster\n");
        for (var i = 0; i < run.GlyphCount; i++)
        {
            var g = run.Glyphs[i];
            var (start, length) = run.GetClusterRange(i);
            var characters = string.Join(' ', run.Text.Substring(start, length).EnumerateRunes().Select(r => $"U+{r.Value:X4}"));
            sb.Append(inv, $"{g.GlyphId,6}  {g.Cluster,7}  {g.AdvanceX,4}  {g.AdvanceY,4}  {g.OffsetX,4}  {g.OffsetY,4}  {(g.UnsafeToBreak ? "yes" : "-"),13}  {characters}\n");
        }

        return sb.ToString();
    }

    private static string SourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        var path = Path.Combine(directory!.FullName, "tests", "Reporting.Text.HarfBuzz.Tests", "Goldens");
        Directory.CreateDirectory(path);
        return path;
    }
}
