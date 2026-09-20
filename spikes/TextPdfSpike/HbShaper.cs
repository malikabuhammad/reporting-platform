using HarfBuzzSharp;
using Buffer = HarfBuzzSharp.Buffer;

namespace TextPdfSpike;

/// <summary>
/// The ONLY file that touches HarfBuzz. In: font bytes + text + direction. Out: neutral types.
/// The font is loaded from bytes; no operating-system font API is involved anywhere.
/// </summary>
public sealed class HbShaper : IDisposable
{
    private readonly Blob _blob;
    private readonly Face _face;
    private readonly Font _font;

    private readonly IntPtr _fontMemory;

    public HbShaper(byte[] fontBytes)
    {
        // The font bytes must outlive every shaping call and must not move. We own an unmanaged copy and free it
        // in Dispose. (Blob.FromStream produced an access violation inside hb_shape once the GC had run.)
        _fontMemory = System.Runtime.InteropServices.Marshal.AllocHGlobal(fontBytes.Length);
        System.Runtime.InteropServices.Marshal.Copy(fontBytes, 0, _fontMemory, fontBytes.Length);
        _blob = new Blob(_fontMemory, fontBytes.Length, MemoryMode.ReadOnly);
        _face = new Face(_blob, 0);
        _font = new Font(_face);
        _font.SetFunctionsOpenType();
        UnitsPerEm = _face.UnitsPerEm;
        GlyphCount = _face.GlyphCount;

        // Work in font design units and scale ourselves: results are then independent of any
        // rasteriser, hinting or DPI, i.e. deterministic across machines.
        _font.SetScale(UnitsPerEm, UnitsPerEm);
    }

    public int UnitsPerEm { get; }

    public int GlyphCount { get; }

    /// <summary>Shapes text[start, start+length) as one run. The whole paragraph is passed as context so that
    /// joining across run boundaries is decided correctly. Glyphs come back in visual (left-to-right) order.</summary>
    public GlyphRun ShapeRun(string paragraph, int start, int length, int bidiLevel, float fontSize)
    {
        using var buffer = new Buffer();
        buffer.AddUtf16(paragraph, start, length);
        buffer.Direction = (bidiLevel & 1) == 1 ? Direction.RightToLeft : Direction.LeftToRight;
        buffer.GuessSegmentProperties(); // fills in script + language only; the direction set above is kept

        _font.Shape(buffer);

        var scale = fontSize / UnitsPerEm;
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        var glyphs = new ShapedGlyph[infos.Length];
        for (var i = 0; i < infos.Length; i++)
        {
            glyphs[i] = new ShapedGlyph(
                (ushort)infos[i].Codepoint, // after shaping, "Codepoint" holds the glyph id
                (int)infos[i].Cluster,
                positions[i].XAdvance * scale,
                -positions[i].YAdvance * scale,
                positions[i].XOffset * scale,
                -positions[i].YOffset * scale, // HarfBuzz is y-up, our model is y-down
                infos[i].GlyphFlags.HasFlag(GlyphFlags.UnsafeToBreak));
        }

        return new GlyphRun(start, length, bidiLevel, glyphs);
    }

    public LineMetrics GetLineMetrics(float fontSize)
    {
        _font.TryGetHorizontalFontExtents(out var extents);
        var scale = fontSize / UnitsPerEm;
        return new LineMetrics(extents.Ascender * scale, -extents.Descender * scale, extents.LineGap * scale);
    }

    /// <summary>Unscaled advance in font units (needed by a PDF writer for the /W widths array).</summary>
    public int GetAdvanceInFontUnits(ushort glyphId) => _font.GetHorizontalGlyphAdvance(glyphId);

    public void Dispose()
    {
        _font.Dispose();
        _face.Dispose();
        _blob.Dispose();
        System.Runtime.InteropServices.Marshal.FreeHGlobal(_fontMemory);
    }
}
