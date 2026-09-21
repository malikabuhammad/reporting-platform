namespace Reporting.Rendering;

/// <summary>
/// One drawing instruction on a page. Commands are immutable, contain final geometry in points (see
/// <see cref="RenderUnits"/>) and are painted in list order: a later command draws on top of an earlier one.
///
/// The set of commands is CLOSED - only this assembly can define one - so an exporter can handle every case
/// and the compiler-visible list below is the whole vocabulary:
///     <see cref="DrawGlyphRun"/>, <see cref="DrawLine"/>, <see cref="DrawRectangle"/>.
/// A command is added when a real feature needs it (images, paths, clipping, links), not before. There is no
/// "table" or "text box" command and there never will be: layout turns those into these primitives.
/// </summary>
public abstract class RenderCommand
{
    private protected RenderCommand()
    {
    }
}

/// <summary>A straight line from (X1, Y1) to (X2, Y2), centred on that path, with butt ends. Nothing more: no dashes, joins or caps yet.</summary>
public sealed class DrawLine : RenderCommand
{
    public DrawLine(double x1, double y1, double x2, double y2, double strokeWidth, RenderColor color)
    {
        X1 = Guard.Finite(x1, nameof(x1));
        Y1 = Guard.Finite(y1, nameof(y1));
        X2 = Guard.Finite(x2, nameof(x2));
        Y2 = Guard.Finite(y2, nameof(y2));
        StrokeWidth = Guard.Positive(strokeWidth, nameof(strokeWidth));
        Color = color;
    }

    public double X1 { get; }

    public double Y1 { get; }

    public double X2 { get; }

    public double Y2 { get; }

    /// <summary>Points. Always &gt; 0: a "hairline" is a device notion and has no place in a device-independent model.</summary>
    public double StrokeWidth { get; }

    public RenderColor Color { get; }
}

/// <summary>
/// An axis-aligned rectangle with its top-left corner at (X, Y). Filled, stroked, or both - at least one, because
/// a rectangle that draws nothing is a layout bug, not a command. The stroke is centred on the rectangle's edge.
/// </summary>
public sealed class DrawRectangle : RenderCommand
{
    public DrawRectangle(double x, double y, double width, double height, RenderColor? fill, RenderColor? stroke = null, double strokeWidth = 0)
    {
        X = Guard.Finite(x, nameof(x));
        Y = Guard.Finite(y, nameof(y));
        Width = Guard.NotNegative(width, nameof(width));
        Height = Guard.NotNegative(height, nameof(height));

        if (fill is null && stroke is null)
        {
            throw new ArgumentException("A rectangle needs a fill, a stroke, or both; otherwise it draws nothing.", nameof(fill));
        }

        if (stroke is not null)
        {
            Guard.Positive(strokeWidth, nameof(strokeWidth));
        }
        else if (strokeWidth != 0)
        {
            throw new ArgumentException("A stroke width was given without a stroke colour.", nameof(strokeWidth));
        }

        Fill = fill;
        Stroke = stroke;
        StrokeWidth = strokeWidth;
    }

    public double X { get; }

    public double Y { get; }

    public double Width { get; }

    public double Height { get; }

    public RenderColor? Fill { get; }

    public RenderColor? Stroke { get; }

    /// <summary>Points; 0 when there is no stroke.</summary>
    public double StrokeWidth { get; }
}

/// <summary>Invariants are checked where objects are constructed - once - so that consumers never have to.</summary>
internal static class Guard
{
    public static double Finite(double value, string name) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(name, value, "Must be a finite number of points (not NaN, not infinity).");

    public static double NotNegative(double value, string name) =>
        double.IsFinite(value) && value >= 0 ? value : throw new ArgumentOutOfRangeException(name, value, "Must be a finite number of points, zero or greater.");

    public static double Positive(double value, string name) =>
        double.IsFinite(value) && value > 0 ? value : throw new ArgumentOutOfRangeException(name, value, "Must be a finite number of points greater than zero.");
}
