using System.Text;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace TextPdfSpike;

/// <summary>Candidate A: SkiaSharp's PDF backend (SkPDF), fed in three different ways.</summary>
public static class CandidateA_Skia
{
    private static readonly DateTime FixedDate = new(2026, 9, 19, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A1 - the convenience path: SKShaper + DrawShapedText on the WHOLE string.
    /// SKShaper shapes one string as one run in one guessed direction. It performs no BiDi resolution.
    /// </summary>
    public static void WriteA1_SkShaperWholeString(byte[] fontBytes, IEnumerable<TestCase> cases, string path)
    {
        using var typeface = SKTypeface.FromData(SKData.CreateCopy(fontBytes));
        using var shaper = new SKShaper(typeface);
        using var font = NewFont(typeface, Scene.TextSize);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

        using var stream = File.Create(path);
        using var document = SKDocument.CreatePdf(stream, Metadata("A1 SKShaper whole string"));
        var canvas = document.BeginPage(Scene.A4Width, Scene.A4Height);
        var y = Scene.Margin + 20;
        foreach (var testCase in cases)
        {
            foreach (var line in testCase.Text.Split('\n'))
            {
                canvas.DrawShapedText(shaper, line, Scene.Margin, y, SKTextAlign.Left, font, paint);
                y += 34;
            }
        }

        document.EndPage();
        document.Close();
    }

    /// <summary>
    /// A2 / A3 - Skia as a pure glyph painter, driven only by the neutral scene.
    /// A2 (withText = false): glyph ids + positions only.
    /// A3 (withText = true): additionally hands Skia the original UTF-8 text and per-glyph clusters,
    /// which SkPDF uses to write /ActualText and a better ToUnicode map.
    /// </summary>
    public static void WriteGlyphRuns(byte[] fontBytes, Scene scene, string path, bool withText)
    {
        using var stream = File.Create(path);
        using var document = SKDocument.CreatePdf(stream, Metadata(withText ? "A3 glyph runs + text" : "A2 glyph runs"));
        var canvas = document.BeginPage(scene.PageWidth, scene.PageHeight);
        Draw(canvas, fontBytes, scene, withText);
        document.EndPage();
        document.Close();
    }

    /// <summary>The same drawing code on a raster surface: what an on-screen viewer / image exporter would do.</summary>
    public static void WritePng(byte[] fontBytes, Scene scene, string path, float scale = 2f)
    {
        using var surface = SKSurface.Create(new SKImageInfo((int)(scene.PageWidth * scale), (int)(scene.PageHeight * scale)));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.Scale(scale);
        Draw(surface.Canvas, fontBytes, scene, withText: false);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static void Draw(SKCanvas canvas, byte[] fontBytes, Scene scene, bool withText)
    {
        using var typeface = SKTypeface.FromData(SKData.CreateCopy(fontBytes));
        using var boxPaint = new SKPaint { Color = new SKColor(0xD0, 0xD7, 0xE2), IsStroke = true, StrokeWidth = 0.5f };
        using var textPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var labelPaint = new SKPaint { Color = new SKColor(0x55, 0x65, 0x80), IsAntialias = true };

        foreach (var box in scene.Boxes)
        {
            canvas.DrawRect(box.X, box.Y, box.Width, box.Height, boxPaint);
        }

        foreach (var text in scene.Texts)
        {
            using var font = NewFont(typeface, text.FontSize);
            using var blob = BuildBlob(font, text.Placed.Line, withText);
            canvas.DrawText(blob, text.Placed.X, text.Placed.BaselineY, text.IsLabel ? labelPaint : textPaint);
        }
    }

    private static SKTextBlob BuildBlob(SKFont font, ShapedLine line, bool withText)
    {
        using var builder = new SKTextBlobBuilder();
        var penX = 0f;
        foreach (var run in line.Runs)
        {
            var count = run.Glyphs.Count;
            if (count == 0) continue;

            var glyphIds = new ushort[count];
            var positions = new SKPoint[count];
            var x = penX;
            var y = 0f;
            for (var i = 0; i < count; i++)
            {
                var g = run.Glyphs[i];
                glyphIds[i] = g.GlyphId;
                positions[i] = new SKPoint(x + g.XOffset, y + g.YOffset);
                x += g.XAdvance;
                y += g.YAdvance;
            }

            penX = x;

            if (!withText)
            {
                builder.AddPositionedRun(glyphIds, font, positions);
                continue;
            }

            // Skia wants the run's text as UTF-8 and, per glyph, the UTF-8 byte offset of its cluster.
            var runText = line.ParagraphText.Substring(run.TextStart, run.TextLength);
            var utf8 = Encoding.UTF8.GetBytes(runText);
            var buffer = builder.AllocatePositionedTextRun(font, count, utf8.Length);
            glyphIds.CopyTo(buffer.Glyphs);
            positions.CopyTo(buffer.Positions);
            utf8.CopyTo(buffer.Text);
            var clusters = buffer.Clusters;
            for (var i = 0; i < count; i++)
            {
                var utf16Offset = run.Glyphs[i].Cluster - run.TextStart;
                clusters[i] = (uint)Encoding.UTF8.GetByteCount(runText.AsSpan(0, utf16Offset));
            }
        }

        return builder.Build();
    }

    private static SKFont NewFont(SKTypeface typeface, float size) => new(typeface, size)
    {
        Subpixel = true,
        LinearMetrics = true,
        Hinting = SKFontHinting.None,
        Edging = SKFontEdging.Antialias,
    };

    private static SKDocumentPdfMetadata Metadata(string title) => new()
    {
        Title = title,
        Creation = FixedDate,
        Modified = FixedDate,
        Producer = "TextPdfSpike",
    };
}
