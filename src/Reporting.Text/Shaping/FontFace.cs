using System.Security.Cryptography;

namespace Reporting.Text.Shaping;

/// <summary>
/// One face of one font file, identified by its CONTENT. This is deliberately the whole font model for now:
/// no families, no styles, no lookup by name, no operating-system fonts. A font is the bytes you hand us,
/// so the same report shapes identically on every machine.
/// </summary>
/// <remarks>
/// Immutable and safe to share between threads. It holds no native resources; a shaper loads the bytes
/// into its own native objects and owns those.
/// </remarks>
public sealed class FontFace : IEquatable<FontFace>
{
    private readonly byte[] _data;

    /// <param name="data">The complete font file (TrueType/OpenType, or a collection). The bytes are copied.</param>
    /// <param name="faceIndex">Index of the face inside a font collection (.ttc); 0 for an ordinary font file.</param>
    public FontFace(ReadOnlySpan<byte> data, int faceIndex = 0)
    {
        if (data.IsEmpty) throw new ArgumentException("Font data is empty.", nameof(data));
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);

        _data = data.ToArray();
        FaceIndex = faceIndex;
        Id = $"sha256:{Convert.ToHexStringLower(SHA256.HashData(_data))}#{faceIndex}";
    }

    /// <summary>
    /// Stable identity: "sha256:&lt;hash of the font file&gt;#&lt;face index&gt;". Two FontFace objects with the same
    /// Id are the same font, on any machine. Golden shaping data and (later) RenderedDocument font resources
    /// refer to fonts by this value, never by a family name.
    /// </summary>
    public string Id { get; }

    public int FaceIndex { get; }

    /// <summary>The font file. Read-only by contract: nothing may write through this memory.</summary>
    public ReadOnlyMemory<byte> Data => _data;

    public bool Equals(FontFace? other) => other is not null && Id == other.Id;

    public override bool Equals(object? obj) => Equals(obj as FontFace);

    public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Id;
}
