using System.Text.Json.Serialization;

namespace Reporting.Schema;

/// <summary>Width and height in millimetres. Used for both components and pages.</summary>
[method: JsonConstructor]
public readonly record struct Size(double Width, double Height);

/// <summary>
/// Named paper sizes, as a convenience for code that builds report definitions.
/// The JSON never stores a paper name: a page always stores its explicit width and height,
/// so a definition cannot contain a name that disagrees with its dimensions.
/// </summary>
public static class PaperSizes
{
    public static Size A4Portrait { get; } = new(210, 297);
    public static Size A4Landscape { get; } = new(297, 210);
}
