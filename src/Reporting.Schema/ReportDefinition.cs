namespace Reporting.Schema;

/// <summary>
/// The root of a report template. This is the single source of truth shared by the designers,
/// the engine, the server and the SDKs. It describes WHAT the report is; it contains no runtime
/// data, no layout results and no rendering or exporter concepts.
/// </summary>
/// <remarks>
/// Records compare list members by reference, so two separately loaded definitions are not
/// <c>Equals</c>. Compare their serialized JSON instead.
/// </remarks>
public sealed record ReportDefinition
{
    /// <summary>
    /// Always the current version: older documents are migrated while loading, so the in-memory
    /// model only ever exists in its latest shape. Read-only, therefore ignored when deserializing;
    /// <see cref="ReportSerializer"/> validates the version found in the JSON.
    /// </summary>
    public string SchemaVersion => Schema.SchemaVersion.Current.ToString();

    public required string Name { get; init; }

    public required IReadOnlyList<PageDefinition> Pages { get; init; }
}

/// <summary>
/// A page template. One page template can produce many physical pages once pagination exists.
/// </summary>
public sealed record PageDefinition
{
    /// <summary>Physical page size in millimetres. Landscape is simply width &gt; height.</summary>
    public required Size Size { get; init; }

    /// <summary>Components placed directly on the page, positioned relative to the page's top-left corner.</summary>
    public IReadOnlyList<ReportComponent> Components { get; init; } = [];
}
