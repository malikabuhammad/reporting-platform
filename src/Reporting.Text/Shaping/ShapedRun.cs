namespace Reporting.Text.Shaping;

/// <summary>
/// One positioned glyph. All distances are in FONT DESIGN UNITS of the run's font, in the font's own coordinate
/// system: X to the right, Y UP. (Page coordinates are Y down; the conversion happens once, in layout, together
/// with the conversion to points.) Multiply by <see cref="ShapedRun.Scale"/> to get points.
/// </summary>
/// <param name="GlyphId">Index of the glyph in the font. Meaningful only together with <see cref="ShapedRun.Font"/>. 0 is the font's "missing glyph".</param>
/// <param name="Cluster">ABSOLUTE UTF-16 index, into the ORIGINAL LOGICAL string, of the first code unit of the cluster this glyph belongs to - never relative to the run. See <see cref="ShapedRun"/>.</param>
/// <param name="AdvanceX">How far the pen moves to the right after this glyph. 0 for marks, which sit on their base.</param>
/// <param name="AdvanceY">Vertical pen movement. 0 for horizontal text.</param>
/// <param name="OffsetX">Where the glyph is drawn relative to the pen, without moving the pen. Non-zero for positioned marks and cursive attachment.</param>
/// <param name="OffsetY">As <paramref name="OffsetX"/>, vertically; positive is UP.</param>
/// <param name="UnsafeToBreak">The shaper's hint for line breaking: cutting the run immediately BEFORE this glyph would change the shaping, so both sides must be reshaped.</param>
public readonly record struct ShapedGlyph(int GlyphId, int Cluster, int AdvanceX, int AdvanceY, int OffsetX, int OffsetY, bool UnsafeToBreak);

/// <summary>
/// The result of shaping one run: a sequence of positioned glyphs plus everything needed to map them back to
/// the text they came from. Contains no native handles and nothing from any shaping library; immutable.
///
/// GLYPH ORDER. Glyphs are in VISUAL order, left to right, for both directions: draw them in array order,
/// advancing the pen to the right. For a right-to-left run the first glyph therefore belongs to the LAST
/// characters of the range.
///
/// CLUSTERS. Never assume one character = one glyph. A cluster is the smallest group of consecutive characters
/// whose glyphs cannot be attributed to the characters individually, together with all of those glyphs:
///   - Arabic joining:        1 character -> 1 glyph, but a different glyph depending on the neighbours;
///   - a ligature ("fi"):     2 characters -> 1 glyph, one cluster of 2 characters;
///   - a base with marks:     2+ characters -> 2+ glyphs, one cluster (cluster level "graphemes": a mark is never
///                            separated from its base);
///   - a supplementary character: 2 UTF-16 code units -> 1 glyph; the next cluster value jumps by 2.
/// Every glyph of a cluster carries the same <see cref="ShapedGlyph.Cluster"/> value: the ABSOLUTE UTF-16 index,
/// into the ORIGINAL LOGICAL .NET STRING (<see cref="Text"/>), of the cluster's first code unit. It is never an
/// index relative to the run, to a BidiRun, to a substring or to a shaper's internal buffer, and never a count of
/// code points. Example: in "ABC " followed by an Arabic word and " XYZ", the Arabic run starts at UTF-16 index 4,
/// and the glyph of its first letter has Cluster = 4, not 0. Therefore, for every glyph:
///     Start &lt;= Cluster &lt; Start + Length
/// where a multi-character cluster (ligature, base + marks, surrogate pair) is represented by the index of its
/// FIRST code unit. This holds regardless of how a shaping library numbers clusters internally; the constructor
/// verifies it. Cluster values are monotonic: non-decreasing along the array for left-to-right runs, non-increasing for
/// right-to-left runs. The characters of a cluster are [value, next greater value in the run) - see
/// <see cref="GetClusterRange"/>. Clusters are the unit for text extraction, hit testing, selection and for
/// choosing where a line may be cut.
///
/// UNITS. Glyph distances are integers in font design units, exactly as the font and the shaper define them,
/// so results are lossless and independent of size. <see cref="Scale"/> = FontSize / UnitsPerEm converts to
/// points: a 1000-unit advance in a 1000 units-per-em font at 12pt is 12pt. There is no DPI and no pixel grid.
/// </summary>
public sealed class ShapedRun
{
    private readonly ShapedGlyph[] _glyphs;

