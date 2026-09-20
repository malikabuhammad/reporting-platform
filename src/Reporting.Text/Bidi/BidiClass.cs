namespace Reporting.Text.Bidi;

/// <summary>
/// The Unicode Bidi_Class property (UAX #9, table 4). The member names are the property's short
/// aliases, exactly as they appear in the Unicode data files.
/// The numeric values are stored in the generated table (UnicodeBidiData.g.cs) and written by
/// unicode/GenerateBidiData.cs: never renumber without regenerating. A test checks the generated
/// table against DerivedBidiClass.txt by NAME, so a mismatch cannot go unnoticed.
/// </summary>
internal enum BidiClass : byte
{
    // Strong
    L = 0,
    R = 1,
    AL = 2,

    // Weak
    EN = 3,
    ES = 4,
    ET = 5,
    AN = 6,
    CS = 7,
    NSM = 8,
    BN = 9,

    // Neutral
    B = 10,
    S = 11,
    WS = 12,
    ON = 13,

    // Explicit formatting
    LRE = 14,
    LRO = 15,
    RLE = 16,
    RLO = 17,
    PDF = 18,
    LRI = 19,
    RLI = 20,
    FSI = 21,
    PDI = 22,
}
