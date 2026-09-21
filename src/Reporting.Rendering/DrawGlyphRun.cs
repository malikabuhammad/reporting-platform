using System.Collections.Immutable;

namespace Reporting.Rendering;

/// <summary>
/// Reading direction of the text a glyph run came from. INFORMATION ONLY - for text extraction, accessibility,
/// viewer selection and debugging. It is never permission to reorder, mirror or reshape anything: the glyphs
/// of a run are already in their final places whichever value this has.
/// </summary>
public enum GlyphRunDirection
{
    LeftToRight,
    RightToLeft,
}

/// <summary>
/// One glyph at its FINAL position.
/// </summary>
/// <param name="GlyphId">Index of the glyph in the run's font (0..65535; 0 is the font's "missing glyph"). Meaningless in any other font.</param>
/// <param name="X">Horizontal position of the glyph's origin, in points, relative to the run's origin. Advances, kerning and GPOS offsets are already applied.</param>
/// <param name="Y">Vertical position of the glyph's origin, in points, relative to the run's origin, Y DOWN. 0 = on the baseline; a raised mark has a negative Y.</param>
/// <param name="Cluster">ABSOLUTE UTF-16 index, into <see cref="DrawGlyphRun.SourceText"/>, of the first code unit of the cluster this glyph belongs to. Not a glyph index, not run-relative, not a code point count, not an index into any visual string.</param>
public readonly record struct RenderedGlyph(int GlyphId, double X, double Y, int Cluster);

/// <summary>
/// Text that is completely finished: it has been through BiDi resolution, itemisation, shaping and layout.
/// What remains is to paint glyph ids at given places with a given font. An exporter MUST NOT shape, reorder,
/// mirror, re-measure, re-space, kern, justify or re-break it, and needs no text library to draw it.
///
/// POSITIONS ARE FINAL. The run has an origin on the page (the start of its baseline) and each glyph has a
/// position relative to that origin; the place to draw glyph i is exactly
///     (<see cref="OriginX"/> + Glyphs[i].X,  <see cref="OriginY"/> + Glyphs[i].Y)      points, Y down.
/// That single addition is all a consumer computes. There are no advances and no offsets to accumulate:
/// accumulation is where PDF, viewer and print would drift apart, so layout does it once for everybody.
/// (Relative to the origin rather than absolute, because that is precisely what PDF text matrices, canvas
/// text blobs and printers consume, and it lets layout move a finished run without rewriting its glyphs.)
///
/// GLYPH ORDER is paint order and carries no meaning; producers emit visual order, left to right.
///
/// THE SOURCE TEXT IS AUTHORITATIVE. Glyph ids are not characters: a medial Arabic letter, a ligature or a mark
/// has no Unicode value of its own. Searchable and copyable PDF, accessibility, viewer selection and find all
/// need the characters, so the run refers to them:
///     <see cref="SourceText"/>                       the ORIGINAL LOGICAL string, untouched and never reordered
///     [<see cref="SourceStart"/>, <see cref="SourceEnd"/>)   the UTF-16 range of it that this run draws
///     Glyphs[i].Cluster                              which characters each glyph stands for
/// OWNERSHIP: <see cref="SourceText"/> is a REFERENCE to the paragraph's string, shared by every run cut from that
/// paragraph (all lines, all directional runs). Strings are immutable, so sharing is safe and costs one pointer
/// per run: nothing is copied, however long the text. This is also what keeps cluster values meaningful - an
/// absolute index needs the string it indexes. No visual-order string exists anywhere in the model.
/// The logical order of the runs of a line is recovered by sorting them by <see cref="SourceStart"/>.
///
/// CLUSTERS keep exactly the contract of the shaping stage: absolute UTF-16 indices into the original logical
/// string, SourceStart &lt;= Cluster &lt; SourceEnd, never on the low half of a surrogate pair, monotonic
/// (non-decreasing for LeftToRight, non-increasing for RightToLeft). A multi-character cluster - ligature, base
/// with marks, surrogate pair - is named by the index of its first code unit. The constructor verifies all of it.
/// </summary>
public sealed class DrawGlyphRun : RenderCommand
{
    /// <summary>Glyph ids are 16-bit in TrueType, OpenType and PDF CID fonts.</summary>
    public const int MaxGlyphId = 0xFFFF;

    private readonly ImmutableArray<RenderedGlyph> _glyphs;

