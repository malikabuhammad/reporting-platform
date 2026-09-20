using PdfSharp.Drawing;
using PdfSharp.Events;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace TextPdfSpike;

/// <summary>Candidate B: PDFsharp 6.2 as the PDF backend, with HarfBuzz doing the shaping.</summary>
public static class CandidateB_PdfSharp
{
    private const string Family = "Amiri";

    public static void UseFont(byte[] fontBytes) => GlobalFontSettings.FontResolver ??= new AssetFontResolver(fontBytes);

    /// <summary>B1 - the documented API: XGraphics.DrawString(string). No shaping help from us.</summary>
    public static void WriteB1_DrawString(IEnumerable<TestCase> cases, string path)
    {
        using var document = NewDocument("B1 PDFsharp DrawString");
        var page = AddA4(document);
        using var gfx = XGraphics.FromPdfPage(page);
        var font = NewFont(Scene.TextSize);
        var y = Scene.Margin + 20.0;
        foreach (var testCase in cases)
        {
            gfx.DrawString(testCase.Text, font, XBrushes.Black, new XPoint(Scene.Margin, y));
            y += 34;
        }

        document.Save(path);
    }

    /// <summary>
    /// B2 / B3 - drive PDFsharp from the neutral scene through its RenderTextEvent hook, which lets the caller
    /// replace the (code point, glyph index) pairs of a DrawString call just before they are written.
    ///
    /// B2 (perGlyph = false): one DrawString per directional run. PDFsharp advances by the font's own hmtx
    ///     widths, so GPOS positioning (kerning, mark offsets, cursive attachment) cannot be expressed.
    /// B3 (perGlyph = true): one DrawString per glyph at our computed position. Positions are exact,
    ///     at the price of one text object per glyph.
    /// </summary>
    public static void WriteGlyphRuns(Scene scene, string path, bool perGlyph, bool uniquePrivateUseCodePoints = false)
    {
        using var document = NewDocument(uniquePrivateUseCodePoints ? "B4 PDFsharp per-glyph, PUA code points" : perGlyph ? "B3 PDFsharp per-glyph" : "B2 PDFsharp per-run");

        // The hook carries no per-call state, so the glyphs for the next DrawString are passed through this variable.
        CodePointGlyphIndexPair[]? pending = null;
        document.RenderEvents.RenderTextEvent += (_, args) =>
        {
            if (pending is null) return;
            args.CodePointGlyphIndexPairs = pending;
            args.ReevaluateGlyphIndices = false;
        };

        var page = AddA4(document);
        using var gfx = XGraphics.FromPdfPage(page);

        var boxPen = new XPen(XColor.FromArgb(0xD0, 0xD7, 0xE2), 0.5);
        foreach (var box in scene.Boxes)
        {
            gfx.DrawRectangle(boxPen, box.X, box.Y, box.Width, box.Height);
        }

        foreach (var text in scene.Texts)
        {
            var font = NewFont(text.FontSize);
            var brush = text.IsLabel ? new XSolidBrush(XColor.FromArgb(0x55, 0x65, 0x80)) : XBrushes.Black;
            var line = text.Placed.Line;
            double penX = text.Placed.X;

            foreach (var run in line.Runs)
            {
                var pairs = ToPairs(run, line.ParagraphText, uniquePrivateUseCodePoints);
                if (!perGlyph)
                {
                    pending = pairs;
                    gfx.DrawString(line.ParagraphText.Substring(run.TextStart, run.TextLength), font, brush, new XPoint(penX, text.Placed.BaselineY));
                    penX += run.Width;
                    continue;
                }

                for (var i = 0; i < run.Glyphs.Count; i++)
                {
                    var g = run.Glyphs[i];
                    pending = [pairs[i]];
                    gfx.DrawString("x", font, brush, new XPoint(penX + g.XOffset, text.Placed.BaselineY + g.YOffset));
                    penX += g.XAdvance;
                }
            }

            pending = null;
        }

        document.Save(path);
    }

    /// <summary>
    /// PDFsharp's pair holds exactly ONE code point per glyph; it uses it to build the ToUnicode map.
    /// So a ligature glyph (several characters -> one glyph) can only name one of its characters.
    /// </summary>
    private static CodePointGlyphIndexPair[] ToPairs(GlyphRun run, string paragraph, bool uniquePrivateUseCodePoints)
    {
        var pairs = new CodePointGlyphIndexPair[run.Glyphs.Count];
        for (var i = 0; i < run.Glyphs.Count; i++)
        {
            if (uniquePrivateUseCodePoints)
            {
                // B4: hypothesis test. Give every glyph its own fake code point (Supplementary Private Use Area-A)
                // so that PDFsharp's code-point-keyed bookkeeping cannot collide. Drawing may then work,
                // but the text layer is, by construction, meaningless.
                pairs[i] = new CodePointGlyphIndexPair(0xF0000 + run.Glyphs[i].GlyphId, run.Glyphs[i].GlyphId);
                continue;
            }

            var chars = Diagnostics.ClusterChars(run, i, paragraph);

            // Which glyph of its cluster is this one? (clusters with several glyphs: base + marks)
            var sameCluster = Enumerable.Range(0, run.Glyphs.Count).Where(k => run.Glyphs[k].Cluster == run.Glyphs[i].Cluster).ToList();
            var ordinal = sameCluster.IndexOf(i);
            if (run.IsRtl) ordinal = sameCluster.Count - 1 - ordinal;
            var codePoint = char.ConvertToUtf32(chars, Math.Min(ordinal, chars.Length - 1));
            pairs[i] = new CodePointGlyphIndexPair(codePoint, run.Glyphs[i].GlyphId);
        }

        return pairs;
    }

    private static PdfDocument NewDocument(string title)
    {
        var document = new PdfDocument();
        document.Info.Title = title;
        document.Info.CreationDate = new DateTime(2026, 9, 19, 0, 0, 0, DateTimeKind.Utc);
        return document;
    }

    private static PdfPage AddA4(PdfDocument document)
    {
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(Scene.A4Width);
        page.Height = XUnit.FromPoint(Scene.A4Height);
        return page;
    }

    private static XFont NewFont(double size) =>
        new(Family, size, XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));

    /// <summary>Loads the font from the test asset; PDFsharp never sees an installed font.</summary>
    private sealed class AssetFontResolver(byte[] fontBytes) : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) => new("Amiri#Regular");

        public byte[]? GetFont(string faceName) => fontBytes;
    }
}
