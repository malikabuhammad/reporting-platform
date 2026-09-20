using System.Text.Json.Serialization;

namespace Reporting.Schema;

/// <summary>
/// Top-left corner of a component, in millimetres, relative to the top-left corner of its container.
/// Coordinates are always physical: X grows to the right and Y grows downwards, also in RTL reports.
/// Text direction is a property of text (see <see cref="TextStyle.Direction"/>), not of the coordinate system.
/// </summary>
[method: JsonConstructor]
public readonly record struct Position(double X, double Y);
