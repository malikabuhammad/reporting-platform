using System.Text.Json.Nodes;

namespace Reporting.Schema.Tests;

public class ReportSerializerRoundTripTests
{
    private static ReportDefinition CreateReport() => new()
    {
        Name = "RoundTrip",
        Pages =
        [
            new PageDefinition
            {
                Size = PaperSizes.A4Portrait,
                Components =
                [
                    new TextComponent
                    {
                        Name = "Title",
                        Position = new Position(12.5, 20.25),
                        Size = new Size(170, 10.75),
                        Text = "فاتورة رقم {Invoice.Number} - Total > 100 & \"quoted\"",
                        Style = new TextStyle
                        {
                            FontFamily = "Noto Naskh Arabic",
                            FontSize = 10.5,
                            Bold = true,
                            Italic = true,
                            Color = new Color(0x12, 0x34, 0x56, 0x78),
                            HorizontalAlignment = HorizontalAlignment.End,
                            Direction = TextDirection.Rtl,
                        },
                    },
                ],
            },
            new PageDefinition { Size = PaperSizes.A4Landscape },
        ],
    };

    [Fact]
    public void Every_value_survives_a_round_trip()
    {
        var restored = ReportSerializer.Deserialize(ReportSerializer.Serialize(CreateReport()));

        Assert.Equal("RoundTrip", restored.Name);
        Assert.Equal(2, restored.Pages.Count);
        Assert.Equal(new Size(210, 297), restored.Pages[0].Size);
        Assert.Equal(new Size(297, 210), restored.Pages[1].Size);
        Assert.Empty(restored.Pages[1].Components);

        var text = Assert.IsType<TextComponent>(Assert.Single(restored.Pages[0].Components));
        Assert.Equal("Title", text.Name);
        Assert.Equal(new Position(12.5, 20.25), text.Position);
        Assert.Equal(new Size(170, 10.75), text.Size);
        Assert.Equal("فاتورة رقم {Invoice.Number} - Total > 100 & \"quoted\"", text.Text);

        // TextStyle holds only values, so record equality covers every style property at once.
        Assert.Equal(CreateReport().Pages[0].Components.OfType<TextComponent>().Single().Style, text.Style);
    }

    [Fact]
    public void Serializing_a_deserialized_report_reproduces_the_same_json()
    {
        var json = ReportSerializer.Serialize(CreateReport());

        var again = ReportSerializer.Serialize(ReportSerializer.Deserialize(json));

        Assert.Equal(json, again);
    }

    [Fact]
    public void Json_uses_the_documented_shape()
    {
        var root = JsonNode.Parse(ReportSerializer.Serialize(CreateReport()))!;

        Assert.Equal("1.0", root["schemaVersion"]!.GetValue<string>());
        Assert.Equal("schemaVersion", root.AsObject().First().Key);

        var component = root["pages"]![0]!["components"]![0]!;
        Assert.Equal("text", component["type"]!.GetValue<string>());
        Assert.Equal(12.5, component["position"]!["x"]!.GetValue<double>());
        Assert.Equal("#12345678", component["style"]!["color"]!.GetValue<string>());
        Assert.Equal("end", component["style"]!["horizontalAlignment"]!.GetValue<string>());
        Assert.Equal("rtl", component["style"]!["direction"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Hello {world}")]
    [InlineData("{{ Invoice.Customer.Name }}")] // a future expression syntax is still just text today
    [InlineData("}{ {{}} { } \\{")]
    public void Text_is_plain_text_and_braces_are_not_special(string text)
    {
        var original = CreateReport();
        var component = (TextComponent)original.Pages[0].Components[0] with { Text = text };
        var report = original with { Pages = [original.Pages[0] with { Components = [component] }] };

        var restored = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.Equal(text, ((TextComponent)restored.Pages[0].Components[0]).Text);
    }

    [Fact]
    public void Arabic_text_is_written_readably_not_as_unicode_escapes()
    {
        var json = ReportSerializer.Serialize(CreateReport());

        Assert.Contains("فاتورة رقم", json);
    }

    [Fact]
    public void Optional_style_properties_have_documented_defaults()
    {
        const string json = """
            {
              "schemaVersion": "1.0",
              "name": "Defaults",
              "pages": [
                {
                  "size": { "width": 210, "height": 297 },
                  "components": [
                    {
                      "type": "text",
                      "name": "T",
                      "position": { "x": 0, "y": 0 },
                      "size": { "width": 10, "height": 10 },
                      "text": "x",
                      "style": { "fontFamily": "Noto Sans", "fontSize": 10 }
                    }
                  ]
                }
              ]
            }
            """;

        var style = ((TextComponent)ReportSerializer.Deserialize(json).Pages[0].Components[0]).Style;

        Assert.False(style.Bold);
        Assert.False(style.Italic);
        Assert.Equal(Color.Black, style.Color);
        Assert.Equal(HorizontalAlignment.Start, style.HorizontalAlignment);
        Assert.Equal(TextDirection.Ltr, style.Direction);
    }

    [Fact]
    public void The_type_discriminator_does_not_have_to_be_the_first_property()
    {
        const string json = """
            {
              "schemaVersion": "1.0",
              "name": "OutOfOrder",
              "pages": [
                {
                  "size": { "width": 210, "height": 297 },
                  "components": [
                    {
                      "name": "T",
                      "text": "x",
                      "position": { "x": 0, "y": 0 },
                      "size": { "width": 10, "height": 10 },
                      "style": { "fontFamily": "Noto Sans", "fontSize": 10 },
                      "type": "text"
                    }
                  ]
                }
              ]
            }
            """;

        var report = ReportSerializer.Deserialize(json);

        Assert.IsType<TextComponent>(report.Pages[0].Components[0]);
    }
}