    /// <param name="glyphs">Copied: the run owns its glyphs and nothing the caller does afterwards can change them.</param>
    public DrawGlyphRun(
        FontResourceId font,
        double fontSize,
        double originX,
        double originY,
        RenderColor color,
        GlyphRunDirection direction,
        string sourceText,
        int sourceStart,
        int sourceLength,
        double advanceWidth,
        ReadOnlySpan<RenderedGlyph> glyphs)
    {
        if (!font.IsValid) throw new ArgumentException("A glyph run needs the identity of the font its glyph ids belong to; default(FontResourceId) identifies nothing.", nameof(font));
        ArgumentNullException.ThrowIfNull(sourceText);
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));

        ArgumentOutOfRangeException.ThrowIfNegative(sourceStart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceLength);
        if (sourceLength > sourceText.Length - sourceStart) throw new ArgumentOutOfRangeException(nameof(sourceLength), "The source range extends beyond the source text.");
        if (SplitsSurrogatePair(sourceText, sourceStart) || SplitsSurrogatePair(sourceText, sourceStart + sourceLength))
        {
            throw new ArgumentException("The source range starts or ends in the middle of a surrogate pair.", nameof(sourceStart));
        }

        if (glyphs.IsEmpty) throw new ArgumentException("A glyph run without glyphs draws nothing and must not be emitted.", nameof(glyphs));

        Font = font;
        FontSize = Guard.Positive(fontSize, nameof(fontSize));
        OriginX = Guard.Finite(originX, nameof(originX));
        OriginY = Guard.Finite(originY, nameof(originY));
        Color = color;
        Direction = direction;
        SourceText = sourceText;
        SourceStart = sourceStart;
        SourceLength = sourceLength;
        AdvanceWidth = Guard.NotNegative(advanceWidth, nameof(advanceWidth));

        var end = sourceStart + sourceLength;
        for (var i = 0; i < glyphs.Length; i++)
        {
            ref readonly var glyph = ref glyphs[i];

            if ((uint)glyph.GlyphId > MaxGlyphId) throw new ArgumentOutOfRangeException(nameof(glyphs), glyph.GlyphId, $"Glyph {i}: a glyph id must be in 0..{MaxGlyphId}.");
            if (!double.IsFinite(glyph.X) || !double.IsFinite(glyph.Y)) throw new ArgumentOutOfRangeException(nameof(glyphs), $"Glyph {i}: the position ({glyph.X}, {glyph.Y}) is not finite.");

            var cluster = glyph.Cluster;
            if (cluster < sourceStart || cluster >= end)
            {
                throw new ArgumentException($"Glyph {i} has cluster {cluster}, outside the source range [{sourceStart}, {end}). Clusters are ABSOLUTE UTF-16 indices into the source text, not indices relative to the run.", nameof(glyphs));
            }

            if (SplitsSurrogatePair(sourceText, cluster))
            {
                throw new ArgumentException($"Glyph {i} has cluster {cluster}, which points into the middle of a surrogate pair.", nameof(glyphs));
            }

            if (i > 0)
            {
                var previous = glyphs[i - 1].Cluster;
                if (direction == GlyphRunDirection.LeftToRight ? previous > cluster : previous < cluster)
                {
                    throw new ArgumentException($"Clusters are not monotonic for a {direction} run at glyph {i} ({previous} then {cluster}).", nameof(glyphs));
                }
            }
        }

        _glyphs = [.. glyphs];
    }

    /// <summary>Identity of the exact font the glyph ids belong to. Verify resolved bytes with <see cref="FontResourceId.Matches"/> before drawing.</summary>
    public FontResourceId Font { get; }

    /// <summary>Points.</summary>
    public double FontSize { get; }

    /// <summary>Start of the run's baseline on the page: points from the page's left edge.</summary>
    public double OriginX { get; }

    /// <summary>Start of the run's baseline on the page: points from the page's TOP edge (Y down).</summary>
    public double OriginY { get; }

    public RenderColor Color { get; }

    /// <summary>Information only. See <see cref="GlyphRunDirection"/>.</summary>
    public GlyphRunDirection Direction { get; }

    /// <summary>The original logical string this run was cut from. Shared, never copied, never reordered.</summary>
    public string SourceText { get; }

    /// <summary>UTF-16 index into <see cref="SourceText"/>.</summary>
    public int SourceStart { get; }

    /// <summary>Number of UTF-16 code units.</summary>
    public int SourceLength { get; }

    public int SourceEnd => SourceStart + SourceLength;

    /// <summary>
    /// How far the pen moved over the whole run, in points: the distance from the origin to where the next run on
    /// the line begins. Glyph positions alone cannot tell where the LAST glyph ends, and text selection, search
    /// highlighting and decoration need that. It is not the width of the ink.
    /// </summary>
    public double AdvanceWidth { get; }

    /// <summary>Glyphs at their final positions, in paint order. Immutable.</summary>
    public ReadOnlySpan<RenderedGlyph> Glyphs => _glyphs.AsSpan();

    public int GlyphCount => _glyphs.Length;

    /// <summary>The characters this run draws, in logical order. Allocates a string: for exporters building a text layer, not for hot paths.</summary>
    public string GetSourceString() => SourceText.Substring(SourceStart, SourceLength);

    /// <summary>
    /// The characters of the cluster that glyph <paramref name="glyphIndex"/> belongs to, as a UTF-16 range of
    /// <see cref="SourceText"/>: from the glyph's cluster value up to the next greater cluster value in the run
    /// (or the end of the run). This is the glyph-to-Unicode mapping a PDF exporter needs for ToUnicode / ActualText.
    /// </summary>
    public (int Start, int Length) GetClusterRange(int glyphIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphIndex, _glyphs.Length);

        var cluster = _glyphs[glyphIndex].Cluster;
        var next = SourceEnd;
        foreach (var glyph in _glyphs)
        {
            if (glyph.Cluster > cluster && glyph.Cluster < next) next = glyph.Cluster;
        }

        return (cluster, next - cluster);
    }

    private static bool SplitsSurrogatePair(string text, int index) =>
        index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);
}
