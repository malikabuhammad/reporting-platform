using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Reporting.Rendering;

/// <summary>
/// The identity of the exact font face whose glyph ids a <see cref="DrawGlyphRun"/> contains.
///
/// THE INVARIANT IT PROTECTS: a glyph id is only meaningful in the font that produced it. If text was shaped with
/// font A and an exporter draws the same glyph ids with font B - a different version of "the same" font, a
/// subset, another face of a collection - the output is wrong, and nothing else in the pipeline would notice.
/// So the identity is derived from the CONTENT of the font, not from a name:
///
///     sha256:&lt;64 lowercase hex digits of SHA-256 over the complete font file&gt;#&lt;face index&gt;
///
/// "Amiri" or "Arial" identify nothing: two machines, two versions, two foundries can all answer to a name.
/// A content hash cannot be satisfied by the wrong bytes. An exporter that resolves font bytes for an id MUST
/// call <see cref="Matches"/> before drawing; if it returns false, the export fails.
///
/// This value is an identity only. It carries no bytes and no path, and this assembly contains no font registry:
/// WHERE the bytes come from at export time is an open question recorded in ADR-011.
///
/// The textual format is deliberately the same as Reporting.Text's FontFace.Id, so that layout can convert one
/// into the other with <see cref="Parse"/>. The two are defined independently - Reporting.Rendering references
/// nothing - and a test keeps them in agreement.
/// </summary>
public readonly record struct FontResourceId
{
    private const string Prefix = "sha256:";
    private const int HashLength = 64;

    private readonly string? _contentHash;

    private FontResourceId(string contentHash, int faceIndex)
    {
        _contentHash = contentHash;
        FaceIndex = faceIndex;
    }

    /// <summary>SHA-256 of the complete font file, 64 lowercase hex digits. Empty for <c>default</c>.</summary>
    public string ContentHash => _contentHash ?? "";

    /// <summary>Index of the face inside a font collection (.ttc); 0 for an ordinary font file.</summary>
    public int FaceIndex { get; }

    /// <summary>False only for <c>default(FontResourceId)</c>, which identifies no font and is rejected by every command.</summary>
    public bool IsValid => _contentHash is not null;

    /// <summary>The identity of a font, computed from its bytes.</summary>
    public static FontResourceId FromFontData(ReadOnlySpan<byte> fontData, int faceIndex = 0)
    {
        if (fontData.IsEmpty) throw new ArgumentException("Font data is empty.", nameof(fontData));
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);

        return new FontResourceId(Convert.ToHexStringLower(SHA256.HashData(fontData)), faceIndex);
    }

    /// <summary>Parses "sha256:&lt;64 hex digits&gt;#&lt;face index&gt;". Hex digits are normalised to lower case.</summary>
    public static FontResourceId Parse(string text) =>
        TryParse(text, out var id)
            ? id
            : throw new FormatException($"'{text}' is not a font resource id. Expected \"sha256:<64 hex digits>#<face index>\". A font family name is not an identity.");

    public static bool TryParse([NotNullWhen(true)] string? text, out FontResourceId id)
    {
        id = default;
        if (text is null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        var separator = text.IndexOf('#', Prefix.Length);
        if (separator != Prefix.Length + HashLength) return false;

        var hash = text.AsSpan(Prefix.Length, HashLength);
        foreach (var c in hash)
        {
            if (!char.IsAsciiHexDigit(c)) return false;
        }

        var index = text.AsSpan(separator + 1);
        if (index.IsEmpty || !int.TryParse(index, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var faceIndex)) return false;

        id = new FontResourceId(hash.ToString().ToLowerInvariant(), faceIndex);
        return true;
    }

    /// <summary>
    /// True if <paramref name="fontData"/> is exactly the font file this id was derived from. This is the check that
    /// turns "font A was shaped, font B is drawn" from silent corruption into a detectable error.
    /// (It verifies the file. Choosing face <see cref="FaceIndex"/> inside it is the caller's next step.)
    /// </summary>
    public bool Matches(ReadOnlySpan<byte> fontData) =>
        IsValid && !fontData.IsEmpty && Convert.ToHexStringLower(SHA256.HashData(fontData)) == _contentHash;

    public override string ToString() => IsValid ? $"{Prefix}{_contentHash}#{FaceIndex}" : "";
}
