namespace Reporting.Rendering.Tests;

public class PrimitiveCommandTests
{
    private static readonly RenderColor Red = new(255, 0, 0);

    // ------------------------------------------------------------------ DrawLine

    [Fact]
    public void A_line_is_two_points_a_width_and_a_colour()
    {
        var line = new DrawLine(10, 20, 110, 20, 0.75, Red);

        Assert.Equal((10, 20, 110, 20), (line.X1, line.Y1, line.X2, line.Y2));
        Assert.Equal(0.75, line.StrokeWidth);
        Assert.Equal(Red, line.Color);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void A_line_rejects_non_finite_coordinates(double bad)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(bad, 0, 1, 1, 1, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(0, bad, 1, 1, 1, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(0, 0, bad, 1, 1, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(0, 0, 1, bad, 1, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(0, 0, 1, 1, bad, Red));
    }

    [Theory]
    [InlineData(0)]   // no device-dependent "hairline"
    [InlineData(-1)]
    public void A_line_needs_a_positive_width(double width)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawLine(0, 0, 1, 1, width, Red));
    }

    // ------------------------------------------------------------------ DrawRectangle

    [Fact]
    public void A_rectangle_can_be_filled_stroked_or_both()
    {
        var filled = new DrawRectangle(1, 2, 30, 40, fill: Red);
        var stroked = new DrawRectangle(1, 2, 30, 40, fill: null, stroke: RenderColor.Black, strokeWidth: 0.5);
        var both = new DrawRectangle(1, 2, 30, 40, Red, RenderColor.Black, 2);

        Assert.Equal((1, 2, 30, 40), (filled.X, filled.Y, filled.Width, filled.Height));
        Assert.Equal((Red, null, 0), (filled.Fill, filled.Stroke, filled.StrokeWidth));
        Assert.Equal((null, RenderColor.Black, 0.5), (stroked.Fill, stroked.Stroke, stroked.StrokeWidth));
        Assert.Equal((Red, RenderColor.Black, 2), (both.Fill, both.Stroke, both.StrokeWidth));
    }

    [Fact]
    public void A_rectangle_that_would_draw_nothing_or_is_inconsistent_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new DrawRectangle(0, 0, 10, 10, fill: null));                               // neither fill nor stroke
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawRectangle(0, 0, 10, 10, null, RenderColor.Black, 0));      // stroke without width
        Assert.Throws<ArgumentException>(() => new DrawRectangle(0, 0, 10, 10, Red, stroke: null, strokeWidth: 1));        // width without stroke
    }

    [Theory]
    [InlineData(double.NaN, 0, 10, 10)]
    [InlineData(0, double.PositiveInfinity, 10, 10)]
    [InlineData(0, 0, double.NaN, 10)]
    [InlineData(0, 0, 10, double.NegativeInfinity)]
    [InlineData(0, 0, -1, 10)]
    [InlineData(0, 0, 10, -1)]
    public void A_rectangle_rejects_invalid_geometry(double x, double y, double width, double height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawRectangle(x, y, width, height, Red));
    }

    [Fact]
    public void A_zero_sized_rectangle_is_legal()
    {
        Assert.Equal(0, new DrawRectangle(5, 5, 0, 0, Red).Width); // degenerate but harmless; layout may produce it for empty boxes
    }

    // ------------------------------------------------------------------ colour and units

    [Fact]
    public void Render_colour_is_a_plain_value()
    {
        Assert.Equal(new RenderColor(0, 0, 0, 255), RenderColor.Black);
        Assert.True(RenderColor.Black.IsOpaque);
        Assert.False(new RenderColor(1, 2, 3, 128).IsOpaque);
        Assert.Equal("#1F2937", new RenderColor(0x1F, 0x29, 0x37).ToString());
        Assert.Equal("#1F293780", new RenderColor(0x1F, 0x29, 0x37, 0x80).ToString());
    }

    [Fact]
    public void Unit_conversion_is_exact_and_has_no_dpi()
    {
        Assert.Equal(72.0, RenderUnits.FromMillimetres(25.4), precision: 12); // one inch
        Assert.Equal(72.0 / 25.4, RenderUnits.PointsPerMillimetre);
        Assert.Equal(595.27559, RenderUnits.FromMillimetres(210), precision: 5);
        Assert.Equal(841.88976, RenderUnits.FromMillimetres(297), precision: 5);
        Assert.Equal(123.456, RenderUnits.ToMillimetres(RenderUnits.FromMillimetres(123.456)), precision: 10);
    }
}
