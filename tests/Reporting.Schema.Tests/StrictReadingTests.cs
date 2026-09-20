namespace Reporting.Schema.Tests;

/// <summary>
/// The reader is strict on purpose: a report that is silently misread renders a wrong document.
/// Each case takes the valid report below and breaks exactly one thing.
/// </summary>
public class StrictReadingTests
{
    private const string ValidReport = """
        {
          "schemaVersion": "1.0",
          "name": "Strict",
          "pages": [
            {
              "size": { "width": 210, "height": 297 },
              "components": [
                {
                  "type": "text",
                  "name": "T",
                  "position": { "x": 1, "y": 2 },
                  "size": { "width": 10, "height": 10 },
                  "text": "x",
                  "style": { "fontFamily": "Noto Sans", "fontSize": 10, "color": "#000000" }
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void The_unbroken_report_loads()
    {
        Assert.Equal("Strict", ReportSerializer.Deserialize(ValidReport).Name);
    }

    [Theory]
    [InlineData("\"fontSize\": 10", "\"fontsize\": 10")]                 // unknown property (typo)
    [InlineData("\"name\": \"Strict\",", "")]                            // missing required property
    [InlineData("\"fontFamily\": \"Noto Sans\", ", "")]                  // missing required style property
    [InlineData("\"position\": { \"x\": 1, \"y\": 2 }", "\"position\": { \"x\": 1 }")] // incomplete position
    [InlineData("\"text\": \"x\"", "\"text\": null")]                    // null for a non-nullable value
    [InlineData("\"type\": \"text\"", "\"type\": \"chart\"")]            // unknown component type
    [InlineData("\"#000000\"", "\"black\"")]                             // colour names are not supported
    [InlineData("\"#000000\"", "\"#00000\"")]                            // wrong colour length
    [InlineData("\"#000000\"", "\"#GG0000\"")]                           // not hexadecimal
    [InlineData("\"fontSize\": 10", "\"fontSize\": 10, \"direction\": \"sideways\"")] // unknown enum value
    [InlineData("\"fontSize\": 10", "\"fontSize\": 10, \"direction\": 1")]           // enums are names, never numbers
    public void A_broken_report_is_rejected(string fragment, string replacement)
    {
        Assert.Contains(fragment, ValidReport);
        var broken = ValidReport.Replace(fragment, replacement);

        Assert.Throws<ReportSchemaException>(() => ReportSerializer.Deserialize(broken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{ \"schemaVersion\": \"1.0\", ")]
    public void Input_that_is_not_a_json_object_is_rejected(string json)
    {
        Assert.Throws<ReportSchemaException>(() => ReportSerializer.Deserialize(json));
    }
}
