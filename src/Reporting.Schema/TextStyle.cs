namespace Reporting.Schema;

/// <summary>
/// The basic appearance of text. Deliberately small: borders, backgrounds, padding, vertical
/// alignment, wrapping and shared/named styles are added by later tickets when a renderer needs them.
/// </summary>
public sealed record TextStyle
{
    /// <summary>
    /// Font family name, e.g. "Noto Naskh Arabic". Required: the schema has no hidden default font,
    /// because a default would make output depend on whatever the rendering machine has installed.
    /// </summary>
    public required string FontFamily { get; init; }

    /// <summary>Font size in typographic points (1/72 inch). The only length in the schema that is not millimetres.</summary>
    public required double FontSize { get; init; }

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    public Color Color { get; init; } = Color.Black;

    public HorizontalAlignment HorizontalAlignment { get; init; } = HorizontalAlignment.Start;

    public TextDirection Direction { get; init; } = TextDirection.Ltr;
}

/// <summary>
/// Logical alignment: it is resolved against <see cref="TextStyle.Direction"/>.
/// <see cref="Start"/> is the left edge for LTR text and the right edge for RTL text.
/// </summary>
public enum HorizontalAlignment
{
    Start,
    Center,
    End,
}

/// <summary>
/// The base (paragraph) direction of text, i.e. the input to the Unicode BiDi algorithm.
/// It does not reverse anything by itself; mixed Arabic/Latin/digit content is ordered by the
/// BiDi algorithm in the layout engine.
/// </summary>
public enum TextDirection
{
    Ltr,
    Rtl,
}
