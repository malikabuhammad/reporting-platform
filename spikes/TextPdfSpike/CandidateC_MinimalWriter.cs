using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace TextPdfSpike;

/// <summary>
/// Candidate C (exploratory, beyond the two requested candidates): a bare-bones PDF writer with NO third-party
/// library, driven by the same neutral scene. It exists as a measuring instrument, to separate
///   "what PDF consumers cannot do"   from   "what a particular PDF library does not let us express".
///
/// We control three things that Skia and PDFsharp decide for us:
///   1. the ORDER in which glyphs are emitted into the content stream (visual vs. logical),
///   2. the ToUnicode map (built from shaping CLUSTERS: a glyph may map to several characters),
///   3. /ActualText on marked content.
///
/// Deliberately missing: font subsetting (the whole font is embedded), compression of content, everything
/// that is not text. This is not a production design.
/// </summary>
public static class CandidateC_MinimalWriter
{
    public enum Emission { VisualOrder, LogicalOrder, LogicalOrderWithActualText }

    public static (int MappedGlyphs, int Conflicts) Write(byte[] fontBytes, HbShaper shaper, Scene scene, string path, Emission emission)
    {
        var inv = CultureInfo.InvariantCulture;
        var glyphToText = new SortedDictionary<ushort, string>();
        var conflicts = 0;
        var content = new StringBuilder();

        foreach (var box in scene.Boxes)
        {
            content.Append(inv, $"0.82 0.84 0.89 RG 0.5 w {box.X:F3} {scene.PageHeight - box.Y - box.Height:F3} {box.Width:F3} {box.Height:F3} re S\n");
        }

        foreach (var text in scene.Texts)
        {
            var line = text.Placed.Line;

            // Absolute pen position of every glyph, computed in visual order (that is how advances accumulate).
            var placed = new List<(ShapedGlyph Glyph, GlyphRun Run, float X, float Y)>();
            var penX = text.Placed.X;
            foreach (var run in line.Runs)
            {
                for (var i = 0; i < run.Glyphs.Count; i++)
                {
                    var g = run.Glyphs[i];
                    placed.Add((g, run, penX + g.XOffset, text.Placed.BaselineY + g.YOffset));
                    penX += g.XAdvance;
                    RegisterUnicode(run, i, line.ParagraphText);
                }
            }

            // Emission order is independent of placement: every glyph is positioned absolutely.
            // Logical order = ascending cluster. (Stable sort keeps multi-glyph clusters together.)
            var ordered = emission == Emission.VisualOrder ? placed : placed.OrderBy(p => p.Glyph.Cluster).ToList();

            if (emission == Emission.LogicalOrderWithActualText)
            {
                content.Append("/Span << /ActualText <FEFF").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(line.LogicalText))).Append("> >> BDC\n");
            }

            content.Append(text.IsLabel ? "0.33 0.40 0.50 rg\n" : "0 0 0 rg\n");
            content.Append(inv, $"BT /F1 {text.FontSize:F3} Tf\n");
            foreach (var p in ordered)
            {
                content.Append(inv, $"1 0 0 1 {p.X:F3} {scene.PageHeight - p.Y:F3} Tm <{p.Glyph.GlyphId:X4}> Tj\n");
            }

            content.Append("ET\n");
            if (emission == Emission.LogicalOrderWithActualText) content.Append("EMC\n");
        }

        WritePdf(fontBytes, shaper, scene, path, content.ToString(), glyphToText);
        return (glyphToText.Count, conflicts);

        void RegisterUnicode(GlyphRun run, int index, string paragraph)
        {
            var chars = Diagnostics.ClusterChars(run, index, paragraph);
            var sameCluster = Enumerable.Range(0, run.Glyphs.Count).Where(k => run.Glyphs[k].Cluster == run.Glyphs[index].Cluster).ToList();
            string mapped;
            if (sameCluster.Count == 1)
            {
                mapped = chars; // 1 glyph : N characters (ligature) is expressible in ToUnicode
            }
            else
            {
                var ordinal = sameCluster.IndexOf(index);
                if (run.IsRtl) ordinal = sameCluster.Count - 1 - ordinal;
                mapped = ordinal < sameCluster.Count - 1 ? chars.Substring(Math.Min(ordinal, chars.Length - 1), 1) : chars[Math.Min(ordinal, chars.Length - 1)..];
            }

            var id = run.Glyphs[index].GlyphId;
            if (!glyphToText.TryAdd(id, mapped) && glyphToText[id] != mapped) conflicts++;
        }
    }

    private static void WritePdf(byte[] fontBytes, HbShaper shaper, Scene scene, string path, string content, SortedDictionary<ushort, string> glyphToText)
    {
        var inv = CultureInfo.InvariantCulture;
        var metrics = shaper.GetLineMetrics(1000f);

        var widths = new StringBuilder("[");
        foreach (var id in glyphToText.Keys)
        {
            widths.Append(inv, $"{id} [{shaper.GetAdvanceInFontUnits(id) * 1000.0 / shaper.UnitsPerEm:F0}] ");
        }

        widths.Append(']');

        var cmap = new StringBuilder();
        cmap.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach (var chunk in glyphToText.Chunk(100))
        {
            cmap.Append(inv, $"{chunk.Length} beginbfchar\n");
            foreach (var (id, text) in chunk)
            {
                cmap.Append(inv, $"<{id:X4}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>\n");
            }

            cmap.Append("endbfchar\n");
        }

        cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");

        byte[] compressedFont;
        using (var buffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(fontBytes);
            compressedFont = buffer.ToArray();
        }

        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii(string.Create(inv, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {scene.PageWidth:F3} {scene.PageHeight:F3}] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>")),
            Stream("", Encoding.ASCII.GetBytes(content)),
            Ascii("<< /Type /Font /Subtype /Type0 /BaseFont /Amiri-Regular /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 9 0 R >>"),
            Ascii($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Amiri-Regular /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor 7 0 R /DW 1000 /W {widths} /CIDToGIDMap /Identity >>"),
            Ascii(string.Create(inv, $"<< /Type /FontDescriptor /FontName /Amiri-Regular /Flags 4 /FontBBox [-1000 -1000 2000 2000] /ItalicAngle 0 /Ascent {metrics.Ascent:F0} /Descent {-metrics.Descent:F0} /CapHeight 700 /StemV 80 /FontFile2 8 0 R >>")),
            Stream($"/Filter /FlateDecode /Length1 {fontBytes.Length} ", compressedFont),
            Stream("", Encoding.ASCII.GetBytes(cmap.ToString())),
        };

        using var file = File.Create(path);
        var offsets = new List<long>();
        Write(file, "%PDF-1.7\n%âãÏÓ\n");
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Position);
            Write(file, $"{i + 1} 0 obj\n");
            file.Write(objects[i]);
            Write(file, "\nendobj\n");
        }

        var xref = file.Position;
        Write(file, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write(file, $"{offset:D10} 00000 n \n");
        Write(file, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        static byte[] Ascii(string s) => Encoding.Latin1.GetBytes(s);
        static void Write(Stream stream, string s) => stream.Write(Encoding.Latin1.GetBytes(s));
        static byte[] Stream(string extraDictionary, byte[] data) =>
            [.. Encoding.Latin1.GetBytes($"<< {extraDictionary}/Length {data.Length} >>\nstream\n"), .. data, .. Encoding.Latin1.GetBytes("\nendstream")];
    }
}
