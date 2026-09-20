namespace TextPdfSpike;

/// <summary>
/// Paragraph -> shaped lines. Shows how the separate responsibilities fit together:
///   BiDi resolution (paragraph) -> line breaking (logical order) -> per line: visual runs (L2) -> shaping (per run).
///
/// Line breaking here is a SPIKE SIMPLIFICATION: break opportunities are U+0020 only, chosen greedily.
/// Production needs UAX #14. What the spike does demonstrate correctly is the ORDER of operations:
/// lines are broken in logical order and measured by shaping, and each line is reordered and shaped on its own.
/// </summary>
public static class LineLayout
{
    public static List<ShapedLine> Layout(HbShaper shaper, string paragraph, bool rtl, float fontSize, double? maxWidth)
    {
        var levels = SpikeBidi.ResolveLevels(paragraph, rtl);
        var lines = new List<ShapedLine>();

        if (maxWidth is null)
        {
            lines.Add(ShapeLine(shaper, paragraph, levels, 0, paragraph.Length, rtl, fontSize));
            return lines;
        }

        var lineStart = 0;
        var lastGoodEnd = -1;
        for (var i = 0; i <= paragraph.Length; i++)
        {
            var atOpportunity = i == paragraph.Length || paragraph[i] == ' ';
            if (!atOpportunity) continue;

            var candidate = ShapeLine(shaper, paragraph, levels, lineStart, i - lineStart, rtl, fontSize);
            if (candidate.Width <= maxWidth || lastGoodEnd < 0)
            {
                lastGoodEnd = i;
                if (i < paragraph.Length) continue;
            }

            lines.Add(ShapeLine(shaper, paragraph, levels, lineStart, lastGoodEnd - lineStart, rtl, fontSize));
            lineStart = Math.Min(lastGoodEnd + 1, paragraph.Length); // swallow the breaking space
            if (lastGoodEnd != i) i = lineStart - 1;                 // re-scan the word that did not fit
            lastGoodEnd = -1;
        }

        return lines;
    }

    private static ShapedLine ShapeLine(HbShaper shaper, string paragraph, int[] levels, int start, int length, bool rtl, float fontSize)
    {
        var runs = SpikeBidi.VisualRuns(paragraph, levels, start, length, rtl)
            .Select(r => shaper.ShapeRun(paragraph, r.Start, r.Length, r.Level, fontSize))
            .ToList();
        return new ShapedLine(paragraph, start, length, runs);
    }
}
