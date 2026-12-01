using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Reporting.Text.Itemization;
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
///
/// VALIDATED WHEN IT IS BUILT: everything the engine will later take from the context is checked here, by the same
/// rules the layers below apply - each mapping becomes the <see cref="ItemizationContext"/> layout will use (its rules
/// for the language and the number of fallback fonts), and every font is loaded once by this shaper. A configuration
/// the pipeline would reject is therefore an <see cref="ArgumentException"/> from this constructor, never a failure
/// in the middle of <see cref="ReportEngine.Render"/>, which reports only problems of the report itself.
/// </summary>
public sealed class ReportRenderContext
{
    private readonly Dictionary<(string Family, bool Bold, bool Italic), ItemizationContext> _fonts = [];

    /// <param name="shaper">Shapes text. Not owned: the host disposes it. Every mapped font is loaded by it here.</param>
    /// <param name="fonts">
    /// The font set: one mapping per (family, bold, italic) the host supports. A style that asks for anything else is
    /// an error when rendering - never silently replaced. Each font must be usable by <paramref name="shaper"/>.
    /// </param>
    /// <param name="language">
    /// BCP 47 language for shaping. The schema has no language property yet, so one value applies to all text; "und"
    /// (undetermined) by default. Never taken from the process culture. Checked with each font mapping, by
    /// itemisation's rule; with no mapping there is no text to shape, so nothing uses it.
    /// </param>
    /// <exception cref="ArgumentException">A mapping is empty, duplicated or has more fallback fonts than itemisation supports, a font cannot be loaded by the shaper, or the language is not a BCP 47 tag.</exception>
    public ReportRenderContext(ITextShaper shaper, IEnumerable<FontMapping> fonts, string language = "und")
    {
        ArgumentNullException.ThrowIfNull(shaper);
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        var loaded = new HashSet<FontFace>();
        foreach (var mapping in fonts)
        {
            ArgumentNullException.ThrowIfNull(mapping, nameof(fonts));
            ArgumentException.ThrowIfNullOrWhiteSpace(mapping.Family, nameof(fonts));
            if (mapping.Fonts.IsDefaultOrEmpty || mapping.Fonts.Contains(null!))
            {
                throw new ArgumentException($"The font mapping for '{mapping.Family}' has no fonts. List at least the primary font.", nameof(fonts));
            }

            var key = (mapping.Family, mapping.Bold, mapping.Italic);
            if (_fonts.ContainsKey(key))
            {
                throw new ArgumentException($"The font set maps '{mapping.Family}' (bold: {mapping.Bold}, italic: {mapping.Italic}) twice.", nameof(fonts));
            }

            _fonts.Add(key, Itemization(mapping, language));
            foreach (var face in mapping.Fonts)
            {
                if (loaded.Add(face)) Load(shaper, face, mapping);
            }
        }

        Shaper = shaper;
        Language = language;
    }

    public ITextShaper Shaper { get; }

    public string Language { get; }

    /// <summary>The fonts and language of one style, already validated - the object layout itemises with.</summary>
    internal bool TryGetItemization(string family, bool bold, bool italic, [NotNullWhen(true)] out ItemizationContext? itemization) =>
        _fonts.TryGetValue((family, bold, italic), out itemization);

    /// <summary>Itemisation's own rules (language tag, at most <see cref="TextItemizer.MaxFonts"/> fonts) - applied once, here, instead of at every text component.</summary>
    private static ItemizationContext Itemization(FontMapping mapping, string language)
    {
        try
        {
            return new ItemizationContext(mapping.Fonts, language);
        }
        catch (ArgumentException e) when (e.ParamName == "language")
        {
            throw new ArgumentException(e.Message, nameof(language), e);
        }
        catch (ArgumentException e)
        {
            throw new ArgumentException($"The font mapping for {Describe(mapping)} cannot be used: {e.Message}", FontsParameter, e);
        }
    }

    /// <summary>The shaper loads the font now (it caches it for rendering); a file it cannot use fails here, named, instead of inside layout.</summary>
    private static void Load(ITextShaper shaper, FontFace face, FontMapping mapping)
    {
        try
        {
            shaper.GetFontMetrics(face);
        }
        catch (ArgumentException e)
        {
            throw new ArgumentException($"The font mapping for {Describe(mapping)} lists {face.Id}, which the shaper cannot load: {e.Message}", FontsParameter, e);
        }
    }

    private const string FontsParameter = "fonts";

    private static string Describe(FontMapping mapping) => $"'{mapping.Family}' (bold: {mapping.Bold}, italic: {mapping.Italic})";
}
