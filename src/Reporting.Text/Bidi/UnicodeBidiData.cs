namespace Reporting.Text.Bidi;

/// <summary>
/// Lookups over the generated Unicode tables (UnicodeBidiData.g.cs). Nothing here consults the .NET
/// runtime's or the operating system's Unicode data, so results are identical on every platform and
/// do not change when the runtime is upgraded.
/// </summary>
internal static partial class UnicodeBidiData
{
    /// <summary>Bidi_Class of any value in 0..0x10FFFF, including unassigned code points and lone surrogates.</summary>
    public static BidiClass GetBidiClass(int codePoint)
    {
        // Binary search for the last range whose start is <= codePoint. The first range starts at 0, so one always exists.
        var ranges = ClassRanges;
        var key = ((uint)codePoint << 8) | 0xFF;
        int low = 0, high = ranges.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) >>> 1;
            if (ranges[middle] <= key) low = middle;
            else high = middle - 1;
        }

        return (BidiClass)(byte)ranges[low];
    }

    /// <summary>Bidi_Paired_Bracket and its type. False for every character that is not a paired bracket.</summary>
    public static bool TryGetPairedBracket(int codePoint, out int pairedCodePoint, out bool isOpening)
    {
        var index = Array.BinarySearch(BracketCodePoints, codePoint);
        if (index < 0)
        {
            pairedCodePoint = 0;
            isOpening = false;
            return false;
        }

        pairedCodePoint = BracketPairs[index];
        isOpening = BracketIsOpening[index];
        return true;
    }

    /// <summary>
    /// UAX #9 BD16: brackets are matched by canonical equivalence. The only paired brackets with a canonical
    /// decomposition are U+2329 and U+232A (to U+3008 and U+3009). They are mapped here rather than through
    /// string normalisation, which would make results depend on the platform's ICU/NLS data. A test verifies,
    /// against the runtime's normaliser, that no other bracket in the table needs this.
    /// </summary>
    public static int CanonicalBracket(int codePoint) => codePoint switch
    {
        0x2329 => 0x3008, // LEFT-POINTING ANGLE BRACKET  -> LEFT ANGLE BRACKET
        0x232A => 0x3009, // RIGHT-POINTING ANGLE BRACKET -> RIGHT ANGLE BRACKET
        _ => codePoint,
    };

    // Exposed for the table-verification tests only.
    internal static int BracketCount => BracketCodePoints.Length;

    internal static int BracketCodePointAt(int index) => BracketCodePoints[index];
}
