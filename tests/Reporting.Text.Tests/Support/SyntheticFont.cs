using System.Buffers.Binary;
using Reporting.Text.Shaping;

namespace Reporting.Text.Tests.Support;

/// <summary>
/// Builds tiny, valid TrueType fonts in memory whose ONLY interesting property is which characters they cover.
/// Tests need "a primary font that deliberately lacks X" and "a fallback that has it"; real fonts that fit are
/// 0.6 - 2 MB each and come with licences, while this is 60 lines, exact, and has nothing to redistribute.
///
/// The fonts have the tables a shaper needs to load them (head, hhea, maxp, hmtx, cmap) plus loca and glyf with no
/// outlines: every glyph is empty and 500 units wide. Character k of the covered set maps to glyph k + 1; glyph 0 is
/// "missing". loca/glyf are there for the PDF exporter: Skia on Linux (FreeType) rejects a TrueType font without
/// them, while Skia on Windows and HarfBuzz accept it - found by CI-1.
/// (Shared with Reporting.Text.HarfBuzz.Tests as a linked file.)
/// </summary>
public static class SyntheticFont
{
    public enum CmapFormat { Format4, Format12 }

    /// <param name="marker">Any value: makes otherwise identical fonts different files, hence different identities.</param>
    public static FontFace Create(CmapFormat format, int marker, params (int First, int Last)[] ranges) =>
        new(Build(format, marker, ranges));

    public static byte[] Build(CmapFormat format, int marker, params (int First, int Last)[] ranges)
    {
        var glyphCount = 1 + ranges.Sum(r => r.Last - r.First + 1);
        if (glyphCount > 0xFFFF) throw new ArgumentException("Too many characters for one font.");

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cmap"] = format == CmapFormat.Format12 ? Cmap12(ranges) : Cmap4(ranges),
            ["glyf"] = new byte[4],                    // must exist; no glyph points into it
            ["head"] = Head(marker),
            ["hhea"] = Hhea(),
            ["hmtx"] = Hmtx(glyphCount),
            ["loca"] = new byte[2 * (glyphCount + 1)], // short offsets (head.indexToLocFormat 0), all 0: every glyph empty
            ["maxp"] = Maxp(glyphCount),
        };

        var headerLength = 12 + 16 * tables.Count;
        var font = new List<byte>(new byte[headerLength]);
        var directory = new byte[headerLength];
        U32(directory, 0, 0x00010000);
        U16(directory, 4, (ushort)tables.Count);

        var record = 12;
        foreach (var (tag, data) in tables)
        {
            System.Text.Encoding.ASCII.GetBytes(tag).CopyTo(directory, record);
            U32(directory, record + 8, (uint)font.Count);
            U32(directory, record + 12, (uint)data.Length);
            font.AddRange(data);
            while (font.Count % 4 != 0) font.Add(0);
            record += 16;
        }

        var bytes = font.ToArray();
        directory.CopyTo(bytes, 0);
        return bytes;
    }

    private static byte[] Cmap12((int First, int Last)[] ranges)
    {
        var subtable = new byte[16 + 12 * ranges.Length];
        U16(subtable, 0, 12);
        U32(subtable, 4, (uint)subtable.Length);
        U32(subtable, 12, (uint)ranges.Length);
        var glyph = 1u;
        for (var i = 0; i < ranges.Length; i++)
        {
            U32(subtable, 16 + 12 * i, (uint)ranges[i].First);
            U32(subtable, 20 + 12 * i, (uint)ranges[i].Last);
            U32(subtable, 24 + 12 * i, glyph);
            glyph += (uint)(ranges[i].Last - ranges[i].First + 1);
        }

        return WithHeader(subtable, platform: 3, encoding: 10);
    }

    private static byte[] Cmap4((int First, int Last)[] ranges)
    {
        if (ranges.Any(r => r.Last > 0xFFFE)) throw new ArgumentException("cmap format 4 covers the Basic Multilingual Plane only.");

        var segments = ranges.Length + 1; // + the mandatory 0xFFFF terminator
        var subtable = new byte[16 + 8 * segments];
        U16(subtable, 0, 4);
        U16(subtable, 2, (ushort)subtable.Length);
        U16(subtable, 6, (ushort)(segments * 2));

        int endCodes = 14, startCodes = endCodes + 2 * segments + 2, deltas = startCodes + 2 * segments;
        var glyph = 1;
        for (var i = 0; i < segments; i++)
        {
            var (first, last) = i < ranges.Length ? ranges[i] : (0xFFFF, 0xFFFF);
            U16(subtable, endCodes + 2 * i, (ushort)last);
            U16(subtable, startCodes + 2 * i, (ushort)first);
            U16(subtable, deltas + 2 * i, i < ranges.Length ? (ushort)((glyph - first) & 0xFFFF) : (ushort)1); // terminator -> glyph 0
            glyph += last - first + 1;
        }

        return WithHeader(subtable, platform: 3, encoding: 1);
    }

    private static byte[] WithHeader(byte[] subtable, ushort platform, ushort encoding)
    {
        var cmap = new byte[12 + subtable.Length];
        U16(cmap, 2, 1);
        U16(cmap, 4, platform);
        U16(cmap, 6, encoding);
        U32(cmap, 8, 12);
        subtable.CopyTo(cmap, 12);
        return cmap;
    }

    private static byte[] Head(int marker)
    {
        var head = new byte[54];
        U32(head, 0, 0x00010000);
        U32(head, 4, (uint)marker);   // fontRevision: the only place the marker goes
        U32(head, 12, 0x5F0F3CF5);    // magic number
        U16(head, 18, 1000);          // unitsPerEm
        U16(head, 46, 8);             // lowestRecPPEM
        U16(head, 48, 2);             // fontDirectionHint
        return head;
    }

    private static byte[] Hhea()
    {
        var hhea = new byte[36];
        U32(hhea, 0, 0x00010000);
        U16(hhea, 4, 800);                       // ascender
        U16(hhea, 6, unchecked((ushort)-200));   // descender
        U16(hhea, 10, 500);                      // advanceWidthMax
        U16(hhea, 18, 1);                        // caretSlopeRise
        U16(hhea, 34, 1);                        // numberOfHMetrics: one entry, shared by every glyph
        return hhea;
    }

    private static byte[] Hmtx(int glyphCount)
    {
        var hmtx = new byte[4 + 2 * (glyphCount - 1)];
        U16(hmtx, 0, 500);
        return hmtx;
    }

    private static byte[] Maxp(int glyphCount)
    {
        var maxp = new byte[32];       // version 1.0, the TrueType-outline form; the remaining limits stay 0
        U32(maxp, 0, 0x00010000);
        U16(maxp, 4, (ushort)glyphCount);
        return maxp;
    }

    private static void U16(byte[] target, int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(target.AsSpan(offset), value);

    private static void U32(byte[] target, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(target.AsSpan(offset), value);
}
