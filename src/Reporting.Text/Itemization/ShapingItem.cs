using Reporting.Text.Shaping;

namespace Reporting.Text.Itemization;

/// <summary>
/// A range of text that can be handed to the shaper in ONE call: one direction, one script, one language and one
/// exact font face. This is the unit the shaping stage works on.
///
/// It is NOT a <see cref="Bidi.BidiRun"/>. A BidiRun is a logical range with one resolved direction and nothing
/// more; it may mix scripts and may contain characters its font lacks. Itemisation splits a BidiRun into one or
/// more ShapingItems. Every item lies inside its BidiRun and inherits its direction.
///
/// The item carries no glyphs - nothing has been shaped - and no text of its own: <see cref="Text"/> is the
/// original logical string and [<see cref="Start"/>, <see cref="End"/>) are absolute UTF-16 indices into it,
/// exactly as in BidiRun, ShapingRequest and ShapedRun. Text is never copied, reordered or reversed.
/// </summary>
public sealed record ShapingItem
{
    public ShapingItem(string text, int start, int length, RunDirection direction, string script, string language, FontFace font)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        ArgumentException.ThrowIfNullOrEmpty(script);
        ArgumentException.ThrowIfNullOrEmpty(language);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length); // an item always contains text
        if (length > text.Length - start) throw new ArgumentOutOfRangeException(nameof(length), "The item extends beyond the text.");
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (SplitsSurrogatePair(text, start) || SplitsSurrogatePair(text, start + length))
        {
            throw new ArgumentException("A shaping item cannot start or end in the middle of a surrogate pair.", nameof(start));
        }

        Text = text;
        Start = start;
        Length = length;
        Direction = direction;
        Script = script;
        Language = language;
        Font = font;
    }

    /// <summary>The original logical text. Shared, never copied.</summary>
    public string Text { get; }

    /// <summary>Absolute UTF-16 index into <see cref="Text"/>.</summary>
    public int Start { get; }

    /// <summary>Number of UTF-16 code units. Always greater than zero.</summary>
    public int Length { get; }

    public int End => Start + Length;

    /// <summary>Inherited from the BidiRun. Itemisation never changes or decides direction.</summary>
    public RunDirection Direction { get; }

    /// <summary>ISO 15924 code ("Arab", "Latn", ...). Always explicit: resolved from pinned Unicode data, not inferred by the shaper.</summary>
    public string Script { get; }

    /// <summary>BCP 47 tag. Always explicit: the caller's, or "und". Never the process culture, never guessed from the text.</summary>
    public string Language { get; }

    /// <summary>The exact face that will shape this range - chosen from the caller's ordered font list, by character coverage.</summary>
    public FontFace Font { get; }

    /// <summary>The request that shapes exactly this item. Size is the only thing itemisation does not know.</summary>
    public ShapingRequest ToShapingRequest(double fontSize) => new()
    {
        Text = Text,
        Start = Start,
        Length = Length,
        Direction = Direction,
        Font = Font,
        FontSize = fontSize,
        Script = Script,
        Language = Language,
    };

    private static bool SplitsSurrogatePair(string text, int index) =>
        index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);
}
