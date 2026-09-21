using System.Buffers.Binary;

namespace Reporting.Text.Shaping;

/// <summary>
/// Which Unicode code points a font face can represent, read from the font's own 'cmap' table - the same table a
/// shaper uses to find the nominal glyph of a character. Pure managed code: no native library, no operating
/// system font API, so the answer is the same on every machine.
///
/// "Can represent" means: the character map gives the code point a glyph other than glyph 0 (the "missing glyph").
/// This is decided from the table, never by shaping text and looking for tofu.
///
/// Parsed ONCE per <see cref="FontFace"/> (lazily, thread-safely) into a sorted list of ranges; a query is a binary
/// search over those ranges and allocates nothing.
///
/// Subtable choice follows the same priority as HarfBuzz, so the itemiser and the shaper agree on coverage:
/// Windows UCS-4 (3,10), Unicode full (0,6), (0,4), Windows BMP (3,1), Unicode BMP (0,3) (0,2) (0,1) (0,0),
/// and only then Windows Symbol (3,0), which is read as it is, without the F000 remapping symbol fonts expect.
/// Formats 0, 4, 6, 12 and 13 are read. Format 14 (variation sequences) adds no base characters and is ignored.
/// A font that cannot be parsed has no coverage; loading it for shaping is where it is reported as unusable.
/// </summary>
internal sealed class FontCoverage
{
    public static readonly FontCoverage Empty = new([], []);

    private readonly int[] _starts;
    private readonly int[] _ends; // inclusive

    private FontCoverage(int[] starts, int[] ends)
    {
        _starts = starts;
        _ends = ends;
    }

    public int RangeCount => _starts.Length;

    public bool Contains(int codePoint)
    {
        int low = 0, high = _starts.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            if (codePoint < _starts[middle]) high = middle - 1;
            else if (codePoint > _ends[middle]) low = middle + 1;
            else return true;
        }

