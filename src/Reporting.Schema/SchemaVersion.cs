using System.Globalization;

namespace Reporting.Schema;

/// <summary>
/// Version of the report definition JSON format, written as "major.minor".
/// Minor: additive change; older documents load without transformation.
/// Major: breaking change; older documents need a migration step while loading.
/// See docs/adr/ADR-001-versioned-json-report-schema.md.
/// </summary>
public readonly record struct SchemaVersion(int Major, int Minor) : IComparable<SchemaVersion>
{
    /// <summary>The version this build reads natively and always writes.</summary>
    public static SchemaVersion Current { get; } = new(1, 0);

    public static bool TryParse(string? text, out SchemaVersion version)
    {
        version = default;
        var parts = text?.Split('.');
        if (parts is not { Length: 2 }
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        version = new SchemaVersion(major, minor);
        return true;
    }

    public int CompareTo(SchemaVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}");
}
