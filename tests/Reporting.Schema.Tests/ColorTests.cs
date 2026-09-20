namespace Reporting.Schema.Tests;

public class ColorTests
{
    [Theory]
    [InlineData("#1F2937", 0x1F, 0x29, 0x37, 0xFF)]
    [InlineData("#1f2937", 0x1F, 0x29, 0x37, 0xFF)]
    [InlineData("#12345678", 0x12, 0x34, 0x56, 0x78)]
    public void Parses_css_style_hex(string text, byte r, byte g, byte b, byte a)
    {
        Assert.True(Color.TryParse(text, out var color));
        Assert.Equal(new Color(r, g, b, a), color);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1F2937")]
    [InlineData("#1F293")]
    [InlineData("#1F29371")]
    [InlineData("#GGGGGG")]
    [InlineData("#+12345")]
    [InlineData("red")]
    public void Rejects_everything_else(string? text)
    {
        Assert.False(Color.TryParse(text, out _));
    }

    [Fact]
    public void Formats_opaque_colours_without_alpha()
    {
        Assert.Equal("#1F2937", new Color(0x1F, 0x29, 0x37).ToString());
        Assert.Equal("#1F293780", new Color(0x1F, 0x29, 0x37, 0x80).ToString());
    }
}
