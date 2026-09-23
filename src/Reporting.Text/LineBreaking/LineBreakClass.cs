namespace Reporting.Text.LineBreaking;

/// <summary>
/// The Unicode Line_Break property (UAX #14, table 1). The member names are the property's short aliases, exactly as
/// they appear in the Unicode data files, in alphabetical order. The numeric values are stored in the generated table
/// (UnicodeLineBreakData.g.cs) and written by unicode/GenerateLineBreakData.cs: never renumber without regenerating.
/// A test checks the generated table against DerivedLineBreak.txt by NAME, so a mismatch cannot go unnoticed.
/// </summary>
internal enum LineBreakClass : byte
{
    AI,  // Ambiguous (Alphabetic or Ideograph)   -> AL by LB1
    AK,  // Aksara
    AL,  // Alphabetic
    AP,  // Aksara Pre-Base
    AS,  // Aksara Start
    B2,  // Break Opportunity Before and After
    BA,  // Break After
    BB,  // Break Before
    BK,  // Mandatory Break
    CB,  // Contingent Break Opportunity
    CJ,  // Conditional Japanese Starter          -> NS by LB1
    CL,  // Close Punctuation
    CM,  // Combining Mark
    CP,  // Close Parenthesis
    CR,  // Carriage Return
    EB,  // Emoji Base
    EM,  // Emoji Modifier
    EX,  // Exclamation/Interrogation
    GL,  // Non-breaking ("Glue")
    H2,  // Hangul LV Syllable
    H3,  // Hangul LVT Syllable
    HH,  // Unambiguous Hyphen (new in Unicode 17; U+00AD SOFT HYPHEN joined it in Unicode 18)
    HL,  // Hebrew Letter
    HY,  // Hyphen (U+002D HYPHEN-MINUS)
    ID,  // Ideographic
    IN,  // Inseparable
    IS,  // Infix Numeric Separator
    JL,  // Hangul L Jamo
    JT,  // Hangul T Jamo
    JV,  // Hangul V Jamo
    LF,  // Line Feed
    NL,  // Next Line
    NS,  // Nonstarter
    NU,  // Numeric
    OP,  // Open Punctuation
    PO,  // Postfix Numeric
    PR,  // Prefix Numeric
    QU,  // Quotation
    RI,  // Regional Indicator
    SA,  // Complex Context Dependent (South East Asian) -> CM or AL by LB1
    SG,  // Surrogate                              -> AL by LB1
    SP,  // Space
    SY,  // Symbols Allowing Break After
    VF,  // Virama Final
    VI,  // Virama
    WJ,  // Word Joiner
    XX,  // Unknown                                -> AL by LB1
    ZW,  // Zero Width Space
    ZWJ, // Zero Width Joiner
}
