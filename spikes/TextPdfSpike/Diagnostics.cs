using System.Globalization;
using System.Text;

namespace TextPdfSpike;

public static class Diagnostics
{
    /// <summary>Unicode input -> BiDi levels -> visual runs -> glyph ids / advances / offsets / clusters.</summary>
    public static string Describe(HbShaper shaper, TestCase testCase, float fontSize)
    {
        var sb = new StringBuilder();
        var text = testCase.Text;
        var levels = SpikeBidi.ResolveLevels(text, testCase.Rtl);
        var line = LineLayout.Layout(shaper, text, testCase.Rtl, fontSize, null)[0];

        sb.AppendLine($"=== Case {testCase.Id} - {testCase.Title} ===");
        sb.AppendLine($"Logical text       : {text}");
        sb.AppendLine($"Paragraph direction: {(testCase.Rtl ? "RTL" : "LTR")}    font size: {fontSize}pt    units/em: {shaper.UnitsPerEm}");
        sb.AppendLine();
        sb.AppendLine("Unicode input (logical order) with resolved BiDi embedding level:");
        sb.AppendLine("  idx  code    lvl  category");
        for (var i = 0; i < text.Length; i++)
        {
            sb.AppendLine($"  {i,3}  U+{(int)text[i]:X4}  {levels[i],3}  {CharUnicodeInfo.GetUnicodeCategory(text[i])}");
        }

        sb.AppendLine();
        sb.AppendLine($"Visual runs, left to right (total width {line.Width:F2}pt):");
        foreach (var run in line.Runs)
        {
            sb.AppendLine();
            sb.AppendLine($"  run text[{run.TextStart}..{run.TextStart + run.TextLength})  level {run.BidiLevel}  direction {(run.IsRtl ? "RTL" : "LTR")}  width {run.Width:F2}pt  chars {run.TextLength}  glyphs {run.Glyphs.Count}");
            sb.AppendLine("    #   glyphId  cluster  chars-in-cluster      xAdvance  xOffset  yOffset  unsafeToBreak");
            for (var i = 0; i < run.Glyphs.Count; i++)
            {
                var g = run.Glyphs[i];
                var chars = string.Join(' ', ClusterChars(run, i, text).Select(c => $"U+{(int)c:X4}"));
                sb.AppendLine($"    {i,-3} {g.GlyphId,7}  {g.Cluster,7}  {chars,-20}  {g.XAdvance,8:F2}  {g.XOffset,7:F2}  {g.YOffset,7:F2}  {(g.UnsafeToBreak ? "yes" : "")}");
            }
        }

        return sb.ToString();
    }

    /// <summary>The characters that belong to the cluster of glyph <paramref name="index"/>.</summary>
    public static string ClusterChars(GlyphRun run, int index, string paragraph)
    {
        var start = run.Glyphs[index].Cluster;
        var next = run.Glyphs.Select(g => g.Cluster).Where(c => c > start).DefaultIfEmpty(run.TextStart + run.TextLength).Min();
        return paragraph.Substring(start, next - start);
    }

    /// <summary>Evidence that shaping happened: for each Arabic letter, the glyph the font's cmap gives for the
    /// isolated character versus the glyph the shaper actually chose in context.</summary>
    public static string JoiningEvidence(HbShaper shaper, string word, float fontSize)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Joining evidence for \"{word}\" (each letter shaped alone vs. in context):");
        var inContext = shaper.ShapeRun(word, 0, word.Length, 1, fontSize);
        sb.AppendLine("  char    alone(glyphId)  in-word(glyphId)  changed");
        for (var i = 0; i < word.Length; i++)
        {
            var alone = shaper.ShapeRun(word[i].ToString(), 0, 1, 1, fontSize).Glyphs[0].GlyphId;
            var contextual = inContext.Glyphs.Where(g => g.Cluster == i).Select(g => g.GlyphId.ToString()).DefaultIfEmpty("(merged into a ligature)");
            var joined = string.Join("+", contextual);
            sb.AppendLine($"  U+{(int)word[i]:X4}  {alone,14}  {joined,16}  {(joined != alone.ToString() ? "yes" : "no")}");
        }

        sb.AppendLine($"  glyph order returned by the shaper (visual, left to right), as clusters: {string.Join(" ", inContext.Glyphs.Select(g => g.Cluster))}");
        return sb.ToString();
    }
}
