namespace Reporting.Text.LineBreaking;

/// <summary>
/// Lookups over the generated Unicode tables (UnicodeLineBreakData.g.cs): the Line_Break property of every code point
/// and the few other properties the UAX #14 rules consult, all from the PINNED Unicode Character Database - not from
/// the .NET runtime, the operating system, ICU or HarfBuzz. Same construction as Bidi/UnicodeBidiData.
/// </summary>
internal static partial class UnicodeLineBreakData
{
    // The flags, as written by unicode/GenerateLineBreakData.cs. Each one is verified by a test against its source file.

    /// <summary>East_Asian_Width is F, W or H: the $EastAsian set of UAX #14 (rules LB19a and LB30).</summary>
    public const byte EastAsian = 1;

    /// <summary>Extended_Pictographic, from emoji-data.txt (rule LB30b).</summary>
    public const byte ExtendedPictographic = 2;

    /// <summary>General_Category Cn: unassigned (rule LB30b).</summary>
    public const byte Unassigned = 4;

    /// <summary>General_Category Mn or Mc (rule LB1: SA resolves to CM for these, AL otherwise).</summary>
    public const byte Mark = 8;

    /// <summary>General_Category Pi (rules LB15a, LB19).</summary>
    public const byte InitialPunctuation = 16;

    /// <summary>General_Category Pf (rules LB15b, LB19).</summary>
    public const byte FinalPunctuation = 32;

    /// <summary>Line_Break of any value in 0..0x10FFFF, including unassigned code points and lone surrogates, as the data file gives it (before LB1).</summary>
    public static LineBreakClass GetClass(int codePoint) => (LineBreakClass)(byte)Lookup(ClassRanges, codePoint);

    /// <summary>The flags above, combined, for any value in 0..0x10FFFF.</summary>
    public static byte GetFlags(int codePoint) => (byte)Lookup(FlagRanges, codePoint);

    private static uint Lookup(uint[] ranges, int codePoint)
    {
        // Binary search for the last range whose start is <= codePoint. The first range starts at 0, so one always exists.
        var key = ((uint)codePoint << 8) | 0xFF;
        int low = 0, high = ranges.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) >>> 1;
            if (ranges[middle] <= key) low = middle;
            else high = middle - 1;
        }

        return ranges[low];
    }
}