    /// <summary>For shaper implementations. The glyph array is owned by the run from here on.</summary>
    public ShapedRun(ShapingRequest request, string script, string language, int unitsPerEm, ShapedGlyph[] glyphs)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unitsPerEm);

        Text = request.Text;
        Start = request.Start;
        Length = request.Length;
        Direction = request.Direction;
        Font = request.Font;
        FontSize = request.FontSize;
        Script = script;
        Language = language;
        UnitsPerEm = unitsPerEm;
        _glyphs = glyphs;

        long x = 0, y = 0;
        for (var i = 0; i < glyphs.Length; i++)
        {
            x += glyphs[i].AdvanceX;
            y += glyphs[i].AdvanceY;
            EnsureClusterContract(glyphs, i);
        }

        AdvanceX = checked((int)x);
        AdvanceY = checked((int)y);
    }

    /// <summary>
    /// The cluster contract is a property of THIS model, not of any shaping library, so it is enforced here for every
    /// implementation: a shaper that reported run-relative, code-point-based or out-of-range clusters fails loudly
    /// at construction instead of silently corrupting text extraction, hit testing and line breaking later.
    /// </summary>
    private void EnsureClusterContract(ShapedGlyph[] glyphs, int i)
    {
        var cluster = glyphs[i].Cluster;

        if (cluster < Start || cluster >= End)
        {
            throw new ArgumentException(
                $"Glyph {i} has cluster {cluster}, outside the run [{Start}, {End}). Clusters are ABSOLUTE UTF-16 indices into the original text, not indices relative to the run.",
                nameof(glyphs));
        }

        if (char.IsLowSurrogate(Text[cluster]) && cluster > 0 && char.IsHighSurrogate(Text[cluster - 1]))
        {
            throw new ArgumentException($"Glyph {i} has cluster {cluster}, which points into the middle of a surrogate pair.", nameof(glyphs));
        }

        if (i > 0)
        {
            var previous = glyphs[i - 1].Cluster;
            var ordered = Direction == RunDirection.LeftToRight ? previous <= cluster : previous >= cluster;
            if (!ordered)
            {
                throw new ArgumentException($"Clusters are not monotonic for a {Direction} run at glyph {i} ({previous} then {cluster}).", nameof(glyphs));
            }
        }
    }

    /// <summary>The original logical text. The run covers [<see cref="Start"/>, <see cref="End"/>).</summary>
    public string Text { get; }

    public int Start { get; }

    public int Length { get; }

    public int End => Start + Length;

    public RunDirection Direction { get; }

    public FontFace Font { get; }

    /// <summary>Points.</summary>
    public double FontSize { get; }

    /// <summary>Design units per em of <see cref="Font"/>.</summary>
    public int UnitsPerEm { get; }

    /// <summary>The ISO 15924 script the run was shaped with: the requested one, or the one the shaper inferred.</summary>
    public string Script { get; }

    /// <summary>The BCP 47 language the run was shaped with ("und" if none was requested).</summary>
    public string Language { get; }

    /// <summary>Glyphs in visual order, left to right.</summary>
    public ReadOnlySpan<ShapedGlyph> Glyphs => _glyphs;

    public int GlyphCount => _glyphs.Length;

    /// <summary>Total horizontal advance in design units: the sum of the glyph advances. Offsets do not contribute.</summary>
    public int AdvanceX { get; }

    /// <summary>Total vertical advance in design units (0 for horizontal text).</summary>
    public int AdvanceY { get; }

    /// <summary>Points per design unit: FontSize / UnitsPerEm.</summary>
    public double Scale => FontSize / UnitsPerEm;

    /// <summary>
    /// THE width of the run for layout, in points: how far the pen moves. This is what line breaking and
    /// alignment use. It is not the width of the ink (see <see cref="GlyphBounds"/>), which can be smaller or
    /// can overhang the advance on either side.
    /// </summary>
    public double AdvanceWidth => AdvanceX * Scale;

    public double ToPoints(int designUnits) => designUnits * Scale;

    /// <summary>
    /// The characters of the cluster that glyph <paramref name="glyphIndex"/> belongs to, as a UTF-16 range
    /// of <see cref="Text"/>. Several glyphs can return the same range (a base and its marks); one glyph can
    /// return a range of several characters (a ligature).
    /// </summary>
    public (int Start, int Length) GetClusterRange(int glyphIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(glyphIndex, _glyphs.Length);

        var cluster = _glyphs[glyphIndex].Cluster;
        var next = End;
        foreach (var glyph in _glyphs)
        {
            if (glyph.Cluster > cluster && glyph.Cluster < next) next = glyph.Cluster;
        }

        return (cluster, next - cluster);
    }
}
