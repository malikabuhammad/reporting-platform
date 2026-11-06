using System.Collections.Immutable;
using Reporting.Text.Shaping;

namespace Reporting.Engine;

/// <summary>
/// One entry of the host's font set: the exact fonts, in order of preference (primary first, then explicit fallbacks),
/// that render the schema's (family, bold, italic). The schema names fonts; it never contains bytes - the host maps the
/// names to <see cref="FontFace"/>s it trusts. No OS font lookup, no implicit fallback, no synthetic bold or italic.
/// </summary>
/// <param name="Family">The schema's <c>fontFamily</c>, compared exactly (ordinal, case-sensitive).</param>
public sealed record FontMapping(string Family, bool Bold, bool Italic, ImmutableArray<FontFace> Fonts);

/// <summary>
/// What the host supplies to render reports: the shaper and the font set, and the language to shape with. Nothing
/// else - no data, storage, user, tenant or service container. Immutable.
/// </summary>
public sealed class ReportRenderContext
{
    private readonly Dictionary<(string Family, bool Bold, bool Italic), ImmutableArray<FontFace>> _fonts = [];

    /// <param name="shaper">Shapes text. Not owned: the host disposes it.</param>
    /// <param name="fonts">
    /// The font set: one mapping per (family, bold, italic) the host supports. A style that asks for anything else is
    /// an error when rendering - never silently replaced.
    /// </param>
    /// <param name="language">
    /// BCP 47 language for shaping. The schema has no language property yet, so one value applies to all text; "und"
    /// (undetermined) by default. Never taken from the process culture.
    /// </param>
    public ReportRenderContext(ITextShaper shaper, IEnumerable<FontMapping> fonts, string language = "und")
    {
        ArgumentNullException.ThrowIfNull(shaper);
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        foreach (var mapping in fonts)
        {
            ArgumentNullException.ThrowIfNull(mapping, nameof(fonts));
            ArgumentException.ThrowIfNullOrWhiteSpace(mapping.Family, nameof(fonts));
            if (mapping.Fonts.IsDefaultOrEmpty || mapping.Fonts.Contains(null!))
            {
                throw new ArgumentException($"The font mapping for '{mapping.Family}' has no fonts. List at least the primary font.", nameof(fonts));
            }

            if (!_fonts.TryAdd((mapping.Family, mapping.Bold, mapping.Italic), mapping.Fonts))
            {
                throw new ArgumentException($"The font set maps '{mapping.Family}' (bold: {mapping.Bold}, italic: {mapping.Italic}) twice.", nameof(fonts));
            }
        }

        Shaper = shaper;
        Language = language;
    }

    public ITextShaper Shaper { get; }

    public string Language { get; }

    internal bool TryGetFonts(string family, bool bold, bool italic, out ImmutableArray<FontFace> fonts) =>
        _fonts.TryGetValue((family, bold, italic), out fonts);
}
