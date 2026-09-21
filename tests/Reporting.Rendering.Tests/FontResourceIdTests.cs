using Reporting.Text.Shaping;
using static Reporting.Rendering.Tests.TestSupport;

namespace Reporting.Rendering.Tests;

/// <summary>
/// The invariant behind this type: the font an exporter draws with must be EXACTLY the font that produced the
/// glyph ids. A name cannot guarantee that; a content hash can, and lets a mismatch be detected.
/// </summary>
public class FontResourceIdTests
{
    private static readonly byte[] FontBytes = [0, 1, 0, 0, 0x41, 0x6D, 0x69, 0x72, 0x69];
    private static readonly byte[] AlmostTheSameFont = [0, 1, 0, 0, 0x41, 0x6D, 0x69, 0x72, 0x6A]; // one byte differs: "a newer version"

    [Fact]
    public void Identity_is_derived_from_content_and_has_a_stable_text_form()
    {
        var id = FontResourceId.FromFontData(FontBytes);

        Assert.True(id.IsValid);
        Assert.Equal(64, id.ContentHash.Length);
        Assert.Equal(id.ContentHash.ToLowerInvariant(), id.ContentHash);
        Assert.Equal($"sha256:{id.ContentHash}#0", id.ToString());
        Assert.Equal(id, FontResourceId.FromFontData(FontBytes.ToArray())); // same bytes, other array, any machine: same identity
    }

    [Fact]
    public void Two_different_font_contents_never_compare_equal()
    {
        var original = FontResourceId.FromFontData(FontBytes);
        var newerVersion = FontResourceId.FromFontData(AlmostTheSameFont);

        Assert.NotEqual(original, newerVersion);
        Assert.NotEqual(original.GetHashCode(), newerVersion.GetHashCode());
        Assert.False(original == newerVersion);
    }

    [Fact]
    public void Two_faces_of_one_collection_are_different_fonts()
    {
        Assert.NotEqual(FontResourceId.FromFontData(FontBytes, faceIndex: 0), FontResourceId.FromFontData(FontBytes, faceIndex: 1));
    }

    [Fact]
    public void An_exporter_can_detect_that_it_resolved_the_wrong_font()
    {
        var shapedWith = FontResourceId.FromFontData(FontBytes);

        Assert.True(shapedWith.Matches(FontBytes));
        Assert.False(shapedWith.Matches(AlmostTheSameFont)); // "font A was shaped, font B would be drawn": caught
        Assert.False(shapedWith.Matches([]));
        Assert.False(default(FontResourceId).Matches(FontBytes));
    }

    [Fact]
    public void The_default_value_identifies_nothing_and_is_rejected_by_commands()
    {
        var none = default(FontResourceId);

        Assert.False(none.IsValid);
        Assert.Equal("", none.ToString());
        Assert.Equal("", none.ContentHash);
        Assert.Throws<ArgumentException>(() => ArabicRun(font: none));
    }

    [Fact]
    public void Parsing_round_trips_and_normalises_case()
    {
        var id = FontResourceId.FromFontData(FontBytes, faceIndex: 3);

        Assert.Equal(id, FontResourceId.Parse(id.ToString()));
        Assert.Equal(id, FontResourceId.Parse(id.ToString().Replace(id.ContentHash, id.ContentHash.ToUpperInvariant())));
        Assert.Equal(3, FontResourceId.Parse(id.ToString()).FaceIndex);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Amiri")]                         // a family name is not an identity
    [InlineData("Arial, Bold")]
    [InlineData("sha256:abc#0")]                  // too short
    [InlineData("sha256:zz391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#0")] // not hex
    [InlineData("sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7")]   // no face index
    [InlineData("sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#")]
    [InlineData("sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#-1")]
    [InlineData("sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#x")]
    [InlineData("md5:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#0")]
    public void Anything_that_is_not_a_content_identity_is_refused(string? text)
    {
        Assert.False(FontResourceId.TryParse(text, out _));
        if (text is not null) Assert.Throws<FormatException>(() => FontResourceId.Parse(text));
    }

    [Fact]
    public void Empty_font_data_and_negative_face_indices_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => FontResourceId.FromFontData([]));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontResourceId.FromFontData(FontBytes, -1));
    }

    /// <summary>
    /// Reporting.Rendering references nothing, so FontResourceId and Reporting.Text's FontFace.Id are defined
    /// independently. Layout will convert one into the other; this test is what keeps the two definitions equal.
    /// </summary>
    [Fact]
    public void It_agrees_with_the_font_identity_of_the_shaping_stage()
    {
        var shapingFont = new FontFace(FontBytes, faceIndex: 2);

        var fromLayout = FontResourceId.Parse(shapingFont.Id);          // what layout will do
        var fromBytes = FontResourceId.FromFontData(FontBytes, 2);      // what an exporter can recompute

        Assert.Equal(fromBytes, fromLayout);
        Assert.Equal(shapingFont.Id, fromLayout.ToString());
        Assert.True(fromLayout.Matches(shapingFont.Data.Span));
    }
}
