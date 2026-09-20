using Reporting.Text.Bidi;

namespace Reporting.Text.Shaping;

/// <summary>The direction in which ONE run is shaped. A run has exactly one direction; mixed text is several runs.</summary>
public enum RunDirection
{
    LeftToRight,
    RightToLeft,
}

/// <summary>
/// Everything a shaper needs to shape one homogeneous run: one direction, one font, one script.
///
/// The text is always the ORIGINAL LOGICAL string, untouched. <see cref="Start"/> and <see cref="Length"/>
/// are UTF-16 indices into it - the same convention as <see cref="BidiRun"/>. Callers never reverse,
/// reorder or copy text for a right-to-left run; they pass the logical range and say RightToLeft.
/// The characters around the range are visible to the shaper as context (Arabic joining across the
/// boundaries of a run depends on it), which is why the whole string is passed, not a substring.
/// </summary>
public readonly record struct ShapingRequest
{
    /// <summary>The whole logical text. Only [Start, Start + Length) is shaped; the rest is context.</summary>
    public required string Text { get; init; }

    /// <summary>UTF-16 index of the first code unit of the run. Must not point into the middle of a surrogate pair.</summary>
    public required int Start { get; init; }

    /// <summary>Number of UTF-16 code units in the run. Must not end in the middle of a surrogate pair.</summary>
    public required int Length { get; init; }

    /// <summary>Explicit, always. It comes from BiDi resolution (<see cref="BidiRun.IsRightToLeft"/>), never from guessing.</summary>
    public required RunDirection Direction { get; init; }

    public required FontFace Font { get; init; }

    /// <summary>
    /// Font size in typographic POINTS (1/72 inch), as in the report schema (ADR-009). It does not change which
    /// glyphs are chosen or their design-unit advances; it is the scale that turns design units into points
    /// (see <see cref="ShapedRun.Scale"/>). No DPI or pixel size is involved anywhere in shaping.
    /// </summary>
    public required double FontSize { get; init; }

    /// <summary>
    /// ISO 15924 script tag, e.g. "Arab", "Latn". It selects the shaping engine and the font's script-specific
    /// features: WITHOUT the right script, Arabic is not joined at all. Null means "let the shaper infer it from
    /// the first character of the run that has a specific script" - the single property a shaper is allowed to
    /// infer. It exists so that text can be shaped before script itemisation is built; once itemisation exists
    /// it supplies this value. The script actually used is reported in <see cref="ShapedRun.Script"/>.
    /// </summary>
    public string? Script { get; init; }

    /// <summary>
    /// BCP 47 language tag, e.g. "ar", "ur", "en". It selects language-specific glyph forms in fonts that have them
    /// (Urdu and Sindhi digits differ from Persian ones, for example). Null means "und" (undetermined): the font's
    /// default forms. It is NEVER taken from the process culture, the environment or the operating system.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>The request for one BiDi run: same text, same range, direction from the run's level.</summary>
    public static ShapingRequest ForRun(string text, BidiRun run, FontFace font, double fontSize, string? script = null, string? language = null) => new()
    {
        Text = text,
        Start = run.Start,
        Length = run.Length,
        Direction = run.IsRightToLeft ? RunDirection.RightToLeft : RunDirection.LeftToRight,
        Font = font,
        FontSize = fontSize,
        Script = script,
        Language = language,
    };

    /// <summary>Throws if the request cannot be shaped. Shapers call this first so that every implementation rejects the same input.</summary>
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Text, nameof(Text));
        ArgumentNullException.ThrowIfNull(Font, nameof(Font));
        ArgumentOutOfRangeException.ThrowIfNegative(Start, nameof(Start));
        ArgumentOutOfRangeException.ThrowIfNegative(Length, nameof(Length));
        if (Length > Text.Length - Start) throw new ArgumentOutOfRangeException(nameof(Length), "The run extends beyond the text.");
        if (!Enum.IsDefined(Direction)) throw new ArgumentOutOfRangeException(nameof(Direction));
        if (!(FontSize > 0) || !double.IsFinite(FontSize)) throw new ArgumentOutOfRangeException(nameof(FontSize), "Font size must be a positive, finite number of points.");

        if (SplitsSurrogatePair(Start) || SplitsSurrogatePair(Start + Length))
        {
            throw new ArgumentException("The run starts or ends in the middle of a surrogate pair. Runs are made of whole characters.", nameof(Start));
        }

        if (Script is not null && (Script.Length != 4 || !Script.All(char.IsAsciiLetter)))
        {
            throw new ArgumentException($"'{Script}' is not an ISO 15924 script tag (four letters, e.g. \"Arab\").", nameof(Script));
        }

        if (Language is not null && (Language.Length == 0 || !Language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
        {
            throw new ArgumentException($"'{Language}' is not a BCP 47 language tag (e.g. \"ar\", \"en-GB\").", nameof(Language));
        }
    }

    private bool SplitsSurrogatePair(int index) =>
        index > 0 && index < Text.Length && char.IsLowSurrogate(Text[index]) && char.IsHighSurrogate(Text[index - 1]);
}
