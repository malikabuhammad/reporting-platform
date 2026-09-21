using System.Collections.Immutable;

namespace Reporting.Rendering;

/// <summary>
/// The output of the engine: final physical pages of drawing commands. Layout and pagination produce it ONCE;
/// every exporter, viewer and printer consumes the same instance, which is why they cannot disagree.
///
/// It is FINAL. It contains no report definition, no data, no expressions, no unresolved placeholders, no layout
/// intent, no shaping results and nothing from any rendering, font or PDF library. A consumer draws what is
/// here and decides nothing.
///
/// It is IMMUTABLE, completely: pages, command lists, glyph arrays and every value in them are fixed at
/// construction, and the collections handed in are copied. One instance can therefore be cached, shared, and
/// exported to several formats from several threads at the same time without locks.
///
/// It is an IN-MEMORY ENGINE CONTRACT, not a file format. Unlike ReportDefinition it has no schema version and no
/// serializer, and it may change shape between engine versions. (A wire format for a remote viewer is a future,
/// separate decision.)
/// </summary>
public sealed class RenderedDocument
{
    /// <param name="pages">Copied. May be empty: a report that produced no pages is a valid result; what to do with it is the consumer's policy.</param>
    public RenderedDocument(IEnumerable<RenderedPage> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        Pages = [.. pages];
        if (Pages.Contains(null!)) throw new ArgumentException("A document cannot contain a null page.", nameof(pages));

        FontResources =
        [
            .. Pages.SelectMany(p => p.Commands).OfType<DrawGlyphRun>().Select(r => r.Font).Distinct()
                .OrderBy(f => f.ContentHash, StringComparer.Ordinal).ThenBy(f => f.FaceIndex),
        ];
    }

    public ImmutableArray<RenderedPage> Pages { get; }

    /// <summary>
    /// Every font the document's glyph runs refer to, each once, in a stable order. An exporter resolves exactly
    /// these - no more, no fewer - and verifies each with <see cref="FontResourceId.Matches"/>.
    /// The document holds identities only; it does not contain font bytes (see ADR-011, open question).
    /// </summary>
    public ImmutableArray<FontResourceId> FontResources { get; }
}

/// <summary>One final physical page: its size and what is drawn on it, in paint order. Immutable.</summary>
public sealed class RenderedPage
{
    /// <param name="width">Points. Must be finite and greater than zero.</param>
    /// <param name="height">Points. Must be finite and greater than zero.</param>
    /// <param name="commands">Copied. Painted in order: later commands draw over earlier ones.</param>
    public RenderedPage(double width, double height, IEnumerable<RenderCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        Width = Guard.Positive(width, nameof(width));
        Height = Guard.Positive(height, nameof(height));
        Commands = [.. commands];
        if (Commands.Contains(null!)) throw new ArgumentException("A page cannot contain a null command.", nameof(commands));
    }

    /// <summary>Points.</summary>
    public double Width { get; }

    /// <summary>Points.</summary>
    public double Height { get; }

    public ImmutableArray<RenderCommand> Commands { get; }
}
