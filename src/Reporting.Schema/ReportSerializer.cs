using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Reporting.Schema;

/// <summary>
/// The only supported way to turn a <see cref="ReportDefinition"/> into JSON and back.
/// Everything that reads or writes report files goes through here so that the format rules
/// (naming, strictness, versioning) live in exactly one place.
/// </summary>
public static class ReportSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,

        // Keep Arabic (and every other script) readable in the file instead of \uXXXX escapes.
        // HTML-sensitive characters are still escaped.
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),

        // Strict reading. A typo such as "fontsize" must be an error, not a silently ignored property.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,

        // JSON written by hand or by JavaScript tooling does not guarantee that "type" comes first.
        AllowOutOfOrderMetadataProperties = true,

        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static string Serialize(ReportDefinition report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, Options);
    }

    /// <exception cref="ReportSchemaException">
    /// The JSON is malformed, does not match the schema, or has a schema version this build cannot read.
    /// </exception>
    public static ReportDefinition Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            // Parsed to a node first so the version can be checked before binding to the model.
            // Future migrations (vN -> vN+1) will transform this node at this point.
            var root = JsonNode.Parse(json) as JsonObject
                ?? throw new ReportSchemaException("A report definition must be a JSON object.");

            EnsureSupportedVersion(root);

            return root.Deserialize<ReportDefinition>(Options)
                ?? throw new ReportSchemaException("A report definition must be a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new ReportSchemaException($"The report definition is not valid: {ex.Message}", ex);
        }
    }

    private static void EnsureSupportedVersion(JsonObject root)
    {
        var node = root["schemaVersion"];
        if (node is null)
        {
            throw new ReportSchemaException("The report definition has no \"schemaVersion\".");
        }

        if (node.GetValueKind() != JsonValueKind.String
            || !SchemaVersion.TryParse(node.GetValue<string>(), out var version))
        {
            throw new ReportSchemaException("\"schemaVersion\" must be a string in the form \"major.minor\", e.g. \"1.0\".");
        }

        // A newer document may use features this build does not know. Rendering it anyway would
        // silently produce a wrong report, and saving it would silently drop data - so refuse.
        if (version.CompareTo(SchemaVersion.Current) > 0)
        {
            throw new ReportSchemaException(
                $"The report uses schema version {version}, but this build supports up to {SchemaVersion.Current}. Upgrade the reporting engine.");
        }

        // No migrations exist yet, so the only older versions are ones that were never published.
        if (version.Major != SchemaVersion.Current.Major)
        {
            throw new ReportSchemaException($"Schema version {version} is not supported.");
        }
    }
}

/// <summary>Thrown when JSON cannot be read as a report definition.</summary>
public sealed class ReportSchemaException : Exception
{
    public ReportSchemaException(string message) : base(message) { }

    public ReportSchemaException(string message, Exception innerException) : base(message, innerException) { }
}
