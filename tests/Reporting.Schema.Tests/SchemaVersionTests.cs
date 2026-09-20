namespace Reporting.Schema.Tests;

public class SchemaVersionTests
{
    private static string ReportJson(string versionProperty) =>
        $$"""
        {
          {{versionProperty}}
          "name": "Versioned",
          "pages": []
        }
        """;

    [Fact]
    public void Serialized_reports_carry_the_current_schema_version()
    {
        var report = new ReportDefinition { Name = "Versioned", Pages = [] };

        Assert.Equal("1.0", SchemaVersion.Current.ToString());
        Assert.Equal("1.0", report.SchemaVersion);
        Assert.Contains("\"schemaVersion\": \"1.0\"", ReportSerializer.Serialize(report));
    }

    [Fact]
    public void The_current_version_loads()
    {
        var report = ReportSerializer.Deserialize(ReportJson("\"schemaVersion\": \"1.0\","));

        Assert.Equal("Versioned", report.Name);
    }

    [Fact]
    public void A_missing_version_is_rejected()
    {
        var ex = Assert.Throws<ReportSchemaException>(() => ReportSerializer.Deserialize(ReportJson("")));

        Assert.Contains("schemaVersion", ex.Message);
    }

    [Theory]
    [InlineData("\"1.1\"")] // newer minor: may contain features this build would silently drop
    [InlineData("\"2.0\"")] // newer major
    public void A_newer_version_is_rejected_with_an_upgrade_hint(string version)
    {
        var ex = Assert.Throws<ReportSchemaException>(
            () => ReportSerializer.Deserialize(ReportJson($"\"schemaVersion\": {version},")));

        Assert.Contains("Upgrade", ex.Message);
    }

    [Theory]
    [InlineData("\"0.9\"")] // never published, no migration exists
    [InlineData("\"1\"")]
    [InlineData("\"1.0.0\"")]
    [InlineData("\"v1.0\"")]
    [InlineData("\"-1.0\"")]
    [InlineData("\"\"")]
    [InlineData("1.0")] // a JSON number, not a string
    [InlineData("null")]
    public void An_unsupported_or_malformed_version_is_rejected(string version)
    {
        Assert.Throws<ReportSchemaException>(
            () => ReportSerializer.Deserialize(ReportJson($"\"schemaVersion\": {version},")));
    }

    [Theory]
    [InlineData("1.0", 1, 0)]
    [InlineData("12.34", 12, 34)]
    public void Versions_parse_and_format(string text, int major, int minor)
    {
        Assert.True(SchemaVersion.TryParse(text, out var version));
        Assert.Equal(new SchemaVersion(major, minor), version);
        Assert.Equal(text, version.ToString());
    }

    [Fact]
    public void Versions_order_by_major_then_minor()
    {
        Assert.True(new SchemaVersion(1, 9).CompareTo(new SchemaVersion(2, 0)) < 0);
        Assert.True(new SchemaVersion(1, 10).CompareTo(new SchemaVersion(1, 9)) > 0);
        Assert.Equal(0, new SchemaVersion(1, 0).CompareTo(new SchemaVersion(1, 0)));
    }
}
