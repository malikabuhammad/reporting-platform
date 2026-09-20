using System.Text.Json.Serialization;

namespace Reporting.Schema;

/// <summary>
/// Base of everything that can be placed in a report. The JSON "type" property selects the concrete
/// component. A new component type is one new record plus one <see cref="JsonDerivedTypeAttribute"/> line.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextComponent), "text")]
public abstract record ReportComponent
{
    /// <summary>Identifies the component in designers, validation messages and (later) expressions.</summary>
    public required string Name { get; init; }

    public required Position Position { get; init; }

    public required Size Size { get; init; }
}

public sealed record TextComponent : ReportComponent
{
    /// <summary>
    /// The text to show. Plain text: no character is reserved and nothing is interpreted,
    /// so "Hello {world}" is shown exactly as written. Expressions will later use an explicit
    /// syntax defined by the expression-language ticket (see docs/expression-language.md).
    /// </summary>
    public required string Text { get; init; }

    public required TextStyle Style { get; init; }
}