        return false;
    }

    public static FontCoverage Read(ReadOnlySpan<byte> font, int faceIndex)
    {
        try
        {
            var covered = new List<(int Start, int End)>();
            var cmap = FindTable(font, faceIndex, "cmap"u8);
            if (cmap.IsEmpty) return Empty;

            var subtable = ChooseSubtable(cmap);
            if (subtable.IsEmpty) return Empty;

            switch (U16(subtable, 0))
            {
                case 0: ReadFormat0(subtable, covered); break;
                case 4: ReadFormat4(subtable, covered); break;
                case 6: ReadFormat6(subtable, covered); break;
                case 12: ReadGroups(subtable, covered, sameGlyphForWholeGroup: false); break;
                case 13: ReadGroups(subtable, covered, sameGlyphForWholeGroup: true); break;
                default: return Empty;
            }

            return Build(covered);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return Empty; // truncated or malformed font data
        }
    }

    // ------------------------------------------------------------------ sfnt container

    private static ReadOnlySpan<byte> FindTable(ReadOnlySpan<byte> font, int faceIndex, ReadOnlySpan<byte> tag)
    {
        var directory = 0;
        if (font[..4].SequenceEqual("ttcf"u8))
        {
            var faces = (int)U32(font, 8);
            if (faceIndex >= faces) return default;
            directory = (int)U32(font, 12 + 4 * faceIndex);
        }
        else if (faceIndex != 0)
        {
            return default;
        }

        var tables = U16(font, directory + 4);
        for (var i = 0; i < tables; i++)
        {
            var record = directory + 12 + 16 * i;
            if (font.Slice(record, 4).SequenceEqual(tag))
            {
                return font.Slice((int)U32(font, record + 8), (int)U32(font, record + 12));
            }
        }

        return default;
    }

    private static ReadOnlySpan<byte> ChooseSubtable(ReadOnlySpan<byte> cmap)
    {
        ReadOnlySpan<(int Platform, int Encoding)> priority =
            [(3, 10), (0, 6), (0, 4), (3, 1), (0, 3), (0, 2), (0, 1), (0, 0), (3, 0)];

        var count = U16(cmap, 2);
        foreach (var (platform, encoding) in priority)
        {
            for (var i = 0; i < count; i++)
            {
                var record = 4 + 8 * i;
                if (U16(cmap, record) == platform && U16(cmap, record + 2) == encoding)
                {
                    return cmap[(int)U32(cmap, record + 4)..];
                }
            }
        }

        return default;
    }

    // ------------------------------------------------------------------ subtable formats

    private static void ReadFormat0(ReadOnlySpan<byte> t, List<(int, int)> covered)
    {
        for (var c = 0; c < 256; c++)
        {
            if (t[6 + c] != 0) covered.Add((c, c));
        }
    }

    private static void ReadFormat4(ReadOnlySpan<byte> t, List<(int, int)> covered)
    {
        var segments = U16(t, 6) / 2;
        var endCodes = 14;
        var startCodes = endCodes + 2 * segments + 2;
        var deltas = startCodes + 2 * segments;
        var rangeOffsets = deltas + 2 * segments;

        for (var s = 0; s < segments; s++)
        {
            int start = U16(t, startCodes + 2 * s), end = U16(t, endCodes + 2 * s);
            int delta = U16(t, deltas + 2 * s), rangeOffset = U16(t, rangeOffsets + 2 * s);
            if (start > end) continue;

            if (rangeOffset == 0)
            {
                // glyph = (c + delta) mod 65536; exactly one character of the segment can map to glyph 0.
                var zero = (0x10000 - delta) & 0xFFFF;
                if (zero >= start && zero <= end)
                {
                    if (zero > start) covered.Add((start, zero - 1));
                    if (zero < end) covered.Add((zero + 1, end));
                }
                else
                {
                    covered.Add((start, end));
                }

                continue;
            }

            for (var c = start; c <= end && c != 0xFFFF; c++)
            {
                var address = rangeOffsets + 2 * s + rangeOffset + 2 * (c - start);
                if (address + 2 > t.Length) break;
                var value = U16(t, address);
                if (value != 0 && ((value + delta) & 0xFFFF) != 0) covered.Add((c, c)); // 0 in the array means "missing", whatever the delta
            }
        }
    }

    private static void ReadFormat6(ReadOnlySpan<byte> t, List<(int, int)> covered)
    {
        int first = U16(t, 6), count = U16(t, 8);
        for (var i = 0; i < count; i++)
        {
            if (U16(t, 10 + 2 * i) != 0) covered.Add((first + i, first + i));
        }
    }

    private static void ReadGroups(ReadOnlySpan<byte> t, List<(int, int)> covered, bool sameGlyphForWholeGroup)
    {
        var groups = (int)U32(t, 12);
        for (var g = 0; g < groups; g++)
        {
            var record = 16 + 12 * g;
            long start = U32(t, record), end = U32(t, record + 4), glyph = U32(t, record + 8);
            if (start > end || end > 0x10FFFF) continue;

            if (sameGlyphForWholeGroup)
            {
                if (glyph != 0) covered.Add(((int)start, (int)end));
            }
            else if (glyph == 0)
            {
                if (end > start) covered.Add(((int)start + 1, (int)end)); // only the first character maps to glyph 0
            }
            else
            {
                covered.Add(((int)start, (int)end));
            }
        }
    }

    private static FontCoverage Build(List<(int Start, int End)> covered)
    {
        covered.Sort();
        var starts = new List<int>();
        var ends = new List<int>();
        foreach (var (start, end) in covered)
        {
            if (ends.Count > 0 && start <= ends[^1] + 1)
            {
                ends[^1] = Math.Max(ends[^1], end);
            }
            else
            {
                starts.Add(start);
                ends.Add(end);
            }
        }

        return new FontCoverage([.. starts], [.. ends]);
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));

    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
}
