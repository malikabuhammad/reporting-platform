using Reporting.Text.Tests.Support;
using SkiaSharp;

namespace Reporting.Export.Pdf.Tests;

/// <summary>
/// The synthetic test fonts must be loadable by the PDF exporter's font backend on every CI platform, not only by
/// HarfBuzz: Skia on Linux (FreeType) rejected them while they had no loca/glyf, which failed the CLI fallback test
/// on Linux only. This pins the fixture, so the failure shows up here and not as a confusing export error elsewhere.
/// </summary>
public class SyntheticFontTests
{
    [Theory]
    [InlineData(SyntheticFont.CmapFormat.Format4)]
    [InlineData(SyntheticFont.CmapFormat.Format12)]
    public void Skia_loads_a_synthetic_font_with_all_its_glyphs(SyntheticFont.CmapFormat format)
    {
        using var data = SKData.CreateCopy(SyntheticFont.Build(format, 1, (0x20, 0x7E), (0x0627, 0x064A)));
        using var typeface = SKTypeface.FromData(data, 0);

        Assert.NotNull(typeface);
        Assert.Equal(1 + 95 + 36, typeface.GlyphCount); // glyph 0 + both ranges
    }
}
