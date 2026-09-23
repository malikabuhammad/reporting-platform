using System.Collections.Immutable;

namespace Reporting.Text.LineBreaking;

/// <summary>What kind of break opportunity a boundary is.</summary>
public enum LineBreakKind
{
    /// <summary>A line MAY end here (UAX #14 "÷"): a legal place to wrap.</summary>
    Allowed,

    /// <summary>
    /// A line MAY end here (UAX #14 "÷", exactly as legal as <see cref="Allowed"/>), and the character before it is a
    /// U+00AD SOFT HYPHEN (with any combining marks that attach to it, LB9): a CONDITIONAL break. When the break is not taken, SHY is an invisible
    /// format character; when it is taken, the line end may need a visible presentation - a hyphen of some shape, a
    /// hyphen at the start of the next line, a spelling change, or nothing - which depends on language and script
    /// (UAX #14 section 5.4) and which this algorithm does not decide. It is a separate kind so that no consumer can
    /// take it for an ordinary break by accident. Other hyphens (U+002D, U+2010, ...) are visible characters: a break
    /// after them is <see cref="Allowed"/>.
    /// </summary>
    ConditionalHyphen,

    /// <summary>
    /// A line MUST end here (UAX #14 "!"): a hard line break - BK, CR, LF, NL or CR LF - ends immediately before
    /// this index (<see cref="LineBreakOpportunity.HardBreakLength"/> says how long it is), or this is the end of the
    /// text (rule LB3), which is a mandatory break too.
    /// </summary>
    Mandatory,
}

/// <summary>
/// One place where a line may or must end. <see cref="Index"/> is a BOUNDARY between two code units, given as the
/// absolute UTF-16 index, into the original logical string, of the first code unit of the line that starts there.
/// In "ABC DEF" the opportunity after the space has Index 4: "DEF" starts at 4. Never inside a surrogate pair.
/// </summary>
/// <param name="Index">Absolute UTF-16 index into the original string: where the next line starts.</param>
/// <param name="Kind">Allowed, allowed at a soft hyphen (conditional), or mandatory.</param>
/// <param name="HardBreakLength">
/// For a mandatory break caused by a hard line break: the number of UTF-16 code units of that break, i.e. 1 for
/// BK, CR, LF or NL and 2 for CR LF, so that [Index - HardBreakLength, Index) is the break itself. 0 for an allowed or
/// conditional break, and for the end of the text when no hard break ends there.
/// </param>
public readonly record struct LineBreakOpportunity(int Index, LineBreakKind Kind, int HardBreakLength)
{
    /// <summary>True for a mandatory break that a character caused (not merely the end of the text).</summary>
    public bool IsHardBreak => HardBreakLength > 0;
}

/// <summary>
/// The line break opportunities of a range of text, from UAX #14. Immutable and safe to share between threads.
/// The text is not modified, reordered or copied; every index is an absolute UTF-16 index into it.
/// </summary>
public sealed class LineBreakResult
{
    private readonly byte[] _kinds; // per boundary offset: 0 = no opportunity, 1 = allowed or conditional, 2 = mandatory

    internal LineBreakResult(string text, int start, int length, byte[] kinds, ImmutableArray<LineBreakOpportunity> opportunities)
    {
        Text = text;
        Start = start;
        Length = length;
        _kinds = kinds;
        Opportunities = opportunities;
    }

    /// <summary>The original logical text, the same instance that was passed in.</summary>
    public string Text { get; }

    /// <summary>The range that was resolved: [<see cref="Start"/>, <see cref="End"/>). Its start is the start of text (sot) and its end the end of text (eot) to the rules.</summary>
    public int Start { get; }

    public int Length { get; }

    public int End => Start + Length;

    /// <summary>
    /// Every opportunity in the range, in increasing <see cref="LineBreakOpportunity.Index"/> order. There is never one at
    /// <see cref="Start"/> (LB2) and always one at <see cref="End"/> (LB3), so a non-empty range has at least one. Prohibited
    /// boundaries are simply absent.
    /// </summary>
    public ImmutableArray<LineBreakOpportunity> Opportunities { get; }

    /// <summary>True if a line may or must end before the code unit at <paramref name="index"/> (an absolute UTF-16 index in (Start, End]).</summary>
    public bool IsBreakOpportunity(int index) => index > Start && index <= End && _kinds[index - Start] != 0;
}
