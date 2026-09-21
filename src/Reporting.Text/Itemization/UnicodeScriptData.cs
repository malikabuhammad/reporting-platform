namespace Reporting.Text.Itemization;

/// <summary>How a character takes part in itemisation. Derived from General_Category by unicode/GenerateScriptData.cs.</summary>
internal enum ItemizationClass : byte
{
    /// <summary>An ordinary character: it has its own script and needs a glyph.</summary>
    Other = 0,

    /// <summary>A combining mark (Mn, Mc, Me). It belongs to the character before it: same script, same font, always.</summary>
    Mark = 1,

    /// <summary>
    /// A character that needs no glyph of its own (Cf, Cc, Zl, Zp: joiners, directional marks, soft hyphen, controls,
    /// line and paragraph separators). It never causes a font change. This is a General_Category based approximation
    /// of Default_Ignorable_Code_Point, chosen so that one more Unicode data file is not needed.
    /// </summary>
    Transparent = 2,
}

/// <summary>
/// Lookups over the generated Unicode tables (UnicodeScriptData.g.cs): the Script property and the itemisation
/// class of every code point, from the PINNED Unicode Character Database - not from the .NET runtime, the operating
/// system, ICU or HarfBuzz. Same construction as Bidi/UnicodeBidiData.
/// </summary>
internal static partial class UnicodeScriptData
{
    /// <summary>Script id of any value in 0..0x10FFFF. Unassigned code points are <see cref="Unknown"/>.</summary>
    public static byte GetScript(int codePoint) => (byte)Lookup(ScriptRanges, codePoint);

    public static ItemizationClass GetClass(int codePoint) => (ItemizationClass)(byte)Lookup(ClassRanges, codePoint);

    /// <summary>The ISO 15924 code ("Arab", "Latn", "Zyyy", ...) of a script id: the form HarfBuzz and OpenType expect.</summary>
    public static string GetCode(byte script) => Codes[script];

    public static int ScriptCount => Codes.Length;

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
