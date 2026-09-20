namespace Reporting.Schema.Tests;

/// <summary>Keeps the shipped samples loadable: they are the first thing a new user or engineer opens.</summary>
public class SampleReportTests
{
    private static string ReadSample(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", fileName));

    [Fact]
    public void Hello_report_is_one_A4_page_with_one_text_component()
    {
        var report = ReportSerializer.Deserialize(ReadSample("hello-report.json"));

        Assert.Equal("HelloReport", report.Name);
        var page = Assert.Single(report.Pages);
        Assert.Equal(PaperSizes.A4Portrait, page.Size);

        var text = Assert.IsType<TextComponent>(Assert.Single(page.Components));
        Assert.Equal("Hello, World! مرحبا بالعالم", text.Text);
        Assert.Equal(TextDirection.Rtl, text.Style.Direction);
    }

    [Fact]
    public void Hello_report_round_trips_without_loss()
    {
        var first = ReportSerializer.Serialize(ReportSerializer.Deserialize(ReadSample("hello-report.json")));
        var second = ReportSerializer.Serialize(ReportSerializer.Deserialize(first));

        Assert.Equal(first, second);
    }
}
